using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;

// A private, non-interactive magnifier reads just the physical glass rectangle.
// Its filter belongs to this reader: it never hides the Dock from other apps,
// changes display affinity or writes a desktop image to a file.
internal sealed class Backdrop {
    [StructLayout(LayoutKind.Sequential)]
    internal struct Box {
        public int left,top,right,bottom;
        public int W {get{return right-left;}}
        public int H {get{return bottom-top;}}
    }
    [StructLayout(LayoutKind.Sequential)] struct Header {
        public uint width,height; public Guid format; public uint stride,offset; public UIntPtr length;
    }
    delegate bool Scaling(IntPtr window,IntPtr data,Header source,IntPtr dest,Header target,Box full,Box clip,IntPtr dirty);
    [DllImport("Magnification")] static extern bool MagInitialize();
    [DllImport("Magnification")] static extern bool MagUninitialize();
    [DllImport("Magnification")] static extern bool MagSetWindowFilterList(IntPtr h,uint mode,int count,IntPtr[] omit);
    [DllImport("Magnification")] static extern bool MagSetWindowSource(IntPtr h,Box area);
    [DllImport("Magnification")] static extern bool MagSetImageScalingCallback(IntPtr h,Scaling cb);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr inst,IntPtr data);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int ht,uint flags);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h,int cmd);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Box bounds);

    // The native call can block for a DWM frame. Keep the capture HWNDs and
    // their message loop on one background STA, independent of input/hover.
    static Dispatcher worker;
    static readonly Queue<Action> pending=new Queue<Action>();
    static bool requested,ready,stopping;
    static void Post(Action action){
        lock(pending){
            if(stopping)return;
            if(worker!=null){worker.BeginInvoke(action);return;}
            pending.Enqueue(action);
            if(requested)return;
            requested=true;
            Dispatcher.CurrentDispatcher.ShutdownStarted+=delegate{
                lock(pending){
                    stopping=true;pending.Clear();
                    if(worker!=null)worker.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            };
            var thread=new Thread(delegate(){
                try{
                    var loop=Dispatcher.CurrentDispatcher;
                    try{ready=MagInitialize();}catch(Exception ex){Shell.Log("Live glass unavailable: "+ex.Message);}
                    lock(pending){
                        if(stopping)return;
                        worker=loop;
                        while(pending.Count!=0)loop.BeginInvoke(pending.Dequeue());
                    }
                    Dispatcher.Run();
                }finally{if(ready)MagUninitialize();}
            });
            thread.Name="SunnyDock backdrop";thread.IsBackground=true;
            thread.SetApartmentState(ApartmentState.STA);thread.Start();
        }
    }

    readonly Scaling callback;
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    readonly int width,height,mode;
    readonly Finish settings;
    readonly List<IntPtr> omitted=new List<IntPtr>();
    IntPtr[] previous;
    IntPtr host,reader;
    Box area;
    int[] raw;
    bool accepting,received,reported;
    string status;
    volatile bool disposed;
    Glass.Optics optics;
    internal Backdrop(Finish f,int style,int w,int h){
        settings=new Finish{frost=f.frost,highlight=f.highlight,refraction=f.refraction,
            radius=f.radius,opacity=f.opacity,shadow=f.shadow};
        width=w;height=h;mode=style;
        callback=Receive;
    }
    bool Receive(IntPtr window,IntPtr data,Header src,IntPtr dest,Header target,Box full,Box clip,IntPtr dirty){
        if(!accepting||data==IntPtr.Zero||src.width!=area.W||src.height!=area.H)return false;
        int w=area.W,h=area.H;
        ulong end=src.offset+(ulong)(h-1)*src.stride+(uint)(4*w);
        if(src.stride<4*w||end>int.MaxValue||end>src.length.ToUInt64())return false;
        try{
            IntPtr p=IntPtr.Add(data,(int)src.offset);
            if(src.stride==4*w)Marshal.Copy(p,raw,0,w*h);
            else for(int i=0;i<h;i++)Marshal.Copy(IntPtr.Add(p,i*(int)src.stride),raw,i*w,w);
            received=true;
        }catch{return false;}
        return true;
    }
    void Release(){
        accepting=false;
        if(host!=IntPtr.Zero)DestroyWindow(host);
        host=reader=IntPtr.Zero;previous=null;
    }
    bool Position(Box rect){
        if(host==IntPtr.Zero){
            // The alpha-zero host must intersect the monitor for callbacks.
            host=CreateWindowExW(0x080800A0,"Static","",0x80000000,rect.left,rect.top,rect.W,rect.H,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            if(host==IntPtr.Zero||!SetLayeredWindowAttributes(host,0,0,2))return false;
            reader=CreateWindowExW(0,"Magnifier","",0x50000000,0,0,rect.W,rect.H,host,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            if(reader==IntPtr.Zero||!MagSetImageScalingCallback(reader,callback))return false;
            ShowWindow(host,4);
        }else if(!rect.Equals(area)){
            if(!SetWindowPos(host,IntPtr.Zero,rect.left,rect.top,rect.W,rect.H,20))return false;
            if((area.W!=rect.W||area.H!=rect.H)&&!SetWindowPos(reader,IntPtr.Zero,0,0,rect.W,rect.H,20))return false;
        }
        area=rect;
        if(raw==null||raw.Length<rect.W*rect.H)raw=new int[rect.W*rect.H];
        return true;
    }
    bool Filter(IntPtr surface){
        // Occluders above the glass (tooltips, menus, etc.) are not behind it.
        omitted.Clear();omitted.Add(surface);
        IntPtr h=surface;
        for(int n=0;n<128;n++){
            h=GetWindow(h,3); // GW_HWNDPREV
            if(h==IntPtr.Zero||h==surface)break;
            Box b;
            if(h!=host&&IsWindowVisible(h)&&GetWindowRect(h,out b)&&b.left<area.right&&b.top<area.bottom&&
                b.right>area.left&&b.bottom>area.top)omitted.Add(h);
        }
        bool same=previous!=null&&previous.Length==omitted.Count;
        for(int i=0;same&&i<previous.Length;i++)same=previous[i]==omitted[i];
        if(same)return true;
        var next=omitted.ToArray();
        if(!MagSetWindowFilterList(reader,0,next.Length,next))return false;
        previous=next;return true;
    }
    bool Read(IntPtr hwnd,Box rect){
        status="initialize";if(!ready)return false;
        status="visibility";if(!IsWindowVisible(hwnd))return false;
        status="position";if(!Position(rect))return false;
        status="filter";if(!Filter(hwnd))return false;
        status="source";
        received=false;accepting=true;
        try{bool result=MagSetWindowSource(reader,rect);if(!result||!received)status+=" set="+result+" received="+received;return result&&received;}
        finally{accepting=false;}
    }
    internal void Request(IntPtr hwnd,Box rect,Action<ImageBrush,bool> complete){
        Post(delegate{
            if(disposed)return;
            ImageBrush frame=null;
            bool ok=false;
            try{
                if(optics==null)optics=new Glass.Optics(settings,mode,width,height);
                if(!disposed&&Read(hwnd,rect)){
                    if(!disposed)frame=optics.Update(raw,rect.W,rect.H);
                    ok=true;
                }
            }catch(Exception e){if(!reported)Shell.Log("Live glass: "+e.Message);}
            if(!ok&&!disposed){
                Release();optics=null;
                if(!reported)Shell.Log("Live glass: waiting for desktop compositor "+rect.W+"x"+rect.H+" "+status);
                reported=true;
            }
            if(!disposed&&!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Render,new Action(delegate{
                if(!disposed)complete(frame,ok);
            }));
        });
    }
    internal void Stop(){
        disposed=true;
        Post(delegate{Release();optics=null;raw=null;});
    }
}
