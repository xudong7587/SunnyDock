using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Icon-themes/public/icon-canvas.js and scripts/catalog-quality.mjs use a
// centred 600/640 (240/256) silhouette. The Dock slot is the *inner* square:
// spacing is already added between slots, so don't display export padding
// a second time. Only the display copy is cleaned, never the studio master.
internal sealed class IconFrame {
    internal BitmapSource Image;
    internal bool Light,Tile,Template;
    static readonly ConditionalWeakTable<BitmapSource,IconFrame> themes=new ConditionalWeakTable<BitmapSource,IconFrame>();
    static readonly ConditionalWeakTable<BitmapSource,IconFrame> originals=new ConditionalWeakTable<BitmapSource,IconFrame>();

    internal static IconFrame Get(BitmapSource src,bool theme){
        return theme?themes.GetValue(src,s=>Read(s,true)):originals.GetValue(src,s=>Read(s,false));
    }
    // Keep just the fitted display copy in the resident menu. The same
    // frame metadata is needed later to draw the tile and its backing.
    internal static BitmapSource MenuOriginal(BitmapSource src){
        if(src==null)return null;
        var frame=Read(src,false);
        if(frame.Image==src||!frame.Image.IsFrozen)return src;
        originals.Add(frame.Image,frame);
        return frame.Image;
    }
    [ThreadStatic] static byte[] scratch;
    static IconFrame Read(BitmapSource src,bool theme){
        int w=src.PixelWidth,h=src.PixelHeight;
        if(w<2||h<2||w>1024||h>1024)return new IconFrame{Image=src};
        const int capacity=IconStore.CatalogEdge*IconStore.CatalogEdge*4;
        var data=w*h*4<=capacity?(scratch??(scratch=new byte[capacity])):new byte[w*h*4];
        if(src.Format!=PixelFormats.Bgra32)src=new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0);
        src.CopyPixels(data,w*4,0);
        return Fit(data,w,h,theme)??new IconFrame{Image=src};
    }
    internal static BitmapSource Display(byte[] data,int w,int h){
        var frame=Fit(data,w,h,true);
        if(frame==null)return null;
        themes.Add(frame.Image,frame);
        return frame.Image;
    }

    sealed class Part {
        internal int Id,Count,L,T,R,B;
        internal bool Keep;
    }
    [ThreadStatic] static int[] componentIds,pending;
    static void Visit(int i,byte[] data,int[] labels,int[] queue,ref int end){
        if(labels[i]==0&&data[4*i+3]<246){labels[i]=1;queue[end++]=i;}
    }
    // The display raster has already been downsampled. Mid-alpha pixels
    // represent fractional coverage of the outline, especially on curves.
    // Roll off faint exterior matte smoothly, preserving the coverage ramp
    // from alpha 96 onwards. Opaque interiors and enclosed glass are untouched.
    static byte ExteriorAlpha(int a){
        if(a<=16)return 0;
        if(a>=96)return (byte)a;
        double t=(a-16)/80.0;
        // Cubic Hermite with slope 0 at the cutoff and 1 at full coverage.
        return (byte)(t*t*(208-112*t)+.5);
    }
    static void Clean(byte[] data,int w,int h,int peak,bool opaque){
        int count=w*h;
        if(componentIds==null||componentIds.Length<count){
            componentIds=new int[count];pending=new int[count];
        }else Array.Clear(componentIds,0,count);
        var labels=componentIds;var queue=pending;
        if(opaque){
            // Flood only from the outside. Don't erase glass enclosed by
            // an opaque rim or cut holes in recessed highlights.
            int end=0;
            for(int x=0;x<w;x++){
                Visit(x,data,labels,queue,ref end);Visit(count-w+x,data,labels,queue,ref end);
            }
            for(int i=0;i<count;i+=w){
                Visit(i,data,labels,queue,ref end);Visit(i+w-1,data,labels,queue,ref end);
            }
            for(int j=0;j<end;j++){
                int i=queue[j],x=i%w,k=i*4+3;
                data[k]=ExteriorAlpha(data[k]);
                if(x>0)Visit(i-1,data,labels,queue,ref end);
                if(x<w-1)Visit(i+1,data,labels,queue,ref end);
                if(i>=w)Visit(i-w,data,labels,queue,ref end);
                if(i<count-w)Visit(i+w,data,labels,queue,ref end);
            }
            Array.Clear(labels,0,count);
        }

        RemoveDebris(data,w,h,Math.Min(48,peak),labels,queue);
    }

    // Reused by the generator on its worker, with its own scratch buffers.
    // labels must be cleared. Keep detached details and their AA fringe.
    internal static void RemoveDebris(byte[] data,int w,int h,int level,int[] labels,int[] queue){
        int count=w*h;
        var parts=new List<Part>{new Part()};
        Part main=parts[0];
        for(int start=0;start<count;start++){
            if(labels[start]!=0||data[4*start+3]<level)continue;
            var p=new Part{Id=parts.Count,Count=1,L=w,T=h};
            parts.Add(p);labels[start]=p.Id;queue[0]=start;
            for(int j=0;j<p.Count;j++){
                int i=queue[j],x=i%w,y=i/w;
                p.L=Math.Min(p.L,x);p.R=Math.Max(p.R,x);
                p.T=Math.Min(p.T,y);p.B=Math.Max(p.B,y);
                for(int yy=Math.Max(0,y-1);yy<=Math.Min(h-1,y+1);yy++)
                for(int xx=Math.Max(0,x-1);xx<=Math.Min(w-1,x+1);xx++){
                    int k=yy*w+xx;
                    if(labels[k]==0&&data[4*k+3]>=level){labels[k]=p.Id;queue[p.Count++]=k;}
                }
            }
            if(p.Count>=main.Count)main=p;
        }
        for(int j=1;j<parts.Count;j++){
            var p=parts[j];
            int gap=Math.Max(Math.Max(main.L-p.R,p.L-main.R),Math.Max(main.T-p.B,p.T-main.B));
            bool edge=p.L<3||p.T<3||p.R>=w-3||p.B>=h-3;
            bool sliver=Math.Min(p.R-p.L+1,p.B-p.T+1)<Math.Max(2,w*.012);
            p.Keep=p==main||p.Count>=main.Count*.1||
                !(p.Count<6||gap>3&&sliver||gap>5&&edge&&p.Count<main.Count*.02);
        }
        for(int i=0;i<count;i++){
            if(data[i*4+3]==0||parts[labels[i]].Keep)continue;
            if(labels[i]==0&&((i%w>0&&parts[labels[i-1]].Keep)||(i%w<w-1&&parts[labels[i+1]].Keep)||
                (i>=w&&parts[labels[i-w]].Keep)||(i<count-w&&parts[labels[i+w]].Keep)))continue;
            data[i*4+3]=0;
        }
    }
    static IconFrame Fit(byte[] data,int w,int h,bool theme){
        int visible=0,solid=0,peak=0;
        for(int i=3;i<w*h*4;i+=4){
            int a=data[i];if(a>=128)visible++;if(a>=230)solid++;peak=Math.Max(peak,a);
        }
        if(peak<32)return null;
        // Small native notification icons need their original antialiasing.
        if(theme&&Math.Max(w,h)>=64)Clean(data,w,h,peak,solid>visible*.7&&solid>w*h*.02);
        int left=w,top=h,right=-1,bottom=-1,n=0,white=0,black=0;
        for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i+=4){
            int alpha=data[i+3];
            if(alpha<255){
                data[i]=(byte)((data[i]*alpha+127)/255);
                data[i+1]=(byte)((data[i+1]*alpha+127)/255);
                data[i+2]=(byte)((data[i+2]*alpha+127)/255);
            }
            if(alpha<32)continue;
            left=Math.Min(left,x);right=Math.Max(right,x);
            top=Math.Min(top,y);bottom=Math.Max(bottom,y);
            if(alpha<110)continue;
            ++n;
            if(Math.Min(data[i],Math.Min(data[i+1],data[i+2]))*255>215*alpha)++white;
            if(Math.Max(data[i],Math.Max(data[i+1],data[i+2]))*255<40*alpha)++black;
        }
        int width=right-left+1,height=bottom-top+1;
        if(width<=0||height<=0)return null;
        if(width!=w||top>0)for(int y=0;y<height;y++)
            Buffer.BlockCopy(data,4*((top+y)*w+left),data,4*y*width,4*width);
        var image=BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,data,4*width);
        image.Freeze();
        return new IconFrame{Image=image,Light=white>n*.54,
            Template=n>0&&Math.Max(white,black)>=n*.99,
            Tile=n>width*height*.85&&Math.Min(width,height)>=Math.Max(width,height)*.9};
    }
}
