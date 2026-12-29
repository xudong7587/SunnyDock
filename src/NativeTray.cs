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
            if(ClickOnly){
                if(!Visible().Contains(key))return 3;
                var action=DockTray.ClickAsync(TrayPin.Resolve(key),right);
                return action.Wait(4500)&&action.Result?0:3;
            }
            // Re-read after the slow Explorer scan in case a drag finished meanwhile.
            if(File.Exists(profile)){
                Looks.data=json.Deserialize<Looks>(File.ReadAllText(profile));
                Looks.data.InitWidgets();
            }
            Publish();
            return 0;
        }catch{return 1;}
        finally{DockTray.Stop();}
    }
    // Unmatched UI Automation names may contain private notification text.
    // Never export them, or count them when matching native drop positions.
    internal static IEnumerable<string> Visible(){
        return Widgets.Visible().Where(k=>{
            if(!TrayPin.Valid(k))return true;
            var item=TrayPin.Resolve(k);
            return item!=null&&item.Identity.Size!=0;
        });
    }
    // The resident popup already owns a live snapshot, so publish edits
    // immediately without starting a second process or scanning Explorer.
    internal static void Publish(){
        try{
            if(Directory.Exists(Shell.Dir)&&Link(Shell.Dir))throw new IOException();
            var entries=new List<object>();
            var keep=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folder=Path.Combine(Shell.Dir,"native-tray");
            foreach(string id in Visible().Where(TrayPin.Valid)){
                var item=TrayPin.Resolve(id);
                if(item==null||item.Identity.Size==0)continue;
                string label=DockTray.Label(item.BaseKey.Substring(5));
                if(Active)DockTray.ReadVisibleIcon(item);
                var image=Widgets.Theme(id)??item.PopupImage??(item.Icon as BitmapSource);
                string art=image==null?"":WriteIcon(folder,image,keep);
                entries.Add(new{key=id,label=label,art=art});
            }
            WriteIfChanged(Path.Combine(Shell.Dir,"native-tray.json"),Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(entries)));
            if(!Active)return;
            // Retire only our generated thumbnails, only after a successful swap.
            try{
                if(Directory.Exists(folder)&&!Link(folder))
                    foreach(string path in Directory.GetFiles(folder,"icon-*.png")){
                        if(keep.Contains(path)||!Regex.IsMatch(Path.GetFileName(path),@"\Aicon-[a-f0-9]{64}\.png\z"))continue;
                        if(!Link(path))File.Delete(path);
                    }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }catch(Exception e){if(Active)throw;Shell.Log("Tray snapshot: "+e.GetType().Name);}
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
