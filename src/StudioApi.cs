using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Collections;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Item=LocalStudio.Item;
using Map=System.Collections.Generic.Dictionary<string,object>;

public class StudioResponse {
    public int Status=200;public string Mime;public byte[] Body;
}

// Only IDs and pixels cross the local WebView boundary. Settings, paths and
// service authentication remain under the native app's control.
public static class StudioApi {
    static JavaScriptSerializer Json {get{return new JavaScriptSerializer{MaxJsonLength=33554432,RecursionLimit=40};}}
    static readonly Encoding utf=new UTF8Encoding(false,true);
    static readonly string root=Path.Combine(Shell.Dir,"workshop");
    static readonly Dictionary<string,Item> byId=new Dictionary<string,Item>();
    static readonly Dictionary<string,string> byKey=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,string> originals=new Dictionary<string,string>();
    static readonly Dictionary<string,string> images=new Dictionary<string,string>();
    static readonly Dictionary<string,string[]> sheets=new Dictionary<string,string[]>();
    static readonly Dictionary<string,DockTheme> library=new Dictionary<string,DockTheme>();
    static Dictionary<string,LocalStudio.TrayOwner> trayOwners=new Dictionary<string,LocalStudio.TrayOwner>();
    static CancellationTokenSource stop=new CancellationTokenSource();
    static string generation=Guid.NewGuid().ToString("N");
    static string Hash(string s){
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(utf.GetBytes(s))).Replace("-","").ToLowerInvariant();
    }
    static long Id(string key){return Convert.ToInt64(Hash(key).Substring(0,12),16)+1;}
    static string Asset(string name){
        if(String.IsNullOrEmpty(name))return null;
        if(!Regex.IsMatch(name,@"\A[a-zA-Z0-9_-]{1,96}\.png\z"))return null;
        string hash=Hash(name);images[hash]=name;return hash;
    }
    static string SaveAsset(string id){
        string file,key;
        if(images.TryGetValue(id,out file))return file;
        if(!originals.TryGetValue(id,out key))throw new InvalidOperationException("图标已变化，请重新载入。");
        return images[id]=LocalStudio.Store(LocalStudio.Original(byId[key]));
    }
    static BitmapSource Bitmap(string id){
        string key;
        if(originals.TryGetValue(id,out key))return LocalStudio.Original(byId[key]);
        return LocalStudio.LoadAsset(SaveAsset(id));
    }
    static string Sheet(string[] options){
        if(options==null||options.Length!=3||options.Any(String.IsNullOrEmpty))return null;
        string id=Hash(String.Join(",",options));sheets[id]=options;return id;
    }
    static byte[] Png(BitmapSource source){
        using(var f=new MemoryStream()){
            var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(source));e.Save(f);return f.ToArray();
        }
    }
    static byte[] Preview(string file){
        var a=sheets[file];var image=new DrawingVisual();
        using(var dc=image.RenderOpen())for(int i=0;i<3;i++){
            string s;var src=images.TryGetValue(a[i],out s)?LocalStudio.Thumb(s):Bitmap(a[i]);
            if(src!=null)dc.DrawImage(src,new Rect(i*162,0,162,162));
        }
        var bmp=new RenderTargetBitmap(486,162,96,96,PixelFormats.Pbgra32);bmp.Render(image);bmp.Freeze();return Png(bmp);
    }
    static string GetFile(string id){
        string key;
        return !String.IsNullOrEmpty(id)&&byKey.TryGetValue(LocalStudio.Canonical(id),out key)?key:null;
    }
    static long? OwnerId(LocalStudio.TrayOwner owner){
        return owner==null||owner.AppId==null?(long?)null:Id(owner.AppId);
    }
    static object Project(DockTheme theme,bool register){
        long id=Id(theme.Name??"");if(register)library[id.ToString()]=theme;
        var icons=new Map();var details=new Map();
        foreach(var d in LocalStudio.Matching(theme,true)){
            var key=GetFile(d.Key);if(key==null||details.ContainsKey(key))continue;
            string hash=Asset(d.Asset);if(hash!=null)icons[key]=hash;
            string[] opts=(d.Options??new string[0]).Select(Asset).ToArray();
            details[key]=new{description=d.Description??"",file=Sheet(opts),options=opts};
        }
        // The installed-app projection omits artwork from other machines.
        // Keep those images selectable without adding bogus application IDs.
        var artwork=register?theme.Icons.Where(d=>d!=null&&LocalStudio.Editable(d.Key)&&!Widgets.IsDynamic(d.Key))
            .Select(d=>new{name=d.Title??d.Key,asset=Asset(d.Asset),
                options=(d.Options??new string[0]).Select(Asset).ToArray()}).ToArray():null;
        var trayMatches=new Map();
        if(register&&trayOwners.Count>0){
            var software=LocalStudio.SoftwareDesigns(theme);
            foreach(var pair in trayOwners){
                string key;
                if(!byKey.TryGetValue(pair.Key,out key))continue;
                var owner=pair.Value;
                var design=owner.Design(software);
                if(design==null)continue;
                string asset=Asset(design.Asset);
                if(asset!=null)trayMatches[key]=new{asset,name=owner.Name,sourceId=OwnerId(owner),status=owner.Status};
            }
        }
        return new{id,name=theme.Name??"",style=theme.Style??"",basePrompt=theme.LayoutPrompt??"",derivedStyle=theme.Style==LocalStudio.StarterStyle,
            icons,details,artwork,trayMatches,setLayout=1,version=Hash(Json.Serialize(theme))};
    }
    static string SettingsFile {get{return Path.Combine(root,"editor.json");}}
    static async Task<object> Snapshot(){
        StartCatalog.Snapshot();
        if(!Shell.StudioTesting)SunnyStart.Preload();
        for(int i=0;i<100&&(!StartCatalog.Ready||SunnyStart.LoadingPrograms);i++)await Task.Delay(65);
        var apps=LocalStudio.Inventory();
        trayOwners=LocalStudio.TrayOwners();
        byId.Clear();byKey.Clear();originals.Clear();library.Clear();
        var rows=new List<object>();
        foreach(var app in apps){
            long id=Id(app.Id);string key=id.ToString();string original=Hash("original:"+app.Id);
            byId[key]=app;byKey[app.Id]=key;originals[original]=key;
            string assigned=LocalStudio.AssetFor(app.Id);
            string custom=Asset(assigned);
            var aliases=(app.Names??new string[0]).Where(n=>!String.Equals(n,app.Name,StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            LocalStudio.TrayOwner owner;trayOwners.TryGetValue(app.Id,out owner);
            rows.Add(new{id,title=app.Name,kind=app.Kind,image=original,master=custom,applied=custom,aliases,
                ownerId=OwnerId(owner),status=owner!=null&&owner.Status});
        }
        var themes=LocalStudio.Themes().Select(t=>Project(t,true)).ToList();
        var draft=Project(LocalStudio.Draft(),false);
        object state=null;
        if(File.Exists(SettingsFile))try{state=Json.DeserializeObject(File.ReadAllText(SettingsFile,utf));}catch{Shell.Log("Studio: editor preference read failed");}
        // A candidate or a picked library image can outlive a WebView session.
        var imageDir=Path.Combine(Shell.Dir,"icons");
        if(Directory.Exists(imageDir))foreach(var file in Directory.EnumerateFiles(imageDir,"*.png"))Asset(Path.GetFileName(file));
        object entries;
        if(state is Map&&((Map)state).TryGetValue("sheetMap",out entries)&&entries is Map)
            foreach(var p in (Map)entries){
                var options=p.Value as object[];
                if(options!=null&&options.Length==3&&options.All(x=>x is string&&images.ContainsKey((string)x)))
                    Sheet(options.Cast<string>().ToArray());
            }
        return new{items=rows,themes,draft,state,generation,workers=LocalGenerator.MaxConcurrent};
    }
    static string Txt(Map d,string k,string fallback=""){
        object v;return d.TryGetValue(k,out v)&&v!=null?Convert.ToString(v,System.Globalization.CultureInfo.InvariantCulture):fallback;
    }
    static void WriteState(byte[] bytes){
        Directory.CreateDirectory(root);
        string t=SettingsFile+".tmp";File.WriteAllBytes(t,bytes);
        if(File.Exists(SettingsFile))File.Replace(t,SettingsFile,null);else File.Move(t,SettingsFile);
    }
    static object SaveTheme(Map d){
        string name=Txt(d,"name").Trim(),old=Txt(d,"original");
        if(name.Length==0||name.Length>80)throw new InvalidOperationException("请填写主题名称，最多 80 字。");
        DockTheme previous;library.TryGetValue(old,out previous);
        var next=new DockTheme{Name=name,Style=Txt(d,"style"),LayoutPrompt=Txt(d,"basePrompt").Trim()};
        if(next.LayoutPrompt.Length>2000)throw new InvalidOperationException("构图提示词最多 2000 字。");
        object flag;
        bool append=d.TryGetValue("appendOnly",out flag)&&Object.Equals(flag,true);
        HashSet<string> covered=null;
        if(append){
            // A projected theme omits offline items and can expand one portable
            // key into several visible IDs. Keep the original series intact.
            var current=LocalStudio.Themes().FirstOrDefault(t=>t.Name==name);
            if(previous==null||previous.Name!=name||current==null||(current.Style??"")!=next.Style||
               Hash(Json.Serialize(current))!=Txt(d,"version"))
                throw new InvalidOperationException("主题已变化，请重新打开补图清单。");
            previous=current;
            next.Style=current.Style;
            next.LayoutPrompt=current.LayoutPrompt;
            covered=new HashSet<string>(LocalStudio.Matching(current,true)
                .Where(i=>!String.IsNullOrEmpty(i.Asset)).Select(i=>GetFile(i.Key)));
        }
        foreach(var pair in (Map)d["rows"]){
            Item target;var row=pair.Value as Map;
            if(!byId.TryGetValue(pair.Key,out target)||row==null||String.IsNullOrEmpty(Txt(row,"image")))continue;
            if(append&&(covered.Contains(pair.Key)||Widgets.IsDynamic(target.Id)))continue;
            string[] opts; sheets.TryGetValue(Txt(row,"file"),out opts);
            next.Icons.Add(new DockDesign{Key=target.Id,Title=target.Name,Asset=SaveAsset(Txt(row,"image")),
                Description=Txt(row,"description"),Options=opts==null?new string[0]:opts.Select(SaveAsset).ToArray()});
        }
        if(next.Icons.Count==0)throw new InvalidOperationException("没有可保存的图标。");
        if(append){
            var added=new HashSet<string>(next.Icons.Select(i=>i.Key),StringComparer.OrdinalIgnoreCase);
            next.Icons.InsertRange(0,previous.Icons.Where(i=>i!=null&&!added.Contains(i.Key)));
        }else if(previous!=null)next.Icons.AddRange(previous.Icons.Where(i=>GetFile(i.Key)==null));
        LocalStudio.SaveSeries(next);
        if(previous!=null&&previous.Name!=name){LocalStudio.Archive(previous);library.Remove(old);}
        return Project(next,true);
    }
    static object Stage(string url){
        const string prefix="data:image/png;base64,";
        if(!url.StartsWith(prefix,StringComparison.Ordinal)||url.Length>12000000)throw new InvalidOperationException("请使用有效的 PNG 图标。");
        byte[] data=Convert.FromBase64String(url.Substring(prefix.Length));
        using(var input=new MemoryStream(data)){
            var dec=new PngBitmapDecoder(input,BitmapCreateOptions.IgnoreColorProfile|BitmapCreateOptions.DelayCreation,BitmapCacheOption.OnDemand);
            var f=dec.Frames[0];if(f.PixelWidth>2048||f.PixelHeight>2048)throw new InvalidOperationException("图标尺寸过大。");
            var src=new FormatConvertedBitmap(f,PixelFormats.Pbgra32,null,0);
            return new{image=Asset(LocalStudio.Store(src))};
        }
    }
    static async Task<object> Action(string route,Map d,byte[] bytes){
        switch(route){
            case "snapshot":return await Snapshot();
            case "installedTheme":return Project(LocalStudio.InstalledTheme(Txt(d,"id")),true);
            case "focus":return new{id=GetFile(Txt(d,"key"))};
            case "state":WriteState(bytes);return new{};
            case "stage":return Stage(Txt(d,"png"));
            case "export":{
                var image=Bitmap(Txt(d,"image"));
                var dialog=new Microsoft.Win32.SaveFileDialog{FileName="SunnyDock.png",Filter="PNG 图像|*.png",DefaultExt=".png",OverwritePrompt=true};
                await System.Windows.Threading.Dispatcher.Yield();
                if(dialog.ShowDialog()==true)File.WriteAllBytes(dialog.FileName,Png(image));
                return new{};
            }
            case "save":return SaveTheme(d);
            case "bindStyle":{
                DockTheme previous;
                string style=Txt(d,"style").Trim();
                if(style.Length==0||style.Length>2000)throw new InvalidOperationException("请填写 1 至 2000 字的提示词。");
                if(!library.TryGetValue(Txt(d,"theme"),out previous))throw new InvalidOperationException("请重新打开目标主题。");
                var current=LocalStudio.Themes().FirstOrDefault(t=>t.Name==previous.Name);
                if(current==null||Hash(Json.Serialize(current))!=Txt(d,"version"))
                    throw new InvalidOperationException("主题已变化，请重新打开补图清单。");
                current.Style=style;
                LocalStudio.SaveSeries(current);
                return Project(current,true);
            }
            case "archive":{
                string id=Txt(d,"theme");LocalStudio.Archive(library[id]);library.Remove(id);return new{};
            }
            case "applyTheme":{
                var t=library[Txt(d,"theme")];
                var next=new DockTheme();
                next.Icons=t.Icons.Where(x=>GetFile(x.Key)!=null&&!String.IsNullOrEmpty(x.Asset)).GroupBy(x=>LocalStudio.Canonical(x.Key))
                  .Select(g=>g.FirstOrDefault(x=>x.Key==g.Key)??g.First()).ToList();
                return new{count=LocalStudio.Apply(next)};
            }
            case "apply":{
                string key=byId[Txt(d,"id")].Id,img=Txt(d,"image");
                LocalStudio.Assign(key,img==""?null:SaveAsset(img));return new{image=img};
            }
            case "stop":{
                var old=stop;stop=new CancellationTokenSource();generation=Guid.NewGuid().ToString("N");
                old.Cancel();old.Dispose();return new{generationId=generation};
            }
            case "make":{
                Item target;
                if(!byId.TryGetValue(Txt(d,"id"),out target)||Widgets.IsDynamic(target.Id))
                    throw new InvalidOperationException("当前项目不在可生成的图标列表中，请重新选择。");
                if(Shell.StudioTesting)throw new InvalidOperationException("离线测试禁止调用生成服务。");
                if(Txt(d,"generation",generation)!=generation)throw new InvalidOperationException("生成已停止。");
                var mode=Txt(d,"mode");var asset=Txt(d,"asset");var cancel=stop.Token;
                var reference=asset.Length==0||mode=="palette"||mode=="off"?null:Bitmap(asset);
                var output=await LocalGenerator.GenerateAsync(Txt(d,"title"),Txt(d,"style"),Txt(d,"description"),
                    reference,cancel,Txt(d,"base"),Txt(d,"direction"));
                var keys=await Task.Run(()=>output.Select(LocalStudio.Store).ToArray());
                cancel.ThrowIfCancellationRequested();var options=keys.Select(Asset).ToArray();return new{options,file=Sheet(options)};
            }
            default:throw new InvalidOperationException("当前操作不可用。");
        }
    }

    static StudioResponse Response(object result,int status=200){
        return new StudioResponse{Status=status,Mime="application/json; charset=utf-8",Body=utf.GetBytes(Json.Serialize(result))};
    }
    static StudioResponse Picture(byte[] bytes){return new StudioResponse{Body=bytes,Mime="image/png"};}
    public static async Task<StudioResponse> Handle(string method,string address,byte[] body){
        string path=address.Split('?')[0];
        try{
            if(method=="GET"){
                if(path=="/")path="/studio.html";
                if(path=="/favicon.ico"||path=="/studio-icon.svg")path="/app.png";
                if(path=="/app.png")return Picture(Png(LocalStudio.Original(new Item{Id="sunnydock",Source=Settings.Logo})));
                if(path.StartsWith("/dock-asset/")){
                    string id=path.Substring(12);string file;
                    if(images.TryGetValue(id,out file)){
                        string full=Path.Combine(Shell.Dir,"icons",file);
                        if(File.Exists(full))return Picture(await Task.Run(()=>File.ReadAllBytes(full)));
                    }
                    var src=Bitmap(id);if(src.IsFrozen)return Picture(await Task.Run(()=>Png(src)));
                    return Picture(Png(src));
                }
                if(path.StartsWith("/dock-draft/"))return Picture(Preview(path.Substring(12)));
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("page"+path)){
                    if(stream==null)return Response(new{error="资源不存在"},404);
                    string mime="text/plain";
                    switch(Path.GetExtension(path)){
                        case ".html":mime="text/html";break;
                        case ".js":mime="text/javascript";break;
                        case ".json":mime="application/json";break;
                        case ".css":mime="text/css";break;
                        case ".svg":mime="image/svg+xml";break;
                    }
                    using(var mem=new MemoryStream()){stream.CopyTo(mem);return new StudioResponse{Body=mem.ToArray(),Mime=mime+"; charset=utf-8"};}
                }
            }
            if(method!="POST"||!path.StartsWith("/native/"))return Response(new{error="无此操作"},404);
            var request=Json.Deserialize<Map>(utf.GetString(body));
            return Response(await Action(path.Substring(8),request,body));
        }catch(OperationCanceledException){return Response(new{error="生成已停止"},409);}
        catch(Exception e){
            Shell.Log("Studio "+method+" "+Path.GetFileName(path).Substring(0,Math.Min(20,Path.GetFileName(path).Length))+" "+e.GetType().Name);
            return Response(new{error=e is InvalidOperationException?e.Message:"本机图标或主题读取失败，请刷新后重试。"},400);
        }
    }
}

