using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

// The bridge is read-only here. Never combine the server's totals with
// local logs or apply the official token floor a second time.
internal static class CwLink {
    internal const string Project="https://github.com/xudong7587/vivo-watch-hub";
    const int MaxResponse=2*1024*1024;
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static readonly byte[] Entropy=Encoding.UTF8.GetBytes("SunnyDock.CW.v1");
    static string LinkPath {get{return Path.Combine(Shell.Dir,"cw-link.bin");}}
    static string TotalsPath {get{return Path.Combine(Shell.Dir,"cw-value.bin");}}
    internal static bool Configured {get{return File.Exists(LinkPath);}}
    internal static long Stamp {
        get{
            try{return Configured?File.GetLastWriteTimeUtc(LinkPath).Ticks:0;}
            catch(IOException){return -1;}catch(UnauthorizedAccessException){return -1;}
        }
    }
    internal static Uri Endpoint(string address){
        Uri uri;
        string text=(address??"").Trim().TrimEnd('/');
        if(text.Length>2048||text.IndexOfAny(new[]{'\\','?','#','\r','\n','\t'})>=0||
           !Uri.TryCreate(text,UriKind.Absolute,out uri)||uri.Scheme!=Uri.UriSchemeHttps||
           !String.IsNullOrEmpty(uri.UserInfo)||String.IsNullOrWhiteSpace(uri.Host))
            throw new ArgumentException("请输入 CW 的 HTTPS 地址，连接 Key 请单独填写。");
        string path=uri.AbsoluteUri.TrimEnd('/');
        if(!path.EndsWith("/api/stats",StringComparison.Ordinal))path+="/api/stats";
        return new Uri(path);
    }
    static string Key(string input){
        string key=(input??"").Trim();
        if(key.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase))key=key.Substring(7).Trim();
        if(key.Length==0||key.Length>4096)throw new ArgumentException("请填写 CW 的设备连接 Key。");
        foreach(char c in key)if(c<33||c>126)throw new ArgumentException("请检查设备连接 Key 是否完整。");
        return key;
    }
    static object Field(Map map,string name){
        object v;
        return map!=null&&map.TryGetValue(name,out v)?v:null;
    }
    static bool Flag(Map map,string name,bool fallback){
        var v=Field(map,name);
        return v is bool?(bool)v:fallback;
    }
    static bool Number(Map map,string key,out double n){
        return Double.TryParse(Convert.ToString(Field(map,key),Inv),NumberStyles.Float,Inv,out n)
            &&n>=0&&!Double.IsInfinity(n);
    }
    static QuotaValue.Period ReadPeriod(Map periods,string name,double rate){
        var m=Field(periods,name) as Map;
        var p=new QuotaValue.Period{Rate=rate,Estimated=Flag(m,"estimated",false),Partial=Flag(m,"partial",false)};
        p.TokensAvailable=Flag(m,"tokensAvailable",true)&&
            Int64.TryParse(Convert.ToString(Field(m,"totalTokens"),Inv),NumberStyles.Integer,Inv,out p.Tokens)&&p.Tokens>=0;
        p.CostAvailable=Flag(m,"costAvailable",true)&&Number(m,"costUsd",out p.Usd)&&!Double.IsInfinity(p.Cny);
        return p;
    }
    internal static QuotaValue.Snapshot Parse(string json){
        Map root;
        try{root=new JavaScriptSerializer{MaxJsonLength=MaxResponse,RecursionLimit=36}.DeserializeObject(json) as Map;}
        catch(ArgumentException){throw new InvalidDataException();}
        catch(InvalidOperationException){throw new InvalidDataException();}
        var usage=Field(root,"usage") as Map;
        var periods=Field(usage,"periods") as Map;
        if(periods==null)throw new InvalidDataException();
        double rate;
        if(!Number(usage,"usdCnyRate",out rate)||rate<=0)rate=QuotaValue.UsdCnyRate;
        int count;
        Int32.TryParse(Convert.ToString(Field(usage,"deviceCount"),Inv),out count);
        DateTime at;
        if(!DateTime.TryParse(Convert.ToString(Field(usage,"capturedAt"),Inv),Inv,
            DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out at))at=DateTime.UtcNow;
        var s=new QuotaValue.Snapshot{
            Cw=true,At=at.ToLocalTime(),Rate=rate,Devices=Math.Max(0,count),
            Stale=!Flag(usage,"collectorOnline",true)||Flag(Field(usage,"accountUsage") as Map,"stale",false),
            Day=ReadPeriod(periods,"day",rate),Week=ReadPeriod(periods,"week",rate),
            Month=ReadPeriod(periods,"month",rate),Total=ReadPeriod(periods,"total",rate)};
        if(!s.Day.CostAvailable&&!s.Week.CostAvailable&&!s.Month.CostAvailable&&!s.Total.CostAvailable)
            throw new InvalidDataException();
        return s;
    }
    internal static string Problem(Exception e){
        var web=e as WebException;
        if(web!=null){
            using(var response=web.Response as HttpWebResponse){
                int code=response==null?0:(int)response.StatusCode;
                if(code==401||code==403)return "请检查 CW 连接 Key";
                if(code==503)return "CW 暂无统计";
                if(code==404)return "请检查 CW 地址";
                if(web.Status==WebExceptionStatus.Timeout)return "CW 连接超时";
            }
            return "无法连接 CW";
        }
        if(e is InvalidDataException)return "CW 暂无用量金额";
        if(e is CryptographicException)return "请重新连接 CW";
        return "CW 更新失败";
    }
    internal static HttpWebRequest CreateRequest(string address,string input){
        var endpoint=Endpoint(address);
        var key=Key(input);
        if(ServicePointManager.SecurityProtocol!=0&&(ServicePointManager.SecurityProtocol&SecurityProtocolType.Tls12)==0)
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var request=(HttpWebRequest)WebRequest.Create(endpoint);
        request.Method="GET";
        request.Accept="application/json";
        request.AllowAutoRedirect=false;
        request.Timeout=6500;
        request.ReadWriteTimeout=5500;
        request.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        request.Headers[HttpRequestHeader.Authorization]="Bearer "+key;
        return request;
    }
    internal static QuotaValue.Snapshot Request(string address,string input){
        var request=CreateRequest(address,input);
        using(var response=(HttpWebResponse)request.GetResponse()){
            if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>MaxResponse)
                throw new InvalidDataException();
            using(var stream=response.GetResponseStream())
            using(var bytes=new MemoryStream()){
                var buffer=new byte[8192];
                int n;
                while((n=stream.Read(buffer,0,buffer.Length))>0){
                    if(bytes.Length+n>MaxResponse)throw new InvalidDataException();
                    bytes.Write(buffer,0,n);
                }
                return Parse(Encoding.UTF8.GetString(bytes.GetBuffer(),0,(int)bytes.Length));
            }
        }
    }
    // The credential and its cached numeric periods are separate from
    // glass.json and any export. A new connection gets a fresh cache ID.
    static void Write(string path,Action<BinaryWriter> put){
        using(var m=new MemoryStream())
        using(var w=new BinaryWriter(m,Encoding.UTF8)){
            try{
                w.Write(1);put(w);w.Flush();
                byte[] plain=m.ToArray();
                try{LocalStudio.Write(path,ProtectedData.Protect(plain,Entropy,DataProtectionScope.CurrentUser));}
                finally{Array.Clear(plain,0,plain.Length);}
            }finally{Array.Clear(m.GetBuffer(),0,(int)m.Length);}
        }
    }
    static T Read<T>(string path,Func<BinaryReader,T> get){
        var file=new FileInfo(path);
        if(!file.Exists||file.Length>32768||(file.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
        byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(path),Entropy,DataProtectionScope.CurrentUser);
        try{
            using(var r=new BinaryReader(new MemoryStream(plain),Encoding.UTF8)){
                if(r.ReadInt32()!=1)throw new InvalidDataException();
                return get(r);
            }
        }finally{Array.Clear(plain,0,plain.Length);}
    }
    internal static string Address(){
        if(!Configured)return "";
        try{return Read(LinkPath,r=>{r.ReadString();return r.ReadString();});}
        catch(Exception){return "";}
    }
    static void Cache(string id,QuotaValue.Snapshot s){
        Write(TotalsPath,delegate(BinaryWriter w){
            w.Write(id);w.Write(s.At.ToBinary());w.Write(s.Rate);w.Write(s.Devices);
            foreach(var p in new[]{s.Day,s.Week,s.Month,s.Total}){
                w.Write(p.Tokens);w.Write(p.Usd);w.Write(p.Estimated);w.Write(p.TokensAvailable);
                w.Write(p.CostAvailable);w.Write(p.Partial);
            }
        });
    }
    internal static void Save(string address,string input,QuotaValue.Snapshot verified){
        if(verified==null||!verified.Cw)throw new InvalidDataException();
        string path=Endpoint(address).AbsoluteUri;
        string key=Key(input),id=Guid.NewGuid().ToString("N");
        Cache(id,verified);
        Write(LinkPath,delegate(BinaryWriter w){w.Write(id);w.Write(path.Substring(0,path.Length-"/api/stats".Length));w.Write(key);});
    }
    internal static void Disconnect(){
        File.Delete(LinkPath);
        File.Delete(TotalsPath);
    }
    internal static QuotaValue.Snapshot ReadSaved(){
        if(!Configured||!File.Exists(TotalsPath))return null;
        try{
            var id=Read(LinkPath,r=>r.ReadString());
            return Read(TotalsPath,r=>{
                if(id!=r.ReadString())return null;
                var s=new QuotaValue.Snapshot{Cw=true,Stale=true,At=DateTime.FromBinary(r.ReadInt64()),
                    Rate=r.ReadDouble(),Devices=r.ReadInt32()};
                foreach(var p in new[]{s.Day,s.Week,s.Month,s.Total}){
                    p.Rate=s.Rate;p.Tokens=r.ReadInt64();p.Usd=r.ReadDouble();p.Estimated=r.ReadBoolean();
                    p.TokensAvailable=r.ReadBoolean();p.CostAvailable=r.ReadBoolean();p.Partial=r.ReadBoolean();
                }
                return s;
            });
        }catch(Exception){return null;}
    }
    internal static QuotaValue.Snapshot Refresh(long version){
        string id=null;
        var fresh=Read(LinkPath,r=>{
            id=r.ReadString();
            return Request(r.ReadString(),r.ReadString());
        });
        if(version==Stamp){
            try{Cache(id,fresh);}
            catch(IOException){}catch(UnauthorizedAccessException){}catch(CryptographicException){}
        }
        return fresh;
    }
}
