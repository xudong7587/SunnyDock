using System;
using System.Linq;

// These fixtures always use generated pixels. They never open an HWND or
// touch the desktop, including when invoked by the optional Capture suite.
internal static class CaptureCheck {
    internal static int Run(){
        if(!Shell.StudioTesting)return 2;
        var rect=new Backdrop.Box{left=-810,right=0,top=400,bottom=487};
        var raw=DesktopFrame.Read(rect);
        DockChecks.Check(raw.Length==810*87,"sample size");
        var sample=DesktopFrame.EdgeColors.Sample(rect,3);
        DockChecks.Check(sample.Width==810&&!sample.Differs(DesktopFrame.EdgeColors.Sample(rect,3)),"static bands");
        var colors=new int[810*3];
        sample.Expand(colors,810,3);
        DockChecks.Check(colors[0]==0x005f5c&&colors.Last()==0xfe3f5c,"aligned 4-row and 2-row edges");
        var top=new int[810];
        for(int i=268;i<278;i++)top[i]=0xff0044;
        var narrow=new DesktopFrame.EdgeColors(810,top,null);
        Array.Clear(top,0,top.Length);
        narrow.Expand(colors,810,3);
        DockChecks.Check(colors[267]==0&&colors[268]==0xff0044&&colors[277+1620]==0xff0044&&colors[278]==0,
            "small bright object stays at its own x with no bottom margin");
        var flat=new DesktopFrame.EdgeColors(810,top,null);
        DockChecks.Check(narrow.Differs(flat)&&flat.Differs(new DesktopFrame.EdgeColors(809,new int[809],null)),
            "local change or resized Dock invalidates sample");
        DockChecks.Check(!flat.Differs(new DesktopFrame.EdgeColors(810,Enumerable.Repeat(0x010101,810).ToArray(),null)),
            "slight pixel noise ignored");
        DockChecks.Check(DesktopFrame.EdgeColors.Sample(new Backdrop.Box(),0)==null,"empty plate rejected");
        DockChecks.Check(DesktopFrame.Read(new Backdrop.Box())==null,"empty desktop rejected");
        SunnyStart.TestPreviewReuse(rect);
        Console.WriteLine("PASS local rim positions, idle suppression, repeated preview changes and release");
        return 0;
    }
}
internal partial class SunnyStart {
    internal static void TestPreviewReuse(Backdrop.Box rect){
        var f=Looks.Preset(0);
        var preview=new MenuSnapshot(rect,240,120,true);
        f.frost=0;
        DockChecks.Check(preview.Render(f,0)!=null,"initial preview");
        for(int n=0;n<6;n++){
            f.frost=10+n*12;f.radius=7+n;
            DockChecks.Check(preview.Render(f,n%3)!=null,"material remap");
        }
        preview.Close();
        DockChecks.Check(preview.Render(f,0)==null,"closed preview cannot render");
        var once=new MenuSnapshot(rect,240,120,false);
        DockChecks.Check(once.Render(f,0)!=null&&once.Render(f,0)==null,"menu reads once");
        once.Close();
    }
}
