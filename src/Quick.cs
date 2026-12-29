using System;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows.Controls.Primitives;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

// One queue per control, owned by the WPF dispatcher. A read in flight may
// finish after a new panel opens or after a drag starts. Serialize hardware
// access across openings and expose the newest gesture until it settles.
internal sealed class QuickState {
 readonly Func<int,Task<int>> access;
 readonly int spacing;
 int confirmed=-2,requested=-1,pending=-1;
 bool active;
 Action failure;
 internal event Action Changed;
 internal int Value {get{return Writing?requested:confirmed;}}
 // Last session's state is a paint hint only. Gestures and toggles must
 // still use this session's hardware result, never the remembered value.
 internal int Hint=-2;
 internal long HintTicks;
 internal bool Refreshed;
 internal int DisplayValue {get{return Value==-2?Hint:Value;}}
 internal bool Writing {get{return requested>=0;}}
 internal bool Busy {get{return active;}}
 internal void BeginPanel(){
    if(!active&&!Writing)confirmed=-2;
    if(HintTicks<DateTime.UtcNow.AddDays(-7).Ticks)Hint=-2;
    Refreshed=false;
 }
 internal QuickState(Func<int,Task<int>> access,int spacing=0){
    this.access=access;this.spacing=spacing;
 }
 void Notify(){if(Changed!=null)Changed();}
 internal void Read(){if(!active)Run();}
 internal void Write(int value,Action failed=null){
    if(value<0||value==Value)return;
    requested=pending=value;failure=failed;
    Notify();
    if(!active)Run();
 }
 async void Run(){
    active=true;
    try{
       do{
          int job=pending;pending=-1;
          var failed=failure;failure=null;
          int result;
          try{result=await access(job);}catch{result=-1;}
          int previous=Value;
          // A transient background read failure must not erase a good value.
          if(result>=0||confirmed<0||job>=0)confirmed=result;
          if(result>=0&&Shell.NativeMode){
             Hint=result;HintTicks=DateTime.UtcNow.Ticks;Refreshed=true;
          }
          if(pending<0){
             requested=-1;
             if(previous!=Value||job>=0)Notify();
             if(result<0&&failed!=null)failed();
          }
          if(job>=0&&spacing>0)await Task.Delay(spacing);
       }while(pending>=0);
    }finally{active=false;}
 }
}

public partial class QuickPanel {
 readonly Dock owner;
 static readonly QuickState wifiState=new QuickState(v=>v<0?DockRadio.Read(true):DockRadio.Set(true,v==1));
 static readonly QuickState bluetoothState=new QuickState(v=>v<0?DockRadio.Read(false):DockRadio.Set(false,v==1));
 static readonly QuickState volumeState=new QuickState(v=>Task.Run(()=>Volume(v)),18);
 readonly QuickState brightnessState;
 Window panel;
 Grid ready;
 Action readyRead;
 internal bool IsOpen {get{return panel!=null;}}
 FrameworkElement anchor;
 readonly DispatcherTimer delay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(360)};
 readonly DispatcherTimer hide=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(365)};
 public QuickPanel(Dock owner){
    this.owner=owner;
    // The panel instance lives with one Dock/screen. Never carry a laptop
    // WMI target or an external display's brightness to another screen.
    var screen=owner.screen;
    string wmi=null;
    brightnessState=new QuickState(v=>Task.Run(delegate{
       var current=System.Windows.Forms.Screen.FromRectangle(screen.Bounds);
       if(current.DeviceName!=screen.DeviceName||current.Bounds!=screen.Bounds)return -1;
       if(v<0)wmi=null;
       return Brightness(v,screen.Bounds,ref wmi);
    }),55);
    delay.Tick+=delegate{delay.Stop();if(anchor!=null&&anchor.IsMouseOver)Show(false);};
    hide.Tick+=delegate{
       if(panel!=null&&panel.IsMouseCaptureWithin)return;
       hide.Stop();if(panel!=null&&!panel.IsMouseOver&&(anchor==null||!anchor.IsMouseOver))Dismiss();
    };
    owner.IsVisibleChanged+=delegate{if(!owner.IsVisible)Dismiss();};
    owner.Closed+=delegate{Dismiss();};
 }
 public void Hover(FrameworkElement target){anchor=target;hide.Stop();if(panel==null)delay.Start();}
 public void Leave(){delay.Stop();if(panel!=null)hide.Start();}
 public void Toggle(FrameworkElement target){delay.Stop();if(panel!=null)Dismiss();else{anchor=target;Show(true);}}
 // Prebuild a detached tree at idle. No window, running timers, radio
 // requests or DDC/CI probes until there is an actual open request.
 internal void PrepareResident(){
    if(!NativeTools.ResidentStart||panel!=null||ready!=null)return;
    if(controls==null)LoadHints();
    var view=BuildControls(out readyRead);
    view.Measure(new Size(366,343));
    ready=view;
 }
 internal Window OpenResident(bool clicked){
    anchor=owner;
    Show(clicked);
    return panel;
 }
 public void Dismiss(){
    delay.Stop();hide.Stop();var old=panel;panel=null;anchor=null;
    if(old!=null&&old.IsVisible)old.Close();
 }
 void Show(bool clicked){
    if(panel!=null||anchor==null||!anchor.IsVisible)return;
    try{
       if(Shell.NativeMode&&controls==null)LoadHints();
       if(NativeTools.ResidentStart&&controls!=null)foreach(var state in controls)state.BeginPanel();
       var p=anchor.PointToScreen(new Point(anchor.ActualWidth/2,0));
       var m=PresentationSource.FromVisual(owner).CompositionTarget.TransformToDevice;
       var rect=owner.screen.Bounds;
       // Work in device pixels until the final assignment. At 125/150/175%
       // scaling the half-width and the height need not be whole pixels.
       double width=Math.Round(366*m.M11),height=Math.Round(343*m.M22);
       double left=Math.Max(rect.Left,Math.Min(Math.Round(p.X-width/2),rect.Right-width));
       double top=Math.Max(rect.Top,Math.Min(Math.Round(p.Y-3*m.M22)-height,rect.Bottom-height));
       Action refresh=readyRead;
       var surface=ready??BuildControls(out refresh);
       ready=null;readyRead=null;
       var win=panel=new Window{Title="SunnyDock · 控制中心",Width=width/m.M11,Height=height/m.M22,
          Left=left/m.M11,Top=top/m.M22,UseLayoutRounding=true,SnapsToDevicePixels=true,
          Content=surface,Owner=owner,Topmost=true,ShowInTaskbar=false,ShowActivated=false,
          Background=Brushes.Transparent,WindowStyle=WindowStyle.None,AllowsTransparency=true,ResizeMode=ResizeMode.NoResize};
       TextOptions.SetTextFormattingMode(win,TextFormattingMode.Display);
       TextOptions.SetTextRenderingMode(win,TextRenderingMode.Grayscale);
       TextOptions.SetTextHintingMode(win,TextHintingMode.Fixed);
       win.SourceInitialized+=delegate{Shell.InitWindow(win,false);};
       if(Shell.NativeMode){
          win.ShowActivated=!NativeTools.ResidentStart||clicked;
          if(!NativeTools.ResidentStart)win.Deactivated+=delegate{Dismiss();};
          win.KeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){
             if(e.Key==System.Windows.Input.Key.Escape)Dismiss();
          };
       }
       if(!NativeTools.ResidentStart)win.MouseLeave+=delegate{Leave();};
       win.MouseRightButtonUp+=delegate{Dismiss();Shell.Keys(65);};
       win.Closed+=delegate{if(win==panel)panel=null;};
       if(NativeTools.ResidentStart){
          win.Show();
          // Render the cached state first. An immediate toggle can cancel
          // this refresh without starting any work on the hardware queues.
          win.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
             if(panel==win&&win.IsVisible)refresh();
          }));
          return;
       }
       // Don't probe the device for a brief pass over a standalone Dock.
       var dwell=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(550)};
       bool started=false;
       Action read=delegate{
          dwell.Stop();
          if(started||win!=panel||!win.IsVisible)return;
          started=true;refresh();
       };
       dwell.Tick+=delegate{if(win.IsMouseOver||(anchor!=null&&anchor.IsMouseOver))read();};
       win.MouseEnter+=delegate{hide.Stop();read();};
       win.Closed+=delegate{dwell.Stop();};
       win.Show();
       if(clicked)read();else if(!started&&win==panel)dwell.Start();
       if(SystemParameters.ClientAreaAnimation)win.BeginAnimation(Window.OpacityProperty,
          new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(120)){
             FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
    }catch(Exception e){Shell.Log("Quick: "+e.Message);Dismiss();}
 }
 Grid BuildControls(out Action refresh){
       var stack=new StackPanel{Margin=new Thickness(18,13,18,13)};
       // Composite the shadow on the background alone. Putting the controls
       // inside that effect would rasterize and resample all the small type.
       var surface=new Grid{Margin=new Thickness(15)};
       TextOptions.SetTextFormattingMode(surface,TextFormattingMode.Display);
       surface.Children.Add(GlassPlate.LightPanel());
       surface.Children.Add(stack);
       var header=new DockPanel{Height=32,Margin=new Thickness(3,0,2,4)};
       var more=Skin.Hit(Skin.Mark("\uE713",16,"#38383C"),delegate{OpenSettings("ms-settings:");},"#00FFFFFF","#26FFFFFF",12);
       more.ToolTip="Windows 设置";more.Height=more.Width=28;DockPanel.SetDock(more,System.Windows.Controls.Dock.Right);
       header.Children.Add(more);header.Children.Add(Skin.Label("控制中心",15,"#202124",true));stack.Children.Add(header);
       var radios=new UniformGrid{Columns=2,Rows=1,Margin=new Thickness(-4,0,-4,4)};
       Action wifi,bluetooth;
       radios.Children.Add(RadioTile(true,out wifi));radios.Children.Add(RadioTile(false,out bluetooth));stack.Children.Add(radios);
       var volume=new Level(true,volumeState);var brightness=new Level(false,brightnessState);
       stack.Children.Add(volume);stack.Children.Add(brightness);
       var actions=new UniformGrid{Columns=3,Rows=1,Margin=new Thickness(-3,9,-3,0)};
       actions.Children.Add(Shortcut("\uEC46","夜间模式",delegate{OpenSettings("ms-settings:nightlight");}));
       actions.Children.Add(Shortcut("\uE995","投屏",delegate{Dismiss();Shell.Keys(75);}));
       actions.Children.Add(Shortcut("\uE712","更多",delegate{Dismiss();Shell.Keys(65);}));
       stack.Children.Add(actions);

       refresh=delegate{volumeState.Read();brightnessState.Read();wifi();bluetooth();};
       return surface;
 }
 void OpenSettings(string url){
    Dismiss();
    try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
    catch{Shell.Keys(65);}
 }
 FrameworkElement Shortcut(string symbol,string name,Action run){
    var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
    var icon=Skin.Mark(symbol,14,"#333335");icon.Margin=new Thickness(0,0,5,0);row.Children.Add(icon);row.Children.Add(Skin.Label(name,12,"#303034",true));
    var button=Skin.Hit(row,run,"#9FFFFFFF","#F5FFFFFF",12);button.Height=36;button.Margin=new Thickness(3,0,3,0);
    button.BorderBrush=Brushes.White;button.BorderThickness=new Thickness(.7);
    return button;
 }
 FrameworkElement RadioTile(bool wifi,out Action start){
    string name=wifi?"Wi-Fi":"蓝牙",url=wifi?"ms-settings:network-wifi":"ms-settings:bluetooth";
    var sheet=new GlassPlate(17,false){Margin=new Thickness(4,0,4,0),Height=65,Background=Skin.Brush("#ADFFFFFF")};
    var split=new DockPanel{Margin=new Thickness(7,6,4,6)};sheet.Child=split;
    var more=Skin.Hit(Skin.Mark("\uE76C",11,"#6B6B70"),delegate{OpenSettings(url);},"#00FFFFFF","#20000000",10);
    more.Width=25;more.Height=36;more.ToolTip=wifi?"查看 Wi-Fi 网络":"查看蓝牙设备";
    DockPanel.SetDock(more,System.Windows.Controls.Dock.Right);split.Children.Add(more);
    var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    var glyph=Skin.Mark(wifi?"\uE701":"\uE702",17,"#343435");
    var disc=new Border{Width=33,Height=33,CornerRadius=new CornerRadius(17),Background=Skin.Brush("#18000000"),Child=glyph};
    row.Children.Add(disc);
    var text=new StackPanel{Margin=new Thickness(7,0,0,0),VerticalAlignment=VerticalAlignment.Center};
    text.Children.Add(Skin.Label(name,13,"#212124",true));
    var cache=wifi?wifiState:bluetoothState;
    var status=Skin.Label("",11,"#626266");text.Children.Add(status);row.Children.Add(text);
    Action display=delegate{
       int value=cache.DisplayValue;
       disc.Background=Skin.Brush(value==1?"#1679F7":"#16000000");
       glyph.Foreground=value==1?Brushes.White:Skin.Brush("#343436");
       status.Text=cache.Writing?"切换中":cache.Value==-2&&value>=0?(value==1?"上次开启":"上次关闭"):
          value==1?"已开启":value==0?"已关闭":value==-2?"读取中":"系统设置";
    };
    display();
    var toggle=Skin.Hit(row,delegate{
       if(cache.Writing||cache.Value==-2)return;
       if(cache.Value<0){OpenSettings(url);return;}
       cache.Write(cache.Value==0?1:0,delegate{
          if(sheet.IsVisible&&Window.GetWindow(sheet)==panel)OpenSettings(url);
       });
    },"#00FFFFFF","#0A000000",11);
    toggle.ToolTip="切换"+name;split.Children.Add(toggle);
    var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
    timer.Tick+=delegate{cache.Read();};start=delegate{timer.Start();cache.Read();};
    sheet.Loaded+=delegate{cache.Changed+=display;display();};
    sheet.Unloaded+=delegate{cache.Changed-=display;timer.Stop();};return sheet;
 }
 class Level:StackPanel {
    readonly QuickState cache;
    readonly TextBlock value=new TextBlock{Text="…",Foreground=Skin.Brush("#525258"),FontSize=12,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Right};
    readonly Border fill=new Border{CornerRadius=new CornerRadius(14),HorizontalAlignment=HorizontalAlignment.Left,Width=0,
       Background=new LinearGradientBrush(Color.FromRgb(255,255,255),Color.FromRgb(248,248,249),85)};
    readonly Grid track=new Grid{Height=26,Background=Brushes.Transparent};
    int current=-2,initial=-1,steps;
    public Level(bool sound,QuickState state){
       cache=state;Height=61;
       FontFamily font=new FontFamily("Microsoft YaHei UI");
       var top=new Grid{Height=26,Margin=new Thickness(3,3,3,0)};
       top.Children.Add(new TextBlock{Text=sound?"音量":"亮度",FontSize=13,FontFamily=font,FontWeight=FontWeights.SemiBold,Foreground=Skin.Brush("#28282B")});
       top.Children.Add(value);Children.Add(top);
       track.Children.Add(new Border{CornerRadius=new CornerRadius(14),Background=new SolidColorBrush(Color.FromArgb(52,45,45,50)),
           BorderBrush=new SolidColorBrush(Color.FromArgb(85,255,255,255)),BorderThickness=new Thickness(.8)});
       fill.BorderThickness=new Thickness(.8);fill.BorderBrush=Brushes.White;fill.Effect=Skin.Shadow(.14,4,1);
       track.Children.Add(fill);
       var symbol=new TextBlock{FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),Text=sound?"\uE767":"\uE706",
           Foreground=Skin.Brush("#313135"),VerticalAlignment=VerticalAlignment.Center,FontSize=15,Margin=new Thickness(8,0,0,0)};
       track.Children.Add(symbol);Children.Add(track);
       track.Cursor=Cursors.Hand;
       track.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
           if(current==-1){Shell.Keys(65);return;}
           track.CaptureMouse();Change(e.GetPosition(track).X);
       };
       track.MouseMove+=delegate(object sender,MouseEventArgs e){if(track.IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed)Change(e.GetPosition(track).X);};
       track.MouseLeftButtonUp+=delegate{track.ReleaseMouseCapture();};
       track.MouseWheel+=delegate(object sender,MouseWheelEventArgs e){
           int delta=Math.Sign(e.Delta)*2;
           if(current>=0)Set(current+delta);
           else if(current==-2)steps+=delta;
       };
       track.SizeChanged+=delegate{if(cache.DisplayValue>=0)Display(current);};
       ShowValue();
       Loaded+=delegate{cache.Changed+=ShowValue;ShowValue();};
       Unloaded+=delegate{cache.Changed-=ShowValue;};
    }
    void ShowValue(){
       int v=cache.Value;
       if(current==v&&v!=-2)return;
       Display(v);
       // Accept the first gesture even if the monitor is still responding.
       if(v>=0&&(initial>=0||steps!=0)){
          int target=(initial>=0?initial:v)+steps;
          initial=-1;steps=0;
          if(IsVisible)Set(target);
       }
    }
    void Display(int v){
        current=v;
        int shown=cache.DisplayValue;
        value.Text=shown==-2?"…":shown<0?"打开快速设置":shown+"%";
        fill.Width=Math.Max(0,track.ActualWidth*shown/100);
    }
    void Change(double x){
        int v=(int)Math.Round(100*x/Math.Max(1,track.ActualWidth));
        if(current>=0)Set(v);
        else if(current==-2){initial=Math.Max(0,Math.Min(100,v));steps=0;}
    }
    void Set(int v){
        cache.Write(Math.Max(0,Math.Min(100,v)));
    }
 }
 [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Devices{}
 [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Enumerator {void Skip();void Default(int flow,int role,out Device device);}
 [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Device {void Activate(ref Guid iid,int cls,IntPtr param,out Endpoint endpoint);}
 [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Endpoint {
    void Skip1();void Skip2();void Skip3();void Skip4();
    void Set(float level,ref Guid ctx);void Skip6();void Get(out float level);
    void Skip8();void Skip9();void Skip10();void Skip11();
    void Mute(int muted,ref Guid ctx);void Muted(out int mute);
 }
 static int Volume(int v){
    var devices=(Enumerator)new Devices();Device device=null;Endpoint endpoint=null;
    try{
       devices.Default(0,1,out device);
       Guid iid=typeof(Endpoint).GUID,ctx=Guid.Empty;
       device.Activate(ref iid,23,IntPtr.Zero,out endpoint);
       if(v>=0){endpoint.Set(v/100f,ref ctx);if(v>0)endpoint.Mute(0,ref ctx);return v;}
       float f;int muted;endpoint.Get(out f);endpoint.Muted(out muted);return muted!=0?0:(int)Math.Round(100*f);
    }finally{
       if(endpoint!=null)Marshal.ReleaseComObject(endpoint);
       if(device!=null)Marshal.ReleaseComObject(device);
       Marshal.ReleaseComObject(devices);
    }
 }
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Monitor {
    public IntPtr handle;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string name;
 }
 [DllImport("user32")] static extern IntPtr MonitorFromPoint(System.Drawing.Point point,int flags);
 [DllImport("dxva2")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h,out uint count);
 [DllImport("dxva2")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h,uint count,[Out]Monitor[] result);
 [DllImport("dxva2")] static extern bool DestroyPhysicalMonitors(uint n,Monitor[] items);
 [DllImport("dxva2")] static extern bool GetMonitorBrightness(IntPtr h,out uint min,out uint val,out uint max);
 [DllImport("dxva2")] static extern bool SetMonitorBrightness(IntPtr h,uint value);
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Display {
    public int bytes;
    [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
    [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string desc;
    public int flags;
    [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string id;
    [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string key;
 }
 [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevices(string name,uint i,ref Display item,uint flags);
 static int Brightness(int v,System.Drawing.Rectangle rect,ref string wmi){
    var h=MonitorFromPoint(new System.Drawing.Point(rect.Left+rect.Width/2,rect.Top+rect.Height/2),0);
    uint n,min,current,max;
    if(wmi==null&&h!=IntPtr.Zero&&GetNumberOfPhysicalMonitorsFromHMONITOR(h,out n)&&n==1){
        var list=new Monitor[n];
        if(GetPhysicalMonitorsFromHMONITOR(h,n,list))try{
           var handle=list[0].handle;
           if(GetMonitorBrightness(handle,out min,out current,out max)&&max>min){
              if(v<0)return (int)Math.Round(100.0*(current-min)/(max-min));
              return SetMonitorBrightness(handle,min+(uint)Math.Round(v*.01*(max-min)))?v:-1;
           }
        }finally{DestroyPhysicalMonitors(n,list);}
    }
    // Never send a failed external-monitor adjustment to the laptop panel.
    if(v>=0&&wmi==null)return -1;
    string prefix=null;
    if(v<0&&System.Windows.Forms.Screen.AllScreens.Length>1){
       var display=new Display{bytes=Marshal.SizeOf(typeof(Display))};
       var name=System.Windows.Forms.Screen.FromRectangle(rect).DeviceName;
       if(!EnumDisplayDevices(name,0,ref display,1)||String.IsNullOrEmpty(display.id))return -1;
       var tokens=display.id.Split('#');
       if(tokens.Length<3)return -1;
       prefix=@"DISPLAY\"+tokens[1]+@"\"+tokens[2];
    }
    using(var search=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM WmiMonitorBrightness"+(v<0?"":"Methods")+" WHERE Active=TRUE"))
    using(var results=search.Get()){
        foreach(ManagementObject obj in results)using(obj){
           string id=Convert.ToString(obj["InstanceName"]);
           if(v<0){
              if(prefix!=null&&!id.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
              wmi=id;return Convert.ToInt32(obj["CurrentBrightness"]);
           }
           if(!String.Equals(id,wmi,StringComparison.OrdinalIgnoreCase))continue;
           return Convert.ToUInt32(obj.InvokeMethod("WmiSetBrightness",new object[]{(uint)0,(byte)v}))==0?v:-1;
        }
    }
    return -1;
 }
}
