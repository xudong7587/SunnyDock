using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public static partial class LocalStudio {
    // Match StartCatalog's extra entry key, including before the alias
    // index is ready. A shortcut to a script is not the shell hosting it.
    internal static string ScriptIconKey(string id){return "start:entry:"+Hash(id.ToLowerInvariant());}
}

// A launch entry keeps its Windows identity even if several entries share
// one themed icon (e.g. PowerShell and its x86 counterpart).
internal sealed class StartProgram {
    public string Id,Name,Key;
    public DateTime Added;
    internal string Shortcut;
    internal ImageSource Original;
    internal string MenuKey {get{return (DockApps.Prefix+Id).ToLowerInvariant();}}
    internal string EntryKey;
    internal string DesignKey {get{return EntryKey??Key;}}
    internal bool MatchesProcess(string key){
        if(String.Equals(Key,key,StringComparison.OrdinalIgnoreCase))return true;
        if(key.StartsWith(DockApps.Prefix,StringComparison.OrdinalIgnoreCase))
            return String.Equals(Id,key.Substring(DockApps.Prefix.Length),StringComparison.OrdinalIgnoreCase);
        return Key.StartsWith("game:steam:",StringComparison.Ordinal)&&StartCatalog.IsGameProcess(Key,key);
    }
    internal ImageSource Artwork {
        get{
            if(String.Equals(Key,Shell.Exe,StringComparison.OrdinalIgnoreCase))return Settings.Logo;
            var catalog=StartPrograms.CatalogIcon(MenuKey,Key);
            // Release a temporary first-scan fallback if the completed
            // catalogue now owns an equivalent or better original.
            if(catalog!=null&&StartCatalog.Prefer(catalog,Original)==catalog){
                Original=null;
                return catalog;
            }
            return Original;
        }
    }

    public void Launch(){
        if(String.Equals(Key,Shell.Exe,StringComparison.OrdinalIgnoreCase)&&
           String.Equals(Name,"SunnyDock",StringComparison.OrdinalIgnoreCase)){
            NativeTools.OpenSettings();return;
        }
        try{
            if(StartPrograms.Open(this))return;
            if(!String.IsNullOrEmpty(Shortcut)&&File.Exists(Shortcut)){
                using(Process.Start(new ProcessStartInfo(Shortcut){UseShellExecute=true})){}
                return;
            }
        }catch{}
        MessageBox.Show("无法启动 "+Name+"，请确认应用仍已安装。","SunnyDock",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    public FrameworkElement Icon(double size){
        if(NativeTools.ResidentStart)return StartIconCache.Icon(this,size);
        string uri=MenuKey;
        var theme=IconStore.Get(uri);
        string art=uri;
        if(theme==null&&EntryKey!=null){theme=IconStore.Get(EntryKey);art=EntryKey;}
        if(theme==null){theme=IconStore.Get(Key);art=Key;}
        if(theme!=null)return AppArtwork.Create(art,theme,size,false,true);
        ImageSource src=Artwork;
        if(src==null)return Initial(size);
        return AppArtwork.Create(Key,src,size,Looks.data.frames,
            String.Equals(Key,Shell.Exe,StringComparison.OrdinalIgnoreCase));
    }
    internal FrameworkElement Initial(double size){
        return new TextBlock{Text=Name.Substring(0,1),Width=size,Height=size,
            FontSize=size*.68,TextAlignment=TextAlignment.Center,Foreground=Brushes.DimGray};
    }
}

internal static class StartPrograms {
    static readonly List<FileSystemWatcher> folders=new List<FileSystemWatcher>();
    static int generation;
    // A directory notification only marks the catalogue dirty. Shell COM
    // enumeration stays on its worker and never runs in a watcher callback.
    internal static void Watch(){
        if(Shell.StudioTesting||folders.Count!=0)return;
        foreach(var location in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms}){
            FileSystemWatcher w=null;
            try{
                string path=Environment.GetFolderPath(location);
                if(!Directory.Exists(path))continue;
                w=new FileSystemWatcher(path){IncludeSubdirectories=true,
                    NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite};
                FileSystemEventHandler change=delegate{System.Threading.Interlocked.Increment(ref generation);};
                w.Created+=change;w.Deleted+=change;w.Changed+=change;
                w.Renamed+=delegate{System.Threading.Interlocked.Increment(ref generation);};
                w.Error+=delegate{System.Threading.Interlocked.Increment(ref generation);};
                w.EnableRaisingEvents=true;
                folders.Add(w);
            }catch{if(w!=null)w.Dispose();}
        }
    }
    internal static int Generation {get{return System.Threading.Volatile.Read(ref generation);}}
    internal static void Stop(){
        foreach(var w in folders)w.Dispose();
        folders.Clear();
    }
    static readonly StringComparer IgnoreCase=StringComparer.OrdinalIgnoreCase;
    static object Get(object obj,string field,params object[] args){
        if(obj==null)return null;
        try{return obj.GetType().InvokeMember(field,BindingFlags.GetProperty|BindingFlags.InvokeMethod,null,obj,args);}
        catch{return null;}
    }
    static void Release(object obj){
        if(obj!=null&&Marshal.IsComObject(obj))try{Marshal.ReleaseComObject(obj);}catch{}
    }
    // Invoke the registered item itself so desktop launch arguments, links,
    // and packaged applications are handled exactly as they are by Explorer.
    internal static bool Open(StartProgram app){
        if(app.Id.StartsWith("shortcut:",StringComparison.Ordinal))return false;
        object shell=null,folder=null,item=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            folder=Get(shell,"NameSpace","shell:AppsFolder");
            item=Get(folder,"ParseName",app.Id);
            if(item==null)return false;
            item.GetType().InvokeMember("InvokeVerb",BindingFlags.InvokeMethod|BindingFlags.OptionalParamBinding,
                null,item,new object[]{Type.Missing});
            return true;
        }catch{return false;}
        finally{Release(item);Release(folder);Release(shell);}
    }

    static Dictionary<string,ImageSource> Index(){
        var map=new Dictionary<string,ImageSource>(IgnoreCase);
        if(NativeTools.ResidentStart)return map;
        foreach(var item in StartCatalog.Snapshot()){
            if(item.Icon==null)continue;
            map[item.Key]=item.Icon;
            var entry=item as StartCatalog.Entry;
            if(entry!=null)foreach(string alias in entry.OtherKeys)if(!map.ContainsKey(alias))map.Add(alias,item.Icon);
        }
        return map;
    }
    // The UI only reads frozen images. Refresh aliases when the background
    // catalog finishes scanning; don't re-run icon extraction on each hover.
    static int version=-1;
    static Dictionary<string,ImageSource> images;
    internal static ImageSource CatalogIcon(string uri,string key){
        int next=StartCatalog.Version;
        if(version!=next){images=Index();version=next;}
        ImageSource src;
        return images.TryGetValue(key,out src)||images.TryGetValue(uri,out src)?src:null;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfoIcon {
        public IntPtr handle;public int index;public uint attributes;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string display;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string type;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path,uint attributes,out FileInfoIcon info,int size,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    internal static ImageSource FileIcon(string path){
        if(String.IsNullOrEmpty(path)||path.Length<3||path[1]!=':')return null;
        FileInfoIcon info;
        SHGetFileInfo(path,0,out info,Marshal.SizeOf(typeof(FileInfoIcon)),0x100);
        if(info.handle==IntPtr.Zero)return null;
        try{
            var src=Imaging.CreateBitmapSourceFromHIcon(info.handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();return src;
        }finally{DestroyIcon(info.handle);}
    }
    static void Shortcuts(Dictionary<string,FileInfo> entries,string root){
        if(String.IsNullOrEmpty(root))return;
        try{
            foreach(var file in new DirectoryInfo(root).GetFiles()){
                if((file.Attributes&(FileAttributes.Hidden|FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)continue;
                if(!IgnoreCase.Equals(file.Extension,".lnk")&&!IgnoreCase.Equals(file.Extension,".url")&&!IgnoreCase.Equals(file.Extension,".exe"))continue;
                string name=Path.GetFileNameWithoutExtension(file.Name);
                if(!entries.ContainsKey(name))entries[name]=file;
            }
            foreach(var sub in new DirectoryInfo(root).GetDirectories())
                if((sub.Attributes&(FileAttributes.Hidden|FileAttributes.ReparsePoint))==0)Shortcuts(entries,sub.FullName);
        }catch{}
    }
    public static List<StartProgram> Load(){
        var rows=new List<StartProgram>();
        var ids=new HashSet<string>(IgnoreCase);
        var links=new Dictionary<string,FileInfo>(IgnoreCase);
        Shortcuts(links,Environment.GetFolderPath(Environment.SpecialFolder.Programs));
        Shortcuts(links,Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms));
        object shell=null,folder=null,items=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            folder=Get(shell,"NameSpace","shell:AppsFolder");
            items=Get(folder,"Items");
            int count=Convert.ToInt32(Get(items,"Count"));
            for(int n=0;n<count;n++){
                object item=null;
                try{
                    item=Get(items,"Item",n);
                    string id=Convert.ToString(Get(item,"Path"));
                    string name=Convert.ToString(Get(item,"Name")).Trim();
                    if(String.IsNullOrEmpty(id)||name.Length==0||!ids.Add(id))continue;
                    string target=Convert.ToString(Get(item,"ExtendedProperty","System.Link.TargetParsingPath")).Trim();
                    string identity=Convert.ToString(Get(item,"ExtendedProperty","System.AppUserModel.ID")).Trim();
                    var app=new StartProgram{Id=id,Name=name,Key=StartCatalog.ProgramKey(identity.Length==0?id:identity,target)};
                    rows.Add(app);
                    FileInfo link;
                    if(links.TryGetValue(name,out link)){
                        app.Shortcut=link.FullName;app.Added=link.CreationTime;
                    }
                }catch{}finally{Release(item);}
            }
        }catch{}finally{Release(items);Release(folder);Release(shell);}
        // Normally AppsFolder already includes both Start menu directories.
        // Only expose the raw shortcuts if the shell namespace is unavailable.
        if(rows.Count==0)foreach(var pair in links){
            var file=pair.Value;
            rows.Add(new StartProgram{Id="shortcut:"+file.FullName.ToLowerInvariant(),Name=pair.Key,
                Key=file.FullName.ToLowerInvariant(),Shortcut=file.FullName,Added=file.CreationTime});
        }
        // The resident menu needs only launch metadata here. Its first page,
        // favorites and virtualized rows request artwork as needed.
        if(!NativeTools.ResidentStart)LoadOriginals(rows);
        SeparateShortcuts(rows);
        rows.Sort(delegate(StartProgram x,StartProgram y){return StringComparer.CurrentCultureIgnoreCase.Compare(x.Name,y.Name);});
        return rows;
    }
    // Only called on an STA worker, including for a missing theme file.
    internal static ImageSource ReadOriginal(StartProgram app){
        string uri=app.Id.StartsWith("shortcut:",StringComparison.Ordinal)?null:DockApps.Prefix+app.Id;
        string exe=StartCatalog.Exe(app.Key)?app.Key:null;
        string canonical=app.Key.StartsWith(DockApps.Prefix,StringComparison.OrdinalIgnoreCase)?app.Key:null;
        return StartCatalog.Artwork(uri,canonical,exe,app.Shortcut)??FileIcon(app.Shortcut)??FileIcon(exe);
    }
    static void LoadOriginals(List<StartProgram> rows){
        var originals=Index();
        foreach(var app in rows){
            ImageSource known;
            if(!originals.TryGetValue(app.Key,out known))originals.TryGetValue(app.MenuKey,out known);
            if(StartCatalog.Resolution(known)>=144&&CatalogArtwork.Identify(known)!=null)continue;
            try{
                // Ask for original artwork on this STA, never in Icon() on
                // the dispatcher. The system large-icon size may be only 32px.
                ImageSource image=ReadOriginal(app);
                if(image!=null&&StartCatalog.Prefer(known,image)!=known)app.Original=image;
            }catch{}
        }
    }
    internal static void SeparateShortcuts(List<StartProgram> rows){
        // Two different commands can point to the same executable. The
        // executable remains their fallback and their launch IDs never change.
        foreach(var group in rows.GroupBy(p=>p.Key,IgnoreCase)){
            if(!group.Select(p=>p.Name).Distinct(IgnoreCase).Skip(1).Any())continue;
            foreach(var p in group)
                if(!IgnoreCase.Equals(p.MenuKey,p.Key))
                    p.EntryKey=LocalStudio.ScriptIconKey("shortcut/"+p.Id);
        }
    }
}
