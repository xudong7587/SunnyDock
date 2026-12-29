using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// Match drop positions against the exact set of buttons exported to Rust.
// The transport carries only a live position and a one-use ID, never a path.
internal static class NativeTrayPlacement {
    const string Request="SunnyDock.Tray.Move.1";
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string cls,string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h,string name);

    internal static bool HasRequest(uint id,int index,int dockPid){
        if(index< -1||index>4096||dockPid<=0)return false;
        var stamp=new IntPtr(unchecked((long)(((ulong)id<<32)|(uint)(index+2))));
        var h=IntPtr.Zero;
        while((h=FindWindowEx(IntPtr.Zero,h,"SunnyDock.Rust.View.1",null))!=IntPtr.Zero){
            int pid;
            if(GetWindowThreadProcessId(h,out pid)!=0&&pid==dockPid&&GetProp(h,Request)==stamp)
                return RemoveProp(h,Request)==stamp;
        }
        return false;
    }
    internal static uint Id(string key){
        uint value=2166136261;
        foreach(byte b in Encoding.UTF8.GetBytes(key))value=unchecked((value^b)*16777619);
        return value;
    }
    static bool Place(string key,int index){
        var exported=NativeTray.Visible().ToList();
        if(index<0||index>exported.Count)return false;
        var all=Widgets.Visible().ToList();
        int slot=index==exported.Count?all.Count:all.IndexOf(exported[index]);
        return slot>=0&&TrayPin.Pin(key,slot);
    }
    internal static bool Pin(TrayItem item,int index){
        if(item==null||item.Identity.Size==0||!TrayPin.Valid(item.PinKey))return false;
        var live=TrayPin.Resolve(item.PinKey);
        if(live==null||!live.Identity.Equals(item.Identity)||!Widgets.OverflowItems().Contains(live))return false;
        return Place(live.PinKey,index);
    }
    internal static string Find(uint id){
        var matches=NativeTray.Visible().Where(k=>TrayPin.Valid(k)&&Id(k)==id).Take(2).ToArray();
        return matches.Length==1?matches[0]:null;
    }
    internal static bool Move(uint id,int index){
        var key=Find(id);
        if(key==null)return false;
        if(index==-1){TrayPin.Unpin(key);return true;}
        return Place(key,index);
    }
}
