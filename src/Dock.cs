using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Shapes;
using Screen=System.Windows.Forms.Screen;
using P=System.Windows.Shapes.Path;

public partial class Dock:Window {
 static SolidColorBrush Ink(string h){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(h));}
 static DropShadowEffect Shade(double blur,double depth,double alpha){
    return new DropShadowEffect{BlurRadius=blur,ShadowDepth=depth,Direction=270,Color=Color.FromRgb(12,12,13),Opacity=alpha};
 }
 public readonly Screen screen;
 double sw,sh,k=1,total,baseW;
 const double pad=6.25,boardH=60,side=40,hoverGrowth=.46,hoverLift=2;
 internal static int BottomGap { get{return Math.Max(0,Math.Min(24,Looks.data.bottomGap));} }
 double gap {get{return BottomGap;}}
 internal static IntPtr SettingsHandle {
    get{return options!=null&&options.IsVisible?new WindowInteropHelper(options).Handle:IntPtr.Zero;}
 }
 double pitch {get{return side+Looks.data.spacing;}}
 readonly LiveLens lens;
 const string reporter="tray:cwusagereporter";
 PreviewShelf shelf;
 QuickPanel quick;
 Canvas canvas=new Canvas();
 GlassPlate plate=new GlassPlate(14,true);
 Border separator;
 class Tile{
    public Border slot;public FrameworkElement icon;public double start,pitch,weight,velocity;public bool grow;
    public TranslateTransform offset=new TranslateTransform();
    public ScaleTransform zoom=new ScaleTransform();
    public TranslateTransform lift=new TranslateTransform();
    public DockApp app;public Border dot;public string right;public Action click;
 }
 List<Tile> tiles=new List<Tile>();
 List<MacClock> clocks=new List<MacClock>();
 string signature;bool animating;int ticks;TimeSpan previousFrame;
 public Dock(Screen s){
    screen=s;lens=new LiveLens(plate);shelf=new PreviewShelf(this);quick=new QuickPanel(this);WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;
    ShowInTaskbar=false;Topmost=true;ShowActivated=false;Background=Brushes.Transparent;
    Title="SunnyDock · "+s.DeviceName;
    Content=canvas;Width=360;Height=104;Left=-4000;Top=-4000;
    SourceInitialized+=delegate{Shell.InitWindow(this,s.Primary);};
    MouseRightButtonUp+=delegate(object o,MouseButtonEventArgs e){if(!e.Handled)Menu(null);};
    MouseEnter+=delegate{Animate();};MouseMove+=delegate{Animate();};MouseLeave+=delegate{Animate();};
    AllowDrop=true;
    DragOver+=delegate(object o,DragEventArgs e){e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Link:DragDropEffects.None;e.Handled=true;};
    Drop+=delegate(object o,DragEventArgs e){
       var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths==null)return;
       foreach(var p in paths.Take(16))DockApps.PinFile(p);Shell.Refresh();
    };
    Closed+=delegate{if(animating)CompositionTarget.Rendering-=Frame;};
 }
 public void Position(){
    double dpi=PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;
    var b=screen.Bounds;sw=b.Width/dpi;sh=b.Height/dpi;
    Width=Math.Min(sw,(baseW+116)*k);Height=104*k;
    Left=b.Left/dpi+(sw-Width)/2;Top=b.Bottom/dpi-Height;
 }
 internal string DescribeArea(){
    var live=Screen.FromHandle(new WindowInteropHelper(this).Handle);
    var dpi=PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M22;
    return live.DeviceName+" scale="+Looks.data.scale+" gap="+gap+" target="+Math.Ceiling((boardH+gap)*k*dpi)+" actual="+(live.Bounds.Bottom-live.WorkingArea.Bottom);
 }
 void ApplyScale(){
    if(baseW<1||sw<1)return;
    total=pad;
    foreach(var tile in tiles){
        tile.start=total;
        tile.pitch=tile.click==null?22.5:tile.icon.Width+Looks.data.spacing;
        if(double.IsNaN(tile.pitch))tile.pitch=pitch;
        tile.slot.Width=tile.pitch;total+=tile.pitch;
    }
    baseW=total+pad;
    // Use the available horizontal space before limiting the user's scale.
    // LayoutZoom reduces the hover spread as the Dock approaches the edges.
    double fit=Math.Min((sw-8)/(baseW+12),(sh*.5-2)/(boardH+gap));
    var next=Math.Min(Math.Max(Looks.MinScale,Math.Min(Looks.MaxScale,Looks.data.scale))*.01,fit);
    if(Math.Abs(k-next)>.0001){quick.Dismiss();shelf.Dismiss();}
    k=next;Position();
    // The enlarged hover hitbox is not part of the work area reservation.
    var source=PresentationSource.FromVisual(this);
    DockWorkArea.Publish(new WindowInteropHelper(this).Handle,
        (int)Math.Ceiling((boardH+gap)*k*source.CompositionTarget.TransformToDevice.M22));
    canvas.RenderTransform=new ScaleTransform(k,k);
    plate.Width=baseW;plate.Height=boardH;Canvas.SetTop(plate,104-gap-boardH);
    Canvas.SetLeft(plate,(Width/k-baseW)/2);
    foreach(var t in tiles){Canvas.SetLeft(t.slot,(Width/k-baseW)/2+t.start);Canvas.SetTop(t.slot,104-gap-boardH);}
 }
 internal double LensScale {get{return k;}}
 public void Coat(){
    ApplyScale();
    if(separator!=null)separator.Background=Ink(Looks.data.whiteDivider?"#AFFFFFFF":"#AA000000");
    lens.PaintDock(baseW,boardH);
 }
 static new FrameworkElement Icon(ImageSource src,double size,string name){
    if(src==null)return new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size*.26),Background=Ink("#E6F2F6FC"),Child=new TextBlock{Text=name.Substring(0,Math.Min(name.Length,2)),Foreground=Ink("#253455"),FontFamily=new FontFamily("Segoe UI"),FontSize=size*.44,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center}};
    var img=new Image{Source=src,Width=size,Height=size,Stretch=Stretch.Uniform};
    RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);return img;
 }
 internal static FrameworkElement Art(DockApp a,double size){
    string key=a==null?"win":a.Key;
    var art=IconStore.Get(key);
    return AppArtwork.Create(key,art??(a==null?null:a.Icon),size,Looks.data.frames,
        art!=null||String.Equals(key,Shell.Exe,StringComparison.OrdinalIgnoreCase));
 }
 static FrameworkElement Glyph(string kind){return kind=="win"?Art(null,side):AppArtwork.Create(kind,null,kind=="up"?16:28,false,false);}
 Tile Add(FrameworkElement child,double pitch,string text,Action action,bool grow){
    var t=new Tile{start=total,pitch=pitch,icon=child,grow=grow,click=action};
    total+=pitch;
    var box=new Grid{Background=Brushes.Transparent};
    child.VerticalAlignment=VerticalAlignment.Center;child.HorizontalAlignment=HorizontalAlignment.Center;
    child.Margin=new Thickness(0);child.RenderTransformOrigin=new Point(.5,1);
    var tx=new TransformGroup();tx.Children.Add(t.zoom);tx.Children.Add(t.lift);child.RenderTransform=tx;
    child.Effect=Shade(grow?3.9:1.8,grow?1.15:.65,grow?.31:.26);
    box.Children.Add(child);
    if(action==null)child.Effect=null;
    t.slot=new Border{Width=pitch,Height=boardH,RenderTransform=t.offset,Child=box};
    if(action!=null){
       t.slot.Cursor=Cursors.Hand;t.slot.ToolTip=text;
       ToolTipService.SetInitialShowDelay(t.slot,520);ToolTipService.SetPlacement(t.slot,PlacementMode.Top);
    }
    tiles.Add(t);canvas.Children.Add(t.slot);
    return t;
 }
 void Divider(){separator=new Border{Width=.56,Height=32,CornerRadius=new CornerRadius(.28),IsHitTestVisible=false};Add(separator,22.5,"",null,false);}
 static FrameworkElement PlateIcon(FrameworkElement icon,double size){
    icon.HorizontalAlignment=HorizontalAlignment.Center;icon.VerticalAlignment=VerticalAlignment.Center;
    return new GlassPlate(10.5*size/side,false){Width=size,Height=size,Child=icon};
 }
 static void SelectTray(string key,bool right){
    if(key=="cw")key=reporter;
    var entry=Shell.tray.FirstOrDefault(a=>a.Key==key)??DockTray.Hidden.FirstOrDefault(a=>a.Key==key);
    if(entry!=null)entry.Click(right);
 }
 Tile AddCw(){
    // WPF supplies the system click count on button down. Defer activation
    // to Bind's normal click commit, so dragging never opens the reporter.
    bool twice=false;
    var tile=Add(PlateIcon(new QuotaFace{Width=36,Height=36},side),pitch,"CW · 双击打开",delegate{
       var entry=Shell.tray.FirstOrDefault(a=>a.Key==reporter)??DockTray.Hidden.FirstOrDefault(a=>a.Key==reporter);
       if(!DockTray.NotifyCw(entry,twice)&&entry!=null&&!twice)entry.Click(false);
    },true);
    tile.slot.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
       twice=e.ClickCount%2==0;
    };
    return tile;
 }
 void BuildRight(){
    var ids=new List<string>{"up"};
    foreach(var item in Shell.tray){
       string id=item.Key==reporter?"cw":item.Key;
       if(!String.IsNullOrEmpty(id)&&!ids.Contains(id))ids.Add(id);
    }
    ids.AddRange(new[]{"control","clock","date"});
    if(!ids.Contains("cw"))ids.Add("cw");
    var order=Looks.data.rightOrder??new List<string>();
    foreach(string key in order.Where(ids.Contains).Concat(ids).Distinct()){
       Tile tile=null;
       if(key=="control"||key=="up"){
          var custom=IconStore.Get(key);
          var glyph=custom==null?Glyph(key):Icon(custom,28,key);
          if(key=="up")tile=Add(PlateIcon(glyph,side),pitch,"显示隐藏的图标",HiddenIcons,true);
          else{
             tile=Add(PlateIcon(glyph,side),pitch,null,delegate{quick.Toggle(tile.slot);},true);
             tile.slot.MouseEnter+=delegate{if(pressed==null)quick.Hover(tile.slot);};
             tile.slot.MouseLeave+=delegate{quick.Leave();};
          }
       }else if(key=="date"||key=="clock"){
          bool date=key=="date";
          var face=new MacClock(date,date?Looks.data.date:Looks.data.clock){Width=side,Height=side};
          clocks.Add(face);tile=Add(face,pitch,null,delegate{Shell.Keys(78);},true);
       }else{
          if(key=="cw")tile=AddCw();
          else{
             var entry=Shell.tray.First(i=>i.Key==key);
             var art=IconStore.Get(entry.Key)??entry.Icon;
             tile=Add(PlateIcon(Icon(art,23,entry.Name??""),32),42,entry.Name,delegate{SelectTray(key,false);},true);
          }
          tile.slot.MouseRightButtonUp+=delegate(object o,MouseButtonEventArgs e){e.Handled=true;SelectTray(key,true);};
       }
       var glassTile=tile.icon as GlassPlate;
       if(glassTile!=null)glassTile.UseLight(plate,key=="up"&&IconStore.Get("up")==null,
           key=="cw"||key=="up"||key=="control");
       tile.right=key;Bind(tile);
    }
 }
 internal void ToggleStart(){
    if(!IsVisible)return;
    quick.Dismiss();shelf.Dismiss();
    if(overflow!=null)overflow.IsOpen=false;
    if(commands!=null)commands.IsOpen=false;
    // Account for the fully raised Start icon, even when the mouse press
    // has already begun to collapse the magnification.
    double rise=Math.Max(0,side*hoverGrowth+hoverLift-(boardH-side)/2);
    SunnyStart.Toggle(this,plate.PointToScreen(new Point(0,-rise-5)).Y);
 }
 public void Populate(){
   if(pressed!=null)return;
   string id=Looks.revision+"|"+string.Join("|",Shell.apps.Select(a=>a.Key))+"#"+string.Join("|",Shell.tray.Select(a=>a.Key+(a.Icon==null?"0":"1")));
   if(id!=signature){
     shelf.Dismiss();quick.Dismiss();signature=id;canvas.Children.Clear();tiles.Clear();clocks.Clear();total=pad;
     canvas.Children.Add(plate);
     var start=Add(Glyph("win"),pitch,"开始",ToggleStart,true);
     System.Windows.Automation.AutomationProperties.SetName(start.slot,"开始");
     Bind(start,false);
     foreach(var app in Shell.apps){
        var t=Add(Art(app,side),pitch,app.Name,delegate{},true);
        t.app=app;Bind(t);
        t.dot=new Border{Height=2.25,Width=2.25,IsHitTestVisible=false,Background=Ink("#FF080808"),CornerRadius=new CornerRadius(2),VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,2.1)};
        ((Grid)t.slot.Child).Children.Add(t.dot);
        t.slot.MouseRightButtonUp+=delegate(object o,MouseButtonEventArgs e){e.Handled=true;shelf.Dismiss();Menu(t.app);};
        t.slot.MouseUp+=delegate(object o,MouseButtonEventArgs e){if(e.ChangedButton==MouseButton.Middle)t.app.NewInstance();};
     }
     Divider();
     BuildRight();
     baseW=total+pad;Coat();
     if(IsMouseOver)Animate();
   }
   int index=0;
   foreach(var t in tiles)if(t.app!=null){
      t.app=Shell.apps[index++];t.dot.Visibility=t.app.Windows.Count>0?Visibility.Visible:Visibility.Hidden;
      ToolTipService.SetIsEnabled(t.slot,t.app.Windows.Count==0);
      t.dot.Opacity=t.app.Active?1:.95;
   }
 }
 bool fullCandidate;
 int stableFrames;
 public void Tick(){
   bool candidate=Shell.Full(screen);
   if(candidate!=fullCandidate){fullCandidate=candidate;stableFrames=1;}
   else if(stableFrames<2)stableFrames++;
   if(stableFrames>=2 && candidate==IsVisible){
      if(candidate)Hide();else Show();
      Shell.Log(candidate?"Dock entered fullscreen mode":"Dock returned from fullscreen mode");
   }
   if(++ticks%3==1){

    foreach(var c in clocks){c.InvalidateVisual();var tile=tiles.Find(t=>t.icon==c);if(tile!=null)tile.slot.ToolTip=DateTime.Now.ToString("M月d日 dddd  HH:mm:ss");}
   }
 }
 void Animate(){if(!dragging&&!animating&&SystemParameters.ClientAreaAnimation){previousFrame=TimeSpan.Zero;animating=true;CompositionTarget.Rendering+=Frame;}}
 // sunny-touch 1.1.0 magnifier(): cosine weights, cumulative push, stretch and lift.
 void Frame(object sender,EventArgs e){
    if(dragging){animating=false;CompositionTarget.Rendering-=Frame;return;}
    double x=Mouse.GetPosition(canvas).X-(Width/k-baseW)/2;
    bool on=IsMouseOver&&Mouse.LeftButton==MouseButtonState.Released;
    var time=((RenderingEventArgs)e).RenderingTime;
    if(time==previousFrame)return;
    double dt=previousFrame==TimeSpan.Zero?1d/120:Math.Min(.045,Math.Max(0,(time-previousFrame).TotalSeconds));
    previousFrame=time;
    if(!LayoutZoom(x,on,dt)){animating=false;CompositionTarget.Rendering-=Frame;}
 }
 bool LayoutZoom(double x,bool on,double dt){
    double sum=0;bool changed=false;
    foreach(var t in tiles){
       double dist=Math.Abs(t.start+t.pitch/2-x);
       double w=!on||t.slot.Cursor==null?0: .5+.5*Math.Cos(Math.Min(1,dist/(2.4*t.pitch))*Math.PI);
       // Analytic critically damped spring, independent of the monitor refresh rate.
       double freq=on?46:32,delta=t.weight-w,v=t.velocity+freq*delta,fall=Math.Exp(-freq*dt);
       if(Math.Abs(delta)>.00045||Math.Abs(t.velocity)>.025){
         changed=true;t.weight=Math.Max(0,Math.Min(1,w+(delta+v*dt)*fall));t.velocity=(t.velocity-freq*v*dt)*fall;
       }else{t.weight=w;t.velocity=0;}
       sum+=t.weight*(t.grow?side:12);
    }
    double gain=Math.Max(0,Math.Min(hoverGrowth,(Width/k-baseW-8)/Math.Max(1,sum)));
    double shift=-sum*gain/2;
    foreach(var t in tiles){
      double factor=t.weight*gain,extra=factor*(t.grow?side:12);
      t.offset.X=shift+extra*.5;t.lift.Y=-hoverLift*t.weight;
      t.zoom.ScaleX=t.zoom.ScaleY=1+factor*(t.grow?1:.45);shift+=extra;
    }
    plate.Width=baseW+sum*gain;Canvas.SetLeft(plate,(Width/k-plate.Width)/2);
    return changed;
 }
 public void Detail(string path){
    UpdateLayout();
    double band=boardH+12,span=baseW+12;
    var vis=new DrawingVisual();
    using(var dc=vis.RenderOpen()){
       var brush=new VisualBrush(canvas){ViewboxUnits=BrushMappingMode.Absolute,
          Viewbox=new Rect((Width/k-span)/2,104-gap-boardH-6,span,band),Stretch=Stretch.Fill};
       dc.DrawRectangle(brush,null,new Rect(0,0,span,band));
    }
    var bmp=new RenderTargetBitmap((int)Math.Ceiling(span*4),(int)band*4,384,384,PixelFormats.Pbgra32);
    bmp.Render(vis);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
    using(var file=File.Create(path))enc.Save(file);
 }
 public void Export(string path){
    UpdateLayout();
    var bmp=new RenderTargetBitmap((int)Math.Ceiling(Width*2),(int)Math.Ceiling(Height*2),192,192,PixelFormats.Pbgra32);
    bmp.Render(canvas);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
    using(var file=File.Create(path))enc.Save(file);
 }
}
