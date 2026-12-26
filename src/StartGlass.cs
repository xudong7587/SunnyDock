using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Threading;

partial class SunnyStart {
    bool lightText,glassMenu;
    string MenuInk {get{return lightText?"#FFFFFF":"#12151B";}}
    string HoverTint {get{return lightText?"#40000000":"#86FFFFFF";}}
    Brush SelectedTint {get{return BrushOf(lightText?"#58000000":"#BDFFFFFF");}}
    static readonly Brush darkInk=BrushOf("#12151B");
    static readonly DropShadowEffect onDark=InkShadow(true),onLight=InkShadow(false);
    static DropShadowEffect InkShadow(bool white){
        var shadow=Skin.Shadow(white?.75:.5,3,.7);
        shadow.Color=white?Colors.Black:Colors.White;shadow.Freeze();return shadow;
    }
    // Track only realized labels and rail glyphs. Scrolling can change the
    // background under them even when the optical texture itself is unchanged.
    readonly HashSet<FrameworkElement> inkTargets=new HashSet<FrameworkElement>();
    GlassPlate menuGlass;
    bool inkQueued;
    T WatchInk<T>(T node) where T:FrameworkElement{
        if(!glassMenu)return node;
        node.Loaded+=delegate{inkTargets.Add(node);QueueInk();};
        node.Unloaded+=delegate{inkTargets.Remove(node);};
        return node;
    }
    void QueueInk(){
        if(inkQueued||closing)return;
        inkQueued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
            inkQueued=false;
            if(!closing&&IsVisible&&menuGlass.IsVisible)UpdateInk();
        }));
    }
    readonly byte[] inkSample=new byte[21*9*4];
    bool WhiteAt(BitmapSource frame,Point p,bool white){
        int w=Math.Min(21,frame.PixelWidth),h=Math.Min(9,frame.PixelHeight);
        int x=Clamp((int)(p.X*frame.PixelWidth/menuGlass.ActualWidth)-w/2,0,frame.PixelWidth-w);
        int y=Clamp((int)(p.Y*frame.PixelHeight/menuGlass.ActualHeight)-h/2,0,frame.PixelHeight-h);
        frame.CopyPixels(new Int32Rect(x,y,w,h),inkSample,w*4,0);
        double luma=0;
        for(int i=0;i<w*h*4;i+=4)
            luma+=.2126*inkSample[i+2]+.7152*inkSample[i+1]+.0722*inkSample[i];
        double film=menuGlass.FilmOpacity;
        // Keep the current colour through a band of midtones to prevent flicker.
        return luma/(w*h)*(1-film)+255*film<(white?147:123);
    }
    void UpdateInk(){
        var brush=menuGlass.Background as ImageBrush;
        var photo=brush==null?null:brush.ImageSource as BitmapSource;
        if(photo==null||menuGlass.ActualWidth<1||menuGlass.ActualHeight<1)return;
        if(photo.Format!=PixelFormats.Bgra32&&photo.Format!=PixelFormats.Bgr32)
            photo=new FormatConvertedBitmap(photo,PixelFormats.Bgra32,null,0);
        bool header=WhiteAt(photo,new Point(main.ColumnDefinitions[1].Width.Value+12,24),lightText);
        if(header!=lightText){
            lightText=header;
            if(gridButton!=null&&listButton!=null&&namesToggle!=null)UpdateModes();
        }
        foreach(var node in inkTargets){
            if(!node.IsVisible||!main.IsAncestorOf(node)||node.ActualWidth<1||node.ActualHeight<1)continue;
            double x=node.ActualWidth*.5;
            var text=node as TextBlock;
            if(text!=null&&text.TextAlignment==TextAlignment.Left)x=Math.Min(30,x);
            var p=node.TranslatePoint(new Point(x,node.ActualHeight*.5),menuGlass);
            if(p.Y<0||p.Y>menuGlass.ActualHeight)continue;
            bool white=WhiteAt(photo,p,node.Effect==onDark);
            var shadow=white?onDark:onLight;
            if(node.Effect==shadow)continue;
            var ink=white?Brushes.White:darkInk;
            if(text!=null)text.Foreground=ink;
            else ((System.Windows.Shapes.Path)node).Stroke=ink;
            node.Effect=shadow;
        }
    }

    internal void ApplyStartGlass(){
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        var owner=Owner as Dock;
        double scale=owner!=null?owner.LensScale:Looks.data.scale*.01;
        const double gutter=8;
        var plate=menuGlass=new GlassPlate(Looks.Now.radius*scale,true){IsHitTestVisible=false};
        int appearance=Looks.data.startAppearance;
        glassMenu=appearance!=1&&appearance!=2;
        lightText=appearance==1;
        if(glassMenu){
            new LiveLens(plate).PaintDock(Width-gutter*2,Height-gutter*2,scale,true);
            plate.MaterialChanged+=QueueInk;
            main.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(delegate{QueueInk();}),true);
            main.SizeChanged+=delegate{QueueInk();};
        }else{
            // Opaque modes require no desktop sampling and ignore Dock tint.
            plate.Background=new LinearGradientBrush(
                BrushOf(lightText?"#292B31":"#FAFBFC").Color,
                BrushOf(lightText?"#1D1F23":"#F0F1F4").Color,80);
            plate.BorderBrush=BrushOf(lightText?"#55FFFFFF":"#30000000");
        }
        BuildMenuContent();
        var face=new Grid();
        face.SizeChanged+=delegate{
            double width=face.ActualWidth,height=face.ActualHeight;
            if(width>0&&height>0)face.Clip=GlassPlate.Shape(width,height,Glass.Shoulder(plate.Radius,width,height));
        };
        face.Children.Add(main);
        var surfaces=new Grid{Margin=new Thickness(gutter)};
        surfaces.Children.Add(plate);
        surfaces.Children.Add(face);
        Content=surfaces;
        if(glassMenu){
            // Don't show unblurred text underneath the first frame.
            Loaded+=delegate{
                if(Opacity==0||plate.Background is ImageBrush)return;
                surfaces.Opacity=0;
                plate.MaterialChanged+=delegate{
                    if(plate.Background is ImageBrush){
                        UpdateInk();surfaces.Opacity=1;
                    }
                };
                Shell.Later(320,delegate{
                    if(!closing&&surfaces.Opacity==0){
                        plate.Background=BrushOf("#EDF5F6F8");surfaces.Opacity=1;
                    }
                });
            };
        }
    }
}
