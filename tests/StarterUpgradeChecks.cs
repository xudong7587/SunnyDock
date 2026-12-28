using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

internal static class StarterUpgradeChecks {
    const string Name="马克吐温",Game="tray:gameviewer",Group="tray:nvdisplay.container";
    const string First=Group+":1051",Second=Group+":d36b22a6995e434083393de08c6840df",Nv="tray:nvcontainer";
    const string Old="sunny-d28fbd7e9dbf19caca1c36e5788af12cede05038d1649e4354e5e757ac68ed0a.png";
    static DockTheme Series(Dictionary<string,string> map){
        return new DockTheme{Name=Name,Style="custom",LayoutPrompt="layout",
            Icons=map.Select(p=>new DockDesign{Key=p.Key,Title=p.Key,Asset=p.Value}).ToList()};
    }
    static DockTheme Saved(){return LocalStudio.Themes().Single(t=>t.Name==Name);}
    static void Check(bool ok,string what){DockChecks.Check(ok,"starter tray: "+what);}

    internal static void Run(){
        Check(Shell.StudioTesting&&Shell.views.Count==0,"isolated profile required");
        string root=Path.Combine(Shell.Dir,"workshop"),icons=Path.Combine(Shell.Dir,"icons");
        string done=Path.Combine(root,"starter-tray-1.1.27");
        Directory.CreateDirectory(root);Directory.CreateDirectory(icons);
        Check(!File.Exists(Path.Combine(Shell.Dir,"glass.json")),"fresh test directory required");
        string source=Path.Combine("icons","index.json");
        var bundle=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(source));
        File.Copy(source,Path.Combine(icons,"index.json"),true);
        var old=new Dictionary<string,string>(bundle);
        foreach(string key in new[]{Game,Nv,First,Second}){
            File.Copy(Path.Combine("icons",bundle[key]),Path.Combine(icons,bundle[key]),true);
            old.Remove(key);
        }
        old[Game]=Old;
        var previous=Looks.data;
        try{
            Looks.Load();Looks.LoadBundledIcons();
            LocalStudio.EnsureStarterTheme();
            Check(File.Exists(done)&&bundle.All(p=>Looks.data.art[p.Key]==p.Value)&&
                new[]{Game,Nv,First,Second}.All(k=>Saved().Icons.Any(i=>i.Key==k&&i.Asset==bundle[k])),
                "fresh installation uses updated assets");
            File.Delete(done);
            Looks.data=Looks.NewDesign();
            Looks.data.art=new Dictionary<string,string>(old);
            Looks.data.widgetThemes[First]=false;
            Looks.Save();
            var theme=Series(old);
            var game=theme.Icons.Single(i=>i.Key==Game);
            game.Description="keep";game.Options=new[]{Old};
            LocalStudio.SaveSeries(theme);
            LocalStudio.EnsureStarterTheme();
            Looks.Load();
            Check(bundle.Count==Looks.data.art.Count&&bundle.All(p=>Looks.data.art[p.Key]==p.Value)&&
                !Looks.data.widgetThemes[First],"persist exactly four changes without enabling a widget");
            theme=Saved();
            game=theme.Icons.Single(i=>i.Key==Game);
            Check(theme.Icons.Count==bundle.Count&&theme.Icons.All(i=>bundle[i.Key]==i.Asset)&&
                game.Description=="keep"&&game.Options.Single()==Old&&theme.Style=="custom"&&
                theme.LayoutPrompt=="layout","preserve prompts and alternatives");

            Looks.data.art.Remove(First);
            theme.Icons.RemoveAll(i=>i.Key==Second);
            LocalStudio.SaveSeries(theme);
            LocalStudio.EnsureStarterTheme();
            Check(!Looks.data.art.ContainsKey(First)&&!Saved().Icons.Any(i=>i.Key==Second),"one-time migration");

            File.Delete(done);
            var custom=new Dictionary<string,string>(old);
            custom.Remove(Game);custom[Group]="custom.png";custom[Nv]="mine.png";
            Looks.data.art=custom;
            var saved=new Dictionary<string,string>(old);
            saved[Game]="custom.png";saved[First]="mine.png";
            LocalStudio.SaveSeries(Series(saved));
            LocalStudio.EnsureStarterTheme();
            var updated=Saved().Icons.ToDictionary(i=>i.Key,i=>i.Asset);
            Check(ReferenceEquals(custom,Looks.data.art)&&!custom.ContainsKey(Game)&&!custom.ContainsKey(First)&&
                !custom.ContainsKey(Second)&&custom[Nv]=="mine.png","respect removal, exact and group overrides");
            Check(updated[Game]=="custom.png"&&updated[First]=="mine.png"&&updated[Second]==bundle[Second]&&
                updated[Nv]==bundle[Nv],"independent library upgrade");

            File.Delete(done);
            Looks.data.art=new Dictionary<string,string>{{Game,Old},{Group,old[Group]}};
            LocalStudio.SaveSeries(Series(old));
            LocalStudio.EnsureStarterTheme();
            Check(Looks.data.art.Count==2&&Looks.data.art[Game]==Old&&Saved().Icons.Count==bundle.Count,
                "do not activate an unselected theme");

            File.Delete(done);
            var mixed=new Dictionary<string,string>(old);
            foreach(string key in old.Keys.Where(k=>k!=Game&&k!=Group).Skip(24))mixed[key]="other.png";
            Looks.data.art=mixed;
            LocalStudio.EnsureStarterTheme();
            Check(ReferenceEquals(Looks.data.art,mixed),"unused defaults do not identify another active theme");

            File.Delete(done);
            theme=Saved();LocalStudio.Archive(theme);
            theme.Name="Renamed";theme.Icons.RemoveAll(i=>i.Key==First);
            LocalStudio.SaveSeries(theme);
            Looks.data.art=new Dictionary<string,string>(old);
            LocalStudio.EnsureStarterTheme();
            var all=LocalStudio.Themes();
            Check(!all.Any(t=>t.Name==Name)&&!all.Single(t=>t.Name=="Renamed").Icons.Any(i=>i.Key==First)&&
                Looks.data.art[Game]==bundle[Game],"never recreate a deleted or renamed series");
            Console.WriteLine("PASS starter tray upgrade, user overrides, inactive and renamed themes");
        }finally{Looks.data=previous;}
    }
}
