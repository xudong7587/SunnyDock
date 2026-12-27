using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

public partial class Dock {
    Border dropMarker;
    void BindDrops(){
        AllowDrop=true;
        DragEnter+=DockDragOver;
        DragOver+=DockDragOver;
        DragLeave+=delegate{ClearDropMarker();};
        Drop+=DockDrop;
    }
    // Coordinates are local to the scaled canvas. Keep applications before
    // the separator and tray controls after it, even near the opposite end.
    int DropIndex(double x,bool tray,bool preview){
        int index=0;
        double edge=(Width/k-baseW)*.5+(tray?baseW-pad:pad+pitch);
        foreach(var t in tiles){
            if(tray?t.right==null:t.app==null)continue;
            edge=Canvas.GetLeft(t.slot)+t.slot.RenderTransform.Value.OffsetX;
            if(x<edge+t.pitch*.5)break;
            edge+=t.pitch;
            index++;
        }
        if(preview){
            if(dropMarker==null){
                dropMarker=new Border{Width=3,CornerRadius=new CornerRadius(1.5),
                    IsHitTestVisible=false,Background=Ink("#368BFF"),BorderBrush=Brushes.White,
                    BorderThickness=new Thickness(.55)};
                Canvas.SetZIndex(dropMarker,40);
            }
            if(dropMarker.Parent==null)canvas.Children.Add(dropMarker);
            dropMarker.Height=IconSize*.8;
            Canvas.SetTop(dropMarker,windowH-gap-(boardH+dropMarker.Height)*.5);
            Canvas.SetLeft(dropMarker,edge-dropMarker.Width*.5);
        }
        return index;
    }
    void ClearDropMarker(){
        if(dropMarker!=null&&dropMarker.Parent==canvas)canvas.Children.Remove(dropMarker);
    }
    void DockDragOver(object sender,DragEventArgs e){
        e.Handled=true;
        bool tray=TrayPin.CanDrop(e.Data);
        if((tray||SunnyStart.ProgramFromDrag(e.Data)!=null)&&(e.AllowedEffects&DragDropEffects.Copy)!=0){
            DropIndex(e.GetPosition(canvas).X,tray,true);
            e.Effects=DragDropEffects.Copy;return;
        }
        ClearDropMarker();
        e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Link:DragDropEffects.None;
    }
    void DockDrop(object sender,DragEventArgs e){
        ClearDropMarker();
        e.Handled=true;e.Effects=DragDropEffects.None;
        if((e.AllowedEffects&DragDropEffects.Copy)!=0&&AcceptDrop(e.Data,e.GetPosition(canvas).X)){
            e.Effects=DragDropEffects.Copy;
            return;
        }
        if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
        var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
        if(paths==null)return;
        foreach(var p in paths.Take(16))DockApps.PinFile(p);
        e.Effects=DragDropEffects.Link;Shell.Refresh();
    }
    bool AcceptDrop(IDataObject data,double x){
        if(TrayPin.CanDrop(data))return TrayPin.Drop(data,DropIndex(x,true,false));
        var program=SunnyStart.ProgramFromDrag(data);
        if(program==null||!DockApps.SetProgramPin(program,true,DropIndex(x,false,false)))return false;
        SunnyStart.DragSource=null;
        SunnyStart.CloseAfterDockDrop();
        return true;
    }
    // Favorites have their own captured-mouse reorder gesture; reuse the
    // same insertion math without turning that gesture into a second OLE drag.
    internal static Dock FavoriteDropTarget(Point screenPoint,out int index){
        index=-1;
        Dock target=null;
        foreach(var dock in Shell.views){
            if(!dock.IsVisible||PresentationSource.FromVisual(dock)==null)continue;
            var p=dock.canvas.PointFromScreen(screenPoint);
            double left=(dock.Width/dock.k-dock.baseW)*.5;
            if(p.X>=left&&p.X<=left+dock.baseW&&p.Y>=windowH-dock.gap-boardH&&p.Y<=windowH){
                target=dock;
                index=dock.DropIndex(p.X,false,true);
            }else dock.ClearDropMarker();
        }
        return target;
    }
    internal static void FinishFavoriteDrop(){
        foreach(var dock in Shell.views)dock.ClearDropMarker();
    }
}
