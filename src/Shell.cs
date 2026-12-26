using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using Screen=System.Windows.Forms.Screen;
using Forms=System.Windows.Forms;
using System.Text;

public static class Shell {
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p,IntPtr after,string cls,string title);
 [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h,int state);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out System.Drawing.Rectangle rect);
 [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int GetClassNameW(IntPtr h,StringBuilder name,int size);
 [DllImport("user32.dll")] static extern void keybd_event(byte code,byte scan,int flags,UIntPtr extra);
 [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h,int i);
 [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h,int i,int v);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 public static bool Full(Screen scr){
    var h=GetForegroundWindow();
    var c=new StringBuilder(120); GetClassNameW(h,c,120);
    if(c.Length==0||new[]{"Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd","Windows.UI.Core.CoreWindow","XamlExplorerHostIslandWindow","LockAppHostFrameWindow","ApplicationFrameWindow"}.Contains(c.ToString()))return false;
    System.Drawing.Rectangle r; var b=scr.Bounds;
    return GetWindowRect(h,out r)&&r.Left<=b.Left&&r.Top<=b.Top&&r.Width>=b.Right&&r.Height>=b.Bottom && r.Left>=b.Left-2&&r.Top>=b.Top-2;
 }
 public static void Keys(byte k){
   if(k==0)return;
   keybd_event(0x5B,0,1,UIntPtr.Zero);
   keybd_event(k,0,0,UIntPtr.Zero);keybd_event(k,0,2,UIntPtr.Zero);
   keybd_event(0x5B,0,3,UIntPtr.Zero);
 }
 public static IntPtr Bar {get{return FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);}}
 public static void Bars(bool visible){
   foreach(var cls in new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd"}){
     IntPtr h=IntPtr.Zero;
     for(int i=0;i<12;i++){
       h=FindWindowEx(IntPtr.Zero,h,cls,null); if(h==IntPtr.Zero)break;
       if(IsWindowVisible(h)!=visible)ShowWindowAsync(h,visible?8:0);
     }
   }
 }
 public static DispatcherTimer Repeat(int ms,Action a){
    var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};t.Tick+=delegate{a();};t.Start();return t;
 }
 public static void Later(int ms,Action a){DispatcherTimer t=null;t=Repeat(ms,delegate{t.Stop();a();});}
 static DateTime release;
 public static void Borrow(int duration){ release=DateTime.UtcNow.AddMilliseconds(duration);Bars(true); }
 public static void InitWindow(Window w,bool main){
    var handle=new WindowInteropHelper(w).Handle;
    SetWindowLongW(handle,-20,GetWindowLongW(handle,-20)|0x08000080);
    if(main){
      RegisterHotKey(handle,11,0x4003,0x7B);
      HwndSource.FromHwnd(handle).AddHook(delegate(IntPtr h,int m,IntPtr wp,IntPtr lp,ref bool hit){
       if(m==0x312&&wp.ToInt32()==11){hit=true;Later(5,Quit);}
       return IntPtr.Zero;
      });
    }
 }
 // Resolve before any type caches a settings or asset path. A test process
 // must not even open the production profile, mutex, or exit event.
 internal static readonly bool StudioTesting=Environment.GetCommandLineArgs().Skip(1).Contains("/studioTest",StringComparer.OrdinalIgnoreCase);
 public static string Dir=StudioTesting
    ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-data","studio-"+Guid.NewGuid().ToString("N"))
    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SunnyDock");
 public static string Exe=Process.GetCurrentProcess().MainModule.FileName;
 static EventWaitHandle stop;
 static EventWaitHandle showMenu;
 static Mutex mutex;
 static bool owned,closing;
 public static List<Dock> views=new List<Dock>();
 public static List<TrayItem> tray=new List<TrayItem>();
 public static List<DockApp> apps=new List<DockApp>();
 public static void Log(string s){try{File.AppendAllText(Path.Combine(Dir,"dock.log"),DateTime.Now.ToString("s")+" "+s+Environment.NewLine);}catch{}}
 public static void Quit(){if(closing)return;closing=true;Bars(true);Application.Current.Shutdown();}
 public static void Refresh(){
   apps=DockApps.Get();foreach(var v in views)v.Populate();LocalStudio.Initialize();
 }
 static string screens;
 static void Arrange(){
    var all=Screen.AllScreens.OrderByDescending(s=>s.Primary).ToArray();
    string sig=string.Join(";",all.Select(s=>s.Bounds.ToString()));
    if(sig==screens)return;
    Bars(true);
    foreach(var v in views)v.Close();
    views.Clear();
    foreach(var s in all){
       var v=new Dock(s);views.Add(v);v.Show();v.Position();v.Populate();
    }
    screens=sig;
 }
 static volatile bool loading;
 static void UpdateTray(){
   if(loading)return; loading=true;
   var t=new Thread(delegate(){
      try{var data=DockTray.Get(false);Application.Current.Dispatcher.BeginInvoke(new Action(delegate{tray=data;}));}
      catch{}finally{loading=false;}
   });t.IsBackground=true;t.SetApartmentState(ApartmentState.STA);t.Start();
 }
 [STAThread] public static void Main(string[] args){
   if(StudioTesting){Environment.ExitCode=StudioTest.Run();return;}
   Directory.CreateDirectory(Dir);
   const string stopName=@"Local\SunnyDock.Exit.2026";
   const string menuName=@"Local\SunnyDock.Start.2026";
   if(args.Length>0&&args[0]=="/watch"){
      try{using(var parent=Process.GetProcessById(int.Parse(args[1]))){if(parent.ProcessName=="SunnyDock")DockWorkArea.Watch(parent);}}catch{}
      Bars(true);return;
   }
   if(args.Contains("/exit")||args.Contains("/restore")){
      try{using(var e=EventWaitHandle.OpenExisting(stopName)){e.Set();}}catch{}
      Bars(true);return;
   }
   bool created;mutex=new Mutex(true,@"Local\SunnyDock.Main.2026",out created);
   if(!created){
      if(args.Contains("/start"))try{using(var e=EventWaitHandle.OpenExisting(menuName)){e.Set();}}catch{}
      return;
   }
   try{
     stop=new EventWaitHandle(false,EventResetMode.AutoReset,stopName);
     showMenu=new EventWaitHandle(args.Contains("/start"),EventResetMode.AutoReset,menuName);
     var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
     app.DispatcherUnhandledException+=delegate(object o,DispatcherUnhandledExceptionEventArgs e){Log(e.Exception.ToString());e.Handled=true;Quit();};
     Looks.Load();
     var starter=Path.Combine(Dir,"icons","index.json");
     if(!File.Exists(Path.Combine(Dir,"glass.json"))&&File.Exists(starter)){
        try{
            Looks.data.art=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(starter));
            Looks.Save();
        }catch{Looks.data.art=new Dictionary<string,string>();}
     }
     StartCatalog.Snapshot();apps=DockApps.Get();
     if(Bar!=IntPtr.Zero)tray=DockTray.Get(false);
     if(tray.Count==0 || tray.Any(t=>t.Icon==null))Microsoft.Win32.SystemEvents.SessionSwitch+=delegate(object sender,Microsoft.Win32.SessionSwitchEventArgs e){
        if(e.Reason==Microsoft.Win32.SessionSwitchReason.SessionUnlock)
            app.Dispatcher.BeginInvoke(new Action(delegate{Borrow(640);Later(260,UpdateTray);}));
     };
     if(args.Contains("/preview")){
        var v=new Dock(Screen.PrimaryScreen);v.Opacity=0;v.Show();v.Position();v.Populate();
        for(int i=0;i<3;i++){Looks.data.mode=i;v.Coat();v.Export(Path.Combine(Path.GetDirectoryName(Exe),"preview-"+i+".png"));}
        v.Close();return;
     }
     Arrange();
     Later(900,SunnyStart.Preload);
     if(views.Count==0||views.Any(w=>!w.IsVisible||w.ActualWidth<100))throw new Exception("No usable screen");
     var guard=Process.Start(new ProcessStartInfo(Exe,"/watch "+Process.GetCurrentProcess().Id){UseShellExecute=false,CreateNoWindow=true});
     if(guard==null||guard.HasExited)throw new Exception("Watchdog unavailable");
     owned=true;
     app.Exit+=delegate{Bars(true);};
     int n=0;
     Repeat(350,delegate{
        if(stop.WaitOne(0)){Quit();return;}
        if(closing)return;
        if(guard.HasExited){Quit();return;}
        if(n%4==0){Arrange();Refresh();}
        if(showMenu.WaitOne(0)&&views.Count>0)views[0].ToggleStart();
        if(n%45==44)UpdateTray();
        foreach(var v in views)v.Tick();
        if(!closing && DateTime.UtcNow>release)Bars(false);
        n++;
     });
     Log("Ready screens="+views.Count+" apps="+apps.Count+" tray="+tray.Count);
     if(args.Contains("/studio"))Later(450,delegate{LocalStudio.Show("win");});
     if(args.Contains("/areaTest")){
        int saved=Looks.data.scale;
        Action measure=delegate{foreach(var w in views)Log("WorkArea "+w.DescribeArea());};
        Action<int> setSize=delegate(int size){Looks.data.scale=size;foreach(var w in views)w.Coat();};
        Later(800,delegate{setSize(127);});
        Later(1800,delegate{measure();setSize(85);});
        Later(2700,delegate{measure();setSize(saved);});
        Later(3600,measure);
     }
     if(args.Contains("/verify"))Later(2300,delegate{
       // A live backdrop can contain other apps. Never persist it on startup.
       foreach(var w in views)Log("WorkArea "+w.DescribeArea());
       Log("Taskbar visible="+IsWindowVisible(Bar)+" Dock="+string.Join(",",views.Select(v=>v.IsVisible.ToString()))+" width="+views[0].ActualWidth);
     });
     app.Run();
   }catch(Exception e){Log(e.ToString());}
   finally{if(owned)Bars(true);mutex.ReleaseMutex();}
 }
}
public class Looks {
 public const int MinScale=70, MaxScale=300;
 public int mode=0;
 public int startAppearance=0; // 0 follows the Dock, 1 dark, 2 light
 public int scale=100,spacing=12,bottomGap=3;
 public bool whiteDivider=false;
 public List<string> rightOrder=new List<string>();
 public bool frames=true;
 public int clock=0,date=0;
 public List<string> order=new List<string>();
 public Dictionary<string,string> art=new Dictionary<string,string>();
 public static int revision;
 public static void Update(){revision++;Save();Shell.Refresh();}
 public Finish[] styles={Preset(0),Preset(1),Preset(2)};
 public static Finish Preset(int n){
   if(n==1)return new Finish{opacity=56,frost=84,highlight=52,shadow=36,refraction=20,radius=22};
   if(n==2)return new Finish{opacity=30,frost=48,highlight=68,shadow=42,refraction=52,radius=22};
   return new Finish{opacity=26,frost=55,highlight=40,shadow=38,refraction=48,radius=14};
 }
 public static Looks data=new Looks();
 public static Finish Now {get{return data.styles[data.mode];}}
 static string path=Path.Combine(Shell.Dir,"glass.json");
 public static void Load(){try{var v=new JavaScriptSerializer().Deserialize<Looks>(File.ReadAllText(path));if(v.mode>=0&&v.mode<3&&v.styles.Length==3&&v.styles.All(f=>f!=null)&&v.order!=null&&v.art!=null){data=v;if(data.rightOrder==null)data.rightOrder=new List<string>();data.scale=Math.Min(MaxScale,Math.Max(MinScale,data.scale));data.spacing=Math.Max(2,Math.Min(26,data.spacing));}}catch{}}
 public static void Save(){
    try{
      var next=path+".tmp";
      File.WriteAllText(next,new JavaScriptSerializer().Serialize(data));
      if(File.Exists(path))File.Replace(next,path,null);else File.Move(next,path);
    }catch(Exception ex){Shell.Log("Settings: "+ex.Message);}
 }
 public static void Apply(){foreach(var d in Shell.views)d.Coat();Save();}
}
