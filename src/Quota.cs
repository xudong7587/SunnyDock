using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Map = System.Collections.Generic.Dictionary<string,object>;

// CWUsageReporter publishes percentages but not reset timestamps. Query the
// same quota-only RPC as AccountUsageClient, without account/read or secrets.
public class QuotaFace : FrameworkElement
{
    class Sample {
        public int Weekly=-1, Session=-1;
        public DateTime Reset, At;
    }
    static volatile Sample current=new Sample();
    static long next;
    static int busy;
    static readonly string Local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    readonly DispatcherTimer timer = new DispatcherTimer();
    Sample shown;
    string remaining;
    bool lightInk;
    public bool LightInk {get{return lightInk;} set{if(lightInk!=value){lightInk=value;InvalidateVisual();}}}
    public QuotaFace()
    {
        timer.Interval=TimeSpan.FromSeconds(10);
        timer.Tick+=delegate { Refresh(); };
        Loaded+=delegate { timer.Start(); Refresh(); };
        Unloaded+=delegate { timer.Stop(); };
    }
    static Map Child(Map parent,string key)
    {
        object v;
        return parent!=null && parent.TryGetValue(key,out v) ? v as Map : null;
    }
    static Map Reply(Process p, int id)
    {
        Stopwatch watch=Stopwatch.StartNew();
        var json=new JavaScriptSerializer();
        while(watch.ElapsedMilliseconds<8000) {
            var read=p.StandardOutput.ReadLineAsync();
            if (!read.Wait((int)Math.Max(1,8000-watch.ElapsedMilliseconds)) || read.Result==null) break;
            Map packet=json.Deserialize<Map>(read.Result);
            object ident;
            if (packet.TryGetValue("id",out ident) && Convert.ToString(ident,Inv)==id.ToString(Inv))
                return Child(packet,"result");
        }
        return null;
    }
    static Sample Actual()
    {
        string root=Path.Combine(Local,@"OpenAI\Codex\bin");
        string[] files=Directory.GetFiles(root,"codex.exe",SearchOption.AllDirectories);
        Array.Sort(files,(a,b)=>File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));
        if(files.Length==0) return null;
        var si=new ProcessStartInfo(files[0],"app-server") {
            UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        using(var p=Process.Start(si)) {
            try {
                p.ErrorDataReceived+=delegate {};
                p.BeginErrorReadLine();
                p.StandardInput.AutoFlush=true;
                p.StandardInput.WriteLine(@"{""id"":1,""method"":""initialize"",""params"":{""clientInfo"":{""name"":""sunny-dock-quota"",""version"":""1.0""}}}");
                if(Reply(p,1)==null) return null;
                p.StandardInput.WriteLine(@"{""method"":""initialized""}");
                p.StandardInput.WriteLine(@"{""id"":2,""method"":""account/rateLimits/read""}");
                var answer=Reply(p,2);
                var limits=Child(Child(answer,"rateLimitsByLimitId"),"codex") ?? Child(answer,"rateLimits");
                var result=new Sample { At=DateTime.Now };
                foreach(var key in new[]{"primary","secondary"}) {
                    Map window=Child(limits,key);
                    object raw;
                    if(window==null || !window.TryGetValue("usedPercent",out raw) || raw==null) continue;
                    double used=Convert.ToDouble(raw,Inv);
                    if(!(used>=0 && used<=100)) continue;
                    int left=(int)Math.Round(100-used,MidpointRounding.AwayFromZero);
                    bool week=window.TryGetValue("windowDurationMins",out raw) && raw!=null ? Convert.ToInt32(raw,Inv)>=1440 : key=="secondary";
                    if(!week) { result.Session=left; continue; }
                    result.Weekly=left;
                    if(window.TryGetValue("resetsAt",out raw) && raw!=null)
                        result.Reset=DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(raw,Inv)).LocalDateTime;
                }
                return result.Weekly<0 ? null : result;
            }
            finally {
                try { p.StandardInput.Close(); } catch {}
                try { if(!p.WaitForExit(1200)) p.Kill(); } catch {}
            }
        }
    }
    static Sample Report()
    {
        string file=Path.Combine(Local,@"CWUsageReporter\reporter.log");
        using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
            f.Position=Math.Max(0,f.Length-16384);
            using(var reader=new StreamReader(f,Encoding.UTF8)) {
                var m=Regex.Match(reader.ReadToEnd(),@"(?m)^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d) 本机额度：5小时剩余 (?:([0-9]+)%|—)，每周剩余 ([0-9]+)%\r?$",RegexOptions.RightToLeft);
                if(!m.Success) return null;
                DateTime stamp=DateTime.ParseExact(m.Groups[1].Value,"yyyy-MM-dd HH:mm:ss",Inv);
                if(stamp<DateTime.Now.AddMinutes(-20) || stamp>DateTime.Now.AddMinutes(1)) return null;
                return new Sample { At=stamp,Weekly=Int32.Parse(m.Groups[3].Value,Inv),
                    Session=m.Groups[2].Success ? Int32.Parse(m.Groups[2].Value,Inv) : -1 };
            }
        }
    }
    void Refresh()
    {
        Apply();
        if(DateTime.UtcNow.Ticks<Interlocked.Read(ref next) || Interlocked.CompareExchange(ref busy,1,0)!=0) return;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                Sample old=current, local=null, online=null;
                try { local=Report(); } catch {}
                bool lookup=old.Reset<=DateTime.Now || old.At<DateTime.Now.AddMinutes(-10);
                if(lookup) try { online=Actual(); } catch {}
                if(online!=null) current=online;
                else if(local!=null && local.At>old.At && local.Weekly<=100) {
                    if(old.Reset>local.At) local.Reset=old.Reset;
                    current=local;
                }
                else if(old.At<DateTime.Now.AddMinutes(-20) || (old.Reset!=default(DateTime) && old.Reset<=DateTime.Now)) current=new Sample();
                Interlocked.Exchange(ref next,DateTime.UtcNow.AddSeconds(lookup && online==null ? 180 : 45).Ticks);
                if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(Apply));
            }
            catch {}
            finally { Interlocked.Exchange(ref busy,0); }
        });
    }
    // Countdown to the end of the current weekly window. Report timestamps
    // only establish freshness and cannot substitute for the server deadline.
    static string Countdown(DateTime deadline,DateTime now)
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
        ToolTip=shown.Weekly<0 ? "CW · 暂无每周额度数据" :
            "CW · 每周剩余 "+shown.Weekly+"%"+(shown.Session<0 ? "" : " · 5小时剩余 "+shown.Session+"%")+
            (value=="—" ? "\n暂无本周额度到期时间" : "\n本周额度到期 "+shown.Reset.ToString("M月d日 HH:mm",Inv));
        InvalidateVisual();
    }
    static readonly Typeface font=new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
    static void Text(DrawingContext dc,string value,Point center,double width,double size,Brush brush)
    {
        Geometry g=new FormattedText(value,Inv,FlowDirection.LeftToRight,font,size,brush,1.0).BuildGeometry(new Point());
        Rect r=g.Bounds;
        if(r.IsEmpty) return;
        double k=Math.Min(1,width/r.Width);
        dc.PushTransform(new TranslateTransform(center.X-(r.Left+r.Width/2)*k,center.Y-(r.Top+r.Height/2)*k));
        dc.PushTransform(new ScaleTransform(k,k));dc.DrawGeometry(brush,null,g);dc.Pop();dc.Pop();
    }
    protected override void OnRender(DrawingContext dc)
    {
        double side=Math.Min(ActualWidth,ActualHeight);
        if(side<=0) return;
        dc.PushTransform(new TranslateTransform(ActualWidth/2,ActualHeight/2));
        dc.PushTransform(new ScaleTransform(side/100,side/100));
        Sample q=shown??current;
        int pct=q.Weekly;
        Brush ink=new SolidColorBrush(lightInk?Colors.White:Color.FromRgb(32,32,34));
        var high=pct<0 ? Color.FromRgb(115,118,124) : pct<=10 ? Color.FromRgb(255,100,86) :
            pct<=25 ? Color.FromRgb(251,149,53) : Color.FromRgb(14,186,150);
        var low=pct<0 ? Color.FromRgb(62,65,70) : pct<=10 ? Color.FromRgb(190,31,39) :
            pct<=25 ? Color.FromRgb(187,76,7) : Color.FromRgb(0,108,95);
        var color=new LinearGradientBrush(high,low,80);
        Brush shade=new SolidColorBrush(Color.FromArgb(74,11,12,16));
        Brush catchLight=new SolidColorBrush(Color.FromArgb(156,255,255,255));
        dc.DrawEllipse(null,new Pen(catchLight,9.5),new Point(0,1.3),38,38);
        dc.DrawEllipse(null,new Pen(shade,9.5),new Point(0,-.7),38,38);
        var track=new LinearGradientBrush(lightInk?Color.FromArgb(89,255,255,255):Color.FromArgb(108,29,30,34),
            lightInk?Color.FromArgb(183,255,255,255):Color.FromArgb(165,39,40,43),90);
        dc.DrawEllipse(null,new Pen(track,8),new Point(),38,38);
        double angle=Math.Max(0,pct)*Math.PI/50;
        Point end=new Point(38*Math.Sin(angle),-38*Math.Cos(angle));
        var pen=new Pen(color,8){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        if(pct==100) dc.DrawEllipse(null,pen,new Point(),38,38);
        else if(pct>0) {
            var segment=new StreamGeometry();
            using(var c=segment.Open()){
                c.BeginFigure(new Point(0,-38),false,false);
                c.ArcTo(end,new Size(38,38),0,pct>50,SweepDirection.Clockwise,true,false);
            }
            dc.DrawGeometry(null,pen,segment);
        }
        double w=pct==100 ? 48 : pct<10 ? 31 : 40;
        end.X=Math.Max(-49+w/2,Math.Min(49-w/2,end.X));
        dc.DrawRoundedRectangle(shade,null,new Rect(end.X-w/2,end.Y-8,w,22),10,10);
        dc.DrawRoundedRectangle(color,new Pen(new LinearGradientBrush(Colors.White,Color.FromArgb(43,33,35,38),90),.85),
            new Rect(end.X-w/2,end.Y-11,w,22),10,10);
        Text(dc,pct<0 ? "—" : pct.ToString(Inv)+"%",end,w-5,18,Brushes.White);
        double shift=Math.Abs(end.Y)<22 ? -Math.Sign(end.X)*(w/2-6) : 0;
        string time=remaining??Countdown(q.Reset,DateTime.Now);
        double width=shift==0?60:41;
        Text(dc,time,new Point(shift,1.5),width,27,lightInk?shade:catchLight);
        Text(dc,time,new Point(shift,0),width,27,ink);
        dc.Pop();dc.Pop();
    }
}
