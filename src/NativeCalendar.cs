using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using AE=System.Windows.Automation.AutomationElement;

internal static class NativeCalendar {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string cls,string title);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd,StringBuilder name,int size);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out int value,int size);

    // Serialize input without waiting for Explorer or UI Automation on the Dock's UI thread.
    static readonly Queue<bool> requests=new Queue<bool>();
    static bool running;
    internal static void Toggle(bool calendar){
        lock(requests){
            requests.Enqueue(calendar);
            if(running)return;
            var worker=new Thread(Drain){IsBackground=true,Name="SunnyDock system clock"};
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            running=true;
        }
    }
    static void Drain(){
        while(true){
            bool calendar;
            lock(requests){
                if(requests.Count==0){running=false;return;}
                calendar=requests.Dequeue();
            }
            try{
                var clock=ClockButton();
                // Invoke can throw after Explorer has handled the click. Never send a second toggle.
                if(clock!=null)clock.Invoke();
                else Shortcut();
                if(calendar)Expand();
            }catch(Exception ex){Debug.WriteLine(ex.Message);}
        }
    }
    static InvokePattern ClockButton(){
        try{
            var bar=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
            if(bar==IntPtr.Zero)return null;
            var bridge=FindWindowEx(bar,IntPtr.Zero,"Windows.UI.Composition.DesktopWindowContentBridge",null);
            if(bridge==IntPtr.Zero)return null;
            var icons=AE.FromHandle(bridge).FindAll(TreeScope.Descendants,new AndCondition(
                new PropertyCondition(AE.AutomationIdProperty,"SystemTrayIcon"),
                new PropertyCondition(AE.ClassNameProperty,"SystemTray.OmniButton")));
            if(icons.Count!=1)return null;
            var name=icons[0].Current.Name;
            if(!name.Contains("时钟")&&!name.Contains("時鐘")&&name.IndexOf("clock",StringComparison.OrdinalIgnoreCase)<0){
                // The clock's two text blocks are visible only to RawView on some builds.
                var walk=TreeWalker.RawViewWalker;
                bool time=false,date=false;
                for(var child=walk.GetFirstChild(icons[0]);child!=null;child=walk.GetNextSibling(child)){
                    var id=child.Current.AutomationId;
                    time|=id=="TimeInnerTextBlock";date|=id=="DateInnerTextBlock";
                }
                if(!time||!date)return null;
            }
            object pattern;
            return icons[0].TryGetCurrentPattern(InvokePattern.Pattern,out pattern)?pattern as InvokePattern:null;
        }catch(Exception){return null;}
    }

    static bool ShellCard(IntPtr h){
        if(h==IntPtr.Zero||!IsWindowVisible(h))return false;
        var cls=new StringBuilder(64);
        GetClassName(h,cls,cls.Capacity);
        if(cls.ToString()!="Windows.UI.Core.CoreWindow")return false;
        int pid,cloaked;
        if(GetWindowThreadProcessId(h,out pid)==0||DwmGetWindowAttribute(h,14,out cloaked,4)!=0||cloaked!=0)return false;
        using(var host=Process.GetProcessById(pid)){
            return host.ProcessName=="ShellExperienceHost"||host.ProcessName=="ShellHost";
        }
    }
    static AE Child(AE parent,string id){
        return parent.FindFirst(TreeScope.Descendants,new PropertyCondition(AE.AutomationIdProperty,id));
    }
    static void Expand(){
        // On Windows 11 the clock and calendar share a flyout. The hidden month stays
        // in the accessibility tree, so require an explicit "expand" action as well.
        var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<950){
            Thread.Sleep(40);
            lock(requests)if(requests.Count!=0)return;
            var h=GetForegroundWindow();
            if(!ShellCard(h))continue;
            var panel=Child(AE.FromHandle(h),"CalendarCenterGrid");
            if(panel==null)continue;
            var button=Child(panel,"ExpandCollapseButton");
            if(button==null||button.Current.IsOffscreen)continue;
            var label=button.Current.Name;
            if(label!="展开日历"&&label!="展開行事曆"&&label!="展開日曆"&&
               !string.Equals(label,"Expand calendar",StringComparison.OrdinalIgnoreCase))return;
            var month=Child(panel,"CalendarControl");
            if(month!=null&&!month.Current.IsOffscreen)return;
            object pattern;
            if(button.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)&&GetForegroundWindow()==h)
                ((InvokePattern)pattern).Invoke();
            return;
        }
    }

    // The native INPUT union has the size of MOUSEINPUT, including pointer alignment.
    [StructLayout(LayoutKind.Sequential)]
    struct Mouse { public int x,y; public uint data,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Key { public ushort vk,scan; public uint flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Explicit)]
    struct Data { [FieldOffset(0)] public Key key; [FieldOffset(0)] public Mouse mouse; }
    [StructLayout(LayoutKind.Sequential)]
    struct Input {
        public uint type; public Data data;
        public Input(ushort key,uint flags){
            type=1;data=new Data{key=new Key{vk=key,flags=flags}};
        }
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    static void Shortcut(){
        const ushort win=0x5B,alt=0x12,d=0x44;
        const uint extended=1,up=2;
        var keys=new[]{new Input(win,extended),new Input(alt,0),new Input(d,0),
                       new Input(d,up),new Input(alt,up),new Input(win,extended|up)};
        SendInput((uint)keys.Length,keys,Marshal.SizeOf(typeof(Input)));
    }
}
