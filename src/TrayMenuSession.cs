using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using D=System.Drawing;
using Screen=System.Windows.Forms.Screen;

// An application owns and draws its menu. Observe only a new popup from
// that process, never take its focus or copy commands into SunnyDock.
internal sealed class TrayMenuSession : IDisposable {
    delegate void WinEvent(IntPtr hook,int ev,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(int first,int last,IntPtr module,WinEvent callback,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,int flag);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder text,int size);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Box r);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
    [StructLayout(LayoutKind.Sequential)]struct Box{public int Left,Top,Right,Bottom;}
    readonly WinEvent callback;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly D.Point target;
    readonly uint pid;
    IntPtr shown,start,menu;
    bool disposed;

    internal TrayMenuSession(TrayItem item,Point anchor){
        target=new D.Point((int)Math.Round(anchor.X),(int)Math.Round(anchor.Y));
        pid=item.MenuPid;
        if(pid==0)return; // A GUID shared across processes has no unambiguous owner.
        callback=OnShow;
        shown=SetWinEventHook(0x8002,0x8002,IntPtr.Zero,callback,pid,0,0);
        start=SetWinEventHook(6,6,IntPtr.Zero,callback,pid,0,0);
    }
    bool Owned(IntPtr h){
        uint current;
        return h!=IntPtr.Zero&&GetWindowThreadProcessId(h,out current)!=0&&current==pid;
    }
    void OnShow(IntPtr hook,int ev,IntPtr h,int obj,int child,uint thread,uint time){
        if(disposed||menu!=IntPtr.Zero||obj!=0||child!=0||!Owned(h)||GetAncestor(h,2)!=h)return;
        try{
            var text=new StringBuilder(128);
            GetClassName(h,text,text.Capacity);
            var cls=text.ToString();
            int style=GetWindowLong(h,-16);
            bool classic=cls=="#32768";
            if(!classic && (style>=0||(style&0x00C00000)!=0||cls=="SysShadow"||
                cls.IndexOf("tooltip",StringComparison.OrdinalIgnoreCase)>=0))return;
            if(!Shell.IsWindowVisible(h))return;
            menu=h;
            // Only reposition identifiable menus. Other custom popup classes
            // usually place themselves at the pointer, already on the tile.
            if(classic||cls.StartsWith("WindowsForms10.Window.",StringComparison.Ordinal)){
                MoveNearTile(h);
            }
        }catch(Exception){}
    }
    void MoveNearTile(IntPtr h){
        Box b;
        if(!GetWindowRect(h,out b))return;
        int w=b.Right-b.Left,hgt=b.Bottom-b.Top;
        var screen=Screen.FromPoint(target).WorkingArea;
        if(w<1||hgt<1||w>screen.Width||hgt>screen.Height)return;
        // Leave an already well-placed menu and its submenu direction alone.
        if(target.X>=b.Left-8&&target.X<=b.Right+8&&target.Y>=b.Top-8&&target.Y<=b.Bottom+8)return;
        int x=target.X+3+w<=screen.Right?target.X+3:target.X-w-3;
        int y=target.Y+hgt<=screen.Bottom?target.Y:target.Y-hgt;
        x=Math.Max(screen.Left,Math.Min(screen.Right-w,x));
        y=Math.Max(screen.Top,Math.Min(screen.Bottom-hgt,y));
        SetWindowPos(h,IntPtr.Zero,x,y,0,0,0x4015); // async, no focus, size or z-order change
    }
    internal async Task<bool> Show(TrayItem entry){
        var delivery=DockTray.DirectMenuAsync(entry,stop.Token);
        // A hung provider should not hold the panel open indefinitely.
        // Cancellation prevents an invocation still queued behind a scan.
        if(await Task.WhenAny(delivery,Task.Delay(2400,stop.Token))==delivery){
            if(!await delivery&&menu==IntPtr.Zero)return false;
        }else if(menu==IntPtr.Zero||disposed)return false;
        var wait=Stopwatch.StartNew();
        while(!disposed&&menu==IntPtr.Zero&&wait.ElapsedMilliseconds<900)await Task.Delay(32);
        while(!disposed&&Owned(menu)&&Shell.IsWindowVisible(menu))await Task.Delay(60);
        return true;
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;stop.Cancel();
        if(shown!=IntPtr.Zero)UnhookWinEvent(shown);
        if(start!=IntPtr.Zero)UnhookWinEvent(start);
        stop.Dispose();
    }
}
