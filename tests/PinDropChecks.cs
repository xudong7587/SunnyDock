using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

public static partial class DockApps {
    internal static List<DockApp> ReloadTestPins(){
        if(!Shell.StudioTesting||!File.Exists(Store))throw new InvalidOperationException();
        pins=null;Init();
        return CurrentOrder(pins.Select(path=>PinnedApp(path,menuPrograms)).ToList());
    }
    internal static void EmptyTestPins(){
        if(!Shell.StudioTesting||Shell.views.Count!=0)throw new InvalidOperationException();
        pins=new List<string>();
        DockChecks.Check(Save(),"isolated pin file");
    }
    internal static void CheckWindowAliases(StartProgram first,StartProgram other){
        var a=PinnedApp(LaunchPath(first),menuPrograms);
        var b=PinnedApp(LaunchPath(other),menuPrograms);
        var window=new DockApp{Key=first.Key,Active=true};
        window.Windows.Add(new IntPtr(234));
        var apps=new List<DockApp>{a,b,window};
        MergeProgramWindows(apps);
        DockChecks.Check(apps.Count==3&&!a.Active&&!b.Active,"ambiguous commands keep independent windows");
        apps.Remove(b);
        MergeProgramWindows(apps);
        DockChecks.Check(apps.Count==1&&a.Active&&a.Windows.Count==1,"unique shortcut absorbs running window");
    }
}

public partial class Dock {
    internal void CheckPinDrops(){
        if(!Shell.StudioTesting||Shell.views.Count!=0||Opacity!=0)throw new InvalidOperationException();
        var original=Shell.apps;
        var tray=Shell.tray;
        var previous=Looks.data;
        var first=new StartProgram{Id="Offline.First",Key=@"c:\fixture\first.exe",Name="First",Original=Settings.Logo};
        var second=new StartProgram{Id="Offline.App_123!App",Name="Second",Original=Settings.Logo};
        second.Key=second.MenuKey;
        var variant=new StartProgram{Id="Offline.Tool.Debug",Name="Debug",Key=@"c:\fixture\tool.exe",Original=Settings.Logo};
        var other=new StartProgram{Id="Offline.Tool.Main",Name="Main",Key=variant.Key,Original=Settings.Logo};
        var link=new StartProgram{Id=@"shortcut:c:\fixture\example.lnk",Name="Link",
            Key=@"c:\fixture\example.lnk",Shortcut=@"C:\Fixture\Example.lnk",Original=Settings.Logo};
        var catalog=new List<StartProgram>{first,second,variant,other,link};
        StartPrograms.SeparateShortcuts(catalog);
        try{
            Looks.data=Looks.NewDesign();Looks.InitStartGlass(true);
            Shell.apps=new List<DockApp>();
            Shell.tray=new List<TrayItem>();
            DockApps.EmptyTestPins();
            DockApps.IndexPrograms(catalog);
            Populate();UpdateLayout();
            Func<StartProgram,double,bool> drop=(p,x)=>{
                var data=new DataObject(SunnyStart.ProgramFormat,p.Id);
                DockChecks.Check(!AcceptDrop(data,x),"external Start ID rejected");
                SunnyStart.DragSource=p;
                try{
                    bool ok=AcceptDrop(data,x);
                    DockChecks.Check(!AcceptDrop(data,x),"consumed program drop token");
                    return ok;
                }finally{SunnyStart.DragSource=null;}
            };
            DockChecks.Check(drop(first,0)&&Shell.apps.Single().Program==first,"drop on empty application side");
            Populate();UpdateLayout();
            var slot=tiles.Single(t=>t.app!=null);
            double left=Canvas.GetLeft(slot.slot);
            DockChecks.Check(DropIndex(left,false,true)==0&&dropMarker.Parent==canvas&&
                DropIndex(left+slot.pitch,false,true)==1,"marker and insertion around scaled app");
            ClearDropMarker();
            DockChecks.Check(drop(second,left)&&Shell.apps[0].Program==second,"insert before first application");
            Populate();UpdateLayout();
            DockChecks.Check(drop(second,100000)&&Shell.apps.Count==2&&Shell.apps[1].Program==second,
                "dragging same program moves it without a duplicate");
            var commands=SunnyStart.DockPinItem(first);
            DockChecks.Check((string)commands.Header=="从 Dock 取消固定","context unpin state");
            commands.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            DockChecks.Check(!DockApps.IsPinned(first)&&Shell.apps.Count==1,"context unpin");
            var running=new DockApp{Key=first.Key,Name=first.Name,Path=first.Key,Icon=first.Original};
            Shell.apps.Add(running);
            commands=SunnyStart.DockPinItem(first);
            DockChecks.Check((string)commands.Header=="钉在 Dock","context pin state");
            commands.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            DockChecks.Check(Shell.apps.Count==2&&running.Pinned&&running.Program==first,"pin reuses running entry");
            running.TogglePin();
            running.Path=first.Key;running.Program=null;running.Pinned=false;
            running.TogglePin();running.Pinned=true;
            DockChecks.Check(drop(first,100000)&&running.Program==first&&
                DockApps.ReloadTestPins().Single(a=>a.Key==first.Key).Path==DockApps.Prefix+first.Id,
                "Start drop replaces a prior executable without losing shortcut arguments");
            DockApps.CheckWindowAliases(variant,other);
            foreach(var program in new[]{variant,other,link}){
                Populate();UpdateLayout();
                DockChecks.Check(drop(program,0),"additional shortcut drop");
            }
            var expected=Shell.apps.Select(a=>a.Key).ToArray();
            Looks.Load();
            DockApps.IndexPrograms(new List<StartProgram>());
            DockChecks.Check(DockApps.IsPinned(first),"saved AppsFolder path survives cold start");
            DockApps.IndexPrograms(catalog);
            var restored=DockApps.ReloadTestPins();
            DockChecks.Check(restored.Count==5&&restored.Select(a=>a.Key).SequenceEqual(expected)&&
                restored.All(a=>a.Pinned&&a.Program!=null&&a.Program.Name==a.Name&&a.Windows.Count==0),
                "persisted program identity and insertion position");
            DockChecks.Check(restored.Single(a=>a.Program==link).Path==link.Shortcut&&
                restored.Where(a=>a.Program!=link).All(a=>a.Path==DockApps.Prefix+a.Program.Id)&&
                variant.DesignKey!=other.DesignKey,"exact AppsFolder and shortcut launch targets");
            restored.Single(a=>a.Program==variant).TogglePin();
            DockChecks.Check(!DockApps.IsPinned(variant)&&DockApps.IsPinned(other),
                "Dock unpin leaves sibling shortcuts intact");
            var entry=new TrayItem{Key="tray:fixture",Name="Tray",Icon=Settings.Logo};
            Shell.tray.Add(entry);Populate();UpdateLayout();
            var trayData=TrayPin.Begin(entry);
            DockChecks.Check(AcceptDrop(trayData,0)&&Widgets.Visible().First()==entry.PinKey&&
                Shell.apps.Count==5,"tray drop stays on right side");
            Console.WriteLine("PASS scaled Dock drops, pin menus, deduplication, original launch identities and persisted order");
        }finally{
            TrayPin.End();SunnyStart.DragSource=null;
            DockApps.IndexPrograms(SunnyStart.CatalogPrograms);
            Shell.apps=original;Shell.tray=tray;Looks.data=previous;
            ClearDropMarker();
        }
    }
}
