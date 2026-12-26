using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Automation;
using Microsoft.Win32;
using DockSide=System.Windows.Controls.Dock;

public static class Skin {
 public static SolidColorBrush Brush(string s){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));}
 public static TextBlock Label(string text,double size=13,string color="#152037",bool bold=false){
    return new TextBlock{Text=text,FontFamily=new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI"),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,FontSize=size,Foreground=Brush(color),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
 }
 public static TextBlock Mark(string glyph,double size=16,string color="#304769"){
    var t=Label(glyph,size,color);t.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");t.TextAlignment=TextAlignment.Center;return t;
 }
 public static DropShadowEffect Shadow(double alpha=.12,double radius=9,double depth=2){
    return new DropShadowEffect{Color=Color.FromRgb(28,49,81),BlurRadius=radius,Direction=270,ShadowDepth=depth,Opacity=alpha};
 }
 public static Border Hit(UIElement ui,Action run,string bg="#EBEFF6",string over="#DFE7F2",double radius=9){
    var b=new Border{Child=ui,CornerRadius=new CornerRadius(radius),Background=Brush(bg),Cursor=Cursors.Hand,Focusable=true};
    b.MouseEnter+=delegate{b.Background=Brush(over);};
    b.MouseLeave+=delegate{b.Background=Brush(bg);b.Opacity=1;};
    b.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){e.Handled=true;b.CaptureMouse();b.Opacity=.7;};
    b.LostMouseCapture+=delegate{b.Opacity=1;};
    b.MouseLeftButtonUp+=delegate(object o,MouseButtonEventArgs e){
       if(!b.IsMouseCaptured)return;
       var p=e.GetPosition(b);e.Handled=true;b.ReleaseMouseCapture();b.Opacity=1;
       if(p.X>=0&&p.X<b.ActualWidth&&p.Y>=0&&p.Y<b.ActualHeight)run();
    };
    b.KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Space||e.Key==Key.Enter){e.Handled=true;run();}};
    return b;
 }
}
public partial class Settings:Window {
 const string Ink="#202024",Blue="#1264E2",Mute="#696970",Pale="#E9EFF7";
 static TextBlock T(string s,double size=13,string c=Ink,bool b=false){return Skin.Label(s,size,c,b);}
 static Brush B(string c){return Skin.Brush(c);}
 static StackPanel Row(){return new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};}
 static Border Card(UIElement child,double r=17){
   return new Border{Child=child,CornerRadius=new CornerRadius(r),Background=Brushes.White,BorderBrush=B("#E0E7F0"),BorderThickness=new Thickness(.8)};
 }
 static Border Button(string text,Action run,bool primary=false,string glyph=null){
   var g=Row();g.HorizontalAlignment=HorizontalAlignment.Center;
   if(glyph!=null){var i=Skin.Mark(glyph,13,primary?"#FFFFFF":Blue);i.Margin=new Thickness(0,0,7,0);g.Children.Add(i);}
   g.Children.Add(T(text,12.5,primary?"#FFFFFF":Blue,true));
   var btn=Skin.Hit(g,run,primary?Blue:"#E9F1FF",primary?"#0A54C6":"#D9E8FF",9);
   btn.Padding=new Thickness(13,0,13,0);btn.Height=33;AutomationProperties.SetName(btn,text);return btn;
 }
 static void Right(DockPanel p,FrameworkElement e){DockPanel.SetDock(e,DockSide.Right);p.Children.Add(e);}
 static LinearGradientBrush Grad(string s,string end,double angle){return new LinearGradientBrush(((SolidColorBrush)B(s)).Color,((SolidColorBrush)B(end)).Color,angle);}
 readonly StackPanel content=new StackPanel();
 readonly UniformGrid tabs=new UniformGrid{Columns=5,Rows=1};
 readonly Grid body=new Grid();
 int page;
 DockApp target;
 DispatcherTimer clockTimer;
 List<MacClock> faces=new List<MacClock>();
 internal static readonly DrawingImage Logo=MakeLogo();
 static DrawingImage MakeLogo(){
    var drawing=new DrawingGroup();
    using(var dc=drawing.Open()){
       dc.DrawRoundedRectangle(Grad("#43C4FF","#4947DE",64),new Pen(B("#9DD8FF"),1),new Rect(1,1,98,98),25,25);
       dc.DrawRoundedRectangle(Grad("#57FFFFFF","#00FFFFFF",90),null,new Rect(3,3,94,58),23,23);
       for(int i=0;i<3;i++){
          var h=new[]{30,55,39}[i];var bar=new Rect(23+20*i,50-h*.5,14,h);
          var shadow=bar;shadow.Offset(0,3);
          dc.DrawRoundedRectangle(B("#4424279E"),null,shadow,7,7);
          dc.DrawRoundedRectangle(Grad("#FFFFFF","#DFEEFF",85),new Pen(Brushes.White,.8),bar,7,7);
       }
    }
    var image=new DrawingImage(drawing);image.Freeze();return image;
 }
 public Settings(){
    Title="SunnyDock 设置";Icon=Logo;Width=652;Height=600;
    WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;
    WindowStartupLocation=WindowStartupLocation.CenterScreen;
    var root=new Border{Margin=new Thickness(15),CornerRadius=new CornerRadius(24),BorderThickness=new Thickness(1),BorderBrush=Brushes.White,
        Background=Grad("#FCFCFC","#F0F0F2",80),Child=body};
    var frame=new Grid();
    frame.Children.Add(new Border{Margin=new Thickness(16),CornerRadius=new CornerRadius(23),Background=B("#E9F0FA"),Effect=Skin.Shadow(.23,21,4)});
    frame.Children.Add(root);Content=frame;
    FontFamily=new FontFamily("Microsoft YaHei UI");
    TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
    var shell=new DockPanel{Margin=new Thickness(23,0,23,18)};body.Children.Add(shell);
    var header=new Grid{Height=69,Background=Brushes.Transparent};DockPanel.SetDock(header,DockSide.Top);shell.Children.Add(header);
    header.MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)DragMove();};
    var logo=Row();logo.HorizontalAlignment=HorizontalAlignment.Left;
    var badge=new Image{Width=30,Height=30,Source=Logo,Margin=new Thickness(0,0,9,0),Effect=Skin.Shadow(.19,5)};
    logo.Children.Add(badge);logo.Children.Add(T("SunnyDock",17,Ink,true));header.Children.Add(logo);
    var strip=new Border{Width=370,Height=36,CornerRadius=new CornerRadius(12),Background=B("#E7E7EA"),Padding=new Thickness(3),Child=tabs,Margin=new Thickness(90,0,0,0)};
    header.Children.Add(strip);
    var close=Skin.Hit(Skin.Mark("\uE711",12),Close,"#EAF0F7","#D7E1EF",14);close.Width=close.Height=28;close.HorizontalAlignment=HorizontalAlignment.Right;
    AutomationProperties.SetName(close,"关闭");header.Children.Add(close);
    shell.Children.Add(content);
    KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Escape)Close();};
    clockTimer=Shell.Repeat(1000,delegate{foreach(var f in faces)f.InvalidateVisual();});
    Loaded+=delegate{if(Shell.views.Count>0)Shell.Later(1,Shell.Refresh);};
    Activated+=delegate{if(IsLoaded&&page==1)Open(1,target);};
    Closed+=delegate{clockTimer.Stop();Looks.Save();if(Shell.views.Count>0)Shell.Later(1,Shell.Refresh);};
    Open(0,null);
 }
 public void Open(int tab,DockApp app){
    if(tab==1)target=app;
    page=tab;faces.Clear();content.Children.Clear();tabs.Children.Clear();
    string[] sections={"外观","图标","小组件","布局","开始菜单"};
    for(int i=0;i<sections.Length;i++){
       int n=i;var text=T(sections[n],13,n==tab?Ink:Mute,n==tab);text.HorizontalAlignment=HorizontalAlignment.Center;
       var tile=Skin.Hit(text,delegate{if(page!=n)Open(n,target);},n==tab?"#FFFFFF":"#00FFFFFF",n==tab?"#FFFFFF":"#60FFFFFF",9);
       if(n==tab)tile.Effect=Skin.Shadow(.13,4,1);tabs.Children.Add(tile);
    }
    if(tab==0)Appearance();else if(tab==1)IconsPage();else if(tab==2)Widgets();else if(tab==4)StartPage();else LayoutPage();
 }
 GlassPlate demo;
 Border demoDivider;
 MacClock Face(bool date,int style,double size){
    var face=new MacClock(date,style){Width=size,Height=size};faces.Add(face);return face;
 }
 void Demo(){
    var scene=new Grid{Height=106,Clip=new RectangleGeometry(new Rect(0,0,574,106),17,17),Background=Grad("#729FF1","#213BAA",35)};
    var wallpaper=Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop","WallPaper","") as string;
    try{
      if(File.Exists(wallpaper)){
        var img=new BitmapImage();img.BeginInit();img.UriSource=new Uri(wallpaper);img.DecodePixelWidth=980;img.CacheOption=BitmapCacheOption.OnLoad;img.EndInit();img.Freeze();
        scene.Background=new ImageBrush(img){Stretch=Stretch.UniformToFill,AlignmentY=AlignmentY.Bottom};
      }
    }catch{}
    var row=Row();row.HorizontalAlignment=HorizontalAlignment.Center;
    Action<FrameworkElement> add=delegate(FrameworkElement icon){
      icon.Effect=Skin.Shadow(.30,3.5,1);row.Children.Add(icon);
    };
    add(Dock.Art(null,37));
    foreach(var app in Shell.apps.Take(4))add(Dock.Art(app,37));
    demoDivider=new Border{Height=29.6,Width=.56,CornerRadius=new CornerRadius(.28),Margin=new Thickness(10.125,0,10.125,0),Background=B(Looks.data.whiteDivider?"#B8FFFFFF":"#A9000000")};
    row.Children.Add(demoDivider);
    add(new GlassPlate(9.4,false){Width=37,Height=37,Child=AppArtwork.Create("up",IconStore.Get("up"),IconStore.Get("up")==null?15:25,false,IconStore.Get("up")!=null)});
    add(new GlassPlate(9.4,false){Width=37,Height=37,Child=AppArtwork.Create("control",IconStore.Get("control"),25,false,IconStore.Get("control")!=null)});
    add(new GlassPlate(9.4,false){Width=37,Height=37,Child=new QuotaFace{Width=34,Height=34}});
    add(Face(false,Looks.data.clock,37));add(Face(true,Looks.data.date,37));
    demo=new GlassPlate(13,true){Child=row,Height=54,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    foreach(var surface in row.Children.OfType<GlassPlate>()){
       var image=surface.Child as Image;
       surface.UseLight(demo,image!=null&&image.Width==15,true);
    }
    scene.Children.Add(demo);content.Children.Add(scene);Paint();
 }
 void Paint(){
    var f=Looks.Now;
    // Match a 40-DIP Dock icon at the preview's 37-DIP size. Keep both ends
    // visible even when the user sets both the scale and the gap to maximum.
    var row=(StackPanel)demo.Child;
    double gap=Looks.data.spacing*37.0/40;
    foreach(FrameworkElement icon in row.Children)
       if(icon!=demoDivider)icon.Margin=new Thickness(gap*.5,0,gap*.5,0);
    row.Measure(new Size(double.PositiveInfinity,54));
    demo.Width=row.DesiredSize.Width+2*6.25*37.0/40;
    double z=Math.Min(548/demo.Width,.68+.32*Looks.data.scale*.01);
    demo.LayoutTransform=new ScaleTransform(z,z);
    double shift=(12-Dock.BottomGap)*.85;
    demo.RenderTransform=new TranslateTransform(0,shift);
    // Use the same crop as the preview's wallpaper at every size and spacing.
    var preview=(Grid)demo.Parent;var visual=new DrawingVisual();
    using(var drawing=visual.RenderOpen()){
        drawing.DrawRectangle(preview.Background,null,new Rect((demo.Width-574/z)*.5,(54-106/z)*.5-shift/z,574/z,106/z));
    }
    var local=new RenderTargetBitmap((int)Math.Round(demo.Width*2),108,192,192,PixelFormats.Pbgra32);
    local.Render(visual);local.Freeze();
    demo.Background=Glass.PaintLive(f,Looks.data.mode,(int)demo.Width,54,local);
    demo.BorderBrush=Glass.Rim(f);demo.Radius=f.radius*.9;demo.Effect=Skin.Shadow(.0046*f.shadow,11,2.5);
 }
 void Appearance(){
    Demo();
    var choices=new UniformGrid{Columns=3,Rows=1,Height=54,Margin=new Thickness(-4,8,-4,8)};
    for(int j=0;j<3;j++){
       int n=j;bool selected=Looks.data.mode==n;
       var row=new DockPanel{Margin=new Thickness(12,0,12,0)};
       var thumb=new Border{Width=34,Height=34,Margin=new Thickness(0,0,9,0),CornerRadius=new CornerRadius(11),Background=Grad(new[]{"#0BB6F7","#A1C2DA","#42E0CC"}[n],new[]{"#363CBE","#E7EAF4","#BA58E3"}[n],60)};
       thumb.Child=new Border{Width=22,Height=22,BorderThickness=new Thickness(1.2,.9,.65,.65),CornerRadius=new CornerRadius(8),BorderBrush=B("#C0FFFFFF"),Background=Grad(n==1?"#B3F7FCFF":"#6AF7FCFF",n==1?"#8AF4F8FF":"#0CFFFFFF",65)};
       row.Children.Add(thumb);
       if(selected)Right(row,Skin.Mark("\uE73E",13,Blue));
       row.Children.Add(T(new[]{"液态玻璃","雾面玻璃","极光玻璃"}[n],13,selected?Blue:Ink,true));
       var button=Skin.Hit(row,delegate{Looks.data.mode=n;Looks.Apply();Open(0,null);},selected?"#ECF4FF":"#FFFFFF","#E4EFFF",13);
       button.Margin=new Thickness(4,0,4,0);button.BorderBrush=B(selected?"#4C91FB":"#DFE6EF");button.BorderThickness=new Thickness(selected?1.5:.8);choices.Children.Add(button);
    }
    content.Children.Add(choices);
    var rows=new StackPanel();var panel=Card(rows);panel.Padding=new Thickness(19,4,19,4);content.Children.Add(panel);
    var f=Looks.Now;bool dense=Looks.data.mode==1;
    Slider(rows,"整体大小",Looks.data.scale,Looks.MinScale,Looks.MaxScale,v=>Looks.data.scale=v);
    Slider(rows,"图标间距",Looks.data.spacing,2,26,v=>Looks.data.spacing=v," px");
    Slider(rows,"距屏幕底部",Dock.BottomGap,0,24,v=>Looks.data.bottomGap=v," px");
    Slider(rows,"不透明度",f.opacity,dense?45:0,100,v=>f.opacity=v);
    Slider(rows,"雾化程度",f.frost,dense?72:0,100,v=>f.frost=v);
    Slider(rows,"边缘折射",f.refraction,0,100,v=>f.refraction=v);
    Slider(rows,"镜面高光",f.highlight,0,100,v=>f.highlight=v);
    Slider(rows,"投影强度",f.shadow,0,100,v=>f.shadow=v);
    Slider(rows,"圆角半径",f.radius,6,30,v=>f.radius=v," px");
    var foot=new DockPanel{Margin=new Thickness(4,10,1,0)};
    Right(foot,Button("还原当前材质",delegate{int n=Looks.data.mode;Looks.data.styles[n]=Looks.Preset(n);Looks.Apply();Open(0,null);},false,"\uE777"));
    foot.Children.Add(T("大小、间距和位置通用，其余设置按材质保存",12,Mute));content.Children.Add(foot);
 }
 void Slider(StackPanel rows,string name,int initial,int min,int max,Action<int> setter,string unit="%"){
   var row=new DockPanel{Height=27};
   var label=T(name,13);label.Width=95;row.Children.Add(label);
   var value=T("",12.5,Mute,true);value.Width=59;value.TextAlignment=TextAlignment.Right;Right(row,value);
   var track=new Grid{Background=Brushes.Transparent,Cursor=Cursors.Hand,Focusable=true,Height=26};
   AutomationProperties.SetName(track,name);
   track.Children.Add(new Border{Background=B("#E5E5E8"),Height=5,CornerRadius=new CornerRadius(3)});
   var fill=new Border{Background=Grad("#3995FF","#1579EF",0),Height=5,CornerRadius=new CornerRadius(3),HorizontalAlignment=HorizontalAlignment.Left};
   track.Children.Add(fill);
   var knob=new Ellipse{Width=17,Height=17,Fill=Brushes.White,Stroke=B("#C5D5E9"),StrokeThickness=.8,Effect=Skin.Shadow(.27,5,1),HorizontalAlignment=HorizontalAlignment.Left};track.Children.Add(knob);
   int x=initial;
   Action<int> change=delegate(int requested){
      int n=Math.Max(min,Math.Min(max,requested));double ratio=(n-min)/(double)(max-min);
      double dx=Math.Max(0,track.ActualWidth-17)*ratio;
      fill.Width=dx+8;knob.Margin=new Thickness(dx,0,0,0);value.Text=n+unit;
      if(n!=x){x=n;setter(n);Paint();foreach(var d in Shell.views)d.Coat();}
   };
   Action slide=delegate{change(min+(int)Math.Round((Mouse.GetPosition(track).X-8.5)/Math.Max(1,track.ActualWidth-17)*(max-min)));};
   track.SizeChanged+=delegate{change(x);};
   track.MouseLeftButtonDown+=delegate{track.Focus();track.CaptureMouse();slide();};
   track.MouseMove+=delegate{if(track.IsMouseCaptured)slide();};
   track.MouseLeftButtonUp+=delegate{track.ReleaseMouseCapture();};
   track.LostMouseCapture+=delegate{Looks.Save();};
   track.KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Left||e.Key==Key.Right){change(x+(e.Key==Key.Right?1:-1));Looks.Save();e.Handled=true;}};
   row.Children.Add(track);rows.Children.Add(row);
 }
 void LayoutPage(){
    Demo();
    var rows=new StackPanel();
    var card=Card(rows);card.Padding=new Thickness(17,10,17,11);card.Margin=new Thickness(0,13,0,13);
    content.Children.Add(card);
    var controls=new DockPanel{Height=38};
    Right(controls,Button("还原布局",delegate{Looks.data.scale=100;Looks.data.spacing=12;Looks.data.bottomGap=3;Looks.data.whiteDivider=false;Looks.data.rightOrder.Clear();Looks.Update();Open(3,null);}));
    var sep=Row();sep.Children.Add(new Border{Width=95,Child=T("分隔线")});
    foreach(bool light in new[]{false,true}){
       bool selected=Looks.data.whiteDivider==light;
       var cell=Row();cell.HorizontalAlignment=HorizontalAlignment.Center;
       cell.Children.Add(new Border{Width=12,Height=12,CornerRadius=new CornerRadius(6),Background=light?Brushes.White:B("#122034"),BorderThickness=new Thickness(.8),BorderBrush=B("#A5B1C5"),Margin=new Thickness(0,0,7,0)});
       cell.Children.Add(T(light?"白色":"黑色",12,selected?Blue:Mute,true));
       var opt=Skin.Hit(cell,delegate{Looks.data.whiteDivider=light;Looks.Update();Open(3,null);},selected?"#E5EFFF":"#F2F5FA","#E7EFFB",9);
       opt.Width=78;opt.Height=31;opt.Margin=new Thickness(0,0,7,0);sep.Children.Add(opt);
    }
    controls.Children.Add(sep);rows.Children.Add(controls);
    var sizing=new DockPanel{Margin=new Thickness(17,12,17,12)};
    Right(sizing,Button("调整外观",delegate{Open(0,null);}));
    sizing.Children.Add(T("大小 "+Looks.data.scale+"%     图标间距 "+Looks.data.spacing+" px     距屏幕底部 "+Dock.BottomGap+" px",13,Ink,true));
    content.Children.Add(Card(sizing));
    var hint=T("拖动分隔线两侧的图标可分别排序。屏幕空间不足时，Dock 会自动缩小。",12,Mute);
    hint.Margin=new Thickness(3,12,0,0);content.Children.Add(hint);
 }
 void Widgets(){
    Demo();
    for(int j=0;j<2;j++){
       bool date=j==1;var names=date?MacClock.DateNames:MacClock.ClockNames;
       var header=T(date?"日历样式":"时钟样式",15,Ink,true);header.Margin=new Thickness(1,19,0,9);content.Children.Add(header);
       var choices=new UniformGrid{Rows=1,Columns=names.Length,Margin=new Thickness(-4,0,-4,0)};
       for(int i=0;i<names.Length;i++){
          int n=i;bool selected=n==(date?Looks.data.date:Looks.data.clock);
          var layout=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
          var face=Face(date,n,55);face.Effect=Skin.Shadow(.2,6,2);layout.Children.Add(face);
          var text=T(names[n],12,selected?Blue:Ink,selected);text.HorizontalAlignment=HorizontalAlignment.Center;text.Margin=new Thickness(0,10,0,0);layout.Children.Add(text);
          var choice=Skin.Hit(layout,delegate{if(date)Looks.data.date=n;else Looks.data.clock=n;Looks.Update();Open(2,null);},selected?"#E6F1FF":"#FFFFFF","#EFF6FE",15);
          choice.BorderBrush=B(selected?"#4D94FC":"#E0E6EF");choice.BorderThickness=new Thickness(selected?1.5:.8);choice.Height=112;choice.Margin=new Thickness(4,0,4,0);choices.Children.Add(choice);
       }
       content.Children.Add(choices);
    }
 }
}
