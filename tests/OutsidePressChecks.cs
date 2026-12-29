using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PixelPoint=System.Drawing.Point;

// Exercise the same post-hit-test handler used for short mouse presses.
// All HWNDs belong to the test. No clicks or movement on the user's desktop.
internal static partial class NativeTools {
    // Paired with the native menu test. No real cursor input or user profile.
    internal static async Task CheckTrayBridge(){
        var address=Environment.GetEnvironmentVariable("SUNNYDOCK_TEST_VIEW").Split(',');
        dockPid=int.Parse(address[0]);
        Shell.NativeMode=true;
        ResidentStart=true;
        Looks.data=Looks.NewDesign();
        LocalStudio.TrackTray(Looks.data);
        using(var port=new PanelPort(delegate{})){
            await port.ExerciseTrayBridge(new PixelPoint(int.Parse(address[1]),int.Parse(address[2])));
        }
    }
    internal static async Task CheckOutsidePress(){
        if(!Shell.StudioTesting)throw new InvalidOperationException();
        using(var port=new PanelPort(delegate{})){
            await port.ExercisePress();
            await port.ExerciseTrayDrag();
        }
    }
    sealed partial class PanelPort {
        internal async Task ExerciseTrayBridge(PixelPoint point){
            var item=new TrayItem{Key="tray:player",Name="Player",Overflow=true,
                Identity=new DockTray.Identity{Size=1,Id=7,Owner=new IntPtr(15)}};
            var neighbor=new TrayItem{Key="tray:neighbor",Name="Other",Overflow=true,
                Identity=new DockTray.Identity{Size=1,Id=11,Owner=new IntPtr(16)}};
            var items=new System.Collections.Generic.List<TrayItem>{item};
            typeof(DockTray).GetField("hidden",System.Reflection.BindingFlags.Static|
                System.Reflection.BindingFlags.NonPublic).SetValue(null,items);
            scanned=DateTime.MaxValue; // never replace our fixture by scanning Explorer
            Command(Tray,point.X,point.Y);
            var original=tray;
            DockChecks.Check(kind==Tray&&original.IsOpen&&!automatic,"open source panel by click");
            const int token=2197;
            trayPress=new TrayPress{Source=new Grid(),Item=item,Token=token,Waiting=Stopwatch.StartNew()};
            SetProp(port.Handle,Prefix+"Drag",new IntPtr(token));
            DockChecks.Check(PostToDock(WM_APP+29,new IntPtr(token),false,DragPosition(point)),"send popup drop");
            var time=Stopwatch.StartNew();
            while(trayPress!=null&&time.ElapsedMilliseconds<3000)await Task.Delay(10);
            DockChecks.Check(TrayPin.Pinned(item.PinKey)&&Looks.data.rightOrder[0]==item.PinKey,"drop before first widget");
            DockChecks.Check(!original.IsOpen&&TrayClosed()&&Widgets.OverflowItems().Count==0,"last icon leaves no empty tray");
            items.Add(neighbor);
            for(int step=1;step<=3;step++){
                while(!PreviewingReturn()&&time.ElapsedMilliseconds<9000)await Task.Delay(8);
                DockChecks.Check(PreviewingReturn()&&tray.IsOpen&&TrayPin.Pinned(item.PinKey)&&
                    !Widgets.OverflowItems().Contains(item),"return preview cannot move the button");
                var panel=(Grid)((Border)tray.Child).Child;
                var list=(System.Windows.Controls.Primitives.UniformGrid)panel.Children[1];
                DockChecks.Check(list.Children.Count==2&&
                    System.Windows.Automation.AutomationProperties.GetName(list.Children[0])=="松开以移回展开面板"&&
                    ((Grid)list.Children[1]).Children.Count==2,"return target and dimmed neighbor");
                DockChecks.Check(PostToDock(WM_APP+31,new IntPtr(step),false),"preview visible");
                while(PreviewingReturn()&&time.ElapsedMilliseconds<9000)await Task.Delay(8);
                if(step==1)DockChecks.Check(kind==0&&TrayPin.Pinned(item.PinKey),"cancel closes temporary preview");
                if(step==2)DockChecks.Check(!automatic&&kind==Tray&&tray.IsOpen&&TrayPin.Pinned(item.PinKey),
                    "cancel preserves a manually opened tray");
                if(step<3)DockChecks.Check(PostToDock(WM_APP+31,new IntPtr(-step),false),"preview restored");
            }
            while(TrayPin.Pinned(item.PinKey)&&time.ElapsedMilliseconds<9500)await Task.Delay(10);
            DockChecks.Check(!TrayPin.Pinned(item.PinKey)&&Widgets.OverflowItems().Contains(item),"drag back to popup");
            DockChecks.Check(TrayClosed(),"return dismisses the previously clicked tray");
            Command(Tray,point.X,point.Y);
            var reopened=tray;
            await Dispatcher.Yield(DispatcherPriority.Background);
            DockChecks.Check(kind==Tray&&reopened.IsOpen&&!automatic,"reopen tray after drop");
            EndReturnPreview(true);
            DockChecks.Check(reopened.IsOpen,"late preview cleanup leaves the new panel alone");
            Close();
            // Repeat with an automatic panel as the source, and a temporary
            // drop preview as the destination. No real input or Explorer data.
            Command(Tray+3,point.X,point.Y);
            var hoverTray=tray;
            DockChecks.Check(automatic&&hoverTray.IsOpen,"hover source");
            trayPress=new TrayPress{Source=new Grid(),Item=item,Token=token+1,Waiting=Stopwatch.StartNew()};
            SetProp(port.Handle,Prefix+"Drag",new IntPtr(token+1));
            DockChecks.Check(PostToDock(WM_APP+29,new IntPtr(token+1),false,DragPosition(point)),"send second drop");
            while(trayPress!=null&&time.ElapsedMilliseconds<11000)await Task.Delay(10);
            DockChecks.Check(TrayClosed()&&!hoverTray.IsOpen&&TrayPin.Pinned(item.PinKey),"dismiss hover source");
            DockChecks.Check(PostToDock(WM_APP+31,new IntPtr(-3),false),"hover source closed");
            while(!PreviewingReturn()&&time.ElapsedMilliseconds<12000)await Task.Delay(8);
            var temporary=tray;
            DockChecks.Check(openedForDrop&&automatic&&temporary.IsOpen,"temporary drop preview");
            DockChecks.Check(PostToDock(WM_APP+31,new IntPtr(4),false),"temporary preview visible");
            while(TrayPin.Pinned(item.PinKey)&&time.ElapsedMilliseconds<13000)await Task.Delay(8);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            DockChecks.Check(TrayClosed()&&!temporary.IsOpen&&!anchor.IsVisible,"no preview or owner after return");
            Looks.Load();
            DockChecks.Check(!TrayPin.Pinned(item.PinKey),"unpin persists");
        }
        bool TrayClosed(){
            return kind==0&&tray==null&&trayPress==null&&!PanelVisible&&!watch.IsEnabled&&
                GetProp(port.Handle,Prefix+"Kind")==IntPtr.Zero&&GetProp(port.Handle,Prefix+"Hwnd")==IntPtr.Zero&&
                GetProp(port.Handle,Prefix+"Hover")==IntPtr.Zero&&GetProp(port.Handle,Prefix+"Drag")==IntPtr.Zero;
        }
        internal async Task ExerciseTrayDrag(){
            var p=new PixelPoint(-31900,-31870);
            long packed=DragPosition(p);
            DockChecks.Check(unchecked((int)packed)==p.X&&(int)(packed>>32)==p.Y,"negative virtual-screen coordinates");
            using(var sample=new HwndSource(new HwndSourceParameters("Tray.Drag.Check"){
                WindowStyle=unchecked((int)0x80000000),PositionX=-32000,PositionY=-32000,Width=80,Height=80})){
                var source=new Grid{Width=46,Height=46,Background=Brushes.Red};
                var row=new StackPanel{Orientation=Orientation.Horizontal};
                row.Children.Add(source);
                var other=new Grid{Width=30,Height=46};other.Children.Add(new Border{Background=Brushes.Red});
                row.Children.Add(other);sample.RootVisual=row;
                await Dispatcher.Yield(DispatcherPriority.Background);
                kind=Tray;
                try{
                    var press=trayPress=new TrayPress{Source=source,Item=new TrayItem{Key="tray:test"},Origin=new Point(8,31)};
                    var center=source.PointToScreen(press.Origin);
                    TrackTrayPress(press,new PixelPoint((int)center.X,(int)center.Y));
                    DockChecks.Check(press.Token==0&&press.Image==null,"click stays below drag threshold");
                    TrackTrayPress(press,p);
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    DockChecks.Check(press.Token>0&&GetProp(port.Handle,Prefix+"Drag")==new IntPtr(press.Token),"published drag token");
                    DockChecks.Check(press.Image!=null&&((Border)press.Image.RootVisual).ActualWidth>0&&
                        Captured()&&!Outside(sample.Handle),"drag preview keeps hover popup alive");
                    Bounds r;
                    var corner=source.PointToScreen(new Point());
                    DockChecks.Check(GetWindowRect(press.Image.Handle,out r)&&
                        Math.Abs(r.left-p.X+center.X-corner.X)<1&&Math.Abs(r.top-p.Y+center.Y-corner.Y)<1&&
                        source.Opacity==0&&other.Children.Count==2,"off-center grip, single sprite and dimmed sibling");
                    byte dimmed=SampleRed(other);
                    DockChecks.Check(dimmed>=165&&dimmed<=178,"neighbor has two-thirds brightness");
                    DockChecks.Check(PickupOffset(0,1)==0&&PickupOffset(25,1)>0&&PickupOffset(80,1)<0&&
                        PickupOffset(160,1)==0&&PickupOffset(220,2)==0,"single bounded pickup animation");
                    press.Pickup=null;
                    TrackTrayPress(press,new PixelPoint(p.X+17,p.Y-4));
                    Bounds moved;
                    DockChecks.Check(GetWindowRect(press.Image.Handle,out moved)&&moved.left==r.left+17&&moved.top==r.top-4,
                        "pointer delta matches sprite delta");
                    var bitmap=new RenderTargetBitmap(20,20,96,96,PixelFormats.Pbgra32);
                    bitmap.Render(press.Image.RootVisual);
                    var pixel=new byte[4];
                    bitmap.CopyPixels(new Int32Rect(10,10,1,1),pixel,4,0);
                    DockChecks.Check(pixel[2]>0&&pixel[3]>0,"drag preview contains the source image");
                    press.Waiting=Stopwatch.StartNew();
                    ReleasePreview(press);
                    DockChecks.Check(source.Opacity==1&&other.Children.Count==1,"restore source and sibling");
                    DockChecks.Check(SampleRed(other)==255,"restore original brightness");
                    Command(12,press.Token^1,0);
                    DockChecks.Check(press.Image==null&&trayPress==press,"ignore stale drag result");
                    Command(12,press.Token,-1);
                    DockChecks.Check(!Captured()&&TrayClosed(),"reject drop outside dock and dismiss tray");
                    kind=Tray;
                    trayPress=new TrayPress{Source=source,Origin=press.Origin};
                    TrackTrayPress(trayPress,p);
                    Close();
                    DockChecks.Check(!Captured()&&GetProp(port.Handle,Prefix+"Drag")==IntPtr.Zero,"close cancels drag");
                }finally{Close();}
            }
            Console.WriteLine("PASS tray drag threshold, offscreen preview, stale replies and cancellation");
        }
        static byte SampleRed(Grid element){
            element.UpdateLayout();
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())
                dc.DrawRectangle(new VisualBrush(element),null,new Rect(0,0,20,20));
            var image=new RenderTargetBitmap(20,20,96,96,PixelFormats.Pbgra32);
            image.Render(visual);
            var pixel=new byte[4];
            image.CopyPixels(new Int32Rect(10,10,1,1),pixel,4,0);
            return pixel[2];
        }
        internal async Task ExercisePress(){
            var other=new Window{ShowActivated=false,ShowInTaskbar=false};
            var foreign=new WindowInteropHelper(other).EnsureHandle();
            try{
                foreach(int n in new[]{1,2,3}){
                    var sample=new Window{ShowActivated=false,ShowInTaskbar=false,Content=new Slider()};
                    var h=new WindowInteropHelper(sample).EnsureHandle();
                    try{
                        window=sample;kind=n;
                        automatic=false;Publish();
                        ClickTarget(h);
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        DockChecks.Check(kind==n,"interior press preserved "+n);
                        ClickTarget(foreign);
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        DockChecks.Check(kind==0,"outside press closes pinned "+n);
                        window=sample;kind=n;automatic=true;Publish();
                        ClickTarget(foreign);
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        DockChecks.Check(kind==0,"outside press closes hover "+n);
                    }finally{sample.Close();}
                }
            }finally{other.Close();}
            Console.WriteLine("PASS click inside and outside in manual and automatic modes");
        }
    }
}
