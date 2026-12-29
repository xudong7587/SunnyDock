using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Linq;

public partial class Dock {
 static Settings options;
 public static void Configure(){Configure(0,null);}
 public static void Configure(int tab,DockApp app){
    if(options==null){options=new Settings(tab,app);options.Closed+=delegate{options=null;};options.Show();}
    else {options.CancelExit();options.Open(tab,app);}
    options.WindowState=WindowState.Normal;options.Activate();
 }
 internal static bool ResumeSettings(IntPtr window){
    return options!=null&&window!=IntPtr.Zero&&window==SettingsHandle&&options.CancelExit();
 }
 Popup commands;
 void TrayMenu(string key){
   if(!TrayPin.Pinned(key)||(Keyboard.Modifiers&ModifierKeys.Shift)!=0){
     SelectTray(key,true);return;
   }
   Menu(null,key);
 }
 void Menu(DockApp a,string trayKey=null){
   shelf.Dismiss();
   if(overflow!=null)overflow.IsOpen=false;
   if(commands!=null)commands.IsOpen=false;
   var items=new StackPanel();
   items.Margin=new Thickness(5);var panel=new GlassPlate(16,true){Child=items,Margin=new Thickness(13),Effect=Shade(16,4,.24),Width=245};
   commands=new Popup{PlacementTarget=this,Placement=PlacementMode.MousePoint,AllowsTransparency=true,StaysOpen=false,Child=panel,PopupAnimation=PopupAnimation.Fade};
   if(NativeTools.ResidentStart){
     var menu=commands;
     menu.Closed+=delegate{
       if(commands==menu)commands=null;
       if(!NativeTools.PanelVisible&&IsVisible&&!NativePopupOpen)Hide();
     };
   }
   Action<string,string,Action> item=(icon,s,fn)=>{
     var box=new DockPanel();
     var mark=Skin.Mark(icon,14,"#53647D");mark.Width=28;mark.Margin=new Thickness(0,0,5,0);box.Children.Add(mark);
     var label=Skin.Label(s,13,"#243349");box.Children.Add(label);
     var button=Skin.Hit(box,delegate{commands.IsOpen=false;Shell.Later(40,fn);},"#00FFFFFF","#DEE9FC",9);
     button.Height=32;button.Padding=new Thickness(2,0,7,0);items.Children.Add(button);
   };
   Action line=delegate{items.Children.Add(new Border{Background=Skin.Brush("#DDE4EE"),Height=1,Margin=new Thickness(9,5,9,5)});};
   if(trayKey!=null){
     bool pinned=TrayPin.Pinned(trayKey)&&Widgets.Enabled(trayKey);
     item(pinned?"\uE77A":"\uE718",pinned?"从 Dock 取消固定":"钉在 Dock",delegate{
       if(refreshTrayProfile!=null)refreshTrayProfile();
       if(pinned)TrayPin.Unpin(trayKey);else if(!TrayPin.Pin(trayKey))return;
       NativeTools.TrayChanged();
     });
     line();
     item("\uE8A7","打开",delegate{SelectTray(trayKey,false);});
     item("\uE700","通过系统托盘打开菜单",delegate{SelectTray(trayKey,true);});
     commands.IsOpen=true;
     return;
   }
   if(a!=null){
     foreach(var h in a.Windows.Take(8)){
       var title=a.Title(h);item("\uE8A7",title.Length>0?title:a.Name,delegate{a.Activate(h);});
     }
     if(a.Windows.Count>0)line();
     item("\uE710","打开新窗口",a.NewInstance);
     item(a.Pinned?"\uE77A":"\uE718",a.Pinned?"从 Dock 取消固定":"钉在 Dock",delegate{a.TogglePin();Shell.Refresh();});
     item("\uE790","更换图标…",delegate{Configure(1,a);});
     if(a.Windows.Count>0)item("\uE8BB",a.Windows.Count==1?"关闭窗口":"关闭该应用的所有窗口",a.CloseWindows);
     line();
   }
   item("\uE713","Dock 设置…",Configure);
   if(a==null)item("\uE8A9","开始菜单设置…",delegate{Configure(3,null);});
   if(a==null){item("\uE790","图标与主题",delegate{Configure(1,null);});item("\uE823","小组件",delegate{Configure(2,null);});}
   item("\uE790","本机主题工作室",delegate{LocalStudio.Show(a==null?"win":a.Key);});
   item("\uE9D9","任务管理器",delegate{System.Diagnostics.Process.Start("taskmgr.exe");});
   line();item("\uE7E8","退出并恢复系统任务栏",Shell.Quit);

   commands.IsOpen=true;
 }
 Popup overflow;
 TrayMenuSession trayMenu;
 internal bool TrayMenuActive {get{return trayMenu!=null;}}
 async System.Threading.Tasks.Task RightClickTray(Popup popup,TrayItem entry,ModifierKeys modifiers,Point target){
    if(!popup.IsOpen||popup!=overflow||TrayMenuActive)return;
    if((modifiers&ModifierKeys.Shift)!=0){Menu(null,entry.PinKey);return;}
    var session=trayMenu=new TrayMenuSession(entry,target);
    try{
       bool sent=await session.Show(entry);
       if(popup!=overflow||!popup.IsOpen||trayMenu!=session)return;
       if(sent)popup.IsOpen=false;
       else Menu(null,entry.PinKey);
    }finally{
       if(trayMenu==session)trayMenu=null;
       session.Dispose();
    }
 }
 internal Action<Grid,Popup,TrayItem> bindResidentTrayEntry;
 internal uint? residentTrayPreview;
 void BindTrayEntry(Grid button,Popup popup,TrayItem entry){
    var hint=entry.Name+"\n右键打开应用菜单 · Shift+右键管理固定"+
        (bindResidentTrayEntry!=null?"\n拖到 Dock 分隔线右侧常驻，拖回展开按钮取消":Shell.NativeMode?"":" · 拖到 Dock 固定");
    if(bindResidentTrayEntry!=null){
       var tip=new ToolTip{Content=hint};
       button.ToolTip=tip;
       button.Unloaded+=delegate{tip.IsOpen=false;};
    }else button.ToolTip=hint;
    System.Windows.Automation.AutomationProperties.SetName(button,entry.Name);
    if(bindResidentTrayEntry!=null)bindResidentTrayEntry(button,popup,entry);
    else BindLocalTrayPress(button,popup,entry);
    button.MouseRightButtonUp+=async delegate(object sender,MouseButtonEventArgs e){
       e.Handled=true;
       if(e.LeftButton==MouseButtonState.Pressed)return;
       var p=e.GetPosition(button);
       if(p.X<0||p.Y<0||p.X>=button.ActualWidth||p.Y>=button.ActualHeight)
           p=new Point(button.ActualWidth/2,button.ActualHeight/2);
       await RightClickTray(popup,entry,Keyboard.Modifiers,button.PointToScreen(p));
    };
 }
 internal void OpenTrayEntry(Popup popup,TrayItem entry){
    if(!popup.IsOpen||popup!=overflow||TrayMenuActive)return;
    popup.IsOpen=false;SelectTray(entry.PinKey,false);
 }
 void BindLocalTrayPress(Grid button,Popup popup,TrayItem entry){
    Point origin=new Point();
    button.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
       origin=e.GetPosition(button);e.Handled=button.CaptureMouse();
    };
    button.MouseMove+=delegate(object sender,MouseEventArgs e){
       if(!button.IsMouseCaptured||Shell.NativeMode)return;
       if(e.LeftButton!=MouseButtonState.Pressed){button.ReleaseMouseCapture();return;}
       var delta=e.GetPosition(button)-origin;
       if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&
          Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
       button.ReleaseMouseCapture();e.Handled=true;
       var data=TrayPin.Begin(entry);
       if(data==null)return;
       try{
          // The popup can now disappear. Its owning Dock remains a valid
          // drag source even if Explorer refreshes the overflow list.
          popup.IsOpen=false;
          DragDrop.DoDragDrop(this,data,DragDropEffects.Copy);
       }catch(System.Runtime.InteropServices.COMException ex){Shell.Log("Tray drag: "+ex.ErrorCode);}
       finally{TrayPin.End();}
    };
    button.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
       if(!button.IsMouseCaptured)return;
       var point=e.GetPosition(button);button.ReleaseMouseCapture();e.Handled=true;
       if(!popup.IsOpen||point.X<0||point.Y<0||point.X>=button.ActualWidth||point.Y>=button.ActualHeight)return;
       OpenTrayEntry(popup,entry);
    };
 }
 static bool InPopupBounds(FrameworkElement item,Point screenPoint){
    if(!item.IsVisible||PresentationSource.FromVisual(item)==null)return false;
    var p=item.PointFromScreen(screenPoint);
    return p.X>=0&&p.Y>=0&&p.X<=item.ActualWidth&&p.Y<=item.ActualHeight;
 }
 void HiddenIcons(){
    if(overflow!=null&&overflow.IsOpen){overflow.IsOpen=false;return;}
    var anchor=tiles.Find(t=>t.right=="up");
    if(anchor==null||!anchor.slot.IsVisible)return;
    ShowOverflow(anchor.slot);
 }
 void ShowOverflow(FrameworkElement target,bool waiting=false){
    var popup=overflow=new Popup{StaysOpen=true,AllowsTransparency=true,PlacementTarget=target,Placement=PlacementMode.Top};
    popup.Closed+=delegate{
       if(overflow!=popup)return;
       overflow=null;
       if(trayMenu!=null){trayMenu.Dispose();trayMenu=null;}
    };
    FillOverflow(popup,target,waiting);
    popup.IsOpen=true;
 }
 void FillOverflow(Popup popup,FrameworkElement target,bool waiting){
    var pending=residentTrayPreview.HasValue?TrayPin.Resolve(NativeTrayPlacement.Find(residentTrayPreview.Value)):null;
    var list=Widgets.OverflowItems(pending);
    bool placeholder=residentTrayPreview.HasValue&&pending==null;
    int count=list.Count+(placeholder?1:0);
    int cols=Math.Min(6,Math.Max(1,(int)Math.Ceiling(Math.Sqrt(count*1.35))));
    // Keep the icons out of the shadow effect's offscreen surface. In
    // particular, don't resample the entire popup on each hover frame.
    var surface=new Grid{UseLayoutRounding=true,SnapsToDevicePixels=true,Background=Brushes.Transparent};
    var grid=new UniformGrid{Columns=cols,Margin=new Thickness(9)};
    var panel=GlassPlate.LightPanel();
    panel.IsHitTestVisible=false;
    surface.Children.Add(panel);surface.Children.Add(grid);
    var symbolInk=Skin.Brush("#38383C");
    symbolInk.Freeze();
    foreach(var entry in list){
       var art=Widgets.Theme(entry.Key);
       FrameworkElement glyph;
       if(art!=null)glyph=AppArtwork.WidgetTheme(art,34);
       else if(entry.Icon is System.Windows.Media.Imaging.BitmapSource&&Looks.data.frames&&Widgets.Follow(entry.Key))
           glyph=AppArtwork.NativeTile(entry.PopupImage??(System.Windows.Media.Imaging.BitmapSource)entry.Icon,34);
       else if(entry.Icon!=null)glyph=AppArtwork.TrayGlyph(entry.PopupImage??entry.Icon,40,Widgets.IsButton(entry.Key)?symbolInk:null);
       else glyph=Icon(null,32,entry.Name);
       glyph.HorizontalAlignment=HorizontalAlignment.Center;glyph.VerticalAlignment=VerticalAlignment.Center;
       // Keep the hit area fixed; only the original image scales on hover.
       var b=new Grid{Width=46,Height=46,Background=Brushes.Transparent,Cursor=Cursors.Hand};
       b.Children.Add(glyph);
       if(residentTrayPreview.HasValue){
          b.IsHitTestVisible=false;
          if(entry==pending)MarkTrayReturn(b);
          else ShadeTrayEntry(b,true);
          grid.Children.Add(b);
          continue;
       }
       var zoom=new ScaleTransform();glyph.RenderTransformOrigin=new Point(.5,.5);glyph.RenderTransform=zoom;
       Action<double> scale=delegate(double value){
          if(!SystemParameters.ClientAreaAnimation){zoom.ScaleX=zoom.ScaleY=value;return;}
          var motion=new System.Windows.Media.Animation.DoubleAnimation(value,TimeSpan.FromMilliseconds(120)){DecelerationRatio=.85};
          zoom.BeginAnimation(ScaleTransform.ScaleXProperty,motion);
          zoom.BeginAnimation(ScaleTransform.ScaleYProperty,motion);
       };
       b.MouseEnter+=delegate{scale(1.13);};
       b.MouseLeave+=delegate{scale(1);};
       BindTrayEntry(b,popup,entry);grid.Children.Add(b);
    }
    if(placeholder){
       // The first Explorer scan may still be running. Keep a visible
       // target for this drop without making up a tray identity.
       var b=new Grid{Width=46,Height=46,IsHitTestVisible=false};
       b.Children.Add(Skin.Mark("\uE710",20,"#286ABF"));
       MarkTrayReturn(b);grid.Children.Add(b);
    }
    if(count==0){var wait=Skin.Label(waiting?"正在读取托盘图标…":"暂无隐藏图标",13);wait.Margin=new Thickness(10);grid.Children.Add(wait);}
    double z=Math.Min(1.35,Math.Max(.88,k));
    var host=new Border{Child=surface,Padding=new Thickness(15),LayoutTransform=new ScaleTransform(z,z)};
    host.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
    // Only an individual pressed tray entry captures the mouse. Otherwise
    // repeated clicks must reach the chevron across the popup shadow.
    if(!NativeTools.ResidentStart){
       var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
       int away=0;
       timer.Tick+=delegate{
          if(!IsVisible||!target.IsVisible||!target.IsLoaded){popup.IsOpen=false;return;}
          if(TrayMenuActive){away=0;return;}
          var cursor=System.Windows.Forms.Cursor.Position;
          var point=new Point(cursor.X,cursor.Y);
          if(InPopupBounds(host,point)||InPopupBounds(target,point)||host.IsMouseCaptureWithin)away=0;
          else if(++away>=6)popup.IsOpen=false;
       };
       host.Loaded+=delegate{if(popup.IsOpen&&popup.Child==host)timer.Start();};
       host.Unloaded+=delegate{timer.Stop();};
       popup.Closed+=delegate{timer.Stop();};
    }
    popup.Child=host;
    popup.HorizontalOffset=(target.ActualWidth*k-host.DesiredSize.Width)/2;
    popup.VerticalOffset=-2;
 }
}
