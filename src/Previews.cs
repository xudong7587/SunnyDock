using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

// A normal (non-layered) top-level HWND lets DWM composite the source windows
// directly. No screenshots, window activation or restoring minimized apps.
public class PreviewShelf {
    [StructLayout(LayoutKind.Sequential)] struct Box {public int left,top,right,bottom;}
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int bytes);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
[DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Box box);
    class Card {
        public Window view;
        public IntPtr source;
        public WindowThumbnail thumb;
        public int pid;
        public Action activate,remove;
        public Action<int> scroll;
        public bool Valid {get{int id;return IsWindowVisible(source)&&GetWindowThreadProcessId(source,out id)!=0&&id==pid;}}
        public void Release(){
            if(thumb!=null)thumb.Dispose();
            thumb=null;
        }
    }
    readonly Dock owner;
    readonly List<Card> cards=new List<Card>();
    readonly Stack<Window> spare=new Stack<Window>();
    readonly DispatcherTimer trim=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
    readonly DispatcherTimer delay=new DispatcherTimer(),hide=new DispatcherTimer(),watch=new DispatcherTimer();
    FrameworkElement anchor;
    DockApp app;
    int first,revision;
    public bool IsOpen {get{return cards.Count>0;}}
    bool Over {get{return (anchor!=null&&anchor.IsMouseOver)||cards.Any(c=>c.view.IsMouseOver||(c.view.ContextMenu!=null&&c.view.ContextMenu.IsOpen));}}
    public PreviewShelf(Dock owner){
        this.owner=owner;
        delay.Interval=TimeSpan.FromMilliseconds(360);
        delay.Tick+=delegate{
            delay.Stop();
            if(!owner.WindowInMotion&&anchor!=null&&anchor.IsMouseOver&&Mouse.LeftButton==MouseButtonState.Released&&Mouse.RightButton==MouseButtonState.Released)Redraw();
        };
        hide.Interval=TimeSpan.FromMilliseconds(305);
        hide.Tick+=delegate{hide.Stop();if(!Over)Dismiss();};
        watch.Interval=TimeSpan.FromMilliseconds(570);
        watch.Tick+=delegate{
            if(anchor==null||!anchor.IsVisible){Dismiss();return;}
            if(!Over){if(!hide.IsEnabled)hide.Start();return;}
            if(cards.Any(c=>!c.Valid))Redraw();
        };
        trim.Tick+=delegate{Trim();};
        owner.IsVisibleChanged+=delegate{if(!owner.IsVisible){Dismiss();Trim();}};
        owner.Closed+=delegate{Dismiss();Trim();};
    }
    public void Hover(FrameworkElement anchor,DockApp app){
        hide.Stop();
        if(this.anchor==anchor&&IsOpen)return;
        Dismiss();
        if(owner.WindowInMotion||anchor==null||app==null||app.Windows.Count==0)return;
        this.anchor=anchor;this.app=app;delay.Start();
    }
    public void Leave(){
        delay.Stop();hide.Stop();
        if(IsOpen)hide.Start();
        else{anchor=null;app=null;}
    }
    const int MaxCards=7;
    // Reuse up to one shelf for fast re-entry. Never retain the
    // source thumbnail, icon, menu or app callbacks while hidden.
    Window TakeWindow(){
        while(spare.Count>0){
            var cached=spare.Pop();
            if(new WindowInteropHelper(cached).Handle!=IntPtr.Zero)return cached;
        }
        var w=new Window{
            Owner=owner,Title="SunnyDock · 预览",WindowStyle=WindowStyle.None,Width=1,Height=1,
            ShowActivated=false,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,Topmost=true,
            WindowStartupLocation=WindowStartupLocation.Manual,Cursor=Cursors.Hand,
            Background=new LinearGradientBrush(Color.FromRgb(85,114,152),Color.FromRgb(36,54,82),74)
        };
        w.SourceInitialized+=delegate{
            Shell.InitWindow(w,false);
            var handle=new WindowInteropHelper(w).Handle;
            int round=2,stroke=-2;
            DwmSetWindowAttribute(handle,33,ref round,4);
            DwmSetWindowAttribute(handle,34,ref stroke,4);
        };
        w.Closed+=delegate{var c=w.Tag as Card;if(c!=null)c.Release();};
        w.MouseEnter+=delegate{hide.Stop();};
        w.MouseLeave+=delegate{if(w.Tag!=null)Leave();};
        w.MouseLeftButtonUp+=delegate{var c=w.Tag as Card;if(c!=null)c.activate();};
        w.MouseUp+=delegate(object sender,MouseButtonEventArgs e){
            var c=w.Tag as Card;if(c!=null&&e.ChangedButton==MouseButton.Middle)c.remove();
        };
        w.MouseWheel+=delegate(object sender,MouseWheelEventArgs e){
            var c=w.Tag as Card;if(c!=null)c.scroll(e.Delta);
        };
        return w;
    }
    void Trim(){
        trim.Stop();
        while(spare.Count>0)try{spare.Pop().Close();}catch(InvalidOperationException){}
    }
    void Free(){
        revision++;
        watch.Stop();
        if(cards.Count==0){hide.Stop();return;}
        var items=cards.ToArray();cards.Clear();
        foreach(var c in items){
            c.Release();
            try{
                var w=c.view;w.Tag=null;
                if(w.ContextMenu!=null)w.ContextMenu.IsOpen=false;
                if(w.IsVisible&&owner.IsVisible&&spare.Count<MaxCards){
                    w.Hide();w.Content=null;w.ContextMenu=null;spare.Push(w);
                }else w.Close();
            }catch(InvalidOperationException){}
        }
        trim.Stop();if(spare.Count>0)trim.Start();
        hide.Stop();
    }
    public void Dismiss(){
        delay.Stop();Free();anchor=null;app=null;first=0;
    }
    async void Redraw(){
        int ticket=unchecked(revision+1);
        try{
            var focus=anchor;var current=app;Free();
            if(ticket!=revision||anchor!=focus||app!=current)return;
            if(anchor==null||!anchor.IsVisible||app==null||!owner.IsVisible){Dismiss();return;}
            var targets=app.Windows.Where(IsWindowVisible).Distinct().ToArray();
            if(targets.Length==0){Dismiss();return;}
            var b=owner.screen.Bounds;
            var point=anchor.PointToScreen(new Point(anchor.ActualWidth*.5,0));
            var matrix=PresentationSource.FromVisual(owner).CompositionTarget.TransformToDevice;
            double sx=matrix.M11,sy=matrix.M22;
            double available=(point.Y-b.Top)/sy-38;
            if(available<58){Dismiss();return;}
            int count=Math.Min(targets.Length,Math.Max(1,Math.Min(MaxCards,(int)(available/94))));
            first=Math.Min(first,targets.Length-count);
            double bottom=point.Y/sy-20;
            double capW=Math.Min(targets.Length==1?226:198,b.Width/sx-24);
            double capH=Math.Min(targets.Length==1?149:128,(available-(count-1)*9)/count);
            for(int i=0;i<count;i++){
                // Show the nearest preview first and let input and rendering
                // run between additional native window registrations.
                if(i>0){
                    await Task.Delay(i==1?16:42);
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    if(ticket!=revision)return;
                    if(!focus.IsVisible||!owner.IsVisible){Dismiss();return;}
                }
                IntPtr h=targets[first+i];
                var c=new Card{source=h};GetWindowThreadProcessId(h,out c.pid);
                var caption=app.Title(h);
                if(String.IsNullOrWhiteSpace(caption))caption=app.Name;
                var w=c.view=TakeWindow();
                cards.Add(c);
                var handle=new WindowInteropHelper(w).EnsureHandle();
                if(c.Valid)c.thumb=WindowThumbnail.Open(handle,h);
                var size=c.thumb!=null?c.thumb.Size:new System.Drawing.Size(168,96);
                double ratio=Math.Min(capW/size.Width,capH/size.Height);
                double width=Math.Max(12,Math.Round(size.Width*ratio)),height=Math.Max(12,Math.Round(size.Height*ratio));
                w.Width=width;w.Height=height;
                w.Left=Math.Round(Math.Max(b.Left/sx+12,Math.Min(b.Right/sx-width-12,point.X/sx-width/2)));
                w.Top=Math.Round(bottom-height);bottom=w.Top-9;
                var menu=new ContextMenu();
                var show=new MenuItem{Header=(caption.Length>32?caption.Substring(0,32)+"…":caption).Replace("_","__")};
                var close=new MenuItem{Header="关闭窗口",InputGestureText="中键"};
                c.activate=delegate{bool valid=c.Valid;Dismiss();if(valid)current.Activate(h);};
                c.remove=delegate{if(c.Valid&&PostMessage(h,16,IntPtr.Zero,IntPtr.Zero))Shell.Later(180,Shell.Refresh);if(targets.Length==1)Dismiss();};
                show.Click+=delegate{c.activate();};close.Click+=delegate{c.remove();};
                menu.Items.Add(show);menu.Items.Add(close);w.ContextMenu=menu;
                c.scroll=delegate(int delta){
                    int next=Math.Max(0,Math.Min(targets.Length-count,first+(delta>0?1:-1)));
                    if(next!=first){first=next;Redraw();}
                };
                w.Tag=c;
                w.Show();
                if(ticket!=revision)return;
                if(c.thumb!=null){
                    Box bounds;
                    if(!GetWindowRect(handle,out bounds)||
                        !c.thumb.Draw(new System.Drawing.Rectangle(0,0,bounds.right-bounds.left,bounds.bottom-bounds.top),255))c.Release();
                }
                if(c.thumb==null||IsIconic(h)){
                    var fallback=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6)};
                    fallback.Children.Add(new Image{Source=app.Icon,Width=31,Height=31});
                    fallback.Children.Add(new TextBlock{Text=caption,TextTrimming=TextTrimming.CharacterEllipsis,
                        FontSize=11,Foreground=Brushes.White,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,5,0,0)});
                    w.Content=fallback;
                }
            }
            watch.Start();
        }catch(Exception ex){Shell.Log("Preview: "+ex.Message);if(ticket==revision)Dismiss();}
    }
}

