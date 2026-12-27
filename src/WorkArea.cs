using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

// The existing /watch process owns the appbars. Even an abrupt exit of the
// visible dock therefore gets the normal ABM_REMOVE path. Explorer remains
// responsible for the work area, including the taskbar and other appbars.
internal static class DockWorkArea {
    const string Property="SunnyDock.WorkArea.Height.2026";
    const int ABM_NEW=0,ABM_REMOVE=1,ABM_QUERYPOS=2,ABM_SETPOS=3,ABM_WINDOWPOSCHANGED=9;
    const int ABN_POSCHANGED=1,ABE_BOTTOM=3;
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int l,t,r,b;}
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo {
        public int size;public Rect bounds,work;public uint flags;
    }
    [StructLayout(LayoutKind.Sequential)] struct BarData {
        public int size;public IntPtr window;public int callback,edge;
        public Rect rect;public IntPtr param;
    }
    delegate bool WindowCallback(IntPtr h,IntPtr data);
    [DllImport("user32")] static extern bool EnumThreadWindows(uint thread,WindowCallback cb,IntPtr data);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    internal static uint OwnerThread {get{return GetCurrentThreadId();}}
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr h,string name,IntPtr value);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h,string name);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr h,int flags);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,int flags);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
    [DllImport("shell32",ExactSpelling=true)] static extern UIntPtr SHAppBarMessage(int message,ref BarData data);

    public static void Publish(IntPtr h,int height){
        if(h!=IntPtr.Zero&&height>0&&GetProp(h,Property)!=(IntPtr)height)
            SetProp(h,Property,(IntPtr)height);
    }
    sealed class Spacer : Forms.NativeWindow,IDisposable {
        static readonly int changed=RegisterWindowMessage("SunnyDock.WorkArea.Changed");
        static readonly int restart=RegisterWindowMessage("TaskbarCreated");
        bool added,busy,dirty=true;
        int previous=-1,extra;
        Rect last;
        long nextCheck;
        BarData Data(){
            return new BarData{size=Marshal.SizeOf(typeof(BarData)),window=Handle,callback=changed,edge=ABE_BOTTOM};
        }
        public Spacer(Rect b){
            // WS_POPUP + WS_EX_NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT.
            CreateHandle(new Forms.CreateParams{Caption="SunnyDock.WorkArea",
                Style=unchecked((int)0x80000000),ExStyle=0x080800A0,
                X=b.l,Y=b.b-1,Width=b.r-b.l,Height=1});
            if(!SetLayeredWindowAttributes(Handle,0,0,2)){
                DestroyHandle();throw new InvalidOperationException("Transparent work area unavailable");
            }
        }
        protected override void WndProc(ref Forms.Message m){
            if(m.Msg==changed&&m.WParam.ToInt64()==ABN_POSCHANGED){
                dirty=true;m.Result=IntPtr.Zero;return;
            }
            if(m.Msg==restart){
                added=false;extra=0;dirty=true;previous=-1;
            }
            if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;}
            if(m.Msg==0x21){m.Result=(IntPtr)3;return;}
            if(m.Msg==0x1A||m.Msg==0x7E)dirty=true;
            base.WndProc(ref m);
        }
        void Remove(){
            if(added){
                var data=Data();added=false;
                SHAppBarMessage(ABM_REMOVE,ref data);
            }
            extra=0;
        }
        public void Dispose(){
            Remove();
            if(Handle!=IntPtr.Zero)DestroyHandle();
        }
        public void Set(MonitorInfo info,int height,long now){
            if(busy||(!dirty&&height==previous&&now<nextCheck))return;
            busy=true;
            try{
                dirty=false;nextCheck=now+1100;
                var b=info.bounds;
                int top=b.b-height;
                if(added&&previous==height&&info.work.b==top)return;
                previous=height;
                // Work excludes our current contribution. Add it back once,
                // then request just the missing band above the native taskbar.
                int bottom=Math.Min(b.b,info.work.b+extra);
                if(bottom<=top){Remove();return;}
                var data=Data();
                if(!added){
                    if(SHAppBarMessage(ABM_NEW,ref data)==UIntPtr.Zero)return;
                    added=true;
                }
                data=Data();data.rect=b;data.rect.t=top;
                SHAppBarMessage(ABM_QUERYPOS,ref data);
                var slot=data.rect;
                // Some Explorer builds include the current appbar in the
                // query result. Avoid treating its top as a second taskbar.
                if(extra>0&&slot.b==last.t&&info.work.b==last.t)slot.b=last.b;
                int delta=Math.Min(height,bottom-top);
                slot.t=slot.b-delta;
                if(slot.r<=slot.l||slot.t<b.t||slot.b>b.b||slot.b<=b.t)return;
                if(extra==delta&&last.t==slot.t&&last.b==slot.b&&last.l==slot.l&&last.r==slot.r)return;
                data.rect=slot;
                SHAppBarMessage(ABM_SETPOS,ref data);
                last=data.rect;extra=Math.Max(0,last.b-last.t);
                SetWindowPos(Handle,(IntPtr)1,last.l,last.t,last.r-last.l,extra,0x10|0x40);
                SHAppBarMessage(ABM_WINDOWPOSCHANGED,ref data);
            }finally{busy=false;}
        }
    }
    public static void Watch(Process parent,uint ownerThread){
        var bars=new Dictionary<IntPtr,Spacer>();
        var windows=new List<IntPtr>();
        var live=new HashSet<IntPtr>();
        var retired=new List<IntPtr>();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(65)};
        var frame=new DispatcherFrame();
        var elapsed=Stopwatch.StartNew();
        long rescan=0;
        try{
            int parentId=parent.Id;
            timer.Tick+=delegate{
                if(parent.HasExited){frame.Continue=false;return;}
                try{
                    long now=elapsed.ElapsedMilliseconds;
                    if(now>=rescan||windows.Count==0){
                        rescan=now+1050;windows.Clear();
                        // Only the Dock UI thread publishes window heights.
                        // Never traverse every other application's windows.
                        EnumThreadWindows(ownerThread,delegate(IntPtr h,IntPtr state){
                            int id;GetWindowThreadProcessId(h,out id);
                            if(id==parentId&&GetProp(h,Property)!=IntPtr.Zero)windows.Add(h);
                            return true;
                        },IntPtr.Zero);
                    }
                    live.Clear();
                    foreach(var h in windows){
                        int id;GetWindowThreadProcessId(h,out id);
                        if(id!=parentId){rescan=0;continue;}
                        int height=(int)GetProp(h,Property);
                        var monitor=MonitorFromWindow(h,0);
                        var info=new MonitorInfo{size=Marshal.SizeOf(typeof(MonitorInfo))};
                        if(monitor==IntPtr.Zero||!GetMonitorInfo(monitor,ref info)||height<1||
                            height>(info.bounds.b-info.bounds.t)/2||!live.Add(monitor))continue;
                        Spacer spacer;
                        if(!bars.TryGetValue(monitor,out spacer))bars[monitor]=spacer=new Spacer(info.bounds);
                        spacer.Set(info,height,now);
                    }
                    retired.Clear();
                    foreach(var monitor in bars.Keys)if(!live.Contains(monitor))retired.Add(monitor);
                    foreach(var monitor in retired){
                        bars[monitor].Dispose();bars.Remove(monitor);
                    }
                    // Avoid polling at animation rate after login. The HWND
                    // property always contains the latest requested height.
                    if(now>=3000&&timer.Interval.TotalMilliseconds<200)
                        timer.Interval=TimeSpan.FromMilliseconds(220);
                }catch(Exception ex){Shell.Log("Work area: "+ex.Message);frame.Continue=false;}
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }catch(Exception ex){Shell.Log("Work area watcher: "+ex.Message);}
        finally{
            timer.Stop();
            foreach(var spacer in bars.Values)try{spacer.Dispose();}catch{}
            if(!parent.HasExited)parent.WaitForExit();
        }
    }
}
