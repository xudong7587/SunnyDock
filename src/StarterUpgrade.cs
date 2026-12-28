using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public static partial class LocalStudio {
    const string GameViewerTray="tray:gameviewer";
    const string PreviousGameViewer="sunny-d28fbd7e9dbf19caca1c36e5788af12cede05038d1649e4354e5e757ac68ed0a.png";
    static readonly string[] StarterTrayKeys={
        GameViewerTray,"tray:nvcontainer","tray:nvdisplay.container:1051",
        "tray:nvdisplay.container:d36b22a6995e434083393de08c6840df"
    };

    // Live assignments and saved series are independent. An applied third-party
    // theme can leave unused bundle entries behind, so require a majority of
    // matching assignments as well as the starter import's 12 distinct images.
    static IEnumerable<string> StarterTrayChanges(Dictionary<string,string> current,Dictionary<string,string> bundle){
        var matches=current.Where(p=>!StarterTrayKeys.Contains(p.Key)&&bundle.ContainsKey(p.Key)&&
            bundle[p.Key]==p.Value).Select(p=>p.Value).ToList();
        if(matches.Count*2<=current.Count||matches.Distinct().Take(12).Count()<12)yield break;
        foreach(string key in StarterTrayKeys){
            string old;
            if(key==GameViewerTray){
                // A missing key is an explicit removal, not a new assignment.
                if(current.TryGetValue(key,out old)&&old==PreviousGameViewer)yield return key;
                continue;
            }
            if(current.ContainsKey(key))continue;
            string group=TrayItem.GroupKey(key);
            // A more specific rule would otherwise shadow a custom group icon.
            if(group!=key&&(!current.TryGetValue(group,out old)||!bundle.ContainsKey(group)||old!=bundle[group]))continue;
            yield return key;
        }
    }

    static void UpgradeStarterTray(string source,string path){
        string done=Path.Combine(Root,"starter-tray-1.1.27");
        if(File.Exists(done))return;
        var bundle=json.Deserialize<Dictionary<string,string>>(File.ReadAllText(source,Utf8));
        // A binary-only update may still have the previous icon directory.
        foreach(string key in StarterTrayKeys){
            string file;
            if(!bundle.TryGetValue(key,out file)||!File.Exists(AssetPath(file)))return;
        }
        if(bundle[GameViewerTray]==PreviousGameViewer)return;

        var active=Looks.data.art;
        var changes=StarterTrayChanges(active,bundle).ToList();
        if(changes.Count!=0){
            var next=new Dictionary<string,string>(active);
            foreach(string key in changes)next[key]=bundle[key];
            Commit(next);
        }
        if(File.Exists(path)){
            var theme=Read(path);
            if(theme!=null&&theme.Name=="马克吐温"&&theme.Icons!=null){
                // Treat ambiguous entries in hand-edited series as overrides.
                var rows=theme.Icons.Where(i=>i!=null&&!String.IsNullOrEmpty(i.Key))
                    .GroupBy(i=>i.Key,StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g=>g.Key,g=>g.Count()==1?g.First():null,StringComparer.OrdinalIgnoreCase);
                var assets=rows.ToDictionary(p=>p.Key,p=>p.Value==null?null:p.Value.Asset,StringComparer.OrdinalIgnoreCase);
                bool changed=false;
                foreach(string key in StarterTrayChanges(assets,bundle)){
                    DockDesign row;
                    if(rows.TryGetValue(key,out row))row.Asset=bundle[key];
                    else theme.Icons.Add(StarterDesign(key,bundle[key]));
                    changed=true;
                }
                if(changed)SaveSeries(theme);
            }
        }
        // Do not repopulate icons the user clears after this update.
        Write(done,Utf8.GetBytes("1.1.27"));
    }
}
