using System;
using System.Runtime.InteropServices;

public partial class Settings {
    // The native host and editor are x64. These two message parameters
    // contain only glass settings, with no pointers or profile contents.
    const int GlassMessage=0x8000+23;
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern IntPtr FindWindowW(string className,string title);
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern bool PostMessageW(IntPtr window,int message,IntPtr dock,IntPtr widget);

    static IntPtr FindGlassTarget(){
        if(!Shell.NativeMode||Shell.StudioTesting||IntPtr.Size!=8)return IntPtr.Zero;
        return FindWindowW("SunnyDock.Rust.View.1","SunnyDock");
    }
    Func<IntPtr> glassTarget=FindGlassTarget;
    static long Percent(int value){return Math.Min(100,Math.Max(0,value));}
    static IntPtr GlassWord(Finish f,int flag,bool saved){
        long radius=Math.Min(30,Math.Max(6,f.radius));
        return new IntPtr(Percent(f.opacity)|(Percent(f.frost)<<8)|(Percent(f.highlight)<<16)|
            (Percent(f.shadow)<<24)|(Percent(f.refraction)<<32)|(radius<<40)|
            ((long)flag<<48)|((saved?0x54L:0x53L)<<56));
    }
    bool glassPending,glassEditing,layoutPending;
    void PublishGlass(bool saved){
        glassPending=false;
        if(saved)glassEditing=false;
        var target=glassTarget();
        if(target==IntPtr.Zero)return;
        var d=Looks.data;
        bool manual=d.manualWidgetGlass&&d.widgetGlass!=null;
        var dock=Looks.Now;
        PostMessageW(target,GlassMessage,GlassWord(dock,d.mode,false),
            GlassWord(manual?d.widgetGlass:dock,manual?1:0,saved));
    }
    void SaveAppearance(bool glass){
        Looks.Save();
        // Always send the last value, even if the frame timer fired just
        // before release. Only this notification ends the transient preview.
        if(glass)PublishGlass(true);
    }
    void ApplyGlass(){
        Looks.Apply();
        PublishGlass(true);
        Open(0,null);
    }
}
