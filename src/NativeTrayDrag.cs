using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
            internal PixelPoint Hotspot;
            internal PixelPoint Last;
            internal Stopwatch Pickup;
            internal double Dpi;
            internal Stopwatch Waiting;
        }
        TrayPress trayPress;
        Action queuedMove;

        bool openedForDrop;
        static uint? DockDrag(){
            for(IntPtr h=NextDockView(IntPtr.Zero);h!=IntPtr.Zero;h=NextDockView(h))
                if(GetProp(h,"SunnyDock.Tray.Drag.1")==new IntPtr(1))
                    return unchecked((uint)GetProp(h,"SunnyDock.Tray.Preview.1").ToInt64());
            return null;
        }
        bool PreviewingReturn(){
            return kind==Tray&&anchor!=null&&anchor.residentTrayPreview.HasValue;
        }
        void EndReturnPreview(bool committed){
            if(!PreviewingReturn())return;
            // A temporary drop target never becomes a normal popup. Only
            // cancelling a preview on an existing panel restores its contents.
            if(openedForDrop||committed){Close();return;}
            anchor.residentTrayPreview=null;
            if(automatic)button=false;
            away.Reset();
            UpdateTray(true,true);
        }
        static void FadeSiblings(Grid source,bool fade){
            var panel=source.Parent as Panel;
            if(panel==null)return;
            foreach(var child in panel.Children){
                var grid=child as Grid;
                if(grid!=null&&grid!=source)Dock.ShadeTrayEntry(grid,fade);
            }
        }
        void BindResidentTrayEntry(Grid source,Popup popup,TrayItem item){
            source.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(disposed||tray!=popup||!popup.IsOpen||InTrayMenu()||trayPress!=null||PreviewingReturn())return;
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
                if(press.Waiting.ElapsedMilliseconds>=1500)Close();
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
        // Match the native pickup cue. This offset is visual only; release
        // hit-testing always receives the unmodified cursor position.
        static int PickupOffset(double milliseconds,double dpi){
            double t=Math.Min(1,Math.Max(0,milliseconds/160));
            return (int)Math.Round(2.6*dpi*(1-t)*Math.Sin(t*Math.PI*3));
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
                    var corner=press.Source.PointToScreen(new Point());
                    var grip=press.Source.PointToScreen(press.Origin);
                    press.Hotspot=new PixelPoint((int)Math.Round(grip.X-corner.X),(int)Math.Round(grip.Y-corner.Y));
                    int side=Math.Max(20,(int)Math.Round(Math.Abs(
                        press.Source.PointToScreen(new Point(press.Source.ActualWidth,0)).X-corner.X)));
                    // Snapshot once at the actual monitor scale. A live brush
                    // would keep playing the button's hover/leave animation
                    // and would also disappear when the original is hidden.
                    var visual=new DrawingVisual();
                    using(var dc=visual.RenderOpen())
                        dc.DrawRectangle(new VisualBrush(press.Source),null,new Rect(0,0,side,side));
                    var sprite=new RenderTargetBitmap(side,side,96,96,PixelFormats.Pbgra32);
                    sprite.Render(visual);sprite.Freeze();
                    press.Image=new HwndSource(new HwndSourceParameters("SunnyDock.Tray.Drag"){
                        WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x080000A8,
                        PositionX=p.X-press.Hotspot.X,PositionY=p.Y-press.Hotspot.Y,Width=side,Height=side,UsesPerPixelOpacity=true});
                    press.Image.RootVisual=new Border{Background=new ImageBrush(sprite),IsHitTestVisible=false};
                    var tip=press.Source.ToolTip as ToolTip;
                    if(tip!=null)tip.IsOpen=false;
                    ToolTipService.SetIsEnabled(press.Source,false);
                    press.Source.Opacity=0;
                    FadeSiblings(press.Source,true);
                    if(SystemParameters.ClientAreaAnimation){
                        press.Dpi=PresentationSource.FromVisual(press.Source).CompositionTarget.TransformToDevice.M11;
                        press.Pickup=Stopwatch.StartNew();
                    }
                }catch(Exception ex){
                    Shell.Log("Tray drag preview: "+ex.GetType().Name);
                    CancelTrayPress();return;
                }
            }else if(press.Pickup!=null){
                double age=press.Pickup.Elapsed.TotalMilliseconds;
                if(age>=160)press.Pickup=null;
                else p.X+=PickupOffset(age,press.Dpi);
            }
            if(!first&&p==press.Last)return;
            press.Last=p;
            // Show once. Subsequent moves leave z-order and activation alone.
            SetWindowPos(press.Image.Handle,new IntPtr(-1),p.X-press.Hotspot.X,p.Y-press.Hotspot.Y,0,0,first?0x0051u:0x0015u);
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
            if(!PostToDock(WM_APP+29,new IntPtr(press.Token),false,DragPosition(p)))Close();
        }
        static void ReleasePreview(TrayPress press){
            if(press.Image!=null){
                press.Image.Dispose();press.Image=null;
                press.Source.Opacity=1;
                ToolTipService.SetIsEnabled(press.Source,true);
                FadeSiblings(press.Source,false);
            }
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
            // A matching release ends this popup, even if the only icon
            // was dragged out. Close also releases capture and the drag token.
            Close();
            if(index<0||index>4096||press.Waiting.ElapsedMilliseconds>=1500)return;
            readProfile();
            if(NativeTrayPlacement.Pin(press.Item,index))TrayChanged();
        }
        void TrayPlaced(){
            TrayChanged();
            if(!PreviewingReturn())UpdateTray(true);
        }
        void MoveTray(uint id,int index){
            if(index< -1||index>4096||!NativeTrayPlacement.HasRequest(id,index,dockPid))return;
            // Dismiss only the panel present at release. An Explorer scan
            // may finish after the user has opened an entirely new panel.
            if(kind==Tray&&trayPress==null&&!InTrayMenu())Close();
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

public partial class Dock {
    // Darken only the painted glyph. Reducing button opacity instead would
    // wash the icons out against the light tray and tint transparent corners.
    internal static void ShadeTrayEntry(Grid button,bool shade){
        if(!shade){
            if(button.Children.Count==2)button.Children.RemoveAt(1);
            return;
        }
        if(button.Children.Count!=1)return;
        var glyph=button.Children[0];
        button.Children.Add(new Border{Background=Brushes.Black,Opacity=.33,IsHitTestVisible=false,
            OpacityMask=new VisualBrush(glyph){Stretch=Stretch.None,AlignmentX=AlignmentX.Center,AlignmentY=AlignmentY.Center}});
    }
    static void MarkTrayReturn(Grid button){
        button.Children.Insert(0,new Border{Margin=new Thickness(1),CornerRadius=new CornerRadius(12),
            Background=Skin.Brush("#204088FF"),BorderBrush=Skin.Brush("#B94889ED"),BorderThickness=new Thickness(1.5)});
        System.Windows.Automation.AutomationProperties.SetName(button,"松开以移回展开面板");
    }
}
