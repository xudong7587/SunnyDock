using System;
using System.Drawing;
using System.Runtime.InteropServices;

// The compositor owns the window pixels. Both the preview shelf and the
// minimize animation only control a destination rectangle and opacity.
internal sealed class WindowThumbnail:IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Box {public int left,top,right,bottom;}
    [StructLayout(LayoutKind.Sequential)]
    struct Properties {
        public int flags;
        public Box dest,source;
        public byte opacity;
        public int visible,clientOnly;
    }
    [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(IntPtr dst,IntPtr src,out IntPtr thumb);
    [DllImport("dwmapi")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb,out Size size);
    [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb,ref Properties props);
    [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(IntPtr thumb);

    IntPtr handle;
    internal readonly Size Size;
    WindowThumbnail(IntPtr handle,Size size){this.handle=handle;Size=size;}
    internal static WindowThumbnail Open(IntPtr destination,IntPtr source){
        IntPtr handle;
        if(DwmRegisterThumbnail(destination,source,out handle)!=0)return null;
        Size size;
        if(DwmQueryThumbnailSourceSize(handle,out size)==0&&size.Width>=32&&size.Height>=24)
            return new WindowThumbnail(handle,size);
        DwmUnregisterThumbnail(handle);
        return null;
    }
    internal bool Draw(Rectangle bounds,byte opacity){
        if(handle==IntPtr.Zero||bounds.Width<=0||bounds.Height<=0)return false;
        var props=new Properties{flags=1|4|8|16,visible=1,clientOnly=0,opacity=opacity,
            dest=new Box{left=bounds.Left,top=bounds.Top,right=bounds.Right,bottom=bounds.Bottom}};
        return DwmUpdateThumbnailProperties(handle,ref props)==0;
    }
    public void Dispose(){
        if(handle!=IntPtr.Zero)DwmUnregisterThumbnail(handle);
        handle=IntPtr.Zero;
    }
}
