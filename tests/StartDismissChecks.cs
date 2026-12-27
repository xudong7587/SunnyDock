using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

partial class SunnyStart {
    // Routed input stays inside the non-activating test windows. No system
    // pointer, keyboard injection, global observers or real captures.
    internal static async Task CheckOutsideDismiss(Settings owner){
        if(!Shell.StudioTesting||host==null||host.Opacity!=0||Shell.views.Count!=0)
            throw new InvalidOperationException();
        int appearance=Looks.data.startAppearance;
        var dock=new Dock(System.Windows.Forms.Screen.PrimaryScreen);
        var area=new Rect(100,100,920,540);
        Func<SunnyStart> open=delegate{
            var menu=TakeMenu(area);
            menu.IsHitTestVisible=false;
            active=menu;
            menu.OpenMenu(owner,area);
            return menu;
        };
        Action press=()=>dock.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){
            RoutedEvent=Mouse.MouseDownEvent,Handled=true});
        Shell.views.Add(dock);
        try{
            Looks.data.startAppearance=0;
            var pending=open();
            DockChecks.Check(!pending.presented&&pending.watchedDocks.Length==1&&pending.outsideTimer==null,
                "outside dismissal armed before reveal without watching real input");
            press();
            pending.CheckDismissed();
            DockChecks.Check(pending.watchedDocks==null&&pending.scene==null,"early click detached Dock and scene");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            DockChecks.Check(!host.IsVisible&&active==null,"late completion cannot reopen menu");
            var shown=open();
            await shown.CheckReveal();
            DockChecks.Check(!shown.NewPress(0)&&shown.NewPress(1)&&!shown.NewPress(1)&&
                shown.NewPress(3)&&!shown.NewPress(0),"press edges only");
            shown.draggingApp=true;press();
            DockChecks.Check(active==shown,"app drag protected");
            shown.draggingApp=false;shown.favoriteHeld=new Border();press();
            DockChecks.Check(active==shown,"favorite drag protected");
            shown.favoriteHeld=null;press();
            DockChecks.Check(active==null&&shown.watchedDocks==null&&shown.brightness==null&&
                shown.menuGlass.Background==Brushes.Transparent,"handled Dock press releases menu pixels");
            var dropped=open();
            await dropped.CheckReveal();
            dropped.draggingApp=true;
            CloseAfterDockDrop();
            dropped.CheckDismissed();
            var demo=Preview(owner,area);
            press();CloseAfterDockDrop();
            DockChecks.Check(active==demo&&demo.watchedDocks==null,"settings preview exemption");
            demo.DismissMenu();
            Console.WriteLine("PASS outside dismissal on Dock press, pending cancellation, drag/drop and preview");
        }finally{
            if(active!=null)active.DismissMenu();
            Shell.views.Remove(dock);dock.Close();
            Looks.data.startAppearance=appearance;
        }
        await Task.Run(new Action(MeasureMenuFrame));
    }
    static void MeasureMenuFrame(){
        // Isolate the current cold-pixel pipeline from native reads and
        // compositor time. Keep the prewarmed geometry, just as on reopen.
        const int w=1108,h=706,passes=4;
        var pixels=DesktopFrame.Read(new Backdrop.Box{right=w,bottom=h});
        var finish=Looks.StartPreset(0);
        Glass.Optics.ForSnapshot(finish,0,w,h);
        var watch=Stopwatch.StartNew();
        for(int i=0;i<passes;i++){
            var lens=Glass.Optics.ForSnapshot(finish,0,w,h);
            int columns;
            try{
                DockChecks.Check(lens.RenderMenu(pixels,w,h)&&lens.Brightness(out columns).Length>0&&
                    lens.Snapshot().IsFrozen,"synthetic glass frame");
            }finally{lens.ReleaseMenuPixels();}
        }
        Console.WriteLine("Start synthetic 1108x706 warm geometry: {0:F2} ms/frame over {1} frames, excluding desktop read and display",
            watch.Elapsed.TotalMilliseconds/passes,passes);
    }
}
