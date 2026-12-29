using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;

internal static partial class NativeTools {
    const int WM_APP=0x8000;
    internal static bool PanelVisible {get;private set;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string cls,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    internal static void OpenQuotaSettings(){PostToDock(WM_APP+25,IntPtr.Zero,true);}
    internal static bool RefreshQuota(int request){return PostToDock(WM_APP+27,new IntPtr(request),false);}
    internal static void RaiseDock(IntPtr start){PostToDock(WM_APP+24,start,false);}
    internal static void TrayChanged(){PostToDock(WM_APP+30,IntPtr.Zero,false);}
    static IntPtr NextDockView(IntPtr h){
        if(dockPid<=0)return IntPtr.Zero;
        while((h=FindWindowEx(IntPtr.Zero,h,"SunnyDock.Rust.View.1",null))!=IntPtr.Zero){
            int pid;
            if(GetWindowThreadProcessId(h,out pid)!=0&&pid==dockPid)return h;
        }
        return IntPtr.Zero;
    }
    static bool PostToDock(int message,IntPtr value,bool activate,long detail=0){
        var h=NextDockView(IntPtr.Zero);
        if(h==IntPtr.Zero)return false;
        if(activate)AllowSetForegroundWindow(dockPid);
        return PostMessage(h,message,value,new IntPtr(detail));
    }

    // The native shell sends only coordinates, IDs and indices. No strings,
    // pointers, disk mailbox or synchronous cross-process window calls.
    sealed partial class PanelPort : IDisposable {
        const int First=WM_APP+0x500,Quick=1,Tray=2,Quota=3;
        const string Prefix="SunnyDock.Panel.";
        readonly HwndSource port;
        readonly Action readProfile;
        readonly DispatcherTimer watch=new DispatcherTimer(DispatcherPriority.Input){
            Interval=TimeSpan.FromMilliseconds(16)};
        readonly Stopwatch away=new Stopwatch();
        Window window;
        Popup tray;
        TrayItem[] displayed;
        int kind,heldButtons;
        bool automatic,button,escape,disposed,scanning,waiting,pendingHandle,mouseRegistered;
        DateTime scanned;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern bool SetProp(IntPtr window,string name,IntPtr value);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr GetProp(IntPtr window,string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr RemoveProp(IntPtr window,string name);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Bounds rect);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
        [DllImport("user32.dll")] static extern uint GetMessagePos();
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds {internal int left,top,right,bottom;}

        // A click can begin and end between dispatcher ticks. Subscribe to
        // mouse input only while open, ignoring motion. No global hook,
        // keyboard registration, capture or suppression of legacy input.
        const int WM_INPUT=0xff;
        const uint RIDEV_INPUTSINK=0x100,RIDEV_REMOVE=1,RID_INPUT=0x10000003;
        [StructLayout(LayoutKind.Sequential)]
        struct Device { internal ushort page,usage; internal uint flags; internal IntPtr target; }
        // SunnyDock.Tools is built for x64. RAWINPUTHEADER is 24 bytes and
        // RAWMOUSE.usButtonFlags is the low word at offset 4 in RAWMOUSE.
        [StructLayout(LayoutKind.Explicit,Size=48)]
        struct MousePacket {
            [FieldOffset(0)] internal uint type;
            [FieldOffset(28)] internal ushort buttons;
        }
        [DllImport("user32.dll")] static extern uint GetRegisteredRawInputDevices(
            [Out] Device[] list,ref uint count,uint size);
        [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(
            ref Device item,uint count,uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(
            IntPtr handle,uint command,out MousePacket data,ref uint size,uint header);
        void ListenForClicks(bool listen){
            if(listen==mouseRegistered)return;
            uint size=(uint)Marshal.SizeOf(typeof(Device)),count=0;
            if(GetRegisteredRawInputDevices(null,ref count,size)!=0)return;
            if(count!=0){
                var list=new Device[count];
                if(GetRegisteredRawInputDevices(list,ref count,size)!=count)return;
                // Registrations are per process. Leave any other WPF owner's
                // mouse registration (or entire generic-desktop page) alone.
                var previous=list.FirstOrDefault(d=>d.page==1&&(d.usage==2||d.usage==0));
                if(listen&&previous.page!=0)return;
                if(!listen&&previous.target!=port.Handle){mouseRegistered=false;return;}
            }else if(!listen){mouseRegistered=false;return;}
            var device=new Device{page=1,usage=2,flags=listen?RIDEV_INPUTSINK:RIDEV_REMOVE,
                target=listen?port.Handle:IntPtr.Zero};
            if(RegisterRawInputDevices(ref device,1,size))mouseRegistered=listen;
        }
        static int Buttons(){
            return (GetAsyncKeyState(1)<0?1:0)|(GetAsyncKeyState(2)<0?2:0)|
                (GetAsyncKeyState(4)<0?4:0)|(GetAsyncKeyState(5)<0?8:0)|(GetAsyncKeyState(6)<0?16:0);
        }
        void MouseInput(IntPtr packet){
            uint size=48;
            MousePacket data;
            if(GetRawInputData(packet,RID_INPUT,out data,ref size,24)!=48||data.type!=0||
               (data.buttons&0x155)==0)return; // Left, right, middle, X1 or X2 down.
            uint pos=GetMessagePos();
            var target=WindowFromPoint(new System.Drawing.Point(unchecked((short)pos),unchecked((short)(pos>>16))));
            ClickTarget(target);
        }
        void ClickTarget(IntPtr target){if(Outside(target))QueueClose();}
        void QueueClose(){
            // Closing a WPF Popup from its native hook can reenter layout.
            // A queued close must never apply to the next popup.
            var oldWindow=window;var oldTray=tray;
            port.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                if(!disposed&&kind!=0&&window==oldWindow&&tray==oldTray&&!InTrayMenu())Close();
            }));
        }
        bool Outside(IntPtr target){
            if(target==IntPtr.Zero||target==PanelHandle()||Captured())return false;
            // The native Dock resolves a tile using its animated layout.
            // Closing on the press here would reopen it on the release.
            if(IsDockPress(target))return false;
            var source=HwndSource.FromHwnd(target);
            // A different HWND may already exist before its WPF visual
            // has been attached. Only an actual popup can be a child here.
            if(source!=null&&source.CheckAccess()&&source.RootVisual!=null&&!(source.RootVisual is Window))return false;
            return true;
        }

        internal PanelPort(Action refresh){
            readProfile=refresh;
            string name;
            using(var self=Process.GetCurrentProcess())name="SunnyDock.Native.Panels."+self.Id;
            port=new HwndSource(new HwndSourceParameters(name){
                ParentWindow=new IntPtr(-3),WindowStyle=0,Width=1,Height=1});
            port.AddHook(Receive);
            watch.Tick+=Check;
        }
        IntPtr Receive(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
            if(msg==WM_INPUT&&mouseRegistered&&kind!=0){
                MouseInput(l);
                return IntPtr.Zero; // DefWindowProc must still receive WM_INPUT.
            }
            if(msg<First||msg>First+17)return IntPtr.Zero;
            handled=true;
            int op=msg-First,cx=unchecked((int)w.ToInt64()),edge=unchecked((int)l.ToInt64());
            // Keep modal Win32 callbacks out of the WPF show/close paths.
            port.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                if(disposed)return;
                try{Command(op,cx,edge);}
                catch(Exception e){Shell.Log("Panel request: "+e.GetType().Name);Close();}
            }));
            return IntPtr.Zero;
        }
        void Command(int op,int cx,int edge){
            if(op==17){EndReturnPreview(cx!=0);return;}
            if(op==14||op==15){Close();NativeCalendar.Toggle(op==15);return;}
            if(op==12){TrayDropResult(cx,edge);return;}
            if(op==13){MoveTray(unchecked((uint)cx),edge);return;}
            // This notification carries a request ID and exit status, never
            // panel coordinates. Completion cannot open or dismiss a panel.
            if(op==11){NativeQuotaPanel.CompleteRefresh(cx,edge);return;}
            if(op==0){Close();return;}
            if(op==10){Close();OpenQuotaSettings();return;}
            if(op==9){WarmQuick();RefreshTray();return;}
            if(op==7||op==8){
                button=op==8;
                if(button)away.Reset();
                return;
            }
            bool preview=op==16,hover=op>3;
            uint? dragging=preview?DockDrag():null;
            if(preview&&!dragging.HasValue)return; // a quick drop already finished
            if(hover&&((kind!=0&&!automatic&&!(preview&&kind==Tray))||Captured()||(anchor!=null&&anchor.ResidentCommandsOpen)))return;
            int next=preview?Tray:hover?op-3:op;
            var target=Screen.FromPoint(new System.Drawing.Point(cx,edge));
            if(!target.Bounds.Contains(cx,edge))return;
            if(kind==next&&anchor!=null&&anchor.screen.DeviceName==target.DeviceName&&
                anchor.screen.Bounds==target.Bounds){
                if(preview){
                    // Reuse the current window while the pointer is held.
                    // Cancelling restores it. A completed drop dismisses it.
                    if(anchor.residentTrayPreview!=dragging){
                        anchor.residentTrayPreview=dragging;away.Reset();
                        anchor.RefreshResidentTray(tray);
                    }
                    return;
                }
                if(!hover&&!automatic){Close();return;}
                // Clicking an automatic popup pins its existing surface.
                button=true;away.Reset();
                if(!hover){automatic=false;Publish();}
                return;
            }
            if(preview&&kind!=0&&!automatic)return;
            Close();
            readProfile();
            var owner=Owner(target,cx,edge);
            automatic=hover;button=true;kind=next;PanelVisible=true;
            escape=GetAsyncKeyState(0x1b)<0;
            if(kind==Tray){
                displayed=Widgets.OverflowItems().ToArray();
                waiting=displayed.Length==0&&scanned==default(DateTime);
                owner.bindResidentTrayEntry=BindResidentTrayEntry;
                owner.residentTrayPreview=dragging;
                openedForDrop=preview;
                tray=owner.OpenResidentTray(waiting,readProfile);
                if(tray==null||!tray.IsOpen){Close();return;}
                tray.Closed+=Closed;
                RefreshTray();
            }else{
                window=kind==Quick?owner.OpenResidentQuick(!hover):Usage(owner,cx,edge);
                if(window==null||!window.IsVisible){Close();return;}
                window.Closed+=Closed;
                window.PreviewKeyDown+=KeyDown;
            }
            Publish();
            heldButtons=Buttons();
            ListenForClicks(true);
            watch.Start();
        }
        void WarmQuick(){
            if(disposed)return;
            port.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{
                if(disposed||kind!=0||SunnyStart.IsOpen)return;
                try{
                    if(anchor==null)PrepareAnchor(screen);
                    anchor.PrepareResidentQuick();
                }catch(Exception ex){Shell.Log("Quick preload: "+ex.GetType().Name);}
            }));
        }
        IntPtr PanelHandle(){
            if(window!=null)return new WindowInteropHelper(window).Handle;
            var source=tray==null||tray.Child==null?null:PresentationSource.FromVisual(tray.Child) as HwndSource;
            return source!=null?source.Handle:IntPtr.Zero;
        }
        void Publish(){
            var h=port.Handle;
            if(h==IntPtr.Zero)return;
            if(kind==0){
                RemoveProp(h,Prefix+"Kind");RemoveProp(h,Prefix+"Hwnd");RemoveProp(h,Prefix+"Hover");
                return;
            }
            var hwnd=PanelHandle();
            pendingHandle=hwnd==IntPtr.Zero;
            if(hwnd!=IntPtr.Zero)SetProp(h,Prefix+"Hwnd",hwnd);
            if(automatic)SetProp(h,Prefix+"Hover",new IntPtr(1));
            else RemoveProp(h,Prefix+"Hover");
            SetProp(h,Prefix+"Kind",new IntPtr(kind));
        }
        bool InTrayMenu(){return tray!=null&&anchor!=null&&anchor.TrayMenuActive;}
        bool Captured(){
            return trayPress!=null||InTrayMenu()||(window!=null&&window.IsMouseCaptureWithin)||
                (tray!=null&&tray.Child!=null&&tray.Child.IsMouseCaptureWithin);
        }
        bool ContainsCursor(){
            Bounds b;
            var h=PanelHandle();
            if(h==IntPtr.Zero||!GetWindowRect(h,out b))return false;
            var p=System.Windows.Forms.Cursor.Position;
            return p.X>=b.left&&p.X<b.right&&p.Y>=b.top&&p.Y<b.bottom;
        }
        void Check(object sender,EventArgs e){
            if(pendingHandle)Publish();
            // Remote desktops and synthetic input may not supply raw mouse
            // packets. Only hit-test a new press, never a drag or release.
            int buttons=Buttons(),down=buttons&~heldButtons;
            heldButtons=buttons;
            if(InTrayMenu()){away.Reset();escape=GetAsyncKeyState(0x1b)<0;return;}
            if(PreviewingReturn()){
                // Native capture owns Escape and the release. If its window
                // vanishes, recover without waiting forever for a message.
                escape=GetAsyncKeyState(0x1b)<0;
                if(!away.IsRunning)away.Start();
                else if(away.ElapsedMilliseconds>=300){
                    if(DockDrag().HasValue)away.Reset();
                    else EndReturnPreview(false);
                }
                return;
            }
            if(down!=0&&Outside(WindowFromPoint(System.Windows.Forms.Cursor.Position))){Close();return;}
            // A non-activating popup cannot receive a routed Escape key.
            bool pressed=GetAsyncKeyState(0x1b)<0;
            if(pressed&&!escape){Close();return;}
            escape=pressed;
            if(trayPress!=null){WatchTrayPress(buttons);away.Reset();return;}
            if(!automatic||button||Captured()||ContainsCursor()){away.Reset();return;}
            if(!away.IsRunning)away.Start();
            else if(away.ElapsedMilliseconds>=350){
                if(kind==Tray&&DockDrag().HasValue)away.Reset();
                else Close();
            }
        }
        void KeyDown(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape){e.Handled=true;Close();}
        }
        void Closed(object sender,EventArgs args){
            if(sender==window||sender==tray)Clear();
        }
        void Clear(){
            int previous=kind;
            if(previous==Tray){
                if(anchor!=null){anchor.bindResidentTrayEntry=null;anchor.residentTrayPreview=null;}
                openedForDrop=false;
                CancelTrayPress();
            }
            if(window!=null){window.Closed-=Closed;window.PreviewKeyDown-=KeyDown;}
            if(tray!=null)tray.Closed-=Closed;
            window=null;tray=null;displayed=null;kind=0;PanelVisible=false;
            ListenForClicks(false);
            watch.Stop();away.Reset();
            Publish();
            if(!disposed)SunnyStart.AfterStartHidden();
            var owner=anchor;
            if(owner==null)return;
            if(previous==Quick)owner.FlushResidentQuick(0,WarmQuick);
            // A tray right-click opens its command menu immediately after
            // closing overflow. Keep the transparent owner until that handoff.
            owner.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                if(anchor==owner&&kind==0&&!owner.NativePopupOpen&&owner.IsVisible)owner.Hide();
            }));
        }
        void Close(){
            if(anchor!=null)anchor.CloseResidentCommands();
            if(kind==0)return;
            var old=window;var overflow=tray;
            Clear();
            if(old!=null&&old.IsVisible)old.Close();
            if(overflow!=null)overflow.IsOpen=false;
        }
        Window Usage(Dock owner,int cx,int edge){
            var m=PresentationSource.FromVisual(owner).CompositionTarget.TransformToDevice;
            var b=owner.screen.Bounds;
            double w=Math.Round(380*m.M11),h=Math.Round((NativeQuotaPanel.Height+30)*m.M22);
            Window panel=null;
            var content=NativeQuotaPanel.Create(delegate{if(panel!=null&&window==panel)Close();});
            panel=new Window{
                Title="SunnyDock · Codex 用量",Owner=owner,ShowInTaskbar=false,ShowActivated=!automatic,
                Width=w/m.M11,Height=h/m.M22,UseLayoutRounding=true,SnapsToDevicePixels=true,
                Left=Math.Max(b.Left,Math.Min(Math.Round(cx-w/2),b.Right-w))/m.M11,
                Top=Math.Max(b.Top,Math.Min(Math.Round(edge-3*m.M22)-h,b.Bottom-h))/m.M22,
                Content=new Border{Padding=new Thickness(15),Child=content},
                Topmost=true,AllowsTransparency=true,WindowStyle=WindowStyle.None,
                ResizeMode=ResizeMode.NoResize,Background=Brushes.Transparent};
            panel.SourceInitialized+=delegate{Shell.InitWindow(panel,false);};
            panel.Show();
            return panel;
        }
        void UpdateTray(bool force=false,bool redraw=false){
            if(disposed||kind!=Tray||tray==null||!tray.IsOpen||Captured())return;
            // Don't invalidate a target under the pointer, or recapture
            // the glass for a refresh that did not change a visible icon.
            if(!force&&displayed.Length>0&&ContainsCursor())return;
            var next=Widgets.OverflowItems().ToArray();
            if(!redraw&&!waiting&&next.Length==displayed.Length&&next.Zip(displayed,(a,b)=>
                a.PinKey==b.PinKey&&a.Name==b.Name&&a.Icon==b.Icon&&a.PopupImage==b.PopupImage).All(same=>same))return;
            displayed=next;waiting=false;
            anchor.RefreshResidentTray(tray);Publish();
        }
        async void RefreshTray(){
            if(scanning||DateTime.UtcNow-scanned<TimeSpan.FromSeconds(5))return;
            scanning=true;
            try{
                var scan=DockTray.GetAsync(false);
                if(await Task.WhenAny(scan,Task.Delay(5500))!=scan){
                    // Leave the one STA scan in flight. Never build a queue
                    // of new requests behind an unresponsive Explorer.
                    scanned=DateTime.UtcNow;
                    if(waiting)UpdateTray();
                }
                var next=await scan;
                if(disposed)return;
                Shell.tray=next;
                scanned=DateTime.UtcNow;
                var names=Widgets.OverflowItems().Where(t=>Widgets.Follow(t.Key))
                    .SelectMany(t=>new[]{t.Key,t.BaseKey,t.DistinctStatus?null:t.Executable})
                    .Select(IconStore.Asset).Where(n=>n!=null).Distinct().ToArray();
                if(names.Length>0)await Task.Run(delegate{foreach(var name in names)IconStore.Load(name);});
            }catch(Exception ex){scanned=DateTime.UtcNow;Shell.Log("Tray refresh: "+ex.GetType().Name);}
            finally{scanning=false;}
            FinishQueuedTrayMove();
            try{UpdateTray();}catch(Exception ex){Shell.Log("Tray update: "+ex.GetType().Name);}
        }
        public void Dispose(){
            if(disposed)return;
            disposed=true;Close();
            watch.Stop();watch.Tick-=Check;
            port.RemoveHook(Receive);port.Dispose();
        }
    }
}

public partial class Dock {
    internal Window OpenResidentQuick(bool clicked){return quick.OpenResident(clicked);}
    internal void PrepareResidentQuick(){quick.PrepareResident();}
    internal void FlushResidentQuick(int attempt,Action ready){
        Shell.Later(100,delegate{
            if(quick.IsOpen)return;
            if(quick.SaveHints(attempt>=24))ready();
            else FlushResidentQuick(attempt+1,ready);
        });
    }
    Action refreshTrayProfile;
    internal Popup OpenResidentTray(bool waiting,Action refresh){
        refreshTrayProfile=refresh;
        ShowOverflow(this,waiting);return overflow;
    }
    internal void RefreshResidentTray(Popup popup){
        if(overflow==popup&&popup.IsOpen)FillOverflow(popup,this,false);
    }
    internal void CloseResidentCommands(){if(commands!=null)commands.IsOpen=false;}
    internal bool ResidentCommandsOpen {get{return commands!=null&&commands.IsOpen;}}
}
