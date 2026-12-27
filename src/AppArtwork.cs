using System;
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
    static readonly Geometry body=GlassPlate.Shape(100,100,Glass.Shoulder(26.25,100,100));
    static void Back(DrawingContext d,Brush bg){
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
        d.PushClip(body);
        d.DrawGeometry(null,Line(edge,1.05),body);
        d.PushTransform(new ScaleTransform(.976,.976,50,50));
        d.DrawGeometry(null,Line(Bloom("56FFFFFF",.46,0,.46,.038),1.24),body);
        d.Pop();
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
        for(int i=0;i<4;i++){
            var pane=new Rect(23+29*(i%2),23+29*(i/2),25,25);
            var drop=pane;drop.Offset(0,2);
            d.DrawRoundedRectangle(Solid("36042E81"),Line(Solid("12062260"),1.8),drop,1.4,1.4);
            d.DrawRoundedRectangle(frame?Fade("FFFFFF","E3F7FF",84):Fade("55DBFF","1284FD",70),
                Line(Solid("B2FFFFFF"),.72),pane,1.4,1.4);
        }
        if(frame)Edge(d);
    }
    static readonly Geometry arrow=Path("M16,65 L50,31 L84,65");
    // Opposed switches. The upper thumb is knocked out of a solid track
    // so each switch remains legible with only one shared foreground colour.
    static readonly Geometry switches=Path(
        "F0 M23,10 H77 A17,17 0 0 1 77,44 H23 A17,17 0 0 1 23,10 Z "+
        "M67,27 A10,10 0 1 1 87,27 A10,10 0 1 1 67,27 Z "+
        "M23,56 H77 A17,17 0 0 1 77,90 H23 A17,17 0 0 1 23,56 Z "+
        "M23,63 H77 A10,10 0 0 1 77,83 H23 A10,10 0 0 1 23,63 Z "+
        "M16,73 A7,7 0 1 1 30,73 A7,7 0 1 1 16,73 Z");
    static void Mark(DrawingContext d,Brush ink,Geometry face,Geometry line,double thickness){
        if(line!=null)d.DrawGeometry(null,Line(ink,thickness),line);
        if(face!=null)d.DrawGeometry(ink,null,face);
    }
    static void RaisedMark(DrawingContext d,Brush ink,Geometry face,Geometry line=null,double thickness=0){
        // Give the mark a light upper bevel and a short cast shadow, both
        // baked into the icon cache. The actual face keeps the divider brush.
        if(!ink.IsFrozen){
            d.PushTransform(new TranslateTransform(1.2,4.3));
            Mark(d,Solid("43111F34"),face,line,thickness);
            d.Pop();
            d.PushTransform(new TranslateTransform(.76,2.72));
            Mark(d,Solid("9225354B"),face,line,thickness);
            d.Pop();
            d.PushTransform(new TranslateTransform(-.91,-2.42));
            Mark(d,Solid("B8FFFFFF"),face,line,thickness);
            d.Pop();
        }
        Mark(d,ink,face,line,thickness);
    }
    internal static FrameworkElement WidgetGlyph(string id,double size,Brush ink){
        var group=new DrawingGroup();
        using(var d=group.Open()){
            d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,100,100));
            if(id=="control")RaisedMark(d,ink,switches);
            else if(id=="cw"){
                // A static settings thumbnail. Never sample live quota.
                d.DrawEllipse(null,Line(Solid("C6D2DD"),10),new Point(50,50),39,39);
                d.DrawGeometry(null,Line(Fade("15CEAB","007E73",75),10),Path("M50 11 A39 39 0 1 1 11 50"));
                d.DrawGeometry(null,Line(ink,7),Path("M50 31 V50 L63 59"));
            }else if(id=="up")RaisedMark(d,ink,null,arrow,12);
            else{
                d.DrawRoundedRectangle(null,Line(ink,7),new Rect(10,16,80,68),11,11);
                d.DrawLine(Line(ink,7),new Point(10,37),new Point(90,37));
            }
        }
        // The Dock owns a mutable brush per monitor. Do not freeze that
        // brush through the drawing, or divider updates would stop working.
        if(ink.IsFrozen)group.Freeze();
        return Picture(new DrawingImage(group),size);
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
    static Image Picture(ImageSource source,double size){
        var image=new Image{Width=size,Height=size,Source=source,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return image;
    }
    static void DrawCentered(DrawingContext d,ImageSource image,double span){
        double ratio=span/Math.Max(image.Width,image.Height),w=ratio*image.Width,h=ratio*image.Height;
        d.DrawImage(image,new Rect(50-w*.5,50-h*.5,w,h));
    }
    static Brush Mat(bool light){
        return light?Fade("52677F","192235",75):Fade("FFFFFF","E0E9F7",80);
    }
    internal static FrameworkElement WidgetTheme(BitmapSource source,double size){
        var art=IconFrame.Get(source,true);
        var group=new DrawingGroup();
        using(var d=group.Open()){
            if(art.Tile){
                d.DrawGeometry(new ImageBrush(art.Image){Stretch=Stretch.UniformToFill},null,body);
            }else{
                // Some themes supply a transparent standalone mark (notably
                // the bundled chevron). Fill the tile without cutting its tips.
                d.DrawGeometry(Mat(art.Light),null,body);
                d.PushClip(body);DrawCentered(d,art.Image,82);d.Pop();
            }
        }
        group.Freeze();
        return Picture(new DrawingImage(group),size);
    }
    internal static FrameworkElement TrayGlyph(ImageSource src,double size,Brush ink=null){
        var frame=src is BitmapSource?IconFrame.Get((BitmapSource)src,false):null;
        double span=size*.8;
        if(frame==null)return Picture(src,span);
        if(ink!=null&&frame.Template){
            var symbol=new Border{Width=span,Height=span,Background=ink,
                OpacityMask=new ImageBrush(frame.Image){Stretch=Stretch.Uniform}};
            RenderOptions.SetBitmapScalingMode(symbol,BitmapScalingMode.HighQuality);
            return symbol;
        }
        return Picture(frame.Image,span);
    }
    static void Bitmap(DrawingContext d,ImageSource image,bool frame){
        var art=image is BitmapSource?IconFrame.Get((BitmapSource)image,false):null;
        if(art!=null)image=art.Image;
        bool mat=frame&&(art==null||!art.Tile);
        if(mat)Back(d,Mat(art!=null&&art.Light));
        if(image==null||image.Width<=0||image.Height<=0){
            d.DrawRoundedRectangle(Fade("90C6FF","256ADC",73),Line(Solid("88FFFFFF"),1.8),new Rect(14,21,72,58),9,9);
            d.DrawLine(Line(Solid("D3FFFFFF"),4),new Point(24,35),new Point(76,35));
        }else if(frame&&!mat){
            d.DrawGeometry(new ImageBrush(image){Stretch=Stretch.UniformToFill},null,body);
        }else DrawCentered(d,image,mat?80:100);
        if(frame)Edge(d);
    }
    // Unmatched Start entries and tray status symbols use the same shape
    // and sizing as a Dock app. Keep the source and all its small details.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource,DrawingImage> tiles=
        new System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource,DrawingImage>();
    internal static FrameworkElement NativeTile(BitmapSource src,double size){
        var art=tiles.GetValue(src,delegate(BitmapSource image){
            var group=new DrawingGroup();
            using(var d=group.Open())Bitmap(d,image,true);
            group.Freeze();
            var drawing=new DrawingImage(group);drawing.Freeze();return drawing;
        });
        return Picture(art,size);
    }
    public static FrameworkElement Create(string id,ImageSource icon,double size,bool frame,bool custom){
        id=(id??"").ToLowerInvariant();
        if(custom&&icon!=null){
            if(icon is BitmapSource){
                if(Widgets.IsButton(id))return WidgetTheme((BitmapSource)icon,size);
                icon=IconFrame.Get((BitmapSource)icon,true).Image;
            }
            return Picture(icon,size);
        }
        if(id=="up"||id=="control"||id=="cw")
            return WidgetGlyph(id,size,Brushes.Black);
        if(frame&&icon is BitmapSource&&id!="win"&&id!="explorer.exe"&&!id.EndsWith(@"\explorer.exe"))
            return NativeTile((BitmapSource)icon,size);
        var group=new DrawingGroup();
        using(var d=group.Open()){
            // Frameless originals use their own drawing bounds, just as
            // transparent padding is removed from bitmap artwork.
            if(frame)d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,100,100));
            if(id=="win")Start(d,frame);
            else if(id=="explorer.exe"||id.EndsWith(@"\explorer.exe"))Folder(d,frame);
            else Bitmap(d,icon,frame);
        }
        var art=new DrawingImage(group);if(art.CanFreeze)art.Freeze();
        return Picture(art,size);
    }
}
