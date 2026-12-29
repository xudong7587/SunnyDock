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
    var normal=Brush(bg);var highlight=Brush(over);
    normal.Freeze();highlight.Freeze();
    var b=new Border{Child=ui,CornerRadius=new CornerRadius(radius),Background=normal,Cursor=Cursors.Hand,Focusable=true};
    b.MouseEnter+=delegate{b.Background=highlight;};
    b.MouseLeave+=delegate{b.Background=normal;b.Opacity=1;};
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
 readonly UniformGrid tabs=new UniformGrid{Columns=4,Rows=1};
 readonly Grid body=new Grid();
 int page;
 TextBlock displayHint;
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
 public Settings(int initialTab=0,DockApp app=null){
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
    var strip=new Border{Width=338,Height=36,CornerRadius=new CornerRadius(12),Background=B("#E7E7EA"),Padding=new Thickness(3),Child=tabs,Margin=new Thickness(90,0,0,0)};
    header.Children.Add(strip);
    var close=Skin.Hit(Skin.Mark("\uE711",12),Close,"#EAF0F7","#D7E1EF",14);close.Width=close.Height=28;close.HorizontalAlignment=HorizontalAlignment.Right;
    AutomationProperties.SetName(close,"关闭");header.Children.Add(close);
    shell.Children.Add(content);
    KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Escape)Close();};
    clockTimer=Shell.Repeat(1000,delegate{foreach(var f in faces)f.InvalidateVisual();});
    Loaded+=delegate{
       if(AnimateSettings)MoveWindowSurface(true);
       if(Shell.views.Count>0){
          DockApps.SettingsChanged(Dock.SettingsHandle,true);
          Shell.Later(1,Shell.Refresh);
       }
    };
    Activated+=delegate{
       if(!IsLoaded||Leaving)return;
       if(page==0)RefreshDisplayHint();
       else if(page==1)Open(1,target);
    };
    Closed+=delegate{clockTimer.Stop();CloseStartPreview();FlushAppearance();demo=null;demoInk=null;SaveAppearance(glassEditing);if(Shell.views.Count>0)Shell.Later(1,Shell.Refresh);};
    Open(initialTab,app);
 }
 public void Open(int tab,DockApp app){
    if(Shell.NativeMode){
       if(tab==1)NativeTools.PrepareLibrary();
       else if(tab!=2||app==null||app.Key!="cw")NativeTools.PrepareApps();
    }
    if(tab!=3){CloseStartPreview();previewTarget=null;previewLabel=null;}
    FlushAppearance();demo=null;demoInk=null;displayHint=null;
    if(tab!=2||app!=null){editWidgetGlass=false;editCwLink=false;}
    if(tab==1)target=app;
    if(tab==2&&app!=null&&Widgets.IsButton(app.Key))selectedWidget=app.Key;
    page=tab;faces.Clear();content.Children.Clear();tabs.Children.Clear();
    string[] sections={"外观","图标","小组件","开始菜单"};
    for(int i=0;i<sections.Length;i++){
       int n=i;var text=T(sections[n],13,n==tab?Ink:Mute,n==tab);text.HorizontalAlignment=HorizontalAlignment.Center;
       var tile=Skin.Hit(text,delegate{
          if(n==2&&(editWidgetGlass||editCwLink)){editWidgetGlass=editCwLink=false;Open(2,null);}
          else if(page!=n)Open(n,target);
       },n==tab?"#FFFFFF":"#00FFFFFF",n==tab?"#FFFFFF":"#60FFFFFF",9);
       AutomationProperties.SetName(tile,sections[n]);
       if(n==tab)tile.Effect=Skin.Shadow(.13,4,1);tabs.Children.Add(tile);
    }
    if(tab==0)Appearance();else if(tab==1)IconsPage();else if(tab==2)WidgetsPage();else StartPage();
 }
 GlassPlate demo;
 readonly WidgetMaterial demoButtons=new WidgetMaterial();
 WidgetInk demoInk;
 Brush previewWallpaper;
 MacClock Face(bool date,int style,double size){
    var face=new MacClock(date,style){Width=size,Height=size};faces.Add(face);return face;
 }
 Brush Wallpaper(){
    if(previewWallpaper!=null)return previewWallpaper;
    if(Shell.StudioTesting)return previewWallpaper=Grad("#729FF1","#213BAA",35);
    var wallpaper=Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop","WallPaper","") as string;
    try{
      if(File.Exists(wallpaper)){
        var img=new BitmapImage();img.BeginInit();img.UriSource=new Uri(wallpaper);img.DecodePixelWidth=980;img.CacheOption=BitmapCacheOption.OnLoad;img.EndInit();img.Freeze();
        return previewWallpaper=new ImageBrush(img){Stretch=Stretch.UniformToFill,AlignmentY=AlignmentY.Bottom};
      }
    }catch{}
    return previewWallpaper=Grad("#729FF1","#213BAA",35);
 }
 void Demo(bool defaultButtons=false){
    var scene=new Grid{Height=96,Clip=new RectangleGeometry(new Rect(0,0,574,96),17,17),Background=Wallpaper()};
    var row=Row();row.HorizontalAlignment=HorizontalAlignment.Center;
    demo=new GlassPlate(13,true){Child=row,Height=54,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    demoInk=new WidgetInk(demo);
    Action<FrameworkElement> add=delegate(FrameworkElement icon){
      // WidgetMaterial owns the plate's effects, including during repaint.
      if(!(icon is GlassPlate))icon.Effect=Skin.Shadow(.30,3.5,1);
      row.Children.Add(icon);
    };
    add(Dock.Art(null,37));
    foreach(var app in Shell.apps.Take(4))add(Dock.Art(app,37));
    foreach(string key in defaultButtons?new[]{"up","control","cw"}:Widgets.Visible()){
       if(demoInk.Divider==null){
          var divider=demoInk.MakeDivider(.925);
          divider.Margin=new Thickness(10.08,0,10.08,0);row.Children.Add(divider);
       }
       var widget=Widgets.Create(key,37,demoInk,defaultButtons);
       add(widget);
       if(widget is MacClock)faces.Add((MacClock)widget);
    }
    scene.Children.Add(demo);content.Children.Add(scene);Paint();
 }
 bool painting,paintAgain;
 BitmapSource previewSample;
 string previewOptics;
 BitmapSource ArrangePreview(){
    // Match a 40-DIP Dock icon at the preview's 37-DIP size. Keep both ends
    // visible even when the user sets both the scale and the gap to maximum.
    var row=(StackPanel)demo.Child;
    double gap=Looks.data.spacing*37.0/40;
    var scale=new ScaleTransform(Looks.data.iconSize/40.0,Looks.data.iconSize/40.0);
    foreach(FrameworkElement icon in row.Children)
       if(icon!=demoInk.Divider){icon.Margin=new Thickness(gap*.5,0,gap*.5,0);icon.LayoutTransform=scale;}
    row.Measure(new Size(double.PositiveInfinity,54));
    demo.Width=row.DesiredSize.Width+2*6.25*37.0/40;
    double z=Math.Min(548/demo.Width,Math.Min(1.32,.68+.32*Looks.data.scale*.01));
    demo.LayoutTransform=new ScaleTransform(z,z);
    double shift=(12-Dock.BottomGap)*.85;
    demo.RenderTransform=new TranslateTransform(0,shift);
    // Use the same crop as the preview's wallpaper at every size and spacing.
    var preview=(Grid)demo.Parent;var visual=new DrawingVisual();
    using(var drawing=visual.RenderOpen()){
        drawing.DrawRectangle(preview.Background,null,new Rect((demo.Width-574/z)*.5,(54-96/z)*.5-shift/z,574/z,96/z));
    }
    var local=new RenderTargetBitmap((int)Math.Round(demo.Width*2),108,192,192,PixelFormats.Pbgra32);
    local.Render(visual);local.Freeze();
    return local;
 }
 async void Paint(bool layout=true){
    var target=demo;
    var f=Looks.Now;
    // Reuse the wallpaper crop until the row changes. Film, shadow and rim
    // respond immediately, even if the previous lens is still rendering.
    if(layout||previewSample==null){previewSample=ArrangePreview();previewOptics=null;}
    demo.BorderBrush=Glass.Rim(f);demo.Radius=f.radius*.9;demo.Effect=WidgetMaterial.Shadow(f);
    demo.FilmOpacity=Glass.Film(f,Looks.data.mode);
    PaintButtons();
    if(painting){paintAgain=true;return;}
    int mode=Looks.data.mode,width=(int)demo.Width;
    string key=String.Join("/",mode,f.radius,f.frost,f.highlight,f.refraction);
    if(previewOptics==key)return;
    painting=true;
    var local=previewSample;
    var finish=new Finish{radius=f.radius,frost=f.frost,highlight=f.highlight,refraction=f.refraction};
    var brush=await System.Threading.Tasks.Task.Run(()=>Glass.PaintLive(finish,mode,width,54,local,false));
    if(target==demo&&local==previewSample){target.Background=brush;previewOptics=key;}
    painting=false;
    if(paintAgain){paintAgain=false;if(demo!=null)Paint(false);}
 }
 void RefreshDisplayHint(){
    if(displayHint==null)return;
    displayHint.Text=Shell.DisplayHint();
    displayHint.ToolTip=displayHint.Text;
 }
 void Appearance(){
    Demo();
    var choices=new UniformGrid{Columns=3,Rows=1,Height=46,Margin=new Thickness(-4,7,-4,7)};
    for(int j=0;j<3;j++){
       int n=j;bool selected=Looks.data.mode==n;
       var row=new DockPanel{Margin=new Thickness(12,0,12,0)};
       var thumb=new Border{Width=34,Height=34,Margin=new Thickness(0,0,9,0),CornerRadius=new CornerRadius(11),Background=Grad(new[]{"#0BB6F7","#A1C2DA","#42E0CC"}[n],new[]{"#363CBE","#E7EAF4","#BA58E3"}[n],60)};
       thumb.Child=new Border{Width=22,Height=22,BorderThickness=new Thickness(1.2,.9,.65,.65),CornerRadius=new CornerRadius(8),BorderBrush=B("#C0FFFFFF"),Background=Grad(n==1?"#B3F7FCFF":"#6AF7FCFF",n==1?"#8AF4F8FF":"#0CFFFFFF",65)};
       row.Children.Add(thumb);
       if(selected)Right(row,Skin.Mark("\uE73E",13,Blue));
       row.Children.Add(T(new[]{"液态玻璃","雾面玻璃","极光玻璃"}[n],13,selected?Blue:Ink,true));
       var button=Skin.Hit(row,delegate{Looks.data.mode=n;Looks.data.ClampWidgetForMode();ApplyGlass();},selected?"#ECF4FF":"#FFFFFF","#E4EFFF",13);
       button.Margin=new Thickness(4,0,4,0);button.BorderBrush=B(selected?"#4C91FB":"#DFE6EF");button.BorderThickness=new Thickness(selected?1.5:.8);choices.Children.Add(button);
    }
    content.Children.Add(choices);
    var rows=new StackPanel();var panel=Card(rows);panel.Padding=new Thickness(19,4,19,4);content.Children.Add(panel);
    var f=Looks.Now;bool dense=Looks.data.mode==1;
    var screens=new DockPanel{Height=33};
    screens.Children.Add(new Border{Width=95,Child=T("显示屏幕",13,Ink,true)});
    foreach(bool primary in new[]{true,false}){
       bool selected=Looks.data.primaryOnly==primary;
       string title=primary?"仅主屏幕":"所有屏幕";
       var caption=T(title,12.5,selected?Blue:Mute,true);caption.HorizontalAlignment=HorizontalAlignment.Center;
       var option=Skin.Hit(caption,delegate{
          if(!selected){Shell.ChangeScreens(primary);Open(0,null);}
       },selected?"#E5EFFF":"#F2F5FA","#DCEBFF");
       option.Width=84;option.Height=28;option.Margin=new Thickness(0,0,7,0);
       AutomationProperties.SetName(option,title+(selected?"，已选中":""));screens.Children.Add(option);
    }
    displayHint=T("",12,Mute);displayHint.Margin=new Thickness(8,0,0,0);
    screens.Children.Add(displayHint);rows.Children.Add(screens);RefreshDisplayHint();
    Slider(rows,"整体大小",Looks.data.scale,Looks.MinScale,Looks.MaxScale,v=>Looks.data.scale=v,"%",QueueLayout);
    Slider(rows,"图标大小",Looks.data.iconSize,Looks.MinIconSize,Looks.MaxIconSize,v=>Looks.data.iconSize=v," px",QueueLayout);
    Slider(rows,"图标间距",Looks.data.spacing,2,26,v=>Looks.data.spacing=v," px",QueueLayout);
    Slider(rows,"距屏幕底部",Dock.BottomGap,0,24,v=>Looks.data.bottomGap=v," px",QueueLayout);
    rows.Children.Add(new Border{Height=1,Background=B("#E9EDF4"),Margin=new Thickness(0,3,0,3)});
    Slider(rows,"不透明度",f.opacity,dense?45:0,100,v=>f.opacity=v);
    Slider(rows,"雾化程度",f.frost,dense?72:0,100,v=>f.frost=v);
    Slider(rows,"边缘折射",f.refraction,0,100,v=>f.refraction=v);
    Slider(rows,"镜面高光",f.highlight,0,100,v=>f.highlight=v);
    Slider(rows,"投影强度",f.shadow,0,100,v=>f.shadow=v);
    Slider(rows,"圆角半径",f.radius,6,30,v=>f.radius=v," px");
    AppearanceFooter();
 }
 DispatcherTimer appearanceTimer;
 void PaintButtons(){
    if(demo!=null)demoButtons.Apply(demo,((Panel)demo.Child).Children.OfType<GlassPlate>(),37d/40);
 }
 void FlushAppearance(bool repaint=false){
    if(appearanceTimer==null||!appearanceTimer.IsEnabled)return;
    appearanceTimer.Stop();
    if(glassPending)PublishGlass(false);
    if(editWidgetGlass){
       foreach(var d in Shell.views)d.CoatButtons();
       PaintButtons();
    }else{
       foreach(var d in Shell.views)d.Coat();
       if(repaint&&demo!=null)Paint(layoutPending);
    }
    layoutPending=false;
 }
 void QueueLayout(){layoutPending=true;QueueAppearance(false);}
 void QueueAppearance(bool glass=true){
    if(glass)glassEditing=glassPending=true;
    if(appearanceTimer==null){
       appearanceTimer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
       appearanceTimer.Tick+=delegate{FlushAppearance(true);};
    }
    if(!appearanceTimer.IsEnabled)appearanceTimer.Start();
 }
 void Slider(StackPanel rows,string name,int initial,int min,int max,Action<int> setter,string unit="%",Action changed=null,bool compact=false){
   // Fit ten aligned controls above the footer in the fixed-height appearance tab.
   var row=new DockPanel{Height=page==0?23.5:26};
   var label=T(name,13);label.Width=compact?67:95;row.Children.Add(label);
   var value=T("",12.5,Mute,true);value.Width=compact?46:59;value.TextAlignment=TextAlignment.Right;Right(row,value);
   var track=new Grid{Background=Brushes.Transparent,Cursor=Cursors.Hand,Focusable=true};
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
      if(n!=x){x=n;setter(n);if(changed!=null)changed();else QueueAppearance();}
   };
   Action slide=delegate{change(min+(int)Math.Round((Mouse.GetPosition(track).X-8.5)/Math.Max(1,track.ActualWidth-17)*(max-min)));};
   track.SizeChanged+=delegate{change(x);};
   track.MouseLeftButtonDown+=delegate{track.Focus();track.CaptureMouse();slide();if(!track.IsMouseCaptured)SaveAppearance(changed==null);};
   track.MouseMove+=delegate{if(track.IsMouseCaptured)slide();};
   track.MouseLeftButtonUp+=delegate{if(track.IsMouseCaptured){slide();track.ReleaseMouseCapture();}};
   track.LostMouseCapture+=delegate{SaveAppearance(changed==null);};
   track.KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Left||e.Key==Key.Right){change(x+(e.Key==Key.Right?1:-1));SaveAppearance(changed==null);e.Handled=true;}};
   row.Children.Add(track);rows.Children.Add(row);
 }
 void AppearanceFooter(){
    var foot=new DockPanel{Margin=new Thickness(4,6,1,0)};
    Right(foot,Button("还原材质",delegate{int n=Looks.data.mode;Looks.data.styles[n]=Looks.Preset(n);ApplyGlass();},false,"\uE777"));
    var reset=Button("还原布局",delegate{
       Looks.data.ResetLayout();Looks.Update();Open(0,null);
    });
    reset.ToolTip="还原大小、间距、底部位置、分隔线和右侧按钮顺序";
    reset.Margin=new Thickness(0,0,8,0);Right(foot,reset);
    var sep=Row();sep.Children.Add(new Border{Width=65,Child=T("分隔线",13,Ink,true)});
    foreach(bool? light in new bool?[]{null,false,true}){
       string name=light==null?"自动":light.Value?"白色":"黑色";
       bool selected=Looks.data.whiteDivider==light;
       var cell=Row();cell.HorizontalAlignment=HorizontalAlignment.Center;
       Brush dot=light==null?(Brush)Grad("#151C28","#FFFFFF",20):light.Value?Brushes.White:Brushes.Black;
       cell.Children.Add(new Border{Width=12,Height=12,CornerRadius=new CornerRadius(6),Background=dot,BorderThickness=new Thickness(.8),BorderBrush=B("#A5B1C5"),Margin=new Thickness(0,0,7,0)});
       cell.Children.Add(T(name,12.5,selected?Blue:Mute,true));
       var opt=Skin.Hit(cell,delegate{
           Looks.data.whiteDivider=light;Looks.Apply();Open(0,null);
       },selected?"#E0EBFF":"#FFFFFF","#E7EFFB",9);
       if(light==null)opt.ToolTip="深色背景用白色，浅色背景用黑色。默认按钮同步变色。";
       AutomationProperties.SetName(opt,"分隔线"+name);
       opt.Width=76;opt.Height=33;opt.Margin=new Thickness(0,0,6,0);sep.Children.Add(opt);
    }
    foot.Children.Add(sep);content.Children.Add(foot);
 }
 string selectedWidget;
 void WidgetsPage(){
    if(editCwLink){CwSettingsPage();return;}
    if(editWidgetGlass){WidgetGlassPage();return;}
    Demo();
    var ids=Widgets.Keys().ToList();
    if(!ids.Contains(selectedWidget))selectedWidget=ids[0];
    var title=new DockPanel{Margin=new Thickness(2,10,2,5)};
    Right(title,Button("默认按钮玻璃",WidgetGlassPage,false,"\uE790"));
    title.Children.Add(T("Dock 小组件",15,Ink,true));content.Children.Add(title);
    var strip=Row();
    var scroll=new ScrollViewer{Content=strip,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,
       HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,Height=119};
    scroll.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e){
       scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-Math.Sign(e.Delta)*94);e.Handled=true;
    };
    content.Children.Add(scroll);
    foreach(string id in ids){
       bool chosen=id==selectedWidget,enabled=Widgets.Enabled(id);
       var layout=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
       var art=Widgets.Theme(id);
       FrameworkElement icon;
       var entry=TrayPin.Resolve(id);
       if(id=="cw")icon=QuotaStyle.Preview(Looks.data.quotaStyle,34);
       else if(art!=null)icon=AppArtwork.WidgetTheme(art,34);
       else if(id=="clock"||id=="date")icon=Face(id=="date",id=="date"?Looks.data.date:Looks.data.clock,34);
       else if(entry!=null&&entry.Icon!=null)icon=AppArtwork.TrayGlyph(entry.PopupImage??entry.Icon,34,B(Ink));
       else icon=AppArtwork.WidgetGlyph(id,29,Skin.Brush(Ink));
       icon.HorizontalAlignment=HorizontalAlignment.Center;icon.Opacity=enabled?1:.45;
       layout.Children.Add(new Grid{Height=36,Children={icon}});
       var label=T(Widgets.Name(id),12,chosen?Blue:Ink,chosen);
       label.TextAlignment=TextAlignment.Center;label.Margin=new Thickness(2,2,2,5);layout.Children.Add(label);
       var toggle=Skin.Hit(new EllipseStub(enabled),delegate{
          selectedWidget=id;Widgets.Enable(id,!enabled);Open(2,null);
       },enabled?Blue:"#BFC7D1",enabled?"#0F5CCC":"#A6AFBC",12);
       toggle.Width=39;toggle.Height=22;
       toggle.ToolTip=(enabled?"隐藏":"显示")+Widgets.Name(id);
       AutomationProperties.SetName(toggle,Widgets.Name(id)+(enabled?"，已开启":"，已关闭"));
       layout.Children.Add(toggle);
       var choice=Skin.Hit(layout,delegate{selectedWidget=id;Open(2,null);},chosen?"#E6F1FF":"#FFFFFF","#EFF6FE",13);
       choice.ToolTip=Widgets.Name(id);AutomationProperties.SetName(choice,Widgets.Name(id));
       choice.Width=87;
       choice.Height=98;choice.Margin=new Thickness(0,0,8,0);
       choice.BorderThickness=new Thickness(chosen?1.5:.8);choice.BorderBrush=B(chosen?"#4D94FC":"#E0E6EF");
       strip.Children.Add(choice);
       if(chosen)choice.Loaded+=delegate{choice.BringIntoView();};
    }
    string key=selectedWidget;
    if(key=="cw"){QuotaChoices();CodexPanel();return;}
    bool follow=Widgets.Follow(key),available=Widgets.Theme(key)!=null;
    var prefs=new StackPanel{Margin=new Thickness(16,12,16,12)};
    var line=new DockPanel{Height=33};
    Right(line,Button("选取主题图标",delegate{
        var item=TrayPin.Resolve(key);
        Open(1,new DockApp{Key=key,Name=Widgets.Name(key),Icon=item==null?null:item.Icon});
    },false,"\uE790"));
    var name=T(Widgets.Name(key),14,Ink,true);name.Width=130;line.Children.Add(name);
    var choices=Row();
    foreach(bool themed in new[]{false,true}){
       bool active=follow==themed;
       string caption=themed?"跟随主题":Widgets.IsDynamic(key)?"默认动态":
           (key=="up"||key=="control")?"默认玻璃":"默认图标";
       var label=T(caption,12.5,active?Blue:Mute,true);label.HorizontalAlignment=HorizontalAlignment.Center;
       var mode=Skin.Hit(label,delegate{
          if(!active){Looks.data.widgetThemes[key]=themed;Looks.Update();Open(2,null);}
       },active?"#E5EFFF":"#F2F5FA","#DCEBFF");
       mode.Width=96;mode.Height=31;mode.Margin=new Thickness(0,0,7,0);AutomationProperties.SetName(mode,caption);
       choices.Children.Add(mode);
    }
    line.Children.Add(choices);prefs.Children.Add(line);
    string note=follow?(available?(Widgets.IsDynamic(key)?"当前使用静态主题图标。选择默认动态可恢复实时显示。":"主题图标铺满圆角底板，随主题切换。"):
       "主题中没有匹配的图标，暂用默认样式。可单独选取一枚。"):
       Widgets.IsDynamic(key)?"使用实时数据。切换到主题图标后，将显示静态图片。":
       (key=="up"||key=="control")?"玻璃按钮随分隔线切换浅色或深色图形，可在「外观」中设置。":
       "单色图标与分隔线同色，可在「外观」中设置自动、黑色或白色。";
    var hint=T(note,12,Mute);hint.Margin=new Thickness(0,8,0,0);prefs.Children.Add(hint);
    content.Children.Add(Card(prefs));
    if(key!="date"&&key!="clock")return;
    bool date=key=="date";var names=date?MacClock.DateNames:MacClock.ClockNames;
    var header=T(date?"日历样式":"时钟样式",14,Ink,true);header.Margin=new Thickness(2,13,0,8);content.Children.Add(header);
    var facesRow=new UniformGrid{Rows=1,Columns=names.Length,Margin=new Thickness(-4,0,-4,0)};
    for(int i=0;i<names.Length;i++){
       int n=i;bool selected=(!follow||!available)&&n==(date?Looks.data.date:Looks.data.clock);
       var layout=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
       var face=Face(date,n,50);face.Effect=Skin.Shadow(.2,6,2);layout.Children.Add(face);
       var text=T(names[n],12,selected?Blue:Ink,selected);text.HorizontalAlignment=HorizontalAlignment.Center;text.Margin=new Thickness(0,8,0,0);layout.Children.Add(text);
       var choice=Skin.Hit(layout,delegate{
          Looks.data.widgetThemes[key]=false;
          if(date)Looks.data.date=n;else Looks.data.clock=n;Looks.Update();Open(2,null);
       },selected?"#E6F1FF":"#FFFFFF","#EFF6FE",15);
       choice.BorderBrush=B(selected?"#4D94FC":"#E0E6EF");choice.BorderThickness=new Thickness(selected?1.5:.8);choice.Height=97;choice.Margin=new Thickness(4,0,4,0);facesRow.Children.Add(choice);
    }
    content.Children.Add(facesRow);
 }
 void CodexPanel(){
    if(Shell.NativeMode)QuotaFace.ReadForPanel();
    var panel=new StackPanel{Margin=new Thickness(16,13,16,13)};
    var card=Card(panel);card.Margin=new Thickness(0,11,0,0);
    var line=new DockPanel{Height=33};
    var details=T("",12,Mute);details.Margin=new Thickness(0,8,0,0);
    panel.Children.Add(line);panel.Children.Add(details);
    Action refresh=delegate{
       line.Children.Clear();
       Right(line,CwInfo());
       var cw=Button(CwLink.Configured?"CW 已连接":"CW 令牌链接",delegate{editCwLink=true;Open(2,null);},false,"\uE71B");
       cw.ToolTip="设置 CW 令牌链接";
       cw.Margin=new Thickness(8,0,0,0);
       Right(line,cw);
       if(QuotaFace.Busy){
          if(QuotaFace.SigningIn)Right(line,Button("取消登录",QuotaFace.Pause));
       }else if(Looks.data.codexBound){
          Right(line,Button("解除绑定",delegate{QuotaFace.Run("logout");}));
          if(Widgets.Enabled("cw")){
             var update=Button("刷新用量",delegate{QuotaFace.Run("read");},true);
             update.Margin=new Thickness(0,0,8,0);Right(line,update);
          }
       }else{
          Right(line,Button(Widgets.Enabled("cw")?"登录并绑定":"开启并登录",delegate{
             if(!Widgets.Enabled("cw")){Widgets.Enable("cw",true);Open(2,null);}
             QuotaFace.Run("login");
          },true,"\uE8A7"));
       }
       var state=T(QuotaFace.Status,13,Ink,true);state.ToolTip=QuotaFace.Status;
       line.Children.Add(state);details.Text=QuotaFace.Summary;details.ToolTip=details.Text;
    };
    var pulse=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    pulse.Tick+=delegate{QuotaFace.SyncQuotaCache();};
    card.Loaded+=delegate{QuotaFace.Changed+=refresh;refresh();if(Shell.NativeMode)pulse.Start();};
    card.Unloaded+=delegate{pulse.Stop();QuotaFace.Changed-=refresh;};
    content.Children.Add(card);
 }
}
