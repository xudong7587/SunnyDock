using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Interop;

// Opt-in visual check. One marker inside our own opaque, topmost test
// board. No screenshots, files or inspection of other applications.
internal static class MinimizeHandoffChecks {
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32")] static extern int GetPixel(IntPtr dc,int x,int y);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    static bool HasMarker(Point pt){
        var dc=GetDC(IntPtr.Zero);
        int color;
        try{color=GetPixel(dc,(int)pt.X,(int)pt.Y);}
        finally{ReleaseDC(IntPtr.Zero,dc);}
        int r=color&255,g=(color>>8)&255,b=(color>>16)&255;
        return r>150&&b>90&&r-g>75&&b-g>40;
    }
    static async Task CheckMotion(Point pt,Action click,MinimizeMotion motion,bool restore,string label){
        var sw=Stopwatch.StartNew();
        int before=0,after=0,glitches=0;
        bool changed=false;
        var reader=Task.Run(delegate{
            while(sw.ElapsedMilliseconds<(restore?850:560)){
                bool marker=HasMarker(pt);
                if(marker==restore){changed=true;after++;}
                else if(changed)glitches++;
                else before++;
                System.Threading.Thread.Sleep(1);
            }
        });
        await Task.Delay(40);
        click();
        if(!motion.Playing)await Task.Delay(32);
        DockChecks.Check(motion.Playing&&motion.Restoring==restore,"expected a live handoff");
        await reader;
        Console.WriteLine("{0} marker samples before={1} after={2} reversals={3}",
            label,before,after,glitches);
        DockChecks.Check(before>=2&&after>=2&&glitches==0,"marker blanked or reappeared during handoff");
    }
    internal static async Task Run(Window sample,DockApp item,MinimizeMotion motion){
        var board=new Window{ShowInTaskbar=false,ShowActivated=false,Topmost=true,WindowStyle=WindowStyle.None,
            ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.Manual,
            Left=sample.Left,Top=sample.Top,Width=sample.Width,Height=sample.Height,Background=Brushes.MidnightBlue};
        var h=new WindowInteropHelper(sample).Handle;
        try{
            board.Show();
            sample.Topmost=true;
            sample.Content=null;
            sample.Background=new SolidColorBrush(Color.FromRgb(235,35,166));
            await Task.Delay(220);
            var pt=sample.PointToScreen(new Point(sample.ActualWidth*.5,sample.ActualHeight*.55));
            DockChecks.Check(HasMarker(pt),"fixture covered");
            await CheckMotion(pt,item.Click,motion,false,"minimize");
            DockChecks.Check(IsIconic(h)&&!motion.Playing,"minimize did not finish");
            await CheckMotion(pt,item.Click,motion,true,"restore");
            DockChecks.Check(!IsIconic(h)&&!motion.Playing&&HasMarker(pt),"restore did not finish");
            await CheckMotion(pt,delegate{sample.WindowState=WindowState.Minimized;},motion,false,"title bar");
            await CheckMotion(pt,item.Click,motion,true,"second restore");
        }finally{board.Close();sample.Topmost=false;}
    }
}
