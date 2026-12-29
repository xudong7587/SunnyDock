using System;
using System.Linq;

public static partial class DockTray {
    internal static bool SystemFlyoutVisible(){return IsWindowVisible(OverflowHost());}
    internal static void CheckMenuMapping(){
        string[] tips={"Desk","Meter 30%",null};
        string[] live={"Desk","Meter 70%","Mail"};
        DockChecks.Check(ButtonIndex(tips,live,1,true)==1,"live status text can change");
        DockChecks.Check(ButtonIndex(tips,live,1,false)==-1,"missing order refuses a partial name");
        DockChecks.Check(ButtonIndex(tips,new[]{"Desk","Mail"},1,true)==-1,"no shifted neighbors");
        DockChecks.Check(ButtonIndex(tips,new[]{"Mail","Meter 30%","Desk"},0,true)==2,"unique exact match");
        DockChecks.Check(ButtonIndex(tips,new[]{"Mail","Meter 70%","Desk"},1,true)==-1,"contradictory order");
        DockChecks.Check(ButtonIndex(new[]{"Desk","Desk"},new[]{"Desk"},1,false)==-1,"ambiguous tip");
        DockChecks.Check(ButtonIndex(tips,new[]{"Desk","Desk"},0,false)==-1,"ambiguous live name");
        Console.WriteLine("PASS tray identity, dynamic tooltip and ambiguous positions");
    }
    // Explicit, non-invoking inventory check. Print counts only.
    internal static void ProbeMap(){
        try{
            var tray=Get(false).Concat(Hidden).ToList();
            var loop=worker.Value.GetAwaiter().GetResult();
            int count=loop.Invoke<int>(delegate{return tray.Count(item=>ResolveMenu(item)!=null);});
            Console.WriteLine("resolved="+count+"/"+tray.Count+" visible="+SystemFlyoutVisible());
        }finally{Stop();}
    }
}
