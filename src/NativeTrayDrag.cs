using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PixelPoint=System.Drawing.Point;
using Forms=System.Windows.Forms;

internal static partial class NativeTools {
    sealed partial class PanelPort {
        // Keep the Explorer identity in this process. The native dock only
        // needs the release point to resolve its animated insertion slot.
        sealed class TrayPress {
            internal TrayItem Item;
            internal Grid Source;
            internal Point Origin;
            internal int Token;
            internal HwndSource Image;
            internal int Side;
            internal PixelPoint Last;
            internal Stopwatch Waiting;
        }
        TrayPress trayPress;
        Action queuedMove;

        static bool DraggingFromDock(){
            for(IntPtr h=NextDockView(IntPtr.Zero);h!=IntPtr.Zero;h=NextDockView(h))
                if(GetProp(h,"SunnyDock.Tray.Drag.1")==new IntPtr(1))return true;
            return false;
        }
        void BindResidentTrayEntry(Grid source,Popup popup,TrayItem item){
            source.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(disposed||tray!=popup||!popup.IsOpen||InTrayMenu()||trayPress!=null)return;
                e.Handled=true;
                trayPress=new TrayPress{Source=source,Item=item,Origin=e.GetPosition(source)};
                away.Reset();
                source.CaptureMouse();
            };
            source.MouseMove+=delegate(object sender,MouseEventArgs e){
                var press=trayPress;
                if(press!=null&&press.Source==source&&press.Waiting==null&&e.LeftButton==MouseButtonState.Pressed)
                    TrackTrayPress(press,Forms.Cursor.Position);
            };
            source.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
                var press=trayPress;
                if(press==null||press.Source!=source||press.Waiting!=null)return;
                e.Handled=true;
                ReleaseTrayPress(press,Forms.Cursor.Position);
            };
        }
        // WPF capture can be limited to the source window on non-activating
        // popups. The existing panel timer also tracks releases outside it.
        void WatchTrayPress(int buttons){
            var press=trayPress;
            if(press.Waiting!=null){
                if(press.Waiting.ElapsedMilliseconds>=1500)CancelTrayPress();
                return;
            }
            // GetAsyncKeyState reports physical buttons, WPF reports logical ones.
            int primary=Forms.SystemInformation.MouseButtonsSwapped?2:1;
            if((buttons&~primary)!=0){CancelTrayPress();return;}
            var p=Forms.Cursor.Position;
            if((buttons&primary)==0)ReleaseTrayPress(press,p);
            else TrackTrayPress(press,p);
        }
        static bool BeyondDragThreshold(Point origin,Point pt){
            return Math.Abs(origin.X-pt.X)>=SystemParameters.MinimumHorizontalDragDistance||
                Math.Abs(origin.Y-pt.Y)>=SystemParameters.MinimumVerticalDragDistance;
        }
        void TrackTrayPress(TrayPress press,PixelPoint p){
            bool first=press.Token==0;
            if(first){
                if(PresentationSource.FromVisual(press.Source)==null){CancelTrayPress();return;}
                if(!BeyondDragThreshold(press.Origin,press.Source.PointFromScreen(new Point(p.X,p.Y))))return;
                press.Token=Math.Max(1,Guid.NewGuid().GetHashCode()&Int32.MaxValue);
                if(!SetProp(port.Handle,Prefix+"Drag",new IntPtr(press.Token))){CancelTrayPress();return;}
                try{
                    // A click-through, non-activating overlay tracks physical
                    // pixels across monitors without taking popup capture.
                    int side=press.Side=Math.Max(20,(int)Math.Round(Math.Abs(
                        press.Source.PointToScreen(new Point(press.Source.ActualWidth,0)).X-
                        press.Source.PointToScreen(new Point()).X)));
                    press.Image=new HwndSource(new HwndSourceParameters("SunnyDock.Tray.Drag"){
                        WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x080000A8,
                        PositionX=p.X-side/2,PositionY=p.Y-side/2,Width=side,Height=side,UsesPerPixelOpacity=true});
                    press.Image.RootVisual=new Border{Background=new VisualBrush(press.Source){Stretch=Stretch.Uniform},
                        Opacity=.9,IsHitTestVisible=false};
                }catch(Exception ex){
                    Shell.Log("Tray drag preview: "+ex.GetType().Name);
                    CancelTrayPress();return;
                }
            }else if(p==press.Last)return;
            press.Last=p;
            // Show once. Subsequent moves leave z-order and activation alone.
            SetWindowPos(press.Image.Handle,new IntPtr(-1),p.X-press.Side/2,p.Y-press.Side/2,0,0,first?0x0051u:0x0015u);
        }
        static long DragPosition(PixelPoint p){
            return unchecked(((long)p.Y<<32)|(uint)p.X);
        }
        void ReleaseTrayPress(TrayPress press,PixelPoint p){
            if(GetAsyncKeyState(0x1b)<0||PresentationSource.FromVisual(press.Source)==null){
                CancelTrayPress();return;
            }
            Point local=press.Source.PointFromScreen(new Point(p.X,p.Y));
            if(press.Token==0&&!BeyondDragThreshold(press.Origin,local)){
                CancelTrayPress();
                if(local.X>=0&&local.Y>=0&&local.X<press.Source.ActualWidth&&local.Y<press.Source.ActualHeight&&
                   anchor!=null&&tray!=null)anchor.OpenTrayEntry(tray,press.Item);
                return;
            }
            // A fast flick can end before WPF delivers the first move.
            if(press.Token==0)TrackTrayPress(press,p);
            if(trayPress!=press)return;
            press.Waiting=Stopwatch.StartNew();
            ReleasePreview(press);
            if(!PostToDock(WM_APP+29,new IntPtr(press.Token),false,DragPosition(p)))CancelTrayPress();
        }
        static void ReleasePreview(TrayPress press){
            if(press.Image!=null){press.Image.Dispose();press.Image=null;}
            if(press.Source.IsMouseCaptured)press.Source.ReleaseMouseCapture();
        }
        void CancelTrayPress(){
            var press=trayPress;
            if(press==null)return;
            trayPress=null;
            if(press.Token!=0)RemoveProp(port.Handle,Prefix+"Drag");
            ReleasePreview(press);
        }
        void TrayDropResult(int token,int index){
            var press=trayPress;
            if(press==null||press.Waiting==null||token!=press.Token||kind!=Tray)return;
            CancelTrayPress();
            if(index<0||index>4096||press.Waiting.ElapsedMilliseconds>=1500)return;
            readProfile();
            if(NativeTrayPlacement.Pin(press.Item,index))TrayPlaced();
        }
        void TrayPlaced(){
            TrayChanged();
            UpdateTray(true);
        }
        void MoveTray(uint id,int index){
            if(index< -1||index>4096||!NativeTrayPlacement.HasRequest(id,index,dockPid))return;
            queuedMove=null;
            readProfile();
            if(NativeTrayPlacement.Move(id,index)){TrayPlaced();return;}
            // A native tile may be ready before the first Explorer scan.
            // Join that scan rather than queueing more cross-process work.
            if(!scanning&&DateTime.UtcNow-scanned<TimeSpan.FromSeconds(5))return;
            var wait=Stopwatch.StartNew();
            queuedMove=delegate{
                if(wait.ElapsedMilliseconds>6000)return;
                readProfile();
                if(NativeTrayPlacement.Move(id,index))TrayPlaced();
            };
            RefreshTray();
        }
        void FinishQueuedTrayMove(){
            var request=queuedMove;
            queuedMove=null;
            if(disposed||request==null)return;
            try{request();}catch(Exception ex){Shell.Log("Tray placement: "+ex.GetType().Name);}
        }
    }
}
