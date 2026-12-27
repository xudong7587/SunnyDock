using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

// Only a physical Win press followed by its matching release is a tap.
// Other keys just cancel the tap. Their identities are never retained.
internal sealed class WinTap {
    int held;
    bool alone;
    internal bool Step(int key,bool up,bool injected,bool blocked){
        if(injected||key!=0x5B&&key!=0x5C){
            alone=false;
            return false;
        }
        int bit=key==0x5B?1:2;
        if(!up){
            if((held&bit)==0)alone=held==0&&!blocked;
            held|=bit;
            return false;
        }
        bool toggle=alone&&held==bit&&!blocked;
        held&=~bit;
        alone=false;
        return toggle;
    }
}

// Windows reserves Win chords. Pass the original modifier down and every
// chord through, and only handle an unmodified tap at release. Run on a
// dedicated message pump so a busy WPF layout cannot block system input.
internal sealed class StartKey : IDisposable {
    const int KeyboardLL=13, Injected=0x10, Up=0x80;
    const uint KeyUp=2, Extended=1;
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SetWindowsHookExW(int id,Hook callback,IntPtr module,uint thread);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    // INPUT's union includes MOUSEINPUT, which determines its native stride.
    [StructLayout(LayoutKind.Sequential)]
    struct MouseSize { public int x,y; public uint data,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Key { public ushort vk,scan; public uint flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Explicit)]
    struct Data { [FieldOffset(0)] public Key key; [FieldOffset(0)] public MouseSize mouse; }
    [StructLayout(LayoutKind.Sequential)]
    struct Input {
        public uint type; public Data data;
        public Input(ushort key,uint flags){
            type=1;data=new Data{key=new Key{vk=key,flags=flags}};
        }
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    readonly WinTap tap=new WinTap();
    readonly Dispatcher ui;
    readonly Action toggle;
    readonly Hook callback;
    volatile Dispatcher pump;
    volatile bool stopping;
    internal volatile bool Enabled;

    internal StartKey(Dispatcher ui,Action toggle){
        this.ui=ui;this.toggle=toggle;callback=OnKey;
        new Thread(Run){IsBackground=true,Name="SunnyDock Start shortcut"}.Start();
    }
    void Run(){
        try{
            pump=Dispatcher.CurrentDispatcher;
            if(stopping)return;
            var hook=SetWindowsHookExW(KeyboardLL,callback,GetModuleHandle(null),0);
            if(hook==IntPtr.Zero){Shell.Log("Start shortcut unavailable: "+Marshal.GetLastWin32Error());return;}
            try{if(!stopping)Dispatcher.Run();}
            finally{UnhookWindowsHookEx(hook);GC.KeepAlive(callback);}
        }catch(Exception ex){Shell.Log("Start shortcut unavailable: "+ex.Message);}
    }
    static bool Modified(){
        return GetAsyncKeyState(0x10)<0||GetAsyncKeyState(0x11)<0||GetAsyncKeyState(0x12)<0;
    }
    IntPtr OnKey(int code,IntPtr message,IntPtr data){
        if(code==0&&!stopping){
            int vk=Marshal.ReadInt32(data),flags=Marshal.ReadInt32(data,8);
            bool win=vk==0x5B||vk==0x5C;
            if(tap.Step(vk,(flags&Up)!=0,(flags&Injected)!=0,!Enabled||win&&Modified())){
                // Mask the shell's standalone shortcut with an unassigned VK
                // and deliver the matching release in the same input batch.
                // On a restricted desktop leave the real release untouched.
                var release=new Input((ushort)vk,KeyUp|Extended);
                release.data.key.scan=(ushort)Marshal.ReadInt32(data,4);
                var keys=new[]{new Input(0xE8,0),new Input(0xE8,KeyUp),release};
                if(SendInput(3,keys,Marshal.SizeOf(typeof(Input)))==3){
                    if(!stopping&&!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Input,toggle);
                    return (IntPtr)1;
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero,code,message,data);
    }
    public void Dispose(){
        stopping=true;
        var worker=pump;
        if(worker!=null&&!worker.HasShutdownStarted)worker.BeginInvokeShutdown(DispatcherPriority.Send);
    }
}
