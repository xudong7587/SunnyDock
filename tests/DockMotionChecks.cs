using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

public partial class Dock {
    internal async Task VerifyIdleRendering(){
        if(!Shell.StudioTesting||Opacity!=0)throw new InvalidOperationException();
        // Restoring the app fixture can itself start an exit. Wait for the
        // actual completion before simulating lost messages in isolation.
        await Task.Delay(800);
        DockChecks.Check(motion==null,"idle test must not replace a running animation");
        var originalBoard=boardCache;
        var originalGlyphs=glyphCache;
        ApplyScale();
        DockChecks.Check(boardCache==originalBoard&&glyphCache==originalGlyphs,"reuse caches at the same scale");
        SetCacheScale(1.25,1.75);
        DockChecks.Check(originalBoard!=boardCache&&originalGlyphs!=glyphCache&&boardCache.IsFrozen&&
            glyphCache.IsFrozen&&originalBoard.RenderAtScale!=1.25&&originalGlyphs.RenderAtScale!=1.75,
            "scale changes must not modify existing caches");
        ApplyScale();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        using(var guard=new IdleRendering()){
            await guard.Start();
            long time;
            DockChecks.Check(guard.Read(out time),"WPF worker counter missing");
            DockChecks.Check(!guard.Sample(0,0,true)&&!guard.Sample(1400,710,true)&&
                !guard.Sample(2800,1400,true)&&!guard.Sample(4200,2210,false)&&
                !guard.Sample(5600,2910,true)&&!guard.Sample(7000,2920,true),"ignore input or brief spikes");
            DockChecks.Check(!guard.Sample(8400,3720,true)&&!guard.Sample(9800,4520,true)&&
                guard.Sample(11200,5320,true),"sustained idle drain");
            for(long i=1;i<=42;i++)DockChecks.Check(!guard.Sample(11200+i*1400,5320+i*800,true),"cooldown");
            DockChecks.Check(!guard.Sample(98000,50100,true),"exclude sleep");
            var src=(System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this);
            var hwnd=src.Handle;
            var focus=System.Windows.Input.Keyboard.FocusedElement;
            var previous=boardCache;
            var glyphs=glyphCache;
            RefreshRenderCaches();
            DockChecks.Check(boardCache!=previous&&boardCache.RenderAtScale==previous.RenderAtScale&&
                glyphCache!=glyphs&&glyphCache.RenderAtScale==glyphs.RenderAtScale&&
                tiles.All(t=>t.glyphLayer.CacheMode==(t.grow?glyphCache:null)),"rebuild render caches");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            DockChecks.Check(src.Handle==hwnd&&src.CompositionTarget.RenderMode==System.Windows.Interop.RenderMode.Default&&
                focus==System.Windows.Input.Keyboard.FocusedElement,"target must return to default without activation");
        }
        if(SystemParameters.ClientAreaAnimation){
            Animate();
            LayoutZoom(tiles[1].start,true,.03);
            CheckMotion(unchecked(hoverStarted+900));
            DockChecks.Check(!animating&&tiles.All(t=>t.velocity==0),"stale hover");
            motion=new DockMotion{started=int.MaxValue-40};
            CheckMotion(unchecked(motion.started+980));
            DockChecks.Check(motion==null,"missing motion completion across tick wrap");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        Console.WriteLine("PASS WPF counter, sustained load, cooldown, HWND/focus, hover and motion timeout");
        await CheckPreviewSwitch();
    }
    async Task CheckPreviewSwitch(){
        // Exercise native thumbnail creation with synthetic sources and
        // cloaked non-activating destinations, without moving the pointer.
        var sources=new List<Window>();
        var pool=new List<Window>();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var type=typeof(PreviewShelf);
        var windows=(Stack<Window>)type.GetField("spare",flags).GetValue(shelf);
        var redraw=type.GetMethod("Redraw",flags);
        var cards=(System.Collections.IList)type.GetField("cards",flags).GetValue(shelf);
        var app=new DockApp{Name="Folder fixture",Icon=Settings.Logo};
        Action open=delegate{
            shelf.Hover(tiles[1].slot,app);
            redraw.Invoke(shelf,null);
        };
        try{
            for(int i=0;i<5;i++){
                var w=new Window{Title="Test "+i,ShowInTaskbar=false,ShowActivated=false,
                    WindowStyle=WindowStyle.None,Width=240,Height=150,Left=-8000,Top=-8000};
                sources.Add(w);w.Show();
                app.Windows.Add(new System.Windows.Interop.WindowInteropHelper(w).Handle);
                var card=(Window)type.GetMethod("TakeWindow",flags).Invoke(shelf,null);
                pool.Add(card);
                var h=new System.Windows.Interop.WindowInteropHelper(card).EnsureHandle();
                int cloak=1;
                DockChecks.Check(CloakPreview(h,13,ref cloak,4)==0,"test preview cloak");
            }
            foreach(var w in pool)windows.Push(w);
            open();DockChecks.Check(cards.Count==1,"first preview");
            shelf.Dismiss();
            await Task.Delay(90);
            DockChecks.Check(!shelf.IsOpen&&windows.Count==5,"cancelled preview must not reopen");
            for(int n=0;n<3;n++){
                open();
                var elapsed=Stopwatch.StartNew();
                while(cards.Count<5&&elapsed.ElapsedMilliseconds<1000)await Task.Delay(15);
                DockChecks.Check(cards.Count==5,"multiple preview windows");
                shelf.Dismiss();
                DockChecks.Check(windows.Count==5&&windows.All(w=>!w.IsVisible&&w.Content==null&&w.Tag==null&&w.ContextMenu==null),
                    "recycled preview retained content");
            }
            await Task.Delay(3350);
            DockChecks.Check(windows.Count==0&&!shelf.IsOpen,"preview pool not trimmed");
            Console.WriteLine("PASS 5 preview windows, cancelled request, 3 reopens, release and trim");
        }finally{
            shelf.Dismiss();
            foreach(var w in sources)w.Close();
            foreach(var w in pool)if(new System.Windows.Interop.WindowInteropHelper(w).Handle!=IntPtr.Zero)w.Close();
        }
    }
    [System.Runtime.InteropServices.DllImport("dwmapi",EntryPoint="DwmSetWindowAttribute")]
    static extern int CloakPreview(IntPtr handle,int attribute,ref int value,int size);
    // Measure only UI-thread transforms, without VSync, input injection or
    // screen reads. Use the same pointer path on every monitor and build.
    void CheckHoverSweep(){
        const int period=240,frames=period*5;
        const double dt=1d/160;
        var path=new double[period];
        for(int i=0;i<period;i++)path[i]=baseW*(.5-.46*Math.Cos(2*Math.PI*i/period));
        for(int i=0;i<period;i++)LayoutZoom(path[i],true,dt);
        var method=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes);
        var allocated=method==null?null:(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),method);
        var timer=new Stopwatch();
        long start=allocated==null?0:allocated();
        timer.Start();
        for(int i=0;i<frames;i++)LayoutZoom(path[i%period],true,dt);
        timer.Stop();
        long bytes=allocated==null?-1:allocated()-start;
        Console.WriteLine("Dock synthetic hover: {0} tiles, {1} steps, {2:F2} ms, {3} bytes on UI thread",
            tiles.Count,frames,timer.Elapsed.TotalMilliseconds,bytes);
        var target=tiles[1];
        for(int i=0;i<72;i++)LayoutZoom(target.start+target.pitch/2,true,dt);
        DockChecks.Check(target.weight==1&&tiles.Where(t=>t.click==null).All(t=>t.weight==0)&&
            tiles.All(t=>t.slot.IsMeasureValid&&t.slot.IsArrangeValid),"hover must reach the target without layout");
        for(int i=0;i<96;i++)LayoutZoom(0,false,dt);
        DockChecks.Check(!LayoutZoom(0,false,dt)&&stretch.ScaleX==1&&
            tiles.All(t=>t.offset.X==0&&t.weight==0&&t.velocity==0),"hover did not return to rest");
    }
    internal async Task VerifyDockMotion(){
        if(!Shell.StudioTesting||Shell.views.Count!=0||Opacity!=0)throw new InvalidOperationException();
        if(!SystemParameters.ClientAreaAnimation)return;
        var original=Shell.apps;
        var prefs=Looks.data;
        var middle=new DockApp{Key="fixture-middle.exe",Name="Middle",Icon=Settings.Logo};
        middle.Windows.Add(new IntPtr(1234));
        var apps=new List<DockApp>{
            new DockApp{Key="fixture-left.exe",Name="Left",Icon=Settings.Logo,Pinned=true},
            middle,
            new DockApp{Key="fixture-right.exe",Name="Right",Icon=Settings.Logo,Pinned=true}
        };
        // A centred Dock changes HWND width as icons leave. Compare centres
        // relative to the screen midpoint, not the HWND's moving left edge.
        Func<DockApp,Tile> find=app=>tiles.Single(t=>t.app==app);
        Func<Tile,Point> center=t=>t.slot.TransformToAncestor(canvas).Transform(new Point(t.pitch/2,boardH/2));
        Func<Tile,double> x=t=>center(t).X*k-Width/2;
        Func<double> span=()=>plate.Width*k*plateLayer.RenderTransform.Value.M11;
        Func<bool> settled=()=>canvas.Children.Count==tiles.Count+1&&plateLayer.RenderTransform==stretch&&
            tiles.All(t=>t.slot.RenderTransform==t.offset);
        Func<Task> wait=async delegate{
            var timer=Stopwatch.StartNew();
            while(!settled()&&timer.ElapsedMilliseconds<2000)await Task.Delay(12);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            UpdateLayout();
            DockChecks.Check(settled(),"Dock motion left temporary layers or transforms");
        };
        try{
            Looks.data=new Looks{scale=90,iconSize=32,spacing=8};
            Looks.InitStartGlass();Looks.data.InitWidgets();
            Shell.apps=apps;Populate();UpdateLayout();await wait();
            CheckHoverSweep();
            var leaving=find(middle);
            var keep=tiles.Where(t=>t!=leaving).ToArray();
            double initialY=center(leaving).Y,initialWidth=span(),initialPitch=leaving.pitch*k;
            double initialLeft=x(find(apps[0])),initialRight=x(find(apps[2]));
            apps.RemoveAt(1);Populate();UpdateLayout();
            var left=find(apps[0]);var right=find(apps[1]);
            DockChecks.Check(keep.SequenceEqual(tiles),"reuse existing glyphs and widgets during removal");
            DockChecks.Check(canvas.Children.Contains(leaving.slot)&&!leaving.slot.IsHitTestVisible&&
                tiles.All(t=>t.app!=middle),"departing tile must be display-only");
            DockChecks.Check(plateLayer.RenderTransform is TransformGroup&&Math.Abs(span()-initialWidth)<2&&
                Math.Abs(x(left)-initialLeft)<2&&Math.Abs(x(right)-initialRight)<2,
                "Dock and neighbours jumped on removal");
            var clock=Stopwatch.StartNew();
            bool simultaneous=false;
            while(canvas.Children.Contains(leaving.slot)&&clock.ElapsedMilliseconds<2000){
                if(center(leaving).Y>initialY+.2&&leaving.slot.RenderTransform.Value.M11<.995&&
                   x(left)>initialLeft+.1&&x(right)<initialRight-.1&&span()<initialWidth-.2){
                    simultaneous=true;break;
                }
                await Task.Delay(8);
            }
            DockChecks.Check(simultaneous,"exit must shrink and descend while both neighbours and the plate move");
            while(clock.ElapsedMilliseconds<365)await Task.Delay(8);
            double atHalf=leaving.slot.RenderTransform.Value.M11;
            DockChecks.Check(canvas.Children.Contains(leaving.slot)&&leaving.slot.Opacity>.88&&
                atHalf>.38&&atHalf<.85&&center(leaving).Y>initialY+5&&center(leaving).Y<initialY+boardH*.45,
                "departing icon must stay legible through most of the motion");
            await wait();
            DockChecks.Check(clock.ElapsedMilliseconds>=550&&clock.ElapsedMilliseconds<830,"complete removal near 600 ms");
            Console.WriteLine("Dock exit {0} ms, icon scale after 365 ms {1:P0}",clock.ElapsedMilliseconds,atHalf);
            DockChecks.Check(!canvas.Children.Contains(leaving.slot)&&Math.Abs(span()-initialWidth+initialPitch)<1&&
                Math.Abs(x(left)-initialLeft-initialPitch/2)<1&&Math.Abs(x(right)-initialRight+initialPitch/2)<1,
                "remaining apps must meet in the released space");

            clock.Restart();
            apps.Insert(1,middle);Populate();UpdateLayout();
            var entering=find(middle);
            DockChecks.Check(keep.SequenceEqual(tiles.Where(t=>t!=entering)),"reuse existing glyphs and widgets during insertion");
            DockChecks.Check(center(entering).Y>initialY&&entering.slot.RenderTransform.Value.M11<1,
                "new icon should rise into its slot");
            var built=clock.ElapsedMilliseconds;
            await Task.Delay(100);
            Console.WriteLine("Dock insert layout {0} ms, icon at {1} ms: {2:P0} scale, {3:P0} opacity",
                built,clock.ElapsedMilliseconds,entering.slot.RenderTransform.Value.M11,entering.slot.Opacity);
            DockChecks.Check(entering.slot.Opacity>.45&&entering.slot.RenderTransform.Value.M11>.48&&
                center(entering).Y<initialY+boardH*.4,"new icon visible early in the entrance");
            await wait();
            DockChecks.Check(Math.Abs(center(entering).Y-initialY)<.5&&Math.Abs(span()-initialWidth)<1,
                "reinserted icon and plate should settle at original bounds");

            apps.RemoveAt(1);Populate();UpdateLayout();
            await Task.Delay(45);
            apps.Insert(1,middle);Populate();UpdateLayout();
            await wait();
            await Task.Delay(340);
            DockChecks.Check(settled()&&tiles.Count(t=>t.app==middle)==1&&find(middle).slot.Opacity==1&&
                find(middle).slot.IsHitTestVisible&&canvas.Children.Contains(find(middle).slot),
                "stale completion after rapid remove and reinsert");
            apps.RemoveAt(1);
            var arriving=new DockApp{Key="another.exe",Name="Incoming",Icon=Settings.Logo};
            apps.Add(arriving);Populate();UpdateLayout();
            await Task.Delay(145);
            var newcomer=find(arriving);
            DockChecks.Check(canvas.Children.Contains(find(apps[0]).slot)&&motion!=null&&motion.departing.Count==1&&
                newcomer.slot.Opacity>.8&&newcomer.slot.RenderTransform.Value.M11>.63,
                "an overlapping exit must not slow the incoming icon");
            await wait();
            Console.WriteLine("PASS Dock shrink, descent, simultaneous reflow, reentry and cleanup");
        }finally{
            Shell.apps=original;Looks.data=prefs;
            Populate();UpdateLayout();
        }
    }
}
