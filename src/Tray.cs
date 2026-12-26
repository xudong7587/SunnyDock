using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using D = System.Drawing;
using AE = System.Windows.Automation.AutomationElement;

public class TrayItem
{
    public string Name;
    public string Key;
    public ImageSource Icon;
    internal AE Button;
    internal IntPtr Host;
    internal DockTray.Identity Identity;
    internal bool Overflow;

    public void Click(bool right)
    {
        DockTray.Click(this, right);
    }
}

public static class DockTray
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(D.Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint mode);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out D.Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string cls,string title);
    [StructLayout(LayoutKind.Sequential)]
    internal struct Identity { public int Size; public IntPtr Owner; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref Identity id, out Bounds b);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder name,int max);

    // CWUsageReporter uses .NET Framework NotifyIcon.DoubleClick to show
    // the settings form. Running another copy only produces a mutex warning.
    static bool CwIcon(Identity id,uint pid)
    {
        if(id.Owner==IntPtr.Zero||id.Guid!=Guid.Empty||id.Size!=Marshal.SizeOf(typeof(Identity)))return false;
        uint owner;
        GetWindowThreadProcessId(id.Owner,out owner);
        if(owner!=pid)return false;
        var name=new System.Text.StringBuilder(128);
        GetClassName(id.Owner,name,name.Capacity);
        Bounds b;
        return name.ToString().StartsWith("WindowsForms10.Window.",StringComparison.Ordinal)&&
               Shell_NotifyIconGetRect(ref id,out b)>=0;
    }
    internal static bool NotifyCw(TrayItem item,bool twice)
    {
        try
        {
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Programs\CWUsageReporter\CWUsageReporter.exe");
            int session;
            using(var current=Process.GetCurrentProcess())session=current.SessionId;
            bool running=false;
            foreach(var process in Process.GetProcessesByName("CWUsageReporter"))
            using(process)
            {
                if(process.SessionId!=session)continue;
                running=true;
                if(!String.Equals(process.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))continue;
                uint pid=(uint)process.Id;
                if(twice){
                    var form=FindWindow(null,"CW Token 详情采集器");
                    uint owner;
                    if(form!=IntPtr.Zero&&GetWindowThreadProcessId(form,out owner)!=0&&owner==pid&&IsWindowVisible(form)){
                        if(IsIconic(form))Shell.ShowWindowAsync(form,9);
                        Shell.SetForegroundWindow(form);
                        return true;
                    }
                }
                var id=item!=null?item.Identity:new Identity();
                if(!CwIcon(id,pid)){
                    if(!twice)return false;
                    // Explorer or CW may have restarted since our tray scan.
                    // This reporter creates just one WinForms icon (UID 1).
                    List<IntPtr> windows;
                    if(!Owners().TryGetValue(process.ProcessName,out windows))return false;
                    id=new Identity{Size=Marshal.SizeOf(typeof(Identity)),Id=1};
                    foreach(var h in windows){id.Owner=h;if(CwIcon(id,pid))break;}
                    if(!CwIcon(id,pid))return false;
                }
                const uint WM_TRAYMOUSEMESSAGE=0x800;
                const int WM_LBUTTONDOWN=0x201,WM_LBUTTONUP=0x202,WM_LBUTTONDBLCLK=0x203;
                if(!PostMessage(id.Owner,WM_TRAYMOUSEMESSAGE,(IntPtr)id.Id,(IntPtr)(twice?WM_LBUTTONDBLCLK:WM_LBUTTONDOWN)))return false;
                PostMessage(id.Owner,WM_TRAYMOUSEMESSAGE,(IntPtr)id.Id,(IntPtr)WM_LBUTTONUP);
                return true;
            }
            if(twice&&!running&&File.Exists(path)){
                using(Process.Start(new ProcessStartInfo(path){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(path)})){}
                return true;
            }
        }
        catch(Exception e){Shell.Log("CW open: "+e.GetType().Name);}
        return false;
    }

    static readonly object Gate = new object();
    static List<TrayItem> pinned = new List<TrayItem>();
    static List<TrayItem> hidden = new List<TrayItem>();
    public static List<TrayItem> Hidden { get { lock (Gate) return new List<TrayItem>(hidden); } }
    static AE arrow;
    static IntPtr shell;

    // Explorer stores the original, alpha-preserving tray PNG. A registry record
    // alone can outlive an application, so validate each identity with Shell first.
    static ImageSource Snapshot(byte[] png)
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

    static string Label(string exe)
    {
        switch(exe.ToLowerInvariant())
        {
            case "securityhealthsystray": return "Windows 安全中心";
            case "cwusagereporter": return "CW";
            case "weixin": return "微信";
            case "feishu": return "飞书";
            case "explorer": return "Windows 资源管理器";
            default: return exe;
        }
    }

    static bool Contains(AE button, Bounds b)
    {
        try
        {
            var rect=button.Current.BoundingRectangle;
            return !rect.IsEmpty && rect.Contains((b.Left+b.Right)*.5,(b.Top+b.Bottom)*.5);
        }
        catch { return false; }
    }

    static List<TrayItem> Inventory(List<TrayItem> visible,AE chevron,IntPtr taskbar)
    {
        var result=new List<TrayItem>();
        var owners=Owners();
        var locations=new Dictionary<TrayItem,Bounds>();
        var promoted=new HashSet<TrayItem>();
        using(var settings=Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings",false))
        {
            if(settings==null)return null;
            foreach(string child in settings.GetSubKeyNames())
            try
            {
                using(var key=settings.OpenSubKey(child,false))
                {
                    if(key==null)continue;
                    string exe=Path.GetFileNameWithoutExtension(key.GetValue("ExecutablePath") as string);
                    List<IntPtr> candidates;
                    if(string.IsNullOrWhiteSpace(exe)||!owners.TryGetValue(exe,out candidates))continue;
                    Identity id; Bounds b;
                    if(!Locate(key,candidates,out id,out b))continue;
                    bool top=Convert.ToInt32(key.GetValue("IsPromoted",0))==1;
                    var old=locations.Keys.FirstOrDefault(t=>t.Identity.Owner==id.Owner &&
                        t.Identity.Id==id.Id && t.Identity.Guid==id.Guid);
                    if(old!=null)
                    {
                        if(!top || promoted.Contains(old))continue;
                        locations.Remove(old);
                    }
                    var item=new TrayItem {Key="tray:"+exe.ToLowerInvariant(), Name=Label(exe),
                        Identity=id, Icon=Snapshot(key.GetValue("IconSnapshot") as byte[]),Host=taskbar};
                    locations.Add(item,b);
                    if(top)promoted.Add(item);
                }
            }
            catch {}
        }
        foreach(var pair in locations)
        {
            var item=pair.Key;
            var b=pair.Value;
            if(locations.Keys.Count(t=>t.Name==item.Name)>1)
                item.Key+=":"+(item.Identity.Guid==Guid.Empty ? item.Identity.Id.ToString() : item.Identity.Guid.ToString("N"));
            var live=visible.FirstOrDefault(t=>t.Button!=null&&Contains(t.Button,b));
            if(live!=null)
            {
                live.Key=item.Key;
                live.Identity=item.Identity;
                live.Icon=item.Icon??live.Icon;
                continue;
            }
            if(promoted.Contains(item) && (chevron==null || !Contains(chevron,b)))
                visible.Add(item);
            else { item.Overflow=true; result.Add(item); }
        }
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

    public static List<TrayItem> Get(bool overflow)
    {
        IntPtr host = overflow ? FindWindow("TopLevelWindowForOverflowXamlIsland",null)
                               : FindWindow("Shell_TrayWnd",null);
        if (overflow && host==IntPtr.Zero) host=FindWindow("NotifyIconOverflowWindow",null);
        var result = new List<TrayItem>();
        if (host==IntPtr.Zero || (overflow && !IsWindowVisible(host))) return result;
        AE chevron = null;
        try
        {
            AE root = AE.FromHandle(host);
            var buttons = root.FindAll(TreeScope.Descendants, new OrCondition(
                new PropertyCondition(AE.AutomationIdProperty,"NotifyItemIcon"),
                new PropertyCondition(AE.AutomationIdProperty,"SystemTrayIcon"),
                new PropertyCondition(AE.ClassNameProperty,"SystemTray.NormalButton")));
            foreach (AE button in buttons)
            {
                try
                {
                    var current=button.Current;
                    string id=current.AutomationId;
                    string name=(current.Name ?? "").Trim();
                    if (name.Length==0) continue;
                    if (!overflow && id=="SystemTrayIcon")
                    {
                        if (name.Contains("\u9690\u85cf\u7684\u56fe\u6807") ||
                            name.IndexOf("hidden icons",StringComparison.OrdinalIgnoreCase)>=0 ||
                            name.IndexOf("overflow",StringComparison.OrdinalIgnoreCase)>=0)
                            chevron=button;
                        continue;
                    }
                    if (!overflow && id!="NotifyItemIcon") continue;
                    var icon = overflow ? null : Snapshot(host,button);
                    if (icon==null && !overflow)
                    {
                        lock (Gate)
                        {
                            foreach (var old in pinned)
                                if (old.Name==name) { icon=old.Icon; break; }
                        }
                    }
                    result.Add(new TrayItem{Key="tray:"+name.ToLowerInvariant(),Name=name,Icon=icon,Button=button,Host=host});
                }
                catch (ElementNotAvailableException) {}
            }
        }
        catch { if (overflow) return result; }
        if (overflow) return result;
        List<TrayItem> next=null;
        IntPtr dpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try { next=Inventory(result,chevron,host); }
        catch {}
        finally { if(dpi!=IntPtr.Zero) SetThreadDpiAwarenessContext(dpi); }
        lock (Gate)
        {
            if(next!=null)
            {
                var past=hidden;
                hidden=next.OrderBy(t=> {
                    int i=past.FindIndex(p=>p.Key==t.Key);
                    return i<0 ? int.MaxValue : i;
                }).ToList();
            }
            if (host!=shell || chevron!=null || result.Count>0 || next!=null)
            {
                foreach(var t in result)
                {
                    if(t.Button!=null||t.Identity.Size==0)continue;
                    var old=pinned.Find(p=>p.Key==t.Key && p.Host==host);
                    if(old!=null)t.Button=old.Button;
                }
                if (host!=shell || chevron!=null) arrow=chevron;
                shell=host;
                pinned=result;
            }
            return new List<TrayItem>(pinned);
        }
    }

    static int clicking;
    static TrayItem Match(List<TrayItem> buttons,TrayItem item)
    {
        Bounds b;
        var id=item.Identity;
        if(id.Size>0 && Shell_NotifyIconGetRect(ref id,out b)>=0)
        {
            var hit=buttons.Find(t=>t.Button!=null && Contains(t.Button,b));
            if(hit!=null)return hit;
        }
        var same=buttons.Where(t=>t.Button!=null && (t.Key==item.Key ||
            t.Name.StartsWith(item.Name,StringComparison.OrdinalIgnoreCase))).ToList();
        return same.Count==1?same[0]:null;
    }

    // Resolve the actual XAML button only for a user activation. Merely viewing
    // the Dock grid or syncing its theme must never raise Explorer's overflow.
    internal static void Click(TrayItem item,bool right)
    {
        if(Interlocked.Exchange(ref clicking,1)!=0)return;
        var thread=new Thread(delegate(){
            IntPtr dpi=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try
            {
                if(!item.Overflow && Activate(item.Button,item.Host,right))return;
                var app=System.Windows.Application.Current;
                if(app==null || app.Dispatcher.HasShutdownStarted)return;
                bool opened=false;
                if(item.Overflow)
                {
                    AE a;IntPtr h;
                    lock(Gate){a=arrow;h=shell;}
                    opened=Activate(a,h,false);
                }
                if(!opened)
                {
                    app.Dispatcher.Invoke(new Action(delegate{Shell.Borrow(right?1700:950);}));
                    Thread.Sleep(100);
                    var visible=Get(false);
                    if(!item.Overflow)
                    {
                        var actual=Match(visible,item);
                        if(actual!=null)Activate(actual.Button,actual.Host,right);
                        return;
                    }
                    if(!ToggleOverflow())return;
                }
                for(int i=0;i<12;i++)
                {
                    Thread.Sleep(i==0?65:35);
                    var actual=Match(Get(true),item);
                    if(actual==null)continue;
                    if(!Activate(actual.Button,actual.Host,right))continue;
                    if(right)return;
                    Thread.Sleep(120);
                    break;
                }
                if(Get(true).Count!=0)ToggleOverflow();
            }
            catch {}
            finally
            {
                if(dpi!=IntPtr.Zero)SetThreadDpiAwarenessContext(dpi);
                Interlocked.Exchange(ref clicking,0);
            }
        });
        thread.IsBackground=true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public static bool ToggleOverflow()
    {
        AE a;
        IntPtr h;
        lock (Gate) { a=arrow; h=shell; }
        if (Activate(a,h,false)) return true;
        Get(false);
        lock (Gate) { a=arrow; h=shell; }
        return Activate(a,h,false);
    }

    internal static bool Activate(AE elem, IntPtr host, bool right)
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
                if (!UnderPointer(host,p) || !elem.Current.BoundingRectangle.Contains(p.X,p.Y))
                    return false;
                mouse_event(right ? 8u : 2u,0,0,0,UIntPtr.Zero);
                mouse_event(right ? 16u : 4u,0,0,0,UIntPtr.Zero);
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
