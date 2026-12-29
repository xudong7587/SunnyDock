using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Forms=System.Windows.Forms;

// Opt in on an interactive desktop. Only activate this process's own
// notification icon. No context-menu command, including Exit, is invoked.
internal static class TrayMenuChecks {
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr prev,string name,string title);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rect32 box);
    [DllImport("user32.dll")]static extern bool EndMenu();
    [StructLayout(LayoutKind.Sequential)]struct Rect32{internal int left,top,right,bottom;}
    static bool Own(TrayItem item){
        int pid;
        return item.Identity.Size>0&&item.Identity.Owner!=IntPtr.Zero&&
            GetWindowThreadProcessId(item.Identity.Owner,out pid)!=0&&pid==Process.GetCurrentProcess().Id;
    }
    internal static async Task Run(){
        if(!Shell.StudioTesting)throw new InvalidOperationException();
        Shell.NativeMode=true;
        Looks.Load();
        using(var menu=new Forms.ContextMenuStrip())
        using(var icon=new Forms.NotifyIcon()){
            int opened=0,selected=0;
            menu.Items.Add("SunnyDock test");
            menu.Items.Add("退出",null,delegate{selected++;});
            // Do not let a change of foreground app close the fixture before
            // the timer assertion. The classic menu below uses default behavior.
            menu.AutoClose=false;
            menu.Opened+=delegate{opened++;};
            icon.ContextMenuStrip=menu;
            icon.Icon=System.Drawing.SystemIcons.Information;
            icon.Text="SunnyDock native menu check";
            icon.Visible=true;
            try{
                TrayItem entry=null;
                for(int n=0;n<10&&entry==null;n++){
                    await Task.Delay(260);
                    Shell.tray=await DockTray.GetAsync(false);
                    entry=Shell.tray.Concat(DockTray.Hidden).SingleOrDefault(Own);
                }
                DockChecks.Check(entry!=null,"self notification identity");
                Console.WriteLine("own icon found, overflow="+entry.Overflow+" taskbar_visible="+Shell.IsWindowVisible(Shell.Bar));
                bool visible=Shell.IsWindowVisible(Shell.Bar);
                for(int count=1;count<=2;count++){
                    Looks.data.mode=count==1?0:2;
                    var owner=NativeTools.TestTrayOwner();
                    var popup=owner.OpenResidentTray(false,delegate{});
                    CheckLightPanel(popup);
                    await Task.Delay(180);
                    CheckLightPanel(popup);
                    var grid=(UniformGrid)((Grid)((Border)popup.Child).Child).Children[1];
                    int index=Widgets.OverflowItems().FindIndex(Own);
                    DockChecks.Check(index>=0&&popup.IsOpen&&Keyboard.Modifiers==ModifierKeys.None,"test icon in SunnyDock overflow");
                    var tile=(Grid)grid.Children[index];
                    DockChecks.Check(System.Windows.Automation.AutomationProperties.GetName(tile)==entry.Name,"test icon label");
                    var point=tile.PointToScreen(new Point(tile.ActualWidth/2,tile.ActualHeight/2));
                    var watch=Stopwatch.StartNew();
                    tile.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                        {RoutedEvent=UIElement.MouseRightButtonUpEvent});
                    DockChecks.Check(popup.IsOpen&&owner.TrayMenuActive&&!owner.ResidentCommandsOpen,"keep SunnyDock overflow");
                    for(int i=0;i<80&&opened<count&&!owner.ResidentCommandsOpen;i++){
                        await Task.Delay(20);
                        DockChecks.Check(!DockTray.SystemFlyoutVisible(),"system overflow must stay hidden");
                    }
                    Console.WriteLine("popup menu_open="+opened+" time_ms="+watch.ElapsedMilliseconds);
                    await Task.Delay(1120);
                    var box=menu.Bounds;
                    Console.WriteLine("anchor="+point+" actual="+box+" visible="+menu.Visible+" panel="+popup.IsOpen);
                    DockChecks.Check(popup.IsOpen&&owner.TrayMenuActive,"keep panel during menu");
                    NativeTools.CheckMenuHover(popup);
                    DockChecks.Check(opened==count&&menu.Visible&&menu.Items[1].Text=="退出"&&selected==0,
                        "original application context menu");
                    box.Inflate(48,48);
                    DockChecks.Check(box.Contains((int)point.X,(int)point.Y),"menu at SunnyDock icon");
                    DockChecks.Check(!DockTray.SystemFlyoutVisible(),"no Windows overflow");
                    DockChecks.Check(visible==Shell.IsWindowVisible(Shell.Bar),"taskbar restored");
                    menu.Close();
                    await Task.Delay(180);
                    DockChecks.Check(!popup.IsOpen&&!owner.TrayMenuActive,"release panel after menu closes");
                    owner.Hide();
                }
                await CheckClassic(icon);
                await NativeTools.TestTrayOwner().CheckTrayPinMenu(entry);
                icon.Visible=false;
                await Task.Delay(200);
                DockChecks.Check(!await DockTray.DirectMenuAsync(entry,System.Threading.CancellationToken.None)&&opened==2&&selected==0,"ignore removed icon");
                Console.WriteLine("PASS repeat original menu, Exit present, Shift pin menu, no command selected, stale icon ignored");
            }finally{
                menu.Close();icon.Visible=false;
                NativeTools.CloseTestTray();
                DockTray.Stop();
            }
        }
    }
    static void CheckLightPanel(Popup popup){
        var surface=(Grid)((Border)popup.Child).Child;
        var plate=(GlassPlate)surface.Children[0];
        var quick=GlassPlate.LightPanel();
        DockChecks.Check(plate.Background is System.Windows.Media.LinearGradientBrush&&
            plate.Background==quick.Background&&plate.BorderBrush==quick.BorderBrush&&plate.Radius==quick.Radius&&
            plate.Opacity==1&&surface.Children[1].Opacity==1&&plate.Child==null,
            "tray uses Quick Settings light panel immediately and after layout");
    }
    static async Task CheckClassic(Forms.NotifyIcon icon){
        icon.ContextMenuStrip=null;
        using(var native=new Forms.ContextMenu())
        using(var close=new Forms.Timer{Interval=100}){
            int ticks=0;
            bool invoked=false,positioned=false,selected=false;
            native.MenuItems.Add("退出",delegate{selected=true;});
            icon.ContextMenu=native;
            var owner=NativeTools.TestTrayOwner();
            var popup=owner.OpenResidentTray(false,delegate{});
            await Task.Delay(120);
            var grid=(UniformGrid)((Grid)((Border)popup.Child).Child).Children[1];
            var tile=(Grid)grid.Children[Widgets.OverflowItems().FindIndex(Own)];
            var point=tile.PointToScreen(new Point(tile.ActualWidth/2,tile.ActualHeight/2));
            native.Popup+=delegate{invoked=true;close.Start();};
            close.Tick+=delegate{
                IntPtr h=IntPtr.Zero;
                while((h=FindWindowEx(IntPtr.Zero,h,"#32768",null))!=IntPtr.Zero){
                    int pid;Rect32 box;
                    GetWindowThreadProcessId(h,out pid);
                    if(pid!=Process.GetCurrentProcess().Id||!GetWindowRect(h,out box))continue;
                    positioned=point.X>=box.left-50&&point.X<=box.right+50&&point.Y>=box.top-50&&point.Y<=box.bottom+50
                        &&popup.IsOpen&&!DockTray.SystemFlyoutVisible();
                }
                if(++ticks>=6){close.Stop();EndMenu();}
            };
            tile.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                {RoutedEvent=UIElement.MouseRightButtonUpEvent});
            for(int i=0;i<80&&(owner.TrayMenuActive||!invoked);i++)await Task.Delay(25);
            Console.WriteLine("classic invoked="+invoked+" positioned="+positioned+" ticks="+ticks);
            DockChecks.Check(invoked&&positioned&&!selected&&!popup.IsOpen,"classic Win32 menu at tile");
            icon.ContextMenu=null;owner.Hide();
        }
    }
}
public partial class Dock {
    internal async Task CheckTrayPinMenu(TrayItem entry){
        var popup=OpenResidentTray(false,delegate{});
        await RightClickTray(popup,entry,ModifierKeys.Shift,new Point());
        DockChecks.Check(!popup.IsOpen&&ResidentCommandsOpen,"Shift right click opens Dock pin menu");
        CloseResidentCommands();
        Hide();
    }
}
internal static partial class NativeTools {
    internal static void CheckMenuHover(Popup popup){
        using(var panel=new PanelPort(delegate{}))panel.ExerciseTrayMenu(popup);
    }
    sealed partial class PanelPort {
        internal void ExerciseTrayMenu(Popup popup){
            tray=popup;kind=Tray;automatic=true;button=false;
            try{
                DockChecks.Check(Captured()&&!Outside(new IntPtr(-1)),"menu press belongs to tray");
                Check(null,EventArgs.Empty);
                DockChecks.Check(!away.IsRunning&&popup.IsOpen,"menu cancels automatic close timer");
            }finally{tray=null;kind=0;}
        }
    }
    internal static Dock TestTrayOwner(){
        var target=Forms.Screen.PrimaryScreen;
        return Owner(target,target.Bounds.Left+target.Bounds.Width/2,target.Bounds.Bottom-140);
    }
    internal static void CloseTestTray(){if(anchor!=null)anchor.Close();}
}
