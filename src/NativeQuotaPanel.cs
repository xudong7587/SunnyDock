using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Automation;

// The Start host can outlive many panel openings. Keep one small result,
// never a visual tree, a session log, or a thread per open panel.
internal static class NativeQuotaPanel {
    internal const int Height=338;
    static QuotaValue.Snapshot latest;
    static bool busy,finished,manualTotals;
    static DateTime refreshed;
    static event Action Changed;
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static long source;
    static string failure;
    // The warm host receives the result even if the user closes the flyout.
    // Keep the request independent of the card and its selected time range.
    static int serial=Environment.TickCount&Int32.MaxValue,pending;
    static DateTime requestedAt;
    static string quotaError;
    static DispatcherTimer timeout;
    static void ManualRefresh(Dispatcher ui,Func<int,bool> send){
        if(pending!=0||manualTotals)return;
        Refresh(ui,true);
        if(Looks.data.codexBound){
            QuotaCache.Read(out requestedAt);
            quotaError=null;
            serial=serial==Int32.MaxValue?1:serial+1;
            pending=serial;
            if(!send(serial)){CompleteRefresh(serial,-1);return;}
            if(timeout==null){
                timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(36)};
                timeout.Tick+=delegate{CompleteRefresh(pending,-1);};
            }
            timeout.Start();
        }
        if(Changed!=null)Changed();
    }
    internal static void CompleteRefresh(int id,int exitCode){
        if(id==0||id!=pending)return;
        if(timeout!=null)timeout.Stop();
        pending=0;
        DateTime last;
        var result=QuotaCache.Read(out last);
        bool updated=result!=null&&(exitCode==0||last>requestedAt);
        quotaError=updated?null:exitCode==5?"请重新登录":"刷新失败";
        if(Changed!=null)Changed();
    }
    static string TimeLabel(DateTime last){
        return last.ToString(last.Date==DateTime.Today?"HH:mm:ss":"M/d HH:mm:ss",Inv);
    }
    static void SyncSource(){
        long id=CwLink.Stamp;
        if(source==id)return;
        source=id;latest=null;busy=finished=manualTotals=false;failure=null;
    }
    static void Refresh(Dispatcher ui,bool manual=false){
        SyncSource();
        if(Shell.StudioTesting)return;
        if(manual)manualTotals=true;
        if(busy||(!manual&&finished&&DateTime.UtcNow-refreshed<TimeSpan.FromSeconds(8)))return;
        long id=source;
        bool cw=id!=0,needCache=latest==null;
        busy=true;
        var worker=new Thread(delegate(){
            Action<QuotaValue.Snapshot> progress=delegate(QuotaValue.Snapshot value){
                if(!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                    if(id!=source||id!=CwLink.Stamp)return;
                    latest=value;
                    if(Changed!=null)Changed();
                }));
            };
            QuotaValue.Snapshot snapshot=null;
            string error=null;
            try{
                if(needCache){
                    var cache=cw?CwLink.ReadSaved():QuotaValue.ReadCached();
                    if(cache!=null)progress(cache);
                }
                snapshot=cw?CwLink.Refresh(id):QuotaValue.Read(progress);
            }catch(Exception e){
                error=cw?CwLink.Problem(e):"本机统计未更新";
            }
            if(!ui.HasShutdownStarted)ui.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                if(source!=id)return;
                if(CwLink.Stamp!=id){
                    SyncSource();
                    if(Changed!=null){Changed();Refresh(ui);}
                    return;
                }
                failure=error;
                if(error==null)latest=snapshot;
                busy=manualTotals=false;finished=true;refreshed=DateTime.UtcNow;
                if(Changed!=null)Changed();
            }));
        });
        worker.Name="SunnyDock usage totals";
        worker.IsBackground=true;
        worker.Priority=ThreadPriority.BelowNormal;
        worker.Start();
    }
    static string Tokens(long n){
        if(n>=1000000000)return (n/1e9).ToString("0.00",Inv)+"B";
        if(n>=1000000)return (n/1e6).ToString("0.00",Inv)+"M";
        if(n>=10000)return (n/1e3).ToString("0.0",Inv)+"K";
        return n.ToString("N0",Inv);
    }
    static string Money(double value){
        return value>0&&value<.01?"< 0.01":value.ToString("N2",Inv);
    }
    static Grid Pair(UIElement left,UIElement right){
        var g=new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        g.Children.Add(left);g.Children.Add(right);Grid.SetColumn(right,1);
        return g;
    }
    // Keep labels out of the shadow's offscreen bitmap for high-DPI text.
    sealed class Palette {
        internal readonly string Ink,Dim,Accent,Second,Line,Track,Selected,Hover,Chip;
        internal Palette(bool dark){
            Ink=dark?"#FAFAFC":"#18202B";
            Dim=dark?"#D0D3D9":"#475465";
            Accent=dark?"#6CE0D6":"#007F7F";
            Second=dark?"#83B9FF":"#3279DD";
            Line=dark?"#2EFFFFFF":"#210D1828";
            Track=dark?"#35000000":"#130A1727";
            Selected=dark?"#38FFFFFF":"#F7FFFFFF";
            Hover=dark?"#17FFFFFF":"#10081728";
            Chip=dark?"#205DDCD1":"#17007776";
        }
    }
    static FrameworkElement Gauge(Palette c,string label,int value,string color){
        var g=new StackPanel{Width=141,HorizontalAlignment=HorizontalAlignment.Left};
        var text=Pair(Skin.Label(label,12,c.Dim),Skin.Label(value<0?"—":value+"%",13,c.Ink,true));
        g.Children.Add(text);
        var track=new Grid{Height=5,Margin=new Thickness(0,7,0,0)};
        track.Children.Add(new Border{Background=Skin.Brush(c.Line),CornerRadius=new CornerRadius(3)});
        if(value>0)track.Children.Add(new Border{HorizontalAlignment=HorizontalAlignment.Left,
            Width=Math.Max(3,141*value/100.0),CornerRadius=new CornerRadius(3),Background=Skin.Brush(color)});
        g.Children.Add(track);
        return g;
    }
    internal static FrameworkElement Create(Action close,Func<int,bool> send=null){
        if(send==null)send=NativeTools.RefreshQuota;
        SyncSource();
        int style=Looks.data.quotaStyle;
        bool glass=style==0;
        var card=new Grid{UseLayoutRounding=true,SnapsToDevicePixels=true};
        var surface=new GlassPlate(22,true);
        var content=new Grid{Margin=new Thickness(21,16,21,13)};
        card.Children.Add(surface);card.Children.Add(content);
        Action render=null,status=null,stopSpin=null;
        int selected=0;
        Action<bool> layout=delegate(bool dark){
            if(stopSpin!=null)stopSpin();
            var c=new Palette(dark);
            if(glass){
                surface.SurfaceLight=new LinearGradientBrush(
                    Skin.Brush(dark?"#9910151C":"#B8F9FCFF").Color,
                    Skin.Brush(dark?"#AD171C24":"#99F2F5F9").Color,74);
            }else{
                surface.Background=new LinearGradientBrush(
                    Skin.Brush(dark?"#383A40":"#FDFDFE").Color,
                    Skin.Brush(dark?"#212329":"#ECEEF2").Color,78);
                surface.BorderBrush=Skin.Brush(dark?"#32FFFFFF":"#CCD5DE");
            }
            content.Children.Clear();
            var root=new StackPanel();
            content.Children.Add(root);
            var logo=new Grid{Width=25,Height=25,Margin=new Thickness(0,0,10,0)};
            logo.Children.Add(new System.Windows.Shapes.Ellipse{Stroke=Skin.Brush(c.Line),StrokeThickness=3.5});
            logo.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse("M 12.5,1.75 A 10.75,10.75 0 1 1 1.75,12.5"),
                Stroke=new LinearGradientBrush(Skin.Brush(c.Accent).Color,Skin.Brush(c.Second).Color,65),
                StrokeThickness=3.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
            logo.Children.Add(new System.Windows.Shapes.Ellipse{Width=6,Height=6,Fill=Skin.Brush(c.Accent)});
            var title=new StackPanel{Orientation=Orientation.Horizontal};
            title.Children.Add(logo);
            title.Children.Add(Skin.Label("Codex 用量",17,c.Ink,true));
            var badge=Skin.Label("",11,c.Accent,true);
            title.Children.Add(new Border{Child=badge,CornerRadius=new CornerRadius(6),Background=Skin.Brush(c.Chip),
                Padding=new Thickness(7,2,7,3),Margin=new Thickness(9,1,0,0),VerticalAlignment=VerticalAlignment.Center});
            var gear=Skin.Hit(Skin.Mark("\uE713",16,c.Dim),delegate{close();NativeTools.OpenQuotaSettings();},
                "#00000000",c.Hover,8);
            gear.Width=gear.Height=31;gear.ToolTip="用量设置";
            AutomationProperties.SetName(gear,"用量设置");
            var spin=new RotateTransform();
            var icon=Skin.Mark("\uE72C",16,c.Dim);
            var idleInk=icon.Foreground;
            var busyInk=Skin.Brush(c.Accent);
            icon.RenderTransformOrigin=new Point(.5,.5);icon.RenderTransform=spin;
            var refresh=Skin.Hit(icon,delegate{ManualRefresh(card.Dispatcher,send);},"#00000000",c.Hover,8);
            refresh.Width=refresh.Height=31;
            refresh.Margin=new Thickness(0,0,3,0);
            AutomationProperties.SetName(refresh,"刷新用量");
            var actions=new StackPanel{Orientation=Orientation.Horizontal};
            actions.Children.Add(refresh);actions.Children.Add(gear);
            root.Children.Add(Pair(title,actions));
            bool spinning=false;
            stopSpin=delegate{spin.BeginAnimation(RotateTransform.AngleProperty,null);spinning=false;};
            var strip=new UniformGrid{Rows=1,Columns=4};
            root.Children.Add(new Border{Child=strip,Height=36,Background=Skin.Brush(c.Track),
                Padding=new Thickness(3),Margin=new Thickness(0,13,0,15),CornerRadius=new CornerRadius(11)});
            var amount=Skin.Label("—",39,c.Ink,true);
            amount.TextTrimming=TextTrimming.None;
            var figure=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Height=51,
                HorizontalAlignment=HorizontalAlignment.Left,Child=amount,Margin=new Thickness(0,1,0,0)};
            var costLabel=Skin.Label("API 等值金额",12,c.Dim,true);
            var asof=Skin.Label("",11,c.Dim);
            root.Children.Add(Pair(costLabel,asof));root.Children.Add(figure);
            var usd=Skin.Label("",14,c.Dim);
            var tokens=Skin.Label("",13,c.Dim,true);
            var metrics=Pair(usd,tokens);metrics.Height=22;
            root.Children.Add(metrics);
            root.Children.Add(new Border{Height=1,Background=Skin.Brush(c.Line),Margin=new Thickness(0,15,0,13)});
            var quotaTime=Skin.Label("",11,c.Dim);
            var quotaHeader=Pair(Skin.Label("剩余额度",12,c.Dim,true),quotaTime);
            quotaHeader.Margin=new Thickness(0,0,0,8);
            root.Children.Add(quotaHeader);
            var meters=new Grid{Height=35};
            root.Children.Add(meters);
            var note=Skin.Label("",11,c.Dim);
            note.Margin=new Thickness(0,12,0,0);
            root.Children.Add(note);
            var names=new[]{"今天","本周","本月","累计"};
            var labels=new TextBlock[4];
            var plates=new Border[4];
            render=delegate{
                for(int i=0;i<4;i++){
                    plates[i].Background=Skin.Brush(i==selected?c.Selected:"#00000000");
                    labels[i].Foreground=Skin.Brush(i==selected?c.Ink:c.Dim);
                }
                var s=latest;
                bool cw=source!=0||(s!=null&&s.Cw);
                badge.Text=cw?"CW 全局":"本机";
                string info=cw?"由 CW 汇总各设备的用量和金额。":"仅统计本机的 Codex 会话。";
                if(s!=null)info+="每美元折合 "+s.Rate.ToString("0.0###",Inv)+" 元人民币。";
                badge.ToolTip=note.ToolTip=info;
                costLabel.Text="API 等值金额";
                note.Text="按 API 费率估算   ·   不代表实际账单";
                if(s==null){
                    amount.Text="—";
                    usd.Text=failure??(cw?"正在同步 CW…":finished?"本机暂无用量记录":"正在汇总本机用量…");
                    tokens.Text=asof.Text="";tokens.ToolTip=null;
                }else{
                    var period=new[]{s.Day,s.Week,s.Month,s.Total}[selected];
                    amount.Text=period.CostAvailable?"¥"+Money(period.Cny):"—";
                    usd.Text=period.CostAvailable?"≈ $"+Money(period.Usd):"该时段暂无金额";
                    tokens.Text=period.TokensAvailable?Tokens(period.Tokens)+" tokens":"";
                    tokens.ToolTip=period.TokensAvailable?period.Tokens.ToString("N0",Inv)+" tokens":null;
                    string time=TimeLabel(s.At);
                    asof.Text=s.Stale||failure!=null?"缓存 "+time:
                        s.Partial||period.Partial?(busy?"正在汇总…":"部分记录"):"更新于 "+time;
                    if(cw){
                        if(s.Devices>0)costLabel.Text+=" · "+s.Devices+" 台设备";
                        if(period.Estimated)note.Text="含估算用量   ·   不代表实际账单";
                    }else if(period.Estimated)costLabel.Text+=" · 含未知模型估算";
                    if(failure!=null)note.Text=failure+"，显示上次数据";
                }
            };
            for(int i=0;i<4;i++){
                int index=i;
                var label=labels[i]=Skin.Label(names[i],13,c.Dim,true);
                label.TextAlignment=TextAlignment.Center;
                var button=Skin.Hit(label,delegate{selected=index;render();},"#00000000",c.Hover,8);
                AutomationProperties.SetName(button,names[i]);
                plates[i]=new Border{Child=button,CornerRadius=new CornerRadius(8)};
                strip.Children.Add(plates[i]);
            }
            int drawnWeek=-2,drawnSession=-2;
            status=delegate{
                DateTime last;
                var sample=QuotaCache.Read(out last);
                int week=sample==null?-1:sample.Weekly,session=sample==null?-1:sample.Session;
                if(last>requestedAt||!Looks.data.codexBound)quotaError=null;
                var progress=pending!=0?"刷新中…":quotaError;
                string stamp=last==default(DateTime)?"":"上次刷新 "+TimeLabel(last);
                quotaTime.Text=!Looks.data.codexBound?"":
                    progress==null?(stamp.Length==0?"尚未刷新":stamp):
                    progress+(stamp.Length==0?"":"  ·  "+stamp);
                quotaTime.ToolTip=last==default(DateTime)?null:"额度上次成功刷新于 "+last.ToString("yyyy-MM-dd HH:mm:ss",Inv);
                bool working=pending!=0||manualTotals;
                refresh.IsEnabled=!working;
                refresh.ToolTip=working?"正在刷新用量…":Looks.data.codexBound?"刷新额度和用量":"刷新用量";
                icon.Foreground=working?busyInk:idleInk;
                if(working&&!spinning&&SystemParameters.ClientAreaAnimation){
                    spinning=true;
                    spin.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(850)){
                        RepeatBehavior=RepeatBehavior.Forever});
                }else if(!working&&spinning)stopSpin();
                if(week==drawnWeek&&session==drawnSession)return;
                drawnWeek=week;drawnSession=session;
                meters.Children.Clear();
                if(week<0&&session<0)meters.Children.Add(Skin.Label(Looks.data.codexBound?
                    "额度暂未更新":"在用量设置中连接账号可查看剩余额度",12,c.Dim));
                else meters.Children.Add(Pair(Gauge(c,"每周剩余",week,c.Accent),Gauge(c,"5 小时剩余",session,c.Second)));
            };
            render();status();
        };
        layout(style==2);
        if(glass){
            surface.Background=Brushes.Transparent;
            if(!Shell.StudioTesting){
                surface.Opacity=0;
                content.SetBinding(UIElement.OpacityProperty,new System.Windows.Data.Binding("Opacity"){Source=surface});
                surface.MaterialChanged+=delegate{
                    if(surface.Background is ImageBrush&&surface.PreferWhiteInk(content,null))layout(true);
                };
                surface.Loaded+=delegate{
                    if(!new LiveLens(surface).PaintPopup(Looks.WidgetFinish))surface.Opacity=1;
                };
            }
        }
        // Watch the tiny quota cache only while this flyout is on screen.
        // Aggregate usage and CW stay on their independent 20-second cycle.
        var quotaPulse=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        quotaPulse.Tick+=delegate{status();};
        var pulse=new DispatcherTimer{Interval=TimeSpan.FromSeconds(20)};
        Action redraw=delegate{render();status();};
        pulse.Tick+=delegate{Refresh(card.Dispatcher);render();};
        card.Loaded+=delegate{
            Changed+=redraw;
            Refresh(card.Dispatcher);redraw();pulse.Start();quotaPulse.Start();
        };
        card.Unloaded+=delegate{Changed-=redraw;pulse.Stop();quotaPulse.Stop();stopSpin();};
        return card;
    }
}
