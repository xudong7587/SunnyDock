using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

// Run only through DockChecks. Non-activating, transparent HWNDs with synthetic
// pixels exercise menu layout without interacting with Explorer.
internal static class StartCheck {
    internal static int Run(){
        if(!Shell.StudioTesting)return 2;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async delegate{
            try{
                Looks.Load();
                SunnyStart.SeedCheck();
                var settings=new Settings(3){ShowActivated=false,ShowInTaskbar=false,Opacity=0,IsHitTestVisible=false};
                settings.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await settings.CheckStartPreview();
                await SunnyStart.CheckOpenCost(settings);
                await SunnyStart.CheckOutsideDismiss(settings);
                settings.Close();
                Console.WriteLine("PASS Start preview, glass, virtualization, alphabet, independent favorite labels, search and reopen");
                app.Shutdown(0);
            }catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
        };
        return app.Run();
    }
}

public partial class Settings {
    static Grid RadiusTrack(DependencyObject root){
        var grid=root as Grid;
        if(grid!=null&&AutomationProperties.GetName(grid)=="圆角半径")return grid;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=RadiusTrack(VisualTreeHelper.GetChild(root,i));
            if(child!=null)return child;
        }
        return null;
    }
    internal async Task CheckStartPreview(){
        var track=RadiusTrack(content);
        DockChecks.Check(track!=null,"Start radius track");
        int dock=Looks.Now.radius,menu=Looks.StartFinish.radius;
        Action adjust=delegate{
            // Exercise the actual slider handler, without sending system input.
            track.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),
                Environment.TickCount,Key.Right){RoutedEvent=Keyboard.KeyDownEvent});
        };
        var sw=Stopwatch.StartNew();
        adjust();
        DockChecks.Check(previewMenu!=null&&Looks.Now.radius==dock&&Looks.StartFinish.radius==menu+1,"slider preview");
        var first=previewMenu;
        await first.CheckFrame(sw);
        await first.CheckVirtualization();
        sw.Restart();
        for(int i=0;i<8;i++)adjust();
        DockChecks.Check(previewMenu==first&&Looks.StartFinish.radius==menu+9,"preview reused while adjusting");
        await first.CheckFrame(sw);
        CloseStartPreview();
        first.CheckDismissed();
        sw.Restart();
        PreviewStart();
        DockChecks.Check(previewMenu!=null&&previewMenu!=first,"fresh menu after close");
        await previewMenu.CheckFrame(sw);
        var last=previewMenu;
        CloseStartPreview();last.CheckDismissed();
        await SunnyStart.CheckPresentation(this);
        PreviewStart();last=previewMenu;
        Open(2,null);
        DockChecks.Check(previewMenu==null,"preview closed on switching tabs");
        last.CheckDismissed();
    }
}

partial class SunnyStart {
    internal static void SetCatalogFixture(System.Collections.Generic.List<StartProgram> items){cache=items;}
    internal static async Task CheckOpenCost(Window owner){
        if(!Shell.StudioTesting||host.Opacity!=0)throw new InvalidOperationException();
        var bounds=new Rect(100,100,1124,722);
        Looks.data.startAppearance=0;Looks.data.startMode=2;
        Looks.StartFinish.shadow=42;Looks.StartFinish.frost=48;
        var groups=Enumerable.Range(0,4).Select(i=>new FavoriteGroup{Name="Group "+i,
            Items=cache.Skip(i*11).Take(11).Select(x=>x.Id).ToList()}).ToList();
        System.IO.File.WriteAllText(FavoritesFile,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(groups));
        var layout=new MenuView{Favorites=52,ShowFavoriteNames=true,GridPx=66};
        System.IO.File.WriteAllText(ViewFile,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(layout));
        for(int pass=0;pass<6;pass++){
            if(pass==1){
                ClearStandby();
                WarmLayout(bounds);
                DockChecks.Check(standby!=null&&standby.scene==null&&standby.snapshot==null&&
                    standby.Parent==null&&!host.IsVisible,"offscreen warm-up has no window or screen pixels");
            }
            var prepared=pass>=4?BeginPressSample(bounds,PresentationSource.FromVisual(owner).CompositionTarget.TransformToDevice):null;
            if(prepared!=null)await Task.Delay(45);
            var sw=Stopwatch.StartNew();
            var menu=TakeMenu(bounds);menu.IsHitTestVisible=false;
            menu.earlySample=prepared;
            if(pass>0)DockChecks.Check(menu.surfaces!=null,"layout is reused for clean page");
            active=menu;
            menu.OpenMenu(owner,bounds);
            var build=sw.ElapsedMilliseconds;
            while((!menu.layoutReady||!menu.frameReady)&&sw.ElapsedMilliseconds<3000)await Task.Delay(1);
            var ready=sw.ElapsedMilliseconds;
            await menu.CheckReveal();
            if(prepared!=null)DockChecks.Check(prepared.Scene==null&&prepared.Frame==null,"consumed mouse-down sample released");
            var shown=sw.ElapsedMilliseconds;
            var cells=menu.visibleRows.Where(a=>a.Element!=null).Select(a=>a.Element)
                .Concat(menu.favoriteAreas.SelectMany(a=>a.Cells.Children.OfType<Border>())).ToArray();
            DockChecks.Check(cells.Length>44,"both columns in benchmark");
            var enters=new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseEnterEvent};
            var leaves=new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseLeaveEvent};
            for(int i=0;i<300;i++){
                var c=cells[i%cells.Length];c.RaiseEvent(enters);c.RaiseEvent(leaves);
            }
            Console.WriteLine("Open {0}  build {1} ms  ready {2} ms  revealed {3} ms  300 hover pairs {4} ms",
                pass,build,ready,shown,sw.ElapsedMilliseconds-shown);
            if(pass==0)menu.CheckFavoriteSpacing();
            menu.DismissMenu();
            DockChecks.Check(menu.brightness==null&&menu.scene==null&&menu.snapshot==null&&
                menu.menuGlass.Background==Brushes.Transparent,"layout cache must not hold a desktop image");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        layout.Grid=false;
        System.IO.File.WriteAllText(ViewFile,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(layout));
        var rows=TakeMenu(bounds);
        DockChecks.Check(rows.surfaces==null&&!rows.view.Grid,"external layout change invalidates cached view");
        active=rows;rows.IsHitTestVisible=false;
        rows.OpenMenu(owner,bounds);
        await rows.CheckReveal();
        rows.DismissMenu();
        DockChecks.Check(standby==rows,"cache list first page");
        RememberLaunch(cache[3].Id);
        DockChecks.Check(TakeMenu(bounds)!=rows,"recent launch updates list");
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr window,int attr,out int value,int size);
    bool AppCloak(){
        int state;
        DockChecks.Check(DwmGetWindowAttribute(surfaceHandle,14,out state,sizeof(int))==0,"DWM cloak query");
        return (state&1)!=0;
    }
    async Task CheckReveal(){
        var start=Stopwatch.StartNew();
        while(!presented&&start.ElapsedMilliseconds<3000){
            DockChecks.Check(cloaked&&AppCloak(),"native window exposed before the new frame");
            await Task.Delay(5);
        }
        DockChecks.Check(presented&&!cloaked&&!AppCloak()&&firstRender.HasValue&&
            presentationLimit==null&&layoutReady&&surfaces.Opacity==1,"native presentation or event cleanup");
    }
    internal static void SeedCheck(){
        // An isolated synthetic catalogue: even the fallback icon lookup
        // never needs to enumerate the local Start menu.
        var art=LocalStudio.Store(LocalStudio.Original(new LocalStudio.Item{Id="test",Source=Settings.Logo}));
        cache=Enumerable.Range(0,450).Select(i=>new StartProgram{
            Key="test:"+i,Id="app"+i,Name=(i<150?"Application ":i<300?"Music ":i<410?"Zoom ":"9 Tools ")+i.ToString("0000")}).ToList();
        foreach(var p in cache)Looks.data.art[p.Key]=art;
        scanned=DateTime.UtcNow;
        var window=MenuWindow();
        window.Topmost=false;window.Opacity=0;window.ShowActivated=false;
        var sw=Stopwatch.StartNew();
        WarmStartGlass(1108,706);
        new WindowInteropHelper(window).EnsureHandle();
        Console.WriteLine("Start empty HWND warm-up {0} ms",sw.ElapsedMilliseconds);
    }
    internal async Task CheckFrame(Stopwatch sw){
        while(sw.ElapsedMilliseconds<4000){
            DockChecks.Check(surfaces.Opacity==0||menuGlass.Background is ImageBrush,"exposed placeholder");
            if(surfaces.Opacity>0&&snapshot==null&&!refreshPending)break;
            await Task.Delay(8);
        }
        DockChecks.Check(surfaces.Opacity==1&&menuGlass.Background is ImageBrush&&snapshot==null,
            "Start desktop frame timed out");
        await CheckReveal();
        DockChecks.Check(Math.Abs(menuGlass.Radius-Looks.StartFinish.radius*main.LayoutTransform.Value.M11)<.01,
            "latest preview value");
        Console.WriteLine("Start glass ready {0} ms, {1:F0} x {2:F0} DIP",sw.ElapsedMilliseconds,ActualWidth,ActualHeight);
    }
    internal static async Task CheckPresentation(Settings owner){
        int saved=Looks.data.startAppearance;
        var seed=cache;
        var bounds=new Rect(10,10,920,540);
        try{
            Looks.data.startAppearance=0;
            var cancelled=Preview(owner,bounds);
            DockChecks.Check(cancelled.AppCloak(),"cloak before Show");
            cancelled.DismissMenu();
            cancelled.CheckDismissed();
            foreach(int appearance in new[]{1,2,1,2}){
                Looks.data.startAppearance=appearance;
                var menu=Preview(owner,bounds);
                await menu.CheckReveal();
                DockChecks.Check(host.Content==menu&&menu.layoutReady&&menu.surfaces.Opacity==1&&
                    menu.main.RenderTransform.Value.IsIdentity&&menu.main.IsArrangeValid,"opaque first frame at rest");
                menu.DismissMenu();
                menu.CheckDismissed();
                var pending=Preview(owner,bounds);
                pending.layoutReady=true;pending.PresentMenu();
                DockChecks.Check(pending.presentationLimit!=null&&pending.AppCloak(),"cancel after layout but before render");
                pending.DismissMenu();pending.CheckDismissed();
            }
            cache=null;loading=true;
            var cold=Preview(owner,bounds);
            DockChecks.Check(!cold.layoutReady&&cold.surfaces.Opacity==0,"cold placeholder hidden");
            // Let the loading hint reach the presentation queue, then replace
            // it before the window could be unhidden.
            cold.layoutReady=true;cold.PresentMenu();
            DockChecks.Check(cold.presentationLimit!=null&&cold.AppCloak(),"cold hint queued");
            cache=seed;loading=false;
            cold.CatalogReady(cache);
            DockChecks.Check(cold.presentationLimit==null&&cold.surfaces.Opacity==0&&cold.AppCloak(),
                "cold hint cannot reveal a partial frame");
            await cold.CheckReveal();
            DockChecks.Check(cold.surfaces.Opacity==1&&cold.query!=null&&cold.main.RenderTransform.Value.IsIdentity,
                "cold menu first frame contains apps");
            cold.DismissMenu();
            Console.WriteLine("PASS native DWM window hidden until menu render, repeated open, cancellation and cleanup");
        }finally{
            if(active!=null)active.DismissMenu();
            Looks.data.startAppearance=saved;cache=seed;loading=false;
        }
    }
    internal async Task CheckVirtualization(){
        UpdateLayout();
        var names=(System.Windows.Controls.Primitives.ToggleButton)((DockPanel)favoriteSection.Children[0]).Children[0];
        bool appNames=view.ShowNames;
        DockChecks.Check(view.Grid&&view.ShowNames&&view.ShowFavoriteNames&&names.IsChecked==true&&
            view.ListPx==23&&view.GridPx==66&&view.Favorites==68,"fresh Start layout and icon sizes");
        names.IsChecked=false;UpdateLayout();
        DockChecks.Check(!view.ShowFavoriteNames&&view.ShowNames==appNames,"favorite labels independent");
        SaveView();
        DockChecks.Check(!ReadView().ShowFavoriteNames,"hidden favorite labels persist");
        names.IsChecked=true;UpdateLayout();
        var tile=FavoriteTile(programs[0]);
        DockChecks.Check(view.ShowFavoriteNames&&view.ShowNames==appNames&&tile.Child is Grid&&
            ((Grid)tile.Child).Children.OfType<TextBlock>().Any(x=>x.Text==programs[0].Name),"favorite label");
        SaveView();
        DockChecks.Check(ReadView().ShowFavoriteNames,"favorite labels persist");
        int count=visibleRows.Count(c=>c.Element!=null);
        Console.WriteLine("Start viewport realized {0}/{1} apps",count,visibleRows.Count);
        DockChecks.Check(visibleRows.Count==450&&count>0&&count<100,"virtualized first screen");
        await CheckAlphabet();
        query.Text="0123";UpdateLayout();
        DockChecks.Check(visibleRows.Count==1&&visibleRows[0].Program.Id=="app123","search result");
        query.Clear();UpdateLayout();
        Highlight(visibleRows.Count-1);UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        DockChecks.Check(SelectedApp!=null&&SelectedApp.Element!=null,"keyboard scroll to virtualized row");
        ChangeView(false);UpdateLayout();
        DockChecks.Check(visibleRows.Count==450&&visibleRows.Count(c=>c.Element!=null)<100,"list view");
        await CheckAlphabet();
    }
    async Task CheckAlphabet(){
        DockChecks.Check(letterTargets.Count==4&&letterTargets["#"].Index==410&&Initial('中')=="Z","letter sections");
        var first=letterTargets["A"].Line;
        list.ScrollIntoView(first);UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var hostItem=list.ItemContainerGenerator.ContainerFromItem(first) as ListBoxItem;
        var heading=hostItem==null?null:hostItem.Content as Border;
        DockChecks.Check(heading!=null&&heading.Tag is LetterTarget,"clickable section heading");
        // In-process WPF events only. Do not send keystrokes to the desktop.
        Func<Key,KeyEventArgs> key=k=>new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),
            Environment.TickCount,k){RoutedEvent=Keyboard.KeyDownEvent};
        heading.RaiseEvent(key(Key.Enter));
        DockChecks.Check(alphabet!=null&&list.Visibility==Visibility.Hidden,"open letter chooser");
        var grid=(Panel)((ScrollViewer)alphabet.Children[1]).Content;
        DockChecks.Check(grid.Children.Count==27&&!grid.Children[1].IsEnabled,"all letters and empty group");
        JumpToLetter("B");
        DockChecks.Check(alphabet!=null,"empty letter ignored");
        AlphabetKey(key(Key.Escape));
        DockChecks.Check(alphabet==null&&list.IsVisible,"Escape keeps menu open");
        OpenAlphabet("A");JumpToLetter("M");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        UpdateLayout();
        var section=list.ItemContainerGenerator.ContainerFromItem(letterTargets["M"].Line) as FrameworkElement;
        DockChecks.Check(section!=null&&Math.Abs(section.TranslatePoint(new Point(),list).Y)<3&&
            SelectedApp!=null&&SelectedApp.Program.Id=="app150","jump to first M app");
        ZoomApps(120,35);UpdateLayout();
        OpenAlphabet("M");JumpToLetter("#");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        DockChecks.Check(SelectedApp!=null&&SelectedApp.Program.Id=="app410"&&visibleRows.Count(c=>c.Element!=null)<100,
            "numeric jump after zoom preserves virtualization");
        OpenAlphabet("#");query.Text="0123";UpdateLayout();
        DockChecks.Check(alphabet==null&&letterTargets.Count==0&&visibleRows.Count==1,"filter dismisses chooser");
        query.Clear();UpdateLayout();
    }
    internal void CheckDismissed(){
        DockChecks.Check(active==null&&host!=null&&host.Content==null&&!host.IsVisible&&snapshot==null&&
            presentationLimit==null&&!cloaked&&!AppCloak()&&
            !(menuGlass.Background is ImageBrush),"menu retained after dismissal");
    }
}
