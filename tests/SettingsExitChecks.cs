using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

public partial class Settings {
    internal async Task VerifySettingsExit(){
        if(!Shell.StudioTesting||ShowActivated||ShowInTaskbar)throw new InvalidOperationException();
        var frame=(FrameworkElement)Content;
        int closes=0;
        Closed+=delegate{closes++;};
        // The HWND is off-screen. Keep its opacity infinitesimal even if the
        // desktop configuration changes while the isolated check is running.
        Opacity=.001;
        Open(0,null);
        for(int i=0;painting&&i<100;i++)await Task.Delay(15);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var bounds=frame.RenderSize;
        var source=PresentationSource.FromVisual(this);
        var close=WidgetControl(frame,"关闭");
        if(SystemParameters.ClientAreaAnimation){
            MoveWindowSurface(true);
            await Task.Delay(65);
            DockChecks.Check(movingScale!=null&&!Leaving&&movingScale.ScaleX>SmallScale&&movingScale.ScaleX<1&&
                frame.Opacity>0&&drop.Y>0&&drop.Y<ActualHeight*.39,"settings rises from below");
            await Task.Delay(310);
            DockChecks.Check(movingScale==null&&frame.CacheMode==null,"entrance cleanup");
        }
        close.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Enter){
            RoutedEvent=Keyboard.KeyDownEvent});
        if(!SystemParameters.ClientAreaAnimation){
            DockChecks.Check(closes==1&&movingScale==null,"Windows animations disabled");
            return;
        }
        var first=movingScale;
        Close();
        DockChecks.Check(first!=null&&movingScale==first&&closes==0&&!frame.IsHitTestVisible,"single exit on repeated close");
        await Task.Delay(110);
        var partial=movingScale.ScaleX;
        DockChecks.Check(CancelExit()&&!Leaving&&movingScale!=first&&Math.Abs(movingScale.ScaleX-partial)<.01,
            "resume from current transform");
        await Task.Delay(360);
        DockChecks.Check(frame.Opacity==1&&frame.IsHitTestVisible&&frame.CacheMode==null&&
            frame.RenderTransform.Value.IsIdentity,"reopen clears the exit layer");
        DockChecks.Check(closes==0&&IsVisible&&clockTimer.IsEnabled,"stale completion after reopen");
        var timer=Stopwatch.StartNew();
        RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Escape){
            RoutedEvent=Keyboard.KeyDownEvent});
        bool midFrame=false;
        while(closes==0&&timer.ElapsedMilliseconds<2000){
            await Task.Delay(8);
            if(movingScale==null)continue;
            DockChecks.Check(frame.RenderSize==bounds&&movingScale.ScaleX==movingScale.ScaleY,"exit without layout shift");
            if(frame.Opacity>.10&&frame.Opacity<1&&movingScale.ScaleX<.65&&drop.Y>ActualHeight*.14)midFrame=true;
        }
        DockChecks.Check(midFrame&&closes==1&&!IsVisible&&!clockTimer.IsEnabled&&frame.CacheMode==null,
            "exit frame, final close and cleanup");
        Console.WriteLine("PASS settings rise, shrink and descend, rapid reopen, Escape, cleanup; observed close {0} ms",timer.ElapsedMilliseconds);
    }
}
