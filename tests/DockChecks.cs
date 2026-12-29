using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;

// Built with /main:DockChecks. Never invoke production startup. Only the
// opt-in TrayMenu fixture requests a real context menu for its own icon.
internal static class DockChecks {
    internal static void Check(bool value,string description){
        if(!value)throw new InvalidOperationException(description);
    }
    [STAThread] public static int Main(string[] args){
        if(!Shell.StudioTesting||args.Length!=2)return 2;
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-data");
        var temp=new DirectoryInfo(Shell.Dir);
        if(temp.Exists||temp.Parent.FullName!=root||!temp.Name.StartsWith("studio-"))return 2;
        Directory.CreateDirectory(root);
        if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)return 2;
        temp.Create();
        try{
            switch(args[1]){
                case "TrayMap":DockTray.ProbeMap();return 0;
                case "Optics":
                    DockTray.CheckMenuMapping();
                    QuotaValueChecks.Run();
                    CwLinkChecks.Run();
                    ThemeActivationChecks.Run(false);
                    Config();ScanChanges();Preferences();StartShortcut();GeneratorChecks.Run();ThemeAliasChecks.Run();WallpaperChecks.Run();
                    TrayPinChecks.Run();Dock.VerifyMinimizeFrames();
                    return OpticsCheck.Run();
                case "Icons":return IconArtworkChecks.Run();
                case "StarterUpgrade":StarterUpgradeChecks.Run();return 0;
                case "GlassPair":Settings.RenderGlassPair();return 0;
                case "MenuGeometry":return OpticsCheck.MenuGeometry();
                case "Catalog":return LocalCatalogCheck();
                case "Capture":return CaptureCheck.Run();
                case "Start":return StartCheck.Run();
                case "Runtime":return RuntimeCheck.Run();
                case "Minimize":return MinimizeMotionChecks.Run();
                case "ThemeActivation":return ThemeActivationChecks.Run(false);
                case "InstalledTheme":return ThemeActivationChecks.Run(true);
            }
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Startup+=async delegate{
                try{
                    if(args[1]=="TrayBridge"){
                        await NativeTools.CheckTrayBridge();
                        app.Shutdown(0);return;
                    }
                    if(args[1]=="TrayMenu"){
                        await TrayMenuChecks.Run();
                        app.Shutdown(0);return;
                    }
                    if(args[1]=="LiveGlass"){
                        await Settings.CheckLiveGlass();
                        app.Shutdown(0);return;
                    }
                    Config();
                    QuotaRefreshChecks.Run();
                    QuotaPanelChecks.Run(args[1]=="Render");
                    await NativeTools.CheckOutsidePress();
                    await QuickCacheChecks.Run();
                    await Layout(args[1]=="Render");
                    Console.WriteLine("PASS settings, migration, color, spacing, widget modes and icon size");
                    app.Shutdown(0);
                }catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
            };
            return app.Run();
        }finally{
            temp.Refresh();
            if(temp.Exists&&(temp.Attributes&FileAttributes.ReparsePoint)==0)temp.Delete(true);
        }
    }
    // Optional read-only audit against the local AppsFolder and bundled
    // theme. Print totals only. No Explorer UI, installed profile or network.
    static int LocalCatalogCheck(){
        Looks.data.art=new System.Web.Script.Serialization.JavaScriptSerializer()
            .Deserialize<System.Collections.Generic.Dictionary<string,string>>(File.ReadAllText(Path.Combine("icons","index.json")));
        StartCatalog.Snapshot();
        var entries=StartPrograms.Load();
        var clock=Stopwatch.StartNew();
        while(!StartCatalog.Ready&&clock.ElapsedMilliseconds<20000)System.Threading.Thread.Sleep(100);
        Check(StartCatalog.Ready&&entries.Count>0,"local catalog unavailable");
        SunnyStart.SetCatalogFixture(entries);
        var index=LocalStudio.Inventory();
        var keys=new System.Collections.Generic.HashSet<string>(index.SelectMany(i=>i.Aliases),StringComparer.OrdinalIgnoreCase);
        int available=entries.Count(p=>keys.Contains(p.MenuKey)||keys.Contains(p.Key));
        var originals=entries.Where(p=>LocalStudio.AssetFor(p.MenuKey)==null&&LocalStudio.AssetFor(p.EntryKey)==null&&LocalStudio.AssetFor(p.Key)==null).ToList();
        Console.WriteLine("Start entries {0}, editable in studio {1}, bundled art {2}, unmatched {3}, native >=96 px {4}, native <48 px {5}, missing {6}",
            entries.Count,available,entries.Count-originals.Count,originals.Count,
            originals.Count(p=>StartCatalog.Resolution(p.Artwork)>=96),
            originals.Count(p=>StartCatalog.Resolution(p.Artwork)<48),originals.Count(p=>p.Artwork==null));
        Check(available==entries.Count,"not all menu entries are available in studio");
        foreach(var p in originals.Where(p=>p.Artwork is BitmapSource)){
            var image=p.Icon(66) as Image;
            Check(image!=null&&image.Source!=null&&image.Width==66&&image.Height==66,"native menu art");
            var source=p.Artwork as BitmapSource;
            var framed=(Image)AppArtwork.NativeTile(source,52);
            Check(framed.Source.IsFrozen&&framed.Source==((Image)AppArtwork.NativeTile(source,34)).Source,
                "fallback tiles are cached across icon sizes");
        }
        ThemeAliasChecks.Audit(entries,originals);
        return 0;
    }
    static void StartShortcut(){
        // Only exercise tap/chord classification. No system hook or input.
        foreach(int win in new[]{0x5B,0x5C}){
            var tap=new WinTap();
            Func<int,bool> down=k=>tap.Step(k,false,false,false);
            Func<int,bool> up=k=>tap.Step(k,true,false,false);
            Check(!up(win)&&!down(win)&&!down(win)&&up(win)&&!up(win),"Win release toggles exactly once");
            foreach(int combo in new[]{0x44,0x45,0x52,0x4C,0x10,0x11,0x12}){
                Check(!down(win)&&!down(combo)&&!up(combo)&&!down(win)&&!up(win),"Win chord passthrough");
            }
            Check(!tap.Step(win,false,false,true)&&!up(win),"held modifier or hidden Dock");
            Check(!tap.Step(win,false,true,false)&&!tap.Step(win,true,true,false),"ignore injected Win");
            int other=win==0x5B?0x5C:0x5B;
            Check(!down(win)&&!down(other)&&!up(win)&&!up(other),"two modifiers");
            Check(!down(win)&&up(win),"Win rearmed");
        }
        Console.WriteLine("PASS left/right Win tap, repeats, modifier chords and injected input");
    }
    static void Preferences(){
        Check(!Looks.data.primaryOnly&&Shell.UseScreen(false,false)&&Shell.UseScreen(true,false),"all displays on upgrade");
        Check(!Shell.UseScreen(false,true)&&Shell.UseScreen(true,true),"primary only");
        Shell.ChangeScreens(true);
        Shell.tray.Add(new TrayItem{Key=Widgets.Reporter,Name="CW"});
        Shell.tray.Add(new TrayItem{Key="tray:sample",Name="Sample"});
        var ids=Widgets.Keys().ToArray();
        Check(ids.Length==6&&Widgets.Visible().SequenceEqual(ids)&&Widgets.Name("cw")=="Codex 用量","independent quota item");
        Looks.data.rightOrder.Add("date");
        foreach(string id in ids)Widgets.Enable(id,false);
        Looks.data=new Looks();Looks.Load();
        Check(Looks.data.primaryOnly&&!Widgets.Visible().Any()&&Widgets.Keys().Count()==6,"all hidden, remain configurable");
        foreach(string id in ids)Widgets.Enable(id,true);
        Check(Widgets.Visible().First()=="date"&&Widgets.Visible().Count()==6,"restored widget order");
        Shell.tray.Clear();
        Check(Widgets.Visible().Contains("cw"),"quota without third party tray icon");
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var response=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(
            "{\"account\":{\"email\":\"demo@example.org\"},\"rateLimitsByLimitId\":{\"codex\":{"+
            "\"primary\":{\"windowDurationMins\":10080,\"usedPercent\":21,\"resetsAt\":1893456000},"+
            "\"secondary\":{\"windowDurationMins\":300,\"usedPercent\":49.5}}}}");
        var sample=QuotaFace.Parse(response);
        Check(sample.Weekly==79&&sample.Session==51&&sample.Account=="d***@example.org","window order and masked ID");
        Check(sample.Reset.ToUniversalTime().Year==2030,"weekly deadline");
        response.Remove("account");
        Check(QuotaFace.Parse(response).Weekly<0,"unbound cannot display data");
        Check(!Looks.data.codexBound&&File.ReadAllText(Path.Combine(Shell.Dir,"glass.json")).IndexOf("example.org")<0,"no account details in profile");
        Looks.data=new Looks();Looks.InitStartGlass();
        Console.WriteLine("PASS isolated preferences, multi-display selection, widget toggles, migration and simulated Codex limits");
    }
    static void ScanChanges(){
        Func<DockApp> app=()=>new DockApp{Key="sample.exe",Name="Sample",Path="sample.exe",
            Windows={new IntPtr(13),new IntPtr(24)}};
        var first=new System.Collections.Generic.List<DockApp>{app()};
        var second=new System.Collections.Generic.List<DockApp>{app()};
        Check(DockApps.SameApplications(first,second),"unchanged application scan");
        second[0].Windows.Reverse();
        Check(!DockApps.SameApplications(first,second),"window order changed");
        second[0]=app();second[0].Active=true;
        Check(!DockApps.SameApplications(first,second),"focus changed");
        second[0]=app();second[0].Pinned=true;
        Check(!DockApps.SameApplications(first,second),"pin changed");
        second[0]=app();second[0].Windows[0]=new IntPtr(73);
        Check(!DockApps.SameApplications(first,second),"window replaced");
        second[0]=app();second[0].Path="another.lnk";
        Check(!DockApps.SameApplications(first,second),"launch identity changed");
        Console.WriteLine("PASS unchanged scan, activation, launch and grouping changes");
    }
    static void Config(){
        string path=Path.Combine(Shell.Dir,"glass.json");
        Looks.Load();
        var fresh=Looks.data;
        Check(fresh.scale==163&&fresh.iconSize==42&&fresh.spacing==8&&fresh.bottomGap==4&&
            fresh.whiteDivider==true&&fresh.primaryOnly&&fresh.clock==2&&fresh.date==2&&fresh.frames,"first run design");
        Check(fresh.rightOrder.SequenceEqual(new[]{"up","control","cw","clock","date"})&&
            fresh.hiddenWidgets.Count==0&&fresh.manualWidgetGlass&&fresh.quotaStyle==0&&fresh.widgetThemes.Count==4&&
            new[]{"up","control","clock","date"}.All(id=>!fresh.widgetThemes[id]),"widget layout");
        Func<Finish,int[]> values=f=>new[]{f.opacity,f.frost,f.highlight,f.shadow,f.refraction,f.radius};
        Check(fresh.mode==0&&values(Looks.Now).SequenceEqual(new[]{8,0,33,12,10,15})&&
            values(fresh.styles[1]).SequenceEqual(new[]{56,84,52,36,20,15})&&
            values(fresh.styles[2]).SequenceEqual(new[]{30,48,68,42,52,15}),"default Dock materials");
        var widgetDefaults=new[]{32,0,33,12,10,15};
        Check(fresh.widgetGlass!=null&&fresh.widgetGlass!=Looks.Now&&Looks.WidgetFinish==fresh.widgetGlass&&
            values(fresh.widgetGlass).SequenceEqual(widgetDefaults),"first run independent widget glass");
        fresh.manualWidgetGlass=false;
        foreach(int mode in new[]{0,1,2}){
            fresh.mode=mode;
            var widget=Looks.WidgetFinish;
            Check(values(widget).SequenceEqual(values(Looks.Now))&&values(fresh.widgetGlass).SequenceEqual(widgetDefaults)&&
                Glass.WidgetFilm(Looks.Now,widget,mode)==0,"following Dock preserves manual glass in mode "+mode);
        }
        fresh.mode=0;fresh.manualWidgetGlass=true;
        Check(fresh.startMode==0&&fresh.startAppearance==0&&
            values(Looks.StartFinish).SequenceEqual(new[]{0,90,21,0,4,14})&&
            values(fresh.startStyles[1]).SequenceEqual(new[]{88,95,52,36,20,22})&&
            values(fresh.startStyles[2]).SequenceEqual(new[]{30,48,68,42,52,22}),"independent Start design");
        Check(fresh.favoriteColumnGap==11&&fresh.favoriteRowGap==19&&fresh.favoriteGroupGap==1&&
            fresh.favoriteHeadingGap==6,"starting spacing");
        var view=SunnyStart.MenuView.NewDesign();
        Check(view.Grid&&view.ShowNames&&view.ShowFavoriteNames&&view.ListPx==23&&
            view.GridPx==66&&view.Favorites==68,"default Start views");
        var oldView=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<SunnyStart.MenuView>("{}");
        Check(!oldView.ShowFavoriteNames,"older views keep icon-only favorites");
        Check(!fresh.codexBound&&fresh.order.Count==0&&fresh.art.Count==0&&fresh.pinnedTray.Count==0,
            "no personal data in new design");
        Looks.Save();Looks.Load();
        Check(Looks.data.primaryOnly&&Looks.data.whiteDivider==true&&Looks.data.manualWidgetGlass&&
            Looks.data.favoriteGroupGap==1&&
            values(Looks.WidgetFinish).SequenceEqual(widgetDefaults),"new defaults survive reload");
        Looks.data.whiteDivider=false;Looks.data.primaryOnly=false;Looks.data.ResetLayout();
        Check(Looks.data.whiteDivider==true&&!Looks.data.primaryOnly,"reset layout preserves screen choice");
        File.WriteAllText(path,"{\"mode\":2,\"whiteDivider\":true,\"spacing\":6,\"scale\":163}");
        Looks.Load();
        Check(Looks.data.iconSize==40&&Looks.data.whiteDivider==true&&!Looks.data.primaryOnly&&
            !Looks.data.manualWidgetGlass&&Looks.data.widgetGlass==null&&Looks.data.favoriteGroupGap==25,
            "legacy preferences survive upgrade");
        Check(Looks.data.startMode==2&&Looks.StartFinish.frost==Looks.Now.frost,"initial glass migration");
        Looks.StartFinish.frost=73;
        Looks.data.iconSize=52;Looks.data.whiteDivider=null;
        Looks.data.widgetThemes["control"]=true;
        Looks.data.widgetThemes["up"]=false;
        Looks.Save();Looks.data=new Looks();Looks.Load();
        Check(Looks.data.startMode==2&&Looks.StartFinish.frost==73&&Looks.Now.frost!=73,"independent glass");
        Check(Looks.data.whiteDivider==null&&Looks.data.iconSize==52&&Looks.data.scale==163,"persisted preferences");
        Check(Widgets.Follow("control")&&!Widgets.Follow("up"),"independent switches");
        Check(Widgets.Theme("control")==null,"missing artwork uses default");
        Looks.data.manualWidgetGlass=true;
        Looks.data.widgetGlass=new Finish{opacity=18,frost=6,highlight=41,shadow=17,refraction=7,radius=21};
        Looks.Save();Looks.Load();
        Check(Looks.data.manualWidgetGlass&&values(Looks.WidgetFinish).SequenceEqual(new[]{18,6,41,17,7,21}),
            "existing manual widget glass survives upgrade");
        Looks.data.manualWidgetGlass=false;
        Looks.Save();Looks.Load();
        Check(!Looks.data.manualWidgetGlass&&Looks.data.widgetGlass.opacity==18&&
            values(Looks.WidgetFinish).SequenceEqual(values(Looks.Now)),"existing follow preference survives upgrade");
        File.WriteAllText(path,"{\"mode\":0,\"whiteDivider\":false,\"iconSize\":-1}");
        Looks.Load();
        Check(Looks.data.whiteDivider==false&&Looks.data.iconSize==Looks.MinIconSize,"black divider and lower bound");
        Looks.data=new Looks();Looks.InitStartGlass();
    }
    static async Task Layout(bool render){
        Shell.apps.Add(new DockApp{Key="explorer.exe",Name="资源管理器"});
        Shell.apps.Add(new DockApp{Key=Shell.Exe,Name="SunnyDock",Icon=Settings.Logo});
        Shell.tray.Add(new TrayItem{Key="tray:sample",Name="Sample"});
        Looks.data.rightOrder.Add("tray:sample");
        string asset=LocalStudio.Store(LocalStudio.Original(new LocalStudio.Item{Id="test",Source=Settings.Logo}));
        LocalStudio.Assign("control",asset);
        Check(Widgets.Theme("control")!=null,"direct assignment enables the chosen theme");
        Looks.data.widgetThemes["control"]=false;
        var dock=new Dock(Screen.PrimaryScreen){Opacity=0,Topmost=false};
        dock.Show();dock.Position();dock.Populate();dock.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        dock.VerifyLayout();
        dock.VerifyMinimizeTarget();
        dock.CheckPinDrops();
        await dock.VerifyDockMotion();
        await dock.VerifyIdleRendering();
        dock.Close();
        // Leave the synthetic tray and size extremes behind. Render the same
        // keycaps and first-run layout a fresh install would use.
        Shell.tray.Clear();
        Looks.data=Looks.NewDesign();
        Looks.InitStartGlass(true);
        var bundle=new System.Web.Script.Serialization.JavaScriptSerializer()
            .Deserialize<System.Collections.Generic.Dictionary<string,string>>(File.ReadAllText(Path.Combine("icons","index.json")));
        var directory=Directory.CreateDirectory(Path.Combine(Shell.Dir,"icons"));
        foreach(string id in new[]{"up","control","win"}){
            string file=bundle[id];
            Check(Path.GetFileName(file)==file&&file.StartsWith("sunny-"),"bundled icon filename "+id);
            File.Copy(Path.Combine("icons",file),Path.Combine(directory.FullName,file));
            Looks.data.art[id]=file;
        }
        Check(Widgets.Theme("up")==null&&Widgets.Theme("control")==null&&
            IconStore.Get("up")!=null&&IconStore.Get("control")!=null&&IconStore.Get("win")!=null,
            "default glass buttons retain optional theme artwork");
        Looks.Save();
        var settings=new Settings{ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,
            Left=SystemParameters.VirtualScreenLeft-900,Top=0,Opacity=0};
        settings.Show();
        await settings.VerifyPages(render);
        await settings.CheckWidgetGlass(render);
        Workshop.CheckKeyDialog(settings,render);
        QuotaFace.CheckDial(render);
        await settings.VerifySettingsExit();
    }
    internal static void Save(Visual view,int width,int height,string file){
        var bitmap=new RenderTargetBitmap(width*2,height*2,192,192,PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,file)))encoder.Save(stream);
    }
}

public partial class Dock {
    internal void VerifyLayout(){
        foreach(int size in new[]{24,40,52}){
            Looks.data.iconSize=size;Coat();UpdateLayout();
            foreach(var t in tiles.Where(t=>t.click!=null)){
                var bounds=t.icon.TransformToAncestor(canvas).TransformBounds(new Rect(t.icon.RenderSize));
                DockChecks.Check(Math.Abs(bounds.Width-size)<.5&&Math.Abs(bounds.Height-size)<.5,
                    (t.right??"application")+" size "+bounds.Size+" expected "+size);
                DockChecks.Check(t.slot.Width==size+Looks.data.spacing,"slot spacing");
            }
            DockChecks.Check(plate.Height==60&&tiles.Count==10,"fixed board and six right slots");
            double startWidth=plate.Width,left=Canvas.GetLeft(plateLayer);
            for(int frame=0;frame<32;frame++)LayoutZoom(tiles[1].start+pitch/2,true,1d/120);
            DockChecks.Check(stretch.ScaleX>1&&plate.Width==startWidth&&Canvas.GetLeft(plateLayer)==left&&
                plate.IsMeasureValid&&plate.IsArrangeValid,"hover must not lay out the board again");
            for(int frame=0;frame<90;frame++)LayoutZoom(0,false,1d/120);
            DockChecks.Check(stretch.ScaleX==1&&plateLayer.CacheMode!=null,"hover settles into cache");
        }
        foreach(int value in new[]{0,255,0}){
            var data=Enumerable.Repeat((byte)value,32*32*4).ToArray();
            var image=BitmapSource.Create(32,32,96,96,PixelFormats.Bgra32,null,data,128);
            plate.Background=new ImageBrush(image);
            DockChecks.Check(ink.Brush.Color==(value==0?Colors.White:Colors.Black),"divider contrast");
        }
        Looks.data.whiteDivider=false;ink.Refresh();
        DockChecks.Check(ink.Brush.Color==Colors.Black,"manual override");
        Looks.data.whiteDivider=null;
    }
}

public partial class Settings {
    void CheckAppearanceSliders(){
        double savedWidth=content.Width;
        try{
            foreach(double width in new[]{content.ActualWidth,content.ActualWidth-36}){
                content.Width=width;UpdateLayout();
                Func<FrameworkElement,Rect> bounds=e=>e.TransformToAncestor(content).TransformBounds(new Rect(e.RenderSize));
                Rect first=Rect.Empty,firstLabel=Rect.Empty,firstValue=Rect.Empty;
                double bottom=0;
                foreach(string name in new[]{"整体大小","图标大小","图标间距","距屏幕底部"}){
                    var track=WidgetControl(content,name);
                    DockChecks.Check(track!=null&&track.IsVisible,"missing appearance slider "+name);
                    var texts=((Panel)track.Parent).Children.OfType<TextBlock>().ToArray();
                    var label=texts.Single(t=>t.Text==name);
                    var value=texts.Single(t=>t!=label);
                    var left=bounds(label);var bar=bounds(track);var right=bounds(value);
                    if(first.IsEmpty){first=bar;firstLabel=left;firstValue=right;}
                    DockChecks.Check(bar.Width>0&&bar.Height>0&&bar.Top>=bottom-.5&&
                        Math.Abs(left.Left-firstLabel.Left)<.5&&Math.Abs(right.Right-firstValue.Right)<.5&&
                        Math.Abs(bar.Left-first.Left)<.5&&Math.Abs(bar.Right-first.Right)<.5,
                        "misaligned appearance slider "+name+" at "+width);
                    DockChecks.Check(left.Left>=0&&left.Right<=bar.Left+.5&&bar.Right<=right.Left+.5&&
                        right.Right<=width+.5&&right.Bottom<=content.ActualHeight+.5&&value.Text.Length>0,
                        "clipped slider row "+name+" at "+width);
                    foreach(var text in texts){
                        var natural=T(text.Text,text.FontSize);natural.FontWeight=text.FontWeight;
                        natural.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                        DockChecks.Check(natural.DesiredSize.Width<=text.ActualWidth+.5,"truncated slider text "+text.Text);
                    }
                    bottom=bar.Bottom;
                }
            }
        }finally{content.Width=savedWidth;UpdateLayout();}
        Console.WriteLine("PASS four appearance sliders aligned at normal and reduced widths");
    }
    internal async Task VerifyPages(bool render){
        foreach(string name in new[]{"appearance","widgets","clock","codex","theme","start"}){
            switch(name){
                case "widgets":Open(2,null);break;
                case "clock":selectedWidget="clock";Open(2,null);break;
                case "codex":selectedWidget="cw";Open(2,null);break;
                case "theme":selectedWidget="control";Looks.data.widgetThemes[selectedWidget]=true;Open(2,null);break;
                case "start":Open(3,null);break;
            }
            for(int i=0;painting&&i<100;i++)await Task.Delay(20);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            UpdateLayout();
            DockChecks.Check(!painting&&tabs.Children.Count==4,"tab count or pending paint");
            DockChecks.Check(content.DesiredSize.Height<=482,"overflow in "+name+": "+content.DesiredSize.Height);
            if(name=="appearance")CheckAppearanceSliders();
            if(demo!=null)DockChecks.Check(demo.Background is ImageBrush,"rendered preview");
            if(render)DockChecks.Save((Visual)Content,652,600,name+".png");
            if(name=="codex")await CheckQuotaStyles(render);
        }
    }
}
