using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Map = System.Collections.Generic.Dictionary<string,object>;

// Dock windows and the settings preview share one sample, one timer and at
// most one short-lived query. No polling until the user explicitly binds.
public partial class QuotaFace : FrameworkElement
{
    internal class Sample {
        internal int Weekly=-1, Session=-1;
        internal DateTime Reset, At;
        internal string Account;
    }
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static Sample current=new Sample();
    static DateTime next;
    static CancellationTokenSource pending;
    static string operation,notice;
    static readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
    static event Action repaint;
    internal static event Action Changed;
    internal static bool Busy {get{return pending!=null;}}
    internal static bool SigningIn {get{return operation=="login";}}
    internal static string Status {
        get{
            if(!String.IsNullOrEmpty(notice))return notice;
            if(!Looks.data.codexBound)return "登录 ChatGPT 查看 Codex 用量";
            return "已绑定"+(String.IsNullOrEmpty(current.Account)?"":" · "+current.Account);
        }
    }
    internal static string Summary {
        get{
            if(!Widgets.Enabled("cw"))return "小组件已关闭，自动刷新已暂停。";
            if(!Looks.data.codexBound)return "使用独立的浏览器授权，登录后显示每周剩余额度和重置倒计时。";
            if(current.Weekly<0&&current.Session<0)return "暂无额度数据，可稍后刷新。";
            string text=current.Weekly<0?"暂无每周额度":"每周剩余 "+current.Weekly+"%";
            if(current.Session>=0)text+="   ·   5 小时剩余 "+current.Session+"%";
            return text+"   ·   "+current.At.ToString("HH:mm",Inv)+" 更新";
        }
    }
    static QuotaFace(){
        timer.Interval=TimeSpan.FromSeconds(15);
        timer.Tick+=delegate{
            if(repaint!=null)repaint();
            if(DateTime.UtcNow>=next)Run("read");
        };
    }
    Sample shown;
    string remaining;
    bool lightInk,active;
    public bool LightInk {get{return lightInk;} set{if(lightInk!=value){lightInk=value;InvalidateVisual();}}}
    public QuotaFace():this(false){}
    internal QuotaFace(bool preview){
        if(preview){
            shown=new Sample{Weekly=68};remaining="3d";return;
        }
        if(Shell.StudioTesting)return;
        Loaded+=delegate{Track(IsVisible);};
        IsVisibleChanged+=delegate{Track(IsLoaded&&IsVisible);};
        Unloaded+=delegate{Track(false);};
    }
    void Track(bool live){
        if(active==live)return;
        active=live;
        if(active){repaint+=Apply;Apply();}
        else repaint-=Apply;
        Schedule();
    }
    static void Schedule(){
        if(Shell.NativeMode)return; // A settings preview must never start a polling server.
        if(repaint==null||!Looks.data.codexBound||!Widgets.Enabled("cw")){timer.Stop();return;}
        if(!timer.IsEnabled)timer.Start();
        if(next<=DateTime.UtcNow&&!Busy)Run("read");
    }
    static Map Child(Map parent,string key){
        object v;
        return parent!=null && parent.TryGetValue(key,out v) ? v as Map : null;
    }
    internal static Sample Parse(Map answer){
        var account=Child(answer,"account");
        if(account==null)return new Sample();
        var result=ParseLimits(answer);
        object raw;
        string email=account.TryGetValue("email",out raw)?raw as string:null;
        int at=email==null?-1:email.LastIndexOf('@');
        result.Account=at>0?email.Substring(0,1)+"***"+email.Substring(at):"ChatGPT";
        return result;
    }
    internal static Sample ParseLimits(Map answer){
        var result=new Sample();
        object raw;
        var specific=Child(Child(answer,"rateLimitsByLimitId"),"codex");
        var fallback=Child(answer,"rateLimits");
        if(fallback!=null&&(!fallback.TryGetValue("limitId",out raw)||raw==null||
            String.Equals(raw as string,"codex",StringComparison.OrdinalIgnoreCase)))ReadWindows(fallback,result);
        if(specific!=null)ReadWindows(specific,result);
        result.At=DateTime.Now;
        return result;
    }
    static void ReadWindows(Map limits,Sample result){
        object raw;
        foreach(string key in new[]{"primary","secondary"}){
            Map window=Child(limits,key);
            if(window==null||!window.TryGetValue("usedPercent",out raw)||raw==null)continue;
            double used;
            if(!double.TryParse(Convert.ToString(raw,Inv),NumberStyles.Float,Inv,out used)||!(used>=0&&used<=100))continue;
            int left=(int)Math.Round(100-used,MidpointRounding.AwayFromZero);
            int minutes;
            if(!window.TryGetValue("windowDurationMins",out raw)||!int.TryParse(Convert.ToString(raw,Inv),out minutes))
                minutes=key=="secondary"?10080:300;
            if(minutes==300){result.Session=left;continue;}
            if(minutes!=10080)continue;
            result.Weekly=left;
            result.Reset=default(DateTime);
            long unix;
            if(window.TryGetValue("resetsAt",out raw)&&long.TryParse(Convert.ToString(raw,Inv),out unix)&&unix>0&&unix<253402300799)
                result.Reset=DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;
        }
    }
    internal static void Pause(){
        timer.Stop();
        if(pending!=null&&operation!="logout")pending.Cancel();
    }
    internal static async void Run(string action){
        if(Shell.StudioTesting||Busy||(action!="logout"&&!Widgets.Enabled("cw")))return;
        if(action=="read"&&!Looks.data.codexBound)return;
        var request=pending=new CancellationTokenSource();
        var ui=Dispatcher.CurrentDispatcher;
        operation=action;notice=action=="login"?"正在打开浏览器…":action=="logout"?"正在解除绑定…":"正在刷新用量…";
        if(Changed!=null)Changed();
        try{
            var result=await Task.Run(()=>CodexClient.Query(action,request.Token,delegate{
                if(!ui.HasShutdownStarted)ui.BeginInvoke(new Action(delegate{
                    if(pending!=request||request.IsCancellationRequested)return;
                    notice="请在浏览器中完成登录";
                    if(Changed!=null)Changed();
                }));
            }));
            var sample=action=="read"&&Child(result,"account")==null?ParseLimits(result):Parse(result);
            if(action=="read"&&sample.Account==null)sample.Account=current.Account;
            bool bound=action=="read"?Looks.data.codexBound:sample.Account!=null;
            if(bound!=Looks.data.codexBound){Looks.data.codexBound=bound;Looks.Save();}
            if(!bound||action=="login"){
                current=sample;
                QuotaCache.Clear();
            }
            if(!bound)notice=action=="logout"?null:"未登录或登录已过期，请重新绑定";
            else if(QuotaCache.Publish(sample)){current=sample;notice=null;}
            else notice="暂无最新额度，将自动重试";
        }catch(CodexClient.Failure ex){
            notice=request.IsCancellationRequested?null:ex.Message;
        }catch{notice="刷新失败，请稍后重试";}
        finally{
            pending=null;operation=null;request.Dispose();
            next=DateTime.UtcNow.AddSeconds(notice==null?120:15);
            if(repaint!=null)repaint();
            if(Changed!=null)Changed();
            Schedule();
        }
    }
    // Only server reset timestamps can drive the weekly countdown.
    internal static string Countdown(DateTime deadline,DateTime now)
    {
        if(deadline==default(DateTime)) return "—";
        TimeSpan left=deadline.ToUniversalTime()-now.ToUniversalTime();
        if(left<=TimeSpan.Zero) return "—";
        if(left.TotalMinutes<1) return "<1m";
        if(left.TotalHours<1) return Math.Ceiling(left.TotalMinutes).ToString(Inv)+"m";
        return Math.Ceiling(left.TotalHours).ToString(Inv)+"h";
    }
    void Apply()
    {
        Sample sample=current;
        string value=Countdown(sample.Reset,DateTime.Now);
        if(sample==shown && value==remaining) return;
        shown=sample;remaining=value;
        ToolTip=shown.Weekly<0 ? "Codex 用量 · "+Status :
            "Codex 用量 · 每周剩余 "+shown.Weekly+"%"+(shown.Session<0 ? "" : " · 5小时剩余 "+shown.Session+"%")+
            (value=="—" ? "\n暂无本周额度到期时间" : "\n本周额度到期 "+shown.Reset.ToString("M月d日 HH:mm",Inv));
        InvalidateVisual();
    }
    // All layers are defined in one 100 × 100 square. The badge stays on
    // the exact arc endpoint, including at three and nine o'clock.
    const double Radius=35, HalfStroke=4.5, BadgeHeight=21, Corner=8.75;
    static class Dial {
        internal static readonly Typeface Font=new Typeface(new FontFamily("Bahnschrift, Segoe UI"),
            FontStyles.Normal,FontWeights.Bold,FontStretches.Condensed);
        internal static readonly Geometry Band=Ring();
        static Geometry Ring(){
            var ring=new GeometryGroup{FillRule=FillRule.EvenOdd};
            ring.Children.Add(new EllipseGeometry(new Point(),Radius+HalfStroke,Radius+HalfStroke));
            ring.Children.Add(new EllipseGeometry(new Point(),Radius-HalfStroke,Radius-HalfStroke));
            ring.Freeze();return ring;
        }
        static Color Tint(int rgb,byte alpha=255){
            return Color.FromArgb(alpha,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
        }
        static Brush Fade(Color top,Color bottom){
            var b=new LinearGradientBrush(top,bottom,new Point(.32,0),new Point(.68,1));
            b.Freeze();return b;
        }
        static Pen Outline(Brush brush,double width){
            var pen=new Pen(brush,width);pen.Freeze();return pen;
        }
        static Brush Bevel(){
            double outer=Radius+HalfStroke;
            var b=new RadialGradientBrush{MappingMode=BrushMappingMode.Absolute,Center=new Point(),
                GradientOrigin=new Point(),RadiusX=outer,RadiusY=outer};
            b.GradientStops.Add(new GradientStop(Tint(0x07182E,74),(Radius-HalfStroke)/outer));
            b.GradientStops.Add(new GradientStop(Tint(0x07182E,0),(Radius-2)/outer));
            b.GradientStops.Add(new GradientStop(Tint(0xFFFFFF,72),(Radius+1.5)/outer));
            b.GradientStops.Add(new GradientStop(Tint(0xFFFFFF,0),(Radius+3.5)/outer));
            b.GradientStops.Add(new GradientStop(Tint(0x07182E,54),1));
            b.Freeze();return b;
        }
        internal static readonly Brush Gloss=Bevel();
        internal static readonly Brush PaleTrack=Fade(Tint(0xF1FAFF,117),Tint(0xBDD6EB,84));
        internal static readonly Brush DarkTrack=Fade(Tint(0x102842,105),Tint(0x3E5368,78));
        internal static readonly Pen Rim=Outline(Fade(Tint(0xFFFFFF,194),Tint(0x102340,97)),1.15);
        internal static readonly Pen Edge=Outline(new SolidColorBrush(Tint(0x07152B,70)),1.9);
        internal static readonly Pen PaleHalo=Outline(new SolidColorBrush(Tint(0xFFFFFF,122)),1.6);
        internal static readonly Pen DarkHalo=Outline(new SolidColorBrush(Tint(0x08162D,116)),1.6);
        internal sealed class Tone {
            internal readonly Brush Light,Dark,Badge;
            internal Tone(int lightTop,int lightBottom,int darkTop,int darkBottom,int top,int bottom){
                Light=Fade(Tint(lightTop),Tint(lightBottom));
                Dark=Fade(Tint(darkTop),Tint(darkBottom));
                Badge=Fade(Tint(top),Tint(bottom));
            }
        }
        // Bright arcs on dark glass, richer midtones on pale glass. Keep the
        // label sufficiently dark for white numbers throughout the gradient.
        internal static readonly Tone Normal=new Tone(0x52E6CC,0x35ACFA,0x08B998,0x086EBD,0x078277,0x075DA6);
        internal static readonly Tone Low=new Tone(0xFFDA86,0xFF903C,0xFFAF39,0xDC6016,0xC6600B,0xA13C1A);
        internal static readonly Tone Critical=new Tone(0xFF9C90,0xFF5876,0xFF6B54,0xD42353,0xD84048,0xA51E48);
    }
    static Geometry Sector(Point end,bool large){
        var g=new StreamGeometry();
        using(var c=g.Open()){
            c.BeginFigure(new Point(),true,true);
            c.LineTo(new Point(0,-50),false,false);
            c.ArcTo(new Point(end.X*50/Radius,end.Y*50/Radius),new Size(50,50),0,large,
                SweepDirection.Clockwise,false,false);
        }
        g.Freeze();return g;
    }
    static Geometry Label(string value,Point center,double width,double height,Rect avoid,double gap){
        var glyphs=new FormattedText(value,Inv,FlowDirection.LeftToRight,Dial.Font,100,Brushes.White,1.0)
            .BuildGeometry(new Point());
        var r=glyphs.Bounds;
        if(r.IsEmpty||r.Width<=0||r.Height<=0)return Geometry.Empty;
        double k=Math.Min(width/r.Width,height/r.Height);
        if(!avoid.IsEmpty){
            // Fit the centered countdown to the rounded label, never shift it
            // off-axis. At the side of the ring only long times need to shrink.
            double lo=0,hi=k;
            for(int i=0;i<9;i++){
                double x=Math.Max(0,Math.Abs(avoid.X+avoid.Width/2)-(avoid.Width/2-Corner)-r.Width*k/2);
                double y=Math.Max(0,Math.Abs(avoid.Y+avoid.Height/2)-(avoid.Height/2-Corner)-r.Height*k/2);
                if(x*x+y*y>=(Corner+gap)*(Corner+gap)){
                    lo=k;if(k==hi)break;
                }else hi=k;
                k=(lo+hi)/2;
            }
            k=lo;
        }
        var result=new GeometryGroup{Transform=new MatrixTransform(k,0,0,k,
            center.X-(r.X+r.Width/2)*k,center.Y-(r.Y+r.Height/2)*k)};
        result.Children.Add(glyphs);result.Freeze();return result;
    }
    DrawingGroup face;
    Rect badge;
    Geometry timeLabel;
    string drawnTime;
    bool drawnLight,drawnSmall;
    int drawnPercent;
    void BuildDial(int pct,bool small){
        drawnLight=lightInk;drawnSmall=small;drawnPercent=pct;
        face=new DrawingGroup();badge=Rect.Empty;timeLabel=null;
        using(var dc=face.Open()){
            var tone=pct<=10?Dial.Critical:pct<=25?Dial.Low:Dial.Normal;
            if(pct<100)dc.DrawGeometry(lightInk?Dial.PaleTrack:Dial.DarkTrack,null,Dial.Band);
            double angle=Math.Max(0,pct)*Math.PI/50;
            var end=new Point(Radius*Math.Sin(angle),-Radius*Math.Cos(angle));
            if(pct>0){
                // The sector reveals part of the same annulus as the base.
                // There is no independent stroked arc or overhanging round cap.
                if(pct<100)dc.PushClip(Sector(end,pct>50));
                dc.DrawGeometry(lightInk?tone.Light:tone.Dark,null,Dial.Band);
                if(pct<100)dc.Pop();
            }
            dc.DrawGeometry(Dial.Gloss,null,Dial.Band);
            if(pct>=0){
                double width=pct==100?42:pct<10?26:28+6*Math.Pow(end.Y/Radius,2);
                badge=new Rect(end.X-width/2,end.Y-BadgeHeight/2,width,BadgeHeight);
                if(!small)dc.DrawRoundedRectangle(null,Dial.Edge,badge,Corner,Corner);
                dc.DrawRoundedRectangle(tone.Badge,Dial.Rim,badge,Corner,Corner);
                var percent=Label(pct.ToString(Inv)+"%",end,width-5,13,Rect.Empty,0);
                dc.DrawGeometry(Brushes.White,null,percent);
            }
        }
        face.Freeze();
    }
    protected override void OnRender(DrawingContext dc)
    {
        double side=Math.Min(ActualWidth,ActualHeight);
        if(side<=0)return;
        Sample q=shown??current;
        int pct=q.Weekly;
        bool small=side<30;
        if(face==null||drawnPercent!=pct||drawnLight!=lightInk||drawnSmall!=small)BuildDial(pct,small);
        string time=remaining??Countdown(q.Reset,DateTime.Now);
        if(timeLabel==null||time!=drawnTime){
            timeLabel=Label(time,new Point(),time=="—"?23:52,19,badge,small?3.4:2.6);
            drawnTime=time;
        }
        dc.PushTransform(new MatrixTransform(side/100,0,0,side/100,ActualWidth/2,ActualHeight/2));
        dc.DrawDrawing(face);
        if(!small)dc.DrawGeometry(null,lightInk?Dial.DarkHalo:Dial.PaleHalo,timeLabel);
        dc.DrawGeometry(lightInk?Brushes.White:Brushes.Black,null,timeLabel);
        dc.Pop();
    }
}
