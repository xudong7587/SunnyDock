using System;
using System.IO;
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
    static string ReadKey()
    {
        try {
            if(File.Exists(KeyPath) && new FileInfo(KeyPath).Length<=16384){
                byte[] raw=ProtectedData.Unprotect(File.ReadAllBytes(KeyPath),null,DataProtectionScope.CurrentUser);
                try {string key=Utf8.GetString(raw);if(ValidKey(key))return key;}
                finally {Array.Clear(raw,0,raw.Length);}
            }
        }catch{}
        string env=(Environment.GetEnvironmentVariable("OPENAI_API_KEY")??"").Trim();
        return ValidKey(env)?env:null;
    }
    public static bool Ready {get{lock(gate)return ReadKey()!=null;}}
    public static string Model {
        get {
            lock(gate){
                try {
                    if(File.Exists(ModelPath)&&new FileInfo(ModelPath).Length<=512){
                        string value=File.ReadAllText(ModelPath,Utf8).Trim();
                        if(value.Length>0)return value;
                    }
                }catch{}
                return DefaultModel;
            }
        }
    }
    static void Save(string path,byte[] data)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllBytes(temp,data);
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        } finally {if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Configure(string model,string key)
    {
        model=String.IsNullOrWhiteSpace(model)?DefaultModel:model.Trim();
        key=(key??"").Trim();
        if(model.Length>128||model.StartsWith("sk-",StringComparison.OrdinalIgnoreCase)||
           model.IndexOfAny(new[]{'\n','\r','\t',' '})>=0)
            throw new InvalidOperationException("请检查图像模型名称。");
        if(key.Length!=0&&!ValidKey(key))throw new InvalidOperationException("请检查 API 密钥，不能含空格或换行。");
        lock(gate){
            try {
                Directory.CreateDirectory(Shell.Dir);
                if(key.Length>0){
                    byte[] raw=Utf8.GetBytes(key);
                    try {Save(KeyPath,ProtectedData.Protect(raw,null,DataProtectionScope.CurrentUser));}
                    finally {Array.Clear(raw,0,raw.Length);}
                }
                Save(ModelPath,Utf8.GetBytes(model));
            }catch{throw new InvalidOperationException("无法保存生成设置，请检查当前 Windows 用户的本地存储权限。");}
        }
    }
    public static void ClearKey()
    {
        lock(gate){
            try {if(File.Exists(KeyPath))File.Delete(KeyPath);}
            catch{throw new InvalidOperationException("无法清除本机保存的 API 密钥。");}
        }
    }

    public static async Task<BitmapSource[]> GenerateAsync(string title,string style,string description,
        BitmapSource reference,CancellationToken cancel,string layout=null,string direction=null)
    {
        cancel.ThrowIfCancellationRequested();
        string model,key;
        lock(gate){model=Model;key=ReadKey();}
        if(key==null)throw new InvalidOperationException("请先在本机配置 OpenAI API 密钥。");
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

    static BitmapSource[] Split(byte[] png,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        BitmapSource source;
        try {
            using(var s=new MemoryStream(png,false)){
                // Read dimensions before allowing a full pixel decode.
                var frame=new PngBitmapDecoder(s,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand).Frames[0];
                int w=frame.PixelWidth,h=frame.PixelHeight;
                if(h<64||h>2048||Math.Abs(w-3*h)>3)throw new InvalidDataException("返回图片并非横向 3:1 三联图，已停止切割。");
                var view=new FormatConvertedBitmap(frame,PixelFormats.Pbgra32,null,0);
                byte[] pixels=new byte[w*h*4];view.CopyPixels(pixels,w*4,0);
                source=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);
            }
        }catch(InvalidDataException){throw;}
        catch{throw new InvalidDataException("返回的 PNG 损坏或无法解码。");}
        var icons=new BitmapSource[3];
        for(int i=0;i<3;i++){
            cancel.ThrowIfCancellationRequested();
            int left=i*source.PixelWidth/3,right=(i+1)*source.PixelWidth/3;
            icons[i]=Normalize(new CroppedBitmap(source,new Int32Rect(left,0,right-left,source.PixelHeight)));
        }
        cancel.ThrowIfCancellationRequested();
        return icons;
    }
    static BitmapSource Normalize(BitmapSource cell)
    {
        int w=cell.PixelWidth,h=cell.PixelHeight;
        var raw=new byte[w*h*4];cell.CopyPixels(raw,w*4,0);
        int left=w,top=h,right=-1,bottom=-1;
        for(int y=0,p=3;y<h;y++)for(int x=0;x<w;x++,p+=4){
            if(raw[p]<12)continue;
            left=Math.Min(left,x);top=Math.Min(top,y);
            right=Math.Max(right,x);bottom=Math.Max(bottom,y);
        }
        if(right<=left||bottom<=top)throw new InvalidDataException("三联图含空白图标，无法生成完整的三款候选。");
        var bounds=new Int32Rect(left,top,right-left+1,bottom-top+1);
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
