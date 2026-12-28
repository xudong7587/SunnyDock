using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public static partial class Glass {
    internal sealed partial class Optics {
        // Actual element strides and array sizes retained by the shared map,
        // excluding headers and transient input, blur and output buffers.
        internal int GeometryBytes {
            get{
                int bytes=rays.Length*Marshal.SizeOf(typeof(Sample));
                if(interior==null)return bytes;
                if(interior.tint!=null)return bytes+interior.tint.Length*Marshal.SizeOf(typeof(Tint));
                return bytes+Buffer.ByteLength(interior.offset)+Buffer.ByteLength(interior.gain)+Buffer.ByteLength(interior.alpha);
            }
        }
    }
}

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
    static void CheckMenuBuffers(){
        var slot=new DesktopFrame.PixelSlot();
        var first=slot.Take(2048);
        first[0]=first[1023]=first[2047]=0x123456;
        slot.Return(first);
        var second=slot.Take(first.Length);
        var other=slot.Take(first.Length);
        DockChecks.Check(first==second&&first.All(x=>x==0)&&second!=other,
            "exclusive cleared menu buffers");
        slot.Return(second);slot.Return(other);
        DockChecks.Check(slot.Take(131).Length==131&&
            DesktopFrame.Read(new Backdrop.Box{right=11,bottom=12},new int[131])==null,
            "snapshot buffers must match the capture size");
        foreach(int style in new[]{0,1,2}){
            var finish=Looks.Preset(style);
            var box=new Backdrop.Box{left=-720,right=0,bottom=367};
            var raw=DesktopFrame.Read(box);
            var regular=new Glass.Optics(finish,style,331,177);
            var once=Glass.Optics.ForSnapshot(finish,style,331,177);
            int x,y;
            DockChecks.Check(regular.Render(raw,box.W,box.H)&&once.RenderMenu(raw,box.W,box.H),
                "menu render");
            var output=once.Snapshot();
            DockChecks.Check(once.Brightness(out x).SequenceEqual(regular.Brightness(out y))&&x==y,
                "menu contrast changed");
            once.ReleaseMenuPixels();
            DockChecks.Check(output.IsFrozen&&Read(regular.Snapshot()).SequenceEqual(Read(output)),
                "released menu buffers must not change snapshot pixels");
        }
        Console.WriteLine("PASS cleared menu buffers, exclusive ownership, frozen pixels and contrast for all materials");
    }
    static double FrameTime(Glass.Optics map,int[] data,int w,int h){
        const int count=5;
        var timer=Stopwatch.StartNew();
        for(int i=0;i<count;i++){
            map.Invalidate();
            map.Render(data,w,h);
        }
        return timer.Elapsed.TotalMilliseconds/count;
    }
    static void CompareGeometry(Finish f,int mode,int width,int height,bool report){
        var original=new Glass.Optics(f,mode,width,height);
        var compact=Glass.Optics.ForSnapshot(f,mode,width,height);
        int w=width+23,h=height+11;
        var data=new int[w*h];
        for(int i=0;i<data.Length;i++)data[i]=unchecked(i*73856093^(i>>4)*19349663);
        original.Render(data,w,h);compact.Render(data,w,h);
        DockChecks.Check(Read(original.Snapshot()).SequenceEqual(Read(compact.Snapshot())),
            "lossless menu optics "+mode+" "+width+"x"+height);
        if(!report)return;
        DockChecks.Check(compact.GeometryBytes<original.GeometryBytes*(mode==2?.65:.25),
            "menu geometry size "+mode);
        Console.WriteLine("PASS menu {0} full/compact arrays {1}/{2} bytes, warm render {3:F2}/{4:F2} ms",
            mode,original.GeometryBytes,compact.GeometryBytes,
            FrameTime(original,data,w,h),FrameTime(compact,data,w,h));
    }
    internal static int MenuGeometry(){
        foreach(int mode in new[]{0,1,2}){
            CompareGeometry(Looks.StartPreset(mode),mode,1108,706,true);
            var edge=new Finish{radius=30,frost=0,highlight=100,refraction=100};
            CompareGeometry(edge,mode,313,159,false);
            CompareGeometry(edge,mode,19,23,false);
        }
        return 0;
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
        CheckMenuBuffers();
        MenuGeometry();
        SunnyStart.MeasureSnapshotCost();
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

internal partial class SunnyStart {
    // Compare the original private-buffer path to an actual normal menu
    // open. Both use the same generated 175% DPI input, frozen output and
    // prewarmed geometry. No desktop sample or WPF window participates.
    internal static void MeasureSnapshotCost(){
        if(!Shell.StudioTesting)throw new InvalidOperationException();
        const int width=1108,height=706,count=4;
        var area=new Backdrop.Box{right=1939,bottom=1236};
        var finish=Looks.StartPreset(0);
        Func<ImageBrush> baseline=delegate{
            var raw=DesktopFrame.Read(area);
            var lens=Glass.Optics.ForSnapshot(finish,0,width,height);
            int columns;
            DockChecks.Check(lens.Render(raw,area.W,area.H)&&lens.Brightness(out columns).Length>0,"reference glass");
            return lens.Snapshot();
        };
        Func<ImageBrush> menu=delegate{
            var scene=new MenuSnapshot(area,width,height,false);
            try{return scene.Render(finish,0);}
            finally{scene.Close();}
        };
        var method=typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",Type.EmptyTypes);
        var allocated=method==null?null:(Func<long>)Delegate.CreateDelegate(typeof(Func<long>),method);
        foreach(var render in new[]{baseline,menu}){
            DockChecks.Check(render().IsFrozen,"warm menu frame");
            var timer=new Stopwatch();
            long before=allocated==null?0:allocated();
            int gen=GC.CollectionCount(2);
            timer.Start();
            for(int i=0;i<count;i++)DockChecks.Check(render().IsFrozen,"menu frame");
            timer.Stop();
            long bytes=allocated==null?-1:(allocated()-before)/count;
            Console.WriteLine("Synthetic Start 1939x1236 {0}: {1} bytes/frame, {2:F2} ms/frame, {3} Gen2 collections in {4} frames",
                render==baseline?"private":"reused",bytes,timer.Elapsed.TotalMilliseconds/count,GC.CollectionCount(2)-gen,count);
        }
    }
}
