using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class TrayPinChecks {
    internal static void Run(){
        DockChecks.Check(Shell.StudioTesting&&Shell.views.Count==0,"isolated tray pin fixture");
        var hidden=typeof(DockTray).GetField("hidden",BindingFlags.Static|BindingFlags.NonPublic);
        var previous=hidden.GetValue(null);
        var tray=Shell.tray;
        var settings=Looks.data;
        var native=Shell.NativeMode;
        try{
            Looks.data=Looks.NewDesign();
            Shell.tray=new List<TrayItem>();
            var first=new TrayItem{Key="tray:player",Name="Player",Overflow=true,
                Identity=new DockTray.Identity{Size=1,Id=7,Owner=new IntPtr(15)}};
            var second=new TrayItem{Key="tray:player:9",Name="Player",Overflow=true,
                Identity=new DockTray.Identity{Size=1,Id=9,Owner=new IntPtr(15)}};
            var wallpaper=new TrayItem{Key="tray:wallpaper64",Name="Wallpaper Engine",Overflow=true,
                Identity=new DockTray.Identity{Size=1,Guid=Guid.NewGuid()}};
            var items=new List<TrayItem>{first,wallpaper};
            hidden.SetValue(null,items);
            var original=Widgets.Visible().ToArray();
            var fake=new DataObject("SunnyDock.TrayPin",first.Key);
            DockChecks.Check(!TrayPin.CanDrop(fake)&&!TrayPin.Drop(fake,0),"reject external tray drops");
            var data=TrayPin.Begin(first);
            DockChecks.Check(!TrayPin.CanDrop(fake)&&TrayPin.CanDrop(data),"active local tray drag only");
            DockChecks.Check(TrayPin.Drop(data,2)&&!TrayPin.Drop(data,1),"one-use drop");
            string pin=first.PinKey;
            DockChecks.Check(Widgets.Visible().ElementAt(2)==pin&&Widgets.Name(pin)=="Player"&&
                !Widgets.OverflowItems().Contains(first)&&first.Overflow&&TrayPin.Resolve(pin)==first,
                "pin moves display, keeps original click routing");
            TrayPin.Pin(pin);
            DockChecks.Check(Widgets.Visible().Count()==original.Length+1&&Looks.data.pinnedTray.Count==1,
                "pinning twice remains unique");
            items.Clear();
            DockChecks.Check(!Widgets.Visible().Contains(pin)&&TrayPin.Signature()==""&&
                Looks.data.rightOrder[2]==pin,"temporarily offline action keeps slot");
            items.Add(second);
            DockChecks.Check(!Widgets.Visible().Contains(pin)&&Widgets.OverflowItems().Contains(second),
                "different action must never inherit missing slot");
            first.Key="tray:player:7";first.Identity.Owner=new IntPtr(26);
            items.Add(first);items.Add(wallpaper);
            string before=TrayPin.Signature();
            first.Icon=BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[4],4);
            DockChecks.Check(Widgets.Visible().ElementAt(2)==pin&&TrayPin.Resolve(pin)==first&&
                before!=TrayPin.Signature(),"relaunch and status change");
            TrayPin.Begin(second);TrayPin.End();
            DockChecks.Check(!TrayPin.Pinned(second.PinKey),"cancelled drag makes no changes");
            TrayPin.Pin(wallpaper.PinKey,1);
            Looks.Load();
            DockChecks.Check(Widgets.Visible().ElementAt(1)==wallpaper.PinKey&&
                !Widgets.Keys().Contains(wallpaper.PinKey)&&Widgets.Visible().ElementAt(3)==pin&&
                Widgets.OverflowItems().SequenceEqual(new[]{second}),"UID and GUID pins survive reload");
            Widgets.Enable(pin,false);
            DockChecks.Check(Widgets.OverflowItems().Contains(first)&&!Widgets.Visible().Contains(pin),
                "disabled pin still accessible");
            TrayPin.Pin(pin,1);
            items.Remove(first);first.Overflow=false;Shell.tray.Add(first);
            DockChecks.Check(Widgets.Visible().ElementAt(1)==pin&&Widgets.Visible().Count(k=>k==pin)==1&&
                !TrayPin.Resolve(pin).Overflow,"Explorer promotion keeps exactly one native action");
            TrayPin.Unpin(pin);TrayPin.Unpin(wallpaper.PinKey);
            DockChecks.Check(Widgets.Visible().SequenceEqual(original)&&Widgets.OverflowItems().Count==3&&
                Looks.data.pinnedTray.Count==0,"unpin restores overflow and initial order");
            Shell.NativeMode=true;
            Looks.Load();
            var editor=Looks.data;
            Looks.Load();
            Shell.tray.Add(new TrayItem{Key="tray:unverified"});
            DockChecks.Check(NativeTrayPlacement.Id(pin)==3735129547u&&!NativeTrayPlacement.Pin(first,999)&&
                !NativeTrayPlacement.Move(99,-1),"drag IDs and drop boundaries");
            DockChecks.Check(NativeTrayPlacement.Pin(first,1)&&NativeTray.Visible().ElementAt(1)==pin&&
                !NativeTrayPlacement.Pin(first,0),"hidden action becomes a unique native pin");
            DockChecks.Check(NativeTrayPlacement.Move(NativeTrayPlacement.Id(pin),original.Length+1)&&
                NativeTray.Visible().Last()==pin,"reorder through native bridge");
            var cache=System.IO.Path.Combine(Shell.Dir,"native-tray.json");
            DockChecks.Check(System.IO.File.ReadAllText(cache).Contains(pin)&&
                !System.IO.File.ReadAllText(cache).Contains("unverified"),"publish live identity only");
            // Simulate an editor loaded before a popup drag, then saving an unrelated setting.
            Looks.data=editor;LocalStudio.TrackTray(editor);Widgets.Enable("clock",false);
            Looks.Load();
            DockChecks.Check(!Widgets.Enabled("clock")&&NativeTray.Visible().Last()==pin&&
                TrayPin.Pinned(pin),"long-lived settings window preserves a new tray placement");
            DockChecks.Check(NativeTrayPlacement.Move(NativeTrayPlacement.Id(pin),-1)&&
                Widgets.OverflowItems().Contains(first)&&System.IO.File.ReadAllText(cache)=="[]",
                "return to popup refreshes native cache");
            first.Key="tray:player";
            DockChecks.Check(NativeTrayPlacement.Move(NativeTrayPlacement.Id(first.Key),-1)&&
                !NativeTray.Visible().Contains(first.Key)&&Widgets.OverflowItems().Contains(first),
                "a system-promoted icon can also return to overflow");
            DockChecks.Check(NativeTrayPlacement.Pin(first,0)&&NativeTray.Visible().First()==pin&&
                NativeTrayPlacement.Move(NativeTrayPlacement.Id(pin),-1)&&!NativeTray.Visible().Contains(first.Key),
                "promoted short key and persisted notification ID stay distinct");
            Console.WriteLine("PASS local and native tray drag, positions, UID/GUID, promotion, cache and overflow restoration");
        }finally{
            Shell.NativeMode=native;TrayPin.End();Looks.data=settings;Shell.tray=tray;hidden.SetValue(null,previous);
        }
    }
}
