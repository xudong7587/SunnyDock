using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

partial class SunnyStart {
    const int NoTransitions=3, Cloak=13;
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    static bool SetAttribute(IntPtr hwnd,int attribute,int value){
        return hwnd!=IntPtr.Zero&&DwmSetWindowAttribute(hwnd,attribute,ref value,sizeof(int))>=0;
    }
    static void DisableTransitions(IntPtr hwnd){SetAttribute(hwnd,NoTransitions,1);}

    // Hide() suspends rendering of the layered HWND. A WPF opacity change
    // just before Hide therefore need not clear the last presented pixels.
    // Cloak the native window before Show, while WPF can still compose it.
    IntPtr surfaceHandle;
    bool cloaked,discardHost,presented;
    TimeSpan? firstRender;
    DispatcherTimer presentationLimit;
    void PrepareSurface(Window window){
        surfaceHandle=new WindowInteropHelper(window).EnsureHandle();
        cloaked=SetAttribute(surfaceHandle,Cloak,1);
        // When native cloaking is unavailable, keep the WPF gate and use a
        // clean HWND on the next opening rather than reshowing stale pixels.
        discardHost=!cloaked;
    }
    void CommitSurface(){
        if(presented||presentationLimit!=null)return;
        if(!cloaked){RevealSurface();return;}
        // Rendering is raised BEFORE composition. Only release on the next
        // distinct render, after one pass containing the completed menu.
        presentationLimit=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
        presentationLimit.Tick+=OnPresentationLimit;
        presentationLimit.Start();
        CompositionTarget.Rendering+=OnMenuRender;
    }
    void OnMenuRender(object sender,EventArgs args){
        var time=((RenderingEventArgs)args).RenderingTime;
        if(!firstRender.HasValue){firstRender=time;return;}
        if(time!=firstRender.Value)RevealSurface();
    }
    void OnPresentationLimit(object sender,EventArgs args){RevealSurface();}
    void StopPresentation(){
        if(presentationLimit==null)return;
        CompositionTarget.Rendering-=OnMenuRender;
        presentationLimit.Stop();
        presentationLimit.Tick-=OnPresentationLimit;
        presentationLimit=null;
    }
    void RevealSurface(){
        StopPresentation();
        var window=host;
        if(closing||presented||active!=this||window==null||window.Content!=this||
            new WindowInteropHelper(window).Handle!=surfaceHandle)return;
        // A click in a different window can arrive during the first frame.
        // Do not reveal or reactivate over the user's new target.
        if(!preview&&!window.IsActive&&deactivatedBeforeReveal==opening)DismissFromOutside();
        if(outsideTimer!=null)CheckOutsidePress(outsideTimer,EventArgs.Empty);
        if(closing)return;
        if(cloaked&&!SetAttribute(surfaceHandle,Cloak,0)){
            // Do not leave an invisible, focused window in the foreground.
            discardHost=true;
            Shell.Log("Start native presentation unavailable");
            DismissMenu();
            return;
        }
        cloaked=false;presented=true;
        if(!preview&&!Shell.StudioTesting&&!window.IsActive)window.Activate();
        if(!preview&&NativeTools.ResidentStart)NativeTools.RaiseDock(surfaceHandle);
    }
    void ReleaseSurface(Window window){
        // Cancelled opens may not have reached the render callbacks.
        if(cloaked&&!SetAttribute(surfaceHandle,Cloak,0))discardHost=true;
        cloaked=false;
        if(discardHost)window.Close();
    }
}
