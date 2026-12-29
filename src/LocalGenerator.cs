using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// One explicit user action sends one image request. No retries, redirects,
// automatic uploads of the catalogue or persistence of the server response.
public static class LocalGenerator
{
    internal const int MaxConcurrent=10;
    static readonly SemaphoreSlim slots=new SemaphoreSlim(MaxConcurrent,MaxConcurrent);
    // The batch, the matching page and individual retries share this limit.
    internal static async Task<T> WithSlot<T>(Func<Task<T>> task,CancellationToken cancel)
    {
        await slots.WaitAsync(cancel).ConfigureAwait(false);
        try{
            cancel.ThrowIfCancellationRequested();
            return await task().ConfigureAwait(false);
        }finally{slots.Release();}
    }
    const string DefaultModel="gpt-image-2.5-flare", Size="1920x640";
    const int Limit=24*1024*1024, Side=512;
    static readonly string KeyPath=Path.Combine(Shell.Dir,"generator.key");
    static readonly string ModelPath=Path.Combine(Shell.Dir,"generator.model");
    static readonly object gate=new object();
    static readonly Encoding Utf8=new UTF8Encoding(false);

    static bool ValidKey(string value)
    {
        if(String.IsNullOrEmpty(value)||value.Length>4096)return false;
        foreach(char c in value)if(c<'!'||c>'~')return false;
        return true;
    }
    internal const int MaxKeys=64;
    const string EnvironmentName="OPENAI_API_KEY", EnvironmentId="env";
    // Legacy plaintext was a printable ASCII token. A NUL and version tag
    // unambiguously identify the new payload *inside* the DPAPI envelope.
    const string Header="\0SunnyDock.Keys.v2\n";
    const string Unreadable="无法读取本机图像服务设置，请确认当前 Windows 账户及配置文件。未切换其他密钥。";
    internal sealed class KeyInfo {
        public string id,name;
        public bool environment;
    }
    internal sealed class GeneratorSettings {
        public string model=DefaultModel,active="",version="",error="";
        public KeyInfo[] keys=new KeyInfo[0];
    }
    internal sealed class KeyEdit {
        public string id,name,key;
    }
    sealed class Vault {
        public string model,active,version;
        public KeyEdit[] keys;
    }
    // Isolated test profiles must never inherit the caller's real API key.
    internal static string TestEnvironment {get;set;}
    static string EnvironmentKey(){
        string value=Shell.StudioTesting?TestEnvironment:Environment.GetEnvironmentVariable(EnvironmentName);
        value=(value??"").Trim();
        return ValidKey(value)?value:null;
    }
    static void Validate(Vault v){
        if(String.IsNullOrWhiteSpace(v.model)||v.model.Length>128||v.model.StartsWith("sk-",StringComparison.OrdinalIgnoreCase)||
            v.model.Any(c=>Char.IsWhiteSpace(c)||Char.IsControl(c)))
            throw new InvalidOperationException("请检查图像模型名称。");
        if(v.keys==null||v.keys.Length>MaxKeys)
            throw new InvalidOperationException("最多保存 "+MaxKeys+" 个本地 API 密钥。");
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){EnvironmentName};
        foreach(var entry in v.keys){
            Guid id;
            if(entry==null||!Guid.TryParseExact(entry.id,"N",out id)||!ids.Add(entry.id))
                throw new InvalidOperationException("密钥标识无效，请重新打开图像服务设置。");
            if(String.IsNullOrWhiteSpace(entry.name)||entry.name.Length>40||entry.name.Any(Char.IsControl)||
                entry.name.StartsWith("sk-",StringComparison.OrdinalIgnoreCase)||entry.name.IndexOf(" sk-",StringComparison.OrdinalIgnoreCase)>=0)
                throw new InvalidOperationException("请输入 1 至 40 字的名称，请勿把 API 密钥填入名称。");
            if(!names.Add(entry.name))throw new InvalidOperationException("密钥名称已被使用，请更换名称。");
            if(!ValidKey(entry.key))throw new InvalidOperationException("请检查 API 密钥，不能含空格或换行。");
        }
        if(v.active!=""&&v.active!=EnvironmentId&&!v.keys.Any(k=>k.id==v.active))
            throw new InvalidOperationException("请选择有效的 API 密钥，或取消选择。");
    }
    static byte[] ReadProtected(){
        try{
            using(var file=File.OpenRead(KeyPath))
            using(var reader=new BinaryReader(file)){
                if(file.Length<1||file.Length>2*1024*1024)throw new InvalidDataException();
                return reader.ReadBytes((int)file.Length);
            }
        }catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }
    static Vault Load(string env){
        try{
            byte[] encrypted=ReadProtected();
            string text=null;
            if(encrypted!=null){
                var raw=ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser);
                try{text=Utf8.GetString(raw);}
                finally{Array.Clear(raw,0,raw.Length);}
            }
            Vault v;
            if(text!=null&&text.StartsWith(Header,StringComparison.Ordinal)){
                v=new JavaScriptSerializer().Deserialize<Vault>(text.Substring(Header.Length));
                Guid version;
                if(!Guid.TryParseExact(v.version,"N",out version))throw new InvalidDataException();
            }else{
                // Only a missing profile inherits the environment. Never fall
                // back on a damaged file, an empty selection or a deleted key.
                if(text!=null&&!ValidKey(text))throw new InvalidDataException();
                string model=File.Exists(ModelPath)&&new FileInfo(ModelPath).Length<=512?
                    File.ReadAllText(ModelPath,Utf8).Trim():"";
                const string legacyId="00000000000000000000000000000001";
                v=new Vault{model=model.Length>0?model:DefaultModel,version=text==null?"new":"legacy",
                    active=text!=null?legacyId:env!=null?EnvironmentId:"",
                    keys=text==null?new KeyEdit[0]:new[]{new KeyEdit{id=legacyId,name="默认密钥",key=text}}};
            }
            Validate(v);return v;
        }catch{throw new InvalidOperationException(Unreadable);}
    }
    static string Selected(Vault v,string env){
        if(v.active==EnvironmentId)return env;
        foreach(var entry in v.keys)if(v.active==entry.id)return entry.key;
        return null;
    }
    static GeneratorSettings Describe(Vault v,string env){
        var keys=v.keys.Select(k=>new KeyInfo{id=k.id,name=k.name}).ToList();
        if(env!=null)keys.Add(new KeyInfo{id=EnvironmentId,name=EnvironmentName,environment=true});
        return new GeneratorSettings{model=v.model,version=v.version,keys=keys.ToArray(),
            active=Selected(v,env)==null?"":v.active};
    }
    internal static GeneratorSettings GetSettings(){
        lock(gate){
            try{var env=EnvironmentKey();return Describe(Load(env),env);}
            catch{return new GeneratorSettings{error=Unreadable};}
        }
    }
    public static bool Ready {get{return GetSettings().active.Length>0;}}
    public static string Model {get{return GetSettings().model;}}
    static void Save(Vault v){
        string temp=KeyPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Directory.CreateDirectory(Shell.Dir);
            var raw=Utf8.GetBytes(Header+new JavaScriptSerializer().Serialize(v));
            try{File.WriteAllBytes(temp,ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser));}
            finally{Array.Clear(raw,0,raw.Length);}
            if(File.Exists(KeyPath))File.Replace(temp,KeyPath,null);else File.Move(temp,KeyPath);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static GeneratorSettings SaveSettings(string model,string active,KeyEdit[] entries,string version=null){
        lock(gate){
            string env=EnvironmentKey();
            var old=Load(env);
            if(version!=null&&old.version!=version)
                throw new InvalidOperationException("图像服务设置已更改，请重新打开后再保存。");
            if(active==EnvironmentId&&env==null)
                throw new InvalidOperationException("环境变量未配置，请重新选择 API 密钥。");
            if(entries==null||entries.Length>MaxKeys)
                throw new InvalidOperationException("最多保存 "+MaxKeys+" 个本地 API 密钥。");
            var next=new Vault{model=String.IsNullOrWhiteSpace(model)?DefaultModel:model.Trim(),
                active=active??"",version=Guid.NewGuid().ToString("N"),keys=new KeyEdit[entries.Length]};
            for(int i=0;i<entries.Length;i++){
                var edit=entries[i];
                if(edit==null)throw new InvalidOperationException("请检查密钥列表。");
                var existing=old.keys.FirstOrDefault(k=>k.id==edit.id);
                string key=String.IsNullOrEmpty(edit.key)&&existing!=null?existing.key:(edit.key??"").Trim();
                next.keys[i]=new KeyEdit{id=edit.id,name=(edit.name??"").Trim(),key=key};
            }
            Validate(next);
            try{Save(next);}
            catch{throw new InvalidOperationException("无法保存图像服务设置，请检查当前 Windows 账户的本地存储权限。");}
            return Describe(next,env);
        }
    }

    public static async Task<BitmapSource[]> GenerateAsync(string title,string style,string description,
        BitmapSource reference,CancellationToken cancel,string layout=null,string direction=null)
    {
        cancel.ThrowIfCancellationRequested();
        string model,key;
        lock(gate){
            var env=EnvironmentKey();
            var v=Load(env);
            model=v.model;
            key=Selected(v,env);
        }
        if(key==null)throw new InvalidOperationException("请先在本机配置 OpenAI API 密钥。");
        if(Shell.StudioTesting)throw new InvalidOperationException("离线测试禁止调用生成服务。");
        string prompt="为 Windows 的 SunnyDock 绘制精细图标，按 40 像素显示校准轮廓。在小尺寸下保持识别度，统一光源、连续圆角和光学重心。"+
            "在横向 3:1 画布上等分三个正方形，每格一个独立完整的图标。主体居中，每格四周至少留出边长的 1/15 作为安全边距。"+
            "分界线处留白，无文字编号或分隔线。背景完全透明。为同一应用设计三款有区别的图标，三款均保留原有识别特征。"+
            "\n应用名称："+title+"\n风格："+style+"\n补充说明："+description;
        if(!String.IsNullOrWhiteSpace(layout))
            prompt=layout+"\n\n"+style+"\n应用名称："+title+"\n补充说明："+description+
                "\n输出要求优先于风格描述中的构图指令：请横向均分三格，三格均为同一应用的不同设计，透明背景，每格只有一枚完整图标。\n"+direction;
        if(prompt.Length>32000)throw new InvalidOperationException("描述太长，请缩短补充说明。");
        // Capture mutable WPF sources on the caller's dispatcher before encoding.
        if(reference!=null&&!reference.IsFrozen)reference=(BitmapSource)reference.GetCurrentValueAsFrozen();
        // The existing HTTP client is blocking. Give each active slot a worker
        // without waiting for the thread pool to ramp up under slow requests.
        return await WithSlot(()=>Task.Factory.StartNew(delegate {
            try {
                string type;
                byte[] data=Body(model,prompt,reference,out type);
                cancel.ThrowIfCancellationRequested();
                byte[] png=Send(key,reference!=null,type,data,cancel);
                cancel.ThrowIfCancellationRequested();
                return Split(png,cancel);
            }catch(OperationCanceledException){throw;}
            catch(InvalidDataException e){cancel.ThrowIfCancellationRequested();throw new InvalidOperationException(e.Message);}
            catch{cancel.ThrowIfCancellationRequested();throw new InvalidOperationException("生成未完成，请检查网络和参考图格式。");}
        },cancel,TaskCreationOptions.LongRunning,TaskScheduler.Default),cancel).ConfigureAwait(false);
    }
    static void Write(Stream stream,string text)
    {
        byte[] data=Utf8.GetBytes(text);stream.Write(data,0,data.Length);
    }
    static byte[] Body(string model,string prompt,BitmapSource reference,out string type)
    {
        if(reference==null){
            type="application/json; charset=utf-8";
            return Utf8.GetBytes(new JavaScriptSerializer().Serialize(new{
                model=model,prompt=prompt,size=Size,quality="auto",output_format="png",background="transparent",n=1
            }));
        }
        if((long)reference.PixelWidth*reference.PixelHeight>16000000)
            throw new InvalidDataException("参考图太大，请选择更小的图标。");
        string boundary="SunnyDock"+Guid.NewGuid().ToString("N");
        type="multipart/form-data; boundary="+boundary;
        using(var body=new MemoryStream()){
            Action<string,string> field=delegate(string name,string value){
                Write(body,"--"+boundary+"\r\nContent-Disposition: form-data; name=\""+name+"\"\r\n\r\n"+value+"\r\n");
            };
            field("model",model);field("prompt",prompt);field("size",Size);field("quality","auto");
            field("output_format","png");field("background","transparent");field("n","1");
            Write(body,"--"+boundary+"\r\nContent-Disposition: form-data; name=\"image\"; filename=\"icon.png\"\r\nContent-Type: image/png\r\n\r\n");
            // A fresh pixel buffer prevents embedding source file metadata.
            var src=new FormatConvertedBitmap(reference,PixelFormats.Bgra32,null,0);
            int w=src.PixelWidth,h=src.PixelHeight;
            byte[] pixels=new byte[w*h*4];src.CopyPixels(pixels,w*4,0);
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4)));
            using(var image=new MemoryStream()){enc.Save(image);image.WriteTo(body);}
            Write(body,"\r\n--"+boundary+"--\r\n");
            return body.ToArray();
        }
    }
    sealed class ImageData {public string b64_json{get;set;}}
    sealed class Result {public ImageData[] data{get;set;}}
    static string Reason(int code)
    {
        switch(code){
            case 400:case 422:return "生成参数未被接受，请检查模型是否支持 1920×640、透明 PNG 和当前参考图。";
            case 401:return "API 密钥无效或已过期，请重新设置。";
            case 403:return "当前 API 项目没有使用此图像模型的权限。";
            case 404:return "图像模型不可用，请检查模型名称及项目权限。";
            case 408:case 504:return "生成超时，请稍后查看 API 用量再决定是否重试。";
            case 413:case 415:return "参考图过大或格式不受支持。";
            case 402:case 429:return "API 额度不足或请求过于频繁，请检查 API 账单和限额。";
            default:return code>=500?"图像服务暂时不可用，请稍后再试。":"连接图像服务失败，请检查网络或代理设置。";
        }
    }
    static byte[] Send(string key,bool edit,string type,byte[] data,CancellationToken cancel)
    {
        if(ServicePointManager.SecurityProtocol!=0 && (ServicePointManager.SecurityProtocol&SecurityProtocolType.Tls12)==0)
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        if((ServicePointManager.SecurityProtocol&SecurityProtocolType.Tls12)==0)
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create("https://api.openai.com/v1/images/"+(edit?"edits":"generations"));
        if(req.ServicePoint.ConnectionLimit<MaxConcurrent)req.ServicePoint.ConnectionLimit=MaxConcurrent;
        req.Method="POST";req.AllowAutoRedirect=false;req.ContentType=type;req.ContentLength=data.Length;
        req.Timeout=req.ReadWriteTimeout=300000;
        req.Headers[HttpRequestHeader.Authorization]="Bearer "+key;
        string json;
        using(cancel.Register(req.Abort)){
            try {
                cancel.ThrowIfCancellationRequested();
                using(var s=req.GetRequestStream())s.Write(data,0,data.Length);
                using(var response=(HttpWebResponse)req.GetResponse())
                using(var stream=response.GetResponseStream())
                using(var bytes=new MemoryStream()){
                    if(response.StatusCode!=HttpStatusCode.OK)throw new InvalidDataException(Reason((int)response.StatusCode));
                    var chunk=new byte[32768];int n;
                    while((n=stream.Read(chunk,0,chunk.Length))>0){
                        cancel.ThrowIfCancellationRequested();
                        if(bytes.Length+n>Limit)throw new InvalidDataException("返回的图像过大，已停止读取。");
                        bytes.Write(chunk,0,n);
                    }
                    json=Utf8.GetString(bytes.GetBuffer(),0,(int)bytes.Length);
                }
            }catch(WebException e){
                using(var response=e.Response as HttpWebResponse){
                    cancel.ThrowIfCancellationRequested();
                    int code=response!=null?(int)response.StatusCode:e.Status==WebExceptionStatus.Timeout?408:0;
                    throw new InvalidDataException(Reason(code));
                }
            }
        }
        cancel.ThrowIfCancellationRequested();
        try {
            var result=new JavaScriptSerializer{MaxJsonLength=Limit}.Deserialize<Result>(json);
            return Convert.FromBase64String(result.data[0].b64_json);
        }catch{throw new InvalidDataException("图像服务没有返回可用的 PNG，请检查模型和输出格式。");}
    }

    internal static BitmapSource[] Split(byte[] png,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        byte[] pixels;
        int w,h;
        try {
            using(var s=new MemoryStream(png,false)){
                // Read dimensions before allowing a full pixel decode.
                var frame=new PngBitmapDecoder(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand).Frames[0];
                w=frame.PixelWidth;h=frame.PixelHeight;
                if(h<64||h>2048||Math.Abs(w-3*h)>3)throw new InvalidDataException("返回图片并非横向 3:1 三联图，已停止切割。");
                // Keep straight colour until the final coverage is known.
                var view=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
                pixels=new byte[w*h*4];view.CopyPixels(pixels,w*4,0);
            }
        }catch(InvalidDataException){throw;}
        catch{throw new InvalidDataException("返回的 PNG 损坏或无法解码。");}
        var icons=new BitmapSource[3];
        var cleaner=new GeneratedIcon((w+2)/3,h);
        for(int i=0;i<3;i++){
            cancel.ThrowIfCancellationRequested();
            int left=i*w/3,right=(i+1)*w/3;
            icons[i]=Normalize(pixels,w,left,right-left,h,cleaner,cancel);
        }
        cancel.ThrowIfCancellationRequested();
        return icons;
    }
    static BitmapSource Normalize(byte[] sheet,int stride,int offset,int w,int h,GeneratedIcon cleaner,CancellationToken cancel)
    {
        var raw=new byte[w*h*4];
        for(int y=0;y<h;y++)Buffer.BlockCopy(sheet,(y*stride+offset)*4,raw,y*w*4,w*4);
        cleaner.Clean(raw,w,h,cancel);
        int left=w,top=h,right=-1,bottom=-1;
        for(int y=0,p=0;y<h;y++)for(int x=0;x<w;x++,p+=4){
            int alpha=raw[p+3];
            if(alpha<255)for(int c=0;c<3;c++)raw[p+c]=(byte)((raw[p+c]*alpha+127)/255);
            if(alpha<12)continue;
            left=Math.Min(left,x);top=Math.Min(top,y);
            right=Math.Max(right,x);bottom=Math.Max(bottom,y);
        }
        if(right<=left||bottom<=top)throw new InvalidDataException("三联图含空白图标，无法生成完整的三款候选。");
        var bounds=new Int32Rect(left,top,right-left+1,bottom-top+1);
        var cell=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,raw,w*4);
        const int margin=(Side+14)/15;
        double scale=(Side-2*margin)/(double)Math.Max(bounds.Width,bounds.Height);
        var scaled=new TransformedBitmap(new CroppedBitmap(cell,bounds),new ScaleTransform(scale,scale));
        var pixels=new byte[Side*Side*4];
        int x0=(Side-scaled.PixelWidth)/2,y0=(Side-scaled.PixelHeight)/2;
        scaled.CopyPixels(pixels,Side*4,4*(y0*Side+x0));
        var icon=BitmapSource.Create(Side,Side,96,96,PixelFormats.Pbgra32,null,pixels,Side*4);
        icon.Freeze();return icon;
    }
}
