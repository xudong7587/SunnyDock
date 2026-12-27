using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;

// The installer writes into the current user's existing Studio library.
// Only its fixed-size theme identifier crosses the process boundary.
internal sealed class ThemeActivation : IDisposable {
    static readonly string PipeName=Name();
    readonly Dispatcher ui;
    volatile NamedPipeServerStream pending;
    volatile bool closed;
    static string Name(){
        using(var process=Process.GetCurrentProcess())
        using(var identity=WindowsIdentity.GetCurrent())
            return "SunnyDock.Theme."+identity.User.Value+"."+process.SessionId+
                (Shell.StudioTesting?"."+Path.GetFileName(Shell.Dir):"");
    }
    internal static bool Valid(string id){
        return id!=null&&id.Length==64&&Regex.IsMatch(id,@"\A[0-9a-f]{64}\z");
    }
    internal static bool Parse(string[] args,out string id){
        id=null;
        if(!Array.Exists(args,a=>String.Equals(a,"/applyTheme",StringComparison.OrdinalIgnoreCase)))return true;
        if(args.Length!=2||!Valid(args[1]))return false;
        id=args[1];return true;
    }
    internal static bool Forward(string id){
        if(!Valid(id))return false;
        try{
            using(var pipe=new NamedPipeClientStream(".",PipeName,PipeDirection.InOut,
                PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
                pipe.Connect(5000);
                byte[] bytes=Encoding.ASCII.GetBytes(id),reply=new byte[1];
                pipe.Write(bytes,0,bytes.Length);
                var read=pipe.ReadAsync(reply,0,1);
                return read.Wait(12000)&&read.Result==1&&reply[0]==1;
            }
        }catch(Exception e){Shell.Log("Theme request: "+e.GetType().Name);return false;}
    }
    internal ThemeActivation(Dispatcher dispatcher){
        ui=dispatcher;
        Listen();
    }
    public void Dispose(){
        closed=true;
        var pipe=pending;
        if(pipe!=null)pipe.Dispose();
    }
    async void Listen(){
        try{
            var acl=new PipeSecurity();
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            using(var identity=WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new PipeAccessRule(identity.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            while(!closed){
                using(var pipe=new NamedPipeServerStream(PipeName,PipeDirection.InOut,1,
                    PipeTransmissionMode.Message,PipeOptions.Asynchronous,128,128,acl)){
                    pending=pipe;
                    if(closed)return;
                    await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                    try{
                        var bytes=new byte[65];
                        var read=pipe.ReadAsync(bytes,0,bytes.Length);
                        if(await Task.WhenAny(read,Task.Delay(2000)).ConfigureAwait(false)!=read)continue;
                        bool ok=false;
                        if(await read.ConfigureAwait(false)==64&&pipe.IsMessageComplete){
                            var id=Encoding.ASCII.GetString(bytes,0,64);
                            if(Valid(id)&&!closed)
                                ok=await ui.InvokeAsync(()=>ApplyAsync(id)).Task.Unwrap().ConfigureAwait(false);
                        }
                        await pipe.WriteAsync(new byte[]{(byte)(ok?1:0)},0,1).ConfigureAwait(false);
                    }catch(IOException){} // Sender exited before receiving the reply.
                }
            }
        }catch(Exception e){if(!closed)Shell.Log("Theme listener: "+e.GetType().Name);}
    }
    internal async Task<bool> ApplyAsync(string id){
        try{
            // Use the same bounded catalog warm-up as Studio on a cold launch.
            if(!Shell.StudioTesting){
                for(int i=0;i<100&&!closed&&(!StartCatalog.Ready||SunnyStart.LoadingPrograms);i++)
                    await Task.Delay(65);
            }
            if(closed||Shell.Quitting)return false;
            int count=LocalStudio.ApplyInstalledTheme(id);
            Shell.Log("Installed theme matched="+count);
            return count>0;
        }catch(Exception e){Shell.Log("Theme activation: "+e.GetType().Name);return false;}
    }
}

public static partial class LocalStudio {
    static void CheckInstalledPath(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("主题文件不能使用链接。");
    }
    internal static DockTheme InstalledTheme(string id){
        if(!ThemeActivation.Valid(id))throw new InvalidDataException("主题编号无效。");
        string file=Path.Combine(Series,id+".json");
        CheckInstalledPath(Root);CheckInstalledPath(Series);CheckInstalledPath(file);
        if(new FileInfo(file).Length>16777216)throw new InvalidDataException("主题过大。");
        var theme=Read(file);
        if(theme==null||theme.Icons==null||SeriesPath(theme.Name)!=file)
            throw new InvalidDataException("主题编号不符。");
        return theme;
    }
    internal static int ApplyInstalledTheme(string id){
        var theme=InstalledTheme(id);
        CheckInstalledPath(Files);
        foreach(var icon in theme.Icons)
            if(icon!=null&&!String.IsNullOrEmpty(icon.Asset))CheckInstalledPath(AssetPath(icon.Asset));
        if(!Shell.StudioTesting)Observe();
        int count=Apply(theme);
        if(window!=null)window.FocusTarget("installed-theme:"+id);
        return count;
    }
}
