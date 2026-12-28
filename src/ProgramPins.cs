using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

public static partial class DockApps {
    // Keep the existing string[] format. Store the original launch identity,
    // not a resolved executable that would lose a shortcut's arguments.
    static Dictionary<string,StartProgram> menuPrograms=
        new Dictionary<string,StartProgram>(StringComparer.OrdinalIgnoreCase);
    static string LaunchPath(StartProgram p){
        return p.Id.StartsWith("shortcut:",StringComparison.OrdinalIgnoreCase)?p.Shortcut:Prefix+p.Id;
    }
    internal static void IndexPrograms(IEnumerable<StartProgram> programs){
        var next=new Dictionary<string,StartProgram>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in programs){
            var path=LaunchPath(p);
            if(!String.IsNullOrEmpty(path))next[path]=p;
        }
        // Published dictionaries are immutable while the application STA scans.
        menuPrograms=next;
        // Resolve early AppsFolder placeholders as soon as the catalog arrives.
        // An in-flight scan already schedules its own retry on snapshot change.
        if(!Shell.StudioTesting&&!scanning&&pins!=null&&pins.Any(next.ContainsKey))Shell.Refresh();
    }
    static string PinKey(string path){
        StartProgram p;
        return menuPrograms.TryGetValue(path,out p)?p.DesignKey:Key(path);
    }
    static DockApp PinnedApp(string path,Dictionary<string,StartProgram> launchers){
        StartProgram p;
        if(launchers.TryGetValue(path,out p))
            return new DockApp{Key=p.DesignKey,Path=path,Program=p,Pinned=true,Name=p.Name,Icon=p.Original};
        return new DockApp{Key=Key(path),Path=path,Pinned=true,Name=Label(path),Icon=Image(path)};
    }
    static bool SamePin(string file,string key,string path){
        return String.Equals(file,path,StringComparison.OrdinalIgnoreCase)||
            String.Equals(PinKey(file),key,StringComparison.OrdinalIgnoreCase);
    }
    static bool ChangePin(string key,string path,bool pin,bool preferPath=false){
        if(String.IsNullOrWhiteSpace(path)||String.IsNullOrWhiteSpace(key))return false;
        var old=pins;
        var next=old.Where(f=>!SamePin(f,key,path)).ToList();
        if(pin){
            if(old.Count==next.Count)next.Add(path);
            else{
                // Dropping the Start shortcut explicitly selects its launch
                // arguments even if an executable was pinned beforehand.
                if(!preferPath||old.Contains(path,StringComparer.OrdinalIgnoreCase))return true;
                int previous=old.FindIndex(f=>SamePin(f,key,path));
                next.Insert(previous,path);
            }
        }else if(old.Count==next.Count)return true;
        pins=next;
        if(Save())return true;
        pins=old;return false;
    }
    static bool ReadStartPins(){
        if(!NativeTools.ResidentStart){Init();return true;}
        // Rust may have just edited pins.json. Never overwrite a malformed
        // or temporarily unreadable file with the previous in-memory list.
        try{
            var saved=new System.Web.Script.Serialization.JavaScriptSerializer()
                .Deserialize<List<string>>(System.IO.File.ReadAllText(Store));
            if(saved==null||saved.Any(String.IsNullOrWhiteSpace))return false;
            pins=saved;
        }catch(System.IO.FileNotFoundException){pins=DefaultPins();}
        catch(System.IO.DirectoryNotFoundException){pins=DefaultPins();}
        catch{return false;}
        return true;
    }
    internal static bool IsPinned(StartProgram p){
        if(!ReadStartPins())return false;
        string path=LaunchPath(p);
        return pins.Any(f=>SamePin(f,p.DesignKey,path));
    }
    internal static bool SetProgramPin(StartProgram p,bool pin,int insertion=-1){
        if(p==null||String.IsNullOrWhiteSpace(p.Id))return false;
        if(!ReadStartPins())return false;
        string key=p.DesignKey,path=LaunchPath(p);
        if(!ChangePin(key,path,pin,true))return false;
        if(NativeTools.ResidentStart)return true;
        var apps=Shell.apps;
        var app=apps.FirstOrDefault(a=>a.Key==key);
        if(pin){
            if(app==null){
                app=new DockApp{Key=key,Name=p.Name,Path=path,Program=p,Icon=p.Artwork};
                apps.Add(app);
            }
            app.Program=p;app.Path=path;app.Name=p.Name;
            app.Pinned=true;
            int from=apps.IndexOf(app);
            if(insertion>=0){
                if(from<insertion)insertion--;
                apps.RemoveAt(from);
                apps.Insert(Math.Min(insertion,apps.Count),app);
            }
            RememberOrder(apps.Select(a=>a.Key).ToList());
        }else if(app!=null){
            app.Pinned=false;
            if(app.Windows.Count==0)apps.Remove(app);
        }
        Looks.Update();
        if(!Shell.StudioTesting)Shell.Refresh();
        return true;
    }

    // Keep distinct launch commands separate. A running process can join a
    // shortcut only if a single pinned entry owns its exact process identity.
    static void MergeProgramWindows(List<DockApp> apps){
        if(!apps.Any(a=>a.Program!=null))return;
        for(int i=apps.Count-1;i>=0;i--){
            var running=apps[i];
            if(running.Pinned||running.Windows.Count==0)continue;
            DockApp match=null;
            foreach(var pin in apps){
                var p=pin.Program;
                if(p==null||!p.MatchesProcess(running.Key))continue;
                if(match!=null){match=null;break;}
                match=pin;
            }
            if(match==null)continue;
            match.Windows.AddRange(running.Windows);
            match.Active|=running.Active;
            apps.RemoveAt(i);
        }
    }
}

partial class SunnyStart {
    internal static MenuItem DockPinItem(StartProgram p){
        bool pin=!DockApps.IsPinned(p);
        var item=new MenuItem{Header=pin?"钉在 Dock":"从 Dock 取消固定"};
        item.Click+=delegate{
            if(!DockApps.SetProgramPin(p,pin))
                MessageBox.Show("无法保存 Dock 固定项，请检查配置目录是否可写。","SunnyDock");
        };
        return item;
    }
    // Accept only a drag originating from this menu, never interpret an
    // external data object's text as a command or a new launch path.
    internal const string ProgramFormat="SunnyDock.StartProgram";
    internal static StartProgram DragSource;
    internal static StartProgram ProgramFromDrag(IDataObject data){
        var p=DragSource;
        return p!=null&&data.GetDataPresent(ProgramFormat,false)&&
            String.Equals(data.GetData(ProgramFormat,false) as string,p.Id,StringComparison.Ordinal)?p:null;
    }
}
