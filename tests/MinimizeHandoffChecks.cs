using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Interop;
using Bitmap=System.Drawing.Bitmap;
using Graphics=System.Drawing.Graphics;

// Only score marker colours inside our own topmost test board. Never
// save captured pixels or inspect other applications.
internal static class MinimizeHandoffChecks {
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32")] static extern int GetPixel(IntPtr dc,int x,int y);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,int flags);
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
        var transitions=new System.Text.StringBuilder();
        var reader=Task.Run(delegate{
            bool last=!restore;
            while(sw.ElapsedMilliseconds<(restore?1040:670)){
                bool marker=HasMarker(pt);
                if(marker!=last){last=marker;transitions.AppendFormat(" {0}ms={1}",sw.ElapsedMilliseconds,marker);}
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
        if(glitches!=0)Console.WriteLine("Marker transitions:{0}",transitions);
        DockChecks.Check(before>=2&&after>=2&&glitches==0,"marker blanked or reappeared during handoff");
    }
    // A second native expansion can be completely hidden at the centre
    // while still sweeping through the area BELOW the restored window.
    sealed class RegularWindow:System.Windows.Forms.Form {
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override System.Windows.Forms.CreateParams CreateParams {
            get{var p=base.CreateParams;p.ExStyle|=0x08040000;return p;}
        }
    }
    static async Task CheckOutside(Window board,DockApp item,MinimizeMotion motion){
        // Tool windows may not receive a taskbar animation at all. Use an
        // independent, non-activating app window for this regression.
        var corner=board.PointToScreen(new Point());
        var bottom=board.PointToScreen(new Point(board.ActualWidth,board.ActualHeight-64));
        using(var test=new RegularWindow{
            Text="SunnyDock · Restore test",TopMost=true,ShowInTaskbar=true,
            StartPosition=System.Windows.Forms.FormStartPosition.Manual,
            Bounds=System.Drawing.Rectangle.FromLTRB((int)corner.X,(int)corner.Y,(int)bottom.X,(int)bottom.Y),
            BackColor=System.Drawing.Color.FromArgb(235,35,166)}){
            test.Show();
            var h=test.Handle;
            item.Windows.Add(h);
            try{
                await Task.Delay(150);
                test.WindowState=System.Windows.Forms.FormWindowState.Minimized;
                await Task.Delay(620);
                DockChecks.Check(IsIconic(h)&&!motion.Playing,"regular test window did not minimize");
                await CheckBelow(board,item,h,motion);
                DockChecks.Check(!IsIconic(h),"regular test window did not restore");
            }finally{item.Windows.Remove(h);}
        }
    }
    static async Task CheckBelow(Window board,DockApp item,IntPtr h,MinimizeMotion motion){
        var start=board.PointToScreen(new Point(8,board.ActualHeight-42));
        var end=board.PointToScreen(new Point(board.ActualWidth-8,board.ActualHeight-42));
        int checks=0,leaks=0;
        var trace=new System.Text.StringBuilder();
        var sw=Stopwatch.StartNew();
        item.Activate(h);
        DockChecks.Check(motion.Restoring&&motion.Playing,"expected a Dock restore");
        await WaitForFullFrame(motion,sw);
        var reader=Task.Run(delegate{
            using(var line=new Bitmap((int)(end.X-start.X),1))
            using(var g=Graphics.FromImage(line)){
                while(sw.ElapsedMilliseconds<990){
                    g.CopyFromScreen((int)start.X,(int)start.Y,0,0,line.Size);
                    for(int x=0;x<line.Width;x+=6){
                        var c=line.GetPixel(x,0);
                        if(c.R>150&&c.B>90&&c.R-c.G>75&&c.B-c.G>40){trace.Append(sw.ElapsedMilliseconds+" ");leaks++;break;}
                    }
                    checks++;
                    System.Threading.Thread.Sleep(1);
                }
            }
        });
        // Simulate the z-order change at foreground activation on unpark.
        // The fixture itself must never take keyboard focus.
        while(IsIconic(h)&&sw.ElapsedMilliseconds<800)await Task.Delay(5);
        bool raised=motion.HasRestoreFrame&&SetWindowPos(h,new IntPtr(-1),0,0,0,0,0x213);
        await reader;
        if(leaks>0)Console.WriteLine("exposed at "+trace);
        DockChecks.Check(raised,"could not exercise topmost activation");
        Console.WriteLine("Below restored window samples={0} second expansion frames={1}",checks,leaks);
        DockChecks.Check(checks>=5&&leaks==0&&!motion.Playing,"native restore visible below completed expansion");
    }
    static async Task WaitForFullFrame(MinimizeMotion motion,Stopwatch sw){
        while(motion.Playing&&motion.CurrentFrame!=motion.FullFrame&&sw.ElapsedMilliseconds<750)await Task.Delay(5);
        DockChecks.Check(motion.Playing&&motion.CurrentFrame==motion.FullFrame,"missing full-size frame");
    }
    internal static async Task Run(Window sample,DockApp item,MinimizeMotion motion){
        var board=new Window{ShowInTaskbar=false,ShowActivated=false,Topmost=true,WindowStyle=WindowStyle.None,
            ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.Manual,
            Left=sample.Left,Top=sample.Top,Width=sample.Width,Height=sample.Height+64,Background=Brushes.MidnightBlue};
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
            await RestoreFlashChecks.Run(sample,item,motion);
            sample.Topmost=false;
            await CheckOutside(board,item,motion);
        }finally{board.Close();sample.Topmost=false;}
    }
}
