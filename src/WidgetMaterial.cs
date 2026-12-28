using System.Linq;
using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Effects;

public partial class Looks {
    public bool manualWidgetGlass;
    public Finish widgetGlass;
    public int quotaStyle; // 0 glass, 1 silver, 2 graphite

    internal static Finish WidgetPreset(){
        return new Finish{opacity=32,frost=0,highlight=33,shadow=12,refraction=10,radius=15};
    }

    internal static Finish WidgetFinish {
        get {
            if(data.manualWidgetGlass&&data.widgetGlass!=null)return data.widgetGlass;
            var f=Now;
            // The editor can use this copy to seed the first manual adjustment.
            return new Finish{opacity=f.opacity,frost=f.frost,highlight=f.highlight,
                shadow=f.shadow,refraction=f.refraction,radius=f.radius};
        }
    }
    internal void InitWidgets(){
        if(quotaStyle<0||quotaStyle>2)quotaStyle=0;
        widgetThemes.Remove("cw");
        InitPinnedTray();
        if(hiddenWidgets!=null)hiddenWidgets.RemoveAll(Widgets.IsWallpaper);
        foreach(string key in widgetThemes.Keys.Where(Widgets.IsWallpaper).ToArray())widgetThemes.Remove(key);
        if(widgetGlass==null){manualWidgetGlass=false;return;}
        var f=widgetGlass;
        f.opacity=Limit(f.opacity);f.frost=Limit(f.frost);f.highlight=Limit(f.highlight);
        f.shadow=Limit(f.shadow);f.refraction=Limit(f.refraction);
        f.radius=Math.Max(6,Math.Min(30,f.radius));
        ClampWidgetForMode();
    }
    internal void ClampWidgetForMode(){
        if(!manualWidgetGlass||widgetGlass==null||mode!=1)return;
        widgetGlass.opacity=Math.Max(45,widgetGlass.opacity);
        widgetGlass.frost=Math.Max(72,widgetGlass.frost);
    }
    static int Limit(int value){return Math.Max(0,Math.Min(100,value));}
}

// The Dock already supplies the moving backdrop. All default buttons share
// the same finish, so even a custom edge needs only one small frozen brush.
internal sealed class WidgetMaterial {
    string previous;
    ImageBrush coating;
    int lightLevel=-1;
    Brush light;
    // Only a manually tuned surface has its own highlight.
    static Brush GlassLight(int highlight){
        if(highlight<=0)return null;
        double k=Math.Sqrt(highlight*.01);
        var fill=new LinearGradientBrush{StartPoint=new System.Windows.Point(.24,0),
            EndPoint=new System.Windows.Point(.76,1)};
        fill.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(k*86),241,248,255),0));
        fill.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(k*19),229,243,255),.15));
        fill.GradientStops.Add(new GradientStop(Color.FromArgb(0,218,233,255),.46));
        fill.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(k*6),23,38,61),.78));
        fill.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(k*33),15,24,43),1));
        fill.Freeze();return fill;
    }
    internal void Apply(GlassPlate dock,IEnumerable<GlassPlate> buttons,double scale){
        var f=Looks.WidgetFinish;
        var basis=Looks.Now;
        int mode=Looks.data.mode;
        bool custom=Looks.data.manualWidgetGlass&&Looks.data.widgetGlass!=null;
        double overlay=custom?Glass.WidgetFilm(basis,f,mode):0;
        if(custom&&lightLevel!=f.highlight){lightLevel=f.highlight;light=GlassLight(lightLevel);}
        var shadow=custom?Shadow(f):null;
        var rim=custom?Brushes.Transparent:dock.BorderBrush;
        bool separate=custom&&(f.frost!=basis.frost||f.refraction!=basis.refraction||f.highlight!=basis.highlight);
        if(!separate){coating=null;previous=null;}
        else{
            string key=String.Join("/",mode,f.frost,f.refraction,f.highlight,f.radius,basis.frost);
            if(previous!=key){
                // Only add diffusion in excess of the underlying finish.
                var layer=new Finish{frost=Math.Max(0,f.frost-basis.frost),
                    refraction=f.refraction,highlight=f.highlight,radius=f.radius};
                // The frosted Dock already supplies its minimum diffusion.
                int layerMode=mode==1?0:mode;
                var lens=new Glass.Optics(layer,layerMode,40,40);
                lens.PrepareDock(layer,layerMode);
                lens.Render(new[]{0x969fa9},1,1);
                coating=lens.Snapshot();previous=key;
            }
        }
        // With a shared surface only the Dock's rim is repeated. A shadow
        // on a transparent plate would also cast the engraved glyph's shape.
        foreach(var button in buttons){
            button.Background=coating??(Brush)Brushes.Transparent;
            button.BorderBrush=rim;
            button.SurfaceLight=custom?light:null;
            button.Radius=f.radius*scale;
            button.Effect=shadow;
            button.FilmOpacity=overlay;
        }
    }
    internal static DropShadowEffect Shadow(Finish f){
        if(f.shadow==0)return null;
        var shadow=Skin.Shadow(.0046*f.shadow,11,2.5);
        shadow.Color=Color.FromRgb(12,12,13);
        shadow.Freeze();return shadow;
    }
}
