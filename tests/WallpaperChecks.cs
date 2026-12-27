using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class WallpaperChecks {
    internal static void Run(){
        DockChecks.Check(Shell.StudioTesting&&Shell.views.Count==0,"isolated tray fixture");
        var hidden=typeof(DockTray).GetField("hidden",BindingFlags.Static|BindingFlags.NonPublic);
        var previous=hidden.GetValue(null);
        var tray=Shell.tray;
        var settings=Looks.data;
        try{
            Looks.data=new Looks();
            Looks.data.ResetLayout();
            DockChecks.Check(!Looks.data.rightOrder.Any(Widgets.IsWallpaper),"no wallpaper in default layout");
            var primary=new TrayItem{Key="tray:wallpaper32:17",Name="Wallpaper Engine",
                Identity=new DockTray.Identity{Size=1,Id=17},Executable=@"c:\fixture\wallpaper32.exe"};
            var other=new TrayItem{Key="tray:wallpaper32:29",Overflow=true};
            var guid=new TrayItem{Key="tray:wallpaper64:2dbffe8b67424bd1b0cd4790cbdb0293"};
            var uia=new TrayItem{Key="tray:Wallpaper Engine"};
            var normal=new TrayItem{Key="tray:wallpaper-helper"};
            var hiddenApp=new TrayItem{Key="tray:other",Overflow=true};
            hidden.SetValue(null,new List<TrayItem>{other,hiddenApp});
            Shell.tray=new List<TrayItem>{primary,guid,uia,normal,new TrayItem{Key=other.Key}};
            Looks.data.rightOrder.Insert(0,primary.Key);
            Looks.data.hiddenWidgets.Add(primary.Key);
            Looks.data.widgetThemes[primary.BaseKey]=false;
            var ids=Widgets.Keys().ToList();
            DockChecks.Check(!ids.Any(Widgets.IsWallpaper)&&ids.Contains(normal.Key)&&
                !Widgets.IsButton(primary.Key)&&!Widgets.IsButton(guid.Key)&&!Widgets.IsButton(uia.Key),
                "software tray icons stay out of widget settings");
            var popup=Widgets.OverflowItems();
            DockChecks.Check(popup.Count==5&&new[]{other,hiddenApp,primary,guid,uia}.All(popup.Contains)&&
                other.Overflow&&!primary.Overflow&&primary.Identity.Id==17,"one popup action per full native identity");

            var pixels=new byte[32*32*4];
            for(int i=0;i<pixels.Length;i+=4){pixels[i]=87;pixels[i+2]=142;pixels[i+3]=255;}
            var source=BitmapSource.Create(32,32,96,96,PixelFormats.Bgra32,null,pixels,128);
            source.Freeze();
            DockChecks.Check(LocalStudio.Original(new LocalStudio.Item{Id=primary.BaseKey,Source=source})==source,
                "studio retains the software tray original");
            string image=LocalStudio.Store(source);
            LocalStudio.Assign(primary.Key,image);
            DockChecks.Check(Widgets.Theme(primary.Key)!=null&&Widgets.Theme(other.Key)==null&&
                !Looks.data.widgetThemes.ContainsKey(primary.Key),"individual software tray assignment");
            LocalStudio.Assign(primary.Key,null);
            DockChecks.Check(Widgets.Theme(primary.Key)==null,"restore software tray original");
            Looks.data.art[primary.Executable]=image;
            DockChecks.Check(Widgets.Theme(primary.Key)==IconStore.Get(primary.Executable),"inherit application art");
            Looks.data.widgetThemes["cw"]=true;
            LocalStudio.Assign("cw",image);
            DockChecks.Check(!Looks.data.art.ContainsKey("cw")&&!Widgets.Follow("cw"),"live quota rejects artwork");
            Looks.data.art["cw"]=image;
            DockChecks.Check(Widgets.Theme("cw")==null,"ignore legacy quota art");
            Console.WriteLine("PASS software tray actions, original and themed art, live quota");
        }finally{
            Looks.data=settings;
            Shell.tray=tray;
            hidden.SetValue(null,previous);
        }
    }
}
