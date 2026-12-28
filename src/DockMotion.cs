using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

public partial class Dock {
    // Absolute slot origins change when the centred dock resizes. Preserve
    // screen-relative centres, including any unfinished previous transition.
    sealed class SlotPose {
        internal Tile tile;
        internal double x,y,scale,opacity;
    }
    sealed class DockMotion {
        internal int started;
        internal readonly Dictionary<string,SlotPose> poses=new Dictionary<string,SlotPose>();
        internal readonly List<Tile> departing=new List<Tile>();
        internal double width;
        internal bool interrupted,removing;
    }
    DockMotion motion;
    static string SlotKey(Tile t){
        return t.app!=null?"app:"+t.app.Key:t.right!=null?"widget:"+t.right:t.click==null?"divider":"start";
    }
    DockMotion CaptureMotion(){
        if(tiles.Count==0||k<=0||!IsVisible||!SystemParameters.ClientAreaAnimation||Shell.Quitting){
            FinishMotion();return null;
        }
        var before=new DockMotion{width=baseW*k*plateLayer.RenderTransform.Value.M11,interrupted=motion!=null};
        foreach(var t in motion==null?(IEnumerable<Tile>)tiles:tiles.Concat(motion.departing)){
            var transform=t.slot.RenderTransform.Value;
            before.poses[SlotKey(t)]=new SlotPose{tile=t,scale=transform.M11*k,opacity=t.slot.Opacity,
                x=(Canvas.GetLeft(t.slot)+t.pitch/2+transform.OffsetX)*k-Width/2,
                y=(Canvas.GetTop(t.slot)+boardH/2+transform.OffsetY-windowH)*k};
        }
        FinishMotion();
        return before;
    }
    const int ExitMilliseconds=600,EnterMilliseconds=320;
    DoubleAnimation ShiftTo(double value,bool incoming=false){
        // The slot and its neighbours must share a curve. A fast reflow
        // would cover the departing icon before it drops below the row.
        bool removing=motion.removing&&!incoming;
        return new DoubleAnimation(value,TimeSpan.FromMilliseconds(removing?ExitMilliseconds:EnterMilliseconds)){
            AccelerationRatio=removing?.63:0,DecelerationRatio=removing?.25:.88
        };
    }
    void MoveSlot(Tile t,double x,double y,double from,double opacity,bool incoming,bool outgoing){
        bool scale=incoming||outgoing||Math.Abs(from-1)>.0001;
        bool slide=Math.Abs(x)>.005,rise=outgoing||Math.Abs(y)>.005;
        if(!scale&&!slide&&!rise&&opacity==1)return;
        var layer=new TransformGroup();
        if(scale){
            var size=new ScaleTransform(from,from);
            layer.Children.Add(size);
            var zoomTo=ShiftTo(outgoing?.12:1,incoming);
            size.BeginAnimation(ScaleTransform.ScaleXProperty,zoomTo);
            size.BeginAnimation(ScaleTransform.ScaleYProperty,zoomTo);
        }
        layer.Children.Add(t.offset);
        if(slide||rise){
            var shift=new TranslateTransform(x,y);
            layer.Children.Add(shift);
            if(slide)shift.BeginAnimation(TranslateTransform.XProperty,ShiftTo(0,incoming));
            if(rise)shift.BeginAnimation(TranslateTransform.YProperty,ShiftTo(outgoing?boardH*.60:0,incoming));
        }
        t.slot.RenderTransformOrigin=new Point(.5,.5);
        t.slot.RenderTransform=layer;
        if(incoming||outgoing||opacity<1){
            t.slot.BeginAnimation(UIElement.OpacityProperty,null);
            t.slot.Opacity=opacity;
            if(outgoing){
                var fade=new DoubleAnimationUsingKeyFrames();
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(opacity,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ExitMilliseconds*.625))));
                fade.KeyFrames.Add(new SplineDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ExitMilliseconds)),
                    new KeySpline(.38,0,.72,1)));
                t.slot.BeginAnimation(UIElement.OpacityProperty,fade);
            }else t.slot.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(1,TimeSpan.FromMilliseconds(145)){DecelerationRatio=.65});
        }
    }
    void BeginMotion(DockMotion before){
        if(before==null)return;
        var keys=new HashSet<string>(tiles.Select(SlotKey));
        if(!before.interrupted&&keys.SetEquals(before.poses.Keys))return;
        before.removing=before.poses.Keys.Any(key=>!keys.Contains(key));
        motion=before;
        motion.started=Environment.TickCount;
        // Keep hover displacement on its own layer. It remains responsive
        // during a reflow, and never overwrites the positional animation.
        foreach(var t in tiles){
            SlotPose old;
            if(before.poses.TryGetValue(SlotKey(t),out old)){
                t.weight=old.tile.weight;t.velocity=old.tile.velocity;
            }
        }
        LayoutZoom(0,false,0);
        double middle=Width/(2*k),centerY=windowH-gap-boardH/2;
        foreach(var t in tiles){
            SlotPose old;
            if(before.poses.TryGetValue(SlotKey(t),out old)){
                double dx=middle+old.x/k-(Canvas.GetLeft(t.slot)+t.pitch/2+t.offset.X);
                MoveSlot(t,dx,windowH+old.y/k-centerY,old.scale/k,old.opacity,false,false);
            }else MoveSlot(t,0,boardH*.48,.32,.12,true,false);
        }
        foreach(var pair in before.poses){
            if(keys.Contains(pair.Key))continue;
            var old=pair.Value;
            var t=old.tile;
            t.slot.IsHitTestVisible=false;t.slot.ToolTip=null;
            t.offset=new TranslateTransform();
            Canvas.SetLeft(t.slot,middle+old.x/k-t.pitch/2);
            Canvas.SetTop(t.slot,centerY-boardH/2);
            Canvas.SetZIndex(t.slot,1);
            canvas.Children.Add(t.slot);before.departing.Add(t);
            MoveSlot(t,0,windowH+old.y/k-centerY,old.scale/k,old.opacity,false,true);
        }
        before.poses.Clear();
        var width=new ScaleTransform(before.width/(baseW*k*stretch.ScaleX),1);
        var layers=new TransformGroup();layers.Children.Add(stretch);layers.Children.Add(width);
        plateLayer.RenderTransform=layers;
        var resize=ShiftTo(1);
        resize.Completed+=delegate{if(motion==before)FinishMotion();};
        width.BeginAnimation(ScaleTransform.ScaleXProperty,resize);
    }
    void FinishMotion(){
        if(motion==null)return;
        var previous=motion;motion=null;
        foreach(var ghost in previous.departing)canvas.Children.Remove(ghost.slot);
        foreach(var t in tiles){
            t.slot.RenderTransform=t.offset;
            t.slot.BeginAnimation(UIElement.OpacityProperty,null);
            t.slot.Opacity=1;
        }
        plateLayer.RenderTransform=stretch;
    }
}
