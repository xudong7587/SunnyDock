using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

internal partial class SunnyStart : Grid {
    static SunnyStart active;
    static Window host;
    internal event Action Dismissed;
    static List<StartProgram> cache;
    internal static IEnumerable<StartProgram> CatalogPrograms {get{return cache??Enumerable.Empty<StartProgram>();}}
    internal static int CatalogRevision {get;private set;}
    internal static bool LoadingPrograms {get{return loading;}}
    static DateTime scanned;
    static int scannedGeneration;
    static bool loading;
    static readonly List<string> history=new List<string>();
    List<StartProgram> programs=new List<StartProgram>();
    Grid main;
    ListBox list;
    TextBox query;
    TextBlock caption;
    bool draggingApp,closing;
    int selection=-1;
    readonly List<AppCell> visibleRows=new List<AppCell>();
    bool preview;

    // The HWND is kept separate from the short-lived, detached menu layout.
    static Window MenuWindow(){
        if(host!=null)return host;
        var window=new Window{Title="SunnyDock · 开始",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            AllowsTransparency=true,Background=Brushes.Transparent,ShowInTaskbar=false,Topmost=true,Width=1,Height=1};
        window.SourceInitialized+=delegate{DisableTransitions(new WindowInteropHelper(window).Handle);};
        window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(active!=null&&!active.preview)active.OnMenuKey(sender,e);
        };
        window.Deactivated+=delegate{
            var menu=active;
            if(menu==null||menu.preview)return;
            int opening=menu.opening;
            if(!menu.presented)menu.deactivatedBeforeReveal=opening;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                if(active==menu&&opening==menu.opening&&!window.IsActive&&!menu.OwnsMenuCapture())
                    menu.DismissFromOutside();
            }));
        };
        window.Closed+=delegate{
            if(host!=window)return;
            host=null;
            if(active!=null)active.DismissMenu();
        };
        return host=window;
    }
    static Rect MenuBounds(Dock owner,double dockTop,Matrix dpi){
        return MenuBounds(owner.screen,dockTop,dpi);
    }
    static Rect MenuBounds(System.Windows.Forms.Screen screen,double dockTop,Matrix dpi){
        var b=screen.Bounds;
        double bottom=dockTop/dpi.M22-8;
        double w=Math.Min(1124,b.Width/dpi.M11-24);
        double h=Math.Max(190,Math.Min(722,bottom-b.Top/dpi.M22-12));
        return new Rect(b.Left/dpi.M11+(b.Width/dpi.M11-w)*.5,Math.Max(b.Top/dpi.M22+5,bottom-h),w,h);
    }
    static void WarmWindow(){
        if(host!=null||Shell.views.Any(v=>v.IsMouseOver))return;
        var dock=Shell.views.FirstOrDefault(v=>v.IsVisible);
        if(dock==null)return;
        try{
            var dpi=PresentationSource.FromVisual(dock).CompositionTarget.TransformToDevice;
            var area=MenuBounds(dock,dock.StartTop,dpi);
            if(Looks.data.startAppearance==0)
                WarmStartGlass((int)Math.Round(area.Width-16),(int)Math.Round(area.Height-16));
            new WindowInteropHelper(MenuWindow()).EnsureHandle();
        }
        catch(Exception ex){Shell.Log("Start warm-up: "+ex.Message);}
    }
    static System.Threading.Tasks.Task DecodeFirstPage(List<StartProgram> found){
        var pins=new HashSet<string>(LoadFavorites(found).SelectMany(g=>g.Items),favoriteComparer);
        var visible=found.Where(p=>pins.Contains(p.Id)).Take(48).Concat(ByInitial(found).Take(32));
        return IconStore.Preload(visible.SelectMany(p=>new[]{p.MenuKey,p.DesignKey,p.Key}));
    }
    static async void PrepareFirstPage(List<StartProgram> found){
        try{
            // The menu and the application catalog finish independently.
            // Give aliases a chance to arrive before preloading the first page.
            for(int n=0;n<12&&!StartCatalog.Ready;n++)await System.Threading.Tasks.Task.Delay(350);
            if(cache!=found||active!=null||standby!=null||!StartCatalog.Ready)return;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if(!Shell.views.Any(v=>v.CanSampleEdges))return;
            LocalStudio.Initialize();
            await DecodeFirstPage(found);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var dock=Shell.views.FirstOrDefault(v=>v.CanSampleEdges);
            if(dock==null||cache!=found||active!=null||standby!=null)return;
            var dpi=PresentationSource.FromVisual(dock).CompositionTarget.TransformToDevice;
            WarmLayout(MenuBounds(dock,dock.StartTop,dpi));
        }catch(Exception ex){Shell.Log("Start layout warm-up: "+ex.GetType().Name);}
    }

    public static void Preload(){
        int generation=StartPrograms.Generation;
        if(loading||(cache!=null&&scannedGeneration==generation&&DateTime.UtcNow-scanned<TimeSpan.FromMinutes(15)))return;
        loading=true;
        var ui=Dispatcher.CurrentDispatcher;
        var t=new Thread(delegate(){
            List<StartProgram> found=null;
            try{found=StartPrograms.Load();}
            catch(Exception e){Shell.Log("Programs: "+e.Message);}
            if(ui.HasShutdownStarted)return;
            ui.BeginInvoke(new Action(delegate{
                loading=false;
                if(found!=null&&found.Count>0){
                    cache=found;scanned=DateTime.UtcNow;scannedGeneration=generation;
                    CatalogRevision++;ClearStandby();
                    DockApps.IndexPrograms(found);
                    Shell.Log("Start programs="+found.Count);
                }
                if(active!=null&&active.IsVisible&&active.query==null&&active.main.Children.Count>=2)
                    active.CatalogReady(cache??new List<StartProgram>());
                else if(NativeTools.ResidentStart)PrepareNativeLayout();
                else if(found!=null&&found.Count>0){
                    if(host==null)ui.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(WarmWindow));
                    if(!Shell.StudioTesting)PrepareFirstPage(found);
                }
            }));
        });
        t.IsBackground=true;t.Priority=ThreadPriority.BelowNormal;t.SetApartmentState(ApartmentState.STA);t.Start();
    }
    // Dock commits clicks on release. Deactivation can dismiss the menu
    // between down and up, so decide which menu this press targets on down.
    internal static Action StartButtonPress(Dock owner){
        var shown=active;
        int id=shown==null?0:shown.opening;
        bool close=shown!=null&&!shown.preview&&host!=null&&host.Owner==owner;
        var early=shown==null?BeginPressSample(owner):null;
        return delegate{
            // A different menu opened during this press belongs to another
            // action (e.g. /start). Do not dismiss or retoggle it.
            if(active!=null&&(active!=shown||active.opening!=id))return;
            if(shown!=null)shown.DismissMenu();
            if(!close&&early!=null&&owner.IsVisible)OpenDock(owner,owner.StartTop,early);
            else if(!close)owner.ToggleStart();
        };
    }
    public static void Toggle(Dock owner,double dockTop){
        if(active!=null){
            bool wasPreview=active.preview;
            active.DismissMenu();
            if(!wasPreview)return;
        }
        OpenDock(owner,dockTop,null);
    }
    static void OpenDock(Dock owner,double dockTop,PressSample early){
        try{
            Preload();
            var dpi=PresentationSource.FromVisual(owner).CompositionTarget.TransformToDevice;
            var area=MenuBounds(owner,dockTop,dpi);
            var menu=TakeMenu(area);
            menu.earlySample=early;
            active=menu;
            menu.OpenMenu(owner,area);
        }catch(Exception e){
            Shell.Log("Start open: "+e);if(active!=null)active.DismissMenu();
        }
    }
    internal static SunnyStart Preview(Settings owner,Rect area){
        if(active!=null)active.DismissMenu();
        Preload();
        var menu=new SunnyStart(area.Width){preview=true,IsHitTestVisible=false};
        // Fit the full rail and both app areas into the space beside Settings,
        // including on a scaled laptop display.
        if(area.Width<570)menu.main.LayoutTransform=new ScaleTransform(area.Width/570,area.Width/570);
        active=menu;
        try{menu.OpenMenu(owner,area);return menu;}
        catch{menu.DismissMenu();throw;}
    }
    void OpenMenu(Window owner,Rect area,Matrix? nativeDpi=null){
        opening++;
        var window=MenuWindow();
        window.Owner=owner;window.ShowActivated=!preview&&!Shell.StudioTesting;
        window.Width=area.Width;window.Height=area.Height;window.Left=area.Left;window.Top=area.Top;
        PrepareSurface(window);
        bool reuse=surfaces!=null;
        if(!reuse)ApplyStartGlass();
        // Hover only changes the controls. Composite the stationary glass
        // and its shadow once, independently of text, icons and tooltips.
        // The resident page already owns a precomposed snapshot. Another
        // full-size bitmap cache allocates a new render target on every Show.
        if(!preview&&!NativeTools.ResidentStart)plateLayer.CacheMode=new BitmapCache(1);
        if(window.Content!=this)window.Content=this;
        WatchOutside();
        // The window must be mapped for WPF layout and keyboard focus. Keep
        // its last native frame off the desktop while the new one is drawn.
        if(glassMenu)BeginStartGlass(area,nativeDpi??PresentationSource.FromVisual(owner).CompositionTarget.TransformToDevice);
        window.Show();
        if(!reuse)BuildMenuContent();
        else if(!preview&&!Shell.StudioTesting)query.Focus();
        if(cache==null&&loading&&!NativeTools.ResidentStart){
            // A fast cold scan often finishes just after the first frame.
            // Avoid flashing a placeholder, but don't wait on a slow shell.
            int ticket=opening;
            Shell.Later(120,delegate{
                if(!closing&&opening==ticket&&query==null&&host==window&&window.Content==this)FinishLayout(window);
            });
        }else FinishLayout(window);
    }
    void CatalogReady(List<StartProgram> items){
        if(closing||host==null||host.Content!=this)return;
        // The scan may beat the pending presentation of the slow-scan hint.
        // Keep the HWND cloaked until the replacement rows have been rendered.
        if(!presented&&presentationLimit!=null){
            StopPresentation();firstRender=null;surfaces.Opacity=0;
        }
        layoutReady=false;
        Fill(items);
        FinishLayout(host);
    }
    int layoutVersion;
    void FinishLayout(Window window){
        // Arrange the application rows and favorite groups while hidden.
        // Loaded also lets the realized labels register for contrast sampling.
        int version=++layoutVersion;
        window.UpdateLayout();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
            if(closing||host!=window||window.Content!=this||version!=layoutVersion)return;
            layoutReady=true;
            PresentMenu();
        }));
    }

    static class Palette {
        internal static readonly Dictionary<string,SolidColorBrush> brushes=new Dictionary<string,SolidColorBrush>();
    }
    static SolidColorBrush BrushOf(string color){
        SolidColorBrush b;
        if(Palette.brushes.TryGetValue(color,out b))return b;
        b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));b.Freeze();
        return Palette.brushes[color]=b;
    }
    TextBlock LabelOf(string text,double size,bool bold){
        return WatchInk(new TextBlock{Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            Foreground=lightText?Brushes.White:darkInk,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis});
    }
    SunnyStart(double width){
        Background=Brushes.Transparent;
        TextElement.SetFontFamily(this,new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI"));
        UseLayoutRounding=true;SnapsToDevicePixels=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        main=new Grid{Background=Brushes.Transparent};
        main.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(46)});
        main.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Min(260,Math.Max(172,width*.233)))});
        main.ColumnDefinitions.Add(new ColumnDefinition());
        PreviewMouseDown+=delegate{
            if(alphabet!=null&&!alphabet.IsMouseOver&&!alphabetButton.IsMouseOver)CloseAlphabet(false);
        };
        view=ReadView();
    }
    void BuildMenuContent(){
        var divider=new Border{Background=BrushOf(lightText?"#45FFFFFF":"#29000000"),Width=1,
            Margin=new Thickness(0,17,0,17),HorizontalAlignment=HorizontalAlignment.Right,IsHitTestVisible=false};
        Grid.SetColumn(divider,1);main.Children.Add(divider);
        main.Children.Add(BuildRail());
        if(cache!=null)Fill(cache);
        else{
            var pending=LabelOf("正在读取所有应用…",13,false);
            pending.Margin=new Thickness(10,16,0,0);pending.VerticalAlignment=VerticalAlignment.Top;
            Grid.SetColumn(pending,1);main.Children.Add(pending);
        }
    }
    internal void DismissMenu(){
        if(closing)return;
        bool keep=CanReuse();
        closing=true;StopOutsideWatch();StopPresentation();CancelFavoriteDrag();StopStartGlass();SaveView();
        if(active==this)active=null;
        if(host!=null&&host.Content==this){
            var window=host;
            window.Hide();FocusManager.SetFocusedElement(window,null);
            if(!keep||!NativeTools.ResidentStart||discardHost)window.Content=null;
            window.Owner=null;
            ReleaseSurface(window);
        }
        if(plateLayer!=null)plateLayer.CacheMode=null;
        if(menuGlass!=null&&glassMenu){
            menuGlass.Background=Brushes.Transparent;
            if(NativeTools.ResidentStart){
                menuGlass.Effect=null;
                menuGlass.UpdateLayout();
            }
        }
        brightness=null;
        if(keep)ParkMenu();
        if(Dismissed!=null)Dismissed();
        if(NativeTools.ResidentStart&&!preview){PrepareNativeLayout();AfterStartHidden();}
    }
    internal void Fill(List<StartProgram> items){
        try{
            while(main.Children.Count>2)main.Children.RemoveAt(2);
            programs=items;
            var apps=new DockPanel{Margin=new Thickness(0,9,7,9),Background=Brushes.Transparent};
            apps.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e){
                if((Keyboard.Modifiers&ModifierKeys.Control)==0)return;
                e.Handled=true;
                CloseAlphabet();
                if(!draggingApp&&favoriteHeld==null)ZoomApps(e.Delta,e.GetPosition(list).Y);
            };
            Grid.SetColumn(apps,1);main.Children.Add(apps);
            var head=new Grid{Height=32,Margin=new Thickness(2,0,1,4)};
            var box=new Border{CornerRadius=new CornerRadius(7),Background=Brushes.Transparent};
            head.Children.Add(box);
            bool compact=main.ColumnDefinitions[1].Width.Value<228;
            string heading=compact?"应用":"所有应用";
            caption=LabelOf(heading,13.5,true);caption.Margin=new Thickness(7,0,compact?21:30,0);
            head.Children.Add(caption);
            var search=WatchInk(Skin.Mark("\uE721",13,MenuInk));
            search.HorizontalAlignment=HorizontalAlignment.Right;search.Margin=new Thickness(0,0,compact?4:10,0);
            head.Children.Add(search);
            query=new TextBox{FontSize=13,BorderThickness=new Thickness(0),Padding=new Thickness(5,0,25,0),
                Background=Brushes.Transparent,VerticalContentAlignment=VerticalAlignment.Center,
                Foreground=darkInk,CaretBrush=Brushes.Transparent,ToolTip="键入以查找应用"};
            System.Windows.Automation.AutomationProperties.SetName(query,"查找应用");
            head.Children.Add(query);
            AddAlphabetButton(head,search);
            head.MouseEnter+=delegate{
                if(query.Text.Length==0){box.Background=BrushOf(HoverTint);caption.Text=compact?"查找":"查找应用";caption.Opacity=.89;}
            };
            head.MouseLeave+=delegate{
                caption.Text=heading;caption.Opacity=1;
                if(query.Text.Length==0)box.Background=Brushes.Transparent;
            };
            query.TextChanged+=delegate{
                bool filtered=query.Text.Length!=0;
                caption.Visibility=filtered?Visibility.Collapsed:Visibility.Visible;
                box.Background=filtered?BrushOf("#DDFFFFFF"):Brushes.Transparent;
                query.CaretBrush=filtered?darkInk:Brushes.Transparent;
                search.Visibility=filtered?Visibility.Collapsed:Visibility.Visible;
                QueueInk();
                ShowRows();
            };
            var toolbar=new DockPanel();
            var modes=ViewButtons();
            DockPanel.SetDock(modes,System.Windows.Controls.Dock.Right);
            toolbar.Children.Add(modes);toolbar.Children.Add(head);
            DockPanel.SetDock(toolbar,System.Windows.Controls.Dock.Top);apps.Children.Add(toolbar);
            list=new AppList(this){BorderThickness=new Thickness(0),Padding=new Thickness(0),Background=Brushes.Transparent,
                Focusable=false,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Hidden);
            ScrollViewer.SetCanContentScroll(list,true);
            VirtualizingPanel.SetIsVirtualizing(list,true);
            VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);
            VirtualizingPanel.SetCacheLength(list,new VirtualizationCacheLength(.25));
            list.PreviewMouseWheel+=delegate{Highlight(-1);};
            appViewport=new Grid();appViewport.Children.Add(list);apps.Children.Add(appViewport);
            ShowRows();
            var favorites=BuildFavorites();Grid.SetColumn(favorites,2);main.Children.Add(favorites);
            if(IsVisible&&!preview&&!Shell.StudioTesting)query.Focus();
        }catch(Exception e){Shell.Log("Start panel: "+e);}
    }
    static readonly int[] initials={-20319,-20284,-19776,-19219,-18711,-18527,-18240,-17923,-17418,-16475,-16213,-15641,-15166,-14923,-14915,-14631,-14150,-14091,-13319,-12839,-12557,-11848,-11056};
    static readonly Encoding chinese=Encoding.GetEncoding(936);
    static string Initial(char c){
        c=char.ToUpperInvariant(c);
        if(c>='A'&&c<='Z')return c.ToString();
        if(c>='\u4e00'&&c<='\u9fff'){
            var bytes=chinese.GetBytes(new[]{c});
            if(bytes.Length==2){
                int code=bytes[0]*256+bytes[1]-65536;
                if(code<=-10247)for(int i=initials.Length-1;i>=0;i--)
                    if(code>=initials[i])return "ABCDEFGHJKLMNOPQRSTWXYZ"[i].ToString();
            }
        }
        return "#";
    }
    // Store program identities and line breaks, not a fully built control
    // tree per application. The virtualizing panel realizes only its viewport.
    sealed class AppCell {
        internal StartProgram Program;
        internal AppLine Line;
        internal Border Element;
    }
    sealed class AppLine {
        internal string Title;
        internal readonly List<AppCell> Apps=new List<AppCell>();
    }
    sealed class AppList:ListBox {
        readonly SunnyStart menu;
        internal AppList(SunnyStart owner){menu=owner;}
        protected override DependencyObject GetContainerForItemOverride(){
            return new ListBoxItem{Focusable=false,Padding=new Thickness(0),Template=LineTemplate,
                HorizontalContentAlignment=HorizontalAlignment.Stretch,BorderThickness=new Thickness(0)};
        }
        protected override void PrepareContainerForItemOverride(DependencyObject element,object item){
            base.PrepareContainerForItemOverride(element,item);
            var host=(ListBoxItem)element;var line=(AppLine)item;
            if(line.Title!=null){
                host.Content=menu.SectionHeading(line);
            }else{
                var row=new UniformGrid{Columns=menu.appColumns,Rows=1};
                foreach(var app in line.Apps){
                    var cell=app.Element=menu.BuildCell(app.Program);
                    if(menu.SelectedApp==app)cell.Background=menu.SelectedTint;
                    row.Children.Add(cell);
                }
                host.Content=row;
            }
        }
        protected override void ClearContainerForItemOverride(DependencyObject element,object item){
            foreach(var app in ((AppLine)item).Apps)app.Element=null;
            base.ClearContainerForItemOverride(element,item);
        }
    }
    AppCell SelectedApp { get{return selection<0||selection>=visibleRows.Count?null:visibleRows[selection];} }
    List<AppLine> lines;
    AppLine currentLine;
    void Section(string title){
        currentLine=null;lines.Add(new AppLine{Title=title});
    }
    void Row(StartProgram p){
        if(currentLine==null||currentLine.Apps.Count>=appColumns)lines.Add(currentLine=new AppLine());
        var cell=new AppCell{Line=currentLine,Program=p};
        visibleRows.Add(cell);currentLine.Apps.Add(cell);
    }
    static IEnumerable<StartProgram> ByInitial(IEnumerable<StartProgram> apps){
        return apps.OrderBy(x=>{var c=Initial(x.Name[0]);return c=="#"?"ZZ":c;},StringComparer.Ordinal)
            .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase);
    }
    void RecentRows(){
        listHistory=historyVersion;
        var recent=history.Select(id=>programs.FirstOrDefault(x=>string.Equals(x.Id,id,StringComparison.OrdinalIgnoreCase)))
            .Where(x=>x!=null).Take(4).ToList();
        if(recent.Count>0){Section("最近使用");foreach(var p in recent)Row(p);}

        // Compute one cutoff for the whole list. The first page becomes
        // stale when an entry appears or a displayed install ages out.
        listBuilt=DateTime.Now;listExpires=DateTime.MaxValue;
        var cutoff=listBuilt.AddDays(-7);
        int shown=0;
        foreach(var p in programs.Where(x=>x.Added>cutoff).OrderByDescending(x=>x.Added)){
            if(p.Added>listBuilt){listExpires=p.Added;continue;}
            if(shown==0)Section("最近安装");
            Row(p);
            var expires=p.Added.AddDays(7);
            if(expires<listExpires)listExpires=expires;
            if(++shown==3)break;
        }
    }
    void ShowRows(){
        CloseAlphabet();
        letterTargets.Clear();
        selection=-1;currentLine=null;lines=new List<AppLine>();visibleRows.Clear();
        int width=(int)(main.ColumnDefinitions[1].Width.Value-8);
        int pitch=view.ShowNames?Math.Max(74,view.GridPx+18):view.GridPx+14;
        appColumns=view.Grid?Math.Max(1,width/pitch):1;
        string key=query.Text.Trim();
        if(programs.Count==0)Section("未能读取应用，重新打开可重试");
        else if(key.Length>0){
            foreach(var p in programs.Where(x=>x.Name.IndexOf(key,StringComparison.CurrentCultureIgnoreCase)>=0)
                  .OrderByDescending(x=>x.Name.StartsWith(key,StringComparison.CurrentCultureIgnoreCase)))Row(p);
            if(visibleRows.Count==0)Section("没有匹配的应用");
        }else{
            if(!view.Grid)RecentRows();
            foreach(var group in programs.GroupBy(x=>Initial(x.Name[0])).OrderBy(x=>x.Key=="#"?"ZZ":x.Key,StringComparer.Ordinal)){
                int first=visibleRows.Count;
                Section(group.Key);
                var heading=lines[lines.Count-1];
                foreach(var p in group.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase))Row(p);
                letterTargets[group.Key]=new LetterTarget{Line=heading,Index=first};
            }
        }
        UpdateAlphabetButton();
        list.ItemsSource=lines;
        if(list.IsLoaded&&lines.Count>0)list.ScrollIntoView(lines[0]);
    }
    Border BuildCell(StartProgram p){
        int size=view.Grid?view.GridPx:view.ListPx;
        var icon=new Border{Width=size+6,Height=size+6,ClipToBounds=true,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center};
        var cell=new Border{CornerRadius=new CornerRadius(7),Background=Brushes.Transparent,Tag=p,
            Height=view.Grid?(view.ShowNames?double.NaN:size+14):size+13,ClipToBounds=true,Cursor=Cursors.Hand,ToolTip=p.Name};
        ToolTipService.SetInitialShowDelay(cell,650);
        ToolTipService.SetBetweenShowDelay(cell,0);
        System.Windows.Automation.AutomationProperties.SetName(cell,p.Name);
        if(view.Grid&&view.ShowNames){
            var content=new Grid{Margin=new Thickness(2,5,2,5),VerticalAlignment=VerticalAlignment.Top};
            content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(size+6)});
            content.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var title=LabelOf(p.Name,12,false);
            title.TextAlignment=TextAlignment.Center;title.TextWrapping=TextWrapping.Wrap;
            title.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            title.LineHeight=16;title.MaxHeight=32;
            title.Margin=new Thickness(2,2,2,0);title.IsHitTestVisible=false;
            Grid.SetRow(title,1);content.Children.Add(icon);content.Children.Add(title);
            cell.Child=content;
        }else if(view.Grid)cell.Child=icon;
        else{
            var row=new DockPanel();
            icon.Margin=new Thickness(4,0,7,0);row.Children.Add(icon);
            var name=LabelOf(p.Name,13,false);name.Margin=new Thickness(0,0,5,0);
            row.Children.Add(name);cell.Child=row;
        }
        try{icon.Child=p.Icon(size);}catch{}
        cell.MouseEnter+=delegate{cell.Background=BrushOf(HoverTint);};
        cell.MouseLeave+=delegate{cell.Background=SelectedApp!=null&&SelectedApp.Element==cell?
            SelectedTint:Brushes.Transparent;};
        cell.MouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            var menu=new ContextMenu();
            var open=new MenuItem{Header="打开"};open.Click+=delegate{Launch(p);};menu.Items.Add(open);
            var pin=new MenuItem{Header="添加到常用"};pin.Click+=delegate{Pin(p);};menu.Items.Add(pin);
            menu.Items.Add(DockPinItem(p));
            menu.PlacementTarget=cell;menu.IsOpen=true;e.Handled=true;
        };
        BeginProgramDrag(cell,p,delegate{Launch(p);});
        return cell;
    }
    void BeginProgramDrag(FrameworkElement element,StartProgram p,Action click){
        Point origin=new Point();bool held=false;
        element.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            origin=e.GetPosition(element);held=element.CaptureMouse();e.Handled=true;
        };
        element.LostMouseCapture+=delegate{held=false;};
        element.PreviewMouseLeftButtonUp+=delegate(object s,MouseButtonEventArgs e){
            if(!held)return;held=false;
            element.ReleaseMouseCapture();e.Handled=true;
            if(element.IsMouseOver)click();
        };
        element.MouseMove+=delegate(object s,MouseEventArgs e){
            if(!held||e.LeftButton!=MouseButtonState.Pressed)return;
            var d=e.GetPosition(element)-origin;
            if(Math.Abs(d.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(d.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            held=false;element.ReleaseMouseCapture();draggingApp=true;
            try{
                DragSource=p;
                DragDrop.DoDragDrop(element,new DataObject(ProgramFormat,p.Id),DragDropEffects.Copy|DragDropEffects.Move);
            }catch(Exception ex){Shell.Log("Start drag: "+ex.Message);}
            finally{DragSource=null;draggingApp=false;ClearFavoriteMarker();}
        };
    }
    static void RememberLaunch(string id){
        if(history.Count>0&&String.Equals(history[0],id,StringComparison.OrdinalIgnoreCase))return;
        history.RemoveAll(x=>String.Equals(x,id,StringComparison.OrdinalIgnoreCase));
        history.Insert(0,id);
        if(history.Count>8)history.RemoveAt(8);
        historyVersion++;
    }
    void Launch(StartProgram p){
        RememberLaunch(p.Id);
        DismissMenu();
        try{p.Launch();}
        catch(Exception e){MessageBox.Show("无法打开 "+p.Name+"\n"+e.Message,"SunnyDock");}
    }
    void OnMenuKey(object sender,KeyEventArgs e){
        if(Keyboard.FocusedElement is TextBox&&Keyboard.FocusedElement!=query)return;
        if(alphabet!=null){AlphabetKey(e);return;}
        var button=Keyboard.FocusedElement as Border;
        if(e.Key==Key.Enter&&button!=null&&(button==alphabetButton||button.Tag is LetterTarget))return;
        if(e.Key==Key.Escape){
            e.Handled=true;if(CancelFavoriteDrag())return;
            if(query!=null&&query.Text.Length!=0){query.Clear();return;}
            DismissMenu();return;
        }
        if(list==null||visibleRows.Count==0)return;
        bool horizontal=view.Grid&&(e.Key==Key.Left||e.Key==Key.Right)&&query.Text.Length==0;
        if(e.Key==Key.Down||e.Key==Key.Up||horizontal){
            int step=horizontal?(e.Key==Key.Right?1:-1):(e.Key==Key.Down?appColumns:-appColumns);
            Highlight(selection<0?0:Math.Max(0,Math.Min(visibleRows.Count-1,selection+step)));
            e.Handled=true;
        }else if(e.Key==Key.Enter&&(selection>=0||query.Text.Length>0)){
            Launch(visibleRows[Math.Max(0,selection)].Program);e.Handled=true;
        }
    }
}
