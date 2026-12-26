using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

internal partial class SunnyStart : Window {
    static SunnyStart active;
    static List<StartProgram> cache;
    static DateTime scanned;
    static bool loading;
    static readonly List<string> history=new List<string>();
    List<StartProgram> programs=new List<StartProgram>();
    Grid main;
    ListBox list;
    TextBox query;
    TextBlock caption;
    bool draggingApp,closing;
    int selection=-1;
    readonly List<Border> visibleRows=new List<Border>();

    public static void Preload(){
        if(loading||(cache!=null&&DateTime.UtcNow-scanned<TimeSpan.FromMinutes(1)))return;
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
                    cache=found;scanned=DateTime.UtcNow;
                    Shell.Log("Start programs="+found.Count);
                }
                if(active!=null&&active.IsVisible&&active.programs.Count==0)
                    active.Fill(cache??new List<StartProgram>());
            }));
        });
        t.IsBackground=true;t.SetApartmentState(ApartmentState.STA);t.Start();
    }
    public static void Toggle(Dock owner,double dockTop){
        if(active!=null){active.DismissMenu();return;}
        try{
            Preload();
            var dpi=PresentationSource.FromVisual(owner).CompositionTarget.TransformToDevice;
            var b=owner.screen.Bounds;
            double bottom=dockTop/dpi.M22-8;
            double w=Math.Min(1124,b.Width/dpi.M11-24);
            double h=Math.Min(722,bottom-b.Top/dpi.M22-12);
            var menu=new SunnyStart(owner,w,Math.Max(190,h));
            active=menu;
            menu.Left=b.Left/dpi.M11+(b.Width/dpi.M11-w)*.5;
            menu.Top=Math.Max(b.Top/dpi.M22+5,bottom-menu.Height);
            menu.ApplyStartGlass();
            menu.Show();menu.Activate();
            if(menu.query!=null)menu.query.Focus();
        }catch(Exception e){
            Shell.Log("Start open: "+e);if(active!=null)active.DismissMenu();
        }
    }

    static SolidColorBrush BrushOf(string color){
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));b.Freeze();return b;
    }
    TextBlock LabelOf(string text,double size,bool bold){
        return WatchInk(new TextBlock{Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            Foreground=lightText?Brushes.White:darkInk,Effect=glassMenu?onLight:null,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis});
    }
    internal SunnyStart(Dock owner,double width,double height){
        Title="SunnyDock · 开始";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=false;Topmost=true;Width=width;Height=height;
        Background=Brushes.Transparent;
        if(owner!=null)Owner=owner;
        FontFamily=new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI");
        UseLayoutRounding=true;SnapsToDevicePixels=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        main=new Grid{Background=Brushes.Transparent};
        main.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(46)});
        main.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(Math.Min(260,Math.Max(172,width*.233)))});
        main.ColumnDefinitions.Add(new ColumnDefinition());
        view=ReadView();
        PreviewKeyDown+=OnMenuKey;
        Deactivated+=delegate{
           Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
               if(IsVisible&&!IsActive&&!draggingApp&&favoriteHeld==null)DismissMenu();
           }));
        };
        Closed+=delegate{SaveView();if(active==this)active=null;};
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
        if(SystemParameters.ClientAreaAnimation){
            var rise=new TranslateTransform(0,7);main.RenderTransform=rise;
            Loaded+=delegate{rise.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(7,0,TimeSpan.FromMilliseconds(135)){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}});};
        }
    }
    void DismissMenu(){
        if(closing)return;closing=true;CancelFavoriteDrag();Close();
    }
    internal void Fill(List<StartProgram> items){
        try{
            while(main.Children.Count>2)main.Children.RemoveAt(2);
            programs=items;
            var apps=new DockPanel{Margin=new Thickness(0,9,7,9),Background=Brushes.Transparent};
            apps.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e){
                if((Keyboard.Modifiers&ModifierKeys.Control)==0)return;
                e.Handled=true;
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
            list=new ListBox{BorderThickness=new Thickness(0),Padding=new Thickness(0),Background=Brushes.Transparent,
                Focusable=false,HorizontalContentAlignment=HorizontalAlignment.Stretch};
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Hidden);
            ScrollViewer.SetCanContentScroll(list,true);
            VirtualizingPanel.SetIsVirtualizing(list,true);
            VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);
            list.PreviewMouseWheel+=delegate{Highlight(-1);};
            apps.Children.Add(list);
            ShowRows();
            var favorites=BuildFavorites();Grid.SetColumn(favorites,2);main.Children.Add(favorites);
            if(IsVisible)query.Focus();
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
    void Section(string title){
        var heading=LabelOf(title,12.6,true);
        heading.Margin=new Thickness(9,2,0,0);
        list.Items.Add(new ListBoxItem{Content=heading,Height=31,IsHitTestVisible=false,Focusable=false,
            BorderThickness=new Thickness(0),Padding=new Thickness(0)});
    }
    void ShowRows(){
        selection=-1;currentLine=null;
        list.Items.Clear();visibleRows.Clear();
        int width=(int)(main.ColumnDefinitions[1].Width.Value-8);
        int pitch=view.ShowNames?Math.Max(74,view.GridPx+18):view.GridPx+14;
        appColumns=view.Grid?Math.Max(1,width/pitch):1;
        string key=query.Text.Trim();
        if(programs.Count==0){Section("未能读取应用，重新打开可重试");return;}
        if(key.Length>0){
            foreach(var p in programs.Where(x=>x.Name.IndexOf(key,StringComparison.CurrentCultureIgnoreCase)>=0)
                  .OrderByDescending(x=>x.Name.StartsWith(key,StringComparison.CurrentCultureIgnoreCase)))Row(p);
            if(visibleRows.Count==0)Section("没有匹配的应用");
        }else if(view.Grid){
            foreach(var p in programs.OrderBy(x=>Initial(x.Name[0])=="#"?"ZZ":Initial(x.Name[0]),StringComparer.Ordinal)
                    .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase))Row(p);
        }else{
            var recent=history.Select(id=>programs.FirstOrDefault(x=>string.Equals(x.Id,id,StringComparison.OrdinalIgnoreCase)))
                .Where(x=>x!=null).Take(4).ToList();
            if(recent.Count>0){Section("最近使用");foreach(var p in recent)Row(p);}
            var added=programs.Where(x=>x.Added>DateTime.Now.AddDays(-7)&&x.Added<=DateTime.Now)
                .OrderByDescending(x=>x.Added).Take(3).ToList();
            if(added.Count>0){Section("最近安装");foreach(var p in added)Row(p);}
            foreach(var group in programs.GroupBy(x=>Initial(x.Name[0])).OrderBy(x=>x.Key=="#"?"ZZ":x.Key,StringComparer.Ordinal)){
                Section(group.Key);
                foreach(var p in group.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase))Row(p);
            }
        }
        if(list.Items.Count>0)list.ScrollIntoView(list.Items[0]);
    }
    void Row(StartProgram p){
        int size=view.Grid?view.GridPx:view.ListPx;
        var icon=new Border{Width=size+6,Height=size+6,ClipToBounds=true,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center};
        var cell=new Border{CornerRadius=new CornerRadius(7),Background=Brushes.Transparent,Tag=p,
            Height=view.Grid?(view.ShowNames?double.NaN:size+14):size+13,ClipToBounds=true,Cursor=Cursors.Hand,ToolTip=p.Name};
        ToolTipService.SetInitialShowDelay(cell,290);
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
        cell.Loaded+=delegate{if(icon.Child==null)try{icon.Child=p.Icon(size);}catch{}};
        cell.MouseEnter+=delegate{cell.Background=BrushOf(HoverTint);};
        cell.MouseLeave+=delegate{cell.Background=selection>=0&&selection<visibleRows.Count&&visibleRows[selection]==cell?
            SelectedTint:Brushes.Transparent;};
        cell.MouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            var menu=new ContextMenu();
            var open=new MenuItem{Header="打开"};open.Click+=delegate{Launch(p);};menu.Items.Add(open);
            var pin=new MenuItem{Header="添加到常用"};pin.Click+=delegate{Pin(p);};menu.Items.Add(pin);
            menu.PlacementTarget=cell;menu.IsOpen=true;e.Handled=true;
        };
        BeginProgramDrag(cell,p,delegate{Launch(p);});
        if(currentLine==null||currentLine.Children.Count>=appColumns){
            currentLine=new UniformGrid{Columns=appColumns,Rows=1};
            var host=new ListBoxItem{Content=currentLine,Focusable=false,Padding=new Thickness(0),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,BorderThickness=new Thickness(0)};
            currentLine.Tag=host;host.Template=LineTemplate;list.Items.Add(host);
        }
        currentLine.Children.Add(cell);visibleRows.Add(cell);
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
                DragDrop.DoDragDrop(element,new DataObject("SunnyDock.StartProgram",p.Id),DragDropEffects.Copy|DragDropEffects.Move);
            }catch(Exception ex){Shell.Log("Start drag: "+ex.Message);}
            finally{draggingApp=false;ClearFavoriteMarker();}
        };
    }
    void Launch(StartProgram p){
        history.Remove(p.Id);history.Insert(0,p.Id);
        if(history.Count>8)history.RemoveAt(8);
        DismissMenu();
        try{p.Launch();}
        catch(Exception e){MessageBox.Show("无法打开 "+p.Name+"\n"+e.Message,"SunnyDock");}
    }
    void OnMenuKey(object sender,KeyEventArgs e){
        if(Keyboard.FocusedElement is TextBox&&Keyboard.FocusedElement!=query)return;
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
            Launch((StartProgram)visibleRows[Math.Max(0,selection)].Tag);e.Handled=true;
        }
    }
}
