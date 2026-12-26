using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Animation;

// A normal (non-layered) top-level HWND lets DWM composite the source windows
// directly. No screenshots, window activation or restoring minimized apps.
public class PreviewShelf {
    [StructLayout(LayoutKind.Sequential)] struct Box {public int left,top,right,bottom;}
    [StructLayout(LayoutKind.Sequential)] struct Extent {public int w,h;}
    [StructLayout(LayoutKind.Sequential)] struct Properties {
        public int flags; public Box dest,source; public byte opacity; public int visible,client;
    }
    [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(IntPtr dst,IntPtr src,out IntPtr thumb);
    [DllImport("dwmapi")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb,out Extent size);
    [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb,ref Properties props);
    [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int bytes);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
[DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Box box);
    class Card {
        public Window view;
        public IntPtr source,thumb;
        public int pid;
        public bool Valid {get{int id;return IsWindowVisible(source)&&GetWindowThreadProcessId(source,out id)!=0&&id==pid;}}
        public void Release(){
            if(thumb!=IntPtr.Zero)DwmUnregisterThumbnail(thumb);
            thumb=IntPtr.Zero;
        }
    }
    readonly Dock owner;
    readonly List<Card> cards=new List<Card>();
    readonly DispatcherTimer delay=new DispatcherTimer(),hide=new DispatcherTimer(),watch=new DispatcherTimer();
    FrameworkElement anchor;
    DockApp app;
    int first;
    public bool IsOpen {get{return cards.Count>0;}}
    bool Over {get{return (anchor!=null&&anchor.IsMouseOver)||cards.Any(c=>c.view.IsMouseOver||c.view.ContextMenu.IsOpen);}}
    public PreviewShelf(Dock owner){
        this.owner=owner;
        delay.Interval=TimeSpan.FromMilliseconds(360);
        delay.Tick+=delegate{
            delay.Stop();
            if(anchor!=null&&anchor.IsMouseOver&&Mouse.LeftButton==MouseButtonState.Released&&Mouse.RightButton==MouseButtonState.Released)Redraw();
        };
        hide.Interval=TimeSpan.FromMilliseconds(305);
        hide.Tick+=delegate{hide.Stop();if(!Over)Dismiss();};
        watch.Interval=TimeSpan.FromMilliseconds(570);
        watch.Tick+=delegate{
            if(anchor==null||!anchor.IsVisible){Dismiss();return;}
            if(!Over&&!hide.IsEnabled)hide.Start();
            if(cards.Any(c=>!c.Valid))Redraw();
        };
        owner.IsVisibleChanged+=delegate{if(!owner.IsVisible)Dismiss();};
        owner.Closed+=delegate{Dismiss();};
    }
    public void Hover(FrameworkElement anchor,DockApp app){
        hide.Stop();
        if(this.anchor==anchor&&IsOpen)return;
        Dismiss();
        if(anchor==null||app==null||app.Windows.Count==0)return;
        this.anchor=anchor;this.app=app;delay.Start();
    }
    public void Leave(){
        delay.Stop();hide.Stop();
        if(IsOpen)hide.Start();
        else{anchor=null;app=null;}
    }
    void Free(){
        watch.Stop();
        var items=cards.ToArray();cards.Clear();
        foreach(var c in items){
            c.Release();
            try{if(c.view.IsVisible)c.view.Close();}catch(InvalidOperationException){}
        }
        hide.Stop();
    }
    public void Dismiss(){
        delay.Stop();Free();anchor=null;app=null;first=0;
    }
    void Redraw(){
        try{
            var focus=anchor;var current=app;Free();anchor=focus;app=current;
            if(anchor==null||!anchor.IsVisible||app==null||!owner.IsVisible){Dismiss();return;}
            var targets=app.Windows.Where(IsWindowVisible).Distinct().ToArray();
            if(targets.Length==0){Dismiss();return;}
            var b=owner.screen.Bounds;
            var point=anchor.PointToScreen(new Point(anchor.ActualWidth*.5,0));
            var matrix=PresentationSource.FromVisual(owner).CompositionTarget.TransformToDevice;
            double sx=matrix.M11,sy=matrix.M22;
            double available=(point.Y-b.Top)/sy-38;
            if(available<58){Dismiss();return;}
            int count=Math.Min(targets.Length,Math.Max(1,Math.Min(7,(int)(available/94))));
            first=Math.Min(first,targets.Length-count);
            double bottom=point.Y/sy-20;
            double capW=Math.Min(targets.Length==1?226:198,b.Width/sx-24);
            double capH=Math.Min(targets.Length==1?149:128,(available-(count-1)*9)/count);
            for(int i=0;i<count;i++){
                IntPtr h=targets[first+i];
                var c=new Card{source=h};GetWindowThreadProcessId(h,out c.pid);
                var caption=app.Title(h);
                if(String.IsNullOrWhiteSpace(caption))caption=app.Name;
                var w=c.view=new Window{
                    Owner=owner,Title="SunnyDock · 预览",WindowStyle=WindowStyle.None,
                    ShowActivated=false,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,Topmost=true,
                    WindowStartupLocation=WindowStartupLocation.Manual,Cursor=Cursors.Hand,
                    Background=new LinearGradientBrush(Color.FromRgb(85,114,152),Color.FromRgb(36,54,82),74)
                };
                cards.Add(c);
                var fallback=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6)};
                fallback.Children.Add(new Image{Source=app.Icon,Width=31,Height=31});
                fallback.Children.Add(new TextBlock{Text=caption,TextTrimming=TextTrimming.CharacterEllipsis,
                    FontSize=11,Foreground=Brushes.White,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,5,0,0)});
                w.Content=fallback;
                w.SourceInitialized+=delegate{Shell.InitWindow(w,false);};
                w.Closed+=delegate{c.Release();};
                var handle=new WindowInteropHelper(w).EnsureHandle();
                int round=2,stroke=-2;
                DwmSetWindowAttribute(handle,33,ref round,4);
                DwmSetWindowAttribute(handle,34,ref stroke,4);
                Extent size=new Extent();
                if(!c.Valid||DwmRegisterThumbnail(handle,h,out c.thumb)!=0||DwmQueryThumbnailSourceSize(c.thumb,out size)!=0||size.w<32||size.h<24){
                    c.Release();size.w=168;size.h=96;
                }
                double ratio=Math.Min(capW/size.w,capH/size.h);
                double width=Math.Max(12,Math.Round(size.w*ratio)),height=Math.Max(12,Math.Round(size.h*ratio));
                w.Width=width;w.Height=height;
                w.Left=Math.Round(Math.Max(b.Left/sx+12,Math.Min(b.Right/sx-width-12,point.X/sx-width/2)));
                w.Top=Math.Round(bottom-height);bottom=w.Top-9;
                var menu=new ContextMenu();
                var show=new MenuItem{Header=(caption.Length>32?caption.Substring(0,32)+"…":caption).Replace("_","__")};
                var close=new MenuItem{Header="关闭窗口",InputGestureText="中键"};
                Action activate=delegate{bool valid=c.Valid;Dismiss();if(valid)current.Activate(h);};
                Action remove=delegate{if(c.Valid)PostMessage(h,16,IntPtr.Zero,IntPtr.Zero);if(targets.Length==1)Dismiss();};
                show.Click+=delegate{activate();};close.Click+=delegate{remove();};
                menu.Items.Add(show);menu.Items.Add(close);w.ContextMenu=menu;
                w.MouseEnter+=delegate{hide.Stop();};
                w.MouseLeave+=delegate{Leave();};
                w.MouseLeftButtonUp+=delegate{activate();};
                w.MouseUp+=delegate(object sender,MouseButtonEventArgs e){if(e.ChangedButton==MouseButton.Middle)remove();};
                w.MouseWheel+=delegate(object sender,MouseWheelEventArgs e){
                    int next=Math.Max(0,Math.Min(targets.Length-count,first+(e.Delta>0?1:-1)));
                    if(next!=first){first=next;Redraw();}
                };
                w.Show();
                if(c.thumb!=IntPtr.Zero){
                    Box bounds;
                    if(GetWindowRect(handle,out bounds)){
                        var props=new Properties{flags=1|4|8|16,visible=1,opacity=255,
                            dest=new Box{right=bounds.right-bounds.left,bottom=bounds.bottom-bounds.top}};
                        if(DwmUpdateThumbnailProperties(c.thumb,ref props)!=0)c.Release();
                        else if(!IsIconic(h))fallback.Visibility=Visibility.Hidden;
                    }
                }
                if(SystemParameters.ClientAreaAnimation)w.BeginAnimation(Window.TopProperty,
                    new DoubleAnimation(w.Top+10,w.Top,TimeSpan.FromMilliseconds(145+i*10)){
                        FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
            }
            watch.Start();
        }catch(Exception ex){Shell.Log("Preview: "+ex.Message);Dismiss();}
    }
}

