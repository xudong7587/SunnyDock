using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Screen=System.Windows.Forms.Screen;

// Only the dedicated Start host stays alive. No second Dock, appbar, global
// key bindings, watchdog or theme pipe.
internal static partial class NativeTools {
    static Screen screen;
    static int x,top;
    static Dock anchor;
    static bool library,inventory;
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();

    internal static bool Dispatch(string[] args){
        bool helper=String.Equals(Path.GetFileName(Shell.Exe),"SunnyDock.Tools.exe",StringComparison.OrdinalIgnoreCase);
        string command=args.Length==0?"":args[0].ToLowerInvariant();
        if(!helper&&command!="/nativepanel"&&command!="/nativequota"&&command!="/nativetray"&&command!="/nativetrayclick")return false;
        Shell.NativeMode=true;
        if(helper)Shell.Exe=Path.Combine(Path.GetDirectoryName(Shell.Exe),"SunnyDock.exe");
        try{Environment.ExitCode=Run(command,args);}
        catch(Exception ex){Shell.Log("Panel host: "+ex.GetType().Name);Environment.ExitCode=1;}
        return true;
    }
    static int Run(string command,string[] args){
        if(command=="/nativetray"&&args.Length==1)return NativeTray.Run(null,false);
        if(command=="/nativetrayclick"&&args.Length==3&&TrayPin.Valid(args[1])&&(args[2]=="left"||args[2]=="right"))
            return NativeTray.Run(args[1],args[2]=="right");
        if(command=="/nativequota"&&args.Length==1){
            Looks.Load();
            if(!Looks.data.codexBound||!Widgets.Enabled("cw"))return 3;
            try{using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(22))){
                var sample=QuotaFace.ParseLimits(CodexClient.Query("limits",limit.Token,null));
                // Binding or visibility may have changed while the request ran.
                Looks.Load();
                if(!Looks.data.codexBound||!Widgets.Enabled("cw"))return 3;
                if(!QuotaCache.Publish(sample)){Shell.Log("Quota: no current window");return 3;}
                return 0;
            }}catch(CodexClient.Failure error){
                Shell.Log("Quota: "+error.Message);
                return error.LoginRequired?5:3;
            }
        }
        if(command=="/applytheme"&&args.Length==2&&ThemeActivation.Valid(args[1])){
            Looks.Load();
            return LocalStudio.ApplyInstalledTheme(args[1])>0?0:3;
        }
        if(command!="/nativepanel"||(args.Length!=5&&args.Length!=6)||!Int32.TryParse(args[3],out x)||!Int32.TryParse(args[4],out top))
            return 2;
        string kind=args[1].ToLowerInvariant();
        bool start=kind=="start"||kind=="warm";
        if(!start&&!new[]{"quick","tray","settings","studio","quota"}.Contains(kind))return 2;
        int parent=0;
        if(args.Length==6&&(!start||!Int32.TryParse(args[5],out parent)||parent<=0))return 2;
        var session=start?new StartSession(parent):null;
        EventWaitHandle dismiss=null;
        if(kind=="quick"||kind=="tray"){
            using(var process=System.Diagnostics.Process.GetCurrentProcess())
                dismiss=new EventWaitHandle(false,EventResetMode.AutoReset,
                    @"Local\SunnyDock.Native.Dismiss."+process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        screen=Screen.AllScreens.FirstOrDefault(s=>String.Equals(s.DeviceName,args[2],StringComparison.OrdinalIgnoreCase))
            ??Screen.FromPoint(new System.Drawing.Point(x,top));
        var bounds=screen.Bounds;
        x=Math.Max(bounds.Left,Math.Min(bounds.Right-1,x));
        top=Math.Max(bounds.Top,Math.Min(bounds.Bottom-1,top));
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Exit+=delegate{
            if(session!=null)session.Dispose();
            if(dismiss!=null)dismiss.Dispose();
            // Shell.Quit is an explicit request to exit the whole Dock.
            // Dismissing a panel or recovering from an error never sets it.
            if(!Shell.Quitting)return;
            try{
                using(var stop=EventWaitHandle.OpenExisting(@"Local\SunnyDock.Exit.2026",
                    System.Security.AccessControl.EventWaitHandleRights.Modify))stop.Set();
            }catch(WaitHandleCannotBeOpenedException){}catch(UnauthorizedAccessException){}
        };
        app.DispatcherUnhandledException+=delegate(object sender,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e){
            e.Handled=true;Shell.Log("Panel: "+e.Exception.GetType().Name);app.Shutdown(1);
        };
        app.Startup+=async delegate{
            if(session!=null){session.Begin(app,kind=="start");return;}
            Looks.Load();
            if(kind!="quick")Looks.LoadBundledIcons();
            Action closeInitial=null;
            if(dismiss!=null&&dismiss.WaitOne(0)){WatchClose(app,dismiss,null);return;}
            switch(kind){
                case "quick":closeInitial=Owner().OpenNativePopup(false);break;
                case "tray":
                    var scan=DockTray.GetAsync(false);
                    if(await Task.WhenAny(scan,Task.Delay(6000))!=scan){app.Shutdown(3);return;}
                    Shell.tray=await scan;
                    if(!dismiss.WaitOne(0))closeInitial=Owner().OpenNativePopup(true);
                    break;
                case "studio":LocalStudio.Show("win");break;
                case "settings":Dock.Configure();break;
                case "quota":Dock.Configure(2,new DockApp{Key="cw"});break;
            }
            if(kind=="studio"||kind=="settings"||kind=="quota"){
                string tabPrefix;
                using(var self=System.Diagnostics.Process.GetCurrentProcess())
                    tabPrefix=@"Local\SunnyDock.Native.Tab."+self.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)+".";
                var settings=new EventWaitHandle(false,EventResetMode.AutoReset,tabPrefix+"settings");
                var studio=new EventWaitHandle(false,EventResetMode.AutoReset,tabPrefix+"studio");
                var quota=new EventWaitHandle(false,EventResetMode.AutoReset,tabPrefix+"quota");
                var listener=Shell.Repeat(80,delegate{
                    if(ComponentDispatcher.IsThreadModal)return;
                    if(settings.WaitOne(0))Dock.Configure();
                    if(quota.WaitOne(0))Dock.Configure(2,new DockApp{Key="cw"});
                    if(studio.WaitOne(0))LocalStudio.Show("win");
                });
                app.Exit+=delegate{listener.Stop();settings.Dispose();studio.Dispose();quota.Dispose();};
                var area=screen.WorkingArea;
                foreach(Window w in app.Windows)if(w.IsVisible&&(w is Settings||w is StudioBrowser)){
                    var dpi=PresentationSource.FromVisual(w).CompositionTarget.TransformToDevice;
                    w.Left=area.Left/dpi.M11+Math.Max(0,(area.Width/dpi.M11-w.ActualWidth)/2);
                    w.Top=area.Top/dpi.M22+Math.Max(0,(area.Height/dpi.M22-w.ActualHeight)/2);
                }
            }
            WatchClose(app,dismiss,closeInitial);
        };
        return app.Run();
    }

    static void PrepareAnchor(Screen display){
        if(anchor!=null&&(anchor.screen.DeviceName!=display.DeviceName||anchor.screen.Bounds!=display.Bounds)){
            anchor.Close();anchor=null;
        }
        // Keep this empty, transparent HWND out of Shell.views. Never call
        // Position, Populate or Coat, which would publish a work-area claim.
        if(anchor==null)anchor=new Dock(display){Width=48,Height=48,Opacity=0,IsHitTestVisible=false,AllowDrop=false};
    }
    static Dock Owner(){return Owner(screen,x,top);}
    static Dock Owner(Screen display,int center,int edge){
        PrepareAnchor(display);
        if(!anchor.IsVisible)anchor.Show();
        var handle=new WindowInteropHelper(anchor).Handle;
        var dpi=PresentationSource.FromVisual(anchor).CompositionTarget.TransformToDevice;
        SetWindowPos(handle,IntPtr.Zero,center-(int)Math.Round(anchor.Width*dpi.M11/2),edge,0,0,0x0015);
        anchor.UpdateLayout();
        return anchor;
    }
    internal static void PrepareApps(){
        if(inventory)return;
        inventory=true;
        Shell.UpdateTray();
        DockApps.Scan(found=>Shell.apps=found);
    }
    internal static void PrepareLibrary(){
        if(library)return;
        library=true;
        PrepareApps();
        SunnyStart.Preload();
        LocalStudio.Initialize();
    }

    static void WatchClose(Application app,EventWaitHandle dismiss,Action closeInitial){
        int idle=0;
        Shell.Repeat(100,delegate{
            // After a Start -> Settings handoff this is an editor process.
            // Release the popup signal so another Start press can open anew.
            if(dismiss!=null&&app.Windows.Cast<Window>().Any(w=>w.IsVisible&&(w is Settings||w is StudioBrowser))){
                dismiss.Dispose();dismiss=null;closeInitial=null;
            }
            if(closeInitial!=null&&dismiss.WaitOne(0)){
                closeInitial();
                closeInitial=null;
            }
            // Start hides its host, tray uses Popup HWNDs, and either can
            // hand off to Settings or Studio before the next dispatcher turn.
            if(SunnyStart.IsOpen||app.Windows.Cast<Window>().Any(w=>w!=anchor&&w.IsVisible)||
               (anchor!=null&&anchor.NativePopupOpen)||ComponentDispatcher.IsThreadModal){
                idle=0;return;
            }
            // Preserve native modal prompts and delayed tray context actions.
            var active=GetActiveWindow();
            if(active!=IntPtr.Zero&&Shell.IsWindowVisible(active)&&HwndSource.FromHwnd(active)==null)return;
            if(++idle<2)return;
            if(DockTray.Clicking&&idle<50)return;
            if(anchor!=null&&!anchor.FinishQuick(idle>=25))return;
            if(QuotaFace.Busy){
                QuotaFace.Pause();
                if(idle<35)return;
            }
            app.Shutdown();
        });
    }
}

public partial class Dock {
    internal Action OpenNativePopup(bool tray){
        if(!tray){quick.Toggle(this);return quick.Dismiss;}
        ShowOverflow(this);
        return delegate{if(overflow!=null)overflow.IsOpen=false;};
    }
    internal bool NativePopupOpen {
        get{return quick.IsOpen||(overflow!=null&&overflow.IsOpen)||(commands!=null&&commands.IsOpen);}
    }
    internal bool FinishQuick(bool timeout){return quick.SaveHints(timeout);}
}

public partial class QuickPanel {
    // Per display, each hint expires independently after a week. Never persist
    // hardware, network, Bluetooth or user identifiers.
    string hints;
    QuickState[] controls;
    void LoadHints(){
        var match=System.Text.RegularExpressions.Regex.Match(owner.screen.DeviceName,@"DISPLAY([0-9]{1,5})\z");
        if(!match.Success)return;
        hints=Path.Combine(Shell.Dir,"quick-"+match.Groups[1].Value+".txt");
        controls=new[]{volumeState,brightnessState,wifiState,bluetoothState};
        try{
            var file=new FileInfo(hints);
            if(!file.Exists||file.Length>128||(file.Attributes&FileAttributes.ReparsePoint)!=0)return;
            long now=DateTime.UtcNow.Ticks,cutoff=now-TimeSpan.FromDays(7).Ticks;
            string[] values=File.ReadAllText(hints).Split('|');
            if(values.Length!=controls.Length)return;
            for(int n=0;n<values.Length;n++){
                // Earlier versions stored four plain values. Only those entries
                // inherit the file's age; later partial reads cannot renew them.
                string[] fields=values[n].Split(':');
                long ticks=file.LastWriteTimeUtc.Ticks;
                if(fields.Length>2||(fields.Length==2&&!Int64.TryParse(fields[1],out ticks)))continue;
                if(ticks<cutoff||ticks>now||ticks<=controls[n].HintTicks)continue;
                int value;
                if(Int32.TryParse(fields[0],out value)&&value>=0&&value<=(n<2?100:1)){
                    controls[n].Hint=value;controls[n].HintTicks=ticks;
                }
            }
        }catch{} // Unavailable cache is equivalent to the first launch.
    }
    internal bool SaveHints(bool timeout){
        if(controls==null)return true;
        if(!timeout&&controls.Any(c=>c.Writing||(NativeTools.ResidentStart&&c.Busy)))return false;
        try{
            if(controls.Any(c=>c.Refreshed)){
                var inv=System.Globalization.CultureInfo.InvariantCulture;
                string values=String.Join("|",controls.Select(c=>c.Hint.ToString(inv)+":"+c.HintTicks.ToString(inv)));
                LocalStudio.Write(hints,Encoding.ASCII.GetBytes(values));
            }
        }catch{}
        controls=null;
        return true;
    }
}

public partial class QuotaFace {
    internal static void ReadForPanel(){
        SyncQuotaCache();
        if(!Busy&&next<=DateTime.UtcNow)Run("read");
    }
    internal static void SyncQuotaCache(){
        if(Busy||!Shell.NativeMode||!Looks.data.codexBound||Shell.StudioTesting)return;
        var sample=QuotaCache.Read();
        if(sample==null||sample.At<=current.At)return;
        sample.Account=current.Account;
        current=sample;notice=null;
        if(repaint!=null)repaint();
        if(Changed!=null)Changed();
    }
}
