using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public class DockApp {
    public string Key,Name;
    public ImageSource Icon;
    public bool Pinned,Active;
    public List<IntPtr> Windows=new List<IntPtr>();
    internal string Path;
    internal StartProgram Program;
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h,int cmd);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32")] static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder b,int c);
    public string Title(IntPtr h){var b=new StringBuilder(512);GetWindowText(h,b,b.Capacity);return b.ToString();}
    public void Activate(IntPtr h){
        if(!IsWindow(h))return;
        Dock.ResumeSettings(h);
        if(IsIconic(h)&&MinimizeMotion.TryRestore(h))return;
        ActivateWindow(h);
    }
    internal static void ActivateWindow(IntPtr h){
        if(!IsWindow(h))return;
        if(IsIconic(h))ShowWindowAsync(h,Shell.StudioTesting?4:9);
        if(!Shell.StudioTesting)SetForegroundWindow(h);
    }
    public void Click(){
        Windows.RemoveAll(h=>!IsWindow(h));
        if(Windows.Count==0)NewInstance();
        else if(Active && Windows.Count==1 && !IsIconic(Windows[0])&&!Dock.ResumeSettings(Windows[0])){
            if(!MinimizeMotion.TryMinimize(Windows[0]))ShowWindowAsync(Windows[0],6);
        }
        else Activate(Windows[Active && Windows.Count>1 ? Windows.Count-1 : 0]);
    }
    public void NewInstance(){
        if(Program!=null){Program.Launch();return;}
        if(String.Equals(Key,Shell.Exe,StringComparison.OrdinalIgnoreCase)){Dock.Configure();return;}
        try{
            var item=Path.StartsWith(DockApps.Prefix,StringComparison.OrdinalIgnoreCase)
                ? new ProcessStartInfo("explorer.exe",Path) : new ProcessStartInfo(Path);
            item.UseShellExecute=true;
            using(var p=Process.Start(item)){}
        }catch{if(Windows.Count>0)Activate(Windows[0]);}
    }
    public void TogglePin(){DockApps.Toggle(this);}
    public void CloseWindows(){
        foreach(var h in Windows)if(IsWindow(h))PostMessage(h,16,IntPtr.Zero,IntPtr.Zero);
        Shell.Later(180,Shell.Refresh);
    }
}

public static partial class DockApps {
    internal const string Prefix=@"shell:AppsFolder\";
    static readonly string Store=Path.Combine(Shell.Dir,"pins.json");
    static readonly int Own=Process.GetCurrentProcess().Id;
    static List<string> pins;
    static List<string> order=new List<string>();
    static readonly Dictionary<string,ImageSource> icons=new Dictionary<string,ImageSource>();
    static readonly Dictionary<string,string> links=new Dictionary<string,string>();
    static readonly Dictionary<string,string> names=new Dictionary<string,string>();
    delegate bool Callback(IntPtr hwnd,IntPtr param);
    [DllImport("user32")] static extern bool EnumWindows(Callback cb,IntPtr p);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr parent,Callback cb,IntPtr p);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h,int cmd);
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr h,int i);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder b,int len);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int v,int n);
    [DllImport("kernel32")] static extern IntPtr OpenProcess(int flags,bool inherit,int pid);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h,int flags,StringBuilder b,ref int n);
    [DllImport("kernel32",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int GetApplicationUserModelId(IntPtr h,ref int n,StringBuilder b);
    [StructLayout(LayoutKind.Sequential)] struct Size{public int cx,cy;}
    [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Factory{[PreserveSig]int GetImage(Size size,uint flags,out IntPtr bmp);}
    [DllImport("shell32",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int SHCreateItemFromParsingName(string s,IntPtr ctx,ref Guid guid,[MarshalAs(UnmanagedType.Interface)]out Factory factory);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    static ImageSource Image(string path){
        ImageSource image;
        if(icons.TryGetValue(path,out image))return image;
        Factory factory=null; IntPtr bmp=IntPtr.Zero;
        try{
            var guid=typeof(Factory).GUID;
            if(SHCreateItemFromParsingName(path,IntPtr.Zero,ref guid,out factory)==0 && factory.GetImage(new Size{cx=96,cy=96},4,out bmp)==0){
                var src=Imaging.CreateBitmapSourceFromHBitmap(bmp,IntPtr.Zero,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                src.Freeze(); image=src;
            }
        }catch{}finally{
            if(bmp!=IntPtr.Zero)DeleteObject(bmp);
            if(factory!=null)Marshal.ReleaseComObject(factory);
        }
        if(image==null)try{
            using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(path)??(System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone()){
                image=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());image.Freeze();
            }
        }catch{}
        if(icons.Count>200)icons.Clear();
        return icons[path]=image;
    }
    static string Key(string p){
        string target;
        lock(links)if(links.TryGetValue(p,out target))return target;
        target=p;
        if(p.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
            object shell=null,shortcut=null;
            try{
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                shortcut=shell.GetType().InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{p});
                var t=(string)shortcut.GetType().InvokeMember("TargetPath",System.Reflection.BindingFlags.GetProperty,null,shortcut,null);
                if(!String.IsNullOrEmpty(t))target=t;
            }catch{}finally{
                if(shortcut!=null)Marshal.ReleaseComObject(shortcut);
                if(shell!=null)Marshal.ReleaseComObject(shell);
            }
        }
        lock(links)return links[p]=target.ToLowerInvariant();
    }
    static string Label(string path){
        if(names.ContainsKey(path))return names[path];
        string s=Path.GetFileNameWithoutExtension(path);
        if(path.StartsWith(Prefix))s=path.Substring(Prefix.Length).Split('_')[0].Split('.').Last();
        else if(s.Equals("explorer",StringComparison.OrdinalIgnoreCase))s="文件资源管理器";
        else if(s.Equals("Weixin",StringComparison.OrdinalIgnoreCase))s="微信";
        else if(path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))try{
            var desc=FileVersionInfo.GetVersionInfo(path).FileDescription;
            if(!String.IsNullOrWhiteSpace(desc))s=desc;
        }catch{}
        return names[path]=s;
    }
    static void Init(){
        if(pins!=null)return;
        try{pins=new JavaScriptSerializer().Deserialize<List<string>>(File.ReadAllText(Store));if(pins!=null){pins.RemoveAll(String.IsNullOrWhiteSpace);return;}}catch{}
        pins=DefaultPins();
        Save();
    }
    static List<string> DefaultPins(){
        string bar=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        var result=new List<string>{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")};
        foreach(var link in new[]{"Microsoft Edge.lnk","微信.lnk"})if(File.Exists(Path.Combine(bar,link)))result.Add(Path.Combine(bar,link));
        return result;
    }
    static int pinVersion;
    static bool Save(){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(Store));
            var temp=Store+".tmp";
            File.WriteAllText(temp,new JavaScriptSerializer().Serialize(pins));
            if(File.Exists(Store))File.Replace(temp,Store,null);else File.Move(temp,Store);
            pinVersion++;
            return true;
        }catch(Exception ex){Shell.Log("Dock pins: "+ex.GetType().Name);return false;}
    }
    internal static void Toggle(DockApp a){
        Init();
        ChangePin(a.Key,a.Path,!a.Pinned);
    }
    public static void PinFile(string path){
        Init();
        if(File.Exists(path)||Directory.Exists(path))ChangePin(PinKey(path),path,true);
    }
    // Share metadata across windows of the same application only while
    // enumerating. A later scan must handle PID reuse and changed app IDs.
    static string ProcessPath(Dictionary<int,string> paths,int pid){
        string path;
        if(!paths.TryGetValue(pid,out path))paths[pid]=path=ReadProcessPath(pid);
        return path;
    }
    static string ReadProcessPath(int pid){
        IntPtr handle=OpenProcess(4096,false,pid);
        if(handle==IntPtr.Zero)return null;
        try{
            int n=1024;var b=new StringBuilder(n);
            if(GetApplicationUserModelId(handle,ref n,b)==0 && b.ToString().Contains("!"))return Prefix+b;
            n=b.Capacity;b.Clear();
            return QueryFullProcessImageName(handle,0,b,ref n)?b.ToString():null;
        }finally{CloseHandle(handle);}
    }
    // Resolve the user's order at dispatch time. A slow scan may have started
    // before a drop, or added/removed windows while the pointer was captured.
    static List<DockApp> CurrentOrder(List<DockApp> apps){
        var preferred=Looks.data.order;
        if(preferred.Count==0||apps.Count<2)return apps;
        var byKey=apps.ToDictionary(app=>app.Key);
        return preferred.Where(k=>k!=null&&byKey.ContainsKey(k)).Select(k=>byKey[k])
            .Concat(apps).Distinct().ToList();
    }
    public static void SortApps(List<DockApp> list,int from,int to){
        if(from<0||to<0||from>=list.Count||to>=list.Count||from==to)return;
        var keys=list.Select(a=>a.Key).ToList();
        string key=keys[from];keys.RemoveAt(from);keys.Insert(to,key);
        RememberOrder(keys);
    }
    static void RememberOrder(List<string> keys){
        var current=new HashSet<string>(keys);
        var after=Looks.data.order.Where(s=>!current.Contains(s)).Take(200);
        Looks.data.order=keys.Concat(after).ToList();
        Shell.apps=CurrentOrder(Shell.apps);
    }
    // Resolve shortcuts, icons and process metadata on one persistent STA.
    // Snapshot inputs for the worker and coalesce requests while it is busy.
    // The UI still receives each completed scan, even under sustained load.
    static Dispatcher worker;
    static bool scanning;
    static Action<List<DockApp>> pending;
    internal static bool SameApplications(List<DockApp> current,List<DockApp> next){
        if(current.Count!=next.Count)return false;
        for(int i=0;i<current.Count;i++){
            var a=current[i];var b=next[i];
            if(a.Key!=b.Key||a.Path!=b.Path||a.Name!=b.Name||a.Pinned!=b.Pinned||
                a.Active!=b.Active||a.Icon!=b.Icon||a.Program!=b.Program||
                a.Windows.Count!=b.Windows.Count)return false;
            for(int j=0;j<a.Windows.Count;j++)if(a.Windows[j]!=b.Windows[j])return false;
        }
        return true;
    }
    // Our own window can reserve or release its slot without waiting for
    // the shell scan. Never remove a pin, a studio or a second window.
    internal static void SettingsChanged(IntPtr window,bool opening){
        if(Shell.Quitting||Shell.views.Count==0||window==IntPtr.Zero||LocalStudio.Handle!=IntPtr.Zero)return;
        string key=Key(Shell.Exe);
        var current=Shell.apps.FirstOrDefault(a=>a.Key==key);
        if(opening){
            if(current!=null)return;
            var own=new DockApp{Key=key,Path=Shell.Exe,Name="SunnyDock 设置",Icon=Settings.Logo,Active=true};
            own.Windows.Add(window);
            Shell.apps=CurrentOrder(Shell.apps.Concat(new[]{own}).ToList());
        }else{
            if(current==null||current.Pinned||current.Windows.Count!=1||current.Windows[0]!=window)return;
            Shell.apps=Shell.apps.Where(a=>a!=current).ToList();
        }
        foreach(var view in Shell.views)view.Populate();
    }
    public static void Scan(Action<List<DockApp>> apply){
        if(scanning){pending=apply;return;}
        Init();
        var pinned=pins.ToArray();
        var launchers=menuPrograms;
        int version=pinVersion;
        var settings=Dock.ListedSettingsHandle;
        var studio=LocalStudio.Handle;
        var ui=Dispatcher.CurrentDispatcher;
        scanning=true;
        Action scan=delegate{
            List<DockApp> result=null;
            try{result=Read(pinned,settings,studio,launchers);}
            catch(Exception ex){Shell.Log("Applications: "+ex.Message);}
            if(!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                scanning=false;
                var next=pending;pending=null;
                // A completed background scan must never undo a more recent drop.
                if(version!=pinVersion||launchers!=menuPrograms||settings!=Dock.ListedSettingsHandle||studio!=LocalStudio.Handle){
                    Scan(next??apply);return;
                }
                if(result!=null)apply(CurrentOrder(result));
                if(next!=null)Scan(next);
            }));
        };
        if(worker!=null){worker.BeginInvoke(scan);return;}
        var thread=new Thread(delegate(){
            worker=Dispatcher.CurrentDispatcher;
            worker.BeginInvoke(scan);
            Dispatcher.Run();
        }){IsBackground=true,Name="SunnyDock.Applications",Priority=ThreadPriority.BelowNormal};
        ui.ShutdownStarted+=delegate{
            var loop=worker;
            if(loop!=null)loop.BeginInvokeShutdown(DispatcherPriority.Send);
        };
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
    }
    public static List<DockApp> Get(){
        Init();
        return CurrentOrder(Read(pins.ToArray(),Dock.SettingsHandle,LocalStudio.Handle,menuPrograms));
    }
    static List<DockApp> Read(string[] pinned,IntPtr settings,IntPtr studio,Dictionary<string,StartProgram> launchers){
        var all=new Dictionary<string,DockApp>();
        var sorted=new List<string>();
        foreach(string path in pinned)try{
            var app=PinnedApp(path,launchers);
            var k=app.Key;if(all.ContainsKey(k))continue;
            all[k]=app;
            sorted.Add(k);
        }catch{}
        var fg=GetForegroundWindow();
        var added=new List<string>();
        // Include only settings and the local studio from our process. Dock surfaces,
        // preview popups and the watchdog must never become running apps.
        string ownKey=Key(Shell.Exe);
        DockApp ownApp;
        if(all.TryGetValue(ownKey,out ownApp)||settings!=IntPtr.Zero||studio!=IntPtr.Zero){
            if(ownApp==null){
                ownApp=new DockApp{Key=ownKey,Path=Shell.Exe};
                all.Add(ownKey,ownApp);added.Add(ownKey);
            }
            ownApp.Name="SunnyDock 设置";ownApp.Icon=Settings.Logo;
            if(settings!=IntPtr.Zero){
                ownApp.Active=settings==fg;
                ownApp.Windows.Add(settings);
            }
            if(studio!=IntPtr.Zero){
                ownApp.Name=settings==IntPtr.Zero?"SunnyDock 主题工作室":"SunnyDock";
                ownApp.Active|=studio==fg;ownApp.Windows.Add(studio);
            }
        }
        var paths=new Dictionary<int,string>();
        var cls=new StringBuilder(128);
        EnumWindows(delegate(IntPtr h,IntPtr param){
            try{
                if(!IsWindowVisible(h))return true;
                int pid,cloak; GetWindowThreadProcessId(h,out pid);
                if(pid==Own||pid==0)return true;
                int ex=GetWindowLongW(h,-20);
                if((ex&0x40000)==0 && ((ex&0x08000080)!=0 || GetWindow(h,4)!=IntPtr.Zero || GetWindowTextLength(h)==0))return true;
                if(DwmGetWindowAttribute(h,14,out cloak,4)==0 && cloak!=0)return true;
                cls.Clear();GetClassName(h,cls,128);
                switch(cls.ToString()){
                    case "Progman":case "WorkerW":case "Shell_TrayWnd":case "Shell_SecondaryTrayWnd":case "Windows.UI.Core.CoreWindow":case "#32768":return true;
                }
                var path=ProcessPath(paths,pid);if(String.IsNullOrEmpty(path))return true;
                if(path.EndsWith("\\ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase)){
                    string inner=null;
                    EnumChildWindows(h,delegate(IntPtr child,IntPtr ignored){
                       int sub; GetWindowThreadProcessId(child,out sub);
                       if(sub==pid||sub==0)return true;
                       var childClass=new StringBuilder(128);GetClassName(child,childClass,128);
                       if(childClass.ToString()=="Windows.UI.Core.CoreWindow")inner=ProcessPath(paths,sub);
                       return inner==null;
                    },IntPtr.Zero);
                    if(String.IsNullOrEmpty(inner))return true;
                    path=inner;
                }
                if(path.EndsWith("\\TextInputHost.exe",StringComparison.OrdinalIgnoreCase) || path.EndsWith("\\LockApp.exe",StringComparison.OrdinalIgnoreCase) || path.EndsWith("\\LogonUI.exe",StringComparison.OrdinalIgnoreCase) || path.IndexOf("Microsoft.LockApp_",StringComparison.OrdinalIgnoreCase)>=0 || path.IndexOf("MicrosoftWindows.Client.CBS_",StringComparison.OrdinalIgnoreCase)>=0)return true;
                var k=Key(path);DockApp a;
                if(!all.TryGetValue(k,out a)){
                    a=new DockApp{Key=k,Path=path,Name=Label(path),Icon=Image(path)};
                    all.Add(k,a);added.Add(k);
                }
                a.Active|=h==fg;a.Windows.Add(h);
            }catch{}
            return true;
        },IntPtr.Zero);
        order=order.Where(k=>added.Contains(k)).Concat(added.Where(k=>!order.Contains(k))).ToList();
        var result=sorted.Concat(order).Select(k=>all[k]).ToList();
        MergeProgramWindows(result);
        return result;
    }
}
