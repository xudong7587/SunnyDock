using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Small in-memory fixtures only. No application window, desktop source,
// installed configuration, real-time polling or synthetic system input.
internal static class OpticsCheck {
    static void ReuseCheck(){
        // A synthetic strip matching the problematic screen's physical source.
        // This measures the CPU lens and upload path only, never DWM.
        const int width=810,height=87,count=200;
        var pixels=new int[width*height];
        var lens=new Glass.Optics(Looks.Preset(0),0,558,60);
        lens.Render(pixels,width,height,true);
        var first=lens.Present();
        var watch=Stopwatch.StartNew();
        int collections=GC.CollectionCount(2);
        for(int n=1;n<=count;n++){
            for(int i=0;i<pixels.Length;i++)pixels[i]=(i*1223+n*73991)&0xffffff;
            DockChecks.Check(lens.Render(pixels,width,height,true),"changed pixels lost");
            DockChecks.Check(lens.Present()==first,"new output per frame");
            DockChecks.Check(!lens.Render(pixels,width,height,true),"unchanged pixels rendered");
        }
        Console.WriteLine("PASS synthetic 810x87: {0} updates, {0} idle skips, 1 output, Gen2 collections {1}, {2} ms",
            count,GC.CollectionCount(2)-collections,watch.ElapsedMilliseconds);
    }
    static int[] Read(ImageBrush brush){
        var bitmap=(BitmapSource)brush.ImageSource;
        var result=new int[bitmap.PixelWidth*bitmap.PixelHeight];
        bitmap.CopyPixels(result,bitmap.PixelWidth*4,0);
        return result;
    }
    static void CheckDirectGlass(){
        var panel=new GlassPlate(12,true);
        var renderer=new LiveLens.EdgeRenderer(164,60);
        var red=new DesktopFrame.EdgeColors(164,Enumerable.Repeat(0xff0000,164).ToArray(),null);
        var bright=new DesktopFrame.EdgeColors(164,Enumerable.Repeat(0xffffff,164).ToArray(),null);
        DockChecks.Check(renderer.Paint(red,false,false)&&renderer.Present(panel),"render edge colour");
        var image=(ImageBrush)panel.Background;
        var before=Read(image);
        DockChecks.Check(!renderer.Paint(red,false,false),"stationary edge not repainted");
        DockChecks.Check(renderer.Paint(red,true,false)&&renderer.Present(panel)&&renderer.Neutral&&renderer.InkEdges==null,
            "slow read drops coloured reflection");
        var direct=Read(image);
        DockChecks.Check(!direct.SequenceEqual(before)&&!renderer.Paint(bright,true,true)&&renderer.InkEdges.Brightness(.3)>250,
            "automatic ink is independent of the neutral material");
        DockChecks.Check(!renderer.Render(new Backdrop.Box(),0,true,false)&&renderer.InkEdges==null,
            "manual divider needs no screen sample");
        DockChecks.Check(renderer.Paint(red,false,false)&&renderer.Present(panel)&&Read(image).SequenceEqual(before),
            "fast edge colour can resume from neutral");
        Console.WriteLine("PASS slow desktop fallback, no stale colour, independent automatic ink");
    }
    internal static int Run(){
        CheckDirectGlass();
        DockChecks.Check(CaptureCheck.Run()==0,"one-shot glass");
        const int width=164,height=60;
        var pixels=new int[width*height];
        for(int style=0;style<3;style++){
            var f=Looks.Preset(style);
            var lens=new Glass.Optics(f,style,width,height);
            lens.PrepareDock(f,style);
            foreach(int level in new[]{0,8,45,89,90,99,100}){
                var baseGlass=new Finish{opacity=level};
                var target=new Finish{opacity=Math.Min(100,level+10)};
                double film=Glass.Film(baseGlass,style);
                double overlay=Glass.WidgetFilm(baseGlass,target,style);
                DockChecks.Check(Math.Abs(film+(1-film)*overlay-Glass.Film(target,style))<1e-9,
                    "widget uses exactly the opacity delta");
            }
            ImageBrush last=null;
            int[] previous=null;
            for(int n=0;n<4;n++){
                for(int y=0;y<height;y++)for(int x=0;x<width;x++)
                    pixels[y*width+x]=((x+n*40)%256)*65536+((y+n*61)%256)*256+((x+y+n*10)%256);
                DockChecks.Check(lens.Render(pixels,width,height,true),"changed frame dropped");
                var brush=lens.Present();
                var data=Read(brush);
                var bitmap=(BitmapSource)brush.ImageSource;
                int xMid=bitmap.PixelWidth/2,yMid=bitmap.PixelHeight/2;
                DockChecks.Check(((uint)data[yMid*bitmap.PixelWidth+xMid]>>24)<((uint)data[xMid]>>24),
                    "live desktop shows through the middle of the Dock");
                DockChecks.Check(data.SequenceEqual(Read(lens.Snapshot())),"live rendering differs from snapshot");
                if(n>0){
                    DockChecks.Check(brush==last,"allocated replacement brush");
                    DockChecks.Check(!data.SequenceEqual(previous),"stale background");
                }
                last=brush;previous=data;
                DockChecks.Check(!lens.Render(pixels,width,height,true),"idle frame was recomputed");
                pixels[0]^=1;
                DockChecks.Check(!lens.Render(pixels,width,height,true),"noise was recomputed");
            }
        }
        Console.WriteLine("PASS all 3 materials, identical live and snapshot pixels, reused surfaces, idle and noise rejection");
        ReuseCheck();
        return 0;
    }
}
