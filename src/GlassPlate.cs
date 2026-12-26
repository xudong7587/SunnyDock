using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

// One continuous-corner surface for the Dock, its widgets and its popovers.
// The contour follows the same superellipse as Glass.Compose.
public sealed class GlassPlate : Decorator {
    static LinearGradientBrush Film(bool panel){
        var b=new LinearGradientBrush{StartPoint=new Point(.35,0),EndPoint=new Point(.65,1)};
        b.GradientStops.Add(new GradientStop(Color.FromArgb(panel?(byte)244:(byte)250,255,255,255),0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(panel?(byte)236:(byte)231,247,247,247),.43));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(panel?(byte)230:(byte)216,228,228,229),.88));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(panel?(byte)237:(byte)235,246,246,247),1));
        b.Freeze();return b;
    }
    static LinearGradientBrush Lip(){
        var b=new LinearGradientBrush{StartPoint=new Point(.3,0),EndPoint=new Point(.7,1)};
        b.GradientStops.Add(new GradientStop(Color.FromArgb(250,255,255,255),0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(140,255,255,255),.22));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(68,152,152,153),.65));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(205,255,255,255),1));
        b.Freeze();return b;
    }
    static readonly Brush tileFilm=Film(false),panelFilm=Film(true),lip=Lip();
    readonly bool panel;
    Brush background,borderBrush;
    double radius;
    Thickness padding;
    public GlassPlate(double radius,bool panel){
        this.radius=radius;this.panel=panel;
        if(panel)Effect=new DropShadowEffect{Color=Color.FromRgb(16,16,17),Opacity=.24,
            BlurRadius=14,ShadowDepth=3,Direction=270};
    }
    public event Action MaterialChanged;
    public void UseLight(GlassPlate outer,bool autoArrow,bool matchDock=false){
        var quota=Child as QuotaFace;
        var image=autoArrow?Child as Image:null;
        var dark=image==null?null:image.Source;
        var bright=image==null?null:((Image)AppArtwork.Create("up-light",null,16,false,false)).Source;
        var clear=new SolidColorBrush(Color.FromArgb(matchDock?(byte)0:(byte)28,255,255,255));clear.Freeze();
        Background=clear;BorderBrush=Brushes.Transparent;
        Effect=new DropShadowEffect{Color=Color.FromRgb(12,20,34),Direction=270,ShadowDepth=2.3,BlurRadius=6,Opacity=.0046*31};
        BitmapSource previous=null;
        Int32Rect lastRect=Int32Rect.Empty;
        int lastShadow=-1;
        Action refresh=delegate{
            if(!IsLoaded||ActualWidth<2||outer.ActualWidth<2||outer.ActualHeight<2)return;
            var brush=outer.Background as ImageBrush;
            var src=brush==null?null:brush.ImageSource as BitmapSource;
            if(src==null)return;
            try{
                Point a=TranslatePoint(new Point(0,0),outer);
                Point b=TranslatePoint(new Point(ActualWidth,ActualHeight),outer);
                double sx=src.PixelWidth/outer.ActualWidth,sy=src.PixelHeight/outer.ActualHeight;
                int w=Math.Min(src.PixelWidth,(int)Math.Round((b.X-a.X)*sx));
                int h=Math.Min(src.PixelHeight,(int)Math.Round((b.Y-a.Y)*sy));
                if(w<=0||h<=0)return;
                int left=Math.Max(0,Math.Min(src.PixelWidth-w,(int)Math.Round(a.X*sx)));
                int top=Math.Max(0,Math.Min(src.PixelHeight-h,(int)Math.Round(a.Y*sy)));
                var rect=new Int32Rect(left,top,w,h);
                var f=Looks.Now;
                if(matchDock&&lastShadow!=f.shadow){
                    Effect=new DropShadowEffect{Color=Color.FromRgb(12,12,13),Direction=270,ShadowDepth=1.7,BlurRadius=7.3,Opacity=.0046*f.shadow};
                    lastShadow=f.shadow;
                }
                if(src==previous&&lastRect==rect)return;
                var part=new CroppedBitmap(src,rect);part.Freeze();
                bool white;
                if(matchDock){
                    double film;
                    Background=Glass.DockTile(part,Width,Radius,f,Looks.data.mode,out white,out film);
                    FilmOpacity=film;BorderBrush=Glass.Rim(f);
                }else Background=Glass.LightTile(part,Width,Radius,out white);
                if(quota!=null)quota.LightInk=white;
                if(image!=null)image.Source=white?bright:dark;
                previous=src;lastRect=rect;
            }catch{Background=clear;}
        };
        // At first launch the children can load before the canvas arranges the
        // outer lens. Resolve the crop after that layout, once per change.
        bool pending=false;
        Action afterLayout=delegate{
            if(pending||!IsLoaded)return;
            pending=true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(delegate{
                pending=false;
                if(IsLoaded)refresh();
            }));
        };
        Loaded+=delegate{outer.MaterialChanged+=afterLayout;refresh();afterLayout();};
        Unloaded+=delegate{outer.MaterialChanged-=afterLayout;};
    }
    double filmOpacity;
    public double FilmOpacity {
        get{return filmOpacity;}
        set{if(filmOpacity!=value){filmOpacity=value;InvalidateVisual();}}
    }
    public Brush Background {
        get{return background??(panel?panelFilm:tileFilm);}
        set{if(background==value)return;background=value;slices=null;InvalidateVisual();if(MaterialChanged!=null)MaterialChanged();}
    }
    public Brush BorderBrush {
        get{return borderBrush??lip;}
        set{borderBrush=value;InvalidateVisual();}
    }
    public double Radius {
        get{return radius;}
        set{if(radius==value)return;radius=value;slices=null;InvalidateVisual();}
    }
    public Thickness Padding {
        get{return padding;}
        set{padding=value;InvalidateMeasure();}
    }
    protected override Size MeasureOverride(Size size){
        double x=padding.Left+padding.Right,y=padding.Top+padding.Bottom;
        if(Child==null)return new Size(x,y);
        Child.Measure(new Size(Math.Max(0,size.Width-x),Math.Max(0,size.Height-y)));
        return new Size(Child.DesiredSize.Width+x,Child.DesiredSize.Height+y);
    }
    protected override Size ArrangeOverride(Size size){
        if(Child!=null)Child.Arrange(new Rect(padding.Left,padding.Top,
            Math.Max(0,size.Width-padding.Left-padding.Right),Math.Max(0,size.Height-padding.Top-padding.Bottom)));
        return size;
    }

    // Cubic Hermite samples are shared by all sizes, including animation frames.
    const int quarter=6;
    static readonly Vector[] unit=new Vector[4*quarter+1],tangent=new Vector[4*quarter+1];
    static GlassPlate(){
        double step=Math.PI/(2*quarter);
        for(int i=0;i<unit.Length;i++){
            double angle=(i-quarter)*step,x=Math.Cos(angle),y=Math.Sin(angle);
            double gx=x*Math.Pow(Math.Abs(x),Glass.Power-2),gy=y*Math.Pow(Math.Abs(y),Glass.Power-2);
            double sum=x*gx+y*gy,norm=Math.Pow(sum,-1/Glass.Power),d=(x*gy-y*gx)/sum;
            unit[i]=new Vector(x*norm,y*norm);
            tangent[i]=new Vector((-y-x*d)*norm,(x-y*d)*norm)*(step/3);
        }
    }
    internal static Geometry Shape(double w,double h,double r){
        if(r<.01)return new RectangleGeometry(new Rect(0,0,w,h));
        var g=new StreamGeometry();
        using(var c=g.Open()){
            c.BeginFigure(new Point(r,0),true,true);
            for(int j=0;j<4;j++){
                var centre=new Point(j<2?w-r:r,j==0||j==3?r:h-r);
                int start=j*quarter;
                c.LineTo(centre+unit[start]*r,true,true);
                for(int i=start;i<start+quarter;i++)
                    c.BezierTo(centre+(unit[i]+tangent[i])*r,
                        centre+(unit[i+1]-tangent[i+1])*r,centre+unit[i+1]*r,true,true);
            }
        }
        g.Freeze();return g;
    }

    ImageBrush[] slices;
    double endWidth;
    static ImageBrush Slice(ImageSource image,double x,double w){
        var b=new ImageBrush(image){Viewbox=new Rect(x,0,w,image.Height),
            ViewboxUnits=BrushMappingMode.Absolute,Stretch=Stretch.Fill};
        b.Freeze();return b;
    }
    void Paint(DrawingContext dc,Geometry outline,double w,double h){
        var image=Background as ImageBrush;
        ImageSource src=image==null?null:image.ImageSource;
        if(src==null||Math.Abs(w-src.Width)<.05||Math.Abs(h-src.Height)>.6){
            dc.DrawGeometry(Background,null,outline);return;
        }
        // Lock both lens ends at their original size when magnification widens
        // the Dock. Only the low-frequency middle strip expands.
        if(slices==null){
            endWidth=Math.Min(src.Width*.33,Math.Ceiling(Glass.Shoulder(radius,src.Width,h)+12));
            slices=new[]{Slice(src,0,endWidth),Slice(src,endWidth,src.Width-2*endWidth),
                Slice(src,src.Width-endWidth,endWidth)};
        }
        if(w<=2*endWidth){dc.DrawGeometry(Background,null,outline);return;}
        var grid=new GuidelineSet();
        grid.GuidelinesX.Add(endWidth);grid.GuidelinesX.Add(w-endWidth);
        dc.PushClip(outline);
        dc.PushGuidelineSet(grid);
        dc.DrawRectangle(slices[0],null,new Rect(0,0,endWidth,h));
        dc.DrawRectangle(slices[1],null,new Rect(endWidth,0,w-2*endWidth,h));
        dc.DrawRectangle(slices[2],null,new Rect(w-endWidth,0,endWidth,h));
        dc.Pop();dc.Pop();
    }
    protected override void OnRender(DrawingContext dc){
        double w=RenderSize.Width,h=RenderSize.Height;
        if(w<1||h<1)return;
        var outline=Shape(w,h,Glass.Shoulder(radius,w,h));
        Paint(dc,outline,w,h);
        if(filmOpacity>0){dc.PushOpacity(filmOpacity);dc.DrawGeometry(Brushes.White,null,outline);dc.Pop();}
        dc.DrawGeometry(null,new Pen(BorderBrush,background==null?.75:.42),outline);
    }
}
