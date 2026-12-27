using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

public partial class Settings {
    const double SmallScale=.14;
    ScaleTransform movingScale;
    TranslateTransform drop;
    bool completingExit;
    internal bool Leaving {get;private set;}
    bool AnimateSettings {
        get{return !Shell.Quitting&&!Dispatcher.HasShutdownStarted&&IsLoaded&&IsVisible&&
            WindowState!=WindowState.Minimized&&Opacity>0&&SystemParameters.ClientAreaAnimation;}
    }

    protected override void OnClosing(CancelEventArgs e){
        if(completingExit||!AnimateSettings){
            base.OnClosing(e);
            return;
        }
        e.Cancel=true;
        if(Leaving)return;
        CloseStartPreview();
        FlushAppearance();
        MoveWindowSurface(false);
        DockApps.SettingsChanged(Dock.SettingsHandle,false);
    }

    // Travel toward the lower edge of the existing transparent frame. Keep
    // the HWND and the desktop stationary, including during a reversal.
    void MoveWindowSurface(bool opening){
        var frame=(FrameworkElement)Content;
        double distance=ActualHeight*.39;
        double from=movingScale==null?(opening?SmallScale:1):movingScale.ScaleX;
        double y=drop==null?(opening?distance:0):drop.Y;
        double opacity=movingScale==null?(opening?0:1):frame.Opacity;
        Leaving=!opening;
        frame.IsHitTestVisible=opening;
        frame.RenderTransformOrigin=new Point(.5,.72);
        if(frame.CacheMode==null)frame.CacheMode=new BitmapCache();
        var scale=movingScale=new ScaleTransform(from,from);
        drop=new TranslateTransform(0,y);
        var group=new TransformGroup();
        group.Children.Add(scale);group.Children.Add(drop);
        frame.RenderTransform=group;
        double target=opening?1:SmallScale;
        double length=Math.Max(90,285*Math.Abs(target-from)/(1-SmallScale));
        var duration=TimeSpan.FromMilliseconds(length);
        var curve=opening?new KeySpline(.19,.78,.25,1):new KeySpline(.39,.02,.60,.90);
        Func<double,DoubleAnimationUsingKeyFrames> move=delegate(double end){
            var tween=new DoubleAnimationUsingKeyFrames();
            tween.KeyFrames.Add(new SplineDoubleKeyFrame(end,KeyTime.FromTimeSpan(duration),curve));
            return tween;
        };
        // Keep the content legible through the first part of the descent.
        var fade=new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(opacity,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new SplineDoubleKeyFrame(opening?1:0,KeyTime.FromTimeSpan(duration),
            opening?new KeySpline(.12,.9,.30,1):new KeySpline(.60,0,.84,.36)));
        fade.Completed+=delegate{
            if(movingScale!=scale)return;
            if(opening||!IsVisible||Shell.Quitting){ResetSurface();return;}
            completingExit=true;
            try{Close();}
            finally{completingExit=false;ResetSurface();}
        };
        var resize=move(target);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,resize);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,resize);
        drop.BeginAnimation(TranslateTransform.YProperty,move(opening?0:distance));
        frame.BeginAnimation(UIElement.OpacityProperty,fade);
    }
    void ResetSurface(){
        var frame=(FrameworkElement)Content;
        movingScale=null;drop=null;Leaving=false;
        frame.BeginAnimation(UIElement.OpacityProperty,null);
        frame.RenderTransform=Transform.Identity;
        frame.CacheMode=null;
        frame.IsHitTestVisible=true;
    }
    internal bool CancelExit(){
        if(!Leaving||completingExit)return false;
        if(AnimateSettings)MoveWindowSurface(true);else ResetSurface();
        DockApps.SettingsChanged(Dock.SettingsHandle,true);
        return true;
    }
}
