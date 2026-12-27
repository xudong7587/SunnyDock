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
    DockPanel favoriteSection;
    Grid favoriteRoot, favoriteGrid;
    ScrollViewer favoriteScroll;
    Canvas favoriteOverlay;
    Border favoriteHeld, favoriteMarker;
    FrameworkElement favoriteGhost;
    Point favoriteOrigin;
    bool favoriteNarrow;
    int FavoriteColumns=6;
    // Reserve room for a two-line label independently of the user's spacing.
    int FavoritePitch {get{return view.Favorites+Looks.data.favoriteRowGap+(view.ShowFavoriteNames?25:0);}}
    int FavoriteColumnPitch {
        get{return (view.ShowFavoriteNames?Math.Max(50,view.Favorites):view.Favorites)+Looks.data.favoriteColumnGap;}
    }
    bool SizeFavorites(double width){
        bool narrow=width<566;
        double available=narrow?width-20:(width-Looks.data.favoriteGroupGap)*.5-10;
        int count=Math.Max(1,(int)Math.Floor(available/FavoriteColumnPitch));
        bool changed=count!=FavoriteColumns||narrow!=favoriteNarrow;
        favoriteNarrow=narrow;FavoriteColumns=count;
        return changed;
    }

    static List<FavoriteGroup> LoadFavorites(List<StartProgram> apps){
        if(File.Exists(FavoritesFile)){
            try {
                var saved=new JavaScriptSerializer().Deserialize<List<FavoriteGroup>>(File.ReadAllText(FavoritesFile));
                if(saved!=null&&saved.Count>0&&saved.All(g=>g!=null&&g.Items!=null&&!String.IsNullOrWhiteSpace(g.Name)))return saved;
            }catch(Exception e){Shell.Log("Start favorites: "+e.Message);}
        }
        return OriginalPins(apps);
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
        var id=data.GetData(ProgramFormat) as string;
        if(!String.IsNullOrEmpty(id))return programs.FirstOrDefault(p=>favoriteComparer.Equals(p.Id,id));
        var files=data.GetData(DataFormats.FileDrop) as string[];
        if(files==null||files.Length!=1||String.IsNullOrWhiteSpace(files[0]))return null;
        // External drags may only reference a registered app, never add
        // arbitrary commands or paths to the launch database.
        var path=files[0];
        var match=programs.FirstOrDefault(p=>favoriteComparer.Equals(p.Shortcut,path)||favoriteComparer.Equals(p.Key,path));
        if(match!=null)return match;
        if(!path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return null;
        string name=Path.GetFileNameWithoutExtension(path);
        var matches=programs.Where(p=>favoriteComparer.Equals(p.Name,name)).Take(2).ToList();
        return matches.Count==1?matches[0]:null;
    }
    FrameworkElement BuildFavorites(){
        CancelFavoriteDrag();
        if(favoriteGroups==null&&programs.Count>0)favoriteGroups=LoadFavorites(programs);
        double width=main.ColumnDefinitions[2].ActualWidth;
        SizeFavorites(width>0?width:(ActualWidth-16)/main.LayoutTransform.Value.M11-46-main.ColumnDefinitions[1].Width.Value);
        // The section toolbar stays visible when groups scroll or the app list changes mode.
        favoriteSection=new DockPanel{Background=Brushes.Transparent};
        var header=new DockPanel{Height=32,Margin=new Thickness(14,9,14,0)};
        var names=NameSwitch("应用名称","常用应用名称",view.ShowFavoriteNames,delegate(bool show){
            CancelFavoriteDrag();
            view.ShowFavoriteNames=show;
            ReflowFavorites(0);
        });
        names.Margin=new Thickness(5,0,0,0);
        DockPanel.SetDock(names,System.Windows.Controls.Dock.Right);
        header.Children.Add(names);header.Children.Add(LabelOf("常用",13.5,true));
        DockPanel.SetDock(header,System.Windows.Controls.Dock.Top);
        favoriteSection.Children.Add(header);
        favoriteGrid=new Grid{Background=Brushes.Transparent};
        favoriteScroll=new ScrollViewer{Content=favoriteGrid,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
        favoriteRoot=new Grid{Background=Brushes.Transparent,AllowDrop=true};
        favoriteSection.Children.Add(favoriteRoot);
        favoriteOverlay=new Canvas{IsHitTestVisible=false};
        favoriteRoot.Children.Add(favoriteScroll);favoriteRoot.Children.Add(favoriteOverlay);
        favoriteScroll.ScrollChanged+=delegate(object o,ScrollChangedEventArgs e){
            if(e.ViewportHeightChange!=0)favoriteGrid.MinHeight=Math.Max(0,e.ViewportHeight-1);
        };
        favoriteGrid.SizeChanged+=delegate(object o,SizeChangedEventArgs e){
            if(e.WidthChanged&&e.NewSize.Width>0&&SizeFavorites(e.NewSize.Width))LayoutFavorites();
        };
        favoriteSection.PreviewMouseWheel+=delegate(object o,MouseWheelEventArgs e){
            if((Keyboard.Modifiers&ModifierKeys.Control)==0)return;
            e.Handled=true;
            if(favoriteHeld==null&&!draggingApp&&!(Keyboard.FocusedElement is TextBox&&Keyboard.FocusedElement!=query))
                ZoomFavorites(e.Delta,Math.Max(0,e.GetPosition(favoriteRoot).Y));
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
        return favoriteSection;
    }
    internal void RefreshFavoriteLayout(){
        // A cold preview may still be reading its app list. BuildFavorites
        // will use the latest preferences when it arrives.
        if(closing||favoriteGrid==null||favoriteGrid.ActualWidth<=0)return;
        SizeFavorites(favoriteGrid.ActualWidth);
        LayoutFavorites();
    }
    void LayoutFavorites(){
        int columns=favoriteNarrow?1:2;
        int rows=(favoriteAreas.Count+columns-1)/columns;
        double half=Looks.data.favoriteGroupGap*.5;
        // Only update geometry during slider changes. Keep the icon, label,
        // and input controls in place, including in a live glass preview.
        if(favoriteGrid.ColumnDefinitions.Count!=columns||favoriteGrid.RowDefinitions.Count!=rows){
            favoriteGrid.ColumnDefinitions.Clear();favoriteGrid.RowDefinitions.Clear();
            for(int i=0;i<columns;i++)favoriteGrid.ColumnDefinitions.Add(new ColumnDefinition());
            for(int i=0;i<rows;i++)favoriteGrid.RowDefinitions.Add(new RowDefinition{
                Height=i==rows-1?new GridLength(1,GridUnitType.Star):GridLength.Auto});
        }
        for(int i=0;i<favoriteAreas.Count;i++){
            var a=favoriteAreas[i];
            int col=i%columns,row=i/columns;
            Grid.SetColumn(a.Panel,col);Grid.SetRow(a.Panel,row);
            a.Panel.Padding=new Thickness(col==0?10:half,row==0?3:half+4,
                col==columns-1?10:half,row==rows-1?10:half);
            var cells=a.Cells;
            cells.Margin=new Thickness(0,Looks.data.favoriteHeadingGap,0,0);
            // Cap the occupied width so even a one-pixel change moves the
            // columns, without needing to wrap another icon onto a new row.
            cells.MaxWidth=FavoriteColumnPitch*FavoriteColumns;
            if(cells.ColumnDefinitions.Count!=FavoriteColumns){
                cells.ColumnDefinitions.Clear();cells.RowDefinitions.Clear();
                for(int j=0;j<FavoriteColumns;j++)cells.ColumnDefinitions.Add(new ColumnDefinition());
                for(int j=0;j<a.Visible.Count;j++){
                    if(j%FavoriteColumns==0)cells.RowDefinitions.Add(new RowDefinition());
                    Grid.SetColumn(cells.Children[j],j%FavoriteColumns);
                    Grid.SetRow(cells.Children[j],j/FavoriteColumns);
                }
                if(a.Visible.Count==0)Grid.SetColumnSpan(cells.Children[0],FavoriteColumns);
            }
            foreach(RowDefinition definition in cells.RowDefinitions)definition.Height=new GridLength(FavoritePitch);
        }
        QueueInk();
    }
    void DrawFavorites(){
        favoriteGrid.Children.Clear();favoriteAreas.Clear();
        if(favoriteGroups==null)return;
        var lookup=programs.ToLookup(p=>p.Id,favoriteComparer);
        foreach(var group in favoriteGroups){
            var cells=new Grid();
            var content=new StackPanel{VerticalAlignment=VerticalAlignment.Top};
            var box=new Border{Background=Brushes.Transparent,CornerRadius=new CornerRadius(11),Child=content};
            var area=new FavoriteArea{Group=group,Panel=box,Cells=cells};favoriteAreas.Add(area);
            favoriteGrid.Children.Add(box);content.Children.Add(FavoriteHeading(group));content.Children.Add(cells);
            foreach(string id in group.Items.Distinct(favoriteComparer)){
                var p=lookup[id].FirstOrDefault();if(p==null)continue;
                area.Visible.Add(p);cells.Children.Add(FavoriteTile(p));
            }
            if(area.Visible.Count==0){
                var hint=LabelOf("将应用拖到这里",12,false);hint.Opacity=.8;hint.Margin=new Thickness(5,18,0,22);
                cells.Children.Add(hint);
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
            // Use the arranged offsets, including WPF's rounding on scaled displays.
            var cols=a.Cells.ColumnDefinitions;var rows=a.Cells.RowDefinitions;
            int col=0,row=0;
            while(col<cols.Count&&pos.X>=cols[col].Offset+cols[col].ActualWidth*.5)col++;
            while(row<rows.Count&&pos.Y>=rows[row].Offset+rows[row].ActualHeight)row++;
            index=Math.Min(row*FavoriteColumns+col,a.Visible.Count);
            if(preview){
                a.Panel.Background=BrushOf("#38FFFFFF");
                int r=Math.Min(row,index/FavoriteColumns);
                if(index>0&&index==a.Visible.Count)r=(index-1)/FavoriteColumns;
                int c=index-r*FavoriteColumns;
                double x=c<cols.Count?cols[c].Offset:a.Cells.ActualWidth;
                double y=r<rows.Count?rows[r].Offset:0;
                double height=r<rows.Count?rows[r].ActualHeight:a.Cells.ActualHeight;
                double inset=Math.Min(10,height*.2);
                var origin=a.Cells.TranslatePoint(new Point(x,y+inset),favoriteOverlay);
                favoriteMarker=new Border{Width=3,Height=Math.Max(1,height-2*inset),CornerRadius=new CornerRadius(1.5),Background=BrushOf("#FF2877D8")};
                favoriteOverlay.Children.Add(favoriteMarker);Canvas.SetLeft(favoriteMarker,origin.X-1.5);Canvas.SetTop(favoriteMarker,origin.Y);
            }
            return a;
        }
        return null;
    }
    bool CancelFavoriteDrag(){
        var b=favoriteHeld;if(b==null)return false;
        Dock.FinishFavoriteDrop();
        favoriteHeld=null;favoriteGhost=null;
        favoriteOverlay.Children.Clear();ClearFavoriteMarker();b.Opacity=1;b.Cursor=Cursors.Hand;
        if(b.IsMouseCaptured)b.ReleaseMouseCapture();
        return true;
    }
    Border FavoriteTile(StartProgram p){
        var icon=p.Icon(view.Favorites);
        var tile=new Border{Background=Brushes.Transparent,CornerRadius=new CornerRadius(7),Margin=new Thickness(1.5),
            ToolTip=p.Name,Cursor=Cursors.Hand};
        TextBlock title=null;
        if(view.ShowFavoriteNames){
            var stack=new Grid{Margin=new Thickness(1,0,1,0),VerticalAlignment=VerticalAlignment.Center};
            stack.RowDefinitions.Add(new RowDefinition{Height=new GridLength(view.Favorites+2)});
            stack.RowDefinitions.Add(new RowDefinition{Height=new GridLength(34)});
            title=LabelOf(p.Name,12,false);
            title.TextAlignment=TextAlignment.Center;title.TextWrapping=TextWrapping.Wrap;
            title.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            title.LineHeight=16;title.MaxHeight=32;title.VerticalAlignment=VerticalAlignment.Top;
            title.Margin=new Thickness(2,2,2,0);title.IsHitTestVisible=false;
            Grid.SetRow(title,1);stack.Children.Add(icon);stack.Children.Add(title);
            tile.Child=stack;
        }else tile.Child=icon;
        System.Windows.Automation.AutomationProperties.SetName(tile,p.Name);
        ToolTipService.SetInitialShowDelay(tile,650);
        ToolTipService.SetBetweenShowDelay(tile,0);
        tile.MouseEnter+=delegate{
            tile.Background=BrushOf(title==null?"#BDFFFFFF":title.Foreground==Brushes.White?"#40000000":"#86FFFFFF");
        };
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
            int at;
            bool overDock=Dock.FavoriteDropTarget(favoriteRoot.PointToScreen(pt),out at)!=null;
            tile.Cursor=overDock?Cursors.Hand:InsideFavorites(pt)?Cursors.SizeAll:Cursors.No;
            FavoriteTarget(pt,out at,true);ScrollFavorites(pt);e.Handled=true;
        };
        tile.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            if(favoriteHeld!=tile)return;
            e.Handled=true;var pt=e.GetPosition(favoriteRoot);
            bool dragged=favoriteGhost!=null;
            int at=-1;
            bool overDock=dragged&&Dock.FavoriteDropTarget(favoriteRoot.PointToScreen(pt),out at)!=null;
            CancelFavoriteDrag();
            if(!dragged){if((pt-favoriteOrigin).Length<6)Launch(p);return;}
            if(overDock){
                if(DockApps.SetProgramPin(p,true,at))CloseAfterDockDrop();
                return;
            }
            // A missed drop outside the Start window must not remove a favorite.
            if(!new Rect(RenderSize).Contains(e.GetPosition(this)))return;
            var target=FavoriteTarget(pt,out at,false);
            // Releasing a drag on this section's header cancels it.
            if(target!=null||!new Rect(favoriteSection.RenderSize).Contains(e.GetPosition(favoriteSection)))
                MoveFavorite(p,target,at);
        };
        tile.LostMouseCapture+=delegate{if(favoriteHeld==tile)CancelFavoriteDrag();};
        tile.MouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            var remove=new MenuItem{Header="从常用中移除"};
            remove.Click+=delegate{MoveFavorite(p,null,0);};
            var menu=new ContextMenu{PlacementTarget=tile};
            menu.Items.Add(DockPinItem(p));menu.Items.Add(remove);
            menu.IsOpen=true;e.Handled=true;
        };
        return tile;
    }
}
