using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;

// Prepare a Dock-initiated minimize before the source leaves the screen.
// Also observe title bar / keyboard minimization. Only Dock activations
// animate a restore, so external restores and Alt+Tab retain their timing.
internal sealed partial class MinimizeMotion:IDisposable {
    partial void TraceFrame();
    partial void ReportFrames();
    internal bool Restoring {get;private set;}
    const int Start=0x16,Restore=0x17,Duration=440,MaxEventAge=28;
    const int NativeTail=210,Blend=64;
    const int NoActivate=0x08000000,NoRedirectionBitmap=0x00200000,ToolWindow=0x80,Transparent=0x20,Topmost=8;
    const uint Popup=0x80000000,OwnerDraw=0x0d;
    [StructLayout(LayoutKind.Sequential)]
    struct Box {
        public int left,top,right,bottom;
        public Rectangle Rect {get{return Rectangle.FromLTRB(left,top,right,bottom);}}
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Placement {public int size,flags,show;public Point min,max;public Box normal;}
    delegate void WinEvent(IntPtr hook,int kind,IntPtr window,int obj,int child,uint thread,uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(int first,int last,IntPtr module,WinEvent callback,uint pid,uint thread,uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("kernel32")] static extern uint GetCurrentProcessId();
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("user32")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32")] static extern bool GetWindowPlacement(IntPtr window,ref Placement placement);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr window,out Box box);
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr window,int index);
    [DllImport("user32")] static extern IntPtr SetWindowLongPtrW(IntPtr window,int index,IntPtr value);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex,string cls,string name,uint style,
        int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr arg);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr window,int attr,out Box box,int size);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr window,int attr,ref int value,int size);

    readonly WinEvent callback;
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    readonly Stopwatch clock=new Stopwatch();
    readonly DispatcherTimer timeout=new DispatcherTimer();
    IntPtr hook,host;
    WindowThumbnail image;
    WindowFrameClock frames;
    static MinimizeMotion current;
    IntPtr previousFocus;
    uint process;
    bool committed,preparing,minimizeSent,focusChecked,retiring,raised;
    double position,from,committedAt,blendAt,lastTick,travel;
    int stable;
    Rectangle actual;
    Dock dock;
    Rectangle origin,area,launchIcon;
    IntPtr pending;
    uint requested;
    bool queued;
    internal bool Playing {get{return image!=null;}}
    internal IntPtr Source {get;private set;}
    internal Rectangle CurrentFrame {get;private set;}
    internal MinimizeMotion(){
        current=this;
        callback=OnWindow;
        timeout.Tick+=delegate{Finish();};
        hook=SetWinEventHook(Start,Restore,IntPtr.Zero,callback,Shell.StudioTesting?GetCurrentProcessId():0,0,0);
        if(hook==IntPtr.Zero)Shell.Log("Minimize animation unavailable");
    }
    void OnWindow(IntPtr sender,int kind,IntPtr window,int obj,int child,uint thread,uint time){
        if(hook==IntPtr.Zero||window==IntPtr.Zero||obj!=0||child!=0||Shell.Quitting||ui.HasShutdownStarted)return;
        try{
            if(kind==Restore){
                if(window==pending)pending=IntPtr.Zero;
                if(window==Source){
                    if(!committed||!CanKeepFrame(GetForegroundWindow()))Stop();
                    else KeepAbove();
                }
                return;
            }
            if(window==Source){
                if(!committed)return;
                Stop();
            }
            // OUTOFCONTEXT delivers on the installing thread. Prime a title
            // bar minimize immediately, without another dispatcher turn.
            pending=window;requested=time;
            if(queued)return;
            if(!Playing&&ui.CheckAccess()){BeginPending();return;}
            queued=true;
            ui.BeginInvoke(DispatcherPriority.Normal,new Action(BeginPending));
        }catch(InvalidOperationException){pending=IntPtr.Zero;queued=false;}
    }
    void BeginPending(){
        queued=false;
        var window=pending;
        pending=IntPtr.Zero;
        if(window==IntPtr.Zero||hook==IntPtr.Zero||Shell.Quitting||window==Source)return;
        try{
            uint age=unchecked((uint)Environment.TickCount-requested);
            // Never replay an old full-size frame after the OS has already
            // moved the window out of the way.
            if(age>MaxEventAge||Restoring||preparing||(Playing&&clock.ElapsedMilliseconds<75))return;
            Begin(window,false,false);
        }catch(Exception ex){Stop();Shell.Log("Minimize: "+ex.GetType().Name);}
    }
    internal static bool TryRestore(IntPtr window){return Request(window,true);}
    internal static bool TryMinimize(IntPtr window){return Request(window,false);}
    static bool Request(IntPtr window,bool restore){
        var motion=current;
        if(motion==null||Shell.Quitting||!motion.ui.CheckAccess()||motion.ui.HasShutdownStarted)return false;
        try{
            motion.pending=IntPtr.Zero;
            if(motion.Source==window&&motion.Restoring==restore)return true;
            return motion.Begin(window,restore,!restore);
        }catch(Exception ex){motion.Stop();Shell.Log("Window request: "+ex.GetType().Name);return false;}
    }
    bool Begin(IntPtr window,bool restore,bool prepare){
        if(!System.Windows.SystemParameters.ClientAreaAnimation||!System.Windows.SystemParameters.MinimizeAnimation||
            !Shell.IsWindowVisible(window))return false;
        var screen=Screen.FromHandle(window);
        Rectangle icon;
        foreach(var view in Shell.views){
            if(view.screen.DeviceName!=screen.DeviceName||!view.MinimizeTarget(window,out icon))continue;
            if(restore&&!IsIconic(window))return false;
            bool early=!restore&&!prepare&&!IsIconic(window);
            bool reverse=restore&&window==Source&&dock==view&&Playing;
            if(!reverse){
                // A newer activation supersedes an uncommitted restore. Do
                // not activate the old target and steal the new one's focus.
                if(preparing)Finish();else Stop();
                dock=view;
                dock.SetMinimizing(true);
                Source=window;
                area=screen.Bounds;
                if(GetWindowThreadProcessId(window,out process)==0||!OpenImage(screen)){Stop();return false;}
            }else{
                // Keep the running thumbnail at its last presented size.
                CancelCopy();
                ReportFrames();
            }
            Restoring=restore;
            holdAttempted=focusChecked=retiring=raised=false;
            preparing=prepare||early;
            minimizeSent=early; // external request, never send a second one
            travel=lastTick=0;
            previousFocus=restore?GetForegroundWindow():IntPtr.Zero;
            launchIcon=icon;
            from=reverse?position:(restore?1:0);
            if(!reverse){
                if(!Draw(icon,from)){Stop();return false;}
                ShowWindow(host,8);
                frames=new WindowFrameClock(ui,Render,Finish);
                if(prepare)frames.AfterPresent();
            }
            clock.Restart();
            timeout.Stop();
            timeout.Interval=TimeSpan.FromMilliseconds(Duration+600);timeout.Start();
            return true;
        }
        return false;
    }
    bool OpenImage(Screen screen){
        // A bitmap-free, non-activating HWND. Only the compositor knows the
        // source pixels; the Dock changes a rectangle and opacity each frame.
        host=CreateWindowExW(NoRedirectionBitmap|NoActivate|Transparent|ToolWindow|Topmost,
            "Static",null,Popup|OwnerDraw,area.X,area.Y,area.Width,area.Height,
            IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(host==IntPtr.Zero)return false;
        int disable=1;
        DwmSetWindowAttribute(host,3,ref disable,4);
        image=WindowThumbnail.Open(host,Source);
        if(image==null)return false;
        Box live;
        origin=!IsIconic(Source)&&DwmGetWindowAttribute(Source,9,out live,16)==0?
            live.Rect:BeforeMinimize(Source,screen,image.Size);
        return origin.Width>=32&&origin.Height>=24&&origin.IntersectsWith(area);
    }
    internal static Rectangle SourceBounds(Rectangle normal,Rectangle work,Size surface){
        // GetWindowPlacement can report a maximized window's smaller restore
        // rectangle and no flags. DWM still has its actual pre-minimize size.
        if(Math.Abs(surface.Width-work.Width)<=32&&Math.Abs(surface.Height-work.Height)<=32&&
            (Math.Abs(normal.Width-surface.Width)>32||Math.Abs(normal.Height-surface.Height)>32))
            return work;
        // Minimized HWNDs may report a different bottom resize border
        // than the original. The composited image still has its true size.
        if(Math.Abs(surface.Width-normal.Width)<=32&&Math.Abs(surface.Height-normal.Height)<=32)
            return new Rectangle(normal.Location,surface);
        return normal;
    }
    static Rectangle BeforeMinimize(IntPtr window,Screen screen,Size surface){
        // GetWindowRect usually already reports the iconic position (-32000).
        // WINDOWPLACEMENT retains the pre-minimize workspace coordinates.
        var placement=new Placement{size=Marshal.SizeOf(typeof(Placement))};
        if(!GetWindowPlacement(window,ref placement))return Rectangle.Empty;
        var work=screen.WorkingArea;
        if(Math.Abs(surface.Width-screen.Bounds.Width)<=32&&Math.Abs(surface.Height-screen.Bounds.Height)<=32&&
            Math.Abs(surface.Height-screen.Bounds.Height)<Math.Abs(surface.Height-work.Height))return screen.Bounds;
        if((placement.flags&2)!=0)return work;
        var rect=placement.normal.Rect;
        if((GetWindowLongW(window,-20)&ToolWindow)==0)
            rect.Offset(work.Left-screen.Bounds.Left,work.Top-screen.Bounds.Top);
        // Even on the parked HWND the inset of the invisible resize border
        // can be measured. DWM's thumbnail excludes this padding.
        Box outer,frame;
        if(GetWindowRect(window,out outer)&&DwmGetWindowAttribute(window,9,out frame,16)==0){
            int l=frame.left-outer.left,r=outer.right-frame.right;
            int t=frame.top-outer.top,b=outer.bottom-frame.bottom;
            if(l>=0&&r>=0&&t>=0&&b>=0&&l<=32&&r<=32&&t<=32&&b<=32)
                rect=Rectangle.FromLTRB(rect.Left+l,rect.Top+t,rect.Right-r,rect.Bottom-b);
        }
        return SourceBounds(rect,work,surface);
    }
    bool CanRestore(){
        // Do not steal focus back from a newer user action, or activate a
        // different window if the source closed and Windows recycled its HWND.
        uint pid;
        var focus=GetForegroundWindow();
        return !Shell.Quitting&&Shell.IsWindowVisible(Source)&&IsIconic(Source)&&
            GetWindowThreadProcessId(Source,out pid)!=0&&pid==process&&
            (focus==IntPtr.Zero||focus==previousFocus||focus==Source);
    }
    bool CommitRestore(bool fallback){
        if(!CanRestore())return false;
        committed=true;
        hadFocus=false;
        blendAt=0;
        stable=0;
        actual=Rectangle.Empty;
        if(fallback){DockApp.ActivateWindow(Source);return true;}
        // SW_RESTORE already requests activation. A second request while
        // the window is still iconic can race its native transition.
        int command=Shell.StudioTesting?4:9;
        uint pid;
        if(GetWindowThreadProcessId(Source,out pid)==GetCurrentThreadId()){
            // A window on this dispatcher can repaint as soon as we return
            // to the message loop. Restore and order it in one dispatcher turn.
            // Order our non-activating popup above the first repaint. Never
            // link input queues to another process or change its window.
            const int Owner=-8;
            var surface=host;
            var owner=SetWindowLongPtrW(surface,Owner,Source);
            try{ShowWindow(Source,command);}
            finally{if(host==surface)SetWindowLongPtrW(surface,Owner,owner);}
            if(committed&&CanKeepFrame(GetForegroundWindow()))KeepAbove();
            return true;
        }
        if(!Shell.ShowWindowAsync(Source,command)){
            DockApp.ActivateWindow(Source);
            return false;
        }
        // A topmost window can become visible between the posted restore
        // message and the next compositor tick. Check once after Windows
        // dispatches the message, without blocking on the application's UI.
        if((GetWindowLongW(Source,-20)&Topmost)!=0){
            var active=frames;
            ui.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                if(active!=frames||!committed||retiring)return;
                if(!CanKeepFrame(GetForegroundWindow())){Stop();return;}
                CheckTopmostSource();
            }));
        }
        return true;
    }
    bool SendMinimize(){
        uint pid;
        if(Shell.Quitting||GetWindowThreadProcessId(Source,out pid)==0||pid!=process)return false;
        minimizeSent=true;
        return Shell.ShowWindowAsync(Source,6);
    }
    void Finish(){
        // A lost target or a failed compositor must not eat the user's click.
        try{
            if(Restoring&&!committed)CommitRestore(true);
            if(preparing&&!minimizeSent&&!IsIconic(Source))SendMinimize();
        }
        finally{Stop();}
    }
    void Reveal(double elapsed){
        // Count from the actual unpark, not the time SW_RESTORE was sent.
        Box box;
        var focus=GetForegroundWindow();
        if(retiring){if(!frames.Pending)Stop();return;}
        if(!CanKeepFrame(focus)){Stop();return;}
        if(IsIconic(Source)||DwmGetWindowAttribute(Source,9,out box,16)!=0||box.right<=box.left||box.bottom<=box.top){
            stable=0;blendAt=0;
            return;
        }
        if(!focusChecked){
            focusChecked=true;
            uint pid;
            if(!Shell.StudioTesting&&focus!=Source&&(focus==IntPtr.Zero||focus==previousFocus)&&
                GetWindowThreadProcessId(Source,out pid)!=0&&pid==process)Shell.SetForegroundWindow(Source);
            KeepAbove();
        }else CheckTopmostSource();
        var bounds=box.Rect;
        if(bounds==actual&&stable>0)stable++;
        else{
            actual=bounds;stable=1;
            if(blendAt==0)committedAt=elapsed;
        }
        // A non-iconic HWND with correct bounds can still be behind the
        // previously active window. Check stacking before revealing it.
        if(!Shell.StudioTesting&&focus!=Source&&focus==previousFocus&&stable>=2&&!raised){
            uint pid;
            if(GetWindowThreadProcessId(Source,out pid)!=0&&pid==process&&GetLastActivePopup(Source)==Source){
                // HWND_TOP, async, no move, resize, activation or owner reorder.
                SetWindowPos(Source,IntPtr.Zero,0,0,0,0,0x4213);
            }
            raised=true;
        }
        if(stable<2||elapsed-committedAt<NativeTail)return;
        if(blendAt==0)blendAt=elapsed;
        double t=Math.Min(1,(elapsed-blendAt)/Blend);
        t=t*t*(3-2*t);
        // The final frame also contains stationary background pixels.
        // Only change opacity, even if the real window has been re-snapped.
        var rect=restoreFrame;
        if(rect.IsEmpty){rect=origin;rect.Offset(-area.Left,-area.Top);}
        if(!image.Draw(rect,(byte)Math.Round(255*(1-t)))){Stop();return;}
        if(t>=1){retiring=true;frames.AfterPresent();}
    }
    void Render(){
        try{
            if(!Playing||Shell.Quitting||!Shell.IsWindowVisible(Source)){
                Stop();return;
            }
            if(!dock.IsVisible){Finish();return;}
            double elapsed=clock.Elapsed.TotalMilliseconds;
            if(committed){Reveal(elapsed);return;}
            if(preparing){
                // Do not move the live surface until the real HWND has
                // parked. The first compositor tick primes the overlay.
                if(!IsIconic(Source)){
                    if(!minimizeSent){
                        if(!ReadyForHandoff())return;
                        if(!SendMinimize()){Stop();return;}
                    }
                    if(elapsed>260)Stop();
                    return;
                }
                CancelCopy();
                preparing=false;
                lastTick=elapsed;
            }else if(!IsIconic(Source)){Stop();return;}
            // A busy dispatcher can miss a refresh. Do not jump across a
            // large part of the flight when it becomes available again.
            travel+=Math.Min(25,elapsed-lastTick);
            lastTick=elapsed;
            double progress=travel/Duration;
            if(Restoring){
                if(position==0){
                    if(!CanRestore()){Stop();return;}
                    if(!ReadyForHandoff())return;
                    if(!CommitRestore(false))Stop();
                    return;
                }
                if(!Draw(launchIcon,Math.Max(0,from-progress))){Finish();return;}
                if(position==0)frames.AfterPresent();
            }else{
                Rectangle icon;
                if(progress>=1){Stop();return;}
                if(dock.MinimizeTarget(Source,out icon))launchIcon=icon;
                if(!Draw(launchIcon,progress))Stop();
            }
        }catch(Exception ex){Finish();Shell.Log("Window motion: "+ex.GetType().Name);}
    }
    bool Draw(Rectangle icon,double progress){
        var rect=Dock.MinimizeFrame(origin,icon,progress);
        CurrentFrame=rect;
        rect.Offset(-area.Left,-area.Top);
        double fade=Math.Max(0,(progress-.85)/.15);
        if(!image.Draw(rect,(byte)Math.Round(255*(1-fade*fade*(3-2*fade)))))return false;
        position=progress;
        TraceFrame();
        return true;
    }
    void Stop(){
        ReportFrames();
        timeout.Stop();
        CancelCopy();
        if(frames!=null){frames.Dispose();frames=null;}
        clock.Reset();
        if(image!=null){image.Dispose();image=null;}
        ReleasePrevious();
        restoreFrame=Rectangle.Empty;
        if(host!=IntPtr.Zero){DestroyWindow(host);host=IntPtr.Zero;}
        if(backing!=IntPtr.Zero){DestroyWindow(backing);backing=IntPtr.Zero;}
        if(dock!=null)dock.SetMinimizing(false);
        dock=null;Source=IntPtr.Zero;CurrentFrame=Rectangle.Empty;
        Restoring=committed=preparing=minimizeSent=false;
    }
    public void Dispose(){
        if(current==this)current=null;
        if(hook!=IntPtr.Zero){UnhookWinEvent(hook);hook=IntPtr.Zero;}
        pending=IntPtr.Zero;
        Stop();
        GC.KeepAlive(callback);
    }
}
