using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The silver control and the usage indicators share one keycap. Work in a
// 600-unit design square, with the outer lip tangent to all four sides.
internal static class SilverChevron {
    static readonly Lazy<BitmapSource> arrow=new Lazy<BitmapSource>(()=>Draw(600,false,true));
    static readonly Lazy<BitmapSource> silver=new Lazy<BitmapSource>(()=>Draw(192,false,false));
    static readonly Lazy<BitmapSource> graphite=new Lazy<BitmapSource>(()=>Draw(192,true,false));

    internal static BitmapSource Create(){return arrow.Value;}
    internal static BitmapSource Surface(bool dark){return (dark?graphite:silver).Value;}

    static double Clamp(double v){return v<0?0:v>1?1:v;}
    static double Lobe(double v){double a=1+v*v;return 1/(a*a);}
    static double Smooth(double t){t=Clamp(t);return t*t*(3-2*t);}
    static int Channel(double x){return x<.5?0:x>=254.5?255:(int)(x+.5);}

    // Distance to the nearest arm of a round-capped, round-joined chevron.
    // Ease the inside corner without blunting the crown.
    const double Radius=41.5;
    static double Stroke(double x,double y,out double dx,out double dy){
        double ax=Math.Abs(x);
        if(ax<38&&y>208)ax=Math.Sqrt(ax*ax+116*Smooth(1-ax/38)*Smooth((y-208)/32));
        double t=Math.Max(0,Math.Min(179,(ax+y-199)*.5));
        dx=(ax-t)*(x<0?-1:1);dy=y-199-t;
        return Math.Sqrt(dx*dx+dy*dy);
    }
    static double Shadow(double x,double y,double blur){
        double dx,dy,d=Stroke(x,y,out dx,out dy)-Radius;
        return .5-.5*d/Math.Sqrt(d*d+blur*blur);
    }
    static void Chevron(double x,double y,double grain,ref double r,ref double g,ref double b){
        double dx,dy,d=Stroke(x,y,out dx,out dy);
        if(d>222)return;
        double mask=Smooth(.5+(Radius-d)/2.4);
        if(mask<1){
            double shade=.38*Shadow(x-4,y-19,19)+.23*Shadow(x-1,y-6,6);
            r+=(26-r)*shade;g+=(32-g)*shade;b+=(46-b)*shade;
        }
        if(mask<=0)return;
        // Cylindrical arms turn into hemispheres at the two ends and apex.
        // Orient the broad reflection toward the same upper-left light as
        // the keycap. A second, smaller softbox picks out the crown.
        double nx=dx/Radius,ny=dy/Radius;
        // Blend the normals across the two inside shoulders; the actual
        // silhouette and cast shadow still follow the same rounded bend.
        if(Math.Abs(x)<34&&y>188)nx*=1-Smooth((y-188)/38)*Smooth(1-Math.Abs(x)/34);
        double z=Math.Sqrt(Math.Max(0,1-nx*nx-ny*ny));
        double shine=Clamp(.858*z-.16*nx-.488*ny);
        shine*=shine;shine*=shine;shine*=shine;
        double crown=Lobe((x+19)/102)*Lobe((y-166)/76);
        double edge=Lobe((d-Radius+2.6)/3.3);
        double value=44+14*z-5*nx-15*ny+shine*(37+46*crown)+16*crown+
            15*edge*Clamp(-.35*nx-.94*ny)+grain*.75;
        r+=(value-r)*mask;g+=(value+1.5-g)*mask;b+=(value+5-b)*mask;
    }

    static BitmapSource Draw(int size,bool dark,bool mark){
        const double radius=187.425,power=2.35;
        double step=600.0/size;
        var pixels=new int[size*size];
        // Precompute the superellipse terms for the curved corners only.
        var curve=new double[size];
        for(int i=0;i<size;i++){
            double q=(Math.Abs((i+.5)*step-300)+radius-300)/radius;
            if(q>0)curve[i]=Math.Pow(q,power);
        }
        uint noise=0x72a3bc81;
        for(int row=0,k=0;row<size;row++){
            double y=(row+.5)*step,v=y/600;
            double top=1-Smooth((v-.05)/.24),bottom=Smooth((v-.62)/.28);
            for(int col=0;col<size;col++,k++){
                double x=(col+.5)*step-300,u=x/600+.5;
                double depth=300-Math.Max(Math.Abs(x),Math.Abs(y-300));
                if(curve[col]>0&&curve[row]>0)
                    depth=radius*(1-Math.Pow(curve[col]+curve[row],1/power));
                double alpha=Smooth(.5+depth/step);
                if(alpha==0)continue;

                // Diffuse silver going from pearl to blue-grey. The light
                // rolls over the curved shoulder into a thin reflected strip
                // and a shaded foot. No painted inner or outer border.
                double slope=1-1.14*v-.79*(u-.15)*(u-.15);
                double light=.5*(slope+Math.Sqrt(slope*slope+.034));
                double rim=Lobe((depth-9.5)/3.7),roll=Lobe((depth-12)/15);
                double foot=Lobe(depth/10);
                double spec=(.14+.67*top+.07*bottom)*rim+(.068+.078*top+.04*bottom)*roll;
                double shadow=(.062+.083*bottom-.042*top)*foot;
                if(dark){spec*=.49;shadow*=2.35;}
                noise=unchecked(noise*1664525u+1013904223u);
                double grain=((noise>>24)-127.5)/101;
                double value=dark?42+54*light:185+56*light;
                double trans=(1-spec)*(1-shadow);
                double r=value*trans+255*spec+grain;
                double g=r+(dark?2.4:6.4-5.6*light)*trans;
                double b=r+(dark?7:14-12.4*light)*trans;
                if(mark)Chevron(x,y,grain,ref r,ref g,ref b);
                int a=Channel(255*alpha);
                pixels[k]=(a<<24)|(Math.Min(a,Channel(r*alpha))<<16)|
                    (Math.Min(a,Channel(g*alpha))<<8)|Math.Min(a,Channel(b*alpha));
            }
        }
        var result=BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,pixels,4*size);
        result.Freeze();return result;
    }
}
