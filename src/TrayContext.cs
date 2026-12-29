using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using TrayAutomation;

public static partial class DockTray {
    // The XAML island exposes NotifyItemIcon even while its top-level
    // window is hidden. Keep Explorer's automation objects on the tray STA.
    static IUIAutomation automation;
    static IUIAutomationElement[] Buttons(IntPtr host){
        if(host==IntPtr.Zero)return null;
        var bridge=FindWindowEx(host,IntPtr.Zero,"Windows.UI.Composition.DesktopWindowContentBridge",null);
        if(bridge==IntPtr.Zero)return null;
        var client=automation??(automation=new CUIAutomation8());
        var root=client.ElementFromHandle(bridge);
        var request=client.CreateCacheRequest();
        request.AddProperty(30005); // UIA_NamePropertyId
        var icons=root.FindAllBuildCache((TreeScope)4, // Descendants
            client.CreatePropertyCondition(30011,"NotifyItemIcon"),request);
        int count=icons.Length;
        if(count==0||count>512)return null;
        return Enumerable.Range(0,count).Select(i=>icons.GetElement(i)).ToArray();
    }
    static byte[] Order(RegistryKey settings){
        return settings.GetValue("UIOrderList") as byte[] ?? new byte[0];
    }
    // A collapsed tray reports the chevron rectangle for every hidden
    // notification. Use the live, deduplicated identities in Explorer's
    // order. Verify the mapping against unique, stable tooltips. Never
    // choose by a partial name, or apply an offset to a shorter list.
    internal static int ButtonIndex(string[] tips,string[] names,int requested,bool ordered){
        if(requested<0||requested>=tips.Length)return -1;
        bool aligned=ordered&&tips.Length==names.Length;
        int unique=-1;
        for(int i=0;i<tips.Length;i++){
            var tip=tips[i];
            if(String.IsNullOrWhiteSpace(tip)||Array.IndexOf(tips,tip)!=Array.LastIndexOf(tips,tip))continue;
            int pos=Array.IndexOf(names,tip);
            if(pos<0||pos!=Array.LastIndexOf(names,tip))continue;
            if(i==requested)unique=pos;
            if(pos!=i)aligned=false;
        }
        return unique>=0?unique:aligned?requested:-1;
    }
    static IUIAutomationElement ResolveMenu(TrayItem item){
        Bounds b;
        if(item.Identity.Size==0||!Locate(item,out b))return null;
        using(var settings=Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings",false)){
            if(settings==null)return null;
            var order=Order(settings);
            var top=new HashSet<TrayButton>();
            var items=ReadIdentities(settings,top,Shell.Bar,null);
            var selected=items.Keys.SingleOrDefault(t=>t.Identity.Equals(item.Identity));
            if(selected==null||selected.BaseKey!=item.BaseKey||
                (item.MenuPid!=0&&item.MenuPid!=selected.MenuPid))return null;
            bool promoted=top.Contains(selected);
            var targets=Buttons(promoted?Shell.Bar:OverflowHost());
            if(targets==null)return null;
            var ranks=new Dictionary<string,int>();
            for(int i=0;i+8<=order.Length;i+=8)
                ranks[BitConverter.ToUInt64(order,i).ToString(CultureInfo.InvariantCulture)]=i;
            var group=items.Keys.Where(t=>top.Contains(t)==promoted).ToList();
            bool sorted=order.Length%8==0 && group.All(t=>ranks.ContainsKey(t.Record));
            if(sorted)group.Sort((a,c)=>ranks[a.Record].CompareTo(ranks[c.Record]));
            var tips=group.Select(t=>t.InitialTip).ToArray();
            int index=ButtonIndex(tips,targets.Select(t=>t.CachedName).ToArray(),group.IndexOf(selected),sorted);
            if(index<0||!order.SequenceEqual(Order(settings))||!Locate(item,out b))return null;
            return targets[index];
        }
    }
    internal static async Task<bool> DirectMenuAsync(TrayItem item,CancellationToken cancel){
        if(stopping||Interlocked.Exchange(ref clicking,1)!=0)return false;
        try{
            var loop=await worker.Value.ConfigureAwait(false);
            return await loop.InvokeAsync<bool>(delegate{
                if(cancel.IsCancellationRequested)return false;
                var element=ResolveMenu(item) as IUIAutomationElement3;
                if(element==null||cancel.IsCancellationRequested||stopping)return false;
                try{element.ShowContextMenu();}
                catch(COMException){automation=null;return false;}
                return true;
            }).Task.ConfigureAwait(false);
        }catch(Exception){return false;}
        finally{Interlocked.Exchange(ref clicking,0);}
    }
}
