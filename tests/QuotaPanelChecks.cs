using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Reflection;
using System.IO;
using System.Collections.Generic;
using System.Linq;

static class QuotaPanelChecks {
    static IEnumerable<T> All<T>(DependencyObject parent) where T:DependencyObject {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T)yield return (T)child;
            foreach(var item in All<T>(child))yield return item;
        }
    }
    internal static void Run(bool save){
        var field=typeof(NativeQuotaPanel).GetField("latest",BindingFlags.Static|BindingFlags.NonPublic);
        var profile=Looks.data.codexBound;
        int savedStyle=Looks.data.quotaStyle;
        var path=Path.Combine(Shell.Dir,"native-quota.txt");
        try{
            Looks.data.codexBound=true;
            File.WriteAllText(path,"72|2d|48");
            foreach(int style in new[]{0,1,2})
            foreach(double amount in new[]{34.83,12345678.09}){
                Looks.data.quotaStyle=style;
                field.SetValue(null,new QuotaValue.Snapshot{At=new DateTime(2026,12,28,14,35,0),
                    Cw=style==2,Devices=style==2?3:0,
                    Day=new QuotaValue.Period{Tokens=15843620,Usd=amount}});
                var panel=NativeQuotaPanel.Create(delegate{});
                int height=NativeQuotaPanel.Height;
                panel.Measure(new Size(350,height));
                panel.Arrange(new Rect(0,0,350,height));
                panel.UpdateLayout();
                var labels=All<TextBlock>(panel).ToList();
                DockChecks.Check(labels.Any(v=>v.Text==(style==2?"CW 全局":"本机")),"quota scope");
                DockChecks.Check(All<GlassPlate>(panel).Single().SurfaceLight!=null==(style==0),"glass follows the widget");
                DockChecks.Check(labels.Any(v=>v.Text=="72%")&&labels.Any(v=>v.Text=="48%"),"quota fields");
                DockChecks.Check(labels.Any(v=>v.Text=="15.84M tokens"),"token compact format");
                DockChecks.Check(All<Border>(panel).Count(v=>AutomationProperties.GetName(v)!="")==6&&
                    All<Border>(panel).Any(v=>AutomationProperties.GetName(v)=="刷新用量"),"quota controls");
                DockChecks.Check(labels.Any(v=>v.Text=="上次刷新 "+File.GetLastWriteTime(path).ToString("HH:mm:ss")),"quota timestamp independent of amount");
                foreach(var t in labels){
                    var box=t.TransformToAncestor(panel).TransformBounds(new Rect(t.RenderSize));
                    DockChecks.Check(box.Bottom<=height&&box.Right<=350&&box.Left>=0&&box.Top>=0,"quota content overflow");
                }
                if(save&&amount<100){
                    var bitmap=new RenderTargetBitmap(525,height*3/2,144,144,PixelFormats.Pbgra32);
                    bitmap.Render(panel);
                    var encoder=new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using(var file=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"quota-panel-"+style+".png")))encoder.Save(file);
                }
            }
            RefreshFlow(path);
            Console.WriteLine("PASS quota panel metrics, controls and large values");
        }finally{
            field.SetValue(null,null);
            Looks.data.quotaStyle=savedStyle;
            Looks.data.codexBound=profile;
            File.Delete(path);
        }
    }
    static void RefreshFlow(string path){
        int id=0,calls=0;
        Func<int,bool> send=request=>{id=request;calls++;return true;};
        Func<FrameworkElement> open=delegate{
            var card=NativeQuotaPanel.Create(delegate{throw new Exception("refresh closed flyout");},send);
            card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            return card;
        };
        Action<FrameworkElement> close=p=>p.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Func<FrameworkElement,Border> refresh=p=>All<Border>(p).Single(b=>AutomationProperties.GetName(b)=="刷新用量");
        Func<FrameworkElement,string> stamp=p=>All<TextBlock>(p).Single(t=>t.Text.Contains("上次刷新")).Text;
        File.SetLastWriteTime(path,DateTime.Now.AddMinutes(-3));
        using(var source=new HwndSource(new HwndSourceParameters("Quota refresh test"){ParentWindow=new IntPtr(-3),WindowStyle=0})){
            Action<FrameworkElement> click=p=>refresh(p).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.Enter){
                RoutedEvent=Keyboard.KeyDownEvent});
            var panel=open();
            var old=stamp(panel);
            click(panel);click(panel);
            DockChecks.Check(calls==1&&!refresh(panel).IsEnabled&&stamp(panel).Contains("刷新中"),"one pending refresh");
            close(panel);panel=open();
            DockChecks.Check(!refresh(panel).IsEnabled&&stamp(panel).Contains(old),"reopen during refresh");
            NativeQuotaPanel.CompleteRefresh(id,3);
            DockChecks.Check(refresh(panel).IsEnabled&&stamp(panel).Contains(old)&&stamp(panel).Contains("刷新失败"),"failure keeps last time");
            int previous=id;
            click(panel);NativeQuotaPanel.CompleteRefresh(previous,0);
            DockChecks.Check(!refresh(panel).IsEnabled&&calls==2,"old completion ignored");
            File.WriteAllText(path,"72|2d|48");
            NativeQuotaPanel.CompleteRefresh(id,0);
            DockChecks.Check(refresh(panel).IsEnabled&&stamp(panel)!=old&&
                stamp(panel)=="上次刷新 "+File.GetLastWriteTime(path).ToString("HH:mm:ss"),"unchanged percentage updates time");
            click(panel);
            File.WriteAllText(path,"67|2d|36");
            NativeQuotaPanel.CompleteRefresh(id,0);
            DockChecks.Check(All<TextBlock>(panel).Any(t=>t.Text=="67%")&&All<TextBlock>(panel).Any(t=>t.Text=="36%"),"manual quota refresh repaints both gauges");
            close(panel);
        }
        Console.WriteLine("PASS quota refresh button, reopen, failure, unchanged and changed limits");
    }
}
