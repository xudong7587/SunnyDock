using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public static class IconStore {
 static readonly Dictionary<string,BitmapSource> images=new Dictionary<string,BitmapSource>();
 static string Store {get{return Path.Combine(Shell.Dir,"icons");}}
 public static BitmapSource Decode(string path){
    using(var s=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
       if(s.Length>32*1024*1024)throw new Exception("请选用小于 32 MB 的图标");
       BitmapDecoder d=BitmapDecoder.Create(s,BitmapCreateOptions.DelayCreation,BitmapCacheOption.OnDemand);
       var b=d.Frames.OrderByDescending(f=>f.PixelWidth).First();
       if((long)b.PixelWidth*b.PixelHeight>36000000)throw new Exception("图像尺寸太大");
       BitmapSource src=b;
       if(Math.Max(b.PixelWidth,b.PixelHeight)>512){
          double ratio=512.0/Math.Max(b.PixelWidth,b.PixelHeight);
          src=new TransformedBitmap(b,new ScaleTransform(ratio,ratio));
       }
       src=new FormatConvertedBitmap(src,PixelFormats.Pbgra32,null,0);
       int w=src.PixelWidth,h=src.PixelHeight;var buf=new byte[w*h*4];src.CopyPixels(buf,w*4,0);
       var bmp=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,buf,w*4);bmp.Freeze();return bmp;
    }
 }
 public static BitmapSource Get(string key){
    string name=LocalStudio.AssetFor(key);if(String.IsNullOrEmpty(name)||Path.GetFileName(name)!=name)return null;
    BitmapSource src;if(images.TryGetValue(name,out src))return src;
    try{return images[name]=Decode(Path.Combine(Store,name));}catch{return null;}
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
       images.Clear();images[name]=src;
    }
    Looks.Update();
 }
}
