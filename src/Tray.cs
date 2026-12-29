using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using D = System.Drawing;
using AE = System.Windows.Automation.AutomationElement;

public class TrayItem
{
    public string Name;
    public string Key;
    public ImageSource Icon;
    internal BitmapSource PopupImage;
    internal bool DistinctStatus;
    internal string Executable;
    internal string BaseKey {get{return GroupKey(Key);}}
    internal static string GroupKey(string key){
        int i=key!=null&&key.StartsWith("tray:",StringComparison.OrdinalIgnoreCase)?key.IndexOf(':',5):-1;
        return i>5?key.Substring(0,i):key;
    }
    internal DockTray.Identity Identity;
    internal bool Overflow;
    internal uint MenuPid;
    // A single tray action normally has the short artwork key. Explorer can
    // add a second action later, so always persist the full notification ID.
    // Never persist the owner HWND, which changes on each process launch.
    internal string PinKey {
        get {
            if(Identity.Size==0||String.IsNullOrEmpty(Key))return Key;
            return BaseKey+":"+(Identity.Guid==Guid.Empty
                ?Identity.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)
                :Identity.Guid.ToString("N"));
        }
    }
    internal bool MatchesKey(string key){return Key==key||PinKey==key;}

    public void Click(bool right)
    {
        DockTray.Click(this, right);
    }
}

public static partial class DockTray
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr h,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool SetProp(IntPtr h,string name,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr RemoveProp(IntPtr h,string name);
    [DllImport("kernel32.dll")]static extern long GetTickCount64();
    const string HiddenByRust="SunnyDock.Rust.Hidden.1",Borrowed="SunnyDock.Rust.TrayClick.1";
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(D.Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint mode);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out D.Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder path,ref int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string cls,string title);
    [StructLayout(LayoutKind.Sequential)]
    internal struct Identity { public int Size; public IntPtr Owner; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref Identity id, out Bounds b);
    // Only the tray STA owns Explorer's automation objects. The UI receives
    // plain snapshots, so even an open overflow popup cannot pin old providers.
    sealed class TrayButton : TrayItem
    {
        internal AE Button;
        internal string Record,InitialTip;
        internal IntPtr Host;
        internal System.Windows.Rect Area=System.Windows.Rect.Empty;
        internal TrayItem Export()
        {
            return new TrayItem{Key=Key,Name=Name,Icon=Icon,PopupImage=PopupImage,
                Executable=Executable,Identity=Identity,MenuPid=MenuPid,Overflow=Overflow,DistinctStatus=DistinctStatus};
        }
    }
    static readonly object Gate = new object();
    static List<TrayButton> pinned = new List<TrayButton>();
    static List<TrayItem> hidden = new List<TrayItem>();
    static int hiddenRevision;
    internal static int HiddenRevision {get{lock(Gate)return hiddenRevision;}}
    public static List<TrayItem> Hidden { get { lock (Gate) return new List<TrayItem>(hidden); } }
    internal static TrayItem FindHidden(string key){
        lock(Gate)return hidden.Find(t=>t.MatchesKey(key));
    }
    static AE arrow;
    static IntPtr shell;

    static readonly Lazy<Task<Dispatcher>> worker=new Lazy<Task<Dispatcher>>(StartWorker);
    static Thread thread;
    static volatile bool stopping;
    static Task<Dispatcher> StartWorker()
    {
        var app=System.Windows.Application.Current;
        if(app!=null && app.CheckAccess())app.Exit+=delegate{Stop();};
        var ready=new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        thread=new Thread(delegate(){
            try
            {
                var loop=Dispatcher.CurrentDispatcher;
                ready.SetResult(loop);
                if(stopping)loop.InvokeShutdown();
                else Dispatcher.Run();
            }
            catch(Exception e)
            {
                if(!ready.TrySetException(e))Shell.Log("Tray worker: "+e.Message);
            }
            finally
            {
                automation=null;
                arrow=null;
                pinned.Clear();
                pictures.Clear();
                lock(Gate)hidden.Clear();
            }
        }){IsBackground=true,Name="SunnyDock.Tray",Priority=ThreadPriority.BelowNormal};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task;
    }

    internal static void Stop()
    {
        if(stopping)return;
        stopping=true;
        if(!worker.IsValueCreated)return;
        var task=worker.Value;
        if(task.Status==TaskStatus.RanToCompletion && !task.Result.HasShutdownStarted)
            task.Result.BeginInvokeShutdown(DispatcherPriority.Send);
        // Explorer may be unresponsive at logoff. Never wait indefinitely.
        if(thread!=null && thread!=Thread.CurrentThread)thread.Join(250);
    }

    sealed class Picture
    {
        internal byte[] Data;
        internal BitmapSource Image,Program,Popup;
        internal string Recorded,Executable;
        internal uint Pid;
        internal bool Queried;
    }
    static Dictionary<string,Picture> pictures=new Dictionary<string,Picture>();
    // One-shot exports determine visibility before touching any PNG data.
    static readonly Dictionary<Identity,Tuple<string,IntPtr>> nativeEntries=new Dictionary<Identity,Tuple<string,IntPtr>>();
    internal static void ReadVisibleIcon(TrayItem item){
        Tuple<string,IntPtr> entry;
        if(!nativeEntries.TryGetValue(item.Identity,out entry))return;
        using(var key=Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings\"+entry.Item1,false)){
            if(key==null)return;
            string source=key.GetValue("ExecutablePath") as string;
            if(!String.Equals(item.BaseKey,"tray:"+Path.GetFileNameWithoutExtension(source),StringComparison.OrdinalIgnoreCase))return;
            AttachPicture(item,entry.Item1,source,entry.Item2,key,pictures);
        }
    }
    static void AttachPicture(TrayItem item,string child,string recorded,IntPtr owner,RegistryKey key,Dictionary<string,Picture> current){
        var png=key.GetValue("IconSnapshot") as byte[];
        var picture=current[child]=ReadPicture(child,recorded,owner,png!=null&&png.Length<=1048576?png:null,current);
        item.Icon=picture.Image;
        item.PopupImage=picture.Popup;
        item.DistinctStatus=picture.Program!=null&&picture.Image!=picture.Program;
        item.Executable=picture.Executable;
    }

    // Explorer can write a known-folder GUID instead of a drive path.
    // Resolve only a live, validated local owner and never open a UNC target.
    static string ExecutablePath(string recorded,uint pid){
        try{
            if(StartCatalog.Exe(recorded)&&File.Exists(recorded))return Path.GetFullPath(recorded).ToLowerInvariant();
            var h=OpenProcess(0x1000,false,pid);
            if(h!=IntPtr.Zero)try{
                int length=1024;
                var path=new StringBuilder(length);
                if(QueryFullProcessImageName(h,0,path,ref length)){
                    string file=path.ToString();
                    if(StartCatalog.Exe(file)&&String.Equals(Path.GetFileName(file),Path.GetFileName(recorded),
                        StringComparison.OrdinalIgnoreCase))return file.ToLowerInvariant();
                }
            }finally{CloseHandle(h);}
        }catch{}
        return null;
    }
    static Picture ReadPicture(string child,string recorded,IntPtr owner,byte[] png,Dictionary<string,Picture> current){
        uint pid;GetWindowThreadProcessId(owner,out pid);
        Picture picture;
        if(!pictures.TryGetValue(child,out picture)||picture.Pid!=pid||picture.Recorded!=recorded){
            picture=new Picture{Recorded=recorded,Pid=pid,Executable=ExecutablePath(recorded,pid)};
        }else if(png==null?picture.Data==null:picture.Data!=null&&picture.Data.SequenceEqual(png))return picture;
        picture.Data=png;
        var original=picture.Image=Snapshot(png);
        picture.Popup=null;
        if(original!=null&&Math.Max(original.PixelWidth,original.PixelHeight)>=64)return picture;
        if(picture.Executable!=null&&!picture.Queried){
            // Several tray entries can belong to one process. Cache misses too:
            // changing unread counts must not trigger new Shell icon requests.
            var same=current.Values.FirstOrDefault(p=>p.Queried&&p.Executable==picture.Executable)
                ??pictures.Values.FirstOrDefault(p=>p.Queried&&p.Pid==pid&&p.Executable==picture.Executable);
            picture.Program=same==null?StartCatalog.Icon(picture.Executable):same.Program;
            picture.Queried=true;
        }
        var large=picture.Program;
        if(original==null)picture.Image=large;
        else if(large!=null&&large.PixelWidth>original.PixelWidth&&large.PixelHeight>original.PixelHeight){
            // Keep status glyphs (mute, sync, warnings) if the program's
            // high-resolution icon is not the same artwork.
            var match=CatalogArtwork.Identify(original);
            if(match!=null&&match.Matches(CatalogArtwork.Identify(large),true))picture.Image=large;
        }
        if(original!=null&&picture.Image==original)picture.Popup=ExpandStatus(original);
        return picture;
    }

    // Some status symbols exist only at 16 or 20 px. Interpolate the original
    // premultiplied pixels once, off the UI thread, leaving the catalog artwork
    // untouched. The two quarter-pixel Catmull-Rom kernels are mirror images.
    static byte[] DoubleRows(byte[] pixels,int width,int height){
        var result=new byte[pixels.Length*2];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)for(int half=0;half<2;half++){
            int d=half==0?-1:1,origin=y*width;
            int a=4*(origin+Math.Max(0,Math.Min(width-1,x-d))),b=4*(origin+x);
            int c=4*(origin+Math.Max(0,Math.Min(width-1,x+d))),e=4*(origin+Math.Max(0,Math.Min(width-1,x+2*d)));
            // Transpose for the vertical pass. Clamp RGB to interpolated
            // alpha to prevent coloured fringes on transparent edges.
            int dest=4*((2*x+half)*height+y),limit=255;
            for(int k=3;k>=0;k--){
                int v=(111*pixels[b+k]+29*pixels[c+k]-9*pixels[a+k]-3*pixels[e+k]+64)>>7;
                result[dest+k]=(byte)Math.Max(0,Math.Min(limit,v));
                if(k==3)limit=result[dest+k];
            }
        }
        return result;
    }
    static BitmapSource ExpandStatus(BitmapSource icon){
        int w=icon.PixelWidth,h=icon.PixelHeight;
        if(Math.Min(w,h)<8||Math.Max(w,h)>=48)return null;
        var pixels=new byte[4*w*h];
        icon.CopyPixels(pixels,w*4,0);
        while(Math.Max(w,h)<48){
            pixels=DoubleRows(DoubleRows(pixels,w,h),h,2*w);
            w*=2;h*=2;
        }
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);
        image.Freeze();return image;
    }

    // Explorer stores the original, alpha-preserving tray PNG. A registry record
    // alone can outlive an application, so validate each identity with Shell first.
    static BitmapSource Snapshot(byte[] png)
    {
        if(png==null || png.Length<24 || png.Length>1048576 ||
            png[0]!=137 || png[1]!=80 || png[2]!=78 || png[3]!=71 ||
            png[16]!=0 || png[17]!=0 || png[18]>1 ||
            png[20]!=0 || png[21]!=0 || png[22]>1) return null;
        try
        {
            using(var data=new MemoryStream(png,false))
            {
                var b=new PngBitmapDecoder(data,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad).Frames[0];
                // A frozen BitmapFrame still references its thread-affine PNG decoder.
                // Materialize a detached pixel buffer before the tray worker hands it to WPF.
                var converted=new FormatConvertedBitmap(b,PixelFormats.Pbgra32,null,0);
                int w=b.PixelWidth,h=b.PixelHeight;
                var pixels=new byte[4*w*h];
                converted.CopyPixels(pixels,w*4,0);
                var result=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);
                result.Freeze();
                return result;
            }
        }
        catch { return null; }
    }

    // Both top-level and message-only windows can own a notification icon.
    static Dictionary<string,List<IntPtr>> Owners()
    {
        var owners=new Dictionary<string,List<IntPtr>>(StringComparer.OrdinalIgnoreCase);
        var processes=new Dictionary<uint,string>();
        foreach(var p in Process.GetProcesses())
        using(p)
        {
            try { processes[(uint)p.Id]=p.ProcessName; } catch {}
        }
        foreach(var root in new []{IntPtr.Zero,new IntPtr(-3)})
        {
            IntPtr hwnd=IntPtr.Zero;
            for(int i=0;i<8192;i++)
            {
                hwnd=FindWindowEx(root,hwnd,null,null);
                if(hwnd==IntPtr.Zero) break;
                uint pid;
                GetWindowThreadProcessId(hwnd,out pid);
                string name;
                if(!processes.TryGetValue(pid,out name))continue;
                List<IntPtr> group;
                if(!owners.TryGetValue(name,out group))owners.Add(name,group=new List<IntPtr>());
                group.Add(hwnd);
            }
        }
        return owners;
    }

    static bool Locate(RegistryKey key,List<IntPtr> owners,out Identity id,out Bounds b)
    {
        id=new Identity{ Size=Marshal.SizeOf(typeof(Identity)) };
        b=new Bounds();
        object guid=key.GetValue("IconGuid");
        if(guid!=null)
        {
            id.Guid=guid is byte[] ? new Guid((byte[])guid) : Guid.Parse(guid.ToString());
            return Shell_NotifyIconGetRect(ref id,out b)>=0;
        }
        object uid=key.GetValue("UID");
        if(uid==null)return false;
        id.Id=unchecked((uint)Convert.ToInt64(uid));
        foreach(var hwnd in owners)
        {
            id.Owner=hwnd;
            if(Shell_NotifyIconGetRect(ref id,out b)>=0)return true;
        }
        return false;
    }

    internal static string Label(string exe)
    {
        switch(exe.ToLowerInvariant())
        {
            case "securityhealthsystray": return "Windows 安全中心";
            case "cwusagereporter": return "CW Usage Reporter";
            case "weixin": return "微信";
            case "feishu": return "飞书";
            case "explorer": return "Windows 资源管理器";
            default: return exe;
        }
    }

    static bool Contains(System.Windows.Rect rect, Bounds b)
    {
        return !rect.IsEmpty && rect.Contains((b.Left+b.Right)*.5,(b.Top+b.Bottom)*.5);
    }

    // The same notification can have more than one saved record after
    // an update. Resolve the live (HWND, UID) or GUID before using its rank.
    static Dictionary<TrayButton,Bounds> ReadIdentities(RegistryKey settings,
        HashSet<TrayButton> promoted,IntPtr taskbar,Dictionary<string,Picture> current)
    {
        var owners=Owners();
        var locations=new Dictionary<TrayButton,Bounds>();
        foreach(string child in settings.GetSubKeyNames())
        try
        {
            using(var key=settings.OpenSubKey(child,false))
            {
                if(key==null)continue;
                string recorded=key.GetValue("ExecutablePath") as string;
                string exe=Path.GetFileNameWithoutExtension(recorded);
                List<IntPtr> candidates;
                if(string.IsNullOrWhiteSpace(exe)||!owners.TryGetValue(exe,out candidates))continue;
                Identity id; Bounds b;
                if(!Locate(key,candidates,out id,out b)||b.Right<=b.Left||b.Bottom<=b.Top)continue;
                bool top=Convert.ToInt32(key.GetValue("IsPromoted",0))==1;
                var old=locations.Keys.FirstOrDefault(t=>t.Identity.Owner==id.Owner &&
                    t.Identity.Id==id.Id && t.Identity.Guid==id.Guid);
                if(old!=null)
                {
                    if(!top || promoted.Contains(old))continue;
                    locations.Remove(old);
                }
                var item=new TrayButton {Key="tray:"+exe.ToLowerInvariant(), Name=Label(exe),
                    Identity=id,Host=taskbar,Record=child};
                // Explorer can update the icon in place. Reuse only a byte-for-byte
                // match and discard records absent from this successful inventory.
                var owner=id.Owner!=IntPtr.Zero?id.Owner:candidates[0];
                GetWindowThreadProcessId(owner,out item.MenuPid);
                if(id.Owner==IntPtr.Zero&&candidates.Any(w=>OwnerPid(w)!=item.MenuPid))item.MenuPid=0;
                if(current==null)item.InitialTip=key.GetValue("InitialTooltip") as string;
                else if(!NativeTray.Active)AttachPicture(item,child,recorded,owner,key,current);
                else if(!NativeTray.ClickOnly)nativeEntries[id]=Tuple.Create(child,owner);
                locations.Add(item,b);
                if(top)promoted.Add(item);
            }
        }
        catch {}
        return locations;
    }

    static uint OwnerPid(IntPtr h){uint pid;GetWindowThreadProcessId(h,out pid);return pid;}
    static List<TrayItem> Inventory(List<TrayButton> visible,System.Windows.Rect chevron,IntPtr taskbar)
    {
        var result=new List<TrayItem>();
        var promoted=new HashSet<TrayButton>();
        var current=new Dictionary<string,Picture>();
        Dictionary<TrayButton,Bounds> locations;
        using(var settings=Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings",false))
        {
            if(settings==null)return null;
            locations=ReadIdentities(settings,promoted,taskbar,current);
        }
        foreach(var pair in locations)
        {
            var item=pair.Key;
            var b=pair.Value;
            if(locations.Keys.Count(t=>t.Name==item.Name)>1)
                item.Key+=":"+(item.Identity.Guid==Guid.Empty ? item.Identity.Id.ToString() : item.Identity.Guid.ToString("N"));
            var live=visible.FirstOrDefault(t=>t.Button!=null&&Contains(t.Area,b));
            if(live!=null)
            {
                live.Key=item.Key;
                live.Identity=item.Identity;
                live.MenuPid=item.MenuPid;
                live.Executable=item.Executable;
                live.PopupImage=item.PopupImage;
                live.DistinctStatus=item.DistinctStatus;
                live.Icon=item.Icon??live.Icon;
                continue;
            }
            if(promoted.Contains(item) && !Contains(chevron,b))
                visible.Add(item);
            else { item.Overflow=true; result.Add(item.Export()); }
        }
        pictures=current;
        return result;
    }

    static bool UnderPointer(IntPtr host, D.Point p)
    {
        return host != IntPtr.Zero && IsWindowVisible(host)
            && GetAncestor(WindowFromPoint(p), 2) == host;
    }

    // Read only the actual image rectangle, and only if Explorer is frontmost there.
    static ImageSource Snapshot(IntPtr host, AE button)
    {
        IntPtr dpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            if (!IsWindowVisible(host)) return null;
            AE child = button.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AE.ControlTypeProperty, ControlType.Image));
            var r = (child ?? button).Current.BoundingRectangle;
            if (r.IsEmpty) return null;
            int s = (int)Math.Round(Math.Min(r.Width,r.Height) * (child == null ? .5 : 1));
            if (s < 8 || s > 96) return null;
            int x = (int)Math.Round(r.X + (r.Width-s)/2);
            int y = (int)Math.Round(r.Y + (r.Height-s)/2);
            if (!UnderPointer(host,new D.Point(x,y)) ||
                !UnderPointer(host,new D.Point(x+s-1,y+s-1)) ||
                !UnderPointer(host,new D.Point(x+s/2,y+s/2))) return null;
            using (var bmp = new D.Bitmap(s+2,s+2))
            {
                using (var g = D.Graphics.FromImage(bmp))
                    g.CopyFromScreen(x-1,y-1,0,0,bmp.Size);
                D.Color bg = bmp.GetPixel(0,0);
                byte[] pixels = new byte[s*s*4];
                for (int j=0;j<s;j++)
                for (int i=0;i<s;i++)
                {
                    D.Color c = bmp.GetPixel(i+1,j+1);
                    int distance = Math.Max(Math.Abs(c.R-bg.R),
                        Math.Max(Math.Abs(c.G-bg.G),Math.Abs(c.B-bg.B)));
                    int k = (j*s+i)*4;
                    pixels[k]=c.B; pixels[k+1]=c.G; pixels[k+2]=c.R;
                    pixels[k+3]=(byte)Math.Min(255,Math.Max(0,distance-3)*14);
                }
                BitmapSource icon = BitmapSource.Create(s,s,96,96,PixelFormats.Bgra32,null,pixels,s*4);
                icon.Freeze();
                return icon;
            }
        }
        catch { return null; }
        finally { if (dpi!=IntPtr.Zero) SetThreadDpiAwarenessContext(dpi); }
    }

    internal static async Task<List<TrayItem>> GetAsync(bool overflow)
    {
        var loop=await worker.Value.ConfigureAwait(false);
        return await loop.InvokeAsync<List<TrayItem>>(delegate{
            return Scan(overflow).Select(t=>t.Export()).ToList();
        },DispatcherPriority.Background).Task.ConfigureAwait(false);
    }

    // Only the offline /preview path waits for the result synchronously.
    public static List<TrayItem> Get(bool overflow)
    {
        return GetAsync(overflow).GetAwaiter().GetResult();
    }

    static List<TrayButton> Scan(bool overflow)
    {
        IntPtr dpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try { return ReadButtons(overflow); }
        finally { if(dpi!=IntPtr.Zero)SetThreadDpiAwarenessContext(dpi); }
    }

    static List<TrayButton> ReadButtons(bool overflow)
    {
        IntPtr host = overflow ? OverflowHost() : Shell.Bar;
        var result = new List<TrayButton>();
        if (host==IntPtr.Zero || (overflow && !IsWindowVisible(host))) return result;
        AE chevron = null;
        var chevronArea=System.Windows.Rect.Empty;
        try
        {
            AE root = AE.FromHandle(host);
            // Fetch the properties with the enumeration, not one cross-process
            // request for every registry entry / visible button pair.
            var request=new CacheRequest();
            request.Add(AE.AutomationIdProperty);
            request.Add(AE.NameProperty);
            request.Add(AE.BoundingRectangleProperty);
            AutomationElementCollection buttons;
            using(request.Activate())
                buttons = root.FindAll(TreeScope.Descendants, new OrCondition(
                    new PropertyCondition(AE.AutomationIdProperty,"NotifyItemIcon"),
                    new PropertyCondition(AE.AutomationIdProperty,"SystemTrayIcon"),
                    new PropertyCondition(AE.ClassNameProperty,"SystemTray.NormalButton")));
            foreach (AE button in buttons)
            {
                try
                {
                    var current=button.Cached;
                    string id=current.AutomationId;
                    string name=(current.Name ?? "").Trim();
                    if (name.Length==0) continue;
                    if (!overflow && id=="SystemTrayIcon")
                    {
                        if (IsChevron(name))
                        {
                            chevron=button;
                            chevronArea=current.BoundingRectangle;
                        }
                        continue;
                    }
                    if (!overflow && id!="NotifyItemIcon") continue;
                    result.Add(new TrayButton{Key="tray:"+name.ToLowerInvariant(),Name=name,
                        Button=button,Host=host,Area=current.BoundingRectangle});
                }
                catch (ElementNotAvailableException) {}
            }
        }
        catch { if (overflow) return result; }
        if (overflow) return result;
        List<TrayItem> next=null;
        try { next=Inventory(result,chevronArea,host); }
        catch {}
        if(next!=null)
        {
            lock(Gate)
            {
                var past=hidden;
                hidden=next.OrderBy(t=> {
                    int i=past.FindIndex(p=>p.Key==t.Key);
                    return i<0 ? int.MaxValue : i;
                }).ToList();
                hiddenRevision++;
            }
        }
        if (host!=shell || chevron!=null || result.Count>0 || next!=null)
        {
            foreach(var t in result)
            {
                // Registry PNGs keep their alpha and need no screen capture.
                if(!NativeTray.Active && t.Icon==null && t.Button!=null)
                {
                    t.Icon=Snapshot(host,t.Button);
                    if(t.Icon==null)
                    {
                        var old=pinned.Find(p=>p.Name==t.Name && p.Host==host);
                        if(old!=null)t.Icon=old.Icon;
                    }
                }
                if(t.Button==null && t.Identity.Size!=0)
                {
                    var old=pinned.Find(p=>p.Key==t.Key && p.Host==host);
                    if(old!=null)t.Button=old.Button;
                }
            }
            if (host!=shell || chevron!=null) arrow=chevron;
            shell=host;
            pinned=result;
        }
        return pinned;
    }

    static int clicking;
    static bool IsChevron(string name){
        return name!=null&&(name.Contains("\u9690\u85cf\u7684\u56fe\u6807")||
            name.IndexOf("hidden icons",StringComparison.OrdinalIgnoreCase)>=0||
            name.IndexOf("overflow",StringComparison.OrdinalIgnoreCase)>=0);
    }
    // Windows 11 does not expose descendants of the hidden Shell_TrayWnd
    // through its root. The XAML island still exposes its own InvokePattern.
    static AE FindChevron(IntPtr bar){
        if(bar==IntPtr.Zero)return null;
        var bridge=FindWindowEx(bar,IntPtr.Zero,"Windows.UI.Composition.DesktopWindowContentBridge",null);
        if(bridge==IntPtr.Zero)return null;
        try{
            var root=AE.FromHandle(bridge);
            var request=new CacheRequest();
            request.Add(AE.NameProperty);
            AutomationElementCollection icons;
            using(request.Activate())
                icons=root.FindAll(TreeScope.Descendants,new PropertyCondition(AE.AutomationIdProperty,"SystemTrayIcon"));
            foreach(AE button in icons)if(IsChevron(button.Cached.Name))return button;
        }catch(ElementNotAvailableException){}catch(InvalidOperationException){}catch(COMException){}
        return null;
    }
    static IntPtr OverflowHost()
    {
        var window=FindWindow("TopLevelWindowForOverflowXamlIsland",null);
        return window!=IntPtr.Zero?window:FindWindow("NotifyIconOverflowWindow",null);
    }
    static bool Locate(TrayItem item,out Bounds b)
    {
        var id=item.Identity;
        return Shell_NotifyIconGetRect(ref id,out b)>=0 && b.Right>b.Left && b.Bottom>b.Top;
    }
    static TrayButton Match(List<TrayButton> buttons,TrayItem item)
    {
        Bounds b=new Bounds();
        bool known=item.Identity.Size!=0;
        // A stale icon must never fall through to a neighboring icon or a
        // similar tooltip. For UIA-only entries require a unique exact name.
        if(known&&!Locate(item,out b))return null;
        var same=buttons.Where(t=>t.Button!=null && (known?Contains(t.Area,b):
            String.Equals(t.Name,item.Name,StringComparison.OrdinalIgnoreCase))).Take(2).ToList();
        return same.Count==1?same[0]:null;
    }

    // Resolve the actual XAML button only for a user activation. Merely viewing
    // the Dock grid or syncing its theme must never raise Explorer's overflow.
    internal static bool Clicking {get{return Volatile.Read(ref clicking)!=0;}}
    internal static async void Click(TrayItem item,bool right)
    {
        await ClickAsync(item,right).ConfigureAwait(false);
    }
    internal static async Task<bool> ClickAsync(TrayItem item,bool right)
    {
        if(stopping || Interlocked.Exchange(ref clicking,1)!=0)return false;
        try
        {
            var loop=await worker.Value.ConfigureAwait(false);
            return await loop.InvokeAsync<bool>(delegate{return ClickOnWorker(item,right);}).Task.ConfigureAwait(false);
        }
        catch {return false;}
        finally { Interlocked.Exchange(ref clicking,0); }
    }

    static bool ToggleOverflow(IntPtr bar)
    {
        if(shell==bar && Activate(arrow,bar,false))return true;
        var button=FindChevron(bar);
        if(!Activate(button,bar,false))return false;
        shell=bar;
        arrow=button;
        return true;
    }

    static bool ClickOnWorker(TrayItem item,bool right)
    {
        IntPtr dpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {return Deliver(item,right);}
        finally {if(dpi!=IntPtr.Zero)SetThreadDpiAwarenessContext(dpi);}
    }

    static bool Deliver(TrayItem item,bool right)
    {
        var app=System.Windows.Application.Current;
        if(!NativeTray.Active && (app==null || app.Dispatcher.HasShutdownStarted))return false;
        IntPtr bar=Shell.Bar,owner=IntPtr.Zero,deadline=IntPtr.Zero;
        Bounds bounds;
        if(bar==IntPtr.Zero || (item.Identity.Size!=0&&!Locate(item,out bounds)))return false;
        bool opened=false,delivered=false;
        try
        {
            if(!item.Overflow && (!right||IsWindowVisible(bar)))
            {
                var current=Match(pinned,item);
                if(current!=null && Activate(current.Button,bar,right,item))return true;
            }
            bool alreadyOpen=IsWindowVisible(OverflowHost());
            if(item.Overflow&&!alreadyOpen)opened=ToggleOverflow(bar);
            if(!opened && (!item.Overflow||!alreadyOpen))
            {
                if(!Shell.NativeMode){
                    app.Dispatcher.Invoke(new Action(delegate{Shell.Borrow(right?1700:950);}));
                    Thread.Sleep(100);
                }
                else if(!IsWindowVisible(bar))
                {
                    // Promoted icons may need a visible shell hit target. Only
                    // borrow the taskbar hidden by this Dock, for a bounded time.
                    owner=GetProp(bar,HiddenByRust);
                    if(owner==IntPtr.Zero)return false;
                    deadline=new IntPtr(GetTickCount64()+3000);
                    if(!SetProp(bar,Borrowed,deadline))return false;
                    Shell.ShowWindowAsync(bar,8);
                    for(int n=0;n<24&&!IsWindowVisible(bar);n++)Thread.Sleep(8);
                }
                var visible=Scan(false);
                var live=Match(visible,item);
                if(live!=null)
                {
                    delivered=Activate(live.Button,live.Host,right,item);
                    return delivered;
                }
                if(!item.Overflow && !Hidden.Any(t=>t.Identity.Equals(item.Identity)))return false;
                if(!IsWindowVisible(OverflowHost()) && !(opened=ToggleOverflow(bar)))return false;
            }
            for(int i=0;i<12 && !stopping;i++)
            {
                // A flyout from the previous menu may be animating out.
                // Retry the chevron once, never retry a delivered click.
                Thread.Sleep(i==0?90:35);
                if(!IsWindowVisible(OverflowHost()) && !opened){
                    if(!(opened=ToggleOverflow(bar)))return false;
                    Thread.Sleep(90);
                }
                var actual=Match(Scan(true),item);
                if(actual==null||!Activate(actual.Button,actual.Host,right,item))continue;
                delivered=true;
                break;
            }
            return delivered;
        }
        finally
        {
            // Explorer owns dismissal while the application menu is open.
            if(delivered && (!right||deadline!=IntPtr.Zero))Thread.Sleep(120);
            if(opened && !(delivered&&right) && IsWindowVisible(OverflowHost()))ToggleOverflow(bar);
            if(deadline!=IntPtr.Zero&&GetProp(bar,Borrowed)==deadline){
                if(GetProp(bar,HiddenByRust)==owner)Shell.ShowWindowAsync(bar,0);
                RemoveProp(bar,Borrowed);
            }
        }
    }

    static bool Activate(AE elem, IntPtr host, bool right,TrayItem expected=null)
    {
        if (elem==null || host==IntPtr.Zero) return false;
        IntPtr dpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            if (!right)
            {
                object pattern;
                if (elem.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out pattern))
                {
                    var ec=(ExpandCollapsePattern)pattern;
                    if (ec.Current.ExpandCollapseState==ExpandCollapseState.Expanded) ec.Collapse();
                    else ec.Expand();
                    return true;
                }
                if (elem.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))
                {
                    ((InvokePattern)pattern).Invoke();
                    return true;
                }
            }
            // XAML tray buttons have no context-menu pattern. Never send pointer
            // events unless the real, visible shell button still occupies this point.
            var r=elem.Current.BoundingRectangle;
            if (r.IsEmpty || elem.Current.IsOffscreen) return false;
            var p=new D.Point((int)(r.X+r.Width/2),(int)(r.Y+r.Height/2));
            D.Point old;
            if (!UnderPointer(host,p) || !GetCursorPos(out old) || !SetCursorPos(p.X,p.Y))
                return false;
            try
            {
                var currentArea=elem.Current.BoundingRectangle;
                if (!currentArea.Contains(p.X,p.Y))return false;
                if(expected!=null){
                    Bounds live;
                    if(expected.Identity.Size!=0){
                        if(!Locate(expected,out live)||!Contains(currentArea,live))return false;
                    }else if(!String.Equals(elem.Current.Name.Trim(),expected.Name,StringComparison.OrdinalIgnoreCase))return false;
                }
                D.Point cursor;
                if (!UnderPointer(host,p)||!GetCursorPos(out cursor)||cursor!=p)return false;
                mouse_event(right ? 8u : 2u,0,0,0,UIntPtr.Zero);
                mouse_event(right ? 16u : 4u,0,0,0,UIntPtr.Zero);
                // Give Explorer's input queue time to hit-test both events
                // before restoring the cursor. User movement always wins.
                if(right)Thread.Sleep(32);
                return true;
            }
            finally
            {
                D.Point current;
                if (GetCursorPos(out current) && current==p) SetCursorPos(old.X,old.Y);
            }
        }
        catch { return false; }
        finally { if (dpi!=IntPtr.Zero) SetThreadDpiAwarenessContext(dpi); }
    }
}
