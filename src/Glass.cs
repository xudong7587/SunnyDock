using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;


public class Finish {
    public int opacity,frost,highlight,shadow,refraction,radius;
}

// SunnyTouch 1.1/Sunny UI 2.1 rounded-lens geometry; additional optical model
// inspired by the published design notes at github.com/neomosh8/pyglass.
// The low frequency transmission and the specular boundary are separate so a
// higher blur does not blur the glass surface or the icon layer along with it.
public static partial class Glass {
    // A radius is measured visually at 45 degrees. Extend the shoulder along
    // each straight edge so the curvature can ease all the way back to zero.
    internal const double Power=2.35;
    internal static double Shoulder(double radius,double width,double height){
        return Math.Max(0,Math.Min(1.19*radius,.5*Math.Min(width,height)));
    }
    // Crop before resampling. A summed-area table makes even the densest
    // diffusion independent of the selected blur radius.
    sealed class Texture {
        public readonly int W,H;
        readonly int[] sums;
        public Texture(BitmapSource bmp){
            W=bmp.PixelWidth;H=bmp.PixelHeight;
            if(W<1||H<1||(long)W*H>6500000)throw new ArgumentException();
            // Keep the optical colour separate from coverage. Bgr32 would
            // flatten the transparent centre onto white before sampling tiles.
            BitmapSource src=bmp.Format==PixelFormats.Bgra32?bmp:new FormatConvertedBitmap(bmp,PixelFormats.Bgra32,null,0);
            byte[] buf=new byte[W*H*4];src.CopyPixels(buf,W*4,0);
            int stride=(W+1)*3;
            sums=new int[stride*(H+1)];
            for(int i=0,y=1;y<=H;y++){
                int b=0,g=0,r=0;
                for(int x=1,j=y*stride+3;x<=W;x++,j+=3,i+=4){
                    sums[j]=sums[j-stride]+(b+=buf[i]);
                    sums[j+1]=sums[j+1-stride]+(g+=buf[i+1]);
                    sums[j+2]=sums[j+2-stride]+(r+=buf[i+2]);
                }
            }
        }
        public void Sample(int sx,int sy,int radius,byte[] dest,int index){
            sx=Math.Min(W-1,Math.Max(0,sx));sy=Math.Min(H-1,Math.Max(0,sy));
            int left=Math.Max(0,sx-radius),right=Math.Min(W,sx+radius+1);
            int top=Math.Max(0,sy-radius),bottom=Math.Min(H,sy+radius+1);
            int tl=3*(top*(W+1)+left),bl=3*(bottom*(W+1)+left);
            int tr=tl+3*(right-left),br=bl+3*(right-left);
            double factor=1.0/((right-left)*(bottom-top));
            for(int i=0;i<3;i++,tl++,tr++,bl++,br++)
                dest[index+i]=(byte)((sums[br]-sums[bl]+sums[tl]-sums[tr])*factor+.5);
        }
    }

    // A few extra texels around the destination permit subpixel sampling,
    // including on a different DPI monitor. No desktop captures are persisted.
    sealed class Scene {
        readonly byte[] map;
        readonly double scaleX,scaleY;
        readonly int w,h;
        public Scene(Texture t,double screenW,double screenH,int width,int height,int gap,double sigma,bool live,int xOffset=0){
            if(t==null)return;
            double fit=Math.Min(t.W/screenW,t.H/screenH);
            scaleX=live?t.W/(double)width:fit;scaleY=live?t.H/(double)height:fit;
            w=(int)Math.Ceiling(width*scaleX)+4;h=(int)Math.Ceiling(height*scaleY)+4;
            if((long)w*h>8400000)throw new ArgumentOutOfRangeException();
            int sx=(t.W-w)/2+(int)Math.Round(xOffset*fit),sy=(int)Math.Round((t.H-h)*.5+(live?0:(screenH*.5-gap-height*.5)*fit));
            int radius=(int)Math.Round(Math.Max(0,sigma*scaleX*1.73-.25));
            map=new byte[w*h*3];
            for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i+=3)t.Sample(sx+x,sy+y,radius,map,i);
        }
        public double Channel(double x,double y,int ch){
            if(map==null)return 128;
            x=Math.Min(w-1.001,Math.Max(0,x*scaleX+(w-1)*.5));
            y=Math.Min(h-1.001,Math.Max(0,y*scaleY+(h-1)*.5));
            int col=(int)x,row=(int)y;
            int i=(row*w+col)*3+ch,j=i+3*w;
            double u=x-col,v=y-row;
            double a=map[i]+u*(map[i+3]-map[i]),b=map[j]+u*(map[j+3]-map[j]);
            return a+(b-a)*v;
        }
    }
    static double Sat(double x){return x>1?1:x<0?0:x;}
    static double Sq(double x){return x*x;}
    static double Halo(double x){return 1/Sq(1+x*x);}
    static double Bloom(double u,double v){
        double t=Sat(1-u*u-v*v);return t*t*(3-2*t);
    }
    static double Mix(ref double r,ref double g,ref double b,int rgb,double a){
        r+=((rgb>>16)-r)*a;g+=(((rgb>>8)&255)-g)*a;b+=((rgb&255)-b)*a;return 1-a;
    }
    static byte Byte(double x){return (byte)(x>254.5?255:x<0?0:x+.5);}

    // Narrow outer line. Opposing long strips of virtual light make the rim
    // disappear and re-emerge rather than tracing the entire shape in white.
    public static Brush Rim(Finish f){
        double h=Math.Sqrt(Sat(f.highlight*.01));
        var rim=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(h*117),255,255,255),0));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(h*36),246,246,246),.083));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(h*54),50,50,50),.22));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(h*87),28,28,28),.58));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(h*42),43,43,43),.79));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(h*52),232,232,232),.94));
        rim.GradientStops.Add(new GradientStop(Color.FromArgb(Byte(h*112),255,255,255),1));
        rim.Freeze();return rim;
    }
    static Brush Fallback(){var b=new SolidColorBrush(Color.FromArgb(143,162,162,162));b.Freeze();return b;}
    public static Brush Paint(Finish f,int mode,int width,int height,int screenWidth,int screenHeight,int bottomGap,int xOffset=0){
        // Optical calibration for tests without an on-screen window.
        return Compose(f,mode,width,height,screenWidth,screenHeight,bottomGap,null,false,xOffset);
    }
    // Host may supply just the unobscured rectangle underneath the dock.
    // Never cache these pixel values and never draw them outside that rectangle.
    public static Brush PaintLive(Finish f,int mode,int width,int height,BitmapSource backdrop){
        try{return Compose(f,mode,width,height,width,height,0,new Texture(backdrop),true);}
        catch{return Fallback();}
    }
    // Sunny UI Studio 2.3 light preset applied to the image directly under
    // the tile. The clear centre transmits the Dock; only the bent rays need
    // a new source sample. Radius remains the square widget's own value.
    public static Brush LightTile(BitmapSource input,double size,double radius,out bool lightText){
        const double opacity=.11,frost=15,shine=.34,depth=66;
        double sigma=.04*frost+.0008*frost*frost;
        int n=(int)Math.Round(size*2);
        var scene=new Scene(new Texture(input),n/2,n/2,n/2,n/2,0,sigma,true);
        double luma=0;
        var data=new byte[n*n*4];
        double half=n*.25,r=Shoulder(radius,size,size),normal=Math.Min(half,r*1.5);
        for(int row=0,p=0;row<n;row++){
            double y=(row+.5)*.5-half;
            for(int column=0;column<n;column++){
                double x=(column+.5)*.5-half;
                double dx=Math.Abs(x)-half+r,dy=Math.Abs(y)-half+r;
                // Match GlassPlate's continuous corners so the narrow rim
                // never breaks into four isolated crescents at the corners.
                double d=r-Math.Max(dx,dy);
                if(dx>0 && dy>0){
                    double ax=Math.Pow(dx,Power-1),ay=Math.Pow(dy,Power-1),sum=dx*ax+dy*ay;
                    double norm=Math.Pow(sum,1/Power);
                    d=(r-norm)*sum/(norm*Math.Sqrt(ax*ax+ay*ay));
                }
                d=Math.Max(0,d);
                double q=1-Sat(d/18),bend=1-Math.Sqrt(1-q*q);
                double gx=Math.Abs(x)-half+normal,gy=Math.Abs(y)-half+normal;
                double nx=Math.Max(gx,0),ny=Math.Max(gy,0);
                if(nx+ny==0){if(gx>=gy)nx=1;else ny=1;}
                double inv=1/Math.Max(1e-6,Math.Sqrt(nx*nx+ny*ny));
                nx*=inv*Math.Sign(x);ny*=inv*Math.Sign(y);
                double off=.16*depth*bend,px=x-nx*off,py=y-ny*off;
                double b=scene.Channel(px,py,0),g=scene.Channel(px,py,1),red=scene.Channel(px,py,2);
                luma+=.2126*red+.7152*g+.0722*b;
                // Paint the displaced backdrop with premultiplied coverage,
                // then the translucent 11% surface and one continuous glint.
                double mask=Sat(1-d/Math.Min(r,3+depth*.11));
                double top=Sat(.5-.39*ny-.22*nx);
                double glint=Halo((d-.32)/.49),lower=1-top;
                double edge=shine*(mask*mask*(.12+.55*top)+glint*(.44+1.33*top)
                    +.61*lower*Halo((d-1.65)/.82));
                double film=opacity+(1-opacity)*Sat(edge);
                // The lip catches light on its inner underside. Keep the
                // narrow contact shadow independent of background luminance.
                double shade=(.07+.23*lower)*glint+.13*top*Halo((d-1.48)/.88)
                    +.09*lower*mask*mask;
                double coverage=Sat(bend*1.07)*(1-film);
                data[p++]=Byte((b*coverage+255*film)*(1-shade));
                data[p++]=Byte((g*coverage+255*film)*(1-shade));
                data[p++]=Byte((red*coverage+255*film)*(1-shade));
                data[p++]=Byte(255*((coverage+film)*(1-shade)+shade));
            }
        }
        lightText=luma/(n*n)<129;
        var bitmap=BitmapSource.Create(n,n,192,192,PixelFormats.Pbgra32,null,data,n*4);bitmap.Freeze();
        var brush=new ImageBrush(bitmap){Stretch=Stretch.Fill};brush.Freeze();return brush;
    }
    // Popups sit above a separate window. Widgets already have a Dock layer
    // underneath, so only composite the difference in film and diffusion.
    internal static Finish Raised(Finish dock,int mode){
        return new Finish{
            opacity=Math.Min(100,dock.opacity+10),
            frost=Math.Min(100,Math.Max(mode==1?72:0,dock.frost)+10),
            highlight=dock.highlight,shadow=dock.shadow,refraction=dock.refraction,radius=dock.radius
        };
    }
    internal static double Film(Finish f,int mode){return Sat(f.opacity*.01)*(mode==1?.78:.53);}
    static double Extra(double target,double below){return below>=1?0:Sat((target-below)/(1-below));}
    static double Roughness(Finish f,int mode){return Sat(Math.Max(mode==1?72:0,f.frost)*.01);}
    static double Sigma(double rough,int mode){return mode==1?21*rough*rough:rough*(6+12*rough);}
    static double Coverage(double rough,int mode){
        // Apply frost to the scene's detail, not just a fraction of its
        // pixels. Otherwise small type shows through twice at normal frost.
        double sigma=Sigma(rough,mode);
        return Math.Max(mode==2?.46:0,1-Math.Exp(-sigma*.57));
    }
    internal static bool LightInk(BitmapSource input,double film){
        var src=input.Format==PixelFormats.Bgra32?input:new FormatConvertedBitmap(input,PixelFormats.Bgra32,null,0);
        int w=src.PixelWidth,h=src.PixelHeight;
        // Sample the optical RGB even on a completely transparent Dock.
        var pixels=new byte[w*h*4];src.CopyPixels(pixels,w*4,0);
        double sum=0;int count=0;
        for(int y=h/5;y<h*4/5;y+=3)for(int x=w/5;x<w*4/5;x+=3){
            int i=4*(y*w+x);
            sum+=.2126*pixels[i+2]+.7152*pixels[i+1]+.0722*pixels[i];count++;
        }
        return (sum/Math.Max(1,count))*(1-film)+255*film<135;
    }
    internal static Brush DockTile(BitmapSource part,double size,double radius,Finish dock,int mode,out bool white,out double extraFilm){
        var f=Raised(dock,mode);
        int side=(int)Math.Round(size);
        extraFilm=Extra(Film(f,mode),Film(dock,mode));
        white=LightInk(part,Film(f,mode));
        return Compose(f,mode,side,side,side,side,0,new Texture(part),false,0,dock,radius);
    }
    static Brush Compose(Finish f,int mode,int width,int height,int screenWidth,int screenHeight,int gap,Texture source,bool live,int xOffset=0,Finish below=null,double tileRadius=0,Optics map=null){
        if(width<1||height<1||height>1600||width>9000||screenWidth<1||screenHeight<1)throw new ArgumentException();
        bool nested=below!=null;
        double radius=Shoulder(nested?tileRadius:f.radius,width,height);
        double rough=Roughness(f,mode),sigma=Sigma(rough,mode),baseCoverage=0;
        if(nested){
            double previous=Roughness(below,mode);
            sigma=Math.Sqrt(Math.Max(0,Sq(sigma)-Sq(Sigma(previous,mode))));
            baseCoverage=Coverage(previous,mode);
        }
        double coverage=Coverage(rough,mode);
        double tint=Sat(.01*Math.Max(mode==1?45:0,f.opacity));
        double highlight=Sat(f.highlight*.01),refract=Sat(f.refraction*.01);
        double band=Math.Min(11,Math.Min(width,height)*.20);
        double strength=refract*(mode==1?9:14);
        double prism=(1-.74*rough)*refract;
        var scene=new Scene(source,screenWidth,screenHeight,width,height,gap,sigma,live||nested,xOffset);
        // Render two samples per DIP along the contour even on non-retina displays.
        // Limit the texture, not the physical dimensions, for large panels.
        double budget=height>350&&width>540&&!live?320000.0:750000.0;
        double scale=Math.Min(2,Math.Sqrt(budget/(width*height)));
        int w=(int)Math.Ceiling(width*scale),h=(int)Math.Ceiling(height*scale);
        if(map!=null)map.Prepare(w,h,scale,sigma);
        byte[] pixels=map==null?new byte[w*h*4]:null;
        for(int row=0,i=0;row<h;row++){
            double v=(row+.5)/h,y=(v-.5)*height,dy=Math.Abs(y)+radius-height*.5;
            double ay=Math.Max(0,dy);
            double gy=ay>0?Math.Pow(ay,Power-1):0;
            for(int col=0;col<w;col++){
                double u=(col+.5)/w,x=(u-.5)*width,dx=Math.Abs(x)+radius-width*.5;
                double depth=radius-Math.Max(dx,dy);
                double nx=dx>dy?Math.Sign(x):0,ny=dx>dy?0:Math.Sign(y);
                if(dx>0 && ay>0){
                    // In the corners the Lp norm is not a Euclidean distance.
                    // Divide by its gradient length for a constant-width glint.
                    double gx=Math.Pow(dx,Power-1),len=Math.Sqrt(gx*gx+gy*gy);
                    double sum=dx*gx+ay*gy,norm=Math.Pow(sum,1/Power);
                    depth=Math.Max(0,(radius-norm)*sum/(norm*len));
                    nx=Math.Sign(x)*gx/len;
                    ny=Math.Sign(y)*gy/len;
                }
                // Circular shoulder and air/glass Snell projection (IOR 1.495).
                // The central slab has no displacement. At the rim a ray bends
                // inwards, going through the caustic before it meets the backdrop.
                double q=Sat(1-depth/band),cos=Math.Sqrt(1-q*q);
                const double eta=1/1.495;
                double slope=Math.Sqrt(1-eta*eta*q*q)-eta*cos;
                double bend=q*slope/(eta+cos*slope);
                double offset=strength*(bend*.74+(1-cos)*.26);
                double px=x-nx*offset,py=y-ny*offset,fringe=prism*bend*.78;
                double b=map==null?scene.Channel(px-nx*fringe,py-ny*fringe,0):0;
                double g=map==null?scene.Channel(px,py,1):0;
                double r=map==null?scene.Channel(px+nx*fringe,py+ny*fringe,2):0;
                double gain=1;
                // The centre at zero frost is real window transparency. Only
                // the curved edge contains optically displaced colour.
                double a=live?1:Sat(coverage+refract*Sq(q)*1.8);
                if(nested)a=Extra(a,baseCoverage);
                if(live)Mix(ref r,ref g,ref b,0xEFEFEF,tint*(mode==1?.78:.53));

                if(mode==2&&!nested){
                    gain*=Mix(ref r,ref g,ref b,0x65EDDC,.43*Bloom((u-.44)/.50,(v-1.20)/1.62));
                    gain*=Mix(ref r,ref g,ref b,0xBB99FF,.42*Bloom((u-.14)/.47,(v+.10)/1.43));
                    gain*=Mix(ref r,ref g,ref b,0xF1AED9,.38*Bloom((u-.90)/.46,(v-.18)/1.64));
                    gain*=Mix(ref r,ref g,ref b,0x71B4FF,.19*Bloom((u-.77)/.40,(v-1)/1.0));
                }
                // A narrow specular line tinted by transmitted light. The thin
                // reflection is strongest on the horizontal lips and decays inward.
                double horizontal=ny*ny;
                double spec=horizontal*(ny<0?.94:.82)+.08*horizontal*Halo((u-(ny<0?.72:.23))/.18);
                double line=Halo((depth-.19)/.34),halo=Math.Exp(-depth*1.60);
                double trough=Halo((depth-1.8)/.9)*refract*.028;
                double directional=1.0+(nested?0:.04*highlight*(1-2*v))-trough;
                r*=directional;g*=directional;b*=directional;
                double glint=Math.Sqrt(highlight);
                double energy=glint*spec*(.42*line+.23*halo);
                // Face-on edges carry a neutral reflection. At the sides the
                // glass rolls away into a narrow occlusion against the desktop.
                double side=glint*(1-horizontal)*(.24*line+.07*halo);
                Mix(ref r,ref g,ref b,0x171717,side);
                double sheen=highlight*((nested?0:.038*(1-v)+.012)+.047*Sq(q)*spec);
                double spectral=(nx*.75+.3*ny)*prism*energy*19;
                r+=(255-r)*(energy+sheen)+spectral;
                g+=(255-g)*(energy+sheen);
                b+=(255-b)*(energy+sheen)-spectral;
                a+=Sat(energy+.10*q*q)*(1-a);
                // Sub-LSB stationary dither prevents banding on flat colours.
                double dither=(((col*73+row*37+((row*col*41)>>3))&255)-127.5)/270;
                if(map!=null){
                    gain*=directional*(1-side)*(1-energy-sheen);
                    map.Ray(row*w+col,px,py,nx*fringe,ny*fringe,gain,b+dither,g+dither,r+dither,a);
                    continue;
                }
                pixels[i++]=Byte(b+dither);pixels[i++]=Byte(g+dither);
                pixels[i++]=Byte(r+dither);pixels[i++]=Byte(255*a);
            }
        }
        if(map!=null)return null;
        var surface=BitmapSource.Create(w,h,96*scale,96*scale,PixelFormats.Bgra32,null,pixels,w*4);
        surface.Freeze();var brush=new ImageBrush(surface){Stretch=Stretch.Fill};
        brush.Freeze();return brush;
    }
}
