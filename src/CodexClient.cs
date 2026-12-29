using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Each operation owns a short-lived local stdio server. Only Codex manages
// the widget's credentials. No CLI diagnostics or browser URLs go to the UI.
internal static class CodexClient {
    internal sealed class Failure:Exception {
        internal readonly bool LoginRequired;
        internal Failure(string message,bool loginRequired=false):base(message){LoginRequired=loginRequired;}
    }
    static string Executable(){
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(!String.IsNullOrEmpty(local)){
            string root=Path.Combine(local,@"OpenAI\Codex\bin");
            if(Directory.Exists(root)){
                var files=Directory.GetFiles(root,"codex.exe",SearchOption.AllDirectories);
                Array.Sort(files,(a,b)=>File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
                if(files.Length!=0)return files[0];
            }
        }
        // Resolve the native executable directly. Never launch a command
        // wrapper or search the working directory for a matching program.
        string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string programs=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach(var root in new[]{String.IsNullOrEmpty(roaming)?null:Path.Combine(roaming,"npm"),
                                  String.IsNullOrEmpty(programs)?null:Path.Combine(programs,"nodejs")}){
            if(root==null)continue;
            string packages=Path.Combine(root,@"node_modules\@openai");
            foreach(var name in new[]{@"codex\node_modules\@openai\codex-win32-x64","codex-win32-x64","codex"}){
                string file=Path.Combine(packages,name,@"vendor\x86_64-pc-windows-msvc\codex\codex.exe");
                if(File.Exists(file))return file;
            }
        }
        throw new Failure("未找到 Codex，请先安装官方客户端或命令行工具");
    }
    static ProcessStartInfo Server(){
        string exe=Executable();
        string home=Path.Combine(Shell.Dir,"codex-widget");
        var dir=Directory.CreateDirectory(home);
        if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new Failure("无法使用小组件的独立账户目录");
        var si=new ProcessStartInfo(exe,"-c cli_auth_credentials_store=\\\"file\\\" app-server"){
            WorkingDirectory=dir.FullName,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        si.EnvironmentVariables["CODEX_HOME"]=dir.FullName;
        foreach(string key in new[]{"OPENAI_API_KEY","CODEX_API_KEY","CODEX_ACCESS_TOKEN","OPENAI_BASE_URL",
            "CODEX_CHATGPT_BASE_URL","CHATGPT_ACCOUNT_ID","CODEX_APP_SERVER_URL"})
            si.EnvironmentVariables.Remove(key);
        return si;
    }
    internal static Map Query(string action,CancellationToken token,Action waiting){
        if(Shell.StudioTesting)throw new Failure("测试模式下不连接 Codex");
        if(action!="read"&&action!="limits"&&action!="login"&&action!="logout")throw new Failure("不支持的账户操作");
        try{
            using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent())
            using(var exclusive=new Mutex(false,@"Local\SunnyDock.CodexWidget."+identity.User.Value)){
                // The settings process and native poller use the same isolated
                // Codex profile. Do not start overlapping app servers.
                try{if(!exclusive.WaitOne(action=="limits"?0:4500))throw new Failure("正在处理其他账户操作");}
                catch(AbandonedMutexException){}
                try{return Invoke(action,token,waiting);}
                finally{exclusive.ReleaseMutex();}
            }
        }catch(Failure){throw;}
        catch(OperationCanceledException){throw new Failure("操作已取消");}
        catch{throw new Failure("无法连接 Codex，请稍后重试");}
    }
    static Map Invoke(string action,CancellationToken token,Action waiting){
        var info=Server();
        token.ThrowIfCancellationRequested();
        using(var p=Process.Start(info)){
            if(p==null)throw new Failure("无法启动 Codex");
            try{
                p.ErrorDataReceived+=delegate{};
                p.BeginErrorReadLine();
                return new Connection(p,token).Run(action,waiting);
            }finally{
                try{p.StandardInput.Close();}catch{}
                try{if(!p.WaitForExit(750)){p.Kill();p.WaitForExit(500);}}catch{}
            }
        }
    }
    static object Get(Map map,string key){
        object value;
        return map!=null&&map.TryGetValue(key,out value)?value:null;
    }
    internal static bool RetryRead(string method,string error){
        if(method!="account/read"&&method!="account/rateLimits/read")return false;
        if(String.IsNullOrEmpty(error))return false;
        foreach(var reason in new[]{"error sending request","connection reset","timed out","temporarily unavailable","502 Bad Gateway","503 Service Unavailable","504 Gateway Timeout"})
            if(error.IndexOf(reason,StringComparison.OrdinalIgnoreCase)>=0)return true;
        return false;
    }
    sealed class Connection {
        readonly Process process;
        readonly CancellationToken token;
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        int sequence;
        internal Connection(Process p,CancellationToken cancellation){process=p;token=cancellation;}
        void Write(object packet){
            token.ThrowIfCancellationRequested();
            if(!process.StandardInput.WriteLineAsync(json.Serialize(packet)).Wait(1500,token))
                throw new Failure("Codex 连接超时");
        }
        Map Receive(int timeout,Func<Map,bool> matches){
            var clock=Stopwatch.StartNew();
            while(clock.ElapsedMilliseconds<timeout){
                token.ThrowIfCancellationRequested();
                var line=process.StandardOutput.ReadLineAsync();
                int left=Math.Max(1,timeout-(int)clock.ElapsedMilliseconds);
                if(!line.Wait(left,token))break;
                if(line.Result==null)throw new Failure("Codex 已断开连接");
                if(String.IsNullOrWhiteSpace(line.Result))continue;
                var packet=json.Deserialize<Map>(line.Result);
                if(packet!=null&&matches(packet))return packet;
            }
            throw new Failure(timeout>30000?"登录已超时，请重试":"Codex 响应超时");
        }
        Map Call(string method,object args,string message,bool retry=true){
            int id=++sequence;
            if(args==null)Write(new{id=id,method=method});
            else Write(new{id=id,method=method,@params=args});
            string expected=id.ToString(CultureInfo.InvariantCulture);
            var reply=Receive(10000,p=>Convert.ToString(Get(p,"id"),CultureInfo.InvariantCulture)==expected);
            if(Get(reply,"error")!=null||!reply.ContainsKey("result")){
                var reason=Get(Get(reply,"error") as Map,"message") as string;
                // Only retry completed, read-only requests. A timed-out
                // ReadLineAsync may still own stdout and cannot be reused.
                if(RetryRead(method,reason)){
                    if(!retry)throw new Failure("网络暂时不可用，将自动重试");
                    if(token.WaitHandle.WaitOne(850))token.ThrowIfCancellationRequested();
                    return Call(method,args,message,false);
                }
                if(reason!=null&&(reason.IndexOf("401 Unauthorized",StringComparison.OrdinalIgnoreCase)>=0||
                    reason.IndexOf("login required",StringComparison.OrdinalIgnoreCase)>=0||
                    reason.IndexOf("not logged in",StringComparison.OrdinalIgnoreCase)>=0||
                    reason.IndexOf("requires ChatGPT authentication",StringComparison.OrdinalIgnoreCase)>=0))
                    throw new Failure("登录已过期，请重新绑定",true);
                throw new Failure(message);
            }
            var result=reply["result"] as Map;
            if(result==null&&method!="account/logout")throw new Failure(message);
            return result;
        }
        void Login(Action waiting){
            var start=Call("account/login/start",new{type="chatgpt"},"无法开始登录，请更新 Codex 后重试");
            string loginId=Get(start,"loginId") as string;
            if(String.IsNullOrWhiteSpace(loginId))throw new Failure("未收到登录请求编号");
            bool completed=false;
            try{
                Uri url;
                if(!Uri.TryCreate(Get(start,"authUrl") as string,UriKind.Absolute,out url)
                    ||url.Scheme!=Uri.UriSchemeHttps||!url.IsDefaultPort||url.UserInfo.Length!=0
                    ||(url.Host!="auth.openai.com"&&url.Host!="auth.chatgpt.com"&&url.Host!="chatgpt.com"))
                    throw new Failure("登录地址无效，请更新 Codex 后重试");
                token.ThrowIfCancellationRequested();
                try{using(Process.Start(new ProcessStartInfo(url.AbsoluteUri){UseShellExecute=true})){}}
                catch{throw new Failure("无法打开系统浏览器");}
                if(waiting!=null)waiting();
                var notice=Receive(180000,p=>
                    (Get(p,"method") as string)=="account/login/completed"&&
                    (Get(Get(p,"params") as Map,"loginId") as string)==loginId);
                completed=true;
                if(!Object.Equals(Get(Get(notice,"params") as Map,"success"),true))
                    throw new Failure("登录未完成，请重试");
            }finally{
                // The original cancellation token may already be signalled.
                // Give Codex a bounded opportunity to close its OAuth listener.
                if(!completed)try{
                    var cancel=new{id=++sequence,method="account/login/cancel",@params=new{loginId=loginId}};
                    process.StandardInput.WriteLineAsync(json.Serialize(cancel)).Wait(400);
                }catch{}
            }
        }
        internal Map Run(string action,Action waiting){
            process.StandardInput.AutoFlush=true;
            Call("initialize",new{clientInfo=new{name="sunny-dock-quota",version="1.0"}},"无法初始化 Codex");
            Write(new{method="initialized"});
            if(action=="logout"){
                Call("account/logout",null,"退出登录失败，请重试");
                return new Map();
            }
            // Reading limits already requires the bound account. A separate
            // profile lookup must never gate or discard a successful refresh.
            if(action=="limits"||action=="read"){
                var limits=Call("account/rateLimits/read",null,"暂时无法读取额度，将自动重试");
                if(action=="read"){
                    try{
                        var profile=Call("account/read",new{refreshToken=false},"无法读取登录状态",false);
                        limits["account"]=Get(profile,"account");
                    }catch(Failure){token.ThrowIfCancellationRequested();}
                }
                return limits;
            }
            if(action=="login")Login(waiting);
            var status=Call("account/read",new{refreshToken=false},"无法读取登录状态");
            var account=Get(status,"account") as Map;
            Map result=new Map();
            if(account!=null){
                try{result=Call("account/rateLimits/read",null,"暂时无法读取额度");}
                catch(Failure){
                    token.ThrowIfCancellationRequested();
                    // A successful login must remain bound even if the first
                    // quota fetch fails. A regular read must report failure.
                }
            }
            token.ThrowIfCancellationRequested();
            result["account"]=account;
            return result;
        }
    }
}
