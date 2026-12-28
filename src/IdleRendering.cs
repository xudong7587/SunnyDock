using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32.SafeHandles;

// The WPF composition thread is shared by both displays. Measure only that
// thread: a busy icon generator or application scan isn't a rendering fault.
internal sealed class IdleRendering : IDisposable {
    [DllImport("kernel32")] static extern SafeWaitHandle OpenThread(int access,bool inherit,int id);
    [DllImport("kernel32")] static extern int GetProcessIdOfThread(SafeWaitHandle thread);
    [DllImport("kernel32")] static extern bool GetThreadTimes(SafeWaitHandle thread,out long created,
        out long exited,out long kernel,out long user);
    [DllImport("ntdll")] static extern int NtQueryInformationThread(SafeWaitHandle thread,int info,
        out IntPtr address,int size,IntPtr returned);

    // One background lookup in our own process. If this WPF runtime does
    // not expose its worker, leave normal rendering alone.
    static SafeWaitHandle FindWorker(){
        try{
            using(var process=Process.GetCurrentProcess()){
                foreach(ProcessModule m in process.Modules){
                    if(!String.Equals(m.ModuleName,"wpfgfx_v0400.dll",StringComparison.OrdinalIgnoreCase))continue;
                    long start=m.BaseAddress.ToInt64(),end=start+m.ModuleMemorySize;
                    foreach(ProcessThread t in process.Threads){
                        var handle=OpenThread(0x40,false,t.Id); // THREAD_QUERY_INFORMATION
                        bool found=false;
                        try{
                            IntPtr address;
                            found=!handle.IsInvalid&&GetProcessIdOfThread(handle)==process.Id&&
                                NtQueryInformationThread(handle,9,out address,IntPtr.Size,IntPtr.Zero)==0&&
                                address.ToInt64()>=start&&address.ToInt64()<end;
                            if(found)return handle;
                        }finally{if(!found)handle.Dispose();}
                    }
                    break;
                }
            }
        }catch(Exception ex){Shell.Log("Render counter unavailable: "+ex.GetType().Name);}
        return null;
    }
    SafeWaitHandle worker;
    bool disposed;
    long lastMs=-1,lastCpu,blockedUntil;
    int hot;
    readonly Stopwatch elapsed=Stopwatch.StartNew();
    internal async Task Start(){
        var handle=await Task.Run(()=>FindWorker());
        if(disposed){if(handle!=null)handle.Dispose();return;}
        worker=handle;
        if(handle==null)Shell.Log("WPF render counter unavailable");
    }
    public void Dispose(){
        disposed=true;
        if(worker!=null){worker.Dispose();worker=null;}
    }
    internal bool Read(out long cpu){
        cpu=0;
        long created,exited,kernel,user;
        if(worker==null||!GetThreadTimes(worker,out created,out exited,out kernel,out user))return false;
        cpu=(kernel+user)/TimeSpan.TicksPerMillisecond;
        return true;
    }
    internal bool Sample(long now,long cpu,bool idle){
        long span=now-lastMs,used=cpu-lastCpu;
        bool pressure=lastMs>=0&&idle&&now>=blockedUntil&&span>=1000&&span<=2500&&used*100>=span*30;
        lastMs=now;lastCpu=cpu;
        hot=pressure?hot+1:0;
        if(hot<3)return false;
        hot=0;blockedUntil=now+60000;
        return true;
    }
    internal void Poll(){
        long cpu;
        if(!Read(out cpu))return;
        bool idle=!Shell.Quitting&&!SunnyStart.IsOpen&&Mouse.Captured==null;
        bool visible=false;
        foreach(var v in Shell.views)if(v.IsVisible){
            visible=true;
            if(!v.CanSampleEdges)idle=false;
        }
        if(!Sample(elapsed.ElapsedMilliseconds,cpu,idle&&visible))return;
        int count=0;
        foreach(var v in Shell.views)if(v.IsVisible){v.RefreshRenderCaches();count++;}
        Shell.Log("Sustained idle WPF load, refreshed caches on displays="+count);
    }
}

public partial class Dock {
    // Replace just the cached surfaces in one layout pass, retaining the
    // visual tree, current glass, HWND, focus and hardware acceleration.
    internal void RefreshRenderCaches(){
        SetCacheScale(boardCache.RenderAtScale,glyphCache.RenderAtScale,true);
        LayoutZoom(0,false,0,true);
        canvas.InvalidateVisual();
    }
    void SetCacheScale(double board,double glyph,bool force=false){
        if(force||boardCache.RenderAtScale!=board){
            boardCache=new BitmapCache(board);
            boardCache.Freeze();
            plateLayer.CacheMode=boardCache;
        }
        if(force||glyphCache.RenderAtScale!=glyph){
            glyphCache=new BitmapCache(glyph);
            glyphCache.Freeze();
            foreach(var tile in tiles)if(tile.grow)tile.glyphLayer.CacheMode=glyphCache;
        }
    }
}
