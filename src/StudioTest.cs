using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;

// Development-only entry point. No production session, taskbar, credentials,
// generation calls, WebView profile, keyboard or pointer automation.
internal static class StudioTest
{
    static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Output=Path.Combine(Root,"tests");
    static readonly string LogFile=Path.Combine(Output,"studio-test.log");
    static readonly string ScriptPath=Path.Combine(Output,"StudioChecks.js");
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false);
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    static Application app;
    static bool started,ended,errors,verify;
    static readonly object mockLock=new object();
    static int mockActive,mockPeak,mockDone;
    static string isolatedRoot;
    static DispatcherTimer timeout;
    public static string Script { get {return File.ReadAllText(ScriptPath,Utf8);} }

    static void Log(string text){
        try{File.AppendAllText(LogFile,DateTime.Now.ToString("HH:mm:ss.fff")+" "+text+Environment.NewLine,Utf8);}
        catch{errors=true;}
    }
    public static void Error(string context,Exception ex=null){
        errors=true;
        Log("ERROR "+context+(ex==null?"":" "+ex.GetType().Name+" 0x"+ex.HResult.ToString("X8")));
    }
    public static bool Allowed(string method,string path){
        if(!Shell.StudioTesting||ended||isolatedRoot==null||Shell.Dir!=isolatedRoot)return false;
        if(method=="GET"&&!path.StartsWith("/native/",StringComparison.OrdinalIgnoreCase))return true;
        if(method=="POST"&&(path=="/native/snapshot"||path=="/native/focus"||path=="/native/state"))return true;
        if(verify&&method=="POST"&&(path=="/native/stage"||path=="/native/save"||path=="/native/bindStyle"||
            path=="/native/archive"||path=="/native/applyTheme"||path=="/native/make"))return true;
        Error("blocked test request "+method+" "+path);return false;
    }
    // This endpoint shares the production queue only. The worker never
    // consults generator settings, calls a model, or accesses the network.
    public static async Task<StudioResponse> MockMake(){
        if(!Allowed("POST","/native/make"))throw new InvalidOperationException("Offline verification only");
        return await LocalGenerator.WithSlot<StudioResponse>(async delegate{
            if(!Allowed("POST","/native/make"))throw new InvalidOperationException("Verification ended");
            int active;
            lock(mockLock){
                active=++mockActive;
                mockPeak=Math.Max(mockPeak,active);
            }
            try{
                await Task.Delay(400);
                int peak,completed;
                lock(mockLock){peak=mockPeak;completed=++mockDone;}
                var payload=new{mock=true,active,peak,completed,file="mock-"+completed,
                    options=new[]{"mock-a","mock-b","mock-c"}};
                return new StudioResponse{Status=200,Mime="application/json; charset=utf-8",
                    Body=Utf8.GetBytes(new JavaScriptSerializer().Serialize(payload))};
            }finally{lock(mockLock){mockActive--;}}
        },CancellationToken.None);
    }
    static void Stop(){
        if(ended)return;
        ended=true;
        if(timeout!=null)timeout.Stop();
        // Never dispose a WebView from an active WebView2 COM callback.
        app.Dispatcher.BeginInvoke(new Action(delegate{
            Log(errors?"FAIL":"PASS");
            app.Shutdown(errors?1:0);
        }));
    }
    public static void Fail(string message){Error(message);Stop();}
    static async void Open(object sender,StartupEventArgs e){
        try{
            // Snapshot reads the local application catalogue on its own STA.
            // Deliberately do not call DockApps.Get, tray automation or Looks.Load.
            StartCatalog.Snapshot();
            for(int i=0;i<120&&!StartCatalog.Ready;i++)await Task.Delay(125);
            if(ended)return;
            Log("catalogue ready="+StartCatalog.Ready+" items="+StartCatalog.Snapshot().Count);
            // The match page has no form without a saved theme. Seed just
            // the bundled system artwork under this run's fresh test root.
            var sample=new DockTheme{Name="本机图标 · 离线预览",Style="保留原有轮廓和颜色。"};
            foreach(var item in LocalStudio.Inventory()){
                if(item.Kind!="system")continue;
                sample.Icons.Add(new DockDesign{Key=item.Id,Title=item.Name,Description="",
                    Asset=LocalStudio.Store(LocalStudio.Original(item))});
            }
            if(sample.Icons.Count>=3)
                sample.Icons[0].Options=sample.Icons.GetRange(0,3).ConvertAll(icon=>icon.Asset).ToArray();
            if(sample.Icons.Count!=0)LocalStudio.Save(sample,true);
            Log("local fixture icons="+sample.Icons.Count);
            var window=new StudioBrowser("win"){
                ShowActivated=false,ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.Manual,
                Left=SystemParameters.VirtualScreenLeft-1750,Top=SystemParameters.VirtualScreenTop,
                Width=1360,Height=920
            };
            window.Closed+=delegate{if(!ended)Fail("unexpected window close");};
            window.Show();
        }catch(Exception ex){Error("window startup",ex);Stop();}
    }
    public static int Run(){
        if(!Shell.StudioTesting||!File.Exists(Path.Combine(Root,"build.ps1"))||!File.Exists(ScriptPath))return 2;
        try{
            var parent=Path.Combine(Root,"test-data");
            Guid run;
            string leaf=Path.GetFileName(Shell.Dir);
            if(!String.Equals(Path.GetDirectoryName(Path.GetFullPath(Shell.Dir)),Path.GetFullPath(parent),StringComparison.OrdinalIgnoreCase)
                ||!leaf.StartsWith("studio-",StringComparison.Ordinal)||!Guid.TryParseExact(leaf.Substring(7),"N",out run)
                ||Directory.Exists(Shell.Dir)||(Directory.Exists(parent)&&(File.GetAttributes(parent)&FileAttributes.ReparsePoint)!=0))return 2;
            Directory.CreateDirectory(Shell.Dir);
            isolatedRoot=Shell.Dir;
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Path.Combine(Shell.Dir,"webview2-profile"),EnvironmentVariableTarget.Process);
            File.WriteAllText(LogFile,"Isolated local WebView2 check "+DateTime.Now.ToString("s")+Environment.NewLine,Utf8);
            Log("test-data/"+Path.GetFileName(Shell.Dir));
            app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.DispatcherUnhandledException+=delegate(object sender,DispatcherUnhandledExceptionEventArgs e){
                e.Handled=true;Error("dispatcher",e.Exception);Stop();
            };
            timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(120)};
            timeout.Tick+=delegate{Fail("application timeout");};timeout.Start();
            app.Startup+=Open;
            return app.Run();
        }catch(Exception ex){Error("test startup",ex);return 2;}
    }
    public static async void Check(Func<string,Task<string>> evaluate,Func<Stream,Task> capture){
        if(started||ended||!Shell.StudioTesting)return;
        started=true;
        try{
            await Task.Delay(100);
            foreach(string step in new[]{"whole","match","gallery","verify"}){
                if(ended)return;
                verify=step=="verify";
                string probe="window.sunnyDockChecks && window.sunnyDockChecks('"+step+"')";
                bool ready=false;
                int polls=verify?225:60;
                for(int i=0;i<polls&&!ended;i++){
                    string reply=await evaluate(probe+".ready");
                    if(reply=="true"){ready=true;break;}
                    await Task.Delay(200);
                }
                if(ended)return;
                if(!ready)Error(step+" did not become ready");
                await Task.Delay(420);
                if(ended)return;
                string result=await evaluate(probe);
                Log(step+" "+result);
                var report=Json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(result);
                if(report==null||!report.ContainsKey("ok")||!Object.Equals(report["ok"],true))Error(step+" checks");
                if(verify)continue;
                using(var stream=new MemoryStream()){
                    await capture(stream);
                    if(ended)return;
                    if(stream.Length<4096)Error(step+" empty screenshot");
                    File.WriteAllBytes(Path.Combine(Output,"studio-"+step+".png"),stream.ToArray());
                    Log(step+" screenshot bytes="+stream.Length);
                }
            }
        }catch(Exception ex){if(!ended)Error("browser check",ex);}
        finally{verify=false;Stop();}
    }
}
