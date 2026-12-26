using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Compare only the app-supplied artwork, never a user's chosen replacement.
// Cropping alpha padding and area-averaging lets a 16 px tray glyph match
// the same icon in a 128 px .exe resource. No compare on an empty/stock icon.
internal static class CatalogArtwork {
    const int Side=16;
    static readonly ConditionalWeakTable<BitmapSource,Sample> cache=new ConditionalWeakTable<BitmapSource,Sample>();
    static readonly List<Sample> stock=new List<Sample>();
    internal sealed class Sample {
        internal int original;
        internal byte[] rgba;
        internal int[] average=new int[4];
        internal bool Matches(Sample other,bool stockCheck=false) {
            if(other==null||rgba==null||other.rgba==null)return false;
            if(ReferenceEquals(this,other))return true;
            bool scaled=original!=other.original;
            int tolerance=stockCheck?14:scaled?7:2;
            for(int c=0;c<4;c++)if(Math.Abs(average[c]-other.average[c])>tolerance)return false;
            long error=0;
            int limit=stockCheck?22:scaled?12:3;
            int maxError=limit*limit*rgba.Length;
            for(int i=0;i<rgba.Length;i++){
                int d=rgba[i]-other.rgba[i];
                error+=d*d;
                if(error>maxError)return false;
            }
            return true;
        }
    }
    internal static void MarkStock(BitmapSource image){
        if(image==null)return;
        try{var sample=cache.GetValue(image,Read);if(sample.rgba!=null)lock(stock)stock.Add(sample);}catch{}
    }
    internal static Sample Identify(ImageSource image){
        var b=image as BitmapSource;
        if(b==null)return null;
        try{
            Sample sample=cache.GetValue(b,Read);
            if(sample.rgba==null)return null;
            lock(stock)foreach(var def in stock)if(sample.Matches(def,true))return null;
            return sample;
        }catch{return null;}
    }
    static Sample Read(BitmapSource b){
        var result=new Sample();
        int w=b.PixelWidth,h=b.PixelHeight;
        if(w<12||h<12||w>1024||h>1024)return result;
        var data=new byte[w*h*4];
        if(b.Format!=PixelFormats.Pbgra32)b=new FormatConvertedBitmap(b,PixelFormats.Pbgra32,null,0);
        b.CopyPixels(data,4*w,0);
        int l=w,t=h,r=0,bot=0;
        for(int y=0,i=3;y<h;y++)for(int x=0;x<w;x++,i+=4){
            if(data[i]<40)continue;
            if(x<l)l=x;if(x>r)r=x;if(y<t)t=y;if(y>bot)bot=y;
        }
        int width=r-l+1,height=bot-t+1;
        if(width<4||height<4||width*height<48)return result;
        int size=Math.Max(width,height);
        result.original=Math.Max(w,h);
        // Work in units of 1/Side source pixels. Transparent padding on the
        // short side preserves the aspect ratio of a non-square symbol.
        int dx=(size-width)*Side/2,dy=(size-height)*Side/2;
        var sum=new int[Side*Side*4];
        for(int y=t;y<=bot;y++)for(int x=l;x<=r;x++){
            int u=(x-l)*Side+dx,v=(y-t)*Side+dy,q=(w*y+x)*4;
            for(int iy=v/size;iy*size<v+Side;iy++)for(int ix=u/size;ix*size<u+Side;ix++){
                int overlap=(Math.Min((ix+1)*size,u+Side)-Math.Max(ix*size,u))*
                            (Math.Min((iy+1)*size,v+Side)-Math.Max(iy*size,v));
                for(int c=0;c<4;c++)sum[(iy*Side+ix)*4+c]+=overlap*data[q+c];
            }
        }
        int area=size*size;
        var pixels=new byte[sum.Length];
        for(int i=0;i<pixels.Length;i++){
            pixels[i]=(byte)((sum[i]+area/2)/area);
            result.average[i%4]+=pixels[i];
        }
        for(int c=0;c<4;c++)result.average[c]/=Side*Side;
        int contrast=0;
        for(int i=0;i<pixels.Length;i++)contrast+=Math.Abs(pixels[i]-result.average[i%4]);
        if(contrast>pixels.Length*2)result.rgba=pixels;
        return result;
    }
}
