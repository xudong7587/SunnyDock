using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

// One reader for each visible glass surface. Only one request can be in
// flight per surface, so slower frames never queue up behind pointer input.
sealed class LiveLens {
    readonly GlassPlate plate;
    readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
    Finish finish;
    int mode,width,height,steady,errors;
    bool once;
    Backdrop reader;
    string material;
    public LiveLens(GlassPlate target){
        plate=target;
        timer.Tick+=delegate{timer.Stop();Poll();};
        plate.Loaded+=delegate{Start();};
        plate.Unloaded+=delegate{Stop();};
        plate.IsVisibleChanged+=delegate{if(plate.IsVisible)Start();else Stop();};
    }
    void Start(){
        if(reader!=null||finish==null||!plate.IsLoaded||!plate.IsVisible)return;
        reader=new Backdrop(finish,mode,width,height);
        steady=errors=0;Next(1);
    }
    void Stop(){
        timer.Stop();
        if(reader==null)return;
        reader.Stop();reader=null;
        if(!plate.IsVisible)plate.Background=Brushes.Transparent;
    }
    void Next(int ms){
        timer.Interval=TimeSpan.FromMilliseconds(ms);timer.Start();
    }
    void Poll(){
        var src=PresentationSource.FromVisual(plate) as HwndSource;
        if(reader==null||src==null||src.IsDisposed||!plate.IsVisible){Stop();return;}
        if(plate.ActualWidth<=0||plate.ActualHeight<=0){Next(60);return;}
        var owner=Window.GetWindow(plate);
        if(owner!=null&&(owner.Opacity<=0||owner.WindowState==WindowState.Minimized)){Next(250);return;}
        var a=plate.PointToScreen(new Point(0,0));
        var b=plate.PointToScreen(new Point(plate.ActualWidth,plate.ActualHeight));
        var r=new Backdrop.Box{left=(int)Math.Round(a.X),top=(int)Math.Round(a.Y),
            right=(int)Math.Round(b.X),bottom=(int)Math.Round(b.Y)};
        if(r.W<1||r.H<1||(long)r.W*r.H>16000000){Next(250);return;}
        var live=reader;
        reader.Request(src.Handle,r,delegate(ImageBrush frame,bool ok){
            if(reader!=live||!plate.IsVisible)return;
            if(!ok){
                if(++errors>=2)plate.Background=Brushes.Transparent;
                Next(errors<4?120:1000);return;
            }
            errors=0;
            if(frame!=null){
                plate.Background=frame;steady=0;
                // A menu is recomputed on every open, then the reader and
                // source pixels can be released until it is opened again.
                if(once){Stop();return;}
            }
            else if(steady<30)steady++;
            // Use a fast cadence during motion, then back off for static
            // backgrounds. The timer is stopped altogether when hidden.
            Next(steady<5?14:steady<16?42:100);
        });
    }
    public void PaintDock(double w,double h,double scale=1,bool snapshot=false){
        once=snapshot;
        Paint(Looks.Now,Looks.data.mode,w,h,scale);
    }
    void Paint(Finish f,int style,double w,double h,double scale){
        width=Math.Max(1,(int)Math.Round(w/scale));height=Math.Max(1,(int)Math.Round(h/scale));
        plate.Radius=f.radius*scale;plate.BorderBrush=Glass.Rim(f);
        var shadow=Skin.Shadow(.0046*f.shadow,11*scale,2.5*scale);
        shadow.Color=Color.FromRgb(12,12,13);plate.Effect=shadow;
        plate.FilmOpacity=Glass.Film(f,style);
        string key=String.Join("/",style,width,height,f.radius,f.frost,f.highlight,f.refraction,f.opacity);
        if(material!=key){
            if(material==null)plate.Background=Brushes.Transparent;
            Stop();material=key;finish=f;mode=style;
        }
        Start();
    }
    public bool PaintPopup(){
        if(plate.ActualWidth<1||plate.ActualHeight<1||PresentationSource.FromVisual(plate)==null)return false;
        once=true;
        var style=Looks.data.mode;
        Paint(Glass.Raised(Looks.Now,style),style,plate.ActualWidth,plate.ActualHeight,1);
        return true;
    }
}
