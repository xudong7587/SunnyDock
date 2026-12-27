using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using Item=LocalStudio.Item;
using Side=System.Windows.Controls.Dock;

public sealed partial class Workshop:Window {
    const string ink="#192135",muted="#657086",blue="#1164DF",surface="#F2F5FA",white="#FFFFFF";
    readonly TextBox find=Field("",1), title=Field("",1), style=Field("",3), detail=Field("",2);
    readonly TextBlock heading=Text("",20,ink,true),status=Text("",12,muted),total=Text("",12,muted);
    readonly StackPanel rows=new StackPanel();
    readonly UniformGrid choices=new UniformGrid{Rows=1,Columns=3};
    readonly Border previous=new Border(),chosen=new Border();
    readonly HashSet<string> batch=new HashSet<string>();
    readonly CheckBox reference=new CheckBox{Content="以原图为参考",IsChecked=true,VerticalAlignment=VerticalAlignment.Center,Foreground=B(muted)};
    readonly DispatcherTimer idle=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(520)};
    readonly TextBlock generate=Text("生成三款",13,white,true),service=Text("图像服务",12,blue,true);
    readonly TextBlock batchTitle=Text("",12,blue,true);
    DockTheme draft;
    List<Item> apps;
    Item current;
    DockDesign selection;
    CancellationTokenSource job;
    bool changing,closing;
    string filter="全部";
    StackPanel filters;
    Border activeRow;
    readonly Dictionary<string,Action> refreshRows=new Dictionary<string,Action>();
    static Brush B(string color){return Skin.Brush(color);}
    static TextBlock Text(string s,double z=13,string c=ink,bool b=false){return Skin.Label(s,z,c,b);}
    static StackPanel Row(){return new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};}
    static Border Surface(UIElement view,string bg=white,double r=14,int p=0){
        return new Border{Child=view,CornerRadius=new CornerRadius(r),Padding=new Thickness(p),Background=B(bg)};
    }
    static TextBox Field(string s,int lines){
        var box=new TextBox{Text=s,Background=Brushes.Transparent,BorderThickness=new Thickness(0),FontSize=13,
            TextWrapping=lines>1?TextWrapping.Wrap:TextWrapping.NoWrap,AcceptsReturn=lines>1,
            VerticalContentAlignment=lines>1?VerticalAlignment.Top:VerticalAlignment.Center,
            Padding=new Thickness(1),MaxLength=lines==3?2000:lines==2?300:80,Foreground=B(ink),
            VerticalScrollBarVisibility=lines>1?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden};
        return box;
    }
    static Border Edit(Control c,double h,string hint){
        c.ToolTip=hint;AutomationProperties.SetName(c,hint);
        var b=Surface(c,"#F4F6FA",10);b.BorderBrush=B("#E5EAF1");b.BorderThickness=new Thickness(1);
        b.Height=h;b.Padding=new Thickness(9,5,9,5);
        c.GotFocus+=delegate{b.BorderBrush=B("#6DADFF");};
        c.LostFocus+=delegate{b.BorderBrush=B("#E5EAF1");};return b;
    }
    static Border Cmd(string label,Action run,bool primary=false,TextBlock custom=null){
        var t=custom??Text(label,12.5,primary?white:blue,true);
        t.HorizontalAlignment=HorizontalAlignment.Center;
        var b=Skin.Hit(t,run,primary?blue:"#E9F1FF",primary?"#0A54BD":"#D7E8FF",10);
        b.Height=34;b.Padding=new Thickness(13,0,13,0);
        b.Margin=new Thickness(7,0,0,0);AutomationProperties.SetName(b,label);return b;
    }
    static void Add(DockPanel panel,FrameworkElement item,Side side){DockPanel.SetDock(item,side);panel.Children.Add(item);}
    static void Down(Panel root,FrameworkElement view,double gap){view.Margin=new Thickness(0,gap,0,0);root.Children.Add(view);}
    static Image Pic(ImageSource src,double size){
        var i=new Image{Source=src,Width=size,Height=size,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(i,BitmapScalingMode.HighQuality);return i;
    }
    static string Category(Item item){return item.Kind=="system"?"系统":item.Kind=="app"?"应用":"托盘";}
    public Workshop():this("win"){}
    public Workshop(string initial){
        Title="SunnyDock 主题工作室";Icon=Settings.Logo;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;WindowStyle=WindowStyle.None;AllowsTransparency=true;
        Background=Brushes.Transparent;ResizeMode=ResizeMode.NoResize;FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=13;
        double scale=Math.Min(1,Math.Min((SystemParameters.WorkArea.Width-4)/1000,(SystemParameters.WorkArea.Height-4)/694));
        Width=1000*scale;Height=694*scale;
        var layout=new DockPanel{Width=956,Height=650};
        var card=Surface(layout,surface,21,10);card.BorderBrush=Brushes.White;card.BorderThickness=new Thickness(1);
        card.Effect=Skin.Shadow(.2,18,4);card.Margin=new Thickness(11);
        Content=new Viewbox{Child=card};
        var header=new DockPanel{Height=55,Margin=new Thickness(14,0,10,6),Background=Brushes.Transparent};
        header.MouseLeftButtonDown+=delegate{if(Mouse.LeftButton==MouseButtonState.Pressed)DragMove();};
        Add(layout,header,Side.Top);
        var exit=Cmd("关闭",Close,false,Skin.Mark("\uE8BB",14,ink));exit.Width=38;exit.Padding=new Thickness(0);Add(header,exit,Side.Right);
        var min=Cmd("最小化",delegate{WindowState=WindowState.Minimized;},false,Skin.Mark("\uE921",14,ink));
        min.Width=38;min.Padding=new Thickness(0);Add(header,min,Side.Right);
        Add(header,Cmd("图像服务",Configure,false,service),Side.Right);
        Add(header,Pic(Icon,31),Side.Left);
        var name=Text("SunnyDock   主题工作室",17,ink,true);name.Margin=new Thickness(11,0,0,0);header.Children.Add(name);
        var sidebar=new DockPanel();
        var shell=Surface(sidebar,white,16,13);shell.Width=263;shell.Margin=new Thickness(0,0,10,0);
        Add(layout,shell,Side.Left);
        var small=new DockPanel{Height=30,Margin=new Thickness(1,0,0,9)};
        Add(small,total,Side.Right);small.Children.Add(Text("本机图标",15,ink,true));Add(sidebar,small,Side.Top);
        var search=new DockPanel();var glass=Skin.Mark("\uE721",14,muted);glass.Margin=new Thickness(11,0,6,0);
        Add(search,glass,Side.Left);var inner=new Grid();
        var placeholder=Text("搜索应用或托盘",12,muted);placeholder.IsHitTestVisible=false;
        inner.Children.Add(placeholder);inner.Children.Add(find);search.Children.Add(inner);
        var searchBar=Surface(search,surface,10);searchBar.Height=34;Add(sidebar,searchBar,Side.Top);
        filters=Row();filters.Margin=new Thickness(0,11,0,10);Add(sidebar,filters,Side.Top);
        var bar=new DockPanel{Margin=new Thickness(0,10,0,0)};
        Add(bar,Cmd("清空",delegate{batch.Clear();DrawList();}),Side.Right);
        Add(bar,Cmd("全选",delegate{foreach(var i in Results())batch.Add(i.Id);DrawList();}),Side.Right);
        bar.Children.Add(batchTitle);Add(sidebar,bar,Side.Bottom);
        sidebar.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        var main=new DockPanel();layout.Children.Add(main);
        var library=new DockPanel();
        Add(library,Cmd("应用整套",ApplyAll,true),Side.Right);Add(library,Cmd("保存主题",Save),Side.Right);
        Add(library,Cmd("系列 ▾",Library),Side.Right);
        var titleLabel=Text("主题",13,ink,true);titleLabel.Margin=new Thickness(2,0,11,0);Add(library,titleLabel,Side.Left);
        library.Children.Add(Edit(title,35,"输入主题名称，保存到本机"));var shelf=Surface(library,white,16,13);
        shelf.Margin=new Thickness(0,0,0,10);Add(main,shelf,Side.Top);
        var editor=new StackPanel();main.Children.Add(Surface(editor,white,16,20));
        var head=new DockPanel{Height=44};
        Add(head,Cmd("应用这枚",ApplyOne,true),Side.Right);Add(head,Cmd("恢复原图",Restore),Side.Right);
        previous.Width=chosen.Width=42;Add(head,previous,Side.Left);
        var arrow=Skin.Mark("\uE72A",14,muted);arrow.Margin=new Thickness(6,0,6,0);Add(head,arrow,Side.Left);Add(head,chosen,Side.Left);
        heading.Margin=new Thickness(12,0,4,0);head.Children.Add(heading);editor.Children.Add(head);
        choices.Height=164;Down(editor,choices,14);
        var styles=new DockPanel{Height=24};Add(styles,reference,Side.Right);styles.Children.Add(Text("全套风格",13,ink,true));Down(editor,styles,12);
        Down(editor,Edit(style,72,"全套图标的统一风格提示词"),5);
        Down(editor,Text("这枚图标的补充说明",13,ink,true),10);
        Down(editor,Edit(detail,52,"构图、配色或希望保留的图案"),6);
        var bottom=new DockPanel{Height=36};
        Add(bottom,Cmd("生成三款",Generate,true,generate),Side.Right);
        Add(bottom,Cmd("保存草稿",delegate{Persist();}),Side.Right);
        bottom.Children.Add(status);Down(editor,bottom,17);
        idle.Tick+=delegate{idle.Stop();Persist(false);};
        find.TextChanged+=delegate{placeholder.Visibility=find.Text.Length==0?Visibility.Visible:Visibility.Hidden;DrawList();};
        foreach(var f in new[]{style,title,detail})f.TextChanged+=delegate{if(!changing){idle.Stop();idle.Start();}};
        Closing+=delegate{closing=true;idle.Stop();if(job!=null)job.Cancel();Persist(false);};
        KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Escape)Close();else if(e.Key==Key.S&&Keyboard.Modifiers==ModifierKeys.Control)Save();};
        LoadDraft(LocalStudio.Draft(),initial);
        UpdateServiceLabel();
        Loaded+=delegate{if(activeRow!=null)activeRow.BringIntoView();};
    }
    void Say(string s,bool error=false){status.Text=s;status.ToolTip=s;status.Foreground=B(error?"#B34937":muted);}
    void LoadDraft(DockTheme theme,string initial=null){
        idle.Stop();changing=true;draft=theme;selection=null;
        title.Text=draft.Name??"";style.Text=String.IsNullOrEmpty(draft.Style)?"正面平视，保留应用的标志与配色。细腻玻璃层次、柔和边缘高光，透明背景。":draft.Style;
        changing=false;FocusTarget(initial??(current==null?"win":current.Id));
    }
    public void FocusTarget(string key){
        apps=LocalStudio.Inventory();
        var shown=new HashSet<string>(Shell.apps.Select(i=>i.Key));
        apps=apps.OrderBy(i=>i.Id=="win"?0:shown.Contains(i.Id)?1:i.Kind=="system"?2:i.Kind=="app"?3:4).ToList();
        foreach(var d in draft.Icons)if(apps.All(i=>i.Id!=d.Key))
            apps.Add(new Item{Id=d.Key,Name=d.Title,Kind=d.Key.StartsWith("tray:")?"hidden":"app",Source=LocalStudio.Thumb(d.Asset)});
        filter="全部";find.Text="";Select(apps.FirstOrDefault(i=>i.Id==key)??apps.First());DrawList();
        if(activeRow!=null)activeRow.BringIntoView();
        Say(draft.Icons.Count(i=>i.Asset!=null)+" 枚已选  ·  草稿自动保存在本机");
    }
    IEnumerable<Item> Results(){
        return apps.Where(i=>(filter=="全部"||Category(i)==filter)&&i.Name.IndexOf(find.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)>=0);
    }
    void DrawList(){
        if(apps==null)return;
        filters.Children.Clear();rows.Children.Clear();activeRow=null;refreshRows.Clear();
        foreach(var category in new[]{"全部","应用","托盘","系统"}){
            bool active=category==filter;
            var t=Text(category,12,active?blue:muted,true);t.HorizontalAlignment=HorizontalAlignment.Center;
            var tab=Skin.Hit(t,delegate{filter=category;DrawList();},active?"#E5F0FF":white,"#ECF4FF",9);
            tab.Width=58;tab.Height=29;filters.Children.Add(tab);
        }
        var matches=Results().ToList();total.Text=matches.Count+" / "+apps.Count;
        foreach(var item in matches){
            var line=new DockPanel{Margin=new Thickness(6,0,6,0)};
            var check=new CheckBox{IsChecked=batch.Contains(item.Id),VerticalAlignment=VerticalAlignment.Center,ToolTip="加入批量生成"};
            check.Click+=delegate{if(check.IsChecked==true)batch.Add(item.Id);else batch.Remove(item.Id);BatchText();};
            Add(line,check,Side.Left);
            var pic=AppArtwork.Create(item.Id,item.Source,27,false,false);pic.Margin=new Thickness(7,0,9,0);Add(line,pic,Side.Left);
            var tick=Skin.Mark("\uE73E",11,blue);Add(line,tick,Side.Right);
            var label=Text(item.Name,12.5,item==current?blue:ink,item==current);label.Margin=new Thickness(0,0,4,0);line.Children.Add(label);
            var hit=Skin.Hit(line,delegate{Select(item);},white,"#F0F6FF",10);
            hit.Height=41;hit.ToolTip=item.Name;rows.Children.Add(hit);
            Action update=delegate{
                bool selected=item==current;
                hit.Background=B(selected?"#E9F2FF":white);
                label.Foreground=B(selected?blue:ink);label.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
                tick.Visibility=draft.Icons.Any(d=>d.Key==item.Id&&d.Asset!=null)?Visibility.Visible:Visibility.Collapsed;
                if(selected)activeRow=hit;
            };
            hit.MouseLeave+=delegate{update();};
            refreshRows[item.Id]=update;update();
        }
        if(matches.Count==0)Down(rows,Text("没有匹配的图标",13,muted),10);
        BatchText();
    }
    void BatchText(){
        batchTitle.Text=batch.Count==0?"批量选择":"已选 "+batch.Count+" 枚";
        generate.Text=job!=null?"停止生成":batch.Count>0?"生成 "+batch.Count+" 组":"生成三款";
    }

    DockDesign Design(Item item){
        var d=draft.Icons.FirstOrDefault(i=>i.Key==item.Id);
        if(d==null){d=new DockDesign{Key=item.Id,Title=item.Name};draft.Icons.Add(d);}
        return d;
    }
    void Capture(){
        draft.Name=title.Text.Trim();draft.Style=style.Text.Trim();
        if(selection!=null)selection.Description=detail.Text;
    }
    void Select(Item item){
        var old=current;
        Capture();current=item;selection=Design(item);heading.Text=item.Name;heading.ToolTip=item.Name;
        Action refresh;if(old!=null&&refreshRows.TryGetValue(old.Id,out refresh))refresh();
        changing=true;detail.Text=selection.Description??"";changing=false;
        previous.Child=AppArtwork.Create(item.Id,item.Source,42,false,false);previous.ToolTip="原始图标";
        ShowOptions();
    }
    // The imported selections were encoded as 256 px WebP and then PNG.
    // Compare premultiplied samples so fully transparent pixels don't affect the result.
    static byte[] Sample(string asset){
        var src=LocalStudio.Thumb(asset);if(src==null)return null;
        var pix=new FormatConvertedBitmap(src,PixelFormats.Pbgra32,null,0);
        int w=pix.PixelWidth,h=pix.PixelHeight,l=w,r=0,t=h,b=0;
        byte[] data=new byte[w*h*4];pix.CopyPixels(data,4*w,0);
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            if(data[(y*w+x)*4+3]<105)continue;
            l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x);b=Math.Max(b,y);
        }
        if(l>=r||t>=b)return null;
        var result=new byte[32*32*4];
        for(int y=0;y<32;y++)for(int x=0;x<32;x++)for(int c=0;c<4;c++){
            int sum=0;
            for(int j=0;j<3;j++)for(int i=0;i<3;i++){
                int u=l+(6*x+2*i+1)*(r-l+1)/192,v=t+(6*y+2*j+1)*(b-t+1)/192;
                sum+=data[(v*w+u)*4+c];
            }
            result[(y*32+x)*4+c]=(byte)(sum/9);
        }
        return result;
    }
    static int SelectedIndex(DockDesign d){
        if(d.Options==null||String.IsNullOrEmpty(d.Asset))return -1;
        int exact=Array.IndexOf(d.Options,d.Asset);if(exact>=0||!d.Asset.StartsWith("sync-"))return exact;
        try{
            var a=Sample(d.Asset);if(a==null)return -1;
            double best=24*24;
            for(int i=0;i<d.Options.Length;i++){
                var b=Sample(d.Options[i]);if(b==null||b.Length!=a.Length)continue;
                double err=0;for(int j=0;j<a.Length;j++)err+=(a[j]-b[j])*(a[j]-b[j]);
                err/=a.Length;if(err<best){best=err;exact=i;}
            }
        }catch{return -1;}
        return exact;
    }
    void ShowOptions(){
        Action refresh;if(refreshRows.TryGetValue(current.Id,out refresh))refresh();
        int option=SelectedIndex(selection);
        heading.Text=current.Name+(option<0&&!String.IsNullOrEmpty(selection.Asset)?"  ·  保留已选图":"");
        chosen.Child=Pic(LocalStudio.Thumb(selection.Asset)??LocalStudio.Original(current),42);chosen.ToolTip="草稿中选定的图标";
        choices.Children.Clear();
        for(int index=0;index<3;index++){
            int n=index;
            string asset=(selection.Options??new string[0]).ElementAtOrDefault(n);
            bool selected=asset!=null&&n==option;
            var body=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            var img=LocalStudio.Thumb(asset);
            if(img!=null){
                var pic=Pic(img,119);pic.Effect=Skin.Shadow(.17,6,2);body.Children.Add(pic);
            }else{
                var icon=Skin.Mark("\uE8B9",26,"#9CACBF");icon.Height=98;body.Children.Add(icon);
            }
            var caption=Text(selected?"✓  已选入主题":asset==null?"待生成":"方案 "+(n+1),12,selected?blue:muted,selected);
            caption.HorizontalAlignment=HorizontalAlignment.Center;Down(body,caption,5);
            var tile=Skin.Hit(body,delegate{
                if(asset==null)return;
                selection.Asset=asset;Persist(false);ShowOptions();Say("已选方案 "+(n+1)+"，点「应用这枚」更新 Dock");
            },selected?"#E7F2FF":"#F2F5F9","#E6F0FF",15);
            tile.Margin=new Thickness(n==0?0:5,0,n==2?0:5,0);tile.IsEnabled=img!=null;
            if(selected){tile.BorderBrush=B("#438FFD");tile.BorderThickness=new Thickness(1.6);}
            choices.Children.Add(tile);
        }
    }
    void Guard(Action run){try{run();}catch(Exception e){Say(e.Message,true);}}
    void Persist(bool report=true){
        Guard(delegate{Capture();LocalStudio.Save(draft,false);if(report)Say("草稿已保存到本机");});
    }
    void ApplyOne(){
        Guard(delegate{
            if(selection.Asset==null){Say("请先选一枚图标",true);return;}
            LocalStudio.Assign(current.Id,selection.Asset);Persist(false);Say("已应用到 "+current.Name);
        });
    }
    void Restore(){
        Guard(delegate{
            LocalStudio.Assign(current.Id,null);selection.Asset=null;ShowOptions();Persist(false);Say("已恢复原图，保留三个候选");
        });
    }
    void ApplyAll(){
        Guard(delegate{Capture();int n=LocalStudio.Apply(draft);Persist(false);Say(n==0?"还没有选定图标":"已在本机应用 "+n+" 枚图标");});
    }
    void Save(){
        Guard(delegate{
            Capture();
            if(LocalStudio.Themes().Any(t=>t.Name==draft.Name)&&
                MessageBox.Show(this,"更新本机主题「"+draft.Name+"」？更改名称可以另存一套。","保存主题",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            LocalStudio.Save(draft,true);Say("主题已保存 · "+draft.Name);
        });
    }
    void Library(){
        if(job!=null){Say("请先停止生成");return;}
        Guard(delegate{
            var menu=new ContextMenu{MinWidth=208,MaxHeight=360};
            Action<string,Action> add=(label,act)=>{
                var item=new MenuItem{Header=label,Padding=new Thickness(9,6,9,6)};
                item.Click+=delegate{Guard(act);};menu.Items.Add(item);
            };
            Action<DockTheme> open=t=>{
                Capture();
                if(MessageBox.Show(this,"切换会替换当前草稿。已保存的主题仍可再次打开。","切换主题",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                LoadDraft(t);Persist(false);
            };
            add("新建空白主题",delegate{open(new DockTheme{Name="我的主题",Style=style.Text});});
            foreach(var t in LocalStudio.Themes())add(t.Name+"  ·  "+t.Icons.Count(i=>i.Asset!=null),delegate{open(t);});
            menu.Items.Add(new Separator());
            add("全部恢复原图",delegate{
                if(MessageBox.Show(this,"恢复 Dock 的全部原始图标？本机主题和候选图会保留。","恢复原图",MessageBoxButton.OKCancel)==MessageBoxResult.OK){LocalStudio.Reset();Say("已恢复全部原图");}
            });
            menu.IsOpen=true;
        });
    }
    void Configure(){
        if(job!=null){Say("请在生成完成或停止后切换 API Key。",true);return;}
        ConfigureFor(this);
        UpdateServiceLabel();
    }
    void UpdateServiceLabel(){
        service.MaxWidth=226;
        try{
            string active=GeneratorDialog.ActiveName(LocalGenerator.GetSettings());
            service.Text=active==null?"配置图像服务":"图像服务 · "+active;
        }catch{service.Text="配置图像服务";}
    }
    public static void ConfigureFor(Window owner){
        new GeneratorDialog(owner).Show();
    }
    // The browser only opens this native dialog. Existing secrets never enter
    // the editor. Each row owns one blank PasswordBox for its own replacement.
    sealed partial class GeneratorDialog {
        sealed class Entry {
            internal string id;
            internal bool added,environment;
            internal TextBox name;
            internal PasswordBox secret;
            internal RadioButton use;
            internal Border card;
            internal string Name {get{return environment?"OPENAI_API_KEY":name.Text.Trim();}}
        }
        readonly LocalGenerator.GeneratorSettings settings=LocalGenerator.GetSettings();
        readonly List<Entry> entries=new List<Entry>();
        readonly Window dialog;
        readonly TextBox model;
        readonly StackPanel keys=new StackPanel();
        readonly TextBlock empty=Text("尚未配置密钥。点击「添加密钥」开始设置。",13,muted);
        readonly TextBlock pending=Text("",12.5,blue,true);
        readonly TextBlock problem=Text("",12.5,"#AD3B30");
        readonly Border create,save;
        string active;
        static bool LooksLikeKey(string text){
            string s=(text??"").TrimStart();
            return s.StartsWith("sk-",StringComparison.OrdinalIgnoreCase)||s.IndexOf(" sk-",StringComparison.OrdinalIgnoreCase)>=0;
        }
        internal static string ActiveName(LocalGenerator.GeneratorSettings config){
            var selected=config.keys.FirstOrDefault(k=>k.id==config.active);
            return selected==null?null:selected.environment?"环境变量":LooksLikeKey(selected.name)?"本机密钥":selected.name;
        }
        internal GeneratorDialog(Window owner){
            active=settings.active??"";
            var body=new DockPanel{Width=644,Height=502,Margin=new Thickness(20)};
            dialog=new Window{Title="SunnyDock · 图像服务",Owner=owner,Icon=owner.Icon,ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
                Width=Math.Min(702,SystemParameters.WorkArea.Width-8),Height=Math.Min(586,SystemParameters.WorkArea.Height-8),
                Background=B(surface),FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=13,
                Content=new Viewbox{Child=body,StretchDirection=StretchDirection.DownOnly}};
            var header=new DockPanel{Height=33};
            Add(header,Pic(Settings.Logo,29),Side.Left);
            string current=ActiveName(settings);
            var chip=Surface(Text(current==null?"未选择密钥":"当前使用 · "+current,12,blue,true),"#E2EDFF",12);
            chip.MaxWidth=320;chip.Padding=new Thickness(11,0,11,0);chip.Height=26;
            Add(header,chip,Side.Right);
            var title=Text("OpenAI 图像服务",18,ink,true);title.Margin=new Thickness(10,0,0,0);
            header.Children.Add(title);Add(body,header,Side.Top);
            var note=Text("生成时会将应用名称、提示词和勾选的原图发送给 OpenAI，按接口用量计费。",12.5,muted);
            note.Margin=new Thickness(1,8,0,15);Add(body,note,Side.Top);
            var modelBar=new DockPanel();
            model=NameField(settings.model,128);
            var caption=Text("图像模型",13,ink,true);caption.Width=84;Add(modelBar,caption,Side.Left);
            var shared=Text("所有密钥共用",12,muted);shared.Margin=new Thickness(14,0,1,0);Add(modelBar,shared,Side.Right);
            modelBar.Children.Add(Edit(model,36,"图像模型名称，留空恢复默认"));
            Add(body,Surface(modelBar,white,13,12),Side.Top);

            var toolbar=new DockPanel{Margin=new Thickness(1,13,0,7)};
            create=Cmd("＋ 添加密钥",NewEntry);
            create.Height=31;Add(toolbar,create,Side.Right);
            toolbar.Children.Add(Text("API 密钥",15,ink,true));Add(body,toolbar,Side.Top);
            var footer=new StackPanel();
            var privacy=Text("本机密钥加密保存，仅当前 Windows 账户可用。留空保留原密钥，输入新密钥可替换。",12,muted);
            privacy.TextWrapping=TextWrapping.Wrap;Down(footer,privacy,10);
            problem.TextWrapping=TextWrapping.Wrap;problem.Visibility=Visibility.Collapsed;Down(footer,problem,6);
            var actions=new DockPanel();
            save=Cmd("保存并应用",SaveChanges,true);Add(actions,save,Side.Right);
            Add(actions,Cmd("取消",dialog.Close),Side.Right);actions.Children.Add(pending);
            Down(footer,actions,15);Add(body,footer,Side.Bottom);

            var table=new DockPanel();
            var headings=Columns(Text("使用",12,muted),Text("名称",12,muted),Text("密钥",12,muted),Text("",12));
            headings.Height=25;Add(table,headings,Side.Top);
            var panel=new Grid();
            panel.Children.Add(new ScrollViewer{Content=keys,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            empty.HorizontalAlignment=HorizontalAlignment.Center;panel.Children.Add(empty);
            table.Children.Add(panel);body.Children.Add(Surface(table,white,14,10));
            foreach(var key in settings.keys)AddEntry(key.id,key.name,key.environment,false);
            Refresh();
            if(!String.IsNullOrEmpty(settings.error)){
                table.IsEnabled=model.IsEnabled=create.IsEnabled=save.IsEnabled=false;
                create.Opacity=save.Opacity=.45;Warn(settings.error);
            }
            dialog.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Escape){e.Handled=true;dialog.Close();}
                else if(e.Key==Key.S&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;if(save.IsEnabled)SaveChanges();}
            };
        }
        internal void Show(){
            try{dialog.ShowDialog();}
            finally{foreach(var entry in entries)if(entry.secret!=null)entry.secret.Clear();}
        }
        static Grid Columns(FrameworkElement use,FrameworkElement name,FrameworkElement secret,FrameworkElement remove){
            var row=new Grid();
            foreach(int w in new[]{50,198,0,44})row.ColumnDefinitions.Add(new ColumnDefinition{
                Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});
            use.HorizontalAlignment=HorizontalAlignment.Center;name.Margin=new Thickness(0,0,10,0);
            foreach(var cell in new[]{use,name,secret,remove}){Grid.SetColumn(cell,row.Children.Count);row.Children.Add(cell);}
            return row;
        }
        TextBox NameField(string initial,int limit){
            var field=Field(LooksLikeKey(initial)?"":(initial??""),1);
            field.MaxLength=limit;field.AllowDrop=false;
            DataObject.AddPastingHandler(field,delegate(object s,DataObjectPastingEventArgs e){
                if(LooksLikeKey(e.DataObject.GetData(DataFormats.UnicodeText) as string)){
                    e.CancelCommand();Warn("请将 API 密钥粘贴到对应行的密钥框中。");
                }
            });
            field.PreviewTextInput+=delegate(object s,TextCompositionEventArgs e){
                if(LooksLikeKey(field.Text.Remove(field.SelectionStart,field.SelectionLength).Insert(field.SelectionStart,e.Text))){
                    e.Handled=true;Warn("请在密钥框中输入 API 密钥。");
                }
            };
            return field;
        }
        Entry AddEntry(string id,string name,bool environment,bool added){
            var entry=new Entry{id=id,environment=environment,added=added};
            entry.use=new RadioButton{GroupName="ImageService",IsChecked=id==active,Cursor=Cursors.Hand,
                VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(0),ToolTip="保存后使用此密钥"};
            entry.use.Checked+=delegate{active=entry.id;Refresh();};
            FrameworkElement label,value,remove;
            if(environment){
                label=Text("OPENAI_API_KEY",12.5,ink,true);
                value=Text("来自环境变量，只能选择使用",12,muted);
                remove=Skin.Mark("\uE72E",13,muted);
            }else{
                entry.name=NameField(name,40);entry.name.TextChanged+=delegate{RefreshName(entry);};
                label=Edit(entry.name,35,"密钥名称");
                entry.secret=new PasswordBox{MaxLength=4097,Background=Brushes.Transparent,Foreground=B(ink),
                    BorderThickness=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Center,AllowDrop=false};
                var field=new Grid();
                field.Children.Add(Edit(entry.secret,35,added?"输入新的 API 密钥":"替换密钥，留空保留原值"));
                var hint=Text(added?"粘贴 API 密钥":"已保存，输入新密钥替换",12,"#77859B");
                hint.IsHitTestVisible=false;hint.Margin=new Thickness(12,0,6,0);field.Children.Add(hint);
                entry.secret.PasswordChanged+=delegate{
                    using(var copy=entry.secret.SecurePassword)hint.Visibility=copy.Length==0?Visibility.Visible:Visibility.Collapsed;
                };
                value=field;
                var trash=Skin.Hit(Skin.Mark("\uE74D",14,"#B74842"),delegate{RemoveEntry(entry);},"#00FFFFFF","#FFE4E2",8);
                trash.Width=trash.Height=31;trash.HorizontalAlignment=HorizontalAlignment.Center;
                trash.ToolTip="删除此密钥";AutomationProperties.SetName(trash,"删除密钥");remove=trash;
            }
            entry.card=Surface(Columns(entry.use,label,value,remove),white,10);
            entry.card.Height=49;entry.card.Margin=new Thickness(0,2,0,2);
            entries.Add(entry);keys.Children.Add(entry.card);
            return entry;
        }
        void NewEntry(){
            int n=1;
            while(entries.Any(k=>k.Name=="密钥 "+n))n++;
            var entry=AddEntry(Guid.NewGuid().ToString("N"),"密钥 "+n,false,true);
            if(entries.Count==1)entry.use.IsChecked=true;
            Refresh();keys.UpdateLayout();entry.card.BringIntoView();entry.name.Focus();entry.name.SelectAll();
        }
        void RemoveEntry(Entry entry){
            string label=entry.Name.Length==0||LooksLikeKey(entry.Name)?"此密钥":"密钥「"+entry.Name+"」";
            string message=entry.added?"移除尚未保存的"+label+"？":"删除"+label+"？保存并应用后将从本机移除，无法恢复。";
            if(active==entry.id)message+="\n如需继续生成，请选择另一把密钥。";
            if(MessageBox.Show(dialog,message,"删除密钥",MessageBoxButton.YesNo,MessageBoxImage.Warning,
                MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            entry.secret.Clear();entries.Remove(entry);keys.Children.Remove(entry.card);
            if(active==entry.id)active="";
            Refresh();
        }
        void RefreshName(Entry entry){
            string label=LooksLikeKey(entry.Name)||entry.Name.Length==0?"未命名":entry.Name;
            AutomationProperties.SetName(entry.use,"使用密钥 "+label);
            if(active==entry.id)pending.Text="保存后使用 · "+label;
        }
        void Refresh(){
            empty.Visibility=entries.Count==0?Visibility.Visible:Visibility.Collapsed;
            create.IsEnabled=entries.Count(k=>!k.environment)<LocalGenerator.MaxKeys;create.Opacity=create.IsEnabled?1:.45;
            pending.Text="保存后暂不使用图像服务";
            foreach(var entry in entries){
                entry.card.Background=B(entry.id==active?"#E6F0FF":white);
                RefreshName(entry);
            }
        }
        void Warn(string message,Control field=null){
            problem.Text=message;problem.Visibility=Visibility.Visible;
            if(field!=null){field.BringIntoView();field.Focus();}
        }
        void SaveChanges(){
            var edits=new List<LocalGenerator.KeyEdit>();
            try{
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"OPENAI_API_KEY"};
                foreach(var entry in entries.Where(e=>!e.environment)){
                    if(entry.Name.Length==0||LooksLikeKey(entry.Name)){Warn("请为密钥填写有效的名称。",entry.name);return;}
                    if(!names.Add(entry.Name)){Warn("密钥名称不能重复，也不能使用 OPENAI_API_KEY。",entry.name);return;}
                    var edit=new LocalGenerator.KeyEdit{id=entry.id,name=entry.Name,key=entry.secret.Password};
                    edits.Add(edit);
                    if(edit.key.Length>4096){Warn("密钥过长，请检查输入。",entry.secret);return;}
                    if((entry.added||edit.key.Length!=0)&&String.IsNullOrWhiteSpace(edit.key)){
                        Warn("请填写新密钥，或移除不需要的条目。",entry.secret);return;
                    }
                }
                try{LocalGenerator.SaveSettings(model.Text,active,edits.ToArray(),settings.version);}
                catch(InvalidOperationException e){Warn(e.Message);return;}
            }catch{Warn("未能保存图像服务设置，请重试。");return;}
            finally{foreach(var edit in edits)edit.key=null;}
            dialog.Close();
        }
    }
    async void Generate(){
        if(job!=null){job.Cancel();return;}
        try{
            if(!LocalGenerator.Ready){Configure();if(!LocalGenerator.Ready)return;}
            Capture();
            var todo=batch.Count==0?new List<Item>{current}:apps.Where(i=>batch.Contains(i.Id)).ToList();
            bool useOriginal=reference.IsChecked==true;string prompt=draft.Style;
            if(String.IsNullOrWhiteSpace(prompt)){Say("请填写全套风格",true);return;}
            if(MessageBox.Show(this,"将向 OpenAI 发送 "+todo.Count+" 次图像请求，每次生成三款。请求包含应用名称、说明、风格"+(useOriginal?"和原图":"")+"，会产生 API 费用。现有候选将更新，已选图保留。","生成图标",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            job=new CancellationTokenSource();BatchText();int done=0;
            foreach(var item in todo){
                job.Token.ThrowIfCancellationRequested();var d=Design(item);
                Say("生成中  "+(done+1)+" / "+todo.Count+"   "+item.Name);
                var images=await LocalGenerator.GenerateAsync(item.Name,prompt,d.Description??"",useOriginal?LocalStudio.Original(item):null,job.Token);
                var keys=await Task.Run(()=>images.Select(LocalStudio.Store).ToArray());
                job.Token.ThrowIfCancellationRequested();
                d.Options=keys;if(d.Asset==null)d.Asset=keys[0];
                if(selection==d)ShowOptions();
                Capture();LocalStudio.Save(draft,false);batch.Remove(item.Id);done++;
            }
            Say("已生成 "+done+" 组，选择喜欢的图标后应用");
        }catch(OperationCanceledException){Say("已停止，已完成的候选保留在草稿中");}
        catch(Exception e){Say(e.Message,true);}
        finally{if(job!=null){job.Dispose();job=null;}if(!closing){BatchText();DrawList();}}
    }
}

