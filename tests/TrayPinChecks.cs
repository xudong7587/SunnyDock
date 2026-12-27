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
            Console.WriteLine("PASS local tray drag, pin positions, UID/GUID, status, promotion and overflow restoration");
        }finally{
            TrayPin.End();Looks.data=settings;Shell.tray=tray;hidden.SetValue(null,previous);
        }
    }
}
