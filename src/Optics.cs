using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The lens is stationary in its own coordinate space. Cache only its optics:
// a refracted source position per colour channel and a linear lighting term.
// Input pixels, diffusion and the resulting colours are updated independently.
public static partial class Glass {
    internal sealed class Optics {
        struct Sample {
            public int blue,green,red,gain,b,g,r,alpha;
        }
        readonly int width,height;
        int w,h,blur;
        double dpi;
        Sample[] rays;
        int[] input,work,scratch,pixels;
        bool fresh=true;
        public Optics(Finish finish,int mode,int width,int height){
            this.width=width;this.height=height;
            Compose(finish,mode,width,height,width,height,0,null,false,0,null,0,this);
        }
        internal void Prepare(int cols,int rows,double scale,double sigma){
            w=cols;h=rows;dpi=96*scale;
            blur=Math.Min((Math.Min(w,h)-1)/2,(int)Math.Round(sigma*scale*1.225));
            int n=w*h;
            rays=new Sample[n];input=new int[n];work=new int[n];scratch=new int[n];pixels=new int[n];
        }
        int At(double x,double y){
            int col=Math.Min(w-1,Math.Max(0,(int)((.5+x/width)*w)));
            int row=Math.Min(h-1,Math.Max(0,(int)((.5+y/height)*h)));
            return row*w+col;
        }
        internal void Ray(int i,double x,double y,double fx,double fy,double gain,double b,double g,double r,double a){
            rays[i]=new Sample{blue=At(x-fx,y-fy),green=At(x,y),red=At(x+fx,y+fy),
                gain=(int)(gain*1024+.5),b=(int)(b*1024+512),g=(int)(g*1024+512),
                r=(int)(r*1024+512),alpha=Byte(255*a)<<24};
        }
        // A separable tent kernel, with edge replication and transposed output
        // for cache locality. The kernel cost does not grow with frost.
        void Pass(int[] src,int[] dest,int cols,int rows){
            int diameter=2*blur+1,factor=(65536+blur)/diameter;
            for(int y=0;y<rows;y++){
                int start=y*cols,end=start+cols-1;
                int b=0,g=0,r=0;
                for(int j=-blur;j<=blur;j++){
                    int c=src[start+Math.Max(0,j)];
                    b+=c&255;g+=(c>>8)&255;r+=(c>>16)&255;
                }
                for(int x=0,p=start,j=y;x<cols;x++,p++,j+=rows){
                    int blue=(b*factor+32768)>>16,green=(g*factor+32768)>>16,red=(r*factor+32768)>>16;
                    dest[j]=blue|(green<<8)|(red<<16);
                    int take=src[Math.Max(start,p-blur)],add=src[Math.Min(end,p+blur+1)];
                    b+=(add&255)-(take&255);g+=((add>>8)&255)-((take>>8)&255);r+=((add>>16)&255)-((take>>16)&255);
                }
            }
        }
        static int Channel(int c,int gain,int offset){return Math.Min(255,Math.Max(0,(gain*c+offset)>>10));}
        // Return null on an unchanged backdrop. Even when the pointer moves
        // over an icon it must not force the whole desktop to be repainted.
        public ImageBrush Update(int[] raw,int columns,int rows){
            bool changed=fresh;
            double dx=(double)columns/w,dy=(double)rows/h;
            for(int y=0,i=0;y<h;y++){
                int start=(int)((y+.5)*dy)*columns;
                for(int x=0;x<w;x++,i++){
                    int c=raw[start+(int)((x+.5)*dx)]&0xffffff;
                    if(c!=input[i]){input[i]=c;changed=true;}
                }
            }
            if(!changed)return null;
            int[] colors=input;
            if(blur>0){
                Pass(input,scratch,w,h);Pass(scratch,work,h,w);
                Pass(work,scratch,w,h);Pass(scratch,work,h,w);
                colors=work;
            }
            for(int i=0;i<rays.Length;i++){
                int gain=rays[i].gain;
                int b=Channel(colors[rays[i].blue]&255,gain,rays[i].b);
                int g=Channel((colors[rays[i].green]>>8)&255,gain,rays[i].g);
                int r=Channel((colors[rays[i].red]>>16)&255,gain,rays[i].r);
                pixels[i]=rays[i].alpha|(r<<16)|(g<<8)|b;
            }
            var frame=BitmapSource.Create(w,h,dpi,dpi,PixelFormats.Bgra32,null,pixels,w*4);
            frame.Freeze();var result=new ImageBrush(frame){Stretch=Stretch.Fill};result.Freeze();
            fresh=false;return result;
        }
    }
}
