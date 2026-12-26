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
        var map=Looks.data.art;
        string value;
        if(map.TryGetValue(key,out value))return value;
        var g=index.Lookup(key);
        if(g!=null)foreach(string other in g.Keys)if(map.TryGetValue(other,out value))return value;
        if(key.IndexOf('\\')>=0 && map.TryGetValue("file:"+Path.GetFileName(key).ToLowerInvariant(),out value))return value;
        return null;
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
    static void Observe(){
        var menu=StartCatalog.Snapshot();
        var trays=Shell.tray.Concat(DockTray.Hidden).Where(t=>t!=null&&!String.IsNullOrEmpty(t.Key)&&
            t.Key.StartsWith("tray:",StringComparison.OrdinalIgnoreCase)&&!Reporter(t.Key)&&!Reporter(t.Name)).ToList();
        var open=Shell.apps.Where(i=>i!=null&&!String.IsNullOrEmpty(i.Key)&&
            (i.Key.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||i.Key.StartsWith(DockApps.Prefix,StringComparison.OrdinalIgnoreCase)||
             i.Pinned&&i.Key.EndsWith(".url",StringComparison.OrdinalIgnoreCase))).ToList();
        string stamp=StartCatalog.Version+"|"+String.Join("|",open.Select(a=>a.Key+(a.Icon==null?"":"*")))+"#"+
                     String.Join("|",trays.Select(a=>a.Key+(a.Icon==null?"":"*")));
        if(stamp==indexStamp)return;
        var nextIndex=new Index();
        nextIndex.Add("win","开始菜单","system",null,0,true);
        nextIndex.Add("up","隐藏的图标","system",null,2,true);
        nextIndex.Add("control","控制中心","system",null,2,true);
        var dockKey=Shell.Exe.ToLowerInvariant();
        nextIndex.Add(dockKey,"SunnyDock 设置","system",Settings.Logo,2,true);
        foreach(var a in menu){
            var entry=a as StartCatalog.Entry;
            if(entry==null||entry.Icon==null)continue;
            var g=nextIndex.Add(a.Key,a.Name,"app",a.Icon,4+entry.Rank);
            if(g==null)continue;
            foreach(var other in entry.OtherKeys)nextIndex.Alias(g,other);
            foreach(var name in entry.Names)if(!g.Names.Contains(name))g.Names.Add(name);
            if(entry.GameDirectory!=null)nextIndex.Games[entry.GameDirectory]=g;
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
            if(t.Icon==null&&t.Identity.Size==0)continue;
            string stem=t.Key.Substring(5).Split(':')[0];
            string name=t.Identity.Size==0?stem:StartCatalog.Label(t.Name,stem);
            nextIndex.Add(t.Key,name,t.Overflow?"hidden":"tray",t.Icon,3);
        }
        nextIndex.Finish();index=nextIndex;indexStamp=stamp;
    }
    public static List<Item> Inventory(){
        Observe();return new List<Item>(index.Visible);
    }
    // Project saved series into today's catalog. Neither this operation nor
    // application of an old theme rewrites the archived alternatives.
    public static List<DockDesign> Matching(DockTheme theme){
        var groups=new Dictionary<string,DockDesign>(StringComparer.OrdinalIgnoreCase);
        foreach(var icon in theme.Icons){
            if(icon==null||!Editable(icon.Key)||String.IsNullOrEmpty(icon.Asset))continue;
            var group=index.Lookup(icon.Key);
            if(group==null&&StartCatalog.Ready&&index.Visible.Count>0)continue;
            string id=group==null?icon.Key:group.Item.Id;
            if(!groups.ContainsKey(id)||icon.Key==id)groups[id]=icon;
        }
        return groups.Values.ToList();
    }
}

