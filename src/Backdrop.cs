using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

internal static class Backdrop {
    internal struct Box {
        public int left,top,right,bottom;
        public int W {get{return right-left;}}
        public int H {get{return bottom-top;}}
        public bool Valid {get{return W>0&&H>0&&(long)W*H<=16000000;}}
    }
}

// The menu reads one area. The Dock reads only narrow bands outside its
// plate. No persistent capture windows or full-desktop bitmap.
internal static class DesktopFrame {
    // Reuse a cleared large-object allocation between quick menu opens.
    // The weak slot never keeps it alive across a collection, and taking
    // ownership is atomic even if a cancelled read is still finishing.
    internal sealed class PixelSlot {
        WeakReference spare;
        int[] cleared;
        // While hidden, drop only returned buffers. A pending render owns
        // its pixels until Return, even if it finishes after a dismissal.
        internal void Release(){
            Interlocked.Exchange(ref cleared,null);
            Interlocked.Exchange(ref spare,null);
        }
        internal int[] Take(int count){
            var ready=Interlocked.Exchange(ref cleared,null);
            if(ready!=null&&ready.Length==count)return ready;
            var slot=Interlocked.Exchange(ref spare,null);
            var pixels=slot==null?null:slot.Target as int[];
            return pixels!=null&&pixels.Length==count?pixels:new int[count];
        }
        internal void Return(int[] pixels){
            if(pixels==null)return;
            Array.Clear(pixels,0,pixels.Length);
            // A large high-DPI menu can exceed the transient slot's 4 MP
            // limit. Keep just one zeroed buffer per stage in its own host.
            if(NativeTools.ResidentStart){Interlocked.Exchange(ref cleared,pixels);return;}
            if(pixels.Length<=4194304)Interlocked.Exchange(ref spare,new WeakReference(pixels));
        }
    }
    internal static int[] Read(Backdrop.Box rect,int[] buffer=null){
        if(!rect.Valid)return null;
        int w=rect.W,h=rect.H;
        if(buffer!=null&&buffer.Length!=w*h)return null;
        int[] pixels=buffer??new int[w*h];
        if(Shell.StudioTesting)return Fixture(w,h,pixels);
        var handle=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try{
            using(var bitmap=new Bitmap(w,h,w*4,PixelFormat.Format32bppRgb,handle.AddrOfPinnedObject()))
            using(var g=Graphics.FromImage(bitmap)){
                g.CopyFromScreen(rect.left,rect.top,0,0,bitmap.Size,CopyPixelOperation.SourceCopy);
                g.Flush();
            }
            return pixels;
        }catch(Exception){return null;}
        finally{handle.Free();}
    }
    static int[] Fixture(int w,int h,int[] pixels){
        for(int i=0;i<pixels.Length;i++)pixels[i]=(i%w*255/w)<<16|(i/w*255/h)<<8|92;
        return pixels;
    }
    // Resolve each pixel to its own physical x position. Never stretch a
    // sample taken for a shorter Dock, or read through our icons and labels.
    internal sealed class EdgeColors {
        readonly int[] top,bottom;
        internal readonly int Width;
        internal EdgeColors(int width,int[] above,int[] below){
            Width=width;
            top=Average(above,width);
            bottom=below!=null?Average(below,width):top;
        }
        static int[] Average(int[] raw,int width){
            var result=new int[width];
            int rows=raw.Length/width;
            for(int x=0;x<width;x++){
                int r=0,g=0,b=0;
                for(int i=x;i<raw.Length;i+=width){
                    int c=raw[i];r+=(c>>16)&255;g+=(c>>8)&255;b+=c&255;
                }
                result[x]=((r/rows)<<16)|((g/rows)<<8)|(b/rows);
            }
            return result;
        }
        internal bool Differs(EdgeColors other){
            if(other==null||Width!=other.Width)return true;
            int total=0,peaks=0;
            for(int x=0;x<Width;x++){
                int d=Delta(top[x],other.top[x])+Delta(bottom[x],other.bottom[x]);
                total+=d;
                if(total>Width*21||(d>=100&&++peaks>=6))return true;
            }
            return false;
        }
        static int Delta(int a,int b){
            return Math.Abs((a&255)-(b&255))+Math.Abs(((a>>8)&255)-((b>>8)&255))+Math.Abs((a>>16)-(b>>16));
        }
        internal double Brightness(double position){
            int x=Math.Min(Width-1,Math.Max(0,(int)(position*Width)));
            int first=Math.Max(0,x-10),last=Math.Min(Width-1,x+10);
            double sum=0;
            for(int i=first;i<=last;i++)sum+=Luma(top[i])+Luma(bottom[i]);
            return sum/(2*(last-first+1));
        }
        static double Luma(int c){return .2126*((c>>16)&255)+.7152*((c>>8)&255)+.0722*(c&255);}
        internal void Expand(int[] target,int cols,int rows){
            for(int y=0;y<rows;y++){
                int t=(y*256)/Math.Max(1,rows-1);
                for(int x=0;x<cols;x++){
                    int col=(int)((x+.5)*Width/cols);
                    int a=top[col],b=bottom[col];
                    int rb=unchecked(((a&0xff00ff)*(256-t)+(b&0xff00ff)*t)>>8)&0xff00ff;
                    target[y*cols+x]=rb|((((a&0xff00)*(256-t)+(b&0xff00)*t)>>8)&0xff00);
                }
            }
        }
        internal static EdgeColors Sample(Backdrop.Box plate,int available){
            if(!plate.Valid||plate.W>12288)return null;
            var band=new Backdrop.Box{left=plate.left,right=plate.right,top=plate.top-5,bottom=plate.top-1};
            var upper=Read(band);
            if(upper==null)return null;
            int[] lower=null;
            if(available>=2){
                band.top=plate.bottom+1;
                band.bottom=band.top+Math.Min(4,available-1);
                lower=Read(band);
            }
            return new EdgeColors(plate.W,upper,lower);
        }
    }
}
