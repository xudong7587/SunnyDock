using System;
using System.Windows;
using Rectangle=System.Drawing.Rectangle;

public partial class Dock {
    bool minimizing;
    internal bool WindowInMotion {get{return minimizing;}}
    internal void SetMinimizing(bool active){
        minimizing=active;
        if(active)shelf.Dismiss();
    }
    internal bool MinimizeTarget(IntPtr window,out Rectangle target){
        target=Rectangle.Empty;
        if(window==IntPtr.Zero||dragging||!IsVisible||Dispatcher.HasShutdownStarted)return false;
        foreach(var tile in tiles){
            // A pinned shortcut, packaged app or group can own several HWNDs.
            // Only live slots participate, never a departing visual.
            if(tile.app==null||!tile.app.Windows.Contains(window))continue;
            var icon=tile.icon;
            if(!icon.IsVisible||!icon.IsLoaded||icon.Opacity<=0||tile.slot.Opacity<=0||
                !icon.IsMeasureValid||!icon.IsArrangeValid||!tile.slot.IsArrangeValid||
                icon.ActualWidth<=0||icon.ActualHeight<=0)return false;
            try{
                // PointToScreen already includes the icon's layout scale, hover
                // lift, animated slot transform, Dock scale and device transform.
                var a=icon.PointToScreen(new Point());
                var b=icon.PointToScreen(new Point(icon.ActualWidth,icon.ActualHeight));
                int x=(int)Math.Round(a.X),y=(int)Math.Round(a.Y);
                int right=(int)Math.Round(b.X),bottom=(int)Math.Round(b.Y);
                if(right<=x||bottom<=y)return false;
                target=Rectangle.FromLTRB(x,y,right,bottom);
                return true;
            }catch(InvalidOperationException){return false;}
             catch(System.ComponentModel.Win32Exception){return false;}
        }
        return false;
    }

    internal static Rectangle MinimizeFrame(Rectangle source,Rectangle icon,double progress){
        if(source.Width<=0||source.Height<=0||icon.Width<=0||icon.Height<=0)return Rectangle.Empty;
        if(!(progress>0))return source;
        double t=Math.Min(1,progress);
        // Keep one continuous live surface. The bottom starts moving first,
        // the sides draw in, then the top catches up with the bottom. All
        // three coordinates have zero velocity at the two handoffs.
        double pull=Ease(t);
        double sweep=Ease(Math.Max(0,(t-.135)/.865));
        double sides=Ease(t+.24*t*(1-t));
        double end=Math.Min(1,.42*Math.Min(icon.Width,icon.Height)/Math.Max(source.Width,source.Height));
        double x=source.X+source.Width*.5;
        x+=(icon.X+icon.Width*.5-x)*pull;
        double y=icon.Y+icon.Height*.5,half=source.Height*end*.5;
        double top=source.Top+(y-half-source.Top)*sweep;
        // Limit the stretch for a small window far from the Dock. When
        // the icon is above the bottom edge the two edges fall in sync.
        double lead=Math.Max(0,y+half-source.Bottom)*(pull-sweep);
        double bottom=source.Bottom+(y+half-source.Bottom)*sweep+
            source.Height*.12*Math.Tanh(lead/(source.Height*.12));
        int w=Math.Max(1,(int)Math.Round(source.Width*(1-(1-end)*sides)));
        int h=Math.Max(1,(int)Math.Round(bottom-top));
        return new Rectangle((int)Math.Round(x-w*.5),(int)Math.Round((top+bottom-h)*.5),w,h);
    }
    static double Ease(double t){return t*t*t*(10+t*(6*t-15));}
}
