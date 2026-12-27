using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

// A live thumbnail can disappear or clear when the app changes state.
// The transparent backing HWND never appears as a separate overlay. Its
// cached pixels become a second thumbnail on the SAME animation host.
internal sealed partial class MinimizeMotion {
    const int Layered=0x80000,Alpha=2;
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,int flags);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,int flags);
    [DllImport("user32")] static extern bool GetWindowDisplayAffinity(IntPtr h,out uint affinity);
    [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h,int command);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
    [DllImport("user32")] static extern bool ValidateRect(IntPtr h,IntPtr rect);
    [DllImport("gdi32")] static extern bool BitBlt(IntPtr target,int x,int y,int w,int h,
        IntPtr source,int left,int top,uint raster);
    IntPtr backing,previousBacking;
    FrameCopy copying;
    partial void CopySubmitted(IntPtr handle);
    WindowThumbnail live;
    Rectangle restoreFrame;
    bool holdAttempted,hadFocus;
    internal static Rectangle RestoreFootprint(Rectangle window,Rectangle monitor){
        if(!monitor.IntersectsWith(window)||window.Width<=0||window.Height<=0)return Rectangle.Empty;
        // With Explorer hidden, the native restore can start anywhere along
        // the taskbar, independently of our icon. Include its path and the
        // window shadow, but never extend the copy onto another monitor.
        return Rectangle.FromLTRB(monitor.Left,Math.Max(monitor.Top,window.Top-32),monitor.Right,monitor.Bottom);
    }
    bool CanKeepFrame(IntPtr focus){
        if(focus==Source)hadFocus=true;
        else if(focus!=IntPtr.Zero&&(hadFocus||focus!=previousFocus))return false;
        if(!IsWindowEnabled(Source))return false;
        var popup=GetLastActivePopup(Source);
        if(popup!=IntPtr.Zero&&popup!=Source&&Shell.IsWindowVisible(popup))return false;
        // The overlay is click-through. Give new input immediate visual
        // feedback even when the app is slow to complete its restore.
        return GetAsyncKeyState(1)>=0&&GetAsyncKeyState(2)>=0&&GetAsyncKeyState(4)>=0;
    }
    void KeepAbove(){
        // The source can itself be topmost. Reorder our non-activating
        // surface only, never change the source's styles or transitions.
        if(host!=IntPtr.Zero)SetWindowPos(host,new IntPtr(-1),0,0,0,0,0x213);
    }
    void CheckTopmostSource(){
        // A topmost app can overtake the host twice, once as it unparks
        // and again when foreground activation arrives on a later frame.
        // Never reorder for unrelated windows, or poll outside the handoff.
        if((GetWindowLongW(Source,-20)&Topmost)==0)return;
        const int Previous=3;
        var h=host;
        for(int i=0;i<16;i++){
            h=GetWindow(h,Previous);
            if(h==IntPtr.Zero)return;
            if(h==Source){KeepAbove();return;}
        }
    }
    // A UHD desktop read can take several display intervals. Only the
    // worker acquires and releases the DCs. Window creation, thumbnail
    // registration and final destruction stay on the owning dispatcher.
    sealed class FrameCopy {
        volatile bool discarded;
        internal readonly IntPtr Handle;
        internal readonly Rectangle Bounds;
        internal readonly Task<bool> Ready;
        internal FrameCopy(IntPtr h,Rectangle bounds){
            Handle=h;Bounds=bounds;
            Ready=Task.Run((Func<bool>)Copy);
        }
        bool Copy(){
            try{
                if(discarded)return false;
                var dst=GetDC(Handle);
                if(dst==IntPtr.Zero)return false;
                try{
                    var screen=GetDC(IntPtr.Zero);
                    if(screen==IntPtr.Zero)return false;
                    try{
                        var r=Bounds;
                        return !discarded&&BitBlt(dst,0,0,r.Width,r.Height,screen,r.X,r.Y,0x40CC0020u);
                    }finally{ReleaseDC(IntPtr.Zero,screen);}
                }finally{ReleaseDC(Handle,dst);}
            }catch(Exception){return false;}
        }
        internal void Discard(System.Windows.Threading.Dispatcher dispatcher){
            // The target HWND must outlive the worker's DC. No continuation
            // here may activate a source, publish a frame or alter a new flight.
            discarded=true;
            if(Ready.IsCompleted){DestroyWindow(Handle);return;}
            Ready.ContinueWith(delegate(Task<bool> finished){
                if(!dispatcher.HasShutdownStarted)
                    dispatcher.InvokeAsync(delegate{DestroyWindow(Handle);});
            },TaskScheduler.Default);
        }
    }
    void CancelCopy(){
        var old=copying;
        copying=null;
        if(old!=null)old.Discard(ui);
    }
    bool BeginCopy(){
        if(Shell.StudioTesting&&Environment.GetEnvironmentVariable("SUNNYDOCK_CHECK_HANDOFF")!="1")return false;
        uint affinity;
        if(GetWindowDisplayAffinity(Source,out affinity)&&affinity!=0)return false;
        var r=Restoring?RestoreFootprint(origin,area):origin;
        if((long)r.Width*r.Height>16777216)r=origin;
        if(!area.Contains(r)||r.Width<32||r.Height<24||(long)r.Width*r.Height>16777216)return false;
        var h=CreateWindowExW(Layered|NoActivate|Transparent|ToolWindow,
            "Static",null,Popup|OwnerDraw,r.X,r.Y,r.Width,r.Height,
            IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(h==IntPtr.Zero)return false;
        try{
            int disabled=1;
            DwmSetWindowAttribute(h,3,ref disabled,4);
            if(!SetLayeredWindowAttributes(h,0,0,Alpha))return false;
            ShowWindow(h,8);
            ValidateRect(h,IntPtr.Zero);
            copying=new FrameCopy(h,r);
            CopySubmitted(h);
            return true;
        }finally{if(copying==null)DestroyWindow(h);}
    }
    bool PublishCopy(){
        var job=copying;
        copying=null;
        var h=job.Handle;
        try{
            if(!job.Ready.Result)return false;
            var r=job.Bounds;
            var frozen=WindowThumbnail.Open(host,h);
            if(frozen==null)return false;
            r.Offset(-area.Left,-area.Top);
            if(frozen.Size!=r.Size||!frozen.Draw(r,255)){frozen.Dispose();return false;}
            // Reversing mid-minimize can leave an existing frozen image.
            // Keep its source alive until the wider replacement is on screen.
            previousBacking=backing;
            backing=h;
            if(Restoring)restoreFrame=r;
            live=image;
            image=frozen;
            frames.AfterPresent();
            return true;
        }finally{if(backing!=h)DestroyWindow(h);}
    }
    bool ReadyForHandoff(){
        if(frames.Pending)return false;
        if(copying!=null){
            if(!copying.Ready.IsCompleted)return false;
            return !PublishCopy();
        }
        ReleasePrevious();
        if(!holdAttempted){
            holdAttempted=true;
            if(BeginCopy())return false;
        }
        return true;
    }
    void ReleasePrevious(){
        if(live!=null){live.Dispose();live=null;}
        if(previousBacking!=IntPtr.Zero){DestroyWindow(previousBacking);previousBacking=IntPtr.Zero;}
    }
}
