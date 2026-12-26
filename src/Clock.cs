using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

// Native vector port of sunny-touch-1.1.0/main.js, src/clock.js. Coordinates
// are the original square SVG viewBoxes. The Dock supplies its own shadow.
public class MacClock : FrameworkElement
{
    public static string[] ClockNames = { "macOS 时钟", "石墨计时", "月白", "雪峰", "潮汐" };
    public static string[] DateNames = { "macOS 日期", "单日", "周历", "雪峰日历", "月历" };
    readonly bool date;
    readonly int style;
    DrawingGroup face;
    DateTime stamp;
    static readonly CultureInfo inv=CultureInfo.InvariantCulture;
    static readonly Brush ink=Shade(0x172849),accent=Shade(0xd83440);
    static readonly Typeface number=new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"),FontStyles.Normal,FontWeights.Medium,FontStretches.Normal);
    static readonly Typeface chinese=new Typeface(new FontFamily("Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
    static readonly Typeface bold=new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
    static readonly Geometry tile=GlassPlate.Shape(200,200,50);
    public MacClock(bool isDate) : this(isDate,0) {}
    public MacClock(bool isDate,int style)
    {
        date=isDate;
        this.style=style>=0 && style<(isDate ? DateNames : ClockNames).Length ? style : 0;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
    }
    static SolidColorBrush Shade(int rgb,byte alpha=255)
    {
        var b=new SolidColorBrush(Color.FromArgb(alpha,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        b.Freeze();return b;
    }
    static Brush Gradient(params int[] colors)
    {
        var b=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(.8,1)};
        for(int i=0;i<colors.Length;i++)
            b.GradientStops.Add(new GradientStop(Shade(colors[i]).Color,i/(colors.Length-1.0)));
        b.Freeze();return b;
    }
    static void Label(DrawingContext dc,string s,Typeface type,double size,Brush color,double x,double y,double maxWidth=200)
    {
        var text=new FormattedText(s,inv,FlowDirection.LeftToRight,type,size,color,1.0);
        var outline=text.BuildGeometry(new Point());
        var b=outline.Bounds;
        if(b.IsEmpty)return;
        double scale=Math.Min(1,maxWidth/Math.Max(.01,b.Width));
        dc.PushTransform(new TranslateTransform(x-scale*(b.Left+b.Width/2),y-scale*(b.Top+b.Height/2)));
        dc.PushTransform(new ScaleTransform(scale,scale));
        dc.DrawGeometry(color,null,outline);
        dc.Pop();dc.Pop();
    }
    static Point Polar(double angle,double r)
    {
        return new Point(100+r*Math.Sin(angle),100-r*Math.Cos(angle));
    }
    static void Needle(DrawingContext dc,double angle,double tail,double length,double width,Brush brush,bool rounded=true)
    {
        var pen=new Pen(brush,width);
        if(rounded)pen.StartLineCap=pen.EndLineCap=PenLineCap.Round;
        dc.DrawLine(pen,Polar(angle,-tail),Polar(angle,length));
    }
    static void Shape(DrawingContext dc,int color,string path)
    {
        dc.DrawGeometry(Shade(color),null,Geometry.Parse(path));
    }
    // dial(), craftedClock("graphite") and clockFace("lunar").
    static void Dial(DrawingContext dc,int style)
    {
        var center=new Point(100,100);
        if(style==0){
            dc.DrawEllipse(Brushes.White,null,center,100,100);
            Brush minor=Shade(0x172849,122);
            for(int i=0;i<60;i++){
                bool major=i%5==0;
                double a=i*Math.PI/30;
                Needle(dc,a,-97,major?88:92,major?2.9:1.6,major?ink:minor);
                if(!major)continue;
                var p=Polar(a,71);
                Label(dc,(i==0?12:i/5).ToString(inv),number,23,ink,p.X,p.Y);
            }
            return;
        }
        bool dark=style==1;
        dc.PushClip(tile);
        if(dark){
            var bg=new RadialGradientBrush{Center=new Point(.29,0),GradientOrigin=new Point(.29,0),RadiusX=1,RadiusY=1};
            bg.GradientStops.Add(new GradientStop(Shade(0x44464f).Color,0));
            bg.GradientStops.Add(new GradientStop(Shade(0x15161c).Color,.65));
            bg.GradientStops.Add(new GradientStop(Shade(0x0d0e10).Color,1));
            dc.DrawGeometry(bg,null,tile);
            dc.DrawEllipse(Gradient(0xf0ede5,0x70727a,0x272831,0xa4a3a0),null,center,99,99);
            dc.DrawEllipse(Gradient(0x3c3e44,0x111216,0x17181c),new Pen(Shade(0x101117),1.5),center,97,97);
            dc.DrawEllipse(null,new Pen(Shade(0xffffff,36),.6),center,77,77);
            Brush fine=Shade(0x777a85),mid=Shade(0xb6beca),strong=Shade(0xfafaff);
            for(int i=0;i<120;i++){
                bool major=i%10==0;
                Needle(dc,i*Math.PI/60,-92,92-(major?11:i%2==0?5:2.6),major?2.4:.85,major?strong:i%2==0?mid:fine,false);
            }
        }else{
            dc.DrawGeometry(Gradient(0xffffff,0xdce3ef),null,tile);
            dc.DrawEllipse(Gradient(0xffffff,0xe2e5ea),new Pen(Shade(0xffffff,102),2),center,97,97);
            Brush minor=Shade(0x242632,82),strong=Shade(0x242632,235);
            for(int i=0;i<60;i++){
                bool major=i%5==0;
                Needle(dc,i*Math.PI/30,-90,major?81:86,major?2.8:1,major?strong:minor,false);
            }
        }
        var color=Shade(dark?0xf5f4ef:0x242632);
        Label(dc,"12",number,17,color,100,dark?40:34);
        Label(dc,"3",number,17,color,dark?161:167,100);
        Label(dc,"6",number,17,color,100,dark?162:166);
        Label(dc,"9",number,17,color,dark?39:33,100);
        dc.Pop();
    }
    static void Hands(DrawingContext dc,int style,DateTime now)
    {
        double m=now.Minute+now.Second/60.0;
        double h=((now.Hour%12)+m/60)*Math.PI/6;
        var center=new Point(100,100);
        bool basic=style==0,dark=style==1;
        var hand=basic?ink:Shade(dark?0xf2efec:0x242632);
        var second=Shade(basic?0xe37200:dark?0xff713c:0xed5039);
        Needle(dc,h,basic?4:dark?9:10,basic?48:dark?41:45,basic?7.5:dark?8:7,hand);
        Needle(dc,m*Math.PI/30,basic?6:dark?9:10,basic?79:dark?68:74,basic?5:dark?4.5:4,hand);
        if(basic)dc.DrawEllipse(ink,null,center,7,7);
        Needle(dc,now.Second*Math.PI/30,basic?19:dark?9:10,basic?88:dark?91:84,basic?2:dark?1.35:1.6,second);
        double pin=basic?4.5:4;
        dc.DrawEllipse(second,null,center,pin,pin);
        if(basic)dc.DrawEllipse(Brushes.White,null,center,2.2,2.2);
        else if(dark)dc.DrawEllipse(Shade(0x242629),null,center,1.4,1.4);
    }
    // The 208-unit snow peaks and tide lines from craftedClock().
    static void Landscape(DrawingContext dc, bool alpine)
    {
        dc.PushTransform(new ScaleTransform(200.0/208,200.0/208));
        dc.DrawRectangle(alpine ? Gradient(0x86b0dc,0xe2effa,0xffddb6,0xe78c6a)
            : Gradient(0x090e2d,0x053a59,0x048c99,0x9fe6ca),null,new Rect(0,0,208,208));
        if (alpine)
        {
            dc.DrawEllipse(Shade(0xfffaea),null,new Point(163,109),19,19);
            Shape(dc,0xad9fb5,"M0 135 21 110 37 119 65 94 93 124 140 107 169 121 208 100 V208 H0 Z");
            Shape(dc,0x5676a0,"M0 149 23 131 30 132 54 113 69 128 96 103 100 104 114 85 125 102 130 101 156 131 174 121 208 141 V208 H0 Z");
            Shape(dc,0xfff7ec,"m53 113 16 15 -12 -5 -4 6 -6 -4 -17 7 Z m22 10 21 -20 4 1 14 -19 -1 13 8 10 -14 -5 -6 16 -4 -8 -8 9 -1 -4 -20 18 Z m39 -38 11 17 5 -1 19 22 -16 -11 -4 5 Z");
            Shape(dc,0x39587c,"M0 129 45 145 77 138 112 152 175 124 208 111 V208 H0 Z");
            Shape(dc,0x233e61,"M0 143 Q67 178 132 150 T208 141 V208 H0 Z");
            Shape(dc,0x122a48,"M0 154 Q50 152 128 169 T208 154 V208 H0 Z");
        }
        else
        {
            for (int i=0;i<34;i++)
            {
                double r=.34+(i%4)*.14;
                dc.PushOpacity(.12+(i%6)*.09);
                dc.DrawEllipse(Shade(0xefffff),null,new Point(9+i*79%190,8+i*29%109),r,r);
                dc.Pop();
            }
            Shape(dc,0xcffbff,"M164 95 A13 13 0 1 0 179 112 A16 16 0 0 1 164 95");
            for (int i=0;i<46;i++)
            {
                StreamGeometry wave = new StreamGeometry();
                using (StreamGeometryContext c=wave.Open())
                {
                    c.BeginFigure(new Point(-20,116+i*1.75),false,false);
                    c.BezierTo(new Point(61,60+i*3.7),new Point(94,220-i*.65),new Point(230,85+i*2.8),true,true);
                }
                dc.PushOpacity(.17+i*.011);
                dc.DrawGeometry(null,new Pen(Shade(i<22 ? 0x85fff9 : 0x0f3555),1.05),wave);
                dc.Pop();
            }
        }
        dc.Pop();
    }
    static string Weekday(DateTime now){return "星期"+"日一二三四五六"[(int)now.DayOfWeek];}
    static void DateFace(DrawingContext dc,int style,DateTime now)
    {
        string day=now.Day.ToString(inv),title=now.Month.ToString(inv)+"月";
        int dow=((int)now.DayOfWeek+6)%7;
        dc.DrawGeometry(Brushes.White,null,tile);
        if(style==0){
            // The compact “macOS 日期” icon. Its 28×28 drawing begins at (2,2)
            // inside the 32-unit picker SVG. The text baseline there is y=26.
            dc.PushTransform(new ScaleTransform(200.0/28,200.0/28));
            dc.PushTransform(new TranslateTransform(-2,-2));
            Shape(dc,0xeb554a,"M2 11V9Q2 2 9 2H23Q30 2 30 9V11Z");
            Label(dc,day,number,16,ink,16,20.1,25);
            dc.Pop();dc.Pop();return;
        }
        if(style==1){
            dc.PushTransform(new TranslateTransform(25,18));
            Label(dc,Weekday(now),chinese,25,accent,75,18);
            Label(dc,day,number,113,ink,75,84);
            Label(dc,title,chinese,21,Shade(0x172849,168),75,148);
            dc.Pop();return;
        }
        // dateFace("week", "tall") and dateFace("calendar", "square").
        bool week=style==2;
        int first=((int)new DateTime(now.Year,now.Month,1).DayOfWeek+6)%7;
        int days=DateTime.DaysInMonth(now.Year,now.Month);
        int rows=week?1:(first+days+6)/7;
        double top=week?127:48,height=top+rows*27+16;
        double z=184/Math.Max(210,height);
        dc.PushTransform(new TranslateTransform(100-105*z,100-height*z/2));
        dc.PushTransform(new ScaleTransform(z,z));
        var muted=Shade(0x172849,168);
        if(week){
            Label(dc,day,number,83,ink,55,54);
            Label(dc,Weekday(now),chinese,23,accent,158,36);
            Label(dc,title,chinese,31,ink,158,75);
        }else{
            Label(dc,title,chinese,21,accent,26,14);
            Label(dc,now.Year.ToString(inv),number,16,muted,184,14);
        }
        for(int i=0;i<7;i++)
            Label(dc,"一二三四五六日"[i].ToString(),chinese,14,i<5?muted:Shade(0x172849,122),15+i*30,top);
        for(int i=0;i<(week?7:days);i++){
            int pos=week?i:first+i;
            double x=15+(pos%7)*30,y=top+28+(pos/7)*27;
            int value=week?now.AddDays(i-dow).Day:i+1;
            bool today=week?i==dow:value==now.Day;
            if(today)dc.DrawEllipse(accent,null,new Point(x,y),13.25,13.25);
            Label(dc,value.ToString(inv),today?bold:number,16,today?Brushes.White:pos%7>=5?muted:ink,x,y);
        }
        dc.Pop();dc.Pop();
    }
    DrawingGroup MakeFace(DateTime now)
    {
        var group=new DrawingGroup();
        using(var dc=group.Open()){
            if(style==3||(!date&&style==4)){
                dc.PushClip(tile);
                Landscape(dc,style==3);
                dc.Pop();
                if(date){
                    Label(dc,now.ToString("M月d日",inv),chinese,44,Shade(0x173350),100,51,169);
                    Label(dc,Weekday(now),chinese,29,Brushes.White,100,172,131);
                }
            }else if(date){
                dc.PushClip(tile);DateFace(dc,style,now);dc.Pop();
            }else Dial(dc,style);
        }
        group.Freeze();return group;
    }
    DrawingGroup digital;
    DrawingGroup Digital(DateTime now)
    {
        var group=new DrawingGroup();
        using(var dc=group.Open()){
            dc.PushTransform(new ScaleTransform(200.0/208,200.0/208));
            Label(dc,now.ToString("HH:mm",inv),number,62,Shade(style==3?0x173350:0xf0ffff),104,53,158);
            Label(dc,now.ToString("ss",inv),number,18,Brushes.White,104,182);
            dc.Pop();
        }
        group.Freeze();return group;
    }
    protected override void OnRender(DrawingContext dc)
    {
        double side=Math.Min(ActualWidth,ActualHeight);
        if(side<=0)return;
        var now=DateTime.Now;
        if(face==null||(date&&stamp.Date!=now.Date))face=MakeFace(now);
        dc.PushTransform(new TranslateTransform((ActualWidth-side)/2,(ActualHeight-side)/2));
        dc.PushTransform(new ScaleTransform(side/200,side/200));
        dc.DrawDrawing(face);
        if(!date){
            if(style<3)Hands(dc,style,now);
            else{
                if(digital==null||stamp.Ticks/TimeSpan.TicksPerSecond!=now.Ticks/TimeSpan.TicksPerSecond)
                    digital=Digital(now);
                dc.DrawDrawing(digital);
            }
        }
        stamp=now;
        dc.Pop();dc.Pop();
    }
}
