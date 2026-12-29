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
[assembly:System.Reflection.AssemblyVersion("1.2.11.0")]
[assembly:System.Reflection.AssemblyTitle("SunnyDock")]
[assembly:System.Reflection.AssemblyCompany("xudong7587")]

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
 const string secondaryBar="Shell_SecondaryTrayWnd";
 // A per-HWND marker lets /watch recover just the secondary bars we hid.
 // It disappears with the window if Explorer or the display is restarted.
 const string hiddenByDock="SunnyDock.HiddenSecondary.2026";
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr h,string key,IntPtr value);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h,string key);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h,string key);
 static void SetBars(string cls,bool visible){
   IntPtr h=IntPtr.Zero;
   for(int i=0;i<12;i++){
     h=FindWindowEx(IntPtr.Zero,h,cls,null);if(h==IntPtr.Zero)break;
     if(cls==secondaryBar&&visible){
        if(GetProp(h,hiddenByDock)!=IntPtr.Zero&&ShowWindowAsync(h,8))RemoveProp(h,hiddenByDock);
        continue;
     }
     if(IsWindowVisible(h)==visible)continue;
     if(cls==secondaryBar&&!SetProp(h,hiddenByDock,(IntPtr)1))continue;
     ShowWindowAsync(h,visible?8:0);
   }
 }
 public static void Bars(bool visible){
   if(StudioTesting||NativeMode)return;
   SetBars("Shell_TrayWnd",visible);
   if(visible||(!Looks.data.primaryOnly&&views.Count==screenCount))
      SetBars(secondaryBar,visible);
 }
 public static DispatcherTimer Repeat(int ms,Action a){
    var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};t.Tick+=delegate{a();};t.Start();return t;
 }
 public static void Later(int ms,Action a){DispatcherTimer t=null;t=Repeat(ms,delegate{t.Stop();a();});}
 static DateTime release;
 public static void Borrow(int duration){ release=DateTime.UtcNow.AddMilliseconds(duration);Bars(true); }
 public static void InitWindow(Window w,bool main){
    var handle=new WindowInteropHelper(w).Handle;
    int flags=NativeMode?(w is Dock?0x080000A0:0x80):0x08000080;
    SetWindowLongW(handle,-20,GetWindowLongW(handle,-20)|flags);
    if(main&&!StudioTesting&&!NativeMode){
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
 internal static bool NativeMode;
 static EventWaitHandle stop;
 static EventWaitHandle showMenu;
 static Mutex mutex;
 static bool owned,closing;
 internal static bool Quitting {get{return closing;}}
 public static List<Dock> views=new List<Dock>();
 public static List<TrayItem> tray=new List<TrayItem>();
 public static List<DockApp> apps=new List<DockApp>();
 public static void Log(string s){try{File.AppendAllText(Path.Combine(Dir,"dock.log"),DateTime.Now.ToString("s")+" "+s+Environment.NewLine);}catch{}}
 public static void Quit(){if(closing)return;closing=true;Bars(true);Application.Current.Shutdown();}
 static int lastCatalog=-1,lastPrograms,lastLooks,lastHidden;
 static List<TrayItem> lastTray;
 public static void Refresh(){if(!NativeMode)RefreshApps(false);}
 static void RefreshApps(bool periodic){
   DockApps.Scan(delegate(List<DockApp> found){
      if(closing)return;
      // A periodic scan still observes activation, grouping and HWND order.
      // Only bypass UI work if the theme, menu and both trays also match.
      int catalog=StartCatalog.LoadedVersion,programs=SunnyStart.CatalogRevision,hidden=DockTray.HiddenRevision;
      if(periodic&&catalog>=0&&lastCatalog==catalog&&lastPrograms==programs&&
         lastLooks==Looks.revision&&lastTray==tray&&lastHidden==hidden&&DockApps.SameApplications(apps,found)){
         foreach(var v in views)if(v.PopulatePending)v.Populate();
         return;
      }
      apps=found;
      LocalStudio.Initialize();
      foreach(var v in views)v.Populate();
      lastCatalog=catalog;lastPrograms=programs;lastLooks=Looks.revision;lastTray=tray;lastHidden=hidden;
   });
 }
 static string screens;
 static int screenGeneration,screenCount;
 internal static bool UseScreen(bool isPrimary,bool primaryOnly){
    return isPrimary||!primaryOnly;
 }
 internal static string DisplayHint(){
    if(!Looks.data.primaryOnly)return "每块屏幕独立显示 Dock";
    if(StudioTesting||Screen.AllScreens.Length<2)return "副屏沿用 Windows 设置";
    if(FindWindowEx(IntPtr.Zero,IntPtr.Zero,secondaryBar,null)!=IntPtr.Zero)
       return "副屏使用系统任务栏";
    try{
       var value=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","MMTaskbarEnabled",null);
       if(value is int&&(int)value==0)return "Windows 已关闭副屏任务栏";
    }catch{}
    return "未检测到副屏任务栏";
 }
 internal static void ChangeScreens(bool primaryOnly){
    Looks.data.primaryOnly=primaryOnly;
    Looks.Save();
    if(StudioTesting||!owned||closing)return;
    Arrange();
 }
 static bool SameScreen(Screen a,Screen b){
    return a.Primary==b.Primary&&a.DeviceName==b.DeviceName&&a.Bounds==b.Bounds;
 }
 static void AddScreen(Screen screen){
    var view=new Dock(screen);
    if(screen.Primary)views.Insert(0,view);else views.Add(view);
    view.Show();view.Position();view.Populate();
    if(!screen.Primary&&owned&&views.Count==screenCount&&DateTime.UtcNow>release)
       Bars(false);
 }
 static void Arrange(){
    var available=Screen.AllScreens;
    if(views.Count==screenCount&&screenCount>0){
       int matched=0;
       foreach(var s in available)if(UseScreen(s.Primary,Looks.data.primaryOnly)){
          bool exists=false;
          foreach(var v in views)if(SameScreen(v.screen,s)){exists=true;break;}
          if(!exists){matched=-1;break;}
          matched++;
       }
       if(matched==screenCount)return;
    }
    var all=available.Where(s=>UseScreen(s.Primary,Looks.data.primaryOnly))
        .OrderByDescending(s=>s.Primary).ToArray();
    string sig=string.Join(";",all.Select(s=>s.DeviceName+s.Bounds+s.Primary));
    if(sig==screens)return;
    int generation=++screenGeneration;
    screens=sig;screenCount=all.Length;
    // Release our native taskbar claims before retiring or replacing a Dock.
    if(Looks.data.primaryOnly||views.Any(v=>!all.Any(s=>SameScreen(v.screen,s))))
       SetBars(secondaryBar,true);
    foreach(var view in views.ToArray()){
       if(all.Any(s=>SameScreen(view.screen,s)))continue;
       // Closing the HWND also retires this monitor's work-area reservation.
       views.Remove(view);view.Close();
    }
    foreach(var s in all){
       if(views.Any(v=>SameScreen(v.screen,s)))continue;
       if(!s.Primary){
          // A second toggle or a display change can supersede queued work.
          Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
             if(!closing&&screenGeneration==generation)AddScreen(s);
          }));
       }else AddScreen(s);
    }
 }
 static bool loading;
 internal static async void UpdateTray(){
   if(loading||closing||Bar==IntPtr.Zero)return;
   loading=true;
   var ui=Dispatcher.CurrentDispatcher;
   List<TrayItem> data=null;
   try{data=await DockTray.GetAsync(false).ConfigureAwait(false);}
   catch(OperationCanceledException){}
   catch(Exception ex){Log("Tray: "+ex.Message);}
   // The first scan starts before Application.Run installs a UI synchronization context.
   if(ui.HasShutdownStarted)return;
   try{
      await ui.InvokeAsync(delegate{
        loading=false;
        if(closing||data==null)return;
        tray=data;
        foreach(var v in views)v.Populate();
      },DispatcherPriority.Background).Task.ConfigureAwait(false);
   }catch(OperationCanceledException){} // Dispatcher shut down with a refresh queued.
 }
 [STAThread] public static void Main(string[] args){
   if(StudioTesting){Environment.ExitCode=StudioTest.Run();return;}
   if(NativeTools.Dispatch(args))return;
   string themeId;
   if(!ThemeActivation.Parse(args,out themeId)){Environment.ExitCode=2;return;}
   var startup=Stopwatch.StartNew();
   Directory.CreateDirectory(Dir);
   const string stopName=@"Local\SunnyDock.Exit.2026";
   const string menuName=@"Local\SunnyDock.Start.2026";
   if(args.Length>0&&args[0]=="/watch"){
      try{using(var parent=Process.GetProcessById(int.Parse(args[1]))){if(parent.ProcessName=="SunnyDock")DockWorkArea.Watch(parent,uint.Parse(args[2]));}}catch{}
      Bars(true);return;
   }
   if(args.Contains("/exit")||args.Contains("/restore")){
      try{using(var e=EventWaitHandle.OpenExisting(stopName)){e.Set();}}catch{}
      Bars(true);return;
   }
   bool created;mutex=new Mutex(true,@"Local\SunnyDock.Main.2026",out created);
   if(!created){
      if(themeId!=null){Environment.ExitCode=ThemeActivation.Forward(themeId)?0:3;return;}
      if(args.Contains("/start"))try{using(var e=EventWaitHandle.OpenExisting(menuName)){e.Set();}}catch{}
      return;
   }
   try{
     stop=new EventWaitHandle(false,EventResetMode.AutoReset,stopName);
     showMenu=new EventWaitHandle(args.Contains("/start"),EventResetMode.AutoReset,menuName);
     var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
     app.DispatcherUnhandledException+=delegate(object o,DispatcherUnhandledExceptionEventArgs e){Log(e.Exception.ToString());e.Handled=true;Quit();};
     Looks.Load();
     Looks.LoadBundledIcons();
     if(args.Contains("/preview")){
        apps=DockApps.Get();tray=DockTray.Get(false);
        var v=new Dock(Screen.PrimaryScreen);v.Opacity=0;v.Show();v.Position();v.Populate();
        for(int i=0;i<3;i++){Looks.data.mode=i;v.Coat();v.Export(Path.Combine(Path.GetDirectoryName(Exe),"preview-"+i+".png"));}
        v.Close();return;
     }
     // Shell extensions and Explorer automation can take seconds at sign-in.
     // Bring up the working Dock and its recovery path independently of them.
     Refresh();
     UpdateTray();
     Arrange();
     if(views.Count==0||views.Any(w=>!w.IsVisible||w.ActualWidth<100))throw new Exception("No usable screen");
     var guard=Process.Start(new ProcessStartInfo(Exe,"/watch "+Process.GetCurrentProcess().Id+" "+DockWorkArea.OwnerThread){UseShellExecute=false,CreateNoWindow=true});
     if(guard==null||guard.HasExited)throw new Exception("Watchdog unavailable");
     owned=true;
     app.Exit+=delegate{QuotaFace.Pause();Bars(true);};
     Bars(false);
     var startKey=new StartKey(app.Dispatcher,delegate{
        if(closing)return;
        var dock=views.FirstOrDefault(d=>d.IsVisible&&d.IsMouseOver)??views.FirstOrDefault(d=>d.IsVisible);
        if(dock!=null)dock.ToggleStart();
     }){Enabled=true};
     app.Exit+=delegate{startKey.Dispose();};
     var minimize=new MinimizeMotion();
     app.Exit+=delegate{minimize.Dispose();};
     var rendering=new IdleRendering();
     app.Exit+=delegate{rendering.Dispose();};
     Later(2200,async delegate{await rendering.Start();});
     Later(80,delegate{StartPrograms.Watch();StartCatalog.Snapshot();SunnyStart.Preload();});
     var themes=new ThemeActivation(app.Dispatcher);
     app.Exit+=delegate{themes.Dispose();};
     if(themeId!=null)app.Startup+=async delegate{await themes.ApplyAsync(themeId);};
     app.Exit+=delegate{StartPrograms.Stop();};
     // Explorer may still be starting. Retry without briefly exposing its bar.
     Later(1600,UpdateTray);
     Later(5400,UpdateTray);
     Microsoft.Win32.SystemEvents.SessionSwitch+=delegate(object sender,Microsoft.Win32.SessionSwitchEventArgs e){
        if(e.Reason==Microsoft.Win32.SessionSwitchReason.SessionUnlock)
            app.Dispatcher.BeginInvoke(new Action(delegate{Later(260,UpdateTray);}));
     };
     int n=0;
     Repeat(350,delegate{
        if(stop.WaitOne(0)){Quit();return;}
        if(closing)return;
        if(guard.HasExited){Quit();return;}
        if(n%4==3){Arrange();RefreshApps(true);rendering.Poll();}
        if(showMenu.WaitOne(0)&&views.Count>0)views[0].ToggleStart();
        if(n%45==44)UpdateTray();
        foreach(var v in views)v.Tick();
        startKey.Enabled=views.Any(v=>v.IsVisible)&&DateTime.UtcNow>release;
        if(!closing && DateTime.UtcNow>release)Bars(false);
        n++;
     });
     Log("Ready displays="+Screen.AllScreens.Length+" primary_ms="+startup.ElapsedMilliseconds);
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
   finally{if(owned)Bars(true);mutex.ReleaseMutex();DockTray.Stop();}
 }
}
public partial class Looks {
 public const int MinScale=70, MaxScale=300;
 public int mode=0;
 public int startAppearance=0; // 0 glass, 1 dark, 2 light
 public const int MinIconSize=24, MaxIconSize=52;
 // Missing fields in an older profile retain their historical values.
 // Apply the current design only on first run or explicit reset.
 public int scale=100,iconSize=40,spacing=12,bottomGap=3;
 public bool primaryOnly=false;
 // null selects automatic contrast. Existing true/false preferences survive upgrades.
 public bool? whiteDivider;
 public Dictionary<string,bool> widgetThemes=new Dictionary<string,bool>();
 public List<string> rightOrder=new List<string>();
 public bool frames=true;
 public int clock=0,date=0;
 public List<string> order=new List<string>();
 public Dictionary<string,string> art=new Dictionary<string,string>();
 public static int revision;
 public static void Update(){
    revision++;Save();
    foreach(var view in Shell.views)view.Populate();
 }
 public Finish[] styles={Preset(0),Preset(1),Preset(2)};
 internal void ResetLayout(){
    scale=163;iconSize=42;spacing=8;bottomGap=4;whiteDivider=true;
    rightOrder=new List<string>{"up","control","cw","clock","date"};
 }
 internal static Looks NewDesign(){
    var design=new Looks{primaryOnly=true,clock=2,date=2,manualWidgetGlass=true,widgetGlass=WidgetPreset(),quotaStyle=0};
    design.ResetLayout();
    design.ResetFavoriteSpacing();
    foreach(string id in new[]{"up","control","clock","date"})
        design.widgetThemes[id]=false;
    return design;
 }
 public static Finish Preset(int n){
   if(n==1)return new Finish{opacity=56,frost=84,highlight=52,shadow=36,refraction=20,radius=15};
   if(n==2)return new Finish{opacity=30,frost=48,highlight=68,shadow=42,refraction=52,radius=15};
   return new Finish{opacity=8,frost=0,highlight=33,shadow=12,refraction=10,radius=15};
 }
 public static Looks data=NewDesign();
 public static Finish Now {get{return data.styles[data.mode];}}
 static string path=Path.Combine(Shell.Dir,"glass.json");
 internal const string PreviousChevron="sunny-482b1250f80a317131f606e79b6fd62ac33225eb6a8d80137470d3bccc5578ad.png";
 internal static void LoadBundledIcons(bool persist=true){
    string original;
    bool fresh=!File.Exists(path);
    // Keep user-assigned and explicitly cleared icons intact on upgrade.
    if(!fresh&&(!data.art.TryGetValue("up",out original)||original!=PreviousChevron))return;
    try{
       string directory=Path.Combine(Shell.Dir,"icons");
       var starter=Path.Combine(directory,"index.json");
       if(!File.Exists(starter))return;
       var bundle=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(starter));
       if(fresh){data.art=bundle;if(persist)Save();return;}
       string arrow;
       if(bundle.TryGetValue("up",out arrow)&&File.Exists(Path.Combine(directory,arrow)))data.art["up"]=arrow;
    }catch(Exception e){Shell.Log("Icon bundle: "+e.GetType().Name);}
 }
 public static void Load(){
   bool fresh=true;
   try{
     var v=new JavaScriptSerializer().Deserialize<Looks>(File.ReadAllText(path));
     if(v.mode>=0&&v.mode<3&&v.styles.Length==3&&v.styles.All(f=>f!=null)&&v.order!=null&&v.art!=null){
        if(v.rightOrder==null)v.rightOrder=new List<string>();
        if(v.widgetThemes==null)v.widgetThemes=new Dictionary<string,bool>();
        v.scale=Math.Min(MaxScale,Math.Max(MinScale,v.scale));
        v.spacing=Math.Max(2,Math.Min(26,v.spacing));
        v.iconSize=Math.Max(MinIconSize,Math.Min(MaxIconSize,v.iconSize));
        data=v;fresh=false;
     }
   }catch{}
   if(fresh)data=NewDesign();
   InitStartGlass(fresh);
   data.InitWidgets();
   if(Shell.NativeMode)LocalStudio.TrackTray(data);
 }
 public static void Save(){
    try{
      if(Shell.NativeMode){LocalStudio.SaveProfile();return;}
      var next=path+".tmp";
      File.WriteAllText(next,new JavaScriptSerializer().Serialize(data));
      if(File.Exists(path))File.Replace(next,path,null);else File.Move(next,path);
    }catch(Exception ex){Shell.Log("Settings: "+ex.Message);}
 }
 public static void Apply(){foreach(var d in Shell.views)d.Coat();Save();}
}
