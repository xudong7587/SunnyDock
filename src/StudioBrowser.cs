using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

// This window owns an embedded application, not a general-purpose browser.
// Its HTTPS origin is virtual: only StudioApi can supply a network response.
public sealed class StudioBrowser : Window
{
    const string Origin="https://sunnydock.local/";
    static readonly string Libraries=Path.Combine(Path.GetDirectoryName(typeof(StudioBrowser).Assembly.Location),"webview2");
    readonly TextBlock status;
    readonly Grid layout=new Grid();
    string target;
    bool closed,failed;
    Action focus,release;

    // Keep the managed references in the nested host so the resolver is
    // installed before the CLR compiles any method that needs the SDK.
    static StudioBrowser()
    {
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs e){
            var name=new AssemblyName(e.Name);
            if(name.Name!="Microsoft.Web.WebView2.Core"&&name.Name!="Microsoft.Web.WebView2.Wpf")return null;
            if(name.Version!=new Version(1,0,2792,45))return null;
            return Assembly.LoadFrom(Path.Combine(Libraries,name.Name+".dll"));
        };
    }
    public StudioBrowser(string initialKey)
    {
        Title="SunnyDock 主题工作室";Icon=Settings.Logo;
        target=initialKey??"";
        Rect area=SystemParameters.WorkArea;
        Width=Math.Min(1560,area.Width*.94);Height=Math.Min(1024,area.Height*.94);
        MinWidth=Math.Min(920,Width);MinHeight=Math.Min(590,Height);
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Background=new SolidColorBrush(Color.FromRgb(248,248,250));
        status=new TextBlock{Text="正在打开主题工作室…",FontSize=15,
            Foreground=new SolidColorBrush(Color.FromRgb(78,81,88)),TextWrapping=TextWrapping.Wrap,
            Margin=new Thickness(30),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        layout.Children.Add(status);Content=layout;
        Loaded+=Open;
        Closed+=delegate{closed=true;DisposeView();};
    }
    async void Open(object sender,RoutedEventArgs args)
    {
        Loaded-=Open;
        try {await Host.Start(this);}
        catch(Exception ex){
            if(Shell.StudioTesting)StudioTest.Error("initialization",ex);
            Fail("无法加载主题工作室。请检查 Microsoft Edge WebView2 运行时和 SunnyDock 安装文件。");
        }
    }
    public void FocusTarget(string key)
    {
        if(closed||failed)return;
        target=key??"";
        if(focus!=null)focus();
    }
    void DisposeView()
    {
        focus=null;
        var cleanup=release;release=null;
        if(cleanup!=null)try{cleanup();}catch{}
    }
    void Fail(string message)
    {
        if(closed||failed)return;
        failed=true;
        status.Text=message;
        if(Shell.StudioTesting)StudioTest.Fail(message);
        // Dispose after leaving the WebView callback, never during delivery.
        Dispatcher.BeginInvoke(new Action(DisposeView));
    }
    static bool Local(string address)
    {
        Uri uri;
        return Uri.TryCreate(address,UriKind.Absolute,out uri)&&uri.Scheme==Uri.UriSchemeHttps&&
            uri.IsDefaultPort&&uri.UserInfo.Length==0&&String.Equals(uri.Host,"sunnydock.local",StringComparison.OrdinalIgnoreCase);
    }
    static string Profile()
    {
        return Path.Combine(Shell.Dir,"webview2-profile");
    }

    sealed class Host
    {
        const string Headers="Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n"+
            "Referrer-Policy: no-referrer\r\nX-DNS-Prefetch-Control: off\r\n"+
            "Content-Security-Policy: default-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'none'; "+
            "script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; "+
            "font-src 'self' data:; connect-src 'self'; worker-src 'none'; object-src 'none'";
        const int BodyLimit=32*1024*1024;
        static bool loaderSet;
        readonly StudioBrowser owner;
        readonly WebView2 view;
        CoreWebView2 core;
        bool ready,configuring;
        Host(StudioBrowser window)
        {
            owner=window;
            view=new WebView2{AllowExternalDrop=false};
            owner.release=delegate{ready=false;owner.layout.Children.Remove(view);view.Dispose();};
            owner.layout.Children.Add(view);
        }
        public static async Task Start(StudioBrowser owner)
        {
            if(!loaderSet){
                CoreWebView2Environment.SetLoaderDllFolderPath(Libraries);
                loaderSet=true;
            }
            string path=Profile();Directory.CreateDirectory(path);
            var options=new CoreWebView2EnvironmentOptions();
            options.AdditionalBrowserArguments="--disable-background-networking --host-resolver-rules=\"MAP * ~NOTFOUND\"";
            if(Shell.StudioTesting)options.AdditionalBrowserArguments+=" --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --disable-background-timer-throttling --disable-features=CalculateNativeWinOcclusion --disable-sync --no-first-run";
            var environment=await CoreWebView2Environment.CreateAsync(null,path,options);
            if(Shell.StudioTesting&&!String.Equals(Path.GetFullPath(environment.UserDataFolder).TrimEnd('\\'),Path.GetFullPath(path).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected test profile");
            if(owner.closed)return;
            var host=new Host(owner);
            await host.view.EnsureCoreWebView2Async(environment);
            if(!owner.closed)await host.Initialize();
        }
        async Task Initialize()
        {
            core=view.CoreWebView2;
            var settings=core.Settings;
            settings.AreHostObjectsAllowed=false;settings.AreDevToolsEnabled=false;
            settings.AreDefaultContextMenusEnabled=false;settings.AreBrowserAcceleratorKeysEnabled=false;
            settings.IsStatusBarEnabled=false;settings.IsBuiltInErrorPageEnabled=false;
            settings.IsGeneralAutofillEnabled=false;settings.IsPasswordAutosaveEnabled=false;
            settings.AreDefaultScriptDialogsEnabled=!Shell.StudioTesting;settings.IsWebMessageEnabled=true;
            if(Shell.StudioTesting)core.ScriptDialogOpening+=(s,e)=>StudioTest.Error("unexpected script dialog");
            core.NewWindowRequested+=(s,e)=>e.Handled=true;
            core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
            core.DownloadStarting+=(s,e)=>e.Cancel=true;
            core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.FrameNavigationStarting+=(s,e)=>e.Cancel=true;
            core.NavigationStarting+=(s,e)=>{
                if(!Local(e.Uri)){e.Cancel=true;return;}
                ready=false;
            };
            core.NavigationCompleted+=(s,e)=>{
                if(owner.closed||owner.failed)return;
                if(!e.IsSuccess){
                    if(e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                        owner.Fail("无法打开本机工作室页面，请关闭窗口后重试。");
                    return;
                }
                if(!Local(core.Source))return;
                ready=true;PostFocus();
                if(Shell.StudioTesting)StudioTest.Check(
                    script=>core.ExecuteScriptAsync(script),
                    stream=>core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream));
            };
            core.ProcessFailed+=(s,e)=>{
                if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited||
                   e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)
                    owner.Fail("工作室页面已停止运行。请关闭此窗口，重新打开主题工作室。");
            };
            if(!Shell.StudioTesting)core.WebMessageReceived+=Receive;
            core.WebResourceRequested+=Resource;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            owner.focus=PostFocus;
            if(Shell.StudioTesting)await core.AddScriptToExecuteOnDocumentCreatedAsync(StudioTest.Script);
            if(!owner.closed)core.Navigate(Origin);
        }
        void PostFocus()
        {
            if(!ready||owner.closed||owner.failed)return;
            try {
                if(Local(core.Source))core.PostWebMessageAsJson(new JavaScriptSerializer().Serialize(new{focus=owner.target}));
            }catch{owner.Fail("工作室页面未响应，请关闭此窗口后重试。");}
        }
        void Receive(object sender,CoreWebView2WebMessageReceivedEventArgs e)
        {
            if(owner.closed||owner.failed||configuring||!Local(e.Source))return;
            try {if(e.TryGetWebMessageAsString()!="configure")return;}catch{return;}
            configuring=true;
            // Do not start a nested WPF modal loop during a COM callback.
            owner.Dispatcher.BeginInvoke(new Action(delegate{
                try {if(!owner.closed&&!owner.failed&&Local(core.Source))Workshop.ConfigureFor(owner);}
                catch{if(!owner.closed)MessageBox.Show(owner,"无法打开图像服务设置。","SunnyDock");}
                finally{configuring=false;}
            }));
        }
        static byte[] ReadBody(Stream stream)
        {
            if(stream==null)return new byte[0];
            if(stream.CanSeek)stream.Position=0;
            using(var memory=new MemoryStream()){
                var block=new byte[32768];int count;
                while((count=stream.Read(block,0,block.Length))!=0){
                    if(memory.Length+count>BodyLimit)throw new InvalidDataException();
                    memory.Write(block,0,count);
                }
                return memory.ToArray();
            }
        }
        CoreWebView2WebResourceResponse Response(int status,string mime,byte[] bytes)
        {
            if(String.IsNullOrEmpty(mime)||mime.IndexOfAny(new[]{'\r','\n'})>=0)mime="application/octet-stream";
            var content=new MemoryStream(bytes??new byte[0],false);
            // WebView reads the response stream after this event returns.
            return core.Environment.CreateWebResourceResponse(content,status,status<400?"OK":"Error",
                "Content-Type: "+mime+"\r\n"+Headers);
        }
        CoreWebView2WebResourceResponse Error(int status,string text)
        {
            return Response(status,"application/json; charset=utf-8",Encoding.UTF8.GetBytes(
                new JavaScriptSerializer().Serialize(new{error=text})));
        }
        async void Resource(object sender,CoreWebView2WebResourceRequestedEventArgs e)
        {
            CoreWebView2Deferral defer=null;
            try {
                var request=e.Request;
                string address=request.Uri;
                if((e.ResourceContext==CoreWebView2WebResourceContext.Image||e.ResourceContext==CoreWebView2WebResourceContext.Font)&&
                   (address.StartsWith("data:",StringComparison.OrdinalIgnoreCase)||address.StartsWith("blob:"+Origin,StringComparison.OrdinalIgnoreCase)))return;
                if(!Local(address)||owner.closed||owner.failed){e.Response=Error(403,"工作室仅允许访问本机资源。");return;}
                if(Shell.StudioTesting&&!StudioTest.Allowed(request.Method,new Uri(address).AbsolutePath)){
                    e.Response=Error(403,"离线测试只允许读取本机数据。");return;
                }
                defer=e.GetDeferral();
                byte[] body;
                try{body=ReadBody(request.Content);}
                catch(InvalidDataException){e.Response=Error(413,"数据过大。");return;}
                // WebView and StudioApi both start on the WPF dispatcher.
                var result=Shell.StudioTesting&&request.Method=="POST"&&new Uri(address).AbsolutePath=="/native/make"
                    ?await StudioTest.MockMake()
                    :await StudioApi.Handle(request.Method,new Uri(address).PathAndQuery,body);
                if(Shell.StudioTesting&&result.Status>=400)StudioTest.Error("local HTTP "+result.Status+" "+new Uri(address).AbsolutePath);
                if(!owner.closed&&!owner.failed)e.Response=Response(result.Status,result.Mime,result.Body);
            }catch(Exception ex){
                if(Shell.StudioTesting)StudioTest.Error("local resource",ex);
                try{e.Response=Error(500,"本机工作室处理请求失败。");}catch{}
            }finally{
                if(defer!=null)try{defer.Complete();}catch{}
            }
        }
    }
}
