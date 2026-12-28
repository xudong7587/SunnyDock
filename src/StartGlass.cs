using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Threading;

partial class SunnyStart {
    internal static bool IsOpen {get{return active!=null;}}
    bool lightText,glassMenu;
    string MenuInk {get{return lightText?"#FFFFFF":"#12151B";}}
    string HoverTint {get{return lightText?"#40000000":"#86FFFFFF";}}
    Brush SelectedTint {get{return BrushOf(lightText?"#58000000":"#BDFFFFFF");}}
    static readonly Brush darkInk=BrushOf("#12151B");
    // Track only realized labels and rail glyphs. Scrolling can change the
    // background under them even when the optical texture itself is unchanged.
    readonly HashSet<FrameworkElement> inkTargets=new HashSet<FrameworkElement>();
    GlassPlate menuGlass;
    bool inkQueued;
    T WatchInk<T>(T node) where T:FrameworkElement{
        if(!glassMenu)return node;
        // Virtualized rows can finish layout before their Loaded callbacks.
        // Include them in the first contrast pass, before the native reveal.
        if(!presented)inkTargets.Add(node);
        node.Loaded+=delegate{inkTargets.Add(node);QueueInk();};
        node.Unloaded+=delegate{inkTargets.Remove(node);};
        return node;
    }
    void QueueInk(){
        if(!glassMenu||inkQueued||closing||!frameReady)return;
        inkQueued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(delegate{
            inkQueued=false;
            if(!closing&&IsVisible&&menuGlass.IsVisible)UpdateInk();
        }));
    }
    byte[] brightness;
    int columns;
    bool WhiteAt(Point p,bool white){
        int rows=brightness.Length/columns;
        int w=Math.Min(5,columns),h=Math.Min(3,rows);
        int x=Clamp((int)(p.X*columns/menuGlass.ActualWidth)-w/2,0,columns-w);
        int y=Clamp((int)(p.Y*rows/menuGlass.ActualHeight)-h/2,0,rows-h);
        double luma=0;
        for(int row=0;row<h;row++)for(int col=0;col<w;col++)luma+=brightness[(y+row)*columns+x+col];
        double film=menuGlass.FilmOpacity;
        // Keep the current colour through a band of midtones to prevent flicker.
        return luma/(w*h)*(1-film)+255*film<(white?147:123);
    }
    void UpdateInk(){
        if(brightness==null||columns==0||menuGlass.ActualWidth<1||menuGlass.ActualHeight<1)return;
        if(!presented)inkTargets.RemoveWhere(node=>!main.IsAncestorOf(node));
        bool header=WhiteAt(main.TranslatePoint(new Point(main.ColumnDefinitions[1].Width.Value+12,24),menuGlass),lightText);
        if(header!=lightText){
            lightText=header;
            if(gridButton!=null&&listButton!=null&&namesToggle!=null)UpdateModes();
        }
        foreach(var node in inkTargets){
            if(!node.IsVisible||!main.IsAncestorOf(node)||node.ActualWidth<1||node.ActualHeight<1)continue;
            double x=node.ActualWidth*.5;
            var text=node as TextBlock;
            if(text!=null&&text.TextAlignment==TextAlignment.Left)x=Math.Min(30,x);
            var p=node.TranslatePoint(new Point(x,node.ActualHeight*.5),menuGlass);
            if(p.Y<0||p.Y>menuGlass.ActualHeight)continue;
            var path=node as System.Windows.Shapes.Path;
            if(text==null&&path==null)continue;
            var old=text!=null?text.Foreground:path.Stroke;
            bool white=WhiteAt(p,old==Brushes.White);
            var ink=white?Brushes.White:darkInk;
            if(old==ink)continue;
            if(text!=null)text.Foreground=ink;
            else path.Stroke=ink;
        }
    }

    Grid surfaces,face;
    Border plateLayer;
    MenuSnapshot scene;
    Task<ImageBrush> snapshot;
    bool refreshPending,layoutReady,frameReady;
    DispatcherTimer deadline;
    static Finish CopyFinish(){
        var f=Looks.StartFinish;
        return new Finish{radius=f.radius,frost=f.frost,refraction=f.refraction,
            highlight=f.highlight,opacity=f.opacity,shadow=f.shadow};
    }
    internal static void WarmStartGlass(int width,int height){
        var f=CopyFinish();
        int mode=Looks.data.startMode;
        Task.Run(delegate{
            try{Glass.Optics.ForSnapshot(f,mode,width,height);}
            catch(Exception ex){Shell.Log("Start geometry: "+ex.Message);}
        });
    }
    // Each opening owns its desktop pixels. Only a visible settings preview
    // needs them beyond the first frame. Neither preloading nor moving a
    // slider issues an additional screen read.
    sealed class MenuSnapshot {
        static readonly DesktopFrame.PixelSlot rawPixels=new DesktopFrame.PixelSlot();
        internal static void ReleaseIdlePixels(){
            rawPixels.Release();
            Glass.Optics.ReleaseIdlePixels();
        }
        readonly Backdrop.Box area;
        readonly int width,height;
        readonly bool preview;
        volatile bool closed;
        bool sampled;
        int[] source;
        internal byte[] Light;
        internal int Columns;
        Glass.Optics optics;
        internal MenuSnapshot(Backdrop.Box area,int width,int height,bool preview){
            this.area=area;this.width=width;this.height=height;this.preview=preview;
        }
        internal ImageBrush Render(Finish f,int mode){
            // Close can run on the UI thread while this worker copies or
            // blurs. Hand over ownership under a short lock, never hold it
            // during the read, rendering or clearing the buffers.
            int[] raw;Glass.Optics lens;
            lock(this){
                if(closed||!area.Valid||(source==null&&sampled))return null;
                sampled=true;
                raw=source;source=null;
                lens=optics;optics=null;
            }
            try{
                if(raw==null){
                    raw=rawPixels.Take(area.W*area.H);
                    if(closed||DesktopFrame.Read(area,raw)==null)return null;
                }
                if(closed)return null;
                if(lens!=null)lens.Remap(f,mode);
                else if(preview)lens=new Glass.Optics(f,mode,width,height);
                else lens=Glass.Optics.ForSnapshot(f,mode,width,height);
                if(closed||!lens.RenderMenu(raw,area.W,area.H)||closed)return null;
                Light=lens.Brightness(out Columns);
                var frame=lens.Snapshot();
                if(preview)lock(this){
                    if(closed)return null;
                    source=raw;raw=null;
                    optics=lens;lens=null;
                }
                return closed?null:frame;
            }finally{
                rawPixels.Return(raw);
                if(lens!=null)lens.ReleaseMenuPixels();
            }
        }
        internal void Close(){
            int[] raw;Glass.Optics lens;
            lock(this){
                closed=true;
                raw=source;source=null;
                lens=optics;optics=null;
            }
            rawPixels.Return(raw);
            if(lens!=null)lens.ReleaseMenuPixels();
        }
    }
    void ApplyStartGlass(){
        var plate=menuGlass=new GlassPlate(Looks.StartFinish.radius,true){IsHitTestVisible=false};
        int appearance=Looks.data.startAppearance;
        glassMenu=appearance!=1&&appearance!=2;
        lightText=appearance==1;
        if(glassMenu){
            plate.Background=Brushes.Transparent;
            main.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(delegate{QueueInk();}),true);
            main.SizeChanged+=delegate{QueueInk();};
        }else{
            // Opaque modes require no desktop sampling and ignore Dock tint.
            plate.Background=new LinearGradientBrush(
                BrushOf(lightText?"#292B31":"#FAFBFC").Color,
                BrushOf(lightText?"#1D1F23":"#F0F1F4").Color,80);
            plate.BorderBrush=BrushOf(lightText?"#55FFFFFF":"#30000000");
        }
        face=new Grid();
        face.SizeChanged+=delegate{ClipMenu();};
        face.Children.Add(main);
        // Opaque and glass modes both present the completed layout in place.
        surfaces=new Grid{Margin=new Thickness(8),Opacity=0};
        plateLayer=new Border{Child=plate,IsHitTestVisible=false};
        surfaces.Children.Add(plateLayer);
        surfaces.Children.Add(face);
        Children.Add(surfaces);
    }
    void ClipMenu(){
        double w=face.ActualWidth,h=face.ActualHeight;
        if(w>0&&h>0)face.Clip=GlassPlate.Shape(w,h,Glass.Shoulder(menuGlass.Radius,w,h));
    }
    void StopStartGlass(){
        if(deadline!=null)deadline.Stop();
        if(scene!=null){scene.Close();scene=null;}
        snapshot=null;refreshPending=false;
    }
    void ShowFrame(Brush frame){
        if(deadline!=null)deadline.Stop();
        menuGlass.Background=frame;frameReady=true;
        PresentMenu();
    }
    void PresentMenu(){
        // Layout and capture finish independently. Never reveal an empty
        // plate or change a shared HWND already assigned to another menu.
        if(!layoutReady||(glassMenu&&!frameReady)||closing||host==null||host.Content!=this)return;
        if(glassMenu)UpdateInk();
        if(surfaces.Opacity==0){
            surfaces.Opacity=1;
            CommitSurface();
        }
    }
    void NoDesktop(){
        StopStartGlass();
        // Keep a valid preview on transient failure. On a locked/unavailable
        // desktop use one stable, readable tinted surface for this opening.
        if(!closing&&surfaces.Opacity==0)ShowFrame(BrushOf("#EDBAC6D3"));
    }
    // These two effects sit above the optical texture. Moving their sliders
    // does not need another desktop capture or another blur pass.
    internal void RefreshCoating(){
        if(!glassMenu||closing)return;
        var f=Looks.StartFinish;
        double scale=main.LayoutTransform.Value.M11;
        double film=Glass.Film(f,Looks.data.startMode);
        if(menuGlass.FilmOpacity!=film){menuGlass.FilmOpacity=film;QueueInk();}
        menuGlass.Effect=f.shadow==0?null:new DropShadowEffect{Color=Color.FromRgb(12,12,13),
            Direction=270,BlurRadius=11*scale,ShadowDepth=2.5*scale,Opacity=.0046*f.shadow};
    }
    static Backdrop.Box GlassBounds(Rect area,Matrix dpi){
        // The owner supplies virtual-screen DIP coordinates, including
        // negative origins. Exclude the shadow gutter from the desktop read.
        return new Backdrop.Box{
            left=(int)Math.Round((area.Left+8)*dpi.M11),top=(int)Math.Round((area.Top+8)*dpi.M22),
            right=(int)Math.Round((area.Right-8)*dpi.M11),bottom=(int)Math.Round((area.Bottom-8)*dpi.M22)};
    }
    void BeginStartGlass(Rect area,Matrix dpi){
        var rect=GlassBounds(area,dpi);
        if(!rect.Valid){NoDesktop();return;}
        double scale=main.LayoutTransform.Value.M11;
        if(earlySample!=null&&earlySample.Scene!=null&&earlySample.Key==SampleKey(area,dpi)){
            scene=earlySample.Scene;earlySample.Scene=null;
        }else{
            if(earlySample!=null)earlySample.Expire();
            earlySample=null;
            scene=new MenuSnapshot(rect,(int)Math.Round((area.Width-16)/scale),
                (int)Math.Round((area.Height-16)/scale),preview);
        }
        deadline=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(950)};
        deadline.Tick+=delegate{NoDesktop();};
        deadline.Start();
        RefreshStartGlass();
    }
    internal async void RefreshStartGlass(){
        if(!glassMenu||closing)return;
        // A drag can deliver hundreds of changes. Keep only the newest one
        // behind the current frame, without cancelling an almost ready frame.
        if(snapshot!=null){refreshPending=true;return;}
        refreshPending=false;
        var f=CopyFinish();
        int mode=Looks.data.startMode;
        double scale=main.LayoutTransform.Value.M11;
        menuGlass.Radius=f.radius*scale;
        ClipMenu();
        menuGlass.BorderBrush=Glass.Rim(f);
        RefreshCoating();
        var current=scene;
        if(current==null)return;
        ImageBrush frame=null;
        try{
            if(earlySample!=null){
                snapshot=earlySample.Frame;
                earlySample.Frame=null;
            }else snapshot=Task.Run(()=>current.Render(f,mode));
            earlySample=null;
            frame=await snapshot;
        }catch(Exception ex){Shell.Log("Start glass: "+ex.Message);}
        if(closing||scene!=current)return;
        snapshot=null;
        if(frame==null){NoDesktop();return;}
        brightness=current.Light;columns=current.Columns;
        ShowFrame(frame);
        if(!preview)StopStartGlass();
        else if(refreshPending)RefreshStartGlass();
    }
}
