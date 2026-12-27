using System;
using System.Linq;
using System.Windows;
using Rectangle=System.Drawing.Rectangle;

public partial class Dock {
    internal static void VerifyMinimizeFrames(){
        var work=new Rectangle(-2560,64,2560,1320);
        var normal=new Rectangle(-1900,220,870,620);
        var footprint=MinimizeMotion.RestoreFootprint(normal,work);
        DockChecks.Check(footprint.Contains(normal)&&work.Contains(footprint)&&footprint.Bottom==work.Bottom&&
            footprint.Left==work.Left&&footprint.Right==work.Right&&footprint.Top>work.Top&&
            MinimizeMotion.RestoreFootprint(work,work)==work&&
            MinimizeMotion.RestoreFootprint(new Rectangle(-320,30,800,450),work)==work&&
            MinimizeMotion.RestoreFootprint(new Rectangle(300,30,400,500),work).IsEmpty,
            "cover the native taskbar path on the target monitor only");
        DockChecks.Check(MinimizeMotion.SourceBounds(normal,work,new System.Drawing.Size(2576,1336))==work&&
            MinimizeMotion.SourceBounds(normal,work,normal.Size)==normal&&
            MinimizeMotion.SourceBounds(new Rectangle(normal.X,normal.Y,normal.Width,normal.Height+10),work,normal.Size)==normal&&
            MinimizeMotion.SourceBounds(normal,work,new System.Drawing.Size(1280,1320))==normal,
            "maximized origin uses the DWM surface and workspace, normal and snapped windows stay local");
        var icon=new Rectangle(-1520,844,80,80);
        foreach(var source in new[]{new Rectangle(-2200,-120,1920,960),
                new Rectangle(-1960,35,395,761),new Rectangle(-1479,120,501,501)}){
            DockChecks.Check(MinimizeFrame(source,icon,-1)==source&&MinimizeFrame(source,icon,0)==source,
                "minimize starts at the full window");
            var previous=source;
            for(int i=1;i<=120;i++){
                var frame=MinimizeFrame(source,icon,i/120.0);
                DockChecks.Check(frame.Width>0&&frame.Height>0&&frame.Width<=previous.Width&&frame.Top>=previous.Top-1&&
                    Math.Abs(frame.Height-previous.Height)<source.Height*.05,
                    "sides close continuously, top follows without jumping");
                previous=frame;
            }
            var mid=MinimizeFrame(source,icon,.5);
            double initialY=source.Y+source.Height*.5;
            DockChecks.Check(mid.Width<source.Width*.5&&mid.Y+mid.Height*.5<(initialY+884)*.5&&
                MinimizeFrame(source,icon,.1).Top==source.Top,
                "shrink leads the descent");
            DockChecks.Check(previous==MinimizeFrame(source,icon,2)&&Math.Max(previous.Width,previous.Height)==34&&
                Math.Abs(previous.X+previous.Width*.5+1480)<=.5&&Math.Abs(previous.Y+previous.Height*.5-884)<=.5,
                "minimize lands inside the icon on a negative-origin monitor");
        }
        DockChecks.Check(MinimizeFrame(Rectangle.Empty,icon,1).IsEmpty&&MinimizeFrame(icon,Rectangle.Empty,.2).IsEmpty,
            "invalid minimize geometry");
        Console.WriteLine("PASS minimize frames, lower edge lead, delayed descent and final icon centre");
    }

    internal void VerifyMinimizeTarget(){
        if(!Shell.StudioTesting||Shell.views.Count!=0||Opacity!=0)throw new InvalidOperationException();
        var tile=tiles.First(t=>t.app!=null);
        var one=new IntPtr(1001);var two=new IntPtr(1002);
        tile.app.Windows.Add(one);tile.app.Windows.Add(two);
        try{
            Rectangle first,group,hover;
            DockChecks.Check(MinimizeTarget(one,out first)&&first.Width>0&&
                MinimizeTarget(two,out group)&&group==first,"all windows of a group share one target");
            DockChecks.Check(!MinimizeTarget(IntPtr.Zero,out group)&&!MinimizeTarget(new IntPtr(1003),out group)&&group.IsEmpty,
                "unknown windows have no target");
            for(int i=0;i<32;i++)LayoutZoom(tile.start+tile.pitch/2,true,1d/120);
            UpdateLayout();
            var centre=tile.icon.PointToScreen(new Point(tile.icon.ActualWidth*.5,tile.icon.ActualHeight*.5));
            DockChecks.Check(MinimizeTarget(two,out hover)&&hover.Width>first.Width&&
                Math.Abs(hover.X+hover.Width*.5-centre.X)<=1&&Math.Abs(hover.Y+hover.Height*.5-centre.Y)<=1,
                "minimize tracks the lifted, scaled icon rather than the slot");
            dragging=true;
            DockChecks.Check(!MinimizeTarget(one,out group),"do not target a dragged tile");
            dragging=false;
            tile.icon.Visibility=Visibility.Hidden;
            DockChecks.Check(!MinimizeTarget(one,out group),"hidden icon");
            tile.icon.Visibility=Visibility.Visible;
            tile.icon.InvalidateMeasure();
            DockChecks.Check(!MinimizeTarget(one,out group),"wait for valid icon bounds");
            Console.WriteLine("PASS minimize target, grouped windows, hover transforms and unavailable icons");
        }finally{
            dragging=false;tile.icon.Visibility=Visibility.Visible;
            tile.app.Windows.Remove(one);tile.app.Windows.Remove(two);
            for(int i=0;i<90;i++)LayoutZoom(0,false,1d/120);
            UpdateLayout();
        }
    }
}
