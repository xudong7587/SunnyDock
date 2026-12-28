using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public partial class Looks {
    // A missing preference preserves the 1.0 layout, even when a tray app
    // first appears after startup. Keep display and artwork independent.
    public List<string> hiddenWidgets=new List<string>();
    public bool codexBound;
}

// Every monitor (and the settings preview) has its own background.
// One mutable brush keeps the monochrome artwork in sync with the divider.
internal sealed class WidgetInk {
    internal readonly SolidColorBrush Brush=new SolidColorBrush(Colors.Black);
    readonly GlassPlate plate;
    internal Border Divider;
    internal QuotaFace Quota;
    bool? white;
    internal WidgetInk(GlassPlate surface){
        plate=surface;
        plate.MaterialChanged+=Refresh;
        plate.Loaded+=delegate{Refresh();};
    }
    internal void Refresh(){
        if(Divider==null)return;
        bool light=Looks.data.whiteDivider??plate.PreferWhiteInk(Divider,white);
        if(white!=light){
            white=light;
            Brush.Color=light?Colors.White:Colors.Black;
        }
        if(Quota!=null)Quota.LightInk=light;
    }
    internal Border MakeDivider(double scale){
        return Divider=new Border{Width=.7*scale,Height=32*scale,CornerRadius=new CornerRadius(.35*scale),
            Background=Brush,Opacity=.72,IsHitTestVisible=false};
    }
}

internal static class Widgets {
    internal const string Reporter="tray:cwusagereporter";
    internal static bool IsDynamic(string key){return key=="cw"||key=="clock"||key=="date";}
    internal static bool IsWallpaper(string key){
        string id=TrayItem.GroupKey(key);
        return String.Equals(id,"tray:wallpaper32",StringComparison.OrdinalIgnoreCase)||
            String.Equals(id,"tray:wallpaper64",StringComparison.OrdinalIgnoreCase)||
            String.Equals(id,"tray:wallpaper engine",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool IsButton(string key){
        return key=="up"||key=="control"||IsDynamic(key)||
            (key!=null&&key.StartsWith("tray:",StringComparison.OrdinalIgnoreCase)&&!IsWallpaper(key));
    }
    // Explorer can promote a software icon to its taskbar. Keep that action
    // in our popup with its actual owner, identity and Explorer location.
    internal static List<TrayItem> OverflowItems(){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return DockTray.Hidden.Concat(Shell.tray.Where(t=>IsWallpaper(t.Key)||!Enabled(t.Key)||
                (TrayPin.Pinned(t.PinKey)&&!Enabled(t.PinKey))))
            .Where(t=>TrayPin.Valid(t.Key)&&!TrayPin.OnDock(t)&&seen.Add(t.PinKey)).ToList();
    }
    internal static string Name(string key){
        switch(key){
            case "up":return "隐藏图标";
            case "control":return "控制中心";
            case "cw":return "Codex 用量";
            case "date":return "日历";
            case "clock":return "时钟";
        }
        var item=TrayPin.Resolve(key);
        return item!=null&&!String.IsNullOrEmpty(item.Name)?item.Name:key;
    }
    internal static IEnumerable<string> Keys(){return Keys(false);}
    static IEnumerable<string> Keys(bool dock){
        var ids=new List<string>{"up"};
        foreach(var item in Shell.tray){
            string id=item.Key;
            if(TrayPin.Pinned(item.PinKey))continue;
            if(!String.IsNullOrEmpty(id)&&!IsWallpaper(id)&&!LocalStudio.Reporter(id)&&!LocalStudio.Reporter(item.Name)&&!ids.Contains(id))ids.Add(id);
        }
        foreach(string id in Looks.data.pinnedTray){
            var item=TrayPin.Resolve(id);
            if(item==null)continue;
            // Software explicitly dragged onto the Dock remains software.
            if(dock||(!IsWallpaper(id)&&!LocalStudio.Reporter(id)&&!LocalStudio.Reporter(item.Name)))ids.Add(id);
        }
        ids.AddRange(new[]{"cw","control","clock","date"});
        return Looks.data.rightOrder.Where(ids.Contains).Concat(ids).Distinct();
    }
    internal static bool Enabled(string key){
        return Looks.data.hiddenWidgets==null||!Looks.data.hiddenWidgets.Contains(key);
    }
    internal static IEnumerable<string> Visible(){return Keys(true).Where(Enabled);}
    internal static void Enable(string key,bool value){
        var hidden=Looks.data.hiddenWidgets??(Looks.data.hiddenWidgets=new List<string>());
        if(value)hidden.RemoveAll(x=>x==key);
        else if(!hidden.Contains(key))hidden.Add(key);
        if(key=="cw"&&!value)QuotaFace.Pause();
        Looks.Update();
    }
    internal static bool Follow(string key){
        if(key=="cw")return false;
        // Obsolete widget preferences must not hide software tray artwork.
        if(IsWallpaper(key))return true;
        bool follow;
        if(Looks.data.widgetThemes.TryGetValue(key,out follow))return follow;
        if(key.StartsWith("tray:",StringComparison.OrdinalIgnoreCase))
            return !Looks.data.widgetThemes.TryGetValue(TrayItem.GroupKey(key),out follow)||follow;
        // Use the native symbols instead of the bundled arrows. Keep any
        // manually assigned replacements from older versions.
        string file=LocalStudio.AssetFor(key);
        return !IsDynamic(key)&&!String.IsNullOrEmpty(file)&&!file.StartsWith("sunny-",StringComparison.OrdinalIgnoreCase);
    }
    internal static BitmapSource Theme(string key){
        if(!Follow(key))return null;
        var exact=IconStore.Get(key);
        if(exact!=null||!key.StartsWith("tray:",StringComparison.OrdinalIgnoreCase))return exact;
        var entry=TrayPin.Resolve(key);
        if(entry==null)return null;
        // Read-only fallback. Individual tray actions keep their own identity,
        // and a per-action assignment always overrides the app's normal art.
        if(entry.BaseKey!=key){
            var shared=IconStore.Get(entry.BaseKey);
            if(shared!=null)return shared;
        }
        return entry.DistinctStatus||String.IsNullOrEmpty(entry.Executable)?null:IconStore.Get(entry.Executable);
    }
    internal static FrameworkElement Create(string key,double size,WidgetInk ink,bool forceDefault=false){
        var custom=forceDefault||key=="cw"?null:Theme(key);
        if(custom!=null)return AppArtwork.WidgetTheme(custom,size);
        FrameworkElement glyph;
        if(key=="clock"||key=="date")
            return new MacClock(key=="date",key=="date"?Looks.data.date:Looks.data.clock){Width=size,Height=size};
        if(key=="cw"){
            if(!forceDefault&&Looks.data.quotaStyle!=0)return QuotaStyle.Fixed(Looks.data.quotaStyle,size,false);
            glyph=ink.Quota=new QuotaFace(forceDefault){Width=size*.9,Height=size*.9};
        }
        else if(key=="up"||key=="control")glyph=AppArtwork.WidgetGlyph(key,size*.65,ink.Brush);
        else{
            var item=TrayPin.Resolve(key);
            if(item!=null&&item.Icon!=null){
                if(IsWallpaper(key)&&Looks.data.frames&&item.Icon is BitmapSource)
                    return AppArtwork.NativeTile(item.PopupImage??(BitmapSource)item.Icon,size);
                glyph=AppArtwork.TrayGlyph(item.PopupImage??item.Icon,size,IsWallpaper(key)?null:ink.Brush);
            }
            else{
                string label=Name(key);
                glyph=new TextBlock{Text=label.Substring(0,Math.Min(label.Length,2)),FontSize=size*.4,
                    Foreground=ink.Brush,FontWeight=FontWeights.SemiBold};
            }
        }
        glyph.HorizontalAlignment=HorizontalAlignment.Center;
        glyph.VerticalAlignment=VerticalAlignment.Center;
        return new GlassPlate(.2625*size,false){Width=size,Height=size,Child=glyph,
            Recessed=key=="up"||key=="control"};
    }
}
