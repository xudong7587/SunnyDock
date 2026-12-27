using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Rectangle=System.Drawing.Rectangle;
using Screen=System.Windows.Forms.Screen;

// Explicit -Minimize check. The only source is a small, non-activating
// window owned by this process. Visual checks are explicitly opt-in.
internal static class MinimizeMotionChecks {
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h,int command);
    [DllImport("user32")] static extern int GetGuiResources(IntPtr process,int flag);

    internal static int Run(){
        if(!Shell.StudioTesting||Shell.views.Count!=0||Shell.apps.Count!=0)return 2;
        if(!SystemParameters.ClientAreaAnimation||!SystemParameters.MinimizeAnimation){
            Console.WriteLine("SKIP Windows animations are disabled");
            return 0;
        }
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async delegate{
            try{await Exercise();app.Shutdown(0);}
            catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
        };
        return app.Run();
    }
    static async Task WaitFor(Func<bool> ready,string message,int limit=1600){
        var timer=Stopwatch.StartNew();
        while(!ready()){
            DockChecks.Check(timer.ElapsedMilliseconds<limit,message);
            await Task.Delay(8);
        }
    }
    static async Task Restore(IntPtr h,MinimizeMotion motion){
        ShowWindow(h,4); // SW_SHOWNOACTIVATE, never switch away from the user's window.
        await WaitFor(()=>!IsIconic(h)&&!motion.Playing&&motion.Source==IntPtr.Zero,
            "restore must cancel the flight and release the source");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }
    static async Task DockRestore(DockApp item,IntPtr h,MinimizeMotion motion,Rectangle target,int width,bool reverse){
        DockChecks.Check(!IsIconic(h)&&!motion.Playing,"restore fixture must start open");
        item.Click();
        await WaitFor(()=>IsIconic(h)&&motion.Playing&&!motion.Restoring&&motion.Source==h,
            "Dock minimize before restore");
        if(reverse){
            await WaitFor(()=>motion.Playing&&motion.CurrentFrame.Width>0&&motion.CurrentFrame.Width<width*.7,
                "minimize did not reach its middle");
        }else{
            await WaitFor(()=>!motion.Playing&&motion.Source==IntPtr.Zero,"minimize did not settle");
        }
        var before=motion.CurrentFrame;
        DockChecks.Check(IsIconic(h)&&(!reverse||before.Width>width*.3),"expected a minimized source");
        var clock=Stopwatch.StartNew();
        item.Click();
        await WaitFor(()=>motion.Playing&&motion.Restoring&&motion.Source==h&&motion.CurrentFrame.Width>0,
            "click on minimized app must start a restore animation");
        var first=motion.CurrentFrame;
        if(reverse){
            DockChecks.Check(Math.Abs(first.Width-before.Width)<width*.12,
                "mid-flight restore jumped to the icon or full window instead of reversing");
        }else{
            DockChecks.Check(first.Width<width*.35&&target.Contains(first.X+first.Width/2,first.Y+first.Height/2),
                "restore must start at the current Dock icon");
        }
        int previous=first.Width;
        bool repeated=false,covered=false;
        while(motion.Playing){
            var frame=motion.CurrentFrame;
            DockChecks.Check(motion.Restoring&&motion.Source==h&&frame.Width>=previous-1,
                "restore must expand continuously without replay");
            if(frame.Width<width-1)DockChecks.Check(IsIconic(h),"real window surfaced before the expansion");
            if(!IsIconic(h)&&motion.HasRestoreFrame)covered=true;
            if(!reverse&&!repeated&&frame.Width>=width*.55){
                repeated=true;
                item.Activate(h);
                DockChecks.Check(motion.Playing&&motion.Restoring&&motion.Source==h&&motion.CurrentFrame.Width>=frame.Width-1,
                    "duplicate restore request interrupted or reset the flight");
            }
            previous=frame.Width;
            DockChecks.Check(clock.ElapsedMilliseconds<1600,"restore did not finish");
            await Task.Delay(8);
        }
        await WaitFor(()=>!IsIconic(h)&&!motion.Playing&&motion.Source==IntPtr.Zero,
            "restore did not hand off to the actual window");
        DockChecks.Check(previous>width*.85&&(reverse||repeated&&clock.ElapsedMilliseconds>=260),
            "restore must reach full size before handing off");
        if(Environment.GetEnvironmentVariable("SUNNYDOCK_CHECK_HANDOFF")=="1")
            DockChecks.Check(covered&&!motion.HasRestoreFrame,"restore must present and release a fresh handoff frame, including reversals");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Console.WriteLine(reverse?"PASS mid-flight reversal into restored window":"PASS Dock restore and duplicate activation");
    }
    static async Task SwitchWindows(DockApp item,IntPtr h,MinimizeMotion motion){
        // Two windows in one Dock group. A second explicit activation must
        // cancel the first, without sending a stray restore behind it.
        var other=new Window{Width=180,Height=110,ShowInTaskbar=false,ShowActivated=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=48,Top=66,Background=Brushes.SteelBlue};
        other.SourceInitialized+=delegate{Shell.InitWindow(other,false);};
        other.Show();
        var second=new WindowInteropHelper(other).Handle;
        try{
            await Task.Delay(120);
            other.WindowState=WindowState.Minimized;
            await WaitFor(()=>IsIconic(second),"second window minimize");
            item.Click();
            await WaitFor(()=>IsIconic(h)&&!motion.Playing,"first window minimize");
            item.Windows.Add(second);
            item.Activate(second);
            await WaitFor(()=>motion.Restoring&&motion.Source==second&&motion.CurrentFrame.Width>90,"start first selection");
            item.Activate(h);
            await WaitFor(()=>!motion.Playing&&!IsIconic(h),"second selection was lost");
            DockChecks.Check(IsIconic(second),"superseded window unexpectedly restored");
            Console.WriteLine("PASS rapid switch between two minimized windows");
        }finally{item.Windows.Remove(second);other.Close();}
    }
    static async Task Exercise(){
        Looks.Load();
        var dock=new Dock(Screen.PrimaryScreen){Opacity=0,Topmost=false,ShowActivated=false,IsHitTestVisible=false};
        var area=SystemParameters.WorkArea;
        var sample=new Window{
            Title="SunnyDock · Minimize test",ShowActivated=false,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.Manual,ResizeMode=ResizeMode.CanMinimize,
            Left=area.Left+24,Top=area.Top+44,Width=300,Height=186,
            Background=Brushes.SteelBlue,Content=new TextBlock{Text="SunnyDock",FontSize=22,
                Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center}
        };
        sample.SourceInitialized+=delegate{Shell.InitWindow(sample,false);};
        var item=new DockApp{Active=true,Key="minimize-fixture.exe",Name="Fixture",Icon=Settings.Logo};
        try{
            sample.Show();
            var h=new WindowInteropHelper(sample).Handle;
            item.Windows.Add(h);Shell.apps.Add(item);
            Shell.views.Add(dock);
            dock.Show();dock.Position();dock.Populate();dock.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Rectangle target;
            DockChecks.Check(dock.MinimizeTarget(h,out target),"visible test glyph");
            using(var process=Process.GetCurrentProcess())
            using(var motion=new MinimizeMotion()){
                await Task.Delay(100);
                var clock=Stopwatch.StartNew();
                sample.WindowState=WindowState.Minimized;
                await WaitFor(()=>motion.Playing&&motion.Source==h,"native minimize was not observed");
                Rectangle last=Rectangle.Empty;
                int widest=0,frames=0;
                while(motion.Playing){
                    var frame=motion.CurrentFrame;
                    if(frame.Width>0&&frame.Height>0&&frame!=last){
                        widest=Math.Max(widest,frame.Width);frames++;last=frame;
                    }
                    DockChecks.Check(clock.ElapsedMilliseconds<2000,"flight did not finish");
                    await Task.Delay(8);
                }
                DockChecks.Check(IsIconic(h)&&motion.Source==IntPtr.Zero&&clock.ElapsedMilliseconds>=300&&
                    frames>=3&&last.Width<widest*.55&&target.Contains(last.X+last.Width/2,last.Y+last.Height/2),
                    "full-window minimize must shrink into its icon, release the source and leave the app minimized");
                Console.WriteLine("Native minimize observed over {0} ms, width {1} -> {2}",clock.ElapsedMilliseconds,widest,last.Width);
                await Restore(h,motion);
                if(Environment.GetEnvironmentVariable("SUNNYDOCK_CHECK_HANDOFF")=="1")
                    await MinimizeHandoffChecks.Run(sample,item,motion);
                await SwitchWindows(item,h,motion);
                await Task.Delay(120);
                process.Refresh();
                int handles=process.HandleCount,objects=GetGuiResources(process.Handle,1),gdi=GetGuiResources(process.Handle,0);
                // Drive the actual Dock click path, using only our fixture HWND.
                DockChecks.Check(sample.IsVisible&&item.Windows.Count==1&&item.Windows[0]==h,"live test window");
                item.Click();
                await WaitFor(()=>IsIconic(h)&&motion.Playing&&motion.Source==h,"Dock click did not animate");
                await Task.Delay(55);
                DockChecks.Check(motion.Playing,"restore test must interrupt an active flight");
                await Restore(h,motion);
                await Task.Delay(480);
                DockChecks.Check(!IsIconic(h)&&!motion.Playing&&motion.Source==IntPtr.Zero,
                    "late completion after immediate restore");
                await DockRestore(item,h,motion,target,widest,false);
                await DockRestore(item,h,motion,target,widest,true);
                sample.WindowState=WindowState.Minimized;
                await WaitFor(()=>motion.Playing&&motion.Source==h,"flight not rearmed");
                await WaitFor(()=>motion.CurrentFrame.Width<widest*.6,"minimize before disposal");
                item.Click();
                DockChecks.Check(motion.Restoring,"restore before disposal");
                if(Environment.GetEnvironmentVariable("SUNNYDOCK_CHECK_HANDOFF")=="1"){
                    IntPtr surface=IntPtr.Zero;
                    motion.OnNextCopy=delegate(IntPtr handle){surface=handle;motion.Dispose();};
                    await WaitFor(()=>surface!=IntPtr.Zero&&!IsWindow(surface),
                        "copy cancellation must safely release the backing window");
                    Console.WriteLine("PASS disposal during copy, no stale surface");
                }else motion.Dispose();
                await Task.Delay(480);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                process.Refresh();
                int finalHandles=process.HandleCount,finalObjects=GetGuiResources(process.Handle,1),finalGdi=GetGuiResources(process.Handle,0);
                Console.WriteLine("Disposal iconic={0}, playing={1}, source={2}, handles {3}->{4}, USER {5}->{6}",
                    IsIconic(h),motion.Playing,motion.Source,handles,finalHandles,objects,finalObjects);
                Console.WriteLine("GDI objects {0}->{1}",gdi,finalGdi);
                DockChecks.Check(IsIconic(h)&&!motion.Playing&&motion.Source==IntPtr.Zero&&finalHandles<=handles+12&&finalObjects<=objects+2&&finalGdi<=gdi+2,
                    "disposal must release resources and cancel queued restores");
                Console.WriteLine("PASS Dock click, restore, disposal, handles {0}->{1}, USER objects {2}->{3}",
                    handles,finalHandles,objects,finalObjects);
            }
        }finally{
            Shell.views.Remove(dock);Shell.apps.Remove(item);
            sample.Close();dock.Close();
        }
    }
}
