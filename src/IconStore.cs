using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public static class IconStore {
 // Leave enough pixels for magnification and high DPI, without retaining
 // every full-size master after opening Start. Reuse large scratch buffers.
 internal const int CatalogEdge=192;
 const int DisplayEdge=192,Capacity=256;
 // Start's 66-68 DIP tiles use a smaller display copy. The workshop keeps
 // its normal full quality and no master files are rewritten.
 internal static int OriginalEdge {get{return NativeTools.ResidentStart?128:CatalogEdge;}}
 [ThreadStatic] static byte[] displayPixels;
 static readonly char[] invalidName=Path.GetInvalidFileNameChars();
 static readonly Dictionary<string,BitmapSource> images=new Dictionary<string,BitmapSource>();
 static readonly Queue<string> age=new Queue<string>();
 static readonly HashSet<string> pending=new HashSet<string>();
 static string Store {get{return Path.Combine(Shell.Dir,"icons");}}
 public static BitmapSource Decode(string path){return Decode(path,512,false);}
 internal static BitmapSource DecodeCatalog(string path){return Decode(path,OriginalEdge,false);}
 static BitmapSource Decode(string path,int edge,bool display){
    using(var s=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
       if(s.Length>32*1024*1024)throw new Exception("请选用小于 32 MB 的图标");
       BitmapDecoder d=BitmapDecoder.Create(s,BitmapCreateOptions.DelayCreation,BitmapCacheOption.OnDemand);
       var b=d.Frames.OrderByDescending(f=>f.PixelWidth).First();
       if((long)b.PixelWidth*b.PixelHeight>36000000)throw new Exception("图像尺寸太大");
       BitmapSource src=b;
       if(Math.Max(b.PixelWidth,b.PixelHeight)>edge){
          double ratio=(double)edge/Math.Max(b.PixelWidth,b.PixelHeight);
          // Interpolate colour weighted by coverage. Transparent padding
          // may contain arbitrary RGB and must not tint the curved edge.
          if(display&&src.Format!=PixelFormats.Pbgra32)
              src=new FormatConvertedBitmap(src,PixelFormats.Pbgra32,null,0);
          src=new TransformedBitmap(src,new ScaleTransform(ratio,ratio));
       }
       src=new FormatConvertedBitmap(src,display?PixelFormats.Bgra32:PixelFormats.Pbgra32,null,0);
       int w=src.PixelWidth,h=src.PixelHeight;
       var buf=edge<=DisplayEdge?(displayPixels??(displayPixels=new byte[4*DisplayEdge*DisplayEdge])):new byte[w*h*4];
       src.CopyPixels(buf,w*4,0);
       if(display)return IconFrame.Display(buf,w,h);
       var bmp=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,buf,w*4);bmp.Freeze();return bmp;
    }
 }
 internal static string Asset(string key){
    if(String.IsNullOrEmpty(key))return null;
    string name=LocalStudio.AssetFor(key);
    if(String.IsNullOrEmpty(name)||name.IndexOfAny(invalidName)>=0)return null;
    return name;
 }
 public static BitmapSource Get(string key){return Load(Asset(key));}
 internal static BitmapSource Load(string name){
    if(name==null)return null;
    BitmapSource src;
    lock(images)if(images.TryGetValue(name,out src))return src;
    // Never hold this lock during I/O. A visible icon can overtake a queue
    // of offscreen ones without waiting for the preload pass to finish.
    try{
       var decoded=Decode(Path.Combine(Store,name),NativeTools.ResidentStart?144:DisplayEdge,true);
       if(decoded==null)return null;
       lock(images){
          if(images.TryGetValue(name,out src))return src;
          // StartIconCache already owns the active page. This smaller FIFO
          // only deduplicates shared theme assets across nearby requests.
          if(images.Count>=(NativeTools.ResidentStart?32:Capacity))images.Remove(age.Dequeue());
          age.Enqueue(name);return images[name]=decoded;
       }
    }catch{return null;}
 }
 internal static Task Preload(IEnumerable<string> keys){
    if(NativeTools.ResidentStart)return StartIconCache.Preload(keys);
    // Resolve aliases on the UI dispatcher. Only immutable asset names
    // cross into the worker, and only frozen images cross back.
    var batch=new List<string>();
    foreach(string key in keys){
       string name=Asset(key);if(name==null)continue;
       lock(images)if(!images.ContainsKey(name)&&pending.Add(name))batch.Add(name);
       if(batch.Count>=Capacity)break;
    }
    if(batch.Count==0)return Task.FromResult(false);
    return Task.Run(delegate{
       foreach(string name in batch){
          try{Load(name);}finally{lock(images)pending.Remove(name);}
       }
    });
 }
 public static void Set(string key,string path){
    if(string.IsNullOrEmpty(path))Looks.data.art.Remove(key);
    else{
       var src=Decode(path);
       Directory.CreateDirectory(Store);
       string name=Guid.NewGuid().ToString("N")+".png";
       var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(src));
       using(var stream=File.Create(Path.Combine(Store,name)))encoder.Save(stream);
       Looks.data.art[key]=name;
    }
    Looks.Update();
 }
}
