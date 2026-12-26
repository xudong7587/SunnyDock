using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

partial class SunnyStart {
    public sealed class FavoriteGroup {
        public string Name;
        public List<string> Items = new List<string>();
    }
    sealed class FavoriteArea {
        public FavoriteGroup Group;
        public Border Panel;
        public Grid Cells;
        public List<StartProgram> Visible = new List<StartProgram>();
    }
    static readonly StringComparer favoriteComparer=StringComparer.OrdinalIgnoreCase;
    static string FavoritesFile { get { return Path.Combine(Shell.Dir,"start-favorites.json"); } }
    List<FavoriteGroup> favoriteGroups;
    readonly List<FavoriteArea> favoriteAreas=new List<FavoriteArea>();
    Grid favoriteRoot, favoriteGrid;
    ScrollViewer favoriteScroll;
    Canvas favoriteOverlay;
    Border favoriteHeld, favoriteMarker;
    FrameworkElement favoriteGhost;
    Point favoriteOrigin;
    bool favoriteNarrow;
    int FavoriteColumns=6;
    int FavoritePitch {get{return view.Favorites+27;}}
    readonly List<StartProgram> extraPrograms=new List<StartProgram>();
    IEnumerable<StartProgram> AllLaunchers {get{return programs.Concat(extraPrograms);}}
    bool SizeFavorites(double width){
        bool narrow=width<566;
        double available=width/(narrow?1:2)-20;
        int count=Math.Max(1,(int)Math.Floor(available/(view.Favorites+24)));
        bool changed=count!=FavoriteColumns||narrow!=favoriteNarrow;
        favoriteNarrow=narrow;FavoriteColumns=count;
        return changed;
    }

    List<FavoriteGroup> LoadFavorites(){
        var defaults=OriginalPins(extraPrograms);
        if(File.Exists(FavoritesFile)){
            try {
                var saved=new JavaScriptSerializer().Deserialize<List<FavoriteGroup>>(File.ReadAllText(FavoritesFile));
                if(saved!=null&&saved.Count>0&&saved.All(g=>g!=null&&g.Items!=null&&!String.IsNullOrWhiteSpace(g.Name)))return saved;
            }catch(Exception e){Shell.Log("Start favorites: "+e.Message);}
        }
        return defaults;
    }
    void CommitFavorites(){
        try{
            var path=FavoritesFile;
            Directory.CreateDirectory(Shell.Dir);
            File.WriteAllText(path+".tmp",new JavaScriptSerializer().Serialize(favoriteGroups));
            if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
        }catch(Exception ex){Shell.Log("Start favorites: "+ex.Message);}
    }
    StartProgram DraggedProgram(IDataObject data){
        var id=data.GetData("SunnyDock.StartProgram") as string;
        if(!String.IsNullOrEmpty(id))return programs.FirstOrDefault(p=>favoriteComparer.Equals(p.Id,id));
        var files=data.GetData(DataFormats.FileDrop) as string[];
        if(files==null||files.Length!=1||String.IsNullOrWhiteSpace(files[0]))return null;
        // External drags may only reference a registered app, never add
        // arbitrary commands or paths to the launch database.
        var path=files[0];
        var match=AllLaunchers.FirstOrDefault(p=>favoriteComparer.Equals(p.Shortcut,path)||favoriteComparer.Equals(p.Key,path));
        if(match!=null)return match;
        if(!path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return null;
        string name=Path.GetFileNameWithoutExtension(path);
        var matches=AllLaunchers.Where(p=>favoriteComparer.Equals(p.Name,name)).Take(2).ToList();
        return matches.Count==1?matches[0]:null;
    }
    FrameworkElement BuildFavorites(){
        CancelFavoriteDrag();
        if(favoriteGroups==null&&programs.Count>0)favoriteGroups=LoadFavorites();
        SizeFavorites(Width-48-main.ColumnDefinitions[1].Width.Value);
        favoriteGrid=new Grid{Background=Brushes.Transparent};
        favoriteScroll=new ScrollViewer{Content=favoriteGrid,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
        favoriteRoot=new Grid{Background=Brushes.Transparent,AllowDrop=true};
        favoriteOverlay=new Canvas{IsHitTestVisible=false};
        favoriteRoot.Children.Add(favoriteScroll);favoriteRoot.Children.Add(favoriteOverlay);
        favoriteScroll.ScrollChanged+=delegate(object o,ScrollChangedEventArgs e){
            if(e.ViewportHeightChange!=0)favoriteGrid.MinHeight=Math.Max(0,e.ViewportHeight-1);
        };
        favoriteGrid.SizeChanged+=delegate(object o,SizeChangedEventArgs e){
            if(e.WidthChanged&&e.NewSize.Width>0&&SizeFavorites(e.NewSize.Width))DrawFavorites();
        };
        favoriteRoot.PreviewMouseWheel+=delegate(object o,MouseWheelEventArgs e){
            if((Keyboard.Modifiers&ModifierKeys.Control)==0)return;
            e.Handled=true;
            if(favoriteHeld==null&&!draggingApp&&!(Keyboard.FocusedElement is TextBox&&Keyboard.FocusedElement!=query))
                ZoomFavorites(e.Delta,e.GetPosition(favoriteRoot).Y);
        };
        favoriteRoot.DragOver+=delegate(object sender,DragEventArgs e){
            var p=DraggedProgram(e.Data);
            if(p==null)return;
            Point pt=e.GetPosition(favoriteRoot);int index;
            var target=FavoriteTarget(pt,out index,true);
            e.Effects=target==null?DragDropEffects.None:DragDropEffects.Copy;e.Handled=true;
            ScrollFavorites(pt);
        };
        favoriteRoot.DragLeave+=delegate{ClearFavoriteMarker();};
        favoriteRoot.Drop+=delegate(object sender,DragEventArgs e){
            var p=DraggedProgram(e.Data);
            if(p==null)return;
            int index;var target=FavoriteTarget(e.GetPosition(favoriteRoot),out index,false);
            ClearFavoriteMarker();
            if(target!=null)MoveFavorite(p,target,index);
            e.Effects=target==null?DragDropEffects.None:DragDropEffects.Copy;e.Handled=true;
        };
        DrawFavorites();
        return favoriteRoot;
    }
    void LayoutFavorites(){
        int columns=favoriteNarrow?1:2;
        favoriteGrid.ColumnDefinitions.Clear();favoriteGrid.RowDefinitions.Clear();
        for(int i=0;i<columns;i++)favoriteGrid.ColumnDefinitions.Add(new ColumnDefinition());
        for(int i=0;i<favoriteAreas.Count;i++){
            if(i%columns==0)favoriteGrid.RowDefinitions.Add(new RowDefinition{
                Height=i+columns>=favoriteAreas.Count?new GridLength(1,GridUnitType.Star):GridLength.Auto});
            var b=favoriteAreas[i].Panel;Grid.SetColumn(b,i%columns);Grid.SetRow(b,i/columns);
        }
    }
    void DrawFavorites(){
        favoriteGrid.Children.Clear();favoriteAreas.Clear();
        if(favoriteGroups==null)return;
        var lookup=AllLaunchers.ToLookup(p=>p.Id,favoriteComparer);
        foreach(var group in favoriteGroups){
            var cells=new Grid{Margin=new Thickness(0,6,0,0)};
            for(int i=0;i<FavoriteColumns;i++)cells.ColumnDefinitions.Add(new ColumnDefinition());
            var content=new StackPanel{VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(10,14,10,10)};
            var box=new Border{Background=Brushes.Transparent,CornerRadius=new CornerRadius(11),Child=content};
            var area=new FavoriteArea{Group=group,Panel=box,Cells=cells};favoriteAreas.Add(area);
            favoriteGrid.Children.Add(box);content.Children.Add(FavoriteHeading(group));content.Children.Add(cells);
            foreach(string id in group.Items.Distinct(favoriteComparer)){
                var p=lookup[id].FirstOrDefault();if(p==null)continue;
                int i=area.Visible.Count;area.Visible.Add(p);
                if(i%FavoriteColumns==0)cells.RowDefinitions.Add(new RowDefinition{Height=new GridLength(FavoritePitch)});
                var tile=FavoriteTile(p);Grid.SetColumn(tile,i%FavoriteColumns);Grid.SetRow(tile,i/FavoriteColumns);cells.Children.Add(tile);
            }
            if(area.Visible.Count==0){
                var hint=LabelOf("将应用拖到这里",12,false);hint.Opacity=.8;hint.Margin=new Thickness(5,18,0,22);
                Grid.SetColumnSpan(hint,FavoriteColumns);cells.Children.Add(hint);
            }
        }
        LayoutFavorites();
    }
    FrameworkElement FavoriteHeading(FavoriteGroup group){
        var host=new Grid{Height=27,Margin=new Thickness(4,0,3,0),Background=Brushes.Transparent};
        var label=LabelOf(group.Name,13.5,false);label.VerticalAlignment=VerticalAlignment.Center;
        label.TextTrimming=TextTrimming.CharacterEllipsis;host.Children.Add(label);
        var edit=new TextBox{Visibility=Visibility.Collapsed,MaxLength=30,FontSize=13.5,VerticalContentAlignment=VerticalAlignment.Center,
            Padding=new Thickness(4,0,4,0),Background=BrushOf("#DDFFFFFF"),BorderBrush=BrushOf("#772973DA")};
        host.Children.Add(edit);label.ToolTip="双击重命名分组";
        Action<bool> finish=delegate(bool save){
            if(edit.Visibility!=Visibility.Visible)return;
            if(save&&!String.IsNullOrWhiteSpace(edit.Text)){
                label.Text=group.Name=edit.Text.Trim();CommitFavorites();
            }
            label.Visibility=Visibility.Visible;edit.Visibility=Visibility.Collapsed;
        };
        host.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){
            if(e.ClickCount!=2||edit.Visibility==Visibility.Visible)return;
            e.Handled=true;label.Visibility=Visibility.Hidden;edit.Text=group.Name;
            edit.Visibility=Visibility.Visible;edit.Focus();edit.SelectAll();
        };
        edit.PreviewKeyDown+=delegate(object o,KeyEventArgs e){
            if(e.Key==Key.Escape||e.Key==Key.Enter){e.Handled=true;finish(e.Key==Key.Enter);}
        };
        edit.LostKeyboardFocus+=delegate{finish(true);};
        return host;
    }
    void Pin(StartProgram p){
        if(favoriteAreas.Count==0)return;
        var target=favoriteAreas.FirstOrDefault(a=>a.Group.Items.Contains(p.Id,favoriteComparer));
        if(target==null){
            MoveFavorite(p,favoriteAreas[0],favoriteAreas[0].Visible.Count);
            target=favoriteAreas[0];
        }
        int at=target.Visible.FindIndex(a=>favoriteComparer.Equals(p.Id,a.Id));
        if(at>=0)((FrameworkElement)target.Cells.Children[at]).BringIntoView();
    }
    void MoveFavorite(StartProgram p,FavoriteArea target,int index){
        string before=null;
        if(target!=null&&index>=0&&index<target.Visible.Count){
            before=target.Visible[index].Id;
            if(favoriteComparer.Equals(before,p.Id))return;
        }
        foreach(var group in favoriteGroups)group.Items.RemoveAll(id=>favoriteComparer.Equals(id,p.Id));
        if(target!=null){
            var items=target.Group.Items;
            int n=before==null?-1:items.FindIndex(id=>favoriteComparer.Equals(id,before));
            items.Insert(n<0?items.Count:n,p.Id);
        }
        CommitFavorites();DrawFavorites();
    }
    bool InsideFavorites(Point pt){return pt.X>=0&&pt.X<favoriteRoot.ActualWidth&&pt.Y>=0&&pt.Y<favoriteRoot.ActualHeight;}
    void ScrollFavorites(Point pt){
        if(!InsideFavorites(pt))return;
        if(pt.Y<20)favoriteScroll.ScrollToVerticalOffset(favoriteScroll.VerticalOffset-12);
        if(pt.Y>favoriteRoot.ActualHeight-20)favoriteScroll.ScrollToVerticalOffset(favoriteScroll.VerticalOffset+12);
    }
    void ClearFavoriteMarker(){
        if(favoriteMarker!=null){favoriteOverlay.Children.Remove(favoriteMarker);favoriteMarker=null;}
        foreach(var a in favoriteAreas)a.Panel.Background=Brushes.Transparent;
    }
    FavoriteArea FavoriteTarget(Point pt,out int index,bool preview){
        ClearFavoriteMarker();index=-1;
        if(!InsideFavorites(pt))return null;
        foreach(var a in favoriteAreas){
            var local=favoriteRoot.TranslatePoint(pt,a.Panel);
            if(local.X<0||local.X>=a.Panel.ActualWidth||local.Y<0||local.Y>=a.Panel.ActualHeight)continue;
            var pos=favoriteRoot.TranslatePoint(pt,a.Cells);
            double pitch=Math.Max(1,a.Cells.ActualWidth/FavoriteColumns);
            int col=Math.Min(FavoriteColumns,Math.Max(0,(int)Math.Floor(pos.X/pitch+.5)));
            int row=Math.Max(0,(int)Math.Floor(pos.Y/FavoritePitch));
            index=Math.Min(row*FavoriteColumns+col,a.Visible.Count);
            if(preview){
                a.Panel.Background=BrushOf("#38FFFFFF");
                int r=Math.Min(row,index/FavoriteColumns);
                if(index>0&&index==a.Visible.Count)r=(index-1)/FavoriteColumns;
                var origin=a.Cells.TranslatePoint(new Point((index-r*FavoriteColumns)*pitch,r*FavoritePitch+10),favoriteOverlay);
                favoriteMarker=new Border{Width=3,Height=FavoritePitch-20,CornerRadius=new CornerRadius(1.5),Background=BrushOf("#FF2877D8")};
                favoriteOverlay.Children.Add(favoriteMarker);Canvas.SetLeft(favoriteMarker,origin.X-1.5);Canvas.SetTop(favoriteMarker,origin.Y);
            }
            return a;
        }
        return null;
    }
    bool CancelFavoriteDrag(){
        var b=favoriteHeld;if(b==null)return false;
        favoriteHeld=null;favoriteGhost=null;
        favoriteOverlay.Children.Clear();ClearFavoriteMarker();b.Opacity=1;b.Cursor=Cursors.Hand;
        if(b.IsMouseCaptured)b.ReleaseMouseCapture();
        return true;
    }
    Border FavoriteTile(StartProgram p){
        var icon=p.Icon(view.Favorites);
        var tile=new Border{Background=Brushes.Transparent,CornerRadius=new CornerRadius(7),Margin=new Thickness(1.5),
            ToolTip=p.Name,Cursor=Cursors.Hand,Child=icon};
        System.Windows.Automation.AutomationProperties.SetName(tile,p.Name);
        ToolTipService.SetInitialShowDelay(tile,420);
        tile.MouseEnter+=delegate{tile.Background=BrushOf("#BDFFFFFF");};
        tile.MouseLeave+=delegate{tile.Background=Brushes.Transparent;};
        tile.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
            if(favoriteHeld!=null||!tile.CaptureMouse())return;
            e.Handled=true;favoriteHeld=tile;favoriteOrigin=e.GetPosition(favoriteRoot);tile.Opacity=.72;
        };
        tile.MouseMove+=delegate(object sender,MouseEventArgs e){
            if(favoriteHeld!=tile)return;
            if(e.LeftButton!=MouseButtonState.Pressed){CancelFavoriteDrag();return;}
            var pt=e.GetPosition(favoriteRoot);
            if(favoriteGhost==null){
                if((pt-favoriteOrigin).Length<5)return;
                favoriteGhost=p.Icon(view.Favorites+3);favoriteOverlay.Children.Add(favoriteGhost);tile.Opacity=.28;
            }
            Canvas.SetLeft(favoriteGhost,pt.X-(view.Favorites+3)*.5);Canvas.SetTop(favoriteGhost,pt.Y-(view.Favorites+3)*.5);
            tile.Cursor=InsideFavorites(pt)?Cursors.SizeAll:Cursors.No;
            int at;FavoriteTarget(pt,out at,true);ScrollFavorites(pt);e.Handled=true;
        };
        tile.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            if(favoriteHeld!=tile)return;
            e.Handled=true;var pt=e.GetPosition(favoriteRoot);
            bool dragged=favoriteGhost!=null;
            CancelFavoriteDrag();
            if(!dragged){if((pt-favoriteOrigin).Length<6)Launch(p);return;}
            int at;var target=FavoriteTarget(pt,out at,false);
            if(target!=null||!InsideFavorites(pt))MoveFavorite(p,target,at);
        };
        tile.LostMouseCapture+=delegate{if(favoriteHeld==tile)CancelFavoriteDrag();};
        var remove=new MenuItem{Header="从常用中移除"};remove.Click+=delegate{MoveFavorite(p,null,0);};
        tile.ContextMenu=new ContextMenu();tile.ContextMenu.Items.Add(remove);
        return tile;
    }
}
