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
 const double pad=6.25,boardH=60,side=40,windowH=112,hoverGrowth=.46,hoverLift=2;
 static double IconSize {get{return Looks.data.iconSize;}}
 readonly ScaleTransform iconScale=new ScaleTransform();
 readonly ScaleTransform canvasScale=new ScaleTransform();
 internal static int BottomGap { get{return Math.Max(0,Math.Min(24,Looks.data.bottomGap));} }
 double gap {get{return BottomGap;}}
 internal static IntPtr SettingsHandle {
    get{return options!=null&&options.IsVisible?new WindowInteropHelper(options).Handle:IntPtr.Zero;}
 }
 internal static IntPtr ListedSettingsHandle {
    get{return options!=null&&options.Leaving?IntPtr.Zero:SettingsHandle;}
 }
 double pitch {get{return IconSize+Looks.data.spacing;}}
 readonly LiveLens lens;
 PreviewShelf shelf;
 QuickPanel quick;
 Canvas canvas=new Canvas();
 GlassPlate plate=new GlassPlate(14,true);
 readonly Border plateLayer=new Border{RenderTransformOrigin=new Point(.5,.5)};
 readonly ScaleTransform stretch=new ScaleTransform();
 BitmapCache boardCache=new BitmapCache();
 BitmapCache glyphCache=new BitmapCache();
 readonly WidgetInk ink;
 readonly WidgetMaterial buttonGlass=new WidgetMaterial();
 class Tile{
    public Border glyphLayer;
    public Border slot;public FrameworkElement icon;public double start,pitch,weight,velocity;public bool grow;
    public TranslateTransform offset=new TranslateTransform();
    public readonly MatrixTransform magnifier=new MatrixTransform();
    double scale=1,lift;
    public void Magnify(double size,double y){
        // The cached glyph scales around its bottom centre, then rises.
        // A single change keeps the transform tree quiet on distant tiles.
        if(scale==size&&lift==y)return;
        scale=size;lift=y;
        magnifier.Matrix=new Matrix(size,0,0,size,0,y);
    }
    public DockApp app;public Border dot;public string right,artKey;public Action click;
 }
 List<Tile> tiles=new List<Tile>();
 List<Tile> clocks=new List<Tile>();
 string signature,frameSignature;bool animating;TimeSpan previousFrame;
 long clockSecond=-1;
 public Dock(Screen s){
    screen=s;lens=new LiveLens(plate,canvas);ink=new WidgetInk(plate);shelf=new PreviewShelf(this);quick=new QuickPanel(this);WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;
    ShowInTaskbar=false;Topmost=true;ShowActivated=false;Background=Brushes.Transparent;
    Title="SunnyDock · "+s.DeviceName;
    plateLayer.Child=plate;plateLayer.RenderTransform=stretch;plateLayer.CacheMode=boardCache;
    canvas.RenderTransform=canvasScale;
    Content=canvas;Width=360;Height=windowH;Left=-4000;Top=-4000;
    SourceInitialized+=delegate{Shell.InitWindow(this,s.Primary);};
    MouseRightButtonUp+=delegate(object o,MouseButtonEventArgs e){if(!e.Handled)Menu(null);};
    MouseEnter+=delegate{Animate();};MouseMove+=delegate{Animate();};MouseLeave+=delegate{Animate();};
    BindDrops();
    Closed+=delegate{
        FinishMotion();
        StopHover();
        if(overflow!=null)overflow.IsOpen=false;
        if(commands!=null)commands.IsOpen=false;
    };
 }
 public void Position(){
    double dpi=PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;
    var b=screen.Bounds;sw=b.Width/dpi;sh=b.Height/dpi;
    Width=Math.Min(sw,(baseW+144)*k);Height=windowH*k;
    Left=b.Left/dpi+(sw-Width)/2;Top=b.Bottom/dpi-Height;
 }
 internal string DescribeArea(){
    var live=Screen.FromHandle(new WindowInteropHelper(this).Handle);
    var dpi=PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M22;
    return live.DeviceName+" scale="+Looks.data.scale+" gap="+gap+" target="+Math.Ceiling((boardH+gap)*k*dpi)+" actual="+(live.Bounds.Bottom-live.WorkingArea.Bottom);
 }
 void ApplyScale(){
    if(baseW<1||sw<1)return;
    if(iconScale.ScaleX!=IconSize/side)iconScale.ScaleX=iconScale.ScaleY=IconSize/side;
    total=pad;
    foreach(var tile in tiles){
        tile.start=total;
        tile.pitch=tile.click==null?22.5:pitch;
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
    if(canvasScale.ScaleX!=k)canvasScale.ScaleX=canvasScale.ScaleY=k;
    // Cache the finished material, including its shadow. Keep a bounded
    // texture even on very wide monitors, and leave room for magnification.
    double resolution=k*source.CompositionTarget.TransformToDevice.M11;
    SetCacheScale(Math.Min(4096.0/(baseW+32),Math.Max(1,Math.Min(3,resolution))),
        Math.Min(4,Math.Max(1,Math.Ceiling(resolution*1.4*2)/2)));
    stretch.ScaleX=1;
    plate.Width=baseW;plate.Height=boardH;Canvas.SetTop(plateLayer,windowH-gap-boardH);
    Canvas.SetLeft(plateLayer,(Width/k-baseW)/2);
    foreach(var t in tiles){Canvas.SetLeft(t.slot,(Width/k-baseW)/2+t.start);Canvas.SetTop(t.slot,windowH-gap-boardH);}
 }
 internal double LensScale {get{return k;}}
 public void Coat(){
    FinishMotion();
    ApplyScale();
    lens.PaintDock(baseW,boardH);
    CoatButtons();
    ink.Refresh();
 }
 internal void CoatButtons(){
    buttonGlass.Apply(plate,tiles.Select(t=>t.icon).OfType<GlassPlate>(),1);
 }
 static new FrameworkElement Icon(ImageSource src,double size,string name){
    if(src==null)return new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size*.26),Background=Ink("#E6F2F6FC"),Child=new TextBlock{Text=name.Substring(0,Math.Min(name.Length,2)),Foreground=Ink("#253455"),FontFamily=new FontFamily("Segoe UI"),FontSize=size*.44,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center}};
    var img=new Image{Source=src,Width=size,Height=size,Stretch=Stretch.Uniform};
    RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);return img;
 }
 internal static FrameworkElement Art(DockApp a,double size){
    if(a!=null&&a.Program!=null)return a.Program.Icon(size);
    string key=a==null?"win":a.Key;
    var art=IconStore.Get(key);
    return AppArtwork.Create(key,art??(a==null?null:a.Icon),size,Looks.data.frames,
        art!=null||String.Equals(key,Shell.Exe,StringComparison.OrdinalIgnoreCase));
 }
 Tile Add(FrameworkElement child,double pitch,string text,Action action,bool grow){
    var t=new Tile{start=total,pitch=pitch,icon=child,grow=grow,click=action};
    total+=pitch;
    var box=new Grid{Background=Brushes.Transparent};
    child.VerticalAlignment=VerticalAlignment.Center;child.HorizontalAlignment=HorizontalAlignment.Center;
    child.Margin=new Thickness(0);
    if(grow)child.LayoutTransform=iconScale;
    if(action!=null)child.Effect=Shade(grow?3.9:1.8,grow?1.15:.65,grow?.31:.26);
    // Transform the cache as a unit. Scaling the source inside it would
    // force re-rasterization of the icon and its shadow on every frame.
    t.glyphLayer=new Border{Child=child,HorizontalAlignment=HorizontalAlignment.Center,
        VerticalAlignment=VerticalAlignment.Center,RenderTransformOrigin=new Point(.5,1),
        RenderTransform=t.magnifier,CacheMode=grow?glyphCache:null};
    box.Children.Add(t.glyphLayer);
    t.slot=new Border{Width=pitch,Height=boardH,RenderTransform=t.offset,Child=box};
    if(action!=null){
       t.slot.Cursor=Cursors.Hand;t.slot.ToolTip=text;
       ToolTipService.SetInitialShowDelay(t.slot,520);ToolTipService.SetPlacement(t.slot,PlacementMode.Top);
    }
    tiles.Add(t);canvas.Children.Add(t.slot);
    return t;
 }
 static void SelectTray(string key,bool right){
    var entry=TrayPin.Resolve(key);
    if(entry!=null)entry.Click(right);
 }
 void BuildRight(){
    ink.Quota=null;ink.Divider=null;
    foreach(string key in Widgets.Visible()){
       if(ink.Divider==null)Add(ink.MakeDivider(1),22.5,"",null,false);
       Tile tile=null;
       var face=Widgets.Create(key,side,ink);
       if(key=="control"||key=="up"){
          if(key=="up")tile=Add(face,pitch,"显示隐藏的图标",HiddenIcons,true);
          else{
             tile=Add(face,pitch,null,delegate{quick.Toggle(tile.slot);},true);
             tile.slot.MouseEnter+=delegate{if(pressed==null)quick.Hover(tile.slot);};
             tile.slot.MouseLeave+=delegate{quick.Leave();};
          }
       }else if(key=="date"||key=="clock"){
          tile=Add(face,pitch,Widgets.Name(key),delegate{NativeCalendar.Toggle(key=="date");},true);
          if(face is MacClock)clocks.Add(tile);
       }else if(key=="cw"){
          tile=Add(face,pitch,"Codex 用量 · 点击管理账号",delegate{Configure(2,new DockApp{Key="cw"});},true);
       }else{
          tile=Add(face,pitch,Widgets.Name(key),delegate{SelectTray(key,false);},true);
          tile.slot.MouseRightButtonUp+=delegate(object o,MouseButtonEventArgs e){e.Handled=true;TrayMenu(key);};
       }
       System.Windows.Automation.AutomationProperties.SetName(tile.slot,Widgets.Name(key));
       tile.right=key;Bind(tile);
    }
 }
 internal double StartTop {
    get{
       double rise=Math.Max(0,IconSize*hoverGrowth+hoverLift-(boardH-IconSize)/2);
       return plate.PointToScreen(new Point(0,-rise-5)).Y;
    }
 }
 internal bool CanSampleEdges {
    get{return IsVisible&&!IsMouseOver&&!animating&&!minimizing&&motion==null&&pressed==null&&!shelf.IsOpen&&!quick.IsOpen&&
        (overflow==null||!overflow.IsOpen)&&(commands==null||!commands.IsOpen)&&!SunnyStart.IsOpen;}
 }
 void DismissPanels(){
    quick.Dismiss();shelf.Dismiss();
    if(overflow!=null)overflow.IsOpen=false;
    if(commands!=null)commands.IsOpen=false;
 }
 internal void ToggleStart(){
    if(!IsVisible)return;
    DismissPanels();
    // Account for the fully raised Start icon, even when the mouse press
    // has already begun to collapse the magnification.
    SunnyStart.Toggle(this,StartTop);
 }
 void AddApplication(DockApp app,string artKey){
    var t=Add(Art(app,side),pitch,app.Name,delegate{},true);
    t.app=app;t.artKey=artKey;Bind(t);
    t.dot=new Border{Height=2.25,Width=2.25,IsHitTestVisible=false,Background=Ink("#FF080808"),CornerRadius=new CornerRadius(2),VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,2.1)};
    ((Grid)t.slot.Child).Children.Add(t.dot);
    t.slot.MouseRightButtonUp+=delegate(object o,MouseButtonEventArgs e){e.Handled=true;shelf.Dismiss();Menu(t.app);};
    t.slot.MouseUp+=delegate(object o,MouseButtonEventArgs e){if(e.ChangedButton==MouseButton.Middle)t.app.NewInstance();};
 }
 // Keep surviving visuals attached to the canvas. Detaching them throws
 // away the cached glyph, its shadow, and the material on every widget.
 void SyncApplications(string[] art){
    var previous=tiles;
    var remaining=previous.Where(t=>t.app!=null).ToDictionary(t=>t.artKey);
    tiles=new List<Tile>{previous[0]};
    total=pad+previous[0].pitch;
    for(int i=0;i<art.Length;i++){
        Tile t;
        var app=Shell.apps[i];
        if(!remaining.TryGetValue(art[i],out t)){AddApplication(app,art[i]);continue;}
        remaining.Remove(art[i]);
        t.app=app;t.slot.ToolTip=app.Name;
        tiles.Add(t);total+=t.pitch;
    }
    foreach(var old in remaining.Values)canvas.Children.Remove(old.slot);
    foreach(var t in previous.Skip(1).Where(t=>t.app==null)){tiles.Add(t);total+=t.pitch;}
 }
 internal bool PopulatePending {get;private set;}
 public void Populate(){
   PopulatePending=pressed!=null;
   if(PopulatePending)return;
   var art=Shell.apps.Select(a=>a.Key+"="+LocalStudio.AssetFor(a.Key)+(a.Program==null?"":"/"+a.Program.Id)).ToArray();
   string frame=Looks.revision+"#"+string.Join("|",Shell.tray.Where(t=>!LocalStudio.Reporter(t.Key)&&!LocalStudio.Reporter(t.Name)&&
       Widgets.Enabled(t.Key)&&!Widgets.IsWallpaper(t.Key)&&!TrayPin.Pinned(t.PinKey)).Select(a=>a.Key+(a.Icon==null?"0":"1")))+
       "#"+TrayPin.Signature();
   string id=string.Join("|",art);
   bool reuse=frame==frameSignature;
   if(!reuse||id!=signature){
     var before=CaptureMotion();
     shelf.Dismiss();quick.Dismiss();
     if(reuse)SyncApplications(art);
     else{
        canvas.Children.Clear();tiles.Clear();clocks.Clear();clockSecond=-1;total=pad;
        canvas.Children.Add(plateLayer);
        var start=Add(Art(null,side),pitch,"开始",ToggleStart,true);
        System.Windows.Automation.AutomationProperties.SetName(start.slot,"开始");
        Bind(start,false);
        for(int i=0;i<art.Length;i++)AddApplication(Shell.apps[i],art[i]);
        BuildRight();
     }
     frameSignature=frame;signature=id;
     baseW=total+pad;
     ApplyScale();
     BeginMotion(before);
     lens.PaintDock(baseW,boardH,motion!=null,reuse);
     if(!reuse)CoatButtons();
     ink.Refresh();
     if(IsMouseOver||tiles.Any(t=>t.weight>0))Animate();
   }
   int index=0;
   foreach(var t in tiles)if(t.app!=null){
      t.app=Shell.apps[index++];
      bool showTip=t.app.Windows.Count==0;
      var visibility=showTip?Visibility.Hidden:Visibility.Visible;
      double opacity=t.app.Active?1:.95;
      if(t.dot.Visibility!=visibility)t.dot.Visibility=visibility;
      if(ToolTipService.GetIsEnabled(t.slot)!=showTip)ToolTipService.SetIsEnabled(t.slot,showTip);
      if(t.dot.Opacity!=opacity)t.dot.Opacity=opacity;
   }
 }
 bool fullCandidate;
 int stableFrames;
 public void Tick(){
   CheckMotion(Environment.TickCount);
   bool candidate=Shell.Full(screen);
   if(candidate!=fullCandidate){fullCandidate=candidate;stableFrames=1;}
   else if(stableFrames<2)stableFrames++;
   if(stableFrames>=2 && candidate==IsVisible){
      if(candidate)Hide();else Show();
      Shell.Log(candidate?"Dock entered fullscreen mode":"Dock returned from fullscreen mode");
   }
   if(!IsVisible||clocks.Count==0)return;
   var now=DateTime.Now;
   long second=now.Ticks/TimeSpan.TicksPerSecond;
   if(clockSecond==second)return;
   bool newDay=clockSecond<0||clockSecond/86400!=second/86400;
   clockSecond=second;
   string caption=now.ToString("M月d日 dddd  HH:mm:ss");
   foreach(var tile in clocks){
      if(tile.right=="clock"||newDay)tile.icon.InvalidateVisual();
      tile.slot.ToolTip=caption;
   }
 }
 int hoverStarted;
 double hoverX;
 bool hoverOn;
 void Animate(){
    if(dragging||animating||!IsVisible||!SystemParameters.ClientAreaAnimation)return;
    hoverStarted=Environment.TickCount;
    previousFrame=TimeSpan.Zero;animating=true;CompositionTarget.Rendering+=Frame;
 }
 void StopHover(){
    if(!animating)return;
    animating=false;CompositionTarget.Rendering-=Frame;
 }
 // The compositor can stop delivering frames when a layered window is
 // hidden or the display changes. Never wait forever for a final frame.
 void CheckMotion(int now){
    if(motion!=null&&(!IsVisible||unchecked((uint)(now-motion.started))>ExitMilliseconds+350))FinishMotion();
    if(!animating||dragging||pressed!=null)return;
    if(IsVisible&&unchecked((uint)(now-hoverStarted))<700)return;
    bool on=IsVisible&&IsMouseOver&&Mouse.LeftButton==MouseButtonState.Released;
    double x=on?Mouse.GetPosition(canvas).X-(Width/k-baseW)/2:0;
    LayoutZoom(x,on,0,true);
    StopHover();
 }
 // sunny-touch 1.1.0 magnifier(): cosine weights, cumulative push, stretch and lift.
 void Frame(object sender,EventArgs e){
    if(dragging){StopHover();return;}
    var time=((RenderingEventArgs)e).RenderingTime;
    if(time==previousFrame)return;
    bool on=IsMouseOver&&Mouse.LeftButton==MouseButtonState.Released;
    double x=on?Mouse.GetPosition(canvas).X-(Width/k-baseW)/2:0;
    if(on!=hoverOn||x!=hoverX){hoverX=x;hoverOn=on;hoverStarted=Environment.TickCount;}
    double dt=previousFrame==TimeSpan.Zero?1d/120:Math.Min(.045,Math.Max(0,(time-previousFrame).TotalSeconds));
    previousFrame=time;
    if(!LayoutZoom(x,on,dt))StopHover();
 }
 bool LayoutZoom(double x,bool on,double dt,bool settle=false){
    double sum=0;bool changed=false;
    double freq=on?46:32,fall=Math.Exp(-freq*dt),size=IconSize;
    foreach(var t in tiles){
       double w=0;
       if(on&&t.click!=null){
          double dist=Math.Abs(t.start+t.pitch/2-x),range=2.4*t.pitch;
          if(dist<range)w=.5+.5*Math.Cos(dist/range*Math.PI);
       }
       if(w==0&&t.weight==0&&t.velocity==0)continue;
       // Analytic critically damped spring, independent of the monitor refresh rate.
       double delta=t.weight-w,v=t.velocity+freq*delta;
       if(!settle&&(Math.Abs(delta)>.00045||Math.Abs(t.velocity)>.025)){
         changed=true;t.weight=Math.Max(0,Math.Min(1,w+(delta+v*dt)*fall));t.velocity=(t.velocity-freq*v*dt)*fall;
       }else{t.weight=w;t.velocity=0;}
       sum+=t.weight*(t.grow?size:12);
    }
    double gain=Math.Max(0,Math.Min(hoverGrowth,(Width/k-baseW-8)/Math.Max(1,sum)));
    double shift=-sum*gain/2;
    foreach(var t in tiles){
      double factor=t.weight*gain,extra=factor*(t.grow?size:12),offset=shift+extra*.5;
      if(t.offset.X!=offset)t.offset.X=offset;
      t.Magnify(1+factor*(t.grow?1:.45),-hoverLift*t.weight);
      shift+=extra;
    }
    // Keep layout and the screen-space centre fixed for the whole spring.
    double scale=1+sum*gain/baseW;
    if(stretch.ScaleX!=scale)stretch.ScaleX=scale;
    return changed;
 }
 public void Detail(string path){
    UpdateLayout();
    double band=boardH+12,span=baseW+12;
    var vis=new DrawingVisual();
    using(var dc=vis.RenderOpen()){
       var brush=new VisualBrush(canvas){ViewboxUnits=BrushMappingMode.Absolute,
          Viewbox=new Rect((Width/k-span)/2,windowH-gap-boardH-6,span,band),Stretch=Stretch.Fill};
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
