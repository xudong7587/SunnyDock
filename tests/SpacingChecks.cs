using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class SunnyStart {
    // Use the already presented, hidden /studioTest menu from CheckOpenCost.
    // No extra window, screen read, input event or settings write.
    internal void CheckFavoriteSpacing(){
        DockChecks.Check(Shell.StudioTesting&&!preview&&presented&&menuGlass.Background is ImageBrush&&
            view.ShowFavoriteNames&&view.Favorites==52&&favoriteAreas.Count==4&&
            favoriteAreas.All(a=>a.Visible.Count==11),"favorite spacing fixture");
        var data=Looks.data;
        int col=data.favoriteColumnGap,row=data.favoriteRowGap,group=data.favoriteGroupGap,heading=data.favoriteHeadingGap;
        var frame=menuGlass.Background;
        var light=brightness;
        var tiles=favoriteAreas.SelectMany(a=>a.Cells.Children.Cast<Border>()).ToArray();
        var icons=tiles.Select(t=>((Grid)t.Child).Children[0]).ToArray();
        Action apply=delegate{
            RefreshFavoriteLayout();UpdateLayout();
            DockChecks.Check(menuGlass.Background==frame&&brightness==light&&scene==null&&
                snapshot==null&&!refreshPending,"spacing retained glass without starting another capture");
            var now=favoriteAreas.SelectMany(a=>a.Cells.Children.Cast<Border>()).ToArray();
            DockChecks.Check(now.SequenceEqual(tiles)&&now.Select(t=>((Grid)t.Child).Children[0]).SequenceEqual(icons),
                "spacing retained all 44 tiles and icons");
            DockChecks.Check(now.All(t=>t.ContextMenu==null),"spacing kept context menus lazy");
        };
        try{
            data.favoriteColumnGap=8;data.favoriteRowGap=16;
            data.favoriteGroupGap=0;data.favoriteHeadingGap=0;
            apply();
            var area=favoriteAreas[0];var cells=area.Cells;
            DockChecks.Check(!favoriteNarrow&&FavoriteColumns==6&&cells.RowDefinitions.Count==2&&
                Grid.GetRow(cells.Children[6])==1,"compact favorites wrap at six");
            double pitch=cells.ColumnDefinitions[0].ActualWidth;
            double height=cells.RowDefinitions[0].ActualHeight;
            DockChecks.Check(Math.Abs(pitch-60)<2&&Math.Abs(height-93)<2,"compact labeled tiles");
            CheckFavoriteInsertion(area,7);

            // Changing spacing must move icons even without a column change.
            data.favoriteColumnGap=12;apply();
            DockChecks.Check(FavoriteColumns==6&&cells.ColumnDefinitions[0].ActualWidth>pitch+2,
                "column gap moves icons continuously");
            data.favoriteColumnGap=56;apply();
            DockChecks.Check(FavoriteColumns==3&&cells.RowDefinitions.Count==4&&
                Grid.GetRow(cells.Children[6])==2&&Grid.GetColumn(cells.Children[6])==0,
                "wide favorites wrap at three");
            data.favoriteRowGap=64;apply();
            DockChecks.Check(Math.Abs(cells.RowDefinitions[0].ActualHeight-height-48)<2,
                "favorite row gap");
            double top=cells.TranslatePoint(new Point(),area.Panel).Y;
            data.favoriteHeadingGap=24;apply();
            DockChecks.Check(Math.Abs(cells.TranslatePoint(new Point(),area.Panel).Y-top-24)<2,
                "heading to first row gap");
            var below=favoriteAreas[2].Cells;
            double separation=below.TranslatePoint(new Point(),cells).Y;
            data.favoriteGroupGap=48;apply();
            DockChecks.Check(Math.Abs(below.TranslatePoint(new Point(),cells).Y-separation-48)<3&&
                area.Panel.Padding.Right+favoriteAreas[1].Panel.Padding.Left==48,"vertical and horizontal group gaps");
            CheckFavoriteInsertion(favoriteAreas[1],4);
            CheckFavoriteInsertion(favoriteAreas[1],10);
            data.ResetFavoriteSpacing();apply();
            DockChecks.Check(data.favoriteColumnGap==11&&data.favoriteRowGap==19&&
                data.favoriteGroupGap==1&&data.favoriteHeadingGap==6&&view.Favorites==52&&view.ShowFavoriteNames,
                "reset spacing without overwriting saved favorite size or labels");
            Console.WriteLine("PASS Favorite spacing, icon and glass reuse, wrapping and drag markers");
        }finally{
            ClearFavoriteMarker();
            data.favoriteColumnGap=col;data.favoriteRowGap=row;
            data.favoriteGroupGap=group;data.favoriteHeadingGap=heading;
            RefreshFavoriteLayout();UpdateLayout();
        }
    }

    void CheckFavoriteInsertion(FavoriteArea area,int at){
        var tile=(Border)area.Cells.Children[at];
        var point=tile.TranslatePoint(new Point(tile.ActualWidth*.25,tile.ActualHeight*.5),favoriteRoot);
        int index;
        DockChecks.Check(FavoriteTarget(point,out index,true)==area&&index==at&&favoriteMarker!=null,
            "left half inserts before favorite "+at);
        var edge=tile.TranslatePoint(new Point(-tile.Margin.Left,tile.ActualHeight*.5),favoriteOverlay);
        DockChecks.Check(Math.Abs(Canvas.GetLeft(favoriteMarker)+favoriteMarker.Width*.5-edge.X)<2&&
            Math.Abs(Canvas.GetTop(favoriteMarker)+favoriteMarker.Height*.5-edge.Y)<2,"insertion marker at tile edge");
        point.X+=tile.ActualWidth*.5;
        DockChecks.Check(FavoriteTarget(point,out index,false)==area&&index==at+1&&favoriteMarker==null,
            "right half inserts after favorite "+at);
    }
}
