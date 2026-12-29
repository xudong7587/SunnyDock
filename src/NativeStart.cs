using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;

internal static partial class NativeTools {
    internal static bool ResidentStart {get;private set;}
    static int dockPid;
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    internal static bool IsDockPress(IntPtr h){
        int pid;
        return ResidentStart&&dockPid>0&&GetWindowThreadProcessId(h,out pid)!=0&&pid==dockPid;
    }
    internal static void OpenSettings(){
        if(!ResidentStart){Dock.Configure();return;}
        NotifyDock(@"Local\SunnyDock.Native.Settings.2026");
    }
    internal static void OpenStart(){NotifyDock(@"Local\SunnyDock.Start.2026");}
    static void NotifyDock(string name){
        try{
            using(var signal=EventWaitHandle.OpenExisting(name,
                System.Security.AccessControl.EventWaitHandleRights.Modify)){
                if(dockPid>0)AllowSetForegroundWindow(dockPid);
                signal.Set();
            }
        }catch(WaitHandleCannotBeOpenedException){}catch(UnauthorizedAccessException){}
    }
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

    // The names are published before WPF starts. Auto-reset events retain
    // one pending signal during cold startup. There is no idle polling.
    sealed class StartSession : IDisposable {
        readonly EventWaitHandle stop,dismiss,show;
        readonly string position;
        readonly string profile=Path.Combine(Shell.Dir,"glass.json");
        RegisteredWaitHandle stopWait,dismissWait,showWait;
        PanelPort panels;
        Process parent;
        Application app;
        long loaded=-1;
        bool stopped;
        static EventWaitHandle Signal(string name,int pid){
            return new EventWaitHandle(false,EventResetMode.AutoReset,
                @"Local\SunnyDock.Native."+name+"."+pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        internal StartSession(int pid){
            dockPid=pid;
            using(var self=Process.GetCurrentProcess()){
                position=Path.Combine(Shell.Dir,"native-start-"+self.Id+".txt");
                stop=Signal("StopStart",self.Id);
                dismiss=Signal("Dismiss",self.Id);
                show=Signal("ShowStart",self.Id);
            }
        }
        RegisteredWaitHandle Listen(EventWaitHandle signal,Action action){
            return ThreadPool.RegisterWaitForSingleObject(signal,delegate{
                var ui=app.Dispatcher;
                if(!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Send,new Action(delegate{
                    if(!stopped)action();
                }));
            },null,Timeout.Infinite,false);
        }
        void ParentExited(object sender,EventArgs args){
            try{stop.Set();}catch(ObjectDisposedException){}
        }
        internal void Begin(Application application,bool open){
            app=application;
            if(dockPid>0){
                try{
                    parent=Process.GetProcessById(dockPid);
                    parent.Exited+=ParentExited;
                    parent.EnableRaisingEvents=true;
                    if(parent.HasExited){app.Shutdown();return;}
                }catch{app.Shutdown();return;}
            }
            if(stop.WaitOne(0)){app.Shutdown();return;}
            ResidentStart=true;
            // Only the standalone Start host paints a stationary layered
            // window. Avoid a permanent GPU render context and its staging
            // textures here. Dock animation, Settings and Studio run apart.
            System.Windows.Media.RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
            // One AppsFolder scan supplies the menu and its original art.
            // Studio's broader desktop/registry index lives in its own host.
            StartPrograms.Watch();
            SunnyStart.Preload();
            ReadProfile();
            if(stop.WaitOne(0)){app.Shutdown();return;}
            if(dismiss.WaitOne(0))open=false;
            panels=new PanelPort(ReadProfile);
            stopWait=Listen(stop,Stop);
            dismissWait=Listen(dismiss,SunnyStart.DismissNativeStart);
            showWait=Listen(show,Toggle);
            SunnyStart.PrepareNativeWindow(screen,top,open);
        }
        void ReadProfile(){
            long stamp=File.GetLastWriteTimeUtc(profile).Ticks;
            if(loaded==stamp)return;
            var previous=Looks.data;
            Looks.Load();
            // Hidden startup must not create or replace the user's profile.
            Looks.LoadBundledIcons(false);
            // A drag in the Dock changes only app order. Keep the prepared
            // page if the artwork, frames and menu layout remain identical.
            var current=Looks.data;
            if(previous.frames!=current.frames||previous.art.Count!=current.art.Count||
                previous.art.Any(p=>!current.art.ContainsKey(p.Key)||current.art[p.Key]!=p.Value))Looks.revision++;
            loaded=stamp;
        }
        void ReadTarget(){
            try{
                var file=new FileInfo(position);
                if(!file.Exists||file.Length>512||(file.Attributes&FileAttributes.ReparsePoint)!=0)return;
                string[] fields=File.ReadAllText(position).Trim().Split('|');
                int nx,ny;
                if(fields.Length!=3||!Int32.TryParse(fields[1],out nx)||!Int32.TryParse(fields[2],out ny))return;
                var target=Screen.AllScreens.FirstOrDefault(s=>String.Equals(s.DeviceName,fields[0],StringComparison.OrdinalIgnoreCase));
                if(target==null)return;
                var b=target.Bounds;
                screen=target;
                x=Math.Max(b.Left,Math.Min(b.Right-1,nx));
                top=Math.Max(b.Top,Math.Min(b.Bottom-1,ny));
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        void Toggle(){
            string device=screen.DeviceName;
            ReadTarget();
            if(SunnyStart.NativeMenuOpen){
                SunnyStart.DismissNativeStart();
                if(device==screen.DeviceName)return;
            }
            if(SunnyStart.IsOpen||ComponentDispatcher.IsThreadModal)return;
            ReadProfile();
            SunnyStart.Preload();
            SunnyStart.PrepareNativeWindow(screen,top,true);
        }
        void Stop(){
            stopped=true;
            if(panels!=null){panels.Dispose();panels=null;}
            ResidentStart=false;
            SunnyStart.DismissNativeStart();
            // Settings, Studio and native confirmation dialogs retain their
            // normal close path. No process kill, no Shell.Quit feedback.
            WatchClose(app,null,null);
        }
        public void Dispose(){
            stopped=true;
            if(panels!=null){panels.Dispose();panels=null;}
            ResidentStart=false;
            StartPrograms.Stop();
            if(parent!=null){parent.Exited-=ParentExited;parent.Dispose();}
            if(stopWait!=null)stopWait.Unregister(null);
            if(dismissWait!=null)dismissWait.Unregister(null);
            if(showWait!=null)showWait.Unregister(null);
            stop.Dispose();dismiss.Dispose();show.Dispose();
        }
    }
}

partial class SunnyStart {
    static DispatcherTimer idleRelease;
    static long nextRelease;
    // WPF retains unmanaged image and composition resources until finalization.
    // Request one background collection after a burst, away from the input
    // path. Keep the menu, HWND, decoded icons and clean layout alive.
    internal static void AfterStartHidden(){
        if(!NativeTools.ResidentStart)return;
        if(idleRelease==null){
            idleRelease=new DispatcherTimer(DispatcherPriority.ApplicationIdle);
            idleRelease.Tick+=delegate{
                idleRelease.Stop();
                if(active!=null||!NativeTools.ResidentStart||NativeTools.PanelVisible)return;
                MenuSnapshot.ReleaseIdlePixels();
                long wait=nextRelease-DateTime.UtcNow.Ticks;
                if(wait>0){
                    idleRelease.Interval=TimeSpan.FromTicks(wait);
                    idleRelease.Start();return;
                }
                nextRelease=DateTime.UtcNow.AddSeconds(20).Ticks;
                GC.Collect(2,GCCollectionMode.Forced,false);
            };
        }
        idleRelease.Stop();
        idleRelease.Interval=TimeSpan.FromSeconds(6);
        idleRelease.Start();
    }
    static Rect nativeArea;
    static bool primed;
    static Window warming;
    static void EndWarmFrame(){
        var window=warming;
        warming=null;
        if(window==null)return;
        var page=window.Content as SunnyStart;
        window.Hide();
        if(page!=null){
            page.surfaces.Opacity=0;
            if(page.glassMenu){
                page.menuGlass.Background=System.Windows.Media.Brushes.Transparent;
                page.menuGlass.Effect=null;
            }
        }
        window.IsHitTestVisible=true;
        if(!SetAttribute(new WindowInteropHelper(window).Handle,Cloak,0))
            window.Close();
    }
    static void PrimeFirstPage(){
        var page=standby;
        var window=host;
        if(primed||active!=null||NativeTools.PanelVisible||page==null||window==null||window.IsVisible||page.Parent!=null)return;
        primed=true;
        // Render the first page once under the compositor's cloak, with a
        // synthetic background. No activation, input, or desktop read.
        // If cloaking is unavailable, keep the existing detached warm-up.
        var hwnd=new WindowInteropHelper(window).Handle;
        if(!SetAttribute(hwnd,Cloak,1))return;
        warming=window;
        try{
            window.ShowActivated=false;window.IsHitTestVisible=false;
            window.Width=nativeArea.Width;window.Height=nativeArea.Height;
            window.Left=nativeArea.Left;window.Top=nativeArea.Top;
            page.surfaces.Opacity=1;
            if(page.glassMenu){
                page.menuGlass.Background=BrushOf("#FF97A4B6");
                page.RefreshCoating();
            }
            window.Content=page;
            window.Show();
            window.UpdateLayout();
            window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(EndWarmFrame));
        }catch{EndWarmFrame();throw;}
    }
    static int warmTicket;
    // This host needs no transparent Dock owner. Settings previews and the
    // original standalone shell still have owners and are left untouched.
    internal static bool NativeMenuOpen {
        get{return active!=null&&!active.preview&&host!=null&&host.Owner==null;}
    }
    internal static void DismissNativeStart(){if(NativeMenuOpen)active.DismissMenu();}
    [DllImport("user32.dll",EntryPoint="SetWindowPos")]
    static extern bool MoveHiddenHost(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    internal static void PrepareNativeWindow(Screen screen,int top,bool open){
        EndWarmFrame();
        var window=MenuWindow();
        var handle=new WindowInteropHelper(window).EnsureHandle();
        // Position the hidden HWND on the target monitor before asking WPF
        // for its scale. No activation, z-order change or ShowWindow.
        if(Screen.FromHandle(handle).DeviceName!=screen.DeviceName)
            MoveHiddenHost(handle,IntPtr.Zero,screen.Bounds.Left,screen.Bounds.Top,0,0,0x0015);
        var dpi=HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice;
        nativeArea=MenuBounds(screen,top,dpi);
        if(!open){
            if(Looks.data.startAppearance==0)
                WarmStartGlass((int)Math.Round(nativeArea.Width-16),(int)Math.Round(nativeArea.Height-16));
            PrepareNativeLayout();
            return;
        }
        warmTicket++;
        try{
            active=TakeMenu(nativeArea);
            active.OpenMenu(null,nativeArea,dpi);
        }catch(Exception ex){
            Shell.Log("Start open: "+ex.GetType().Name);
            if(active!=null)active.DismissMenu();
        }
    }
    // A dirty search, modified favorites or a scroll can make the previous
    // layout unsuitable for reuse. Rebuild it while hidden, off the click.
    static async void PrepareNativeLayout(){
        if(!NativeTools.ResidentStart||active!=null||cache==null||nativeArea.Width<=0)return;
        int ticket=++warmTicket;
        var found=cache;
        try{
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if(!NativeTools.ResidentStart||ticket!=warmTicket||active!=null||found!=cache)return;
            if(standby!=null&&standby.layoutKey==LayoutKey(nativeArea)&&standby.programs==cache&&standby.RowsCurrent())return;
            ClearStandby();
            await DecodeFirstPage(found);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if(NativeTools.ResidentStart&&ticket==warmTicket&&active==null&&found==cache){
                WarmLayout(nativeArea);
                // Drop temporary catalog and decode allocations after preload.
                AfterStartHidden();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if(NativeTools.ResidentStart&&ticket==warmTicket&&active==null)PrimeFirstPage();
            }
        }catch(Exception ex){Shell.Log("Start preload: "+ex.GetType().Name);}
    }
}
