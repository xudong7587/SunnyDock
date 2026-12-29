using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;

public partial class Looks {
    public List<string> pinnedTray=new List<string>();
    internal void InitPinnedTray(){
        pinnedTray=(pinnedTray??new List<string>()).Where(TrayPin.Valid).Distinct().ToList();
        rightOrder.RemoveAll(k=>Widgets.IsWallpaper(k)&&!pinnedTray.Contains(k));
    }
}

// Only the presentation moves. The original Explorer button still receives
// its native left/right actions, even after moving between taskbar and overflow.
internal static class TrayPin {
    internal static bool Valid(string key){
        return key!=null&&key.Length>5&&key.StartsWith("tray:",StringComparison.Ordinal);
    }
    internal static TrayItem Resolve(string key){
        if(!Valid(key))return null;
        return Shell.tray.Find(t=>t.MatchesKey(key))??DockTray.FindHidden(key);
    }
    internal static bool Pinned(string key){return Looks.data.pinnedTray.Contains(key);}
    internal static bool OnDock(TrayItem item){
        return Pinned(item.PinKey)&&Widgets.Enabled(item.PinKey);
    }
    internal static string Signature(){
        // Changes to other overflow items must not rebuild the Dock.
        if(Looks.data.pinnedTray.Count==0)return "";
        return String.Join("|",Looks.data.pinnedTray.Where(Widgets.Enabled).Select(Resolve)
            .Where(t=>t!=null).Select(t=>t.PinKey+"="+(t.Icon==null?0:RuntimeHelpers.GetHashCode(t.Icon))));
    }
    internal static bool Pin(string key,int index=-1){
        var item=Resolve(key);
        if(item==null)return false;
        var d=Looks.data;
        var visible=Widgets.Visible().ToList();
        key=item.PinKey;
        int old=visible.FindIndex(k=>item.MatchesKey(k));
        if(old>=0){
            if(index<0&&Pinned(key))return true;
            visible.RemoveAt(old);
            if(index>old)index--;
        }
        if(index<0){
            index=visible.IndexOf("up")+1;
            while(index<visible.Count&&Pinned(visible[index]))index++;
        }
        // Keep absent apps' old slots. Reordering visible icons should never
        // forget the place of a tray app that has not started this session.
        var saved=d.rightOrder.Where(k=>!String.IsNullOrEmpty(k)&&!item.MatchesKey(k)).Distinct().ToList();
        foreach(var id in visible)if(!saved.Contains(id))saved.Add(id);
        int before=index<visible.Count?saved.IndexOf(visible[index]):saved.Count;
        saved.Insert(before,key);
        d.rightOrder=saved;
        if(!Pinned(key))d.pinnedTray.Add(key);
        if(d.hiddenWidgets!=null)d.hiddenWidgets.RemoveAll(k=>k==key);
        Changed();
        return true;
    }
    internal static void Unpin(string key){
        var d=Looks.data;
        var item=Shell.tray.Find(t=>t.MatchesKey(key));
        if(!d.pinnedTray.Remove(item==null?key:item.PinKey)&&item==null)return;
        d.rightOrder.RemoveAll(k=>k==key||(item!=null&&item.MatchesKey(k)));
        // A user can also promote this item in Windows while it is pinned.
        // Keep the unpinned action in overflow instead of duplicating it here.
        if(item!=null&&!Widgets.IsWallpaper(key)&&Widgets.Enabled(item.Key)){
            if(d.hiddenWidgets==null)d.hiddenWidgets=new List<string>();
            d.hiddenWidgets.Add(item.Key);
        }
        Changed();
    }
    static void Changed(){
        Looks.Update();
        if(Shell.NativeMode)NativeTray.Publish();
    }

    // A local drag owns a one-use token. No paths or serialized tray objects
    // cross the OLE boundary. Ignore external payloads outside our own drag.
    const string Format="SunnyDock.TrayPin";
    static string active,token;
    internal static IDataObject Begin(TrayItem item){
        if(active!=null||item==null||!Valid(item.Key))return null;
        var data=new DataObject();
        token=Guid.NewGuid().ToString("N");
        data.SetData(Format,token,false);
        active=item.PinKey;
        return data;
    }
    internal static void End(){active=null;token=null;}
    internal static bool CanDrop(IDataObject data){
        return active!=null&&data!=null&&data.GetDataPresent(Format,false)&&
            String.Equals(data.GetData(Format,false) as string,token,StringComparison.Ordinal);
    }
    internal static bool Drop(IDataObject data,int index){
        if(!CanDrop(data))return false;
        var key=active;End();
        return Pin(key,index);
    }
}
