using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

partial class SunnyStart {
    // Deactivation handles regular windows. The Dock explicitly uses
    // WS_EX_NOACTIVATE: observe bubbling presses after the tile has saved
    // its StartButtonPress action, without consuming the original input.
    Dock[] watchedDocks;
    DispatcherTimer outsideTimer;
    int heldButtons,deactivatedBeforeReveal;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);

    static int ButtonState(){
        return (GetAsyncKeyState(1)<0?1:0)|(GetAsyncKeyState(2)<0?2:0)|
               (GetAsyncKeyState(4)<0?4:0)|(GetAsyncKeyState(5)<0?8:0)|(GetAsyncKeyState(6)<0?16:0);
    }
    bool NewPress(int state){
        int down=state&~heldButtons;
        heldButtons=state;
        return down!=0;
    }
    bool OwnsMenuCapture(){
        var popup=Mouse.Captured as ContextMenu;
        return popup!=null&&popup.IsOpen&&popup.PlacementTarget!=null&&
               Window.GetWindow(popup.PlacementTarget)==host;
    }
    void WatchOutside(){
        if(preview)return;
        watchedDocks=Shell.views.ToArray();
        foreach(var dock in watchedDocks)
            dock.AddHandler(Mouse.MouseDownEvent,new MouseButtonEventHandler(DockPressed),true);
        MouseDown+=MarginPressed;
        if(Shell.StudioTesting)return;
        // Other processes can show non-activating windows too. Check only
        // button transitions while this menu is open. No desktop capture,
        // mouse hook or hit test on pointer movement or idle ticks.
        heldButtons=ButtonState();
        outsideTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(30)};
        outsideTimer.Tick+=CheckOutsidePress;
        outsideTimer.Start();
    }
    void StopOutsideWatch(){
        if(watchedDocks!=null){
            foreach(var dock in watchedDocks)
                dock.RemoveHandler(Mouse.MouseDownEvent,new MouseButtonEventHandler(DockPressed));
            watchedDocks=null;
        }
        MouseDown-=MarginPressed;
        if(outsideTimer==null)return;
        outsideTimer.Stop();
        outsideTimer.Tick-=CheckOutsidePress;
        outsideTimer=null;
    }
    void DockPressed(object sender,MouseButtonEventArgs e){DismissFromOutside();}
    void MarginPressed(object sender,MouseButtonEventArgs e){
        // The 8 DIP shadow gutter belongs to the transparent host HWND.
        if(e.OriginalSource==this)DismissFromOutside();
    }
    void CheckOutsidePress(object sender,EventArgs e){
        if(sender!=outsideTimer||!NewPress(ButtonState())||draggingApp||favoriteHeld!=null)return;
        System.Drawing.Point point;
        if(!GetCursorPos(out point))return;
        var target=WindowFromPoint(point);
        if(target==IntPtr.Zero||target==surfaceHandle)return;
        // Rust decides on release whether a Dock press toggles Start.
        // Dismissing here on mouse-down would reopen it on mouse-up.
        if(NativeTools.IsDockPress(target))return;
        var source=HwndSource.FromHwnd(target);
        // WPF popup HWNDs (including app, favorites and power menus) and
        // Dock clicks are handled by WPF. Never preempt the tile handler.
        if(source!=null&&source.CheckAccess()&&(!(source.RootVisual is Window)||source.RootVisual is Dock))return;
        DismissFromOutside();
    }
    void DismissFromOutside(){
        if(active==this&&!preview&&!draggingApp&&favoriteHeld==null)DismissMenu();
    }
    internal static void CloseAfterDockDrop(){
        // The source is still inside its drag loop. A committed drop is
        // different from clicking while dragging or cancelling the drag.
        var menu=active;
        if(menu!=null&&!menu.preview)menu.DismissMenu();
    }
}
