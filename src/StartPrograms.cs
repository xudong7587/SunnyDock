using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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

    public void Launch(){
        if(String.Equals(Key,Shell.Exe,StringComparison.OrdinalIgnoreCase)&&
           String.Equals(Name,"SunnyDock",StringComparison.OrdinalIgnoreCase)){
            Dock.Configure();return;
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
        string uri=(DockApps.Prefix+Id).ToLowerInvariant();
        var theme=IconStore.Get(uri);
        string art=uri;
        if(theme==null){theme=IconStore.Get(Key);art=Key;}
        if(theme!=null)return AppArtwork.Create(art,theme,size,false,true);
        ImageSource src=StartPrograms.CatalogIcon(uri,Key)??Original;
        if(String.Equals(Key,Shell.Exe,StringComparison.OrdinalIgnoreCase))src=Settings.Logo;
        if(src==null)return new TextBlock{Text=Name.Substring(0,1),Width=size,Height=size,
            FontSize=size*.68,TextAlignment=TextAlignment.Center,Foreground=Brushes.DimGray};
        var image=new Image{Source=src,Width=size,Height=size,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return image;
    }
}

internal static class StartPrograms {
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
        return images.TryGetValue(uri,out src)||images.TryGetValue(key,out src)?src:null;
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
                    string target=Convert.ToString(Get(item,"ExtendedProperty","System.Link.TargetParsingPath"));
                    string key=StartCatalog.Exe(target)?target:DockApps.Prefix+id;
                    if(IgnoreCase.Equals(id,"Microsoft.Windows.Explorer"))
                        key=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                    else if(id.StartsWith("Microsoft.AutoGenerated.",StringComparison.OrdinalIgnoreCase)&&key==target){
                        string exe=Path.GetFileName(target).ToLowerInvariant();
                        if(exe=="powershell.exe"||exe=="cmd.exe"||exe=="wscript.exe"||exe=="rundll32.exe")
                            key=LocalStudio.ScriptIconKey(id);
                    }
                    var app=new StartProgram{Id=id,Name=name,Key=key.ToLowerInvariant()};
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
        var originals=Index();
        foreach(var app in rows){
            if(originals.ContainsKey(app.Key)||originals.ContainsKey(DockApps.Prefix+app.Id))continue;
            try{app.Original=FileIcon(app.Key)??FileIcon(app.Shortcut);}catch{}
        }
        rows.Sort(delegate(StartProgram x,StartProgram y){return StringComparer.CurrentCultureIgnoreCase.Compare(x.Name,y.Name);});
        return rows;
    }
}
