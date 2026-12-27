using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

public static partial class LocalStudio {
    sealed class Group {
        internal Item Item;
        internal CatalogArtwork.Sample Shape;
        internal List<string> Keys=new List<string>();
        internal List<string> Names=new List<string>();
        internal List<string> Members=new List<string>();
        internal string Fallback;
        internal int Rank;
    }
    sealed class Index {
        internal readonly List<Group> Groups=new List<Group>();
        internal readonly Dictionary<string,Group> Keys=new Dictionary<string,Group>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string,Group> Games=new Dictionary<string,Group>(StringComparer.OrdinalIgnoreCase);
        internal List<Item> Visible=new List<Item>();
        internal Group Lookup(string key){
            if(String.IsNullOrWhiteSpace(key))return null;
            Group g;if(Keys.TryGetValue(key,out g))return g;
            if(key.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                foreach(var game in Games)if(key.StartsWith(game.Key,StringComparison.OrdinalIgnoreCase))return game.Value;
            return null;
        }
        internal void Alias(Group g,string key){
            if(!String.IsNullOrWhiteSpace(key)&&!Keys.ContainsKey(key)){
                Keys[key]=g;g.Keys.Add(key);
            }
        }
        internal Group Add(string id,string name,string kind,ImageSource src,int rank,bool singleton=false){
            if(!Editable(id))return null;
            var g=Lookup(id);
            if(g==null){
                var sample=singleton?null:CatalogArtwork.Identify(src);
                if(sample!=null)g=Groups.FirstOrDefault(x=>sample.Matches(x.Shape));
                if(g==null){
                    g=new Group{Item=new Item{Id=id,Key=Hash(id),Name=name,Kind=kind,Source=src},
                                Shape=sample,Rank=rank};
                    Groups.Add(g);
                }
            }
            Alias(g,id);
            if(!g.Members.Contains(id))g.Members.Add(id);
            if(!String.IsNullOrWhiteSpace(name)&&!g.Names.Contains(name))g.Names.Add(name);
            g.Rank=Math.Min(g.Rank,rank);
            return g;
        }
        internal void Finish(){
            foreach(var g in Groups.OrderBy(i=>i.Rank)){
                // Bundled themes use portable file: keys. Resolve them to
                // the exact same rows used for installed programs in Studio.
                foreach(string id in g.Keys.ToArray()){
                    string portable=FilenameKey(id);
                    if(portable!=null)Alias(g,portable);
                }
                var i=g.Item;
                i.Aliases=g.Keys.ToArray();i.Names=g.Names.ToArray();
                Visible.Add(i);
            }
        }
    }
    static Index index=new Index();
    // Remember visible portable apps for this session even after they close.
    // Nothing is written to a launch history or sent off this PC.
    static readonly Dictionary<string,DockApp> sessionApps=new Dictionary<string,DockApp>(StringComparer.OrdinalIgnoreCase);
    static string indexStamp;
    public static string Canonical(string key){
        var g=index.Lookup(key);return g!=null?g.Item.Id:key;
    }
    internal static string AssetFor(string key){
        return Resolve(key,Looks.data.art);
    }
    static T Resolve<T>(string key,Dictionary<string,T> map,bool fallback=true) where T:class {
        if(String.IsNullOrWhiteSpace(key))return null;
        T value;
        if(map.TryGetValue(key,out value))return value;
        var g=index.Lookup(key);
        if(g!=null)foreach(string other in g.Keys)if(map.TryGetValue(other,out value))return value;
        if(FileArtwork(key,map,out value))return value;
        if(g!=null)foreach(string other in g.Keys)if(other!=key&&FileArtwork(other,map,out value))return value;
        if(fallback&&g!=null&&g.Fallback!=null)return Resolve(g.Fallback,map,false);
        return null;
    }
    static bool FileArtwork<T>(string key,Dictionary<string,T> map,out T value) where T:class {
        value=null;
        string portable=FilenameKey(key);
        return portable!=null&&map.TryGetValue(portable,out value);
    }
    static string FilenameKey(string key){
        if(!key.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
        int start=key.LastIndexOf('\\')+1;
        if(start==0&&key.IndexOf(':')>=0)return null;
        return "file:"+key.Substring(start).ToLowerInvariant();
    }
    static void SetGroup(Dictionary<string,string> map,string key,string asset){
        var g=index.Lookup(key);
        if(g!=null){
            // Remove legacy per-alias overrides to prevent old art returning
            // on reset; don't write made-up historical lookup keys to disk.
            foreach(var id in g.Keys)map.Remove(id);
            foreach(var id in g.Members)if(asset!=null)map[id]=asset;
        }
        if(asset==null)map.Remove(key);else map[key]=asset;
    }
    static void Observe(bool allowRefresh=false){
        var menu=StartCatalog.Snapshot(allowRefresh);
        // Settings and Studio already share a permanent system entry.
        // Their HWNDs appearing and disappearing do not change the catalog.
        var dockKey=Shell.Exe.ToLowerInvariant();
        var trays=Shell.tray.Concat(DockTray.Hidden).Where(t=>t!=null&&!String.IsNullOrEmpty(t.Key)&&
            t.Key.StartsWith("tray:",StringComparison.OrdinalIgnoreCase)&&!Reporter(t.Key)&&!Reporter(t.Name)).ToList();
        var open=Shell.apps.Where(i=>i!=null&&!String.IsNullOrEmpty(i.Key)&&!String.Equals(i.Key,dockKey,StringComparison.OrdinalIgnoreCase)&&
            (i.Key.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||i.Key.StartsWith(DockApps.Prefix,StringComparison.OrdinalIgnoreCase)||
             i.Pinned&&i.Key.EndsWith(".url",StringComparison.OrdinalIgnoreCase))).ToList();
        string stamp=StartCatalog.Version+"/"+SunnyStart.CatalogRevision+"|"+String.Join("|",open.Select(a=>a.Key+(a.Icon==null?"":"*")))+"#"+
                     String.Join("|",trays.Select(a=>a.Key+(a.Icon==null?"":"*")+a.Overflow));
        if(stamp==indexStamp)return;
        var nextIndex=new Index();
        nextIndex.Add("win","开始菜单","system",null,0,true);
        nextIndex.Add("up","隐藏的图标","system",null,2,true);
        nextIndex.Add("control","控制中心","system",null,2,true);
        // Clock, calendar and quota are data-driven, never generation targets.
        nextIndex.Add(dockKey,"SunnyDock 设置","system",Settings.Logo,2,true);
        // Claim distinct menu identities before indexing executable aliases.
        foreach(var app in SunnyStart.CatalogPrograms.Where(p=>p.EntryKey!=null)){
            var entry=nextIndex.Add(app.EntryKey,app.Name,"app",app.Artwork,6,true);
            if(entry!=null){
                nextIndex.Alias(entry,app.MenuKey);
                entry.Fallback=app.Key;
            }
        }
        foreach(var a in menu){
            var entry=a as StartCatalog.Entry;
            if(entry==null||entry.Icon==null)continue;
            var g=nextIndex.Add(a.Key,a.Name,"app",a.Icon,4+entry.Rank);
            if(g==null)continue;
            foreach(var other in entry.OtherKeys)nextIndex.Alias(g,other);
            foreach(var name in entry.Names)if(!g.Names.Contains(name))g.Names.Add(name);
            if(entry.GameDirectory!=null)nextIndex.Games[entry.GameDirectory]=g;
        }
        // The general installed-software scan intentionally excludes helpers
        // and some links. An entry visible in Start is still a design target.
        foreach(var app in SunnyStart.CatalogPrograms){
            if(app.EntryKey!=null)continue;
            string uri=app.MenuKey;
            var g=nextIndex.Lookup(app.Key)??nextIndex.Lookup(uri);
            if(g==null){
                g=nextIndex.Add(app.Key,app.Name,"app",app.Artwork,7,true);
            }else g.Item.Source=StartCatalog.Prefer(g.Item.Source,app.Artwork);
            if(g==null)continue;
            nextIndex.Alias(g,uri);
            nextIndex.Alias(g,app.Key);
            if(!g.Names.Contains(app.Name))g.Names.Add(app.Name);
        }
        foreach(var a in open){
            if(a.Key.EndsWith(".url",StringComparison.OrdinalIgnoreCase)&&nextIndex.Lookup(a.Key)==null)continue;
            string fallback=a.Key.StartsWith(DockApps.Prefix,StringComparison.OrdinalIgnoreCase)?"应用":Path.GetFileNameWithoutExtension(a.Key);
            string name=StartCatalog.Label(a.Name,fallback);
            if(StartCatalog.Unwanted(name,a.Key)&&nextIndex.Lookup(a.Key)==null)continue;
            var g=nextIndex.Add(a.Key,name,"app",a.Icon,1);
            if(g!=null&&a.Icon!=null&&!sessionApps.ContainsKey(a.Key)&&sessionApps.Count<256)
                sessionApps.Add(a.Key,new DockApp{Key=a.Key,Name=name,Icon=a.Icon});
        }
        foreach(var a in sessionApps.Values)
            if(!open.Any(x=>String.Equals(x.Key,a.Key,StringComparison.OrdinalIgnoreCase)))
                nextIndex.Add(a.Key,a.Name,"app",a.Icon,3);
        foreach(var t in trays){
            string stem=t.Key.Substring(5).Split(':')[0];
            string name=t.Identity.Size==0?stem:StartCatalog.Label(t.Name,stem);
            // Two state indicators can temporarily have the same pixels.
            // Keep assignments independent even when their artwork matches.
            nextIndex.Add(t.Key,name,t.Overflow?"hidden":"tray",t.Icon,3,true);
        }
        nextIndex.Finish();index=nextIndex;indexStamp=stamp;
    }
    public static List<Item> Inventory(){
        Observe(true);return new List<Item>(index.Visible);
    }
    // Suggestions are scoped to the Studio snapshot. Never alias a tray
    // action to an app in the live index, even when they share artwork.
    internal sealed class TrayOwner {
        internal bool Status;
        internal string AppId,Name,Executable,Portable;
        internal string[] Aliases;
        internal DockDesign Design(Dictionary<string,DockDesign> software){
            DockDesign match=null,other;
            if(Executable!=null&&software.TryGetValue(Executable,out match))return match;
            if(Aliases!=null)foreach(var key in Aliases){
                if(!software.TryGetValue(key,out other))continue;
                if(other==null||match!=null&&match.Asset!=other.Asset)return null;
                match=other;
            }
            if(match!=null)return match;
            return Portable!=null&&software.TryGetValue(Portable,out other)?other:null;
        }
    }
    // Explorer, generic service hosts and script interpreters report their
    // own executable for unrelated notifications.
    static readonly HashSet<string> trayHosts=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
        "explorer","svchost","rundll32","dllhost","taskhostw","sihost","shellexperiencehost",
        "applicationframehost","runtimebroker","conhost","cmd","powershell","pwsh","wscript",
        "cscript","python","pythonw","node","java","javaw","dotnet","electron","msedgewebview2"
    };
    static TrayOwner FindOwner(IGrouping<string,TrayItem> actions){
        var result=new TrayOwner{Status=actions.Any(t=>t.DistinctStatus)};
        var paths=actions.Select(t=>t.Executable).Where(p=>!String.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if(paths.Count>1)return result;
        string path=paths.FirstOrDefault();
        string stem=path==null?TrayItem.GroupKey(actions.Key).Substring(5):Path.GetFileNameWithoutExtension(path);
        if(String.IsNullOrWhiteSpace(stem)||trayHosts.Contains(stem))return result;
        string portable="file:"+stem.ToLowerInvariant()+".exe";
        var apps=index.Groups.Where(g=>g.Item.Kind=="app").ToList();
        var sameFile=apps.Where(g=>g.Keys.Any(k=>FilenameKey(k)==portable)).ToList();
        // FilenameKey aliases in the main index are first-wins. For an
        // automatic choice require a unique owner, or an exact path match.
        Group app=null;
        if(path!=null&&index.Keys.TryGetValue(path,out app)&&app.Item.Kind!="app")return result;
        if(app==null){
            if(sameFile.Count>1||path!=null&&sameFile.Count!=0)return result;
            app=sameFile.FirstOrDefault();
        }
        if(app==null){
            var shortcuts=apps.Where(g=>path!=null&&String.Equals(g.Fallback,path,StringComparison.OrdinalIgnoreCase)).ToList();
            if(shortcuts.Count>1)return result;
            app=shortcuts.FirstOrDefault();
        }
        if(app==null){
            // Packaged applications may only have a shell:AppsFolder key.
            // Never use fuzzy tooltip matches or names of unrelated EXEs.
            var named=apps.Where(g=>g.Names.Contains(stem,StringComparer.OrdinalIgnoreCase)).ToList();
            if(named.Count>1)return result;
            if(named.Count==1&&named[0].Fallback==null&&
                named[0].Item.Id.StartsWith(DockApps.Prefix,StringComparison.OrdinalIgnoreCase)&&
                !named[0].Keys.Any(k=>FilenameKey(k)!=null))app=named[0];
        }
        result.Name=app==null?stem:app.Item.Name;
        result.Executable=path;
        if(sameFile.Count<2)result.Portable=portable;
        if(app!=null){
            result.AppId=app.Item.Id;
            result.Aliases=app.Keys.Where(k=>!k.StartsWith("file:",StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        return result;
    }
    internal static Dictionary<string,TrayOwner> TrayOwners(){
        return Shell.tray.Concat(DockTray.Hidden).Where(t=>t!=null&&TrayPin.Valid(t.Key)&&!Reporter(t.Key)&&!Reporter(t.Name))
            .GroupBy(t=>t.Key,StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,FindOwner,StringComparer.OrdinalIgnoreCase);
    }
    internal static Dictionary<string,DockDesign> SoftwareDesigns(DockTheme theme){
        var result=new Dictionary<string,DockDesign>(StringComparer.OrdinalIgnoreCase);
        foreach(var d in theme.Icons){
            if(d==null||!Editable(d.Key)||String.IsNullOrEmpty(d.Asset)||Widgets.IsDynamic(d.Key)||
               d.Key.StartsWith("tray:",StringComparison.OrdinalIgnoreCase))continue;
            DockDesign prior;
            if(result.TryGetValue(d.Key,out prior)&&(prior==null||prior.Asset!=d.Asset))result[d.Key]=null;
            else result[d.Key]=d;
        }
        return result;
    }
    // Project saved series into today's catalog. Neither this operation nor
    // application of an old theme rewrites the archived alternatives.
    public static List<DockDesign> Matching(DockTheme theme,bool includeDraft=false){
        var groups=new Dictionary<string,DockDesign>(StringComparer.OrdinalIgnoreCase);
        var source=new Dictionary<string,DockDesign>(StringComparer.OrdinalIgnoreCase);
        foreach(var icon in theme.Icons){
            if(icon==null||!Editable(icon.Key)||Widgets.IsDynamic(icon.Key)||
               (!includeDraft&&String.IsNullOrEmpty(icon.Asset)))continue;
            if(!source.ContainsKey(icon.Key))source.Add(icon.Key,icon);
            var group=index.Lookup(icon.Key);
            if(group==null&&StartCatalog.Ready&&index.Visible.Count>0)continue;
            string id=group==null?icon.Key:group.Item.Id;
            if(!groups.ContainsKey(id)||icon.Key==id)groups[id]=icon;
        }
        // Shortcuts can inherit a program's art, and a portable filename
        // can match several installations. Expose the same image Start uses
        // on each editable row without altering the stored portable series.
        foreach(var item in index.Visible){
            if(groups.ContainsKey(item.Id))continue;
            var design=Resolve(item.Id,source);
            if(design==null)continue;
            groups[item.Id]=new DockDesign{Key=item.Id,Title=item.Name,Asset=design.Asset,
                Description=design.Description,Options=design.Options};
        }
        return groups.Values.ToList();
    }
}

