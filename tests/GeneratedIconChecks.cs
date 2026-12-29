using System;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class GeneratedIconChecks {
    const int Side=192;
    static void Check(bool ok,string message){DockChecks.Check(ok,"Generated icon: "+message);}
    static void Box(byte[] b,int w,int x,int y,int width,int height,byte tone,byte alpha){
        for(int yy=y;yy<y+height;yy++)for(int xx=x;xx<x+width;xx++){
            int p=(yy*w+xx)*4;b[p]=b[p+1]=b[p+2]=tone;b[p+3]=alpha;
        }
    }
    static byte[] Sheet(){
        int w=Side*3;
        var b=new byte[w*Side*4];
        for(int i=0;i<3;i++){
            int x=i*Side;
            if(i<2)Box(b,w,x+2,1,Side-5,Side-4,250,(byte)(i==0?41:191));
            // The third cell has a transparent margin and a detached sliver.
            Box(b,w,x+31,55,114,76,255,255);
            Box(b,w,x+60,73,40,40,100,72);
            if(i<2)Box(b,w,x+110,73,22,40,250,(byte)(i==0?41:191));
            Box(b,w,x+1,1,1,17,80,255);
        }
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,Side,96,96,PixelFormats.Bgra32,null,b,w*4)));
        using(var stream=new MemoryStream()){png.Save(stream);return stream.ToArray();}
    }
    internal static void Run(){
        byte[] png=Sheet();
        var icons=LocalGenerator.Split(png,CancellationToken.None);
        Check(icons.Length==3,"triptych split");
        foreach(var icon in icons){
            Check(icon.IsFrozen&&icon.PixelWidth==512&&icon.PixelHeight==512,"output canvas");
            var b=new byte[512*512*4];icon.CopyPixels(b,512*4,0);
            int l=512,t=512,r=0,d=0;
            for(int i=0;i<b.Length;i+=4){
                int a=b[i+3],x=i/4%512,y=i/4/512;
                Check(b[i]<=a&&b[i+1]<=a&&b[i+2]<=a,"premultiplied pixel");
                if(a<12)continue;
                l=Math.Min(l,x);r=Math.Max(r,x);t=Math.Min(t,y);d=Math.Max(d,y);
            }
            Check(l==35&&r==476&&Math.Abs(d-t+1-295)<=1&&Math.Abs(t+d-511)<=1,"fitted, centred, no square haze");
            Check(b[4*(256*512+220)+3]==72,"enclosed glass retained");
            Check(b[4*(256*512+65)]==255,"opaque white retained");
            if(icon!=icons[2])Check(b[4*(256*512+395)+3]==0,"matte removed from cutout");
        }
        var raw=new byte[Side*Side*4];var cleaner=new GeneratedIcon(Side,Side);
        Box(raw,Side,35,35,120,120,10,64);
        Box(raw,Side,42,42,100,100,70,255);
        Box(raw,Side,42,42,1,100,30,150);
        Box(raw,Side,164,42,12,12,90,255);
        var copy=(byte[])raw.Clone();
        cleaner.Clean(raw,Side,Side,CancellationToken.None);
        Check(Array.TrueForAll(new[]{35,42,49,164},x=>raw[4*(50*Side+x)+3]==copy[4*(50*Side+x)+3]),"shadow, coverage and accessory");
        Box(raw,Side,0,0,Side,Side,238,95);
        cleaner.Clean(raw,Side,Side,CancellationToken.None);
        Check(raw[3]==95&&raw[raw.Length-1]==95,"translucent-only material");
        try{LocalGenerator.Split(png,new CancellationToken(true));throw new Exception("Expected cancellation");}
        catch(OperationCanceledException){}
        Console.WriteLine("PASS generated icon matte cleanup, fit, glass, shadows, fragments, cancellation");
    }
}
