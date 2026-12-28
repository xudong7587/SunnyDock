using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The lens is stationary in its own coordinate space. Cache only its optics:
// a refracted source position per colour channel and a linear lighting term.
// Input pixels, diffusion and the resulting colours are updated independently.
public static partial class Glass {
    internal sealed partial class Optics {
        struct Sample {
            public int blue,green,red,gain,b,g,r,alpha;
        }
        // In a menu's interior each channel reads the same pixel. Liquid
        // and frosted glass have one gain/alpha per row and one dithered
        // offset per pixel. Aurora needs three full offsets at each pixel.
        // The curved, refracting edge keeps the original eight integers.
        struct Tint {
            public int b,g,r,light;
        }
        sealed class Interior {
            readonly bool aurora;
            readonly double shoulder;
            internal int start,columns,rows,used;
            internal ushort[] offset;
            internal int[] gain,alpha;
            internal Tint[] tint;
            int next,end,stride,row;
            internal bool invalid;
            internal Interior(Finish f,int mode,int width,int height){
                aurora=mode==2;
                shoulder=Shoulder(f.radius,width,height);
            }
            internal int Prepare(int w,int h,int width,int height){
                // Stay inside Compose's straight strip, beyond the full
                // horizontal shoulder even on rows near a rounded corner.
                int left=(int)Math.Ceiling(Math.Max(12,shoulder)*w/width);
                int top=(int)Math.Ceiling(12.0*h/height);
                columns=w-2*left;rows=h-2*top;
                if(columns<=0||rows<=0)return 0;
                stride=w;start=next=top*w+left;end=start+columns;
                if(aurora)tint=new Tint[columns*rows];
                else{
                    offset=new ushort[columns*rows];
                    gain=new int[rows];alpha=new int[rows];
                }
                return columns*rows;
            }
            // Compose emits pixels in scan order. Build directly into the
            // compact arrays, without allocating a second full-size map.
            internal bool Contains(int i){return i==next&&row<rows;}
            internal void Straight(int light,int shift,int coverage){
                if(aurora||((uint)shift)>ushort.MaxValue)invalid=true;
                else{
                    if(next==end-columns){gain[row]=light;alpha[row]=coverage;}
                    else if(light!=gain[row]||coverage!=alpha[row])invalid=true;
                    offset[used]=(ushort)shift;
                }
                Advance();
            }
            internal void Colour(ref Sample s){
                if(!aurora||s.blue!=next||s.green!=next||s.red!=next||(uint)s.gain>0xffffff)invalid=true;
                else tint[used]=new Tint{b=s.b,g=s.g,r=s.r,light=s.alpha|s.gain};
                Advance();
            }
            void Advance(){
                used++;
                if(++next==end){row++;end+=stride;next=end-columns;}
            }
        }
        readonly int width,height;
        int w,h,blur;
        double dpi;
        Sample[] rays;
        Interior interior;
        int[] input,work,scratch,pixels;
        bool fresh=true;
        internal void Invalidate(){fresh=true;}
        // Only the geometry can be reused across menu opens. Each request
        // owns fresh pixel storage, never a previous screen capture.
        // Prewarming and rendering may run on different thread-pool workers.
        // Keep one immutable map, never one large allocation per worker.
        static readonly object snapshotLock=new object();
        static Optics snapshotMap;
        string key;
        static string Key(Finish f,int mode,int width,int height){
            return String.Join("/",mode,width,height,f.radius,f.frost,f.highlight,f.refraction);
        }
        internal static Optics ForSnapshot(Finish f,int mode,int width,int height){
            string next=Key(f,mode,width,height);
            lock(snapshotLock){
                if(snapshotMap==null||snapshotMap.key!=next){
                    snapshotMap=new Optics(f,mode,width,height,next);
                }
                return (Optics)snapshotMap.MemberwiseClone();
            }
        }
        static readonly DesktopFrame.PixelSlot menuInput=new DesktopFrame.PixelSlot();
        static readonly DesktopFrame.PixelSlot menuOutput=new DesktopFrame.PixelSlot();
        internal static void ReleaseIdlePixels(){menuInput.Release();menuOutput.Release();}
        internal bool RenderMenu(int[] raw,int columns,int rows){
            // A one-shot snapshot never compares its input with a later frame.
            // The four blur passes can alternate between just two buffers:
            // both finish before the final colour transform writes the output.
            if(key!=null){
                if(input!=null)throw new InvalidOperationException("Snapshot already rendered");
                input=menuInput.Take(w*h);
                pixels=menuOutput.Take(w*h);
                work=input;scratch=pixels;
            }
            return Render(raw,columns,rows);
        }
        internal void ReleaseMenuPixels(){
            if(key==null){
                // Only the settings preview keeps private blur buffers.
                if(work!=null)Array.Clear(work,0,work.Length);
                if(scratch!=null)Array.Clear(scratch,0,scratch.Length);
            }
            menuInput.Return(input);menuOutput.Return(pixels);
            input=work=scratch=pixels=null;
            fresh=true;
        }
        // A settings preview owns a private map. Overwrite the rays in place
        // as a slider moves, leaving the normal menu's warm map unchanged.
        internal void Remap(Finish f,int mode){
            if(key!=null)throw new InvalidOperationException("Shared optics are immutable");
            Compose(f,mode,width,height,width,height,0,null,false,0,this);
            fresh=true;
        }
        public Optics(Finish finish,int mode,int width,int height):this(finish,mode,width,height,null){}
        Optics(Finish finish,int mode,int width,int height,string snapshotKey){
            this.width=width;this.height=height;
            key=snapshotKey;
            if(key!=null)interior=new Interior(finish,mode,width,height);
            Compose(finish,mode,width,height,width,height,0,null,false,0,this);
            // Future optical changes must never silently lose precision.
            if(interior!=null&&interior.invalid){
                interior=null;
                Compose(finish,mode,width,height,width,height,0,null,false,0,this);
            }
        }
        internal void Prepare(int cols,int rows,double scale,double sigma){
            w=cols;h=rows;dpi=96*scale;
            blur=Math.Min((Math.Min(w,h)-1)/2,(int)Math.Round(sigma*scale*1.225));
            int count=interior==null?0:interior.Prepare(w,h,width,height);
            if(count==0)interior=null;
            if(rays==null||rays.Length!=w*h-count)rays=new Sample[w*h-count];
        }
        int At(double x,double y){
            int col=Math.Min(w-1,Math.Max(0,(int)((.5+x/width)*w)));
            int row=Math.Min(h-1,Math.Max(0,(int)((.5+y/height)*h)));
            return row*w+col;
        }
        internal void Ray(int i,double x,double y,double fx,double fy,double gain,double b,double g,double r,double a){
            var sample=new Sample{blue=At(x-fx,y-fy),green=At(x,y),red=At(x+fx,y+fy),
                gain=(int)(gain*1024+.5),b=(int)(b*1024+512),g=(int)(g*1024+512),
                r=(int)(r*1024+512),alpha=Byte(255*a)<<24};
            if(interior!=null){
                if(interior.Contains(i)){interior.Colour(ref sample);return;}
                i-=interior.used;
            }
            rays[i]=sample;
        }
        internal void Straight(int i,int gain,int offset,int alpha){
            int slot=i;
            if(interior!=null){
                if(interior.Contains(i)){interior.Straight(gain,offset,alpha);return;}
                slot-=interior.used;
            }
            rays[slot]=new Sample{blue=i,green=i,red=i,gain=gain,b=offset,g=offset,r=offset,alpha=alpha};
        }
        // Only the Dock synthesizes reflected colours from adjacent strips.
        // Let the compositor show the actual moving desktop through its face.
        // Bake this into private rays once, never alter a shared menu/tile map.
        internal void PrepareDock(Finish f,int mode){
            if(key!=null)throw new InvalidOperationException("Shared optics are immutable");
            double core=.045+.43*Sq(Roughness(f,mode));
            if(mode==1)core+=.18;
            if(mode==2)core+=.10;
            for(int y=0,i=0;y<h;y++){
                double edge=Math.Min(y+.5,h-y-.5)*height/h;
                double weight=core+(.81-core)*Sq(Math.Max(0,1-edge/10));
                for(int x=0;x<w;x++,i++)
                    rays[i].alpha=Byte(((uint)rays[i].alpha>>24)*weight)<<24;
            }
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
        void ShadeRays(int[] colors,int first,int end,int skipped){
            for(int p=first,i=first-skipped;p<end;p++,i++){
                int gain=rays[i].gain;
                int b=Channel(colors[rays[i].blue]&255,gain,rays[i].b);
                int g=Channel((colors[rays[i].green]>>8)&255,gain,rays[i].g);
                int r=Channel((colors[rays[i].red]>>16)&255,gain,rays[i].r);
                pixels[p]=rays[i].alpha|(r<<16)|(g<<8)|b;
            }
        }
        void ShadeMenu(int[] colors){
            // Read each edge or centre run linearly. No expansion or
            // per-pixel test for the material on the menu-open path.
            var map=interior;
            int p=0,j=0;
            for(int y=0,x=map.start;y<map.rows;y++,x+=w){
                ShadeRays(colors,p,x,j);
                int end=x+map.columns;
                if(map.tint==null){
                    int gain=map.gain[y],alpha=map.alpha[y];
                    for(p=x;p<end;p++,j++){
                        int c=colors[p],offset=map.offset[j];
                        pixels[p]=alpha|(Channel((c>>16)&255,gain,offset)<<16)|
                            (Channel((c>>8)&255,gain,offset)<<8)|Channel(c&255,gain,offset);
                    }
                }else{
                    for(p=x;p<end;p++,j++){
                        int c=colors[p],light=map.tint[j].light,gain=light&0xffffff;
                        pixels[p]=(light&~0xffffff)|(Channel((c>>16)&255,gain,map.tint[j].r)<<16)|
                            (Channel((c>>8)&255,gain,map.tint[j].g)<<8)|Channel(c&255,gain,map.tint[j].b);
                    }
                }
            }
            ShadeRays(colors,p,w*h,j);
        }
        // Sample a staggered grid against the last *rendered* input. Slowly
        // changing gradients therefore accumulate, while codec noise doesn't
        // repaint every tile. Keep a fast path for localized strong contrast.
        bool HasMotion(int[] raw,int columns,double dx,double dy){
            int budget=5*(w/4)*(h/4),strong=0;
            for(int y=1;y<h;y+=4){
                int start=(int)((y+.5)*dy)*columns;
                for(int x=(y/4)&3;x<w;x+=4){
                    int c=raw[start+(int)((x+.5)*dx)]&0xffffff,old=input[y*w+x];
                    if(c==old)continue;
                    int delta=Math.Abs((c&255)-(old&255))+Math.Abs(((c>>8)&255)-((old>>8)&255))
                        +Math.Abs((c>>16)-(old>>16));
                    budget-=delta;
                    if(budget<=0||(delta>=120&&++strong>=4))return true;
                }
            }
            return false;
        }
        internal bool Render(int[] raw,int columns,int rows,bool ignoreNoise=false){
            int n=w*h;
            if(input==null||input.Length!=n){
                input=new int[n];pixels=new int[n];
            }
            if(blur>0&&(work==null||work.Length!=n)){work=new int[n];scratch=new int[n];}
            bool changed=fresh;
            double dx=(double)columns/w,dy=(double)rows/h;
            if(ignoreNoise&&!fresh&&w>=8&&h>=8&&!HasMotion(raw,columns,dx,dy))return false;
            for(int y=0,i=0;y<h;y++){
                int start=(int)((y+.5)*dy)*columns;
                for(int x=0;x<w;x++,i++){
                    int c=raw[start+(int)((x+.5)*dx)]&0xffffff;
                    if(c!=input[i]){input[i]=c;changed=true;}
                }
            }
            if(!changed)return false;
            int[] colors=input;
            if(blur>0){
                Pass(input,scratch,w,h);Pass(scratch,work,h,w);
                Pass(work,scratch,w,h);Pass(scratch,work,h,w);
                colors=work;
            }
            if(interior==null)ShadeRays(colors,0,n,0);
            else ShadeMenu(colors);
            fresh=false;return true;
        }
        // One luminance sample per 4x4 block of the rendered glass. Keep
        // only intensity for the text layer, never any full desktop image.
        internal byte[] Brightness(out int columns){
            columns=(w+3)/4;
            var map=new byte[columns*((h+3)/4)];
            for(int y=0;y<h;y+=4)for(int x=0;x<w;x+=4){
                int c=pixels[Math.Min(h-1,y+2)*w+Math.Min(w-1,x+2)];
                map[(y/4)*columns+x/4]=(byte)((54*((c>>16)&255)+183*((c>>8)&255)+19*(c&255))>>8);
            }
            return map;
        }
        internal ImageBrush Snapshot(double opacity=1){
            var frame=BitmapSource.Create(w,h,dpi,dpi,PixelFormats.Bgra32,null,pixels,w*4);
            frame.Freeze();var result=new ImageBrush(frame){Stretch=Stretch.Fill,Opacity=opacity};result.Freeze();
            return result;
        }
        // Only called on the UI dispatcher. A live reader cannot start its
        // next request until this callback has consumed the worker buffer.
        // Keep the WPF texture and its brushes alive instead of allocating
        // one native bitmap per wallpaper frame, per screen and per widget.
        ImageBrush stream;
        internal ImageBrush Present(){
            if(stream==null)stream=new ImageBrush(new WriteableBitmap(w,h,dpi,dpi,PixelFormats.Bgra32,null)){Stretch=Stretch.Fill};
            var image=(WriteableBitmap)stream.ImageSource;
            // Never make pointer input wait for a busy compositor.
            if(!image.TryLock(new Duration(TimeSpan.Zero))){Invalidate();return null;}
            try{
                if(image.BackBufferStride==w*4)Marshal.Copy(pixels,0,image.BackBuffer,pixels.Length);
                else for(int y=0;y<h;y++)
                    Marshal.Copy(pixels,y*w,IntPtr.Add(image.BackBuffer,y*image.BackBufferStride),w);
                image.AddDirtyRect(new Int32Rect(0,0,w,h));
            }finally{image.Unlock();}
            return stream;
        }
    }
}
