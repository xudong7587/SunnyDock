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
            typeof(DockTray).GetField("hidden",System.Reflection.BindingFlags.Static|
                System.Reflection.BindingFlags.NonPublic).SetValue(null,new System.Collections.Generic.List<TrayItem>{item});
            scanned=DateTime.UtcNow;
            kind=Tray;
            const int token=2197;
            trayPress=new TrayPress{Source=new Grid(),Item=item,Token=token,Waiting=Stopwatch.StartNew()};
            SetProp(port.Handle,Prefix+"Drag",new IntPtr(token));
            DockChecks.Check(PostToDock(WM_APP+29,new IntPtr(token),false,DragPosition(point)),"send popup drop");
            var time=Stopwatch.StartNew();
            while(trayPress!=null&&time.ElapsedMilliseconds<3000)await Task.Delay(10);
            DockChecks.Check(TrayPin.Pinned(item.PinKey)&&Looks.data.rightOrder[0]==item.PinKey,"drop before first widget");
            while(TrayPin.Pinned(item.PinKey)&&time.ElapsedMilliseconds<4000)await Task.Delay(10);
            DockChecks.Check(!TrayPin.Pinned(item.PinKey)&&Widgets.OverflowItems().Contains(item),"drag back to popup");
            Looks.Load();
            DockChecks.Check(!TrayPin.Pinned(item.PinKey),"unpin persists");
        }
        internal async Task ExerciseTrayDrag(){
            var p=new PixelPoint(-31900,-31870);
            long packed=DragPosition(p);
            DockChecks.Check(unchecked((int)packed)==p.X&&(int)(packed>>32)==p.Y,"negative virtual-screen coordinates");
            using(var sample=new HwndSource(new HwndSourceParameters("Tray.Drag.Check"){
                WindowStyle=unchecked((int)0x80000000),PositionX=-32000,PositionY=-32000,Width=80,Height=80})){
                var source=new Grid{Width=46,Height=46,Background=Brushes.Red};
                sample.RootVisual=source;
                await Dispatcher.Yield(DispatcherPriority.Background);
                kind=Tray;
                try{
                    var press=trayPress=new TrayPress{Source=source,Item=new TrayItem{Key="tray:test"},Origin=new Point(20,20)};
                    var center=source.PointToScreen(press.Origin);
                    TrackTrayPress(press,new PixelPoint((int)center.X,(int)center.Y));
                    DockChecks.Check(press.Token==0&&press.Image==null,"click stays below drag threshold");
                    TrackTrayPress(press,p);
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    DockChecks.Check(press.Token>0&&GetProp(port.Handle,Prefix+"Drag")==new IntPtr(press.Token),"published drag token");
                    DockChecks.Check(press.Image!=null&&((Border)press.Image.RootVisual).ActualWidth>0&&
                        Captured()&&!Outside(sample.Handle),"drag preview keeps hover popup alive");
                    var bitmap=new RenderTargetBitmap(20,20,96,96,PixelFormats.Pbgra32);
                    bitmap.Render(press.Image.RootVisual);
                    var pixel=new byte[4];
                    bitmap.CopyPixels(new Int32Rect(10,10,1,1),pixel,4,0);
                    DockChecks.Check(pixel[2]>0&&pixel[3]>0,"drag preview contains the source image");
                    press.Waiting=Stopwatch.StartNew();
                    ReleasePreview(press);
                    Command(12,press.Token^1,0);
                    DockChecks.Check(press.Image==null&&trayPress==press,"ignore stale drag result");
                    Command(12,press.Token,-1);
                    DockChecks.Check(!Captured()&&GetProp(port.Handle,Prefix+"Drag")==IntPtr.Zero,"reject drop outside dock");
                    trayPress=new TrayPress{Source=source,Origin=press.Origin};
                    TrackTrayPress(trayPress,p);
                    Close();
                    DockChecks.Check(!Captured()&&GetProp(port.Handle,Prefix+"Drag")==IntPtr.Zero,"close cancels drag");
                }finally{Close();}
            }
            Console.WriteLine("PASS tray drag threshold, offscreen preview, stale replies and cancellation");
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
