using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

// WPF can throttle Rendering to 30 Hz on an otherwise idle transparent
// window. Sleep on the compositor clock instead. Never wait on the UI
// thread, and leave at most one outstanding frame for a busy dispatcher.
internal sealed class WindowFrameClock:IDisposable {
    [DllImport("dcomp.dll")] static extern uint DCompositionWaitForCompositorClock(uint count,IntPtr handles,uint timeoutMs);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    readonly Dispatcher ui;
    readonly Action frame,deliver,fail;
    volatile bool stopped;
    int posted,submitted,presented;
    // Transitions at the two ends of the animation must wait for actual
    // composition, not an assumed number of milliseconds on the UI thread.
    internal void AfterPresent(){Interlocked.Increment(ref submitted);}
    internal bool Pending {get{return Volatile.Read(ref submitted)!=Volatile.Read(ref presented);}}
    internal WindowFrameClock(Dispatcher ui,Action frame,Action fallback){
        this.ui=ui;this.frame=frame;deliver=Deliver;
        fail=delegate{if(!stopped)fallback();};
        ThreadPool.QueueUserWorkItem(Wait);
    }
    void Wait(object state){
        try{
            while(!stopped){
                int ticket=Volatile.Read(ref submitted);
                if(ticket!=Volatile.Read(ref presented)){
                    if(DwmFlush()<0)break;
                    Volatile.Write(ref presented,ticket);
                }
                if(DCompositionWaitForCompositorClock(0,IntPtr.Zero,100)!=0)break;
                if(stopped||ui.HasShutdownStarted)return;
                if(Interlocked.Exchange(ref posted,1)==0)
                    ui.BeginInvoke(DispatcherPriority.Render,deliver);
            }
        }catch(DllNotFoundException){}
         catch(EntryPointNotFoundException){}
         catch(InvalidOperationException){return;}
        if(stopped||ui.HasShutdownStarted)return;
        try{ui.BeginInvoke(DispatcherPriority.Normal,fail);}
        catch(InvalidOperationException){} // Dispatcher closed during the wait.
    }
    void Deliver(){
        Interlocked.Exchange(ref posted,0);
        if(!stopped)frame();
    }
    public void Dispose(){stopped=true;}
}
