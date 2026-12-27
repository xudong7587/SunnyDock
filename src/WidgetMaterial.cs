using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Effects;

public partial class Looks {
    public bool manualWidgetGlass;
    public Finish widgetGlass;
    public int quotaStyle; // 0 glass, 1 silver, 2 graphite

    internal static Finish WidgetPreset(){
        return new Finish{opacity=18,frost=0,highlight=33,shadow=12,refraction=10,radius=15};
    }

    internal static Finish WidgetFinish {
        get {
            if(data.manualWidgetGlass&&data.widgetGlass!=null)return data.widgetGlass;
            var f=Now;
            return new Finish{opacity=Math.Min(100,f.opacity+10),frost=f.frost,highlight=f.highlight,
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
    internal void Apply(GlassPlate dock,IEnumerable<GlassPlate> buttons,double scale){
        var f=Looks.WidgetFinish;
        var basis=Looks.Now;
        int mode=Looks.data.mode;
        double overlay=Glass.WidgetFilm(basis,f,mode);
        bool custom=Looks.data.manualWidgetGlass;
        Brush rim=custom?Glass.Rim(f):dock.BorderBrush;
        var shadow=custom?Shadow(f):dock.Effect;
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
        foreach(var button in buttons){
            button.Background=coating??(Brush)Brushes.Transparent;
            button.BorderBrush=rim;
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
