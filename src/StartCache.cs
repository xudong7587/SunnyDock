using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

partial class SunnyStart {
    // Reuse only a clean first page. One detached tree is enough, regardless
    // of monitor count. The dedicated Start host keeps its page until exit.
    static SunnyStart standby;
    static DispatcherTimer expiry;
    int opening;
    string layoutKey;
    static int historyVersion;
    int listHistory;
    DateTime listBuilt,listExpires;

    bool RowsCurrent(){
        // Only the list includes launch history and the last seven days
        // of installations. Either can change while the layout is detached.
        if(view.Grid)return true;
        var now=DateTime.Now;
        return listHistory==historyVersion&&now>=listBuilt&&now<listExpires;
    }
    static string LayoutKey(Rect area){
        var d=Looks.data;
        // Replacing either file outside this window must also drop a parked
        // layout. Checking metadata avoids re-reading both JSON files.
        long viewStamp,pinsStamp;
        try{
            viewStamp=System.IO.File.GetLastWriteTimeUtc(ViewFile).Ticks;
            pinsStamp=System.IO.File.GetLastWriteTimeUtc(FavoritesFile).Ticks;
        }catch(System.IO.IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
        return string.Join("/",area.Width,area.Height,d.startAppearance,d.startMode,Looks.StartFinish.radius,
            d.favoriteColumnGap,d.favoriteRowGap,d.favoriteGroupGap,d.favoriteHeadingGap,
            Looks.revision,CatalogRevision,StartCatalog.Version,viewStamp,pinsStamp);
    }
    static void ClearStandby(){
        if(expiry!=null){expiry.Stop();expiry=null;}
        if(standby!=null&&host!=null&&host.Content==standby)host.Content=null;
        standby=null;
    }
    // Prepare a single, detached page after its icons have been decoded.
    // This path must never show a window, set focus, or read the desktop.
    static void WarmLayout(Rect area){
        if(active!=null||standby!=null||cache==null||cache.Count==0)return;
        var menu=TakeMenu(area);
        if(menu.layoutKey==null)return;
        menu.ApplyStartGlass();
        menu.Measure(area.Size);
        menu.Arrange(new Rect(area.Size));
        menu.BuildMenuContent();
        if(menu.query==null||menu.favoriteScroll==null)return;
        menu.Measure(area.Size);
        menu.Arrange(new Rect(area.Size));
        if(active==null&&standby==null&&menu.programs==cache)menu.ParkMenu();
    }
    static SunnyStart TakeMenu(Rect area){
        string key=LayoutKey(area);
        var menu=standby;
        if(menu==null||menu.layoutKey!=key||cache!=menu.programs||!menu.RowsCurrent()){
            ClearStandby();
            return new SunnyStart(area.Width){layoutKey=key};
        }
        // A clean page can remain attached to the same hidden native HWND.
        standby=null;ClearStandby();
        menu.closing=false;
        return menu;
    }
    bool CanReuse(){
        if(preview||layoutKey==null||!presented||closing||host==null||host.Content!=this||
            programs!=cache||query==null||query.Text.Length!=0||query.CanUndo||query.CanRedo||
            alphabet!=null||viewDirty||selection>=0||!RowsCurrent()||
            favoriteHeld!=null||draggingApp||favoriteScroll==null||favoriteScroll.VerticalOffset>0||
            (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox&&!query.IsKeyboardFocused))return false;
        var panel=Viewer(list);
        return panel!=null&&panel.VerticalOffset==0;
    }
    void ParkMenu(){
        ClearStandby();
        layoutVersion++;
        appWheel=favWheel=0;
        surfaces.Opacity=0;
        firstRender=null;frameReady=layoutReady=presented=inkQueued=false;
        columns=0;surfaceHandle=IntPtr.Zero;
        standby=this;
        if(!NativeTools.ResidentStart)expiry=Shell.Repeat(90000,ClearStandby);
    }

    // A mouse click has a useful head start over its button-up event. Prepare
    // only the glass. Neither focus nor the open/close decision changes here.
    sealed class PressSample {
        internal string Key;
        internal MenuSnapshot Scene;
        internal Task<ImageBrush> Frame;
        internal void Expire(){
            if(Scene!=null)Scene.Close();
            Scene=null;Frame=null;
        }
    }
    PressSample earlySample;
    static string SampleKey(Rect area,Matrix dpi){
        var f=Looks.StartFinish;
        return string.Join("/",area.X,area.Y,area.Width,area.Height,dpi.M11,dpi.M22,
            Looks.data.startMode,f.radius,f.highlight,f.frost,f.refraction);
    }
    static PressSample BeginPressSample(Dock dock){
        if(Looks.data.startAppearance!=0||!dock.IsVisible)return null;
        var dpi=PresentationSource.FromVisual(dock).CompositionTarget.TransformToDevice;
        return BeginPressSample(MenuBounds(dock,dock.StartTop,dpi),dpi);
    }
    static PressSample BeginPressSample(Rect area,Matrix dpi){
        var rect=GlassBounds(area,dpi);
        if(!rect.Valid)return null;
        var scene=new MenuSnapshot(rect,(int)Math.Round(area.Width-16),(int)Math.Round(area.Height-16),false);
        var f=CopyFinish();int mode=Looks.data.startMode;
        var sample=new PressSample{Scene=scene,Key=SampleKey(area,dpi),Frame=Task.Run(delegate{
            try{return scene.Render(f,mode);}catch{return null;}
        })};
        Shell.Later(450,sample.Expire);
        return sample;
    }
}
