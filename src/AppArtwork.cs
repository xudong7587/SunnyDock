using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;

// Every vector is described in a 100-unit square. Keeping the drawing vector
// based avoids baking in the current display DPI or the current hover scale.
public static class AppArtwork {
    static Color C(string value){return (Color)ColorConverter.ConvertFromString("#"+value);}
    static Brush Solid(string hex){return new SolidColorBrush(C(hex));}
    static Brush Fade(string a,string b,double degrees){return new LinearGradientBrush(C(a),C(b),degrees);}
    static Brush Bloom(string a,double u,double v,double x,double y){
        var top=C(a);
        var grad=new RadialGradientBrush(top,Color.FromArgb(0,top.R,top.G,top.B));
        grad.Center=grad.GradientOrigin=new Point(u,v);grad.RadiusX=x;grad.RadiusY=y;return grad;
    }
    static Pen Line(Brush brush,double thickness){
        return new Pen(brush,thickness){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
    }
    static Geometry Path(string path){return Geometry.Parse(path);}
    static readonly Geometry body=Path("M50,2 C73,2 81.25,2 89.75,10.25 C98,18.75 98,27 98,50 C98,73 98,81.25 89.75,89.75 C81.25,98 73,98 50,98 C27,98 18.75,98 10.25,89.75 C2,81.25 2,73 2,50 C2,27 2,18.75 10.25,10.25 C18.75,2 27,2 50,2 Z");
    static void Back(DrawingContext d,Brush bg){
        d.PushTransform(new TranslateTransform(0,1.25));
        d.DrawGeometry(Solid("3D071831"),Line(Solid("110A1937"),2),body);
        d.Pop();
        d.DrawGeometry(bg,null,body);
        d.DrawGeometry(Bloom("5CFFFFFF",.24,.02,.83,.48),null,body);
        d.DrawGeometry(Bloom("1D294779",.72,1.14,.92,.33),null,body);
    }
    static void Edge(DrawingContext d){
        var edge=new LinearGradientBrush{StartPoint=new Point(.5,0),EndPoint=new Point(.5,1)};
        edge.GradientStops.Add(new GradientStop(C("A4FFFFFF"),0));
        edge.GradientStops.Add(new GradientStop(C("29FFFFFF"),.08));
        edge.GradientStops.Add(new GradientStop(C("0CDBEEFF"),.52));
        edge.GradientStops.Add(new GradientStop(C("18F7FAFF"),.91));
        edge.GradientStops.Add(new GradientStop(C("60F0F6FF"),1));
        d.DrawGeometry(null,Line(edge,1.05),body);
        d.PushTransform(new ScaleTransform(.976,.976,50,50));
        d.DrawGeometry(null,Line(Bloom("56FFFFFF",.46,0,.46,.038),1.24),body);
        d.Pop();
    }
    static void Start(DrawingContext d,bool frame){
        if(frame){
            Back(d,Fade("17B7FF","0A46DE",72));
            d.PushClip(body);
            d.DrawGeometry(Bloom("8020F8FF",.82,.09,.63,.61),null,body);
            d.DrawGeometry(Bloom("902C38FF",.10,.92,.77,.5),null,body);
            d.DrawGeometry(Fade("31FFFFFF","00FFFFFF",57),null,Path("M0 0H102V18C73 4 54 58 1 42Z"));
            d.Pop();
        }
        d.PushTransform(new ScaleTransform(frame?1:1.38,frame?1:1.38,50,50));
        for(int i=0;i<4;i++){
            var pane=new Rect(23+29*(i%2),23+29*(i/2),25,25);
            var drop=pane;drop.Offset(0,2);
            d.DrawRoundedRectangle(Solid("36042E81"),Line(Solid("12062260"),1.8),drop,1.4,1.4);
            d.DrawRoundedRectangle(frame?Fade("FFFFFF","E3F7FF",84):Fade("55DBFF","1284FD",70),
                Line(Solid("B2FFFFFF"),.72),pane,1.4,1.4);
        }
        d.Pop();
        if(frame)Edge(d);
    }
    static void Controls(DrawingContext d){
        for(int j=0;j<2;j++){
            bool upper=j==0;
            double y=12+42*j;
            var track=new Rect(4,y,92,34);
            d.DrawRoundedRectangle(Solid("4D101114"),Line(Solid("1A151517"),3),new Rect(4,y+2.8,92,34),17,17);
            d.DrawRoundedRectangle(upper?Fade("FFFFFF","D1D2D5",77):Fade("131315","535459",72),
                Line(Fade("FFFFFF","C7C8CA",81),upper?1.9:3.8),track,17,17);
            d.DrawRoundedRectangle(Bloom(upper?"DDFFFFFF":"4DFFFFFF",.34,.14,.63,.33),null,track,17,17);
            var p=new Point(upper?77:23,y+17);
            d.DrawEllipse(Solid("68121418"),Line(Solid("29111216"),2),new Point(p.X,p.Y+2),12.4,12.4);
            d.DrawEllipse(upper?Fade("535458","0B0B0E",78):Fade("FFFFFF","C4C5C8",72),
                Line(Fade("EEFFFFFF","22121212",77),1.1),p,12.3,12.3);
            d.DrawEllipse(Bloom(upper?"75FFFFFF":"FAFFFFFF",.36,.14,.46,.38),null,p,12,12);
        }
    }
    static void Chevron(DrawingContext d,bool light){
        var edge=Path("M11 66 L50 28 L89 66");
        d.PushTransform(new TranslateTransform(0,6));
        d.DrawGeometry(null,Line(Solid("41101114"),18),edge);
        d.Pop();
        d.PushTransform(new TranslateTransform(0,3));
        d.DrawGeometry(null,Line(Solid(light?"AC898B91":"CE0C0C0F"),16),edge);
        d.Pop();
        d.DrawGeometry(null,Line(light?Fade("FFFFFF","D5D6DB",80):Fade("626368","121215",80),16),edge);
        d.PushTransform(new TranslateTransform(0,-5));
        d.DrawGeometry(null,Line(light?Solid("ECFFFFFF"):Fade("7BFFFFFF","20FFFFFF",90),2.8),edge);
        d.Pop();
    }
    static void Folder(DrawingContext d,bool frame){
        if(frame)Back(d,Fade("FFFEF6","FFF2D0",77));
        d.PushTransform(new ScaleTransform(frame?.875:1,frame?.875:1,50,50));
        var rear=Path("M4 30Q4 20 14 20H36C43 20 44 29 52 29H86Q96 29 96 39V74Q96 83 86 83H14Q4 83 4 73Z");
        d.PushTransform(new TranslateTransform(0,2.5));
        d.DrawGeometry(Solid("3C935012"),Line(Solid("11964B05"),2.8),rear);d.Pop();
        d.DrawGeometry(Fade("FFB822","E77608",82),Line(Solid("6CE28210"),.9),rear);
        d.DrawRoundedRectangle(Fade("FFFFFF","DAEDFF",80),null,new Rect(11,34,78,26),4,4);
        var front=Path("M4 48Q4 41 11 41H43C50 41 53 36 60 36H89Q96 36 96 43V74Q96 83 87 83H13Q4 83 4 74Z");
        d.DrawGeometry(Fade("FFEA79","FFB20A",83),Line(Fade("FFFFBD","FFB01C",90),1.3),front);
        d.DrawGeometry(Bloom("66FFFFFF",.18,0,.86,.48),null,front);
        d.DrawRoundedRectangle(Solid("38AE6707"),null,new Rect(27,64,46,20),7,7);
        d.DrawRoundedRectangle(Fade("31B9FF","1454C7",85),Line(Solid("552060AE"),1),new Rect(28,62,44,20),6,6);
        d.DrawRoundedRectangle(Solid("183C7D"),null,new Rect(38,68,24,5.5),2.75,2.75);
        d.DrawRoundedRectangle(Solid("86A0ECFF"),null,new Rect(38,73,24,1.3),.65,.65);
        d.Pop();
        if(frame)Edge(d);
    }
    // Remove only genuinely transparent margins. The original alpha and
    // antialiasing remain intact. User-provided artwork bypasses this step.
    static ImageSource Trim(ImageSource image,out bool light,out bool full){
        light=full=false;
        var src=image as BitmapSource;
        if(src==null)return image;
        try{
            int w=src.PixelWidth,h=src.PixelHeight;
            if(w<3||h<3||w>512||h>512)return image;
            var bmp=new FormatConvertedBitmap(src,PixelFormats.Bgra32,null,0);
            var p=new byte[4*w*h];bmp.CopyPixels(p,4*w,0);
            int l=w,t=h,r=-1,b=-1,n=0,white=0;
            for(int y=0,i=0;y<h;y++)for(int x=0;x<w;x++,i+=4){
                if(p[i+3]<12)continue;
                l=Math.Min(l,x);r=Math.Max(r,x);t=Math.Min(t,y);b=Math.Max(b,y);
                if(p[i+3]<110)continue;
                ++n;if(p[i]>215&&p[i+1]>215&&p[i+2]>215)++white;
            }
            if(r<=l||b<=t)return image;
            light=n>0&&white>n*.54;full=n>.88*(r-l+1)*(b-t+1);
            l=Math.Max(0,l-1);t=Math.Max(0,t-1);r=Math.Min(w-1,r+1);b=Math.Min(h-1,b+1);
            if(l==0&&t==0&&r==w-1&&b==h-1)return image;
            var crop=new CroppedBitmap(src,new Int32Rect(l,t,r-l+1,b-t+1));crop.Freeze();return crop;
        }catch{return image;}
    }
    static void Bitmap(DrawingContext d,ImageSource image,bool frame,bool custom){
        bool light=false,full=false;
        if(!custom)image=Trim(image,out light,out full);
        bool mat=frame&&!custom&&!full;
        if(mat)Back(d,light?Fade("52677F","192235",75):Fade("FFFFFF","E0E9F7",80));
        double span=custom?99:mat?79:frame?96:98;
        if(image==null||image.Width<=0||image.Height<=0){
            d.DrawRoundedRectangle(Fade("90C6FF","256ADC",73),Line(Solid("88FFFFFF"),1.8),new Rect(14,21,72,58),9,9);
            d.DrawLine(Line(Solid("D3FFFFFF"),4),new Point(24,35),new Point(76,35));
        }else{
            double ratio=span/Math.Max(image.Width,image.Height),w=ratio*image.Width,h=ratio*image.Height;
            if(full&&frame&&!custom)d.PushClip(body);
            d.DrawImage(image,new Rect(50-w*.5,50-h*.5,w,h));
            if(full&&frame&&!custom)d.Pop();
        }
        if(frame&&!custom)Edge(d);
    }
    // Generated PNGs include export padding and sometimes a low-opacity shadow.
    // Measure once per decoded image. Keep the complete artwork for rendering.
    sealed class InkBounds {
        public Rect Box;
    }
    static readonly ConditionalWeakTable<BitmapSource,InkBounds> inkCache=new ConditionalWeakTable<BitmapSource,InkBounds>();
    static InkBounds MeasureInk(BitmapSource src){
        int w=src.PixelWidth,h=src.PixelHeight;
        var result=new InkBounds{Box=Rect.Empty};
        if(w<16||h<16||w>1024||h>1024)return result;
        var pixels=new byte[w*h*4];
        if(src.Format!=PixelFormats.Pbgra32&&src.Format!=PixelFormats.Bgra32)
            src=new FormatConvertedBitmap(src,PixelFormats.Pbgra32,null,0);
        src.CopyPixels(pixels,w*4,0);
        int left=w,top=h,right=-1,bottom=-1;
        for(int y=0,i=3;y<h;y++)for(int x=0;x<w;x++,i+=4){
            if(pixels[i]<48)continue;
            left=Math.Min(left,x);right=Math.Max(right,x);
            top=Math.Min(top,y);bottom=Math.Max(bottom,y);
        }
        if(left<right&&top<bottom)result.Box=new Rect(left,top,right-left+1,bottom-top+1);
        return result;
    }
    static FrameworkElement ThemeIcon(BitmapSource src,double size){
        Rect ink=inkCache.GetValue(src,MeasureInk).Box;
        if(ink.IsEmpty)return null;
        double extent=Math.Max(ink.Width,ink.Height),side=Math.Max(src.PixelWidth,src.PixelHeight);
        if(extent>=side*.98||extent<side*.25)return null;
        double scale=.98*size/extent;
        // The slot stays fixed, including the anchor used for magnification.
        // Paint the uncut image around the visible center so soft shadows can
        // extend past the slot without changing spacing or mouse hit areas.
        var slot=new Canvas{Width=size,Height=size,ClipToBounds=false};
        var art=new Image{Source=src,Width=src.PixelWidth*scale,Height=src.PixelHeight*scale,
            Stretch=Stretch.Fill,IsHitTestVisible=false};
        RenderOptions.SetBitmapScalingMode(art,BitmapScalingMode.HighQuality);
        Canvas.SetLeft(art,size*.5-(ink.X+ink.Width*.5)*scale);
        Canvas.SetTop(art,size*.5-(ink.Y+ink.Height*.5)*scale);
        slot.Children.Add(art);
        return slot;
    }
    public static FrameworkElement Create(string id,ImageSource icon,double size,bool frame,bool custom){
        if(custom&&icon is BitmapSource){
            string asset=LocalStudio.AssetFor(id)??"";
            if(asset.StartsWith("local-",StringComparison.OrdinalIgnoreCase)||asset.StartsWith("sync-",StringComparison.OrdinalIgnoreCase)){
                var fitted=ThemeIcon((BitmapSource)icon,size);
                if(fitted!=null)return fitted;
            }
        }
        var group=new DrawingGroup();
        id=(id??"").ToLowerInvariant();
        using(var d=group.Open()){
            d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,100,100));
            if(custom)Bitmap(d,icon,frame,true);
            else if(id=="win")Start(d,frame);
            else if(id=="control")Controls(d);
            else if(id=="up-light"||id=="up")Chevron(d,id=="up-light");
            else if(id=="explorer.exe"||id.EndsWith(@"\explorer.exe"))Folder(d,frame);
            else Bitmap(d,icon,frame,false);
        }
        var art=new DrawingImage(group);if(art.CanFreeze)art.Freeze();
        var root=new Image{Width=size,Height=size,Source=art,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(root,BitmapScalingMode.HighQuality);
        return root;
    }
}
