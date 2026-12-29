using System;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SunnyDockTheme {
    internal static class WebPicture {
        static InvalidDataException Invalid(){return new InvalidDataException("主题包含无效的 WebP 图标。");}
        static int Size(byte[] b,int p){return 1+b[p]+(b[p+1]<<8)+(b[p+2]<<16);}

        // Only accept static, metadata-free WebP. Bound both the declared
        // canvas and the encoded frame before asking WIC to allocate pixels.
        static void Check(byte[] b,out int width,out int height){
            width=height=0;
            if(b.Length<20||Encoding.ASCII.GetString(b,0,4)!="RIFF"||
                BitConverter.ToInt32(b,4)!=b.Length-8||Encoding.ASCII.GetString(b,8,4)!="WEBP")throw Invalid();
            int cw=0,ch=0;
            bool alpha=false;
            for(int p=12;p<b.Length;){
                if(b.Length-p<8||width!=0)throw Invalid();
                string chunk=Encoding.ASCII.GetString(b,p,4);
                int n=BitConverter.ToInt32(b,p+4);p+=8;
                if(n<=0||n+(long)(n&1)>b.Length-p)throw Invalid();
                if(chunk=="VP8X"){
                    if(p!=20||n!=10||(BitConverter.ToUInt32(b,p)&~16u)!=0)throw Invalid();
                    cw=Size(b,p+4);ch=Size(b,p+7);
                }else if(chunk=="ALPH"){
                    if(cw==0||alpha)throw Invalid();
                    alpha=true;
                }else if(chunk=="VP8 "){
                    if(n<10||b[p+3]!=157||b[p+4]!=1||b[p+5]!=42)throw Invalid();
                    width=BitConverter.ToUInt16(b,p+6)&16383;
                    height=BitConverter.ToUInt16(b,p+8)&16383;
                }else if(chunk=="VP8L"){
                    if(n<5||b[p]!=47||alpha)throw Invalid();
                    int bits=BitConverter.ToInt32(b,p+1);
                    width=1+(bits&16383);height=1+((bits>>14)&16383);
                }else throw Invalid();
                p+=n+(n&1);
            }
            if(width<1||height<1||width>2048||height>2048||
                (cw!=0&&(width!=cw||height!=ch)))throw Invalid();
        }

        internal static byte[] ToPng(byte[] input){
            int w,h;Check(input,out w,out h);
            using(var stream=new MemoryStream(input,false))
            using(var target=new MemoryStream()){
                BitmapDecoder decoder;
                try{
                    decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                }catch(NotSupportedException ex){
                    throw new InvalidDataException("此电脑无法解码 WebP。请在 Microsoft Store 安装或更新「WebP 图像扩展」，然后重试。",ex);
                }
                if(decoder.Frames.Count!=1)throw Invalid();
                BitmapSource frame=decoder.Frames[0];
                if(frame.PixelWidth!=w||frame.PixelHeight!=h)throw Invalid();
                if(frame.Format!=PixelFormats.Bgra32)
                    frame=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
                // Straight BGRA preserves fractional alpha and thin edges.
                // Construct a clean 96 DPI source with no inherited metadata.
                byte[] raw=new byte[w*h*4];
                frame.CopyPixels(raw,w*4,0);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,raw,w*4)));
                png.Save(target);
                return target.ToArray();
            }
        }
    }
}
