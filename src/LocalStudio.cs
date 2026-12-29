using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public class DockDesign {
    public string Key,Title,Asset,Description;
    public string[] Options=new string[0];
}
public class DockTheme {
    public string Name,Style,LayoutPrompt;
    public List<DockDesign> Icons=new List<DockDesign>();
}

public static partial class LocalStudio {
    static readonly string Root=Path.Combine(Shell.Dir,"workshop"),Files=Path.Combine(Shell.Dir,"icons");
    static readonly string Series=Path.Combine(Root,"themes"), Session=Path.Combine(Root,"draft.json");
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    static readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16777216};
    static readonly Dictionary<string,BitmapSource> preview=new Dictionary<string,BitmapSource>();
    static StudioBrowser window;
    static bool attempted;
    public static IntPtr Handle {get{return window!=null&&window.IsVisible?new WindowInteropHelper(window).Handle:IntPtr.Zero;}}
    public static void Show(string key){
        if(Shell.NativeMode)NativeTools.PrepareLibrary();
        if(window==null){
            var w=new StudioBrowser(key);
            window=w;w.Closed+=delegate{window=null;Shell.Later(1,Shell.Refresh);};
            w.Show();Shell.Later(1,Shell.Refresh);
        }else window.FocusTarget(key);
        window.WindowState=WindowState.Normal;
        window.Activate();
    }
    static string Hash(byte[] bytes)
    {
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    }
    static string Hash(string text) { return Hash(Utf8.GetBytes(text)); }
    internal static void Write(string path,byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllBytes(tmp,bytes);
            if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    public class Item
    {
        internal string Id,Key,Name,Kind;
        public string[] Aliases,Names;
        internal ImageSource Source;
    }
    internal static bool Reporter(string text)
    {
        return !String.IsNullOrEmpty(text) && (text.IndexOf("cwusagereporter",StringComparison.OrdinalIgnoreCase)>=0
            || text.IndexOf("CW Usage Reporter",StringComparison.OrdinalIgnoreCase)>=0
            || text.IndexOf("CW · 5小时",StringComparison.OrdinalIgnoreCase)>=0
            || text.IndexOf("CW Token",StringComparison.OrdinalIgnoreCase)>=0
            || text.Equals("CW",StringComparison.OrdinalIgnoreCase));
    }
    internal static bool Editable(string k){
        return !String.IsNullOrWhiteSpace(k)&&!String.Equals(k,"cw",StringComparison.OrdinalIgnoreCase)&&
            !(k.StartsWith("tray:",StringComparison.OrdinalIgnoreCase)&&Reporter(k));
    }
    static string AssetPath(string name){
        if(String.IsNullOrEmpty(name)||!Regex.IsMatch(name,@"\A[a-zA-Z0-9_-]{1,96}\.png\z"))throw new IOException("图标名称无效。");
        return Path.Combine(Files,name);
    }
    public static BitmapSource LoadAsset(string asset){return IconStore.Decode(AssetPath(asset));}
    public static BitmapSource Thumb(string asset){
        if(String.IsNullOrEmpty(asset))return null;
        BitmapSource image;
        if(preview.TryGetValue(asset,out image))return image;
        try{
            using(var f=File.OpenRead(AssetPath(asset))){
                var b=new BitmapImage();b.BeginInit();b.StreamSource=f;b.DecodePixelWidth=196;
                b.CacheOption=BitmapCacheOption.OnLoad;b.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
                b.EndInit();b.Freeze();image=b;
            }
            if(preview.Count>110)preview.Clear();
            return preview[asset]=image;
        }catch{return null;}
    }
    public static string Store(BitmapSource src){
        using(var stream=new MemoryStream()){
            var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(src));e.Save(stream);
            var bytes=stream.ToArray();string key="local-"+Hash(bytes)+".png";
              string path=AssetPath(key);
              if(!File.Exists(path)){
                  try{Write(path,bytes);}
                  catch(IOException){
                      // Another worker can finish the same content-addressed PNG first.
                      if(!File.Exists(path)||Hash(File.ReadAllBytes(path))!=Hash(bytes))throw;
                  }
              }
            return key;
        }
    }
    public static BitmapSource Original(Item item){
        if(item.Source is BitmapSource)return (BitmapSource)item.Source;
        FrameworkElement view;
        if(item.Id=="clock"||item.Id=="date")view=new MacClock(item.Id=="date"){Width=256,Height=256};
        else view=AppArtwork.Create(item.Id,item.Source,256,false,false);
        view.Measure(new Size(256,256));view.Arrange(new Rect(0,0,256,256));view.UpdateLayout();
        var b=new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);
        b.Render(view);b.Freeze();return b;
    }
    sealed class AppOrder {
        public List<string> order {get;set;}
        public List<string> rightOrder {get;set;}
        public List<string> hiddenWidgets {get;set;}
        public List<string> pinnedTray {get;set;}
    }
    static AppOrder loadedTray;
    internal static void TrackTray(Looks data){
        loadedTray=new AppOrder{rightOrder=data.rightOrder.ToList(),pinnedTray=data.pinnedTray.ToList(),
            hiddenWidgets=(data.hiddenWidgets??new List<string>()).ToList()};
    }
    internal static void SaveProfile(){
        string path=Path.Combine(Shell.Dir,"glass.json");
        // The native Dock owns app order. An editor can stay open across one
        // or more drags, so never write back its startup copy of that field.
        if(Shell.NativeMode&&File.Exists(path)){
            var disk=json.Deserialize<AppOrder>(File.ReadAllText(path,Utf8));
            var d=Looks.data;
            if(disk!=null&&disk.order!=null)d.order=disk.order;
            // The popup host can move tray items while Settings or Studio
            // remains open. Apply only this editor's own visibility changes.
            if(disk!=null&&loadedTray!=null){
                if(disk.rightOrder!=null&&d.rightOrder.SequenceEqual(loadedTray.rightOrder))d.rightOrder=disk.rightOrder;
                if(disk.pinnedTray!=null&&d.pinnedTray.SequenceEqual(loadedTray.pinnedTray))d.pinnedTray=disk.pinnedTray;
                var hidden=d.hiddenWidgets??new List<string>();
                if(disk.hiddenWidgets!=null)d.hiddenWidgets=disk.hiddenWidgets.Except(loadedTray.hiddenWidgets.Except(hidden))
                    .Union(hidden.Except(loadedTray.hiddenWidgets)).ToList();
            }
        }
        Write(path,Utf8.GetBytes(json.Serialize(Looks.data)));
        if(Shell.NativeMode)TrackTray(Looks.data);
    }
    static void Commit(Dictionary<string,string> next){
        var old=Looks.data.art;
        Looks.data.art=next;
        try{SaveProfile();}
        catch{Looks.data.art=old;throw;}
        Looks.revision++;
        foreach(var view in Shell.views)view.Populate();
    }
    public static void Assign(string key,string asset){
        if(!Editable(key))return;
        var next=new Dictionary<string,string>(Looks.data.art);
        if(asset!=null&&Thumb(asset)==null)throw new IOException("找不到这枚图标，请重新选择。");
        SetGroup(next,key,asset);
        // A direct assignment is an explicit choice, unlike applying a whole
        // series, which must respect each widget's default/theme switch.
        if(!Widgets.IsButton(key)){Commit(next);return;}
        bool old;
        bool had=Looks.data.widgetThemes.TryGetValue(key,out old);
        Looks.data.widgetThemes[key]=asset!=null;
        try{Commit(next);}catch{
            if(had)Looks.data.widgetThemes[key]=old;else Looks.data.widgetThemes.Remove(key);
            throw;
        }
    }
    public static int Apply(DockTheme theme){
        var next=new Dictionary<string,string>(Looks.data.art);
        int count=0;
        foreach(var icon in Matching(theme)){
            if(!Editable(icon.Key)||String.IsNullOrEmpty(icon.Asset))continue;
            if(!File.Exists(AssetPath(icon.Asset)))throw new IOException("缺少图标文件，本次未更换主题。");
            SetGroup(next,icon.Key,icon.Asset);count++;
        }
        if(count>0)Commit(next);return count;
    }
    public static void Reset(){
        Commit(new Dictionary<string,string>());
    }
    static DockTheme Read(string path){return json.Deserialize<DockTheme>(File.ReadAllText(path,Utf8));}
    public static List<DockTheme> Themes(){
        var result=new List<DockTheme>();
        if(Directory.Exists(Series))foreach(var file in Directory.GetFiles(Series,"*.json").OrderByDescending(File.GetLastWriteTimeUtc)){
            try{var t=Read(file);if(t!=null&&t.Icons!=null)result.Add(t);}catch{Shell.Log("LocalStudio: unreadable series");}
        }
        return result;
    }
    public static DockTheme Draft(){
        if(File.Exists(Session))try{return Read(Session);}catch{Shell.Log("LocalStudio: unreadable draft");}
        return Themes().FirstOrDefault()??new DockTheme{Name="我的主题"};
    }
    static string SeriesPath(string name){
        if(String.IsNullOrWhiteSpace(name))throw new IOException("请先填写主题名。");
        return Path.Combine(Series,Hash(name.Trim())+".json");
    }
    public static void SaveSeries(DockTheme theme){
        string file=SeriesPath(theme.Name);
        Write(file,Utf8.GetBytes(json.Serialize(theme)));
    }
    // The bundled set predated prompt storage. This describes its artwork,
    // not the user's last editor preset or a recovered generation record.
    internal const string StarterStyle="正面平视的 macOS Dock 风格应用图标。每格一枚饱满的连续圆角方形底板，边长约为画格的 86%，四角圆润一致。"
        +"底板正面平整，边缘略微隆起，左上方柔光沿上沿形成细而克制的亮边。底板使用柔白或取自主色的浅色渐变，保留细腻的明暗层次。"
        +"完整保留原 Logo 的轮廓、比例、负空间与品牌色。主体居中，宽或高约占底板的 72% 至 80%，像贴在底板上的浅浮雕，边缘轻微倒角，右下方有紧贴轮廓的柔和短阴影。"
        +"工具类应用保留原有物件轮廓，简化为清晰的几何色块。每格仅一个视觉主体，底板外完全透明，不画额外边框、角标、场景或第二层底板。三款保持相同视角、底板比例、光源和主体识别特征，只微调浮雕和表面质感。";
    const string LegacyStarterStyle="圆润的立体应用图标，柔和高光、细腻阴影，保留应用标识与原有配色。";
    // Installation used to load a mapping without a Studio series. Import
    // its portable keys once, independently of the live map and editor draft.
    internal static void EnsureStarterTheme(){
        const string name="马克吐温";
        string marker=Path.Combine(Root,"starter-theme-v2");
        string source=Path.Combine(Files,"index.json");
        if(!File.Exists(source))return;
        string path=SeriesPath(name);
        if(File.Exists(marker)){
            UpgradeStarterTray(source,path);
            return;
        }
        if(File.Exists(Path.Combine(Root,"starter-theme-v1"))){
            // Never resurrect deleted themes or replace a custom prompt.
            if(File.Exists(path)){
                var existing=Read(path);
                if(existing.Name==name&&existing.Style==LegacyStarterStyle){
                    var bundled=json.Deserialize<Dictionary<string,string>>(File.ReadAllText(source,Utf8));
                    int matches=existing.Icons.Where(i=>i!=null&&i.Key!=null&&bundled.ContainsKey(i.Key)&&
                        bundled[i.Key]==i.Asset).Select(i=>i.Asset).Distinct().Take(12).Count();
                    if(matches==12){existing.Style=StarterStyle;SaveSeries(existing);}
                }
            }
        }else if(!File.Exists(path)&&!Themes().Any(t=>t.Name=="马克·吐温"||t.Name=="马克 吐温")){
            var map=json.Deserialize<Dictionary<string,string>>(File.ReadAllText(source,Utf8));
            var theme=new DockTheme{Name=name,Style=StarterStyle};
            foreach(var item in map){
                if(!Editable(item.Key)||Widgets.IsDynamic(item.Key)||!File.Exists(AssetPath(item.Value)))continue;
                theme.Icons.Add(StarterDesign(item.Key,item.Value));
            }
            if(theme.Icons.Count==0)return;
            SaveSeries(theme);
        }
        // Remember an intentional later rename or deletion across upgrades.
        Write(marker,Utf8.GetBytes(name));
        UpgradeStarterTray(source,path);
    }
    static DockDesign StarterDesign(string key,string asset){
        var group=index.Lookup(key);
        string label=group!=null?group.Item.Name:key.StartsWith("file:")?Path.GetFileNameWithoutExtension(key.Substring(5)):key;
        return new DockDesign{Key=key,Title=label,Asset=asset};
    }
    public static void Archive(DockTheme theme){
        string file=SeriesPath(theme.Name);
        if(!File.Exists(file)||!String.Equals(Read(file).Name,theme.Name,StringComparison.Ordinal))
            throw new IOException("主题已变更，请重新打开后再操作。");
        string archive=Path.Combine(Root,"archive");Directory.CreateDirectory(archive);
        File.Move(file,Path.Combine(archive,Guid.NewGuid().ToString("N")+"-"+Path.GetFileName(file)));
    }
    public static void Save(DockTheme theme,bool publish){
        var data=Utf8.GetBytes(json.Serialize(theme));
        if(publish)Write(SeriesPath(theme.Name),data);
        Write(Session,data);
    }
    class LegacyRow {
#pragma warning disable 649
        public string key,style,description,name,png;
        public string[] options;
#pragma warning restore 649
    }
    public static void Initialize(){
        try{Observe();}catch(Exception e){Shell.Log("Catalog "+e.GetType().Name);}
        if(attempted)return;
        if(!Shell.StudioTesting)try{EnsureStarterTheme();}catch(Exception e){Shell.Log("Starter theme: "+e.GetType().Name);}
        string file=Path.Combine(Root,"transfer","bundle.json"),marker=Path.Combine(Root,"transferred");
        if(File.Exists(marker)||!File.Exists(file)){attempted=true;return;}
        if(!StartCatalog.Ready){StartCatalog.Snapshot();return;}
        attempted=true;
        try{
            var list=json.Deserialize<List<LegacyRow>>(File.ReadAllText(file,Utf8));
            var known=Inventory().ToDictionary(i=>i.Key);
            var theme=new DockTheme{Name="macOS · 已选",Style=list[0].style};
            foreach(var item in list){
                Item target;
                if(!known.TryGetValue(item.key,out target))continue;
                if(!File.Exists(AssetPath(item.png))||item.options.Any(a=>!File.Exists(AssetPath(a))))throw new IOException("图标不全");
                theme.Icons.Add(new DockDesign{Key=target.Id,Title=target.Name,Description=item.description,Asset=item.png,Options=item.options});
            }
            if(theme.Icons.Count==0)throw new IOException("找不到已配对的应用。");
            if(Looks.data.art.Count>0){
                var prev=new DockTheme{Name="之前的图标"};
                foreach(var i in known.Values)if(Looks.data.art.ContainsKey(i.Id))
                    prev.Icons.Add(new DockDesign{Key=i.Id,Title=i.Name,Asset=Looks.data.art[i.Id]});
                if(prev.Icons.Count>0)Save(prev,true);
            }
            Save(theme,true);int n=Apply(theme);
            Write(marker,Utf8.GetBytes(n.ToString()));
            Shell.Log("LocalStudio migrated="+n+"/"+list.Count+" candidates="+theme.Icons.Sum(i=>i.Options.Length));
        }catch(Exception e){Shell.Log("LocalStudio migration "+e.GetType().Name);}
    }
}

