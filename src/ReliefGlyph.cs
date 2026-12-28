using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The two glass controls use the same light source. Bake only four small
// transparent textures; moving a tile never evaluates the surface again.
internal sealed class ReliefGlyph : IValueConverter {
    static readonly ReliefGlyph up=new ReliefGlyph(false),control=new ReliefGlyph(true);
    readonly Lazy<BitmapSource> pearl,graphite;
    readonly bool switches;
    ReliefGlyph(bool switches){
        this.switches=switches;
        pearl=new Lazy<BitmapSource>(()=>Render(true));
        graphite=new Lazy<BitmapSource>(()=>Render(false));
    }
    internal static Image Create(string key,double size,SolidColorBrush ink){
        var surface=key=="control"?control:up;
        var image=new Image{Width=size,Height=size,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        if(ink.IsFrozen)image.Source=surface.Select(ink.Color);
        else image.SetBinding(Image.SourceProperty,new Binding("Color"){
            Source=ink,Mode=BindingMode.OneWay,Converter=surface});
        return image;
    }
    BitmapSource Select(Color c){return (c.R*3+c.G*6+c.B>=1280?pearl:graphite).Value;}
    public object Convert(object value,Type type,object parameter,CultureInfo culture){return Select((Color)value);}
    public object ConvertBack(object value,Type type,object parameter,CultureInfo culture){return Binding.DoNothing;}

    static double Clamp(double t){return Math.Max(0,Math.Min(1,t));}
    static double Length(double x,double y){return Math.Sqrt(x*x+y*y);}
    static double Roll(double x){double s=1+x*x;return 1/(s*s);}
    // Signed distance to round-ended strokes. Negative inside the material.
    double Distance(double x,double y){
        if(!switches){
            double xx=Math.Abs(x-50);
            double t=Math.Max(0,Math.Min(34,(xx+y-31)*.5));
            return Length(xx-t,y-31-t)-7.65;
        }
        double dx=Math.Max(0,Math.Abs(x-50)-26);
        double top=Math.Max(Length(dx,y-27)-17.5,9.2-Length(x-76,y-27));
        double ring=Math.Abs(Length(dx,y-73)-13.5)-4;
        return Math.Min(top,Math.Min(ring,Length(x-24,y-73)-7.25));
    }
    static int Channel(double v){return (int)Math.Min(255,Math.Max(0,v+.5));}
    BitmapSource Render(bool white){
        const int side=224;
        const double step=100d/side;
        var data=new int[side*side];
        for(int row=0,i=0;row<side;row++)for(int col=0;col<side;col++,i++){
            double x=(col+.5)*step,y=(row+.5)*step;
            double d=Distance(x,y);
            if(d>step)continue;
            double coverage=Clamp(.5-d/step);
            // An engraved mark: the upper wall shades the floor, while
            // the opposing inside wall catches light. No offset outline.
            double r=0,g=0,b=0;
            if(coverage>0){
                double shoulder=switches?(y<50?5.4:3.8):6.4;
                double slope=Clamp(1+d/shoulder);
                double dx=Distance(x+.8,y)-Distance(x-.8,y);
                double dy=Distance(x,y+.8)-Distance(x,y-.8);
                double m=slope/Math.Max(1.6,Length(dx,dy));
                double light=(dx*.45+dy*.89)*m;
                double inside=Clamp(.5+Distance(x-1.4,y-2.65)/5.8);
                double turn=Clamp(light)*Roll((d+.95)/1.85);
                double face=white?226+13*y/100-99*inside+36*light+20*turn:
                    32+16*y/100-26*inside+18*light+48*turn;
                face=Math.Max(1,face);
                r+=coverage*Math.Min(255,face);
                g+=coverage*Math.Min(255,face+3);
                b+=coverage*Math.Min(255,face+9);
            }
            int a=Channel(coverage*255);
            data[i]=(a<<24)|(Channel(r)<<16)|(Channel(g)<<8)|Channel(b);
        }
        var result=BitmapSource.Create(side,side,96,96,PixelFormats.Pbgra32,null,data,4*side);
        result.Freeze();return result;
    }
}
