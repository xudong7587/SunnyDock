using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Short-lived tray bridge. Both operations resolve current Explorer identities,
// never a saved HWND, command line, tooltip, or action from the JSON cache.
internal static class NativeTray {
    internal static bool Active {get;private set;}
    internal static bool ClickOnly {get;private set;}

    internal static int Run(string key,bool right){
        Active=true;
        ClickOnly=key!=null;
        if(Shell.Bar==IntPtr.Zero)return 3;
        try{
            var json=new JavaScriptSerializer();
            if(Directory.Exists(Shell.Dir)&&Link(Shell.Dir))return 3;
            string profile=Path.Combine(Shell.Dir,"glass.json");
            // Don't invoke first-run setup or persist any settings in this process.
            if(File.Exists(profile)){
                var data=json.Deserialize<Looks>(File.ReadAllText(profile));
                if(data==null||data.art==null||data.rightOrder==null||data.widgetThemes==null)return 3;
                data.InitWidgets();
                Looks.data=data;
            }
            var scan=DockTray.GetAsync(false);
            if(!scan.Wait(6000)||DockTray.HiddenRevision==0||Shell.Bar==IntPtr.Zero)return 3;
            Shell.tray=scan.Result;
            var entries=new List<object>();
            var keep=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folder=Path.Combine(Shell.Dir,"native-tray");
            foreach(string id in Widgets.Visible().Where(TrayPin.Valid)){
                if(ClickOnly&&id!=key)continue;
                var item=TrayPin.Resolve(id);
                // Unmatched UI Automation names can contain private notification
                // text. Only validated owner identities supply exportable keys.
                if(item==null||item.Identity.Size==0)continue;
                if(ClickOnly){
                    var action=DockTray.ClickAsync(item,right);
                    return action.Wait(4500)&&action.Result?0:3;
                }
                string label=DockTray.Label(item.BaseKey.Substring(5));
                DockTray.ReadVisibleIcon(item);
                var image=Widgets.Theme(id)??item.PopupImage??(item.Icon as BitmapSource);
                string art=image==null?"":WriteIcon(folder,image,keep);
                entries.Add(new{key=id,label=label,art=art});
            }
            if(ClickOnly)return 3;
            WriteIfChanged(Path.Combine(Shell.Dir,"native-tray.json"),Encoding.UTF8.GetBytes(json.Serialize(entries)));
            // Retire only our generated thumbnails, only after a successful swap.
            try{
                if(Directory.Exists(folder)&&!Link(folder))
                    foreach(string path in Directory.GetFiles(folder,"icon-*.png")){
                        if(keep.Contains(path)||!Regex.IsMatch(Path.GetFileName(path),@"\Aicon-[a-f0-9]{64}\.png\z"))continue;
                        if(!Link(path))File.Delete(path);
                    }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return 0;
        }catch{return 1;}
        finally{DockTray.Stop();}
    }

    static bool Link(string path){return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;}
    static void WriteIfChanged(string path,byte[] bytes){
        if(File.Exists(path)){
            if(Link(path))throw new IOException();
            if(new FileInfo(path).Length==bytes.Length&&File.ReadAllBytes(path).SequenceEqual(bytes))return;
        }
        LocalStudio.Write(path,bytes);
    }
    static string WriteIcon(string folder,BitmapSource source,HashSet<string> keep){
        if(Directory.Exists(folder)&&Link(folder))throw new IOException();
        const int edge=96;
        double scale=(double)edge/Math.Max(source.PixelWidth,source.PixelHeight);
        if(scale<1)source=new TransformedBitmap(source,new ScaleTransform(scale,scale));
        var frame=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
        int w=frame.PixelWidth,h=frame.PixelHeight;
        var pixels=new byte[w*h*4];
        frame.CopyPixels(pixels,4*w,0);
        // Only detached pixels enter the cache. Do not carry source EXIF or text.
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,4*w)));
        using(var buffer=new MemoryStream())
        using(var sha=SHA256.Create()){
            encoder.Save(buffer);
            var bytes=buffer.ToArray();
            var hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            string path=Path.Combine(folder,"icon-"+hash+".png");
            if(keep.Add(path))WriteIfChanged(path,bytes);
            return path;
        }
    }
}
