using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public partial class Settings {
 const int IconCount=14;
 int pageIndex,seriesIndex;
 string selectedSeries,filter="";
 UniformGrid gallery;
 TextBlock tip,count,empty;
 Border previous,next;
 List<DockTheme> library;
 List<DockDesign> designs;
 Dictionary<string,LocalStudio.Item> catalog;
 bool catalogLoading;
 string TargetKey {get{return target==null?"win":target.Key;}}
 string TargetName {get{return target==null?"开始":target.Name;}}
 static bool SameIcon(string a,string b){
    return String.Equals(LocalStudio.Canonical(a),LocalStudio.Canonical(b),StringComparison.OrdinalIgnoreCase);
 }
 static List<DockDesign> Available(DockTheme theme){
    if(theme==null||theme.Icons==null)return new List<DockDesign>();
    return LocalStudio.Matching(theme).Where(i=>!DynamicKey(i.Key)&&!String.IsNullOrWhiteSpace(i.Asset)).ToList();
 }
 bool FindIcon(DockDesign design,string term){
    if(term.Length==0||(design.Title??"").IndexOf(term,StringComparison.CurrentCultureIgnoreCase)>=0)return true;
    LocalStudio.Item item;
    return catalog.TryGetValue(LocalStudio.Canonical(design.Key),out item)&&
       item.Names.Any(n=>n.IndexOf(term,StringComparison.CurrentCultureIgnoreCase)>=0);
 }
 void AwaitCatalog(UniformGrid view){
    Shell.Later(250,delegate{
       if(!IsLoaded||page!=1||view!=gallery)return;
       if(StartCatalog.Ready)Open(1,target);
       else AwaitCatalog(view);
    });
 }
 static bool DynamicKey(string key){
    return String.Equals(key,"cw",StringComparison.OrdinalIgnoreCase)||
       (key??"").StartsWith(Widgets.Reporter,StringComparison.OrdinalIgnoreCase);
 }
 static string SeriesName(DockTheme series){return String.IsNullOrWhiteSpace(series.Name)?"未命名主题":series.Name;}
 void OpenWorkroom(){
    // The modeless editor may create a new series. On reactivation start
    // with the latest local save, even when a filter used to be active.
    seriesIndex=pageIndex=0;selectedSeries=null;filter="";
    try{LocalStudio.Show(TargetKey);}
    catch(Exception ex){MessageBox.Show(this,"无法打开主题工作室。\n"+ex.Message,"SunnyDock");}
 }
 void ApplyLocal(DockTheme series,string asset){
    string message;
    try{
       if(series==null){
          LocalStudio.Assign(TargetKey,asset);
          message=asset==null?"已恢复「"+TargetName+"」的原图":"已替换「"+TargetName+"」的图标";
       }else{
          int changed=LocalStudio.Apply(series);
          message=changed>0?"已应用整套主题，共匹配 "+changed+" 个图标":"没有匹配的图标，可点选单枚替换";
       }
    }catch(Exception ex){
       MessageBox.Show(this,"未能应用图标。\n"+ex.Message,"SunnyDock");return;
    }
    Open(1,target);
    tip.Text=message;tip.ToolTip=message;tip.Foreground=B(Blue);
 }
 void Targets(){
    var title=new DockPanel{Height=32};
    var toggle=Skin.Hit(new EllipseStub(Looks.data.frames),delegate{Looks.data.frames=!Looks.data.frames;Looks.Update();Open(1,target);},Looks.data.frames?Blue:"#C3CBD9",Looks.data.frames?"#0F5CCC":"#ABBACD",13);
    toggle.Width=40;toggle.Height=23;AutomationProperties.SetName(toggle,"图标边框");Right(title,toggle);
    var l=T("图标边框",13,Mute);l.Margin=new Thickness(0,0,9,0);Right(title,l);
    var label=Row();label.Children.Add(T("应用与托盘",15,Ink,true));
    var help=T("滚轮横向浏览",12,Mute);help.Margin=new Thickness(12,0,0,0);label.Children.Add(help);
    title.Children.Add(label);content.Children.Add(title);
    var strip=Row();
    var scroll=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=strip,Height=66};
    scroll.PreviewMouseWheel+=delegate(object o,MouseWheelEventArgs e){scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-Math.Sign(e.Delta)*104);e.Handled=true;};
    var all=new List<DockApp>{null};all.AddRange(Shell.apps.Where(a=>!DynamicKey(a.Key)));
    foreach(string key in new[]{"up","control","clock","date"})
       all.Add(new DockApp{Key=key,Name=Widgets.Name(key)});
    foreach(var entry in Shell.tray.Concat(DockTray.Hidden).Where(a=>!DynamicKey(a.Key)&&!String.IsNullOrEmpty(a.Key)))
       if(!all.Any(i=>i!=null&&i.Key==entry.Key))all.Add(new DockApp{Key=entry.Key,Name=entry.Name,Icon=entry.PopupImage??entry.Icon});
    if(target!=null&&!all.Any(a=>a!=null&&SameIcon(a.Key,target.Key)))all.Add(target);
    var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach(var a in all){
       string id=a==null?"win":a.Key;
       if(!seen.Add(LocalStudio.Canonical(id)))continue;
       bool selected=SameIcon(id,TargetKey);
       FrameworkElement glyph;
       bool widget=Widgets.IsButton(id);
       var theme=widget?IconStore.Get(id):id.StartsWith("tray:",StringComparison.OrdinalIgnoreCase)?Widgets.Theme(id):null;
       if(theme!=null)glyph=AppArtwork.WidgetTheme(theme,40);
       else if(id=="clock"||id=="date")glyph=Face(id=="date",id=="date"?Looks.data.date:Looks.data.clock,40);
       else if(id.StartsWith("tray:",StringComparison.OrdinalIgnoreCase)&&a.Icon!=null)
           glyph=AppArtwork.TrayGlyph(a.Icon,40,widget?B(Ink):null);
       else glyph=Dock.Art(a,40);
       var b=Skin.Hit(glyph,delegate{Open(1,a);},selected?"#DCEBFF":"#00FFFFFF","#E4ECF7",13);
       b.Width=b.Height=56;b.Margin=new Thickness(0,0,6,0);
       b.ToolTip=a==null?"开始":a.Name;AutomationProperties.SetName(b,b.ToolTip as string??"应用");
       if(selected){b.BorderBrush=B("#4A92FA");b.BorderThickness=new Thickness(1.5);b.Loaded+=delegate{b.BringIntoView();};}
       strip.Children.Add(b);
    }
    content.Children.Add(scroll);
    var actions=new DockPanel{Margin=new Thickness(0,7,0,16)};
    Right(actions,Button("打开主题工作室",OpenWorkroom,true,"\uE790"));
    if(LocalStudio.AssetFor(TargetKey)!=null&&!catalogLoading){
       var reset=Button("恢复原图",delegate{ApplyLocal(null,null);});reset.Margin=new Thickness(0,0,8,0);Right(actions,reset);
    }
    var hint=T(TargetName,14,Ink,true);hint.Margin=new Thickness(3,0,6,0);hint.ToolTip=TargetName;
    actions.Children.Add(hint);content.Children.Add(actions);
 }
 void IconsPage(){
    if(DynamicKey(TargetKey))target=null;
    catalogLoading=!StartCatalog.Ready;
    catalog=LocalStudio.Inventory().ToDictionary(i=>i.Id,StringComparer.OrdinalIgnoreCase);
    Targets();
    string error=null;
    try{library=LocalStudio.Themes().Where(t=>t!=null).ToList();}
    catch(Exception ex){error=ex.Message;library=new List<DockTheme>();}
    if(seriesIndex>=library.Count||library[seriesIndex].Name!=selectedSeries)
       seriesIndex=selectedSeries==null?0:Math.Max(0,library.FindIndex(t=>t.Name==selectedSeries));
    var selected=library.ElementAtOrDefault(seriesIndex);
    selectedSeries=selected==null?null:selected.Name;
    designs=catalogLoading?new List<DockDesign>():Available(selected)
       .OrderByDescending(i=>SameIcon(i.Key,TargetKey)).ToList();
    var main=new StackPanel();
    var card=Card(main);card.Padding=new Thickness(15,14,15,13);content.Children.Add(card);
    var tools=new DockPanel{Height=33};
    var apply=Button("应用整套",delegate{ApplyLocal(selected,null);},false,"\uE73E");
    apply.ToolTip="只替换主题中匹配的应用和托盘图标";
    Enabled(apply,designs.Count>0);Right(tools,apply);
    var search=new TextBox{FontSize=13,BorderThickness=new Thickness(0),Background=Brushes.Transparent,VerticalContentAlignment=VerticalAlignment.Center,Text=filter,Foreground=B(Ink)};
    AutomationProperties.SetName(search,"搜索本系列的图标");
    var input=new Grid();var placeholder=T("搜索图标",12,Mute);placeholder.IsHitTestVisible=false;
    placeholder.Visibility=filter.Length==0?Visibility.Visible:Visibility.Collapsed;
    input.Children.Add(placeholder);input.Children.Add(search);
    search.TextChanged+=delegate{
       filter=search.Text;placeholder.Visibility=filter.Length==0?Visibility.Visible:Visibility.Collapsed;
       pageIndex=0;ShowPage();
    };
    var sbox=new DockPanel();var glass=Skin.Mark("\uE721",13,Mute);glass.Width=26;sbox.Children.Add(glass);sbox.Children.Add(input);
    Right(tools,new Border{Width=138,Margin=new Thickness(10,0,10,0),Background=B("#F0F4F9"),CornerRadius=new CornerRadius(9),Padding=new Thickness(2,0,6,0),Child=sbox});
    var drop=new DockPanel();Right(drop,Skin.Mark("\uE70D",11,Blue));
    string name=selected==null?"暂无主题":SeriesName(selected);
    drop.Children.Add(T(name,12.5,Blue,true));
    Border button=null;
    button=Skin.Hit(drop,delegate{Choose(button);},"#ECF3FF","#DEEAFE",9);
    button.Width=172;button.Padding=new Thickness(10,0,9,0);button.ToolTip=name;
    AutomationProperties.SetName(button,"选择本机主题系列");Enabled(button,library.Count>0&&!catalogLoading);Right(tools,button);
    tools.Children.Add(T("本机主题",15,Ink,true));main.Children.Add(tools);
    var area=new Grid{Height=168,Margin=new Thickness(-4,13,-4,10)};
    gallery=new UniformGrid{Columns=7,Rows=2};
    empty=T("",13,Mute);empty.HorizontalAlignment=HorizontalAlignment.Center;
    area.Children.Add(gallery);area.Children.Add(empty);main.Children.Add(area);
    var nav=new DockPanel{Height=33};
    previous=Button("",delegate{pageIndex--;ShowPage();},false,"\uE76B");
    next=Button("",delegate{pageIndex++;ShowPage();},false,"\uE76C");
    previous.Padding=next.Padding=new Thickness(10,0,3,0);
    AutomationProperties.SetName(previous,"上一页");AutomationProperties.SetName(next,"下一页");
    count=T("",12,Mute);count.Margin=new Thickness(11,0,11,0);
    Right(nav,next);Right(nav,count);Right(nav,previous);
    tip=T("",12,Mute);tip.Margin=new Thickness(0,0,8,0);nav.Children.Add(tip);main.Children.Add(nav);
    ShowPage();
    if(catalogLoading)AwaitCatalog(gallery);
    if(error!=null){empty.Text="无法读取本机主题";empty.ToolTip=error;}
    var note=T("主题只改变 SunnyDock 内的图标。右侧按钮可在「小组件」中分别设置是否跟随主题。",12,Mute);
    note.Margin=new Thickness(4,11,0,0);content.Children.Add(note);
 }
 void Choose(Border anchor){
    var stack=new StackPanel();
    var pop=new Popup{Child=new Border{Background=Brushes.White,CornerRadius=new CornerRadius(13),Padding=new Thickness(6),Child=new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=252,Width=220},Margin=new Thickness(10),Effect=Skin.Shadow(.25,12)},AllowsTransparency=true,PlacementTarget=anchor,Placement=PlacementMode.Bottom,StaysOpen=false};
    for(int i=0;i<library.Count;i++){
       int index=i;var series=library[i];bool active=index==seriesIndex;
       var row=new DockPanel{Margin=new Thickness(10,0,8,0)};
       Right(row,T(Available(series).Count+" 枚",12,Mute));
       var label=T(SeriesName(series),13,active?Blue:Ink,active);label.Margin=new Thickness(0,0,8,0);row.Children.Add(label);
       var opt=Skin.Hit(row,delegate{
          pop.IsOpen=false;seriesIndex=index;selectedSeries=series.Name;filter="";pageIndex=0;Open(1,target);
       },active?"#ECF3FF":"#00FFFFFF","#EAF2FF",7);opt.Height=34;opt.ToolTip=SeriesName(series);stack.Children.Add(opt);
    }
    pop.IsOpen=true;
 }
 static void Enabled(FrameworkElement action,bool active){action.IsEnabled=active;action.Opacity=active?1:.42;}
 void ShowPage(){
    gallery.Children.Clear();tip.Foreground=B(Mute);tip.ToolTip=null;
    string term=filter.Trim();
    var icons=designs.Where(i=>FindIcon(i,term)).ToList();
    int pages=(icons.Count+IconCount-1)/IconCount;
    pageIndex=Math.Max(0,Math.Min(pageIndex,pages-1));
    count.Text=pages==0?"0 / 0":(pageIndex+1)+" / "+pages;
    Enabled(previous,pageIndex>0);Enabled(next,pageIndex+1<pages);
    empty.Visibility=pages==0?Visibility.Visible:Visibility.Collapsed;
    empty.Text=catalogLoading?"正在读取本机应用和图标…":
        library.Count==0?"在主题工作室生成图标并保存，主题会显示在这里。":
        designs.Count==0?"这个系列暂时没有匹配本机应用的图标":"没有找到匹配的图标";
    tip.Text=designs.Count==0?"图标保存在本机":icons.Count+" 枚图标   ·   点选单枚替换「"+TargetName+"」";
    string current=LocalStudio.AssetFor(TargetKey);
    foreach(var design in icons.Skip(pageIndex*IconCount).Take(IconCount)){
       var args=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
       BitmapSource source=null;
       try{source=LocalStudio.Thumb(design.Asset);}catch{}
       if(source!=null){
          var image=new Image{Width=45,Height=45,Source=source,Stretch=Stretch.Uniform,Effect=Skin.Shadow(.17,3,1)};
          RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);args.Children.Add(image);
       }else{
          var missing=Skin.Mark("\uE711",15,Mute);missing.Height=45;args.Children.Add(missing);
       }
       string name=String.IsNullOrWhiteSpace(design.Title)?"未命名":design.Title;
       bool applied=String.Equals(current,design.Asset,StringComparison.OrdinalIgnoreCase);
       var caption=T(name,11.5,applied?Blue:Ink,applied);caption.TextAlignment=TextAlignment.Center;caption.Margin=new Thickness(3,5,3,0);
       args.Children.Add(caption);
       var box=Skin.Hit(args,delegate{ApplyLocal(null,design.Asset);},applied?"#E8F1FF":"#00FFFFFF","#E9F2FF",12);
       box.Margin=new Thickness(2);Enabled(box,source!=null);
       box.ToolTip=source==null?"未找到本机图标文件":"将「"+name+"」用于「"+TargetName+"」";
       AutomationProperties.SetName(box,name);gallery.Children.Add(box);
    }
 }
 class EllipseStub:Border{
    public EllipseStub(bool on){Width=Height=17;Margin=new Thickness(3,0,3,0);CornerRadius=new CornerRadius(9);Background=Brushes.White;HorizontalAlignment=on?HorizontalAlignment.Right:HorizontalAlignment.Left;Effect=Skin.Shadow(.22,3,1);}
 }
}
