using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SunnyDockTheme {
    // A distributable theme has no generation journal, user preferences or
    // alternative artwork. Missing fields use DockDesign's normal defaults.
    public sealed class IconDesign {
        public string Key,Title,Asset;
    }
    public sealed class Theme {
        public string Name,Style,LayoutPrompt;
        public List<IconDesign> Icons;
    }
    public sealed class Bundle:IDisposable {
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly Regex Asset=new Regex(@"\Alocal-([a-f0-9]{64})\.(png|webp)\z");
        static readonly Regex Key=new Regex(@"\A(win|control|up|file:[^\\/:]+\.exe|game:steam:\d+|shell:appsfolder\\[^\r\n]+|start:entry:[a-f0-9]{64}|tray:[\w. -]+(:[a-f0-9]{1,32})?)\z",RegexOptions.IgnoreCase);
        readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=4194304};
        readonly ZipArchive archive;
        readonly Dictionary<string,ZipArchiveEntry> files=new Dictionary<string,ZipArchiveEntry>();
        readonly Dictionary<string,byte[]> converted=new Dictionary<string,byte[]>();
        readonly Dictionary<string,string> installedNames=new Dictionary<string,string>();
        public readonly Theme Design;
        public int IconCount {get{return files.Count;}}
        public static string Hash(byte[] bytes){
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        public static string Id(string name){return Hash(Utf8.GetBytes(name.Trim()));}
        public static Bundle Open(){
            return new Bundle(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"));
        }
        public Bundle(Stream stream){
            archive=new ZipArchive(stream,ZipArchiveMode.Read);
            try{
                var entry=archive.GetEntry("theme.json");
                Design=json.Deserialize<Theme>(Utf8.GetString(Read(entry)));
                if(Design==null||String.IsNullOrWhiteSpace(Design.Name)||Design.Icons==null||Design.Icons.Count<1)
                    throw Invalid();
                var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var row in Design.Icons){
                    if(row==null||!Key.IsMatch(row.Key??"")||!keys.Add(row.Key)||!Asset.IsMatch(row.Asset??""))throw Invalid();
                    if(files.ContainsKey(row.Asset))continue;
                    var icon=archive.GetEntry("icons/"+row.Asset);
                    if(icon==null)throw Invalid();
                    files.Add(row.Asset,icon);
                }
                if(archive.Entries.Count!=files.Count+1)throw Invalid();
            }catch{archive.Dispose();throw;}
        }
        static InvalidDataException Invalid(){return new InvalidDataException("主题包校验失败，请重新下载。");}
        static byte[] Read(ZipArchiveEntry entry){
            if(entry==null||entry.Length<=0||entry.Length>4194304)throw Invalid();
            var bytes=new byte[(int)entry.Length];
            using(var data=entry.Open()){
                int n=0;
                while(n<bytes.Length){
                    int got=data.Read(bytes,n,bytes.Length-n);
                    if(got<=0)throw Invalid();
                    n+=got;
                }
                if(data.ReadByte()!=-1)throw Invalid();
            }
            return bytes;
        }
        // Only pure image data and display metadata are exported. In
        // particular PNG text, EXIF and embedded generation data are rejected.
        static void CheckPng(byte[] bytes){
            if(bytes.Length<45||BitConverter.ToUInt64(bytes,0)!=0x0A1A0A0D474E5089UL)throw Invalid();
            bool pixels=false;
            for(int p=8;p<=bytes.Length-12;){
                int n=System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes,p));
                if(n<0||n>bytes.Length-p-12)throw Invalid();
                string type=Encoding.ASCII.GetString(bytes,p+4,4);
                if(p==8&&(type!="IHDR"||n!=13))throw Invalid();
                switch(type){
                    case "IHDR":case "sRGB":case "pHYs":case "gAMA":case "PLTE":case "tRNS":case "cHRM":break;
                    case "IDAT":pixels=true;break;
                    case "IEND":if(pixels&&n==0&&p+12==bytes.Length)return;throw Invalid();
                    default:throw Invalid();
                }
                p+=n+12;
            }
            throw Invalid();
        }
        byte[] Decode(string name){
            byte[] existing;
            if(converted.TryGetValue(name,out existing))return existing;
            var bytes=Read(files[name]);
            if(Hash(bytes)!=Asset.Match(name).Groups[1].Value)throw Invalid();
            bool web=name.EndsWith(".webp",StringComparison.Ordinal);
            if(web)bytes=WebPicture.ToPng(bytes);
            CheckPng(bytes);
            // The archive key authenticates the transfer bytes. SunnyDock
            // names library files by the bytes of the resulting PNG instead.
            installedNames[name]=web?"local-"+Hash(bytes)+".png":name;
            if(web)converted[name]=bytes;
            return bytes;
        }
        public byte[] Picture(string name){return (byte[])Decode(name).Clone();}
        public void Verify(){foreach(string name in files.Keys)Decode(name);}

        static void RejectLink(string path){
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("目标位置包含链接，安装已停止。");
        }
        static string Folder(string parent,string name){
            var path=Path.Combine(parent,name);
            Directory.CreateDirectory(path);
            RejectLink(path);return path;
        }
        // Publish new files only. A concurrent installation, an interrupted
        // write or a conflicting program must never replace another file.
        static bool Add(string path,byte[] bytes){
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    f.Write(bytes,0,bytes.Length);f.Flush();
                }
                try{File.Move(temp,path);return true;}
                catch(IOException){if(!File.Exists(path))throw;return false;}
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        bool SameSeries(string file,string name){
            RejectLink(file);
            if(new FileInfo(file).Length>json.MaxJsonLength)return false;
            try{
                var t=json.Deserialize<Theme>(File.ReadAllText(file,Utf8));
                if(t==null||t.Name!=name||t.Style!=Design.Style||t.LayoutPrompt!=Design.LayoutPrompt||
                    t.Icons==null||t.Icons.Count!=Design.Icons.Count||t.Icons.Any(i=>i==null||i.Key==null))return false;
                var existing=t.Icons.ToDictionary(i=>i.Key,StringComparer.OrdinalIgnoreCase);
                IconDesign row;
                return Design.Icons.All(i=>existing.TryGetValue(i.Key,out row)&&i.Title==row.Title&&installedNames[i.Asset]==row.Asset);
            }catch(ArgumentException){return false;}
             catch(InvalidOperationException){return false;}
        }
        public static string Locate(string local){
            // Same per-user location as setup/Setup.cs. Never run an exe
            // from the archive, download directory, PATH, or another user.
            var exe=Path.Combine(local,"Programs","SunnyDock","SunnyDock.exe");
            if(!File.Exists(exe))return null;
            RejectLink(exe);
            var info=FileVersionInfo.GetVersionInfo(exe);
            if(info.CompanyName!="xudong7587"||info.OriginalFilename!="SunnyDock.exe")return null;
            return exe;
        }
        public static bool SupportsApply(string exe){
            Version version;
            return exe!=null&&Version.TryParse(FileVersionInfo.GetVersionInfo(exe).FileVersion,out version)&&version>=new Version(1,1,22);
        }
        public static Process RequestApply(string local,string installedName){
            var app=Locate(local);
            var id=Id(installedName);
            if(!SupportsApply(app)||!File.Exists(Path.Combine(local,"SunnyDock","workshop","themes",id+".json")))
                throw new IOException("请在 SunnyDock 设置中手动应用主题。");
            return Process.Start(new ProcessStartInfo(app,"/applyTheme "+id){
                UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(app)});
        }
        public string Install(string local){
            if(Locate(local)==null)throw new FileNotFoundException("未找到当前用户安装的 SunnyDock。请先安装 SunnyDock，再运行主题包。");
            Verify();
            string profile=Folder(local,"SunnyDock");
            string series=Folder(Folder(profile,"workshop"),"themes");
            string icons=Folder(profile,"icons");
            foreach(string source in files.Keys){
                string name=installedNames[source];
                var bytes=Decode(source);
                string path=Path.Combine(icons,name);
                if(!File.Exists(path)&&Add(path,bytes))continue;
                RejectLink(path);
                if(new FileInfo(path).Length!=bytes.Length||Hash(File.ReadAllBytes(path))!=Asset.Match(name).Groups[1].Value)
                    throw new IOException("本机有同名但内容不同的图标，已保留原文件，未更改主题。");
            }
            // Publishing the JSON is the commit point. Do not publish a
            // partially installed theme or overwrite a user's edited copy.
            for(int n=1;n<=1000;n++){
                string name=n==1?Design.Name:Design.Name+"（"+n+"）";
                string path=Path.Combine(series,Id(name)+".json");
                if(!File.Exists(path)){
                    var copy=new Theme{Name=name,Style=Design.Style,LayoutPrompt=Design.LayoutPrompt,
                        Icons=Design.Icons.Select(i=>new IconDesign{Key=i.Key,Title=i.Title,Asset=installedNames[i.Asset]}).ToList()};
                    if(Add(path,Utf8.GetBytes(json.Serialize(copy))))return name;
                }
                if(SameSeries(path,name))return name;
            }
            throw new IOException("已有过多同名主题，请先在主题工作室整理。");
        }
        public void Dispose(){converted.Clear();archive.Dispose();}
    }
}
