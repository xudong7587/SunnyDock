using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal static class ThemeAliasChecks {
    const BindingFlags Private=BindingFlags.Static|BindingFlags.NonPublic;
    static void Fixture(Stack<Action> restore,Type type,string name,object value){
        var field=type.GetField(name,Private);
        var original=field.GetValue(null);
        restore.Push(delegate{field.SetValue(null,original);});
        field.SetValue(null,value);
    }
    static BitmapSource Mark(int side,byte blue){
        var pixels=new byte[side*side*4];
        for(int y=0;y<side;y++)for(int x=0;x<side;x++){
            if(x>=side/4&&y<side*3/4)continue;
            int i=(y*side+x)*4;
            pixels[i]=blue;pixels[i+1]=95;pixels[i+2]=141;pixels[i+3]=255;
        }
        var result=BitmapSource.Create(side,side,96,96,PixelFormats.Pbgra32,null,pixels,side*4);
        result.Freeze();return result;
    }
    // Use the same in-process JSON boundary as the WebView. No HTTP server,
    // service credentials or generation requests are needed for this audit.
    static Map Post(string action,object request){
        var json=new JavaScriptSerializer{MaxJsonLength=33554432,RecursionLimit=40};
        var response=StudioApi.Handle("POST","/native/"+action,Encoding.UTF8.GetBytes(json.Serialize(request)))
            .GetAwaiter().GetResult();
        DockChecks.Check(response.Status==200,"offline workshop "+action);
        return (Map)json.DeserializeObject(Encoding.UTF8.GetString(response.Body));
    }
    static string Asset(StartProgram p){
        return LocalStudio.AssetFor(p.MenuKey)??LocalStudio.AssetFor(p.EntryKey)??LocalStudio.AssetFor(p.Key);
    }
    static bool Themed(StartProgram p){
        var icon=IconStore.Get(p.MenuKey)??IconStore.Get(p.EntryKey)??IconStore.Get(p.Key);
        var image=p.Icon(40) as Image;
        return icon!=null&&image!=null&&image.Source==icon;
    }
    static string Focus(string key){return Post("focus",new{key})["id"] as string;}
    static void CheckTrayOwners(Stack<Action> restore,StartProgram app,TrayItem a,TrayItem b,string design,string independent){
        Fixture(restore,typeof(StartCatalog),"ready",true);
        Fixture(restore,typeof(SunnyStart),"cache",new List<StartProgram>{
            app,new StartProgram{Id="Fixture.First",Name="Duplicate",Key=@"c:\one\twin.exe"},
            new StartProgram{Id="Fixture.Second",Name="Duplicate",Key=@"d:\two\twin.exe"},
            new StartProgram{Id="Fixture.Host",Name="Explorer",Key=@"c:\windows\explorer.exe"}
        });
        var plain=new TrayItem{Key="tray:alias-test",Name="unrelated tooltip"};
        var offline=new TrayItem{Key="tray:portable-only",Name="Portable"};
        var duplicate=new TrayItem{Key="tray:twin",Name="Duplicate"};
        var exact=new TrayItem{Key="tray:twin:5",Name="Duplicate",Executable=@"D:\Two\Twin.exe"};
        var host=new TrayItem{Key="tray:explorer:7",Name="Status",Executable=@"c:\windows\explorer.exe"};
        b.DistinctStatus=true;
        Fixture(restore,typeof(DockTray),"hidden",new List<TrayItem>{a,b,plain,offline,duplicate,exact,host});
        var sample=new DockTheme{Name="Tray samples",Style="offline",Icons=new List<DockDesign>{
            new DockDesign{Key=app.MenuKey,Title=app.Name,Asset=design},
            new DockDesign{Key=a.Key,Title="Independent",Asset=independent},
            new DockDesign{Key="file:portable-only.exe",Title="Portable",Asset=design},
            new DockDesign{Key="file:twin.exe",Title="Duplicate",Asset=design},
            new DockDesign{Key=host.Executable,Title="Explorer",Asset=design}
        }};
        LocalStudio.SaveSeries(sample);
        LocalStudio.SaveSeries(new DockTheme{Name="Only tray",Style="offline",Icons=new List<DockDesign>{sample.Icons[1]}});
        var snapshot=Post("snapshot",new{});
        var rows=((object[])snapshot["items"]).Cast<Map>().ToDictionary(r=>r["id"].ToString());
        var books=((object[])snapshot["themes"]).Cast<Map>().ToDictionary(t=>(string)t["name"]);
        var book=books[sample.Name];var icons=(Map)book["icons"];var matches=(Map)book["trayMatches"];
        var source=Focus(app.Key);var first=Focus(a.Key);var second=Focus(b.Key);
        DockChecks.Check(rows[first]["ownerId"].ToString()==source&&rows[Focus(plain.Key)]["ownerId"].ToString()==source&&
            rows[Focus(exact.Key)]["ownerId"].ToString()==Focus(exact.Executable),"real and short tray executable identities");
        DockChecks.Check((bool)rows[second]["status"]&&(bool)((Map)matches[second])["status"]&&
            !(bool)rows[first]["status"]&&!icons.ContainsKey(second),"status warning without implicit assignment");
        var recommendation=(Map)matches[first];
        DockChecks.Check(recommendation["sourceId"].ToString()==source&&
            (string)recommendation["asset"]==(string)icons[source]&&(string)icons[first]!=(string)icons[source]&&
            ((Map)books["Only tray"]["trayMatches"]).Count==0,"saved independent tray designs never become software sources");
        var portable=(Map)matches[Focus(offline.Key)];
        DockChecks.Check(portable["sourceId"]==null&&(string)portable["asset"]==(string)icons[source],"portable theme-only file identity");
        foreach(var t in new[]{duplicate,host})DockChecks.Check(rows[Focus(t.Key)]["ownerId"]==null&&
            !matches.ContainsKey(Focus(t.Key)),"ambiguous or system tray host");
        DockChecks.Check(LocalStudio.Themes().Single(t=>t.Name==sample.Name).Icons.Count==sample.Icons.Count,
            "suggestions do not change stored series");
        Console.WriteLine("PASS tray software owners, status flags, ambiguity, portable designs and theme isolation");
    }
    static void CheckStarter(List<StartProgram> bundled){
        string folder=Path.Combine(Shell.Dir,"icons");
        Directory.CreateDirectory(folder);
        foreach(string file in Directory.GetFiles("icons","*.png").Concat(new[]{Path.Combine("icons","index.json")}))
            File.Copy(file,Path.Combine(folder,Path.GetFileName(file)),true);
        var baseline=Looks.data.art;
        var expected=bundled.Select(Asset).ToArray();
        try{
            // A user's cleared arrow and replacement control must survive
            // first import. Neither should leak into the reusable series.
            Looks.data.art=new Dictionary<string,string>(baseline);
            Looks.data.art.Remove("up");
            Looks.data.art["control"]=LocalStudio.Store(Mark(96,182));
            var before=Looks.data.art.OrderBy(p=>p.Key).ToArray();
            Looks.Save();
            LocalStudio.EnsureStarterTheme();
            LocalStudio.EnsureStarterTheme();
            var starter=LocalStudio.Themes().Single(t=>t.Name=="马克吐温");
            var serializer=new JavaScriptSerializer();
            string designs=serializer.Serialize(starter.Icons);
            DockChecks.Check(starter.Style==LocalStudio.StarterStyle&&starter.Style.Contains("浅浮雕"),"bundled style");
            var root=Path.Combine(Shell.Dir,"workshop");
            File.WriteAllText(Path.Combine(root,"starter-theme-v1"),starter.Name);
            foreach(var style in new[]{"个人风格","圆润的立体应用图标，柔和高光、细腻阴影，保留应用标识与原有配色。"}){
                starter.Style=style;
                LocalStudio.SaveSeries(starter);
                File.Delete(Path.Combine(root,"starter-theme-v2"));
                LocalStudio.EnsureStarterTheme();
                starter=LocalStudio.Themes().Single(t=>t.Name=="马克吐温");
                DockChecks.Check(starter.Style==(style=="个人风格"?style:LocalStudio.StarterStyle)&&
                    serializer.Serialize(starter.Icons)==designs,"only update legacy starter prompt");
            }
            var snapshot=Post("snapshot",new{});
            var saved=new JavaScriptSerializer().Deserialize<Looks>(File.ReadAllText(Path.Combine(Shell.Dir,"glass.json")));
            DockChecks.Check(before.SequenceEqual(Looks.data.art.OrderBy(p=>p.Key))&&
                before.SequenceEqual(saved.art.OrderBy(p=>p.Key)),"starter import preserves custom and cleared artwork");
            var rows=((object[])snapshot["items"]).Cast<Map>().ToDictionary(r=>r["id"].ToString());
            foreach(string key in new[]{"cw","clock","date"})
                DockChecks.Check(Focus(key)==null&&!rows.Values.Any(r=>(string)r["kind"]=="system"&&
                    (string)r["title"]==Widgets.Name(key)),"dynamic widget in workshop: "+key);
            var themes=((object[])snapshot["themes"]).Cast<Map>().Where(t=>(string)t["name"]=="马克吐温").ToList();
            DockChecks.Check(themes.Count==1,"one Mark Twain theme in My Themes");
            DockChecks.Check((bool)themes[0]["derivedStyle"]&&(string)themes[0]["style"]==LocalStudio.StarterStyle,
                "studio identifies the reconstructed starter prompt");
            var icons=(Map)themes[0]["icons"];
            var art=((object[])themes[0]["artwork"]).Cast<Map>();
            DockChecks.Check(art.Select(d=>d["asset"]).Distinct().Count()==starter.Icons.Select(i=>i.Asset).Distinct().Count(),
                "theme picker also includes icons not installed locally");
            int reachable=bundled.Count(p=>{
                string id=Focus(p.MenuKey)??Focus(p.DesignKey);
                return id!=null&&rows.ContainsKey(id)&&icons.ContainsKey(id);
            });
            // Apply to a clean map to prevent the original bundle's fallback
            // keys from masking a missing row or broken alias in the series.
            Looks.data.art=new Dictionary<string,string>();
            int applied=Convert.ToInt32(Post("applyTheme",new{theme=themes[0]["id"]})["count"]);
            int visible=bundled.Count(Themed);
            int identical=bundled.Where((p,i)=>Asset(p)==expected[i]).Count();
            Console.WriteLine("Mark Twain: {0} rows, applied {1}, bundled Start entries {2}, reachable {3}, themed {4}, identical assets {5}",
                icons.Count,applied,bundled.Count,reachable,visible,identical);
            DockChecks.Check(applied==icons.Count&&reachable==bundled.Count&&visible==bundled.Count&&identical==bundled.Count&&
                LocalStudio.AssetFor("up")==baseline["up"]&&LocalStudio.AssetFor("control")==baseline["control"],
                "starter theme restores bundled artwork through workshop");
        }finally{Looks.data.art=baseline;}
    }
    internal static void Audit(List<StartProgram> entries,List<StartProgram> originals){
        DockChecks.Check(Shell.StudioTesting&&Shell.views.Count==0&&StartCatalog.Ready,"isolated workshop audit");
        CheckStarter(entries.Except(originals).ToList());
        var snapshot=Post("snapshot",new{});
        var rows=((object[])snapshot["items"]).Cast<Map>().ToDictionary(r=>r["id"].ToString());
        var groups=new Dictionary<string,List<StartProgram>>();
        int searchable=0,conflicts=0;
        foreach(var p in originals){
            var menu=Focus(p.MenuKey);
            var app=Focus(p.DesignKey);
            if(menu!=null&&app!=null&&menu!=app)conflicts++;
            string id=menu??app;
            Map row;
            if(id==null||!rows.TryGetValue(id,out row))continue;
            if(!groups.ContainsKey(id))groups[id]=new List<StartProgram>();
            groups[id].Add(p);
            if(((object[])row["aliases"]).Cast<string>().Concat(new[]{(string)row["title"]})
                .Contains(p.Name,StringComparer.OrdinalIgnoreCase))searchable++;
        }
        string image;
        using(var png=new MemoryStream()){
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Mark(96,73)));encoder.Save(png);
            image=(string)Post("stage",new{png="data:image/png;base64,"+Convert.ToBase64String(png.ToArray())})["image"];
        }
        var baseline=Looks.data.art;
        var originalAssets=entries.Select(Asset).ToArray();
        int applied=0,restored=0,independent=0,linked=0,shared=0,unexpected=0;
        var designs=new Map();
        try{
            foreach(var group in groups){
                // Start each transaction at the bundled map. Assign commits
                // a new dictionary so groups cannot mask one another.
                Looks.data.art=baseline;
                string id=group.Key;
                designs[id]=new{image};
                Post("apply",new{id,image});
                var changed=entries.Where((p,i)=>Asset(p)!=originalAssets[i]).ToList();
                int reached=group.Value.Count(Themed);
                applied+=reached;
                if(changed.Count==1&&reached==1)independent++;
                if(changed.Count>1){
                    linked+=reached;shared++;
                    Console.WriteLine("Shared app rows: {0} app keys, {1} menu IDs, {2} distinct names",
                        changed.Select(p=>p.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                        changed.Select(p=>p.MenuKey).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                        changed.Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                }
                unexpected+=changed.Count(p=>!group.Value.Contains(p));
                Post("apply",new{id,image=""});
                restored+=group.Value.Count(p=>Asset(p)==null);
                unexpected+=entries.Where((p,i)=>Asset(p)!=originalAssets[i]).Count();
            }
            Console.WriteLine("Workshop unmatched {0}, searchable {1}, design rows {2}, independent Start entries {3}, linked {4} in {5} groups, applied {6}, restored {7}, unexpected changes {8}, conflicting IDs {9}",
                originals.Count,searchable,groups.Count,independent,linked,shared,applied,restored,unexpected,conflicts);
            DockChecks.Check(searchable==originals.Count&&applied==originals.Count&&restored==originals.Count&&
                independent==originals.Count&&groups.Count==originals.Count&&unexpected==0&&conflicts==0,
                "independent workshop rows for unmatched Start entries");
            if(designs.Count==0)return;
            Looks.data.art=baseline;
            var theme=Post("save",new{name="Offline audit",rows=designs,style="first style",basePrompt="test layout"});
            theme=Post("bindStyle",new{theme=theme["id"],version=theme["version"],style="updated style"});
            var disk=LocalStudio.Themes().Single(t=>t.Name=="Offline audit");
            DockChecks.Check(disk.LayoutPrompt=="test layout"&&disk.Style=="updated style"&&
                LocalStudio.Themes().Single(t=>t.Name=="马克吐温").Style==LocalStudio.StarterStyle,
                "style binding preserves layout and is scoped to one theme");
            int saved=((Map)theme["icons"]).Count;
            int appliedRows=Convert.ToInt32(Post("applyTheme",new{theme=theme["id"]})["count"]);
            int visible=originals.Count(Themed);
            Console.WriteLine("Workshop theme saved {0} rows, reapplied {1}, themed Start entries {2}",saved,appliedRows,visible);
            DockChecks.Check(saved==groups.Count&&appliedRows==saved&&visible==originals.Count,"workshop theme round trip");
        }finally{Looks.data.art=baseline;}
    }
    // Synthetic identities only. Pin the catalogue in its busy state before
    // asking for the real workshop index so no shell enumeration can start.
    internal static void Run(){
        DockChecks.Check(Shell.StudioTesting&&Shell.views.Count==0,"isolated theme fixture");
        var restore=new Stack<Action>();
        var previous=Looks.data;
        try{
            Fixture(restore,typeof(StartCatalog),"busy",true);
            Fixture(restore,typeof(LocalStudio),"indexStamp",null);
            var index=typeof(LocalStudio).GetField("index",Private);
            var saved=index.GetValue(null);
            restore.Push(delegate{index.SetValue(null,saved);});
            Looks.data=new Looks();
            var small=Mark(16,18);var large=Mark(192,18);var alert=Mark(16,239);
            var sample=CatalogArtwork.Identify(small);
            DockChecks.Check(sample.Matches(CatalogArtwork.Identify(large),true)&&
                !sample.Matches(CatalogArtwork.Identify(alert),true),"equivalent tray art vs changed status");
            DockChecks.Check(StartCatalog.Prefer(small,large)==large,"higher-resolution original");
            var expanded=(BitmapSource)typeof(DockTray).GetMethod("ExpandStatus",Private)
                .Invoke(null,new object[]{alert});
            DockChecks.Check(expanded.IsFrozen&&expanded.PixelWidth>=48&&alert.PixelWidth==16,"separate status display bitmap");

            var app=new StartProgram{Id="Fixture.Menu",Key=@"c:\fixture\alias-test.exe",Name="Menu only",Original=large};
            Fixture(restore,typeof(SunnyStart),"cache",new List<StartProgram>{app});
            var a=new TrayItem{Key="tray:alias-test:17",Name="A",Icon=small,Executable=app.Key,Overflow=true};
            var b=new TrayItem{Key="tray:alias-test:29",Name="B",Icon=small,Executable=app.Key,Overflow=true};
            Fixture(restore,typeof(DockTray),"hidden",new List<TrayItem>{a,b});
            var all=LocalStudio.Inventory();
            DockChecks.Check(all.Any(i=>i.Id==app.Key&&i.Aliases.Contains(app.MenuKey)),"Start-only app in studio");
            DockChecks.Check(all.Count(i=>i.Kind=="hidden"&&(i.Id==a.Key||i.Id==b.Key))==2,
                "same artwork must not merge independent tray actions");

            var map=Looks.data.art;
            map["file:alias-test.exe"]=LocalStudio.Store(large);
            var standard=IconStore.Get(app.Key);
            DockChecks.Check(standard!=null&&IconStore.Get(app.MenuKey)==standard&&Widgets.Theme(a.Key)==standard,
                "filename art via Start and hidden tray aliases");
            b.DistinctStatus=true;
            DockChecks.Check(Widgets.Theme(b.Key)==null,"never replace a different status symbol with executable art");
            b.DistinctStatus=false;
            map[a.BaseKey]=LocalStudio.Store(Mark(96,119));
            var shared=IconStore.Get(a.BaseKey);
            DockChecks.Check(shared!=null&&shared!=standard&&Widgets.Theme(b.Key)==shared,"tray group before executable");
            LocalStudio.Assign(a.Key,LocalStudio.Store(alert));
            var selected=Widgets.Theme(a.Key);
            DockChecks.Check(selected!=null&&selected!=shared&&selected!=standard&&Widgets.Theme(b.Key)==shared&&
                IconStore.Get(app.MenuKey)==standard,"exact tray art must not overwrite siblings or app");
            Looks.data.widgetThemes[a.Key]=false;
            DockChecks.Check(Widgets.Theme(a.Key)==null&&Widgets.Theme(b.Key)==shared,"independent default override");
            Looks.data.widgetThemes[a.BaseKey]=false;
            Looks.data.widgetThemes[a.Key]=true;
            DockChecks.Check(Widgets.Theme(a.Key)==selected&&Widgets.Theme(b.Key)==null,"inherited group opt-out");
            CheckTrayOwners(restore,app,a,b,map["file:alias-test.exe"],LocalStudio.Store(alert));
            Console.WriteLine("PASS isolated Start aliases, tray art, independent actions and status icons");
        }finally{
            Looks.data=previous;
            while(restore.Count>0)restore.Pop()();
        }
    }
}
