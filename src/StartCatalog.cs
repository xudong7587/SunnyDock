using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Reflection;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;

// This catalog is local. Key is the same local lookup key used for overrides.
// No launch arguments,
// link source paths, URLs or window captions are part of the snapshot.
public static class StartCatalog {
    static readonly object Gate=new object();
    static List<DockApp> current=new List<DockApp>();
    static bool busy,ready;
    // The two STA workers enumerate AppsFolder concurrently at startup. Reuse
    // already decoded icons without holding a lock across a shell extension.
    static Dictionary<string,WeakReference> collecting;
    [ThreadStatic] static byte[] pixelBuffer;
    static DateTime next;
    public static bool Ready {get{lock(Gate)return ready;}}
    internal static bool IsGameProcess(string key,string path){
        if(!Exe(path))return false;
        lock(Gate)foreach(var app in current){
            var game=app as Entry;
            if(game!=null&&game.Key==key&&game.GameDirectory!=null)
                return path.StartsWith(game.GameDirectory,StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }
    public static List<DockApp> Snapshot(bool allowRefresh=true){
        lock(Gate){
            if(!busy&&(!ready||allowRefresh||current.Count==0)&&DateTime.UtcNow>=next){
                busy=true;
                collecting=new Dictionary<string,WeakReference>(StringComparer.OrdinalIgnoreCase);
                try{
                    var worker=new Thread(Build){IsBackground=true,Name="SunnyDock.StartCatalog",Priority=ThreadPriority.BelowNormal};
                    worker.SetApartmentState(ApartmentState.STA);worker.Start();
                }catch{busy=false;collecting=null;next=DateTime.UtcNow.AddMinutes(1);}
            }
            return new List<DockApp>(current);
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct Size {public int w,h;}
    [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Factory {[PreserveSig]int GetImage(Size size,uint flags,out IntPtr bitmap);}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr ctx,ref Guid guid,[MarshalAs(UnmanagedType.Interface)]out Factory factory);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr bitmap);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfo {
        public IntPtr icon;public int index;public uint attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string display;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string type;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path,uint attributes,out FileInfo info,int size,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    static void Drop(object instance){
        if(instance!=null&&Marshal.IsComObject(instance))try{Marshal.ReleaseComObject(instance);}catch{}
    }
    static BitmapSource Pixels(BitmapSource src){
        int w=src.PixelWidth,h=src.PixelHeight;
        if(w<1||h<1||w>512||h>512)return null;
        int edge=IconStore.OriginalEdge;
        if(Math.Max(w,h)>edge){
            double ratio=(double)edge/Math.Max(w,h);
            src=new TransformedBitmap(src,new ScaleTransform(ratio,ratio));
            w=src.PixelWidth;h=src.PixelHeight;
        }
        var rgba=new FormatConvertedBitmap(src,PixelFormats.Pbgra32,null,0);
        var buffer=pixelBuffer??(pixelBuffer=new byte[4*IconStore.CatalogEdge*IconStore.CatalogEdge]);
        rgba.CopyPixels(buffer,w*4,0);
        bool visible=false;
        for(int i=3;i<w*h*4;i+=4)if(buffer[i]>8){visible=true;break;}
        if(!visible)return null;
        var copy=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,buffer,w*4);
        copy.Freeze();return copy;
    }
    // Only a synthetic filename is passed. SHGFI_USEFILEATTRIBUTES retrieves
    // a class icon without opening, resolving or thumbnailing a link target.
    static BitmapSource Generic(string extension){
        FileInfo info;
        SHGetFileInfo("item"+extension,0x80,out info,Marshal.SizeOf(typeof(FileInfo)),0x100|0x10);
        if(info.icon==IntPtr.Zero)return null;
        try{return Pixels(Imaging.CreateBitmapSourceFromHIcon(info.icon,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions()));}
        finally{DestroyIcon(info.icon);}
    }
    internal static BitmapSource Icon(string path){
        if(String.IsNullOrEmpty(path))return null;
        Dictionary<string,WeakReference> batch;
        lock(Gate){
            batch=collecting;
            WeakReference item;
            if(batch!=null&&batch.TryGetValue(path,out item)){
                var cached=item.Target as BitmapSource;
                if(cached!=null)return cached;
            }
        }
        IntPtr bitmap=IntPtr.Zero;Factory factory=null;
        try{
            var guid=typeof(Factory).GUID;
            // ICONONLY | BIGGERSIZEOK. Preserve the largest native resource
            // and downsample it once in WIC instead of asking GDI to stretch.
            if(SHCreateItemFromParsingName(path,IntPtr.Zero,ref guid,out factory)==0&&
               factory.GetImage(new Size{w=IconStore.OriginalEdge,h=IconStore.OriginalEdge},5,out bitmap)==0&&bitmap!=IntPtr.Zero){
                var result=Pixels(Imaging.CreateBitmapSourceFromHBitmap(bitmap,IntPtr.Zero,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions()));
                if(result!=null&&batch!=null)lock(Gate){
                    if(collecting==batch)batch[path]=new WeakReference(result);
                }
                return result;
            }
        }catch{}finally{if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);Drop(factory);}
        return null;
    }
    static object Get(object obj,string key,params object[] args){
        try{return obj.GetType().InvokeMember(key,BindingFlags.GetProperty|BindingFlags.InvokeMethod,null,obj,args);}
        catch{return null;}
    }
    static string Property(object obj,string key){
        return Convert.ToString(Get(obj,"ExtendedProperty",key)).Trim();
    }
    internal static string Extra(string id){return LocalStudio.ScriptIconKey(id);}
    internal sealed class Entry : DockApp {
        internal int Rank;
        internal List<string> OtherKeys=new List<string>();
        internal List<string> Names=new List<string>();
        internal string GameDirectory;
    }
    static bool Local(string path){
        if(String.IsNullOrEmpty(path)||path.Length<4||path[1]!=':'||path[2]!='\\'||!Char.IsLetter(path[0])||
           path.IndexOfAny(new[]{'?', '"','*'})>=0)return false;
        try{return new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Fixed;}
        catch{return false;}
    }
    internal static bool Exe(string path){
        return path!=null&&path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&Local(path);
    }
    // Use the AppsFolder identity for artwork. The parsing path retained by
    // StartProgram.Id is still used for launching and saved favorites.
    internal static string ProgramKey(string id,string target){
        var game=steam.Match(id);
        if(game.Success)return "game:steam:"+game.Groups[1].Value;
        if(id.Equals("Microsoft.Windows.Explorer",StringComparison.OrdinalIgnoreCase))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe").ToLowerInvariant();
        if(Exe(target)){
            string exe=Path.GetFileName(target).ToLowerInvariant();
            if(id.StartsWith("Microsoft.AutoGenerated.",StringComparison.OrdinalIgnoreCase)&&
               (exe=="powershell.exe"||exe=="cmd.exe"||exe=="wscript.exe"||exe=="rundll32.exe"))return Extra(id);
            return target.ToLowerInvariant();
        }
        if(Exe(id))return id.ToLowerInvariant();
        if(Local(id)||id.Contains("://")||id.Contains("@"))return Extra(id);
        return (DockApps.Prefix+id).ToLowerInvariant();
    }
    static readonly Regex noise=new Regex(
        @"^(?:удалить|uninstall|unins\d*|uninst|remove|install(?:er)?|setup|stop codex model watch|restore windows taskbar)(?:\b|(?=[\u3400-\u9fff]))|^(?:卸载|关于\s|移除)|(?:帮助文档|安装程序|安装向导|安全模式)$|\b(?:release notes|readme|manuals?|documentation|module docs|frequently asked questions|web site|support center)\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex nonApplication=new Regex(@"^(?:https?://|file:|mailto:)|\.(?:url|html?|chm|txt|log|pdf|md|rtf|docx?|xlsx?|msi)$",RegexOptions.IgnoreCase);
    static readonly Regex steam=new Regex(@"^steam://(?:rungameid|run)/([0-9]+)/?$",RegexOptions.IgnoreCase);
    static readonly Regex helper=new Regex(@"(?:setup|install(?:er)?|^unins(?:t|\d*)|uninstall|updater|patcher|crashhandler|helper|diagnostic|redist|notification|download assistant|repair|^msiexec|^rundll32|^regsvr32|^wscript|^cmd\.exe|^conhost|^powershell\.exe|^dllhost|^licensemanager|^sdxhelper|^unopkg|^mso(?:adfsb|asb|htmed|xmled)|^iediag|^shellmcpservers|^vstoee|^skypeserver|^table30|^wbem)",RegexOptions.IgnoreCase);
    internal static bool Unwanted(string name,string id){
        return String.IsNullOrWhiteSpace(name)||noise.IsMatch(name)||nonApplication.IsMatch(id??"");
    }
    internal static string Label(string name,string fallback){
        if(String.IsNullOrWhiteSpace(name)||name.Length>120||name.IndexOfAny(new[]{'\n','\r','\t'})>=0||
           name.StartsWith("http",StringComparison.OrdinalIgnoreCase))return fallback;
        string clean=Regex.Replace(name.Trim(),@"\.(?:exe|lnk|url)$","",RegexOptions.IgnoreCase);
        return clean.Length==0?fallback:clean;
    }
    static void Alias(Entry item,string key,string name){
        if(!String.IsNullOrWhiteSpace(key)){
            string k=key.ToLowerInvariant();
            if(item.Key!=k&&!item.OtherKeys.Contains(k))item.OtherKeys.Add(k);
        }
        if(!String.IsNullOrWhiteSpace(name)&&name!=item.Name&&!item.Names.Contains(name))item.Names.Add(name);
    }
    static string FileLabel(string file){
        string name=null;
        try{name=FileVersionInfo.GetVersionInfo(file).FileDescription;}catch{}
        return Label(name,Path.GetFileNameWithoutExtension(file));
    }
    static BitmapSource ReadIcon(string source){
        if(String.IsNullOrWhiteSpace(source))return null;
        if(source.EndsWith(".ico",StringComparison.OrdinalIgnoreCase)&&Local(source))
            try{return IconStore.DecodeCatalog(source);}catch{}
        return Icon(source);
    }
    internal static int Resolution(ImageSource image){
        var bitmap=image as BitmapSource;
        return bitmap==null?(image==null?0:Int32.MaxValue):Math.Max(bitmap.PixelWidth,bitmap.PixelHeight);
    }
    internal static ImageSource Prefer(ImageSource current,ImageSource candidate){
        if(current==null)return candidate;
        if(candidate==null||candidate==current||!(current is BitmapSource))return current;
        if(!(candidate is BitmapSource))return candidate;
        bool a=CatalogArtwork.Identify(current)!=null,b=CatalogArtwork.Identify(candidate)!=null;
        if(a!=b)return a?current:candidate;
        return Resolution(current)>=Resolution(candidate)?current:candidate;
    }
    internal static BitmapSource Artwork(params string[] sources){
        BitmapSource best=null;
        for(int i=0;i<sources.Length;i++){
            string path=sources[i];
            if(String.IsNullOrWhiteSpace(path))continue;
            int j=0;
            while(j<i&&!String.Equals(path,sources[j],StringComparison.OrdinalIgnoreCase))j++;
            if(j<i)continue;
            best=(BitmapSource)Prefer(best,ReadIcon(path));
            if(Resolution(best)>=IconStore.OriginalEdge&&CatalogArtwork.Identify(best)!=null)break;
        }
        return best;
    }
    static Entry Add(Dictionary<string,Entry> items,string key,string name,int rank,params string[] sources){
        if(String.IsNullOrWhiteSpace(key)||Unwanted(name,key))return null;
        key=key.ToLowerInvariant();
        Entry current;
        if(items.TryGetValue(key,out current)){
            Alias(current,null,name);
            current.Rank=Math.Min(current.Rank,rank);
            if(Resolution(current.Icon)<144)current.Icon=Prefer(current.Icon,Artwork(sources));
            return current;
        }
        var icon=Artwork(sources);
        // Keep a named Start application even if Windows only has its generic
        // icon. The generic bitmap is not a valid basis for grouping anything.
        if(icon==null)icon=Generic(".exe");
        if(icon==null||(rank>=5&&CatalogArtwork.Identify(icon)==null))return null;
        current=new Entry{Key=key,Name=name,Icon=icon,Rank=rank};
        items.Add(key,current);
        return current;
    }
    static string CleanFile(string value){
        if(String.IsNullOrWhiteSpace(value))return "";
        string path=Environment.ExpandEnvironmentVariables(value.Trim());
        if(path.StartsWith("@"))path=path.Substring(1);
        int end=path.IndexOf('"',1);
        if(path.StartsWith("\"")&&end>0)path=path.Substring(1,end-1);
        else path=Regex.Replace(path,@",\s*-?\d+$","").Trim('"');
        return path;
    }
    static string RegistryText(RegistryKey key,string field){
        return key==null?"":Convert.ToString(key.GetValue(field,null,RegistryValueOptions.DoNotExpandEnvironmentNames)).Trim();
    }
    static void Game(Dictionary<string,Entry> items,string id,string name,string urlFile=null){
        var match=steam.Match(id);if(!match.Success)return;
        string primary="",install="",fileIcon="";
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})try{
            using(var hive=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
            using(var reg=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Steam App "+match.Groups[1].Value)){
                if(reg==null)continue;
                primary=CleanFile(RegistryText(reg,"DisplayIcon"));
                install=CleanFile(RegistryText(reg,"InstallLocation"));break;
            }
        }catch{}
        if(urlFile!=null)try{
            foreach(var line in File.ReadAllLines(urlFile))if(line.StartsWith("IconFile=",StringComparison.OrdinalIgnoreCase))
                fileIcon=CleanFile(line.Substring(9));
        }catch{}
        var entry=Add(items,"game:steam:"+match.Groups[1].Value,name,1,Local(primary)?primary:null,
            Local(fileIcon)?fileIcon:null,DockApps.Prefix+id);
        if(entry==null)return;
        if(urlFile!=null&&CatalogArtwork.Identify(entry.Icon)==null&&Local(fileIcon))
            entry.Icon=ReadIcon(fileIcon)??entry.Icon;
        Alias(entry,Extra(id),null);Alias(entry,urlFile,null);Alias(entry,DockApps.Prefix+id,null);
        if(Local(install)&&Directory.Exists(install)){
            string full=Path.GetFullPath(install).TrimEnd('\\');
            if(full.Length>5&&full.IndexOf('\\',3)>0)entry.GameDirectory=full.ToLowerInvariant()+"\\";
        }
    }
    static int VariantScore(string path,string stem,int nominal){
        string key=Path.GetFileNameWithoutExtension(path);
        if(!key.Equals(stem,StringComparison.OrdinalIgnoreCase)&&!key.StartsWith(stem+".",StringComparison.OrdinalIgnoreCase))return -1;
        string suffix=key.Substring(stem.Length).ToLowerInvariant();
        if(suffix.Contains("contrast-")||suffix.Contains("lightunplated"))return -1;
        int rank=suffix.Contains("altform-unplated")?2000:0;
        var match=Regex.Match(suffix,@"targetsize-(\d+)");
        int size=nominal,value;
        if(match.Success&&Int32.TryParse(match.Groups[1].Value,out value))size=value;
        else{
            match=Regex.Match(suffix,@"scale-(\d+)");
            if(match.Success&&Int32.TryParse(match.Groups[1].Value,out value))size=nominal*Math.Min(value,500)/100;
        }
        // A tiny unplated asset must not beat a full-resolution application
        // logo. Within the same resolution class prefer unplated artwork.
        return (size>=144?8000:size>=96?4000:0)+rank+Math.Min(size,512);
    }
    static string PackageFile(string root,string path){
        if(String.IsNullOrWhiteSpace(path)||Path.IsPathRooted(path))return null;
        string file=Path.GetFullPath(Path.Combine(root,path));
        return file.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase)?file:null;
    }
    // Some installations return the same generic shell bitmap for every
    // packaged app. Read each application's own logo, not its package logo.
    static BitmapSource PackageLogo(string root,string id,out string executable){
        executable=null;
        if(!Local(root)||!id.Contains("!"))return null;
        try{
            root=Path.GetFullPath(root).TrimEnd('\\');
            string file=Path.Combine(root,"AppxManifest.xml");
            if(!File.Exists(file))return null;
            var xml=new System.Xml.XmlDocument{XmlResolver=null};
            using(var reader=System.Xml.XmlReader.Create(file,new System.Xml.XmlReaderSettings{
                XmlResolver=null,DtdProcessing=System.Xml.DtdProcessing.Prohibit,MaxCharactersInDocument=4000000
            }))xml.Load(reader);
            var appId=id.Substring(id.LastIndexOf('!')+1);
            foreach(System.Xml.XmlElement app in xml.SelectNodes("//*[local-name()='Applications']/*[local-name()='Application']")){
                if(!app.GetAttribute("Id").Equals(appId,StringComparison.OrdinalIgnoreCase))continue;
                string exe=PackageFile(root,app.GetAttribute("Executable"));
                if(Exe(exe)&&File.Exists(exe))executable=exe;
                var visual=app.SelectSingleNode("*[local-name()='VisualElements']") as System.Xml.XmlElement;
                if(visual==null)continue;
                BitmapSource logo=null;
                foreach(string attribute in new[]{"Square44x44Logo","Square150x150Logo","SmallLogo","Logo"}){
                    string path=PackageFile(root,visual.GetAttribute(attribute));
                    if(path==null)continue;
                    var folder=Path.GetDirectoryName(path);
                    if(!Directory.Exists(folder))continue;
                    string stem=Path.GetFileNameWithoutExtension(path),best=null;
                    if(stem.IndexOfAny(Path.GetInvalidFileNameChars())>=0)continue;
                    int value=-1;
                    foreach(string image in Directory.GetFiles(folder,stem+"*.png")){
                        int score=VariantScore(image,stem,attribute=="Square44x44Logo"?44:attribute=="SmallLogo"?30:150);
                        if(score>value){best=image;value=score;}
                    }
                    if(best!=null)try{
                        logo=(BitmapSource)Prefer(logo,IconStore.DecodeCatalog(best));
                        if(Resolution(logo)>=144&&CatalogArtwork.Identify(logo)!=null)return logo;
                    }catch{}
                }
                return logo;
            }
        }catch{}
        return null;
    }
    static void ShellItems(Dictionary<string,Entry> items){
        object shell=null,folder=null,apps=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            folder=Get(shell,"NameSpace","shell:AppsFolder");
            apps=Get(folder,"Items");
            int count=Convert.ToInt32(Get(apps,"Count"));
            for(int i=0;i<count;i++){
                object app=null;
                try{
                    app=Get(apps,"Item",i);
                    string target=Property(app,"System.Link.TargetParsingPath");
                    string id=Property(app,"System.AppUserModel.ID");
                    string launch=Convert.ToString(Get(app,"Path"));
                    if(id.Length==0)id=launch;
                    if(id.Length==0)continue;
                    string name=Label(Convert.ToString(Get(app,"Name")),null);
                    if(steam.IsMatch(id)){Game(items,id,name);continue;}
                    if(Unwanted(name,id)||nonApplication.IsMatch(target))continue;
                    string uri=DockApps.Prefix+id;
                    string key=ProgramKey(id,target);
                    Entry entry;
                    if(Exe(target)){
                        if(noise.IsMatch(Path.GetFileNameWithoutExtension(target)))continue;
                        string exe=Path.GetFileName(target).ToLowerInvariant();
                        if(exe=="msiexec.exe")continue;
                        bool direct=key.Equals(target,StringComparison.OrdinalIgnoreCase);
                        entry=Add(items,key,name,2,Local(id)?target:uri,direct?target:null);
                        if(entry!=null){
                            if(direct)Alias(entry,Extra(id),null);
                            if(exe=="qqsclauncher.exe"&&name.Equals("TIM",StringComparison.OrdinalIgnoreCase)){
                                string main=Path.Combine(Path.GetDirectoryName(target),"TIM.exe");
                                if(File.Exists(main))Alias(entry,main,null);
                            }
                            if(exe=="sunnydock.exe")entry.Icon=Settings.Logo;
                        }
                    }else if(id.Contains("!")&&!Local(id)&&id.IndexOfAny(new[]{'/','\\',':'})<0)
                    {
                        string executable;
                        var logo=PackageLogo(Property(app,"System.AppUserModel.PackageInstallPath"),id,out executable);
                        entry=Add(items,key,name,2,uri,executable);
                        if(entry!=null){
                            if(logo!=null&&CatalogArtwork.Identify(logo)!=null)entry.Icon=Prefer(logo,entry.Icon);
                            Alias(entry,executable,null);
                        }
                    }
                    else if((Local(target)&&target.EndsWith(".msc",StringComparison.OrdinalIgnoreCase))||
                        target.StartsWith("::{",StringComparison.Ordinal)||target.StartsWith("shell:::",StringComparison.OrdinalIgnoreCase)){
                        bool explorer=id.Equals("Microsoft.Windows.Explorer",StringComparison.OrdinalIgnoreCase);
                        entry=Add(items,key,name,explorer?1:4,uri,explorer?key:target);
                    }else{
                        // Shell verbs, app aliases and local management tools
                        // can have no conventional .exe in TargetParsingPath.
                        entry=Add(items,key,name,3,uri,Exe(id)?id:null);
                    }
                    if(entry!=null){
                        if(!id.Contains("://")&&!id.Contains("@"))Alias(entry,uri,null);
                        if(launch.Length!=0&&!launch.Contains("://")&&!launch.Contains("@"))
                            Alias(entry,DockApps.Prefix+launch,null);
                    }
                }catch{}finally{Drop(app);}
            }
        }finally{Drop(apps);Drop(folder);Drop(shell);}
    }
    static void Programs(Dictionary<string,Entry> items,object shell,string folder,bool recurse,int rank){
        if(String.IsNullOrEmpty(folder)||!Local(folder)||!Directory.Exists(folder))return;
        var queue=new Queue<string>();queue.Enqueue(folder);
        while(queue.Count>0){
            string dir=queue.Dequeue();
            try{
                if(recurse)foreach(string sub in Directory.GetDirectories(dir))
                    if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0)queue.Enqueue(sub);
                foreach(string file in Directory.GetFiles(dir)){
                    string ext=Path.GetExtension(file).ToLowerInvariant();
                    if(ext!=".exe"&&ext!=".lnk"&&ext!=".url")continue;
                    if((File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)continue;
                    string name=Label(Path.GetFileNameWithoutExtension(file),null);
                    if(String.IsNullOrEmpty(name)||noise.IsMatch(name))continue;
                    object link=null;
                    try{
                        if(ext==".url"){
                            if(new System.IO.FileInfo(file).Length>16384)continue;
                            foreach(var line in File.ReadAllLines(file))
                                if(line.StartsWith("URL=steam:",StringComparison.OrdinalIgnoreCase))Game(items,line.Substring(4),name,file);
                            continue;
                        }
                        string target=file;
                        if(ext==".lnk"){
                            link=Get(shell,"CreateShortcut",file);
                            target=Convert.ToString(Get(link,"TargetPath"));
                        }
                        if(!Exe(target)||!File.Exists(target))continue;
                        var exe=Path.GetFileNameWithoutExtension(target);
                        if(noise.IsMatch(exe)||helper.IsMatch(exe+".exe")||exe.Equals("powershell",StringComparison.OrdinalIgnoreCase))continue;
                        Entry entry;
                        if(!items.TryGetValue(target,out entry)||Resolution(entry.Icon)<144){
                            string ico=link==null?null:CleanFile(Convert.ToString(Get(link,"IconLocation")));
                            if(!Local(ico)||!ico.EndsWith(".ico",StringComparison.OrdinalIgnoreCase))ico=null;
                            entry=Add(items,target,name,rank,ico,target,file);
                        }else entry.Rank=Math.Min(entry.Rank,rank);
                        if(entry!=null)Alias(entry,null,name);
                    }catch{}finally{Drop(link);}
                }
            }catch{}
        }
    }
    static void Registered(Dictionary<string,Entry> items,RegistryHive hive,RegistryView view,bool installed){
        using(var parent=RegistryKey.OpenBaseKey(hive,view))
        using(var list=parent.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\"+(installed?"Uninstall":"App Paths"))){
            if(list==null)return;
            foreach(var child in list.GetSubKeyNames())try{
                using(var key=list.OpenSubKey(child)){
                    if(key==null)continue;
                    string path=CleanFile(RegistryText(key,installed?"DisplayIcon":""));
                    if(!Exe(path)||items.ContainsKey(path)||helper.IsMatch(Path.GetFileName(path))||!File.Exists(path))continue;
                    if(path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+"\\",StringComparison.OrdinalIgnoreCase))continue;
                    if(installed&&RegistryText(key,"SystemComponent")=="1")continue;
                    string name=Label(installed?RegistryText(key,"DisplayName"):FileLabel(path),null);
                    if(Unwanted(name,path)||helper.IsMatch(name)||Regex.IsMatch(name,
                        @"(?:Desktop Runtime|Redistributable|驱动程序包|Microsoft Windows .*Runtime|Microsoft Office .* - [a-z]{2}-|^Microsoft \(R\) Contacts Import Tool$|^Windows Contacts$|^Internet Explorer$)",RegexOptions.IgnoreCase))continue;
                    if(!installed&&!Path.GetFileName(path).Equals(child,StringComparison.OrdinalIgnoreCase))continue;
                    Add(items,path,name,5,path);
                }
            }catch{}
        }
    }
    static bool stocked;
    static int generation;
    public static int Version{get{lock(Gate)return generation;}}
    // An empty first scan must still get its scheduled retry at sign-in.
    internal static int LoadedVersion{get{lock(Gate)return ready&&current.Count>0?generation:-1;}}
    static void Build(){
        var all=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        object shell=null;
        try{
            if(!stocked){
                foreach(string ext in new[]{".exe",".lnk",".url",".dat"})try{CatalogArtwork.MarkStock(Generic(ext));}catch{}
                stocked=true;
            }
            try{ShellItems(all);}catch{}
            try{
                shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                Programs(all,shell,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),false,0);
                Programs(all,shell,Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),false,0);
                Programs(all,shell,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                       @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"),false,0);
                Programs(all,shell,Environment.GetFolderPath(Environment.SpecialFolder.Programs),true,3);
                Programs(all,shell,Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),true,3);
            }catch{}
            foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
                foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
                    foreach(bool installed in new[]{false,true})try{Registered(all,hive,view,installed);}catch{}
        }catch{}finally{
            Drop(shell);
            var result=new List<DockApp>(all.Values);
            result.Sort(delegate(DockApp a,DockApp b){
                int x=((Entry)a).Rank.CompareTo(((Entry)b).Rank);
                return x==0?StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name):x;
            });
            lock(Gate){
                if(result.Count>0||!ready){current=result;generation++;}
                ready=true;busy=false;collecting=null;
                next=DateTime.UtcNow.AddMinutes(result.Count>0?5:1);
            }
        }
    }
}
