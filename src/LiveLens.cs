using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

sealed class LiveLens {
    readonly GlassPlate plate;
    readonly FrameworkElement root;
    readonly DispatcherTimer timer;
    static int reading;
    bool active,busy,sampled;
    int generation,idle,slow;
    string material;
    EdgeRenderer renderer;
    public LiveLens(GlassPlate target,FrameworkElement content=null){
        plate=target;root=content??target;
        if(content==null)return;
        timer=new DispatcherTimer(DispatcherPriority.Background,root.Dispatcher);
        timer.Tick+=Refresh;
        root.Loaded+=delegate{Start();};
        root.Unloaded+=delegate{Stop();};
        root.IsVisibleChanged+=delegate{if(root.IsVisible)Start();else Stop();};
    }
    void Start(){
        if(active||material==null||!root.IsLoaded||!root.IsVisible||Shell.StudioTesting)return;
        active=true;
        Schedule(100);
    }
    void Stop(){
        generation++;active=false;timer.Stop();renderer=null;plate.InkEdges=null;
        plate.Background=Brushes.Transparent;
    }
    void Schedule(int ms){
        if(!active||busy||ms<=0)return;
        timer.Stop();
        timer.Interval=TimeSpan.FromMilliseconds(ms);
        timer.Start();
    }
    static Finish Copy(Finish f){
        return new Finish{radius=f.radius,opacity=f.opacity,shadow=f.shadow,
            frost=f.frost,highlight=f.highlight,refraction=f.refraction};
    }
    Backdrop.Box Bounds(){
        var a=plate.PointToScreen(new Point());
        var b=plate.PointToScreen(new Point(plate.ActualWidth,plate.ActualHeight));
        return new Backdrop.Box{left=(int)Math.Round(a.X),top=(int)Math.Round(a.Y),
            right=(int)Math.Round(b.X),bottom=(int)Math.Round(b.Y)};
    }

    // Each Dock owns one map, colour buffer and WPF texture. Only a worker
    // writes the CPU buffers. Present() runs after that task has finished.
    internal sealed class EdgeRenderer {
        readonly Finish finish;
        readonly int style,width,height;
        Glass.Optics lens;
        DesktopFrame.EdgeColors previous;
        internal DesktopFrame.EdgeColors InkEdges;
        internal bool Neutral {get;private set;}
        static readonly int[] neutralPixel={0x969fa9};
        int[] expanded;
        internal long ReadMs;
        internal EdgeRenderer(int w,int h){
            finish=Copy(Looks.Now);style=Looks.data.mode;width=w;height=h;
        }
        internal bool Render(Backdrop.Box rect,int available,bool direct,bool automatic){
            var clock=Stopwatch.StartNew();
            var sample=direct&&!automatic?null:DesktopFrame.EdgeColors.Sample(rect,direct?0:available);
            ReadMs=clock.ElapsedMilliseconds;
            return Paint(sample,direct||ReadMs>=16,automatic);
        }
        internal bool Paint(DesktopFrame.EdgeColors sample,bool direct,bool automatic){
            // Slow GDI readbacks must not leave a coloured ghost visible
            // through the backoff period. Only keep the sample for auto ink.
            bool neutral=direct||sample==null;
            InkEdges=neutral&&automatic?sample:null;
            if(neutral?Neutral:!sample.Differs(previous))return false;
            if(lens==null){
                lens=new Glass.Optics(finish,style,width,height);
                lens.PrepareDock(finish,style);
            }
            Neutral=neutral;
            if(neutral){
                previous=null;
                return lens.Render(neutralPixel,1,1);
            }
            if(expanded==null)expanded=new int[width*height];
            sample.Expand(expanded,width,height);
            previous=sample;
            return lens.Render(expanded,width,height);
        }
        internal void Reset(){
            previous=null;Neutral=false;
            if(lens!=null)lens.Invalidate();
        }
        internal bool Present(GlassPlate target){
            var brush=lens.Present();
            if(brush==null){Reset();return false;}
            if(target.Background==brush)target.NotifyMaterial();
            else target.Background=brush;
            return true;
        }
    }
    async void Refresh(object sender,EventArgs e){
        timer.Stop();
        if(!active||busy)return;
        var dock=Window.GetWindow(root) as Dock;
        if(dock==null||!dock.CanSampleEdges||!plate.IsVisible||plate.ActualWidth<2||plate.ActualHeight<2){
            Schedule(420);return;
        }
        // Prevent multiple monitors queueing readbacks behind one another.
        if(Interlocked.CompareExchange(ref reading,1,0)!=0){Schedule(370);return;}
        busy=true;
        int ticket=generation,delay=3000;
        try{
            var rect=Bounds();
            var screen=dock.screen.Bounds;
            if(!rect.Valid||rect.left<screen.Left||rect.right>screen.Right||
                rect.top<screen.Top+5||rect.bottom>screen.Bottom)return;
            if(renderer==null)renderer=new EdgeRenderer((int)Math.Round(plate.ActualWidth),(int)Math.Round(plate.ActualHeight));
            var job=renderer;
            bool direct=slow>=2,automatic=!Looks.data.whiteDivider.HasValue;
            bool changed=await Task.Run(()=>job.Render(rect,screen.Bottom-rect.bottom,direct,automatic));
            if(!active||ticket!=generation)return;
            if(!sampled){
                sampled=true;
                Shell.Log("Dock edge sample ready, read_ms="+job.ReadMs);
            }
            idle=changed?0:Math.Min(5,idle+1);
            delay=260+idle*240;
            if(job.Neutral){
                if(slow==1)Shell.Log("Dock direct glass, periodic edge colours disabled, read_ms="+job.ReadMs);
                slow=Math.Min(2,slow+1);
                delay=slow>=2?(automatic?30000:0):job.ReadMs>=40?10000:2400;
            }else slow=0;
            if(!dock.CanSampleEdges){
                if(changed)job.Reset();
                delay=Math.Max(420,delay);return;
            }
            plate.InkEdges=job.InkEdges;
            if(changed){
                if(!job.Present(plate))delay=420;
            }else if(job.InkEdges!=null)plate.NotifyMaterial();
        }catch(Exception ex){
            renderer=null;plate.Background=Brushes.Transparent;delay=30000;
            Shell.Log("Dock edges: "+ex.GetType().Name);
        }finally{
            Interlocked.Exchange(ref reading,0);
            busy=false;Schedule(ticket==generation?delay:100);
        }
    }
    public void PaintDock(double w,double h,bool keepSurface=false,bool resizeOnly=false){
        var f=Looks.Now;int style=Looks.data.mode;
        if(!resizeOnly)Coat(f,style);
        string key=String.Join("/",style,Math.Round(w),Math.Round(h),f.radius,f.frost,f.highlight,f.refraction,Looks.data.whiteDivider.HasValue);
        if(material!=key){
            material=key;generation++;renderer=null;idle=0;plate.InkEdges=null;
            if(!keepSurface)plate.Background=Brushes.Transparent;
            Schedule(100);
        }
        plate.NotifyMaterial();
        Start();
    }
    void Coat(Finish f,int style){
        plate.Radius=f.radius;plate.BorderBrush=Glass.Rim(f);
        plate.Effect=WidgetMaterial.Shadow(f);
        plate.FilmOpacity=Glass.Film(f,style);
    }

    // A popup is initially hidden. Capture its exact bounds just once.
    public bool PaintPopup(Finish widget=null){
        if(plate.ActualWidth<1||plate.ActualHeight<1||PresentationSource.FromVisual(plate)==null)return false;
        int style=Looks.data.mode;
        var f=Glass.PopupFinish(widget??Looks.Now,style);
        if(widget!=null)f.frost=Math.Max(f.frost,64);
        Coat(f,style);
        root.Opacity=0;
        // On the resident path Loaded already has the final placement.
        // Start sampling before WPF submits an entirely transparent frame.
        if(NativeTools.ResidentStart)SamplePopup(f,style);
        else root.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>SamplePopup(f,style)));
        return true;
    }
    async void SamplePopup(Finish f,int style){
        if(!plate.IsVisible)return;
        try{
            var rect=Bounds();
            int w=Math.Max(1,(int)Math.Round(plate.ActualWidth)),h=Math.Max(1,(int)Math.Round(plate.ActualHeight));
            var capture=Task.Run(delegate{
                var raw=DesktopFrame.Read(rect);
                if(raw==null)return null;
                var lens=new Glass.Optics(f,style,w,h);
                lens.Render(raw,rect.W,rect.H);
                return lens.Snapshot();
            });
            // A stalled desktop readback must not hold the whole grid
            // invisible. Discard a late image rather than sampling ourselves.
            if(await Task.WhenAny(capture,Task.Delay(NativeTools.ResidentStart?40:220))!=capture)return;
            var frame=await capture;
            if(plate.IsVisible&&frame!=null)plate.Background=frame;
        }catch(Exception ex){Shell.Log("Glass sample: "+ex.GetType().Name);}
        finally{
            if(plate.Background==Brushes.Transparent)plate.Background=Skin.Brush("#E0BAC6D3");
            root.Opacity=1;
        }
    }
}
