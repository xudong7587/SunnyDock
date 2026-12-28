using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Offscreen STA checks. Only the isolated test profile receives copies.
internal static class IconArtworkChecks {
    static void Check(bool ok,string what){
        if(!ok)throw new InvalidOperationException("Icon artwork: "+what);
    }
    static byte[] Render(FrameworkElement icon,int size){
        icon.Measure(new Size(size,size));icon.Arrange(new Rect(0,0,size,size));icon.UpdateLayout();
        var frame=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
        frame.Render(icon);
        var data=new byte[4*size*size];frame.CopyPixels(data,size*4,0);return data;
    }
    static void Silhouette(bool vertical){
        // Icon-themes/tests/icon-quality.test.mjs: offset L, faint outer
        // matte, detached edge and a fleck inside the bounding rectangle.
        int w=vertical?36:72,h=vertical?72:36;
        var pixels=new byte[128*128*4];
        Action<int,int,byte> paint=delegate(int x,int y,byte a){
            int i=4*(y*128+x);pixels[i+2]=255;pixels[i+3]=a;
        };
        for(int y=4;y<124;y++)for(int x=4;x<124;x++)paint(x,y,9);
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)if(x<12||y>=h-12)paint(x+18,y+27,255);
        for(int y=6;y<17;y++)paint(1,y,200);
        paint(18+w-5,32,255);
        var image=IconFrame.Display(pixels,128,128);
        Check(image!=null&&image.PixelWidth==w&&image.PixelHeight==h,"visible silhouette");
        var view=AppArtwork.Create("test",image,40,false,true);
        var rendered=Render(view,40);
        int left=40,top=40,right=0,bottom=0;
        for(int y=0;y<40;y++)for(int x=0;x<40;x++){
            if(rendered[4*(y*40+x)+3]<32)continue;
            Check(x<20||y>=20,"crop debris");
            left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);
        }
        Check(left+right==39&&top+bottom==39,"centering");
        Check(right-left+1==(vertical?20:40)&&bottom-top+1==(vertical?40:20),"aspect ratio");
    }
    static void Ink(){
        var brush=new SolidColorBrush(Colors.Black);
        foreach(var key in new[]{"up","control"}){
            brush.Color=Colors.Black;
            var icon=AppArtwork.WidgetGlyph(key,40,brush);
            var black=Render(icon,40);
            brush.Color=Colors.White;
            var white=Render(icon,40);
            int changed=0;
            for(int i=0;i<black.Length;i+=4){
                if(black[i+3]>200&&black[i]<90&&white[i]>180&&white[i]-black[i]>115)changed++;
                if(black[i+3]>=250)
                    Check(Math.Max(black[i],Math.Max(black[i+1],black[i+2]))<=170,key+" has a white bevel in dark ink");
            }
            Check(changed>100,key+" did not track the divider brush");
        }
    }
    static void CornerCoverage(){
        const int side=128;
        var pixels=new byte[side*side*4];
        int partial=0;
        for(int y=0;y<side;y++)for(int x=0;x<side;x++){
            double dx=Math.Max(0,Math.Abs(x+.5-side*.5)-32);
            double dy=Math.Max(0,Math.Abs(y+.5-side*.5)-32);
            double coverage=Math.Max(0,Math.Min(1,24.5-Math.Sqrt(dx*dx+dy*dy)));
            int k=4*(y*side+x);
            pixels[k+2]=255;
            pixels[k+3]=(byte)Math.Round(coverage*255);
            if(pixels[k+3]>=96&&pixels[k+3]<=186)partial++;
        }
        pixels[4*(side*64+64)+3]=44;
        var image=IconFrame.Display(pixels,side,side);
        Check(image.PixelWidth==112&&image.PixelHeight==112,"rounded tile bounds");
        var result=new byte[112*112*4];image.CopyPixels(result,112*4,0);
        int retained=0;
        for(int k=0;k<result.Length;k+=4){
            int a=result[k+3];
            if(a>=96&&a<=186)retained++;
            Check(result[k+2]==a,"premultiplied corner colour");
        }
        Check(partial>20&&retained==partial,"lost fractional coverage on curved edges");
        Check(result[4*(112*56+56)+3]==44,"enclosed translucency");
        Console.WriteLine("PASS rounded icon alpha coverage, premultiplied colour and enclosed transparency");
    }
    static void StandardFrame(int side){
        int inset=side/32;
        var data=new byte[side*side*4];
        for(int y=inset;y<side-inset;y++)for(int x=inset;x<side-inset;x++)
            data[(y*side+x)*4+3]=255;
        var source=IconFrame.Display(data,side,side);
        Check(source.PixelWidth==side-2*inset,"studio inset");
        var left=Render(AppArtwork.Create("app",source,40,false,true),40);
        var right=Render(AppArtwork.WidgetTheme(source,40),40);
        foreach(int i in new[]{20,20*40,20*40+39,39*40+20})
            Check(left[i*4+3]>220&&right[i*4+3]>220,"unequal subject sizes");
    }
    static void CheckTile(string key){
        var theme=IconStore.Get(key);
        Check(theme!=null,key+" asset missing");
        var pixels=Render(AppArtwork.WidgetTheme(theme,40),40);
        Check(pixels[3]<32,key+" must have rounded corners");
        foreach(int index in new[]{20,20*40,20*40+39,39*40+20})
            Check(pixels[index*4+3]>150,key+" has a second inset");
    }
    static void ChevronUpgrade(string icons,string folder,Dictionary<string,string> index){
        string profile=Path.Combine(Shell.Dir,"glass.json"),manifest=Path.Combine(folder,"index.json");
        Check(!File.Exists(profile)&&!File.Exists(manifest),"empty migration fixture");
        var previous=Looks.data;
        string silver=index["up"],replacement=index["control"];
        Check(silver!=Looks.PreviousChevron&&silver!=replacement,"new silver chevron in bundle");
        try{
            File.Copy(Path.Combine(icons,"index.json"),manifest);
            foreach(string prior in new[]{Looks.PreviousChevron,replacement,null}){
                Looks.data=new Looks();
                Looks.data.art["win"]=replacement;
                if(prior!=null)Looks.data.art["up"]=prior;
                Looks.data.widgetThemes["up"]=prior!=null;
                Looks.Save();
                Looks.Load();
                string original;
                Looks.data.art.TryGetValue("up",out original);
                Check(original==prior&&Looks.data.art["win"]==replacement,"load legacy profile");
                string before=File.ReadAllText(profile);
                Looks.LoadBundledIcons();
                string expected=prior==Looks.PreviousChevron?silver:prior;
                string actual;
                bool present=Looks.data.art.TryGetValue("up",out actual);
                Check(present==(expected!=null)&&actual==expected&&Widgets.Follow("up")==present,
                    "upgrade only the previous default chevron");
                Check(Looks.data.art.Count==(present?2:1)&&Looks.data.art["win"]==replacement,
                    "preserve unrelated assignments");
                if(prior!=Looks.PreviousChevron)Check(File.ReadAllText(profile)==before,"leave user artwork untouched");
                // Decode directly so the preload benchmark below still starts cold.
                if(present)Check(LocalStudio.LoadAsset(actual).IsFrozen,"decodable migrated artwork");
                Looks.Save();
                Looks.Load();
                Check(Looks.data.art.TryGetValue("up",out actual)==present&&actual==expected,"chevron after save and reopen");
            }
            Console.WriteLine("PASS silver chevron upgrade, replacement and explicit removal");
        }finally{
            Looks.data=previous;
            File.Delete(manifest);
            File.Delete(profile);
        }
    }
    internal static int Run(){
        Check(Shell.StudioTesting&&Directory.Exists(Shell.Dir),"isolated profile required");
        string icons=Path.Combine(Environment.CurrentDirectory,"icons");
        string folder=Path.Combine(Shell.Dir,"icons");
        Directory.CreateDirectory(folder);
        var index=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(
            File.ReadAllText(Path.Combine(icons,"index.json")));
        var names=Directory.GetFiles(icons,"*.png").Select(Path.GetFileName).ToArray();
        foreach(string name in names)File.Copy(Path.Combine(icons,name),Path.Combine(folder,name));
        ChevronUpgrade(icons,folder,index);
        Silhouette(false);Silhouette(true);StandardFrame(256);StandardFrame(640);CornerCoverage();Ink();
        Check(IconFrame.Display(new byte[64*64*4],64,64)==null,"empty image");
        foreach(string name in names)index[name]=name;
        Looks.data.art=index;
        var timer=Stopwatch.StartNew();
        Check(IconStore.Preload(names).Wait(TimeSpan.FromSeconds(30)),"preload timed out");
        long warm=timer.ElapsedMilliseconds;
        int total=0;
        foreach(string name in names){
            var image=IconStore.Get(name);
            Check(image!=null&&image.IsFrozen,name+" did not cross threads as a frozen image");
            Check(ReferenceEquals(image,IconStore.Get(name)),name+" missing from cache");
            total+=4*image.PixelWidth*image.PixelHeight;
        }
        Check(total<=names.Length*4*256*256,"oversized display cache");
        CheckTile("up");CheckTile("control");
        Console.WriteLine("Icons PASS: {0} PNGs, {1:F1} MiB decoded pixels, {2} ms preload",
            names.Length,total/1048576.0,warm);
        return 0;
    }
}
