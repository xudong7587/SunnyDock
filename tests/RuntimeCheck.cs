using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using Screen=System.Windows.Forms.Screen;

// Optional local smoke test under the real window list, tray and wallpaper.
// No mutex, hotkeys, watchdog, quota requests or taskbar visibility changes.
internal static class RuntimeCheck {
    internal static int Run(){
        if(!Shell.StudioTesting)return 2;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async delegate{
            try{await Measure();app.Shutdown(0);}
            catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
        };
        return app.Run();
    }
    static async Task Measure(){
        string folder=Path.Combine(Shell.Dir,"icons");
        Directory.CreateDirectory(folder);
        foreach(string path in Directory.GetFiles("icons","*.png"))File.Copy(path,Path.Combine(folder,Path.GetFileName(path)));
        Looks.Load();
        Looks.data.art=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,string>>(
            File.ReadAllText(Path.Combine("icons","index.json")));
        Looks.data.scale=163;Looks.data.spacing=6;
        var startup=Stopwatch.StartNew();
        Shell.Refresh();Shell.UpdateTray();
        foreach(var screen in Screen.AllScreens){
            var dock=new Dock(screen){ShowActivated=false,Topmost=false,IsHitTestVisible=false};
            ((UIElement)dock.Content).Opacity=0;
            Shell.views.Add(dock);
            dock.Show();dock.Position();dock.Populate();
        }
        Console.WriteLine("Transparent Dock windows ready in {0} ms ({1} screens)",startup.ElapsedMilliseconds,Shell.views.Count);
        StartCatalog.Snapshot();SunnyStart.Preload();
        var refresh=Shell.Repeat(1400,Shell.Refresh);
        await Task.Delay(10000);
        DockChecks.Check(Shell.apps.Count>0&&Shell.apps.All(a=>a.Icon==null||a.Icon.IsFrozen),"application scan");
        using(var p=Process.GetCurrentProcess()){
            var cpu=p.TotalProcessorTime;
            int handles=p.HandleCount,gen2=GC.CollectionCount(2);
            long working=p.WorkingSet64;
            var sw=Stopwatch.StartNew();
            Shell.UpdateTray();
            await Task.Delay(15000);
            p.Refresh();
            Console.WriteLine("Apps {0}, tray {1}, mean CPU {2:F2}% of {3} logical processors, working set {4:F1}->{5:F1} MiB, handles {6}->{7}, Gen2 {8}",
                Shell.apps.Count,Shell.tray.Count,(p.TotalProcessorTime-cpu).TotalMilliseconds*100/sw.ElapsedMilliseconds/Environment.ProcessorCount,
                Environment.ProcessorCount,working/1048576d,p.WorkingSet64/1048576d,handles,p.HandleCount,GC.CollectionCount(2)-gen2);
        }
        refresh.Stop();
        foreach(var dock in Shell.views)dock.Close();
        Console.WriteLine("PASS isolated application/tray and rendering smoke test");
    }
}
