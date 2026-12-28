using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public partial class Looks {
    public int startMode=-1;
    public Finish[] startStyles;
    public static Finish StartFinish {get{return data.startStyles[data.startMode];}}

    internal static Finish StartPreset(int n){
        if(n==2)return new Finish{opacity=30,frost=48,highlight=68,shadow=42,refraction=52,radius=22};
        if(n==1)return new Finish{opacity=88,frost=95,highlight=52,shadow=36,refraction=20,radius=22};
        return new Finish{opacity=0,frost=90,highlight=21,shadow=0,refraction=4,radius=14};
    }

    internal const int DefaultColumnGap=11,DefaultRowGap=19,DefaultGroupGap=1,DefaultHeadingGap=6;
    // Preserve the previous group spacing when an older profile omits this field.
    public int favoriteColumnGap=DefaultColumnGap,favoriteRowGap=DefaultRowGap,
        favoriteGroupGap=25,favoriteHeadingGap=DefaultHeadingGap;
    internal void ResetFavoriteSpacing(){
        favoriteColumnGap=DefaultColumnGap;favoriteRowGap=DefaultRowGap;
        favoriteGroupGap=DefaultGroupGap;favoriteHeadingGap=DefaultHeadingGap;
    }

    // Upgrade the old shared settings only once. Keep separate snapshots even
    // when the two surfaces initially use exactly the same material.
    internal static void InitStartGlass(bool fresh=false){
        var v=data;
        if(fresh){
            v.startAppearance=0;v.startMode=0;
            v.startStyles=new[]{StartPreset(0),StartPreset(1),StartPreset(2)};
            return;
        }
        v.favoriteColumnGap=Math.Max(8,Math.Min(56,v.favoriteColumnGap));
        v.favoriteRowGap=Math.Max(16,Math.Min(64,v.favoriteRowGap));
        v.favoriteGroupGap=Math.Max(0,Math.Min(48,v.favoriteGroupGap));
        v.favoriteHeadingGap=Math.Max(0,Math.Min(24,v.favoriteHeadingGap));
        if(v.startMode<0||v.startMode>2)v.startMode=v.mode;
        var saved=v.startStyles;
        v.startStyles=new Finish[3];
        for(int n=0;n<3;n++){
            var f=(saved!=null&&n<saved.Length?saved[n]:null)??v.styles[n];
            v.startStyles[n]=new Finish{
                opacity=Math.Max(n==1?45:0,Math.Min(100,f.opacity)),
                frost=Math.Max(n==1?72:0,Math.Min(100,f.frost)),
                refraction=Math.Max(0,Math.Min(100,f.refraction)),
                highlight=Math.Max(0,Math.Min(100,f.highlight)),
                shadow=Math.Max(0,Math.Min(100,f.shadow)),
                radius=Math.Max(6,Math.Min(30,f.radius))
            };
        }
    }
}

public partial class Settings {
    SunnyStart previewMenu;
    Border previewTarget;
    TextBlock previewLabel;
    void CloseStartPreview(){
        if(previewMenu!=null)previewMenu.DismissMenu();
    }
    void StopPreview(object sender,EventArgs e){CloseStartPreview();}
    void PreviewCoating(){
        if(previewMenu==null)PreviewStart();else previewMenu.RefreshCoating();
    }
    void PreviewFavorites(){
        if(previewMenu==null)PreviewStart();else previewMenu.RefreshFavoriteLayout();
    }
    void PreviewStart(){
        if(previewMenu!=null){previewMenu.RefreshStartGlass();return;}
        if(!IsVisible)return;
        try{
            // Place a real, non-activating Start window beside the controls.
            // Do not move a slider out from underneath the user's pointer.
            var src=(HwndSource)PresentationSource.FromVisual(this);
            var dpi=src.CompositionTarget.TransformToDevice;
            var b=System.Windows.Forms.Screen.FromHandle(src.Handle).WorkingArea;
            var origin=PointToScreen(new Point());
            double left=(origin.X-b.Left)/dpi.M11,right=(b.Right-origin.X)/dpi.M11-ActualWidth;
            double width=Math.Min(1124,Math.Max(1,Math.Max(left,right)));
            double height=Math.Min(Math.Min(722,b.Height/dpi.M22),width*1.24);
            double x=origin.X/dpi.M11+(right>=left?ActualWidth:-width);
            double y=Math.Max(b.Top/dpi.M22,Math.Min(b.Bottom/dpi.M22-height,origin.Y/dpi.M22+(ActualHeight-height)/2));
            if(width<250||height<200){
                // On narrow screens replace only the selected thumbnail.
                // Keep every slider, the other styles and Close in reach.
                UpdateLayout();
                var top=previewTarget.PointToScreen(new Point());
                x=top.X/dpi.M11-8;y=top.Y/dpi.M22-8;
                width=previewTarget.ActualWidth+16;height=previewTarget.ActualHeight+16;
            }
            previewMenu=SunnyStart.Preview(this,new Rect(x,y,width,height));
            previewLabel.Text="关闭预览";
            LocationChanged+=StopPreview;
            Deactivated+=StopPreview;
            previewMenu.Dismissed+=delegate{
                previewMenu=null;
                LocationChanged-=StopPreview;
                Deactivated-=StopPreview;
                previewLabel.Text="实时预览";
            };
        }catch(Exception e){Shell.Log("Start preview: "+e.Message);CloseStartPreview();}
    }
    // A common scene makes the three materials easy to compare.
    static Image StartSample(int style,ImageSource[] apps){
        var scene=new DrawingGroup();
        using(var dc=scene.Open()){
            dc.DrawRectangle(Grad("#86E4FE","#5860C8",55),null,new Rect(0,0,168,118));
            dc.DrawGeometry(Grad("#FFAFA2","#AE5CCC",30),null,
                Geometry.Parse("M0,72 C32,0 90,76 168,4 L168,118 L0,118Z"));
            dc.DrawGeometry(Grad("#578FF6","#24348F",60),null,
                Geometry.Parse("M0,108 C78,38 98,122 168,57 L168,118 L0,118Z"));
        }
        var menu=new Rect(14,14,140,90);
        Brush surface;
        if(style==0){
            var visual=new DrawingVisual();
            using(var d=visual.RenderOpen()){
                d.PushTransform(new TranslateTransform(-menu.Left,-menu.Top));
                d.DrawDrawing(scene);d.Pop();
            }
            var sample=new RenderTargetBitmap(280,180,192,192,PixelFormats.Pbgra32);
            sample.Render(visual);sample.Freeze();
            surface=Glass.PaintLive(Looks.StartFinish,Looks.data.startMode,140,90,sample);
        }else surface=B(style==1?"#23252A":"#F5F6F8");
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open()){
            dc.PushClip(new RectangleGeometry(new Rect(0,0,168,118),11,11));
            dc.DrawDrawing(scene);
            dc.DrawRoundedRectangle(B("#26122453"),null,new Rect(13,16,142,91),9,9);
            dc.DrawRoundedRectangle(surface,new Pen(B("#94FFFFFF"),.8),menu,8,8);
            var title=B(style==2?"#AA20242D":"#EEFFFFFF");
            var line=B(style==2?"#42303A55":"#59FFFFFF");
            dc.DrawRectangle(line,null,new Rect(64,21,.7,76));
            for(int j=0;j<5;j++)dc.DrawEllipse(title,null,new Point(22,52+j*10),1.9,1.9);
            foreach(int x in new[]{32,73,113})dc.DrawRoundedRectangle(title,null,new Rect(x,24,19,2.7),1.35,1.35);
            for(int i=0;i<8;i++){
                var item=apps[i%apps.Length];
                int x=31+i%2*16,y=34+i/2*17;
                dc.DrawImage(item,new Rect(x,y,11,11));
                dc.DrawRoundedRectangle(line,null,new Rect(x+1,y+12,9,1.4),.7,.7);
                dc.DrawImage(item,new Rect(73+i%4*18,34+i/4*21,14,14));
            }
            dc.DrawRoundedRectangle(title,null,new Rect(73,77,19,2.7),1.35,1.35);
            for(int j=0;j<3;j++)dc.DrawImage(apps[(j+2)%apps.Length],new Rect(73+j*18,85,13,13));
            dc.Pop();
        }
        var image=new Image{Source=new DrawingImage(drawing),Stretch=Stretch.Uniform,Height=92};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return image;
    }
    static void StartColumns(StackPanel parent,out StackPanel left,out StackPanel right){
        var pair=new UniformGrid{Rows=1,Columns=2};
        left=new StackPanel{Margin=new Thickness(0,0,11,0)};
        right=new StackPanel{Margin=new Thickness(11,0,0,0)};
        pair.Children.Add(left);pair.Children.Add(right);parent.Children.Add(pair);
    }
    void FavoriteSliders(StackPanel rows){
        rows.Children.Clear();
        StackPanel left,right;StartColumns(rows,out left,out right);
        var data=Looks.data;
        Slider(left,"图标列距",data.favoriteColumnGap,8,56,v=>data.favoriteColumnGap=v," px",PreviewFavorites,true);
        Slider(right,"图标行距",data.favoriteRowGap,16,64,v=>data.favoriteRowGap=v," px",PreviewFavorites,true);
        Slider(left,"分组间距",data.favoriteGroupGap,0,48,v=>data.favoriteGroupGap=v," px",PreviewFavorites,true);
        Slider(right,"标题间距",data.favoriteHeadingGap,0,24,v=>data.favoriteHeadingGap=v," px",PreviewFavorites,true);
    }
    void FavoriteSettings(){
        var panel=new StackPanel{Margin=new Thickness(18,8,18,9)};
        var toolbar=new DockPanel{Margin=new Thickness(0,0,0,3)};
        var rows=new StackPanel();
        Right(toolbar,Button("还原间距",delegate{
            Looks.data.ResetFavoriteSpacing();
            FavoriteSliders(rows);Looks.Save();PreviewFavorites();
        },false,"\uE777"));
        var title=Row();
        title.Children.Add(T("快速访问",14,Ink,true));
        var hint=T("右侧「常用」区域，Ctrl + 滚轮可缩放图标",12,Mute);
        hint.Margin=new Thickness(12,0,0,0);title.Children.Add(hint);
        toolbar.Children.Add(title);panel.Children.Add(toolbar);
        FavoriteSliders(rows);panel.Children.Add(rows);
        var card=Card(panel);card.Margin=new Thickness(0,9,0,0);content.Children.Add(card);
    }
    void StartPage(){
        int current=Looks.data.startAppearance;
        if(current<0||current>2)current=0;
        var names=new[]{"玻璃","深色","浅色"};
        var header=new DockPanel{Margin=new Thickness(3,6,2,12)};
        Right(header,Button("打开开始菜单",delegate{
            if(Shell.NativeMode){NativeTools.OpenStart();return;}
            var dock=Shell.views.FirstOrDefault(v=>v.IsVisible);
            if(dock!=null)dock.ToggleStart();
        },false,"\uE8A7"));
        previewLabel=T(previewMenu==null?"实时预览":"关闭预览",12.5,"#FFFFFF",true);
        previewLabel.HorizontalAlignment=HorizontalAlignment.Center;
        var toggle=Skin.Hit(previewLabel,delegate{
            if(previewMenu==null)PreviewStart();else CloseStartPreview();
        },Blue,"#0A54C6");
        toggle.Width=84;toggle.Height=33;toggle.Margin=new Thickness(0,0,8,0);
        AutomationProperties.SetName(toggle,"切换开始菜单实时预览");Right(header,toggle);
        header.Children.Add(T("开始菜单外观",17,Ink,true));content.Children.Add(header);
        var apps=Shell.apps.Take(7).Select(a=>IconStore.Get(a.Key)??a.Icon)
            .Where(icon=>icon!=null).Concat(new ImageSource[]{Logo}).ToArray();
        var choices=new UniformGrid{Columns=3,Rows=1,Margin=new Thickness(-5,0,-5,12)};
        foreach(int n in new[]{1,2,0}){
            bool chosen=current==n;
            var stack=new StackPanel{Margin=new Thickness(9)};
            stack.Children.Add(StartSample(n,apps));
            var label=new DockPanel{Margin=new Thickness(6,10,6,3),Height=22};
            if(chosen)Right(label,Skin.Mark("\uE73E",15,Blue));
            label.Children.Add(T(names[n],14,chosen?Blue:Ink,true));stack.Children.Add(label);
            var choice=Skin.Hit(stack,delegate{
                if(Looks.data.startAppearance==n)return;
                CloseStartPreview();
                Looks.data.startAppearance=n;Looks.Save();Open(page,null);PreviewStart();
            },chosen?"#ECF4FF":"#FFFFFF","#E4EFFF",16);
            choice.BorderBrush=B(chosen?"#4C91FB":"#DFE6EF");
            choice.BorderThickness=new Thickness(chosen?1.6:1);
            choice.Margin=new Thickness(5,0,5,0);
            if(chosen)previewTarget=choice;
            AutomationProperties.SetName(choice,names[n]+(chosen?"，已选中":""));
            choices.Children.Add(choice);
        }
        content.Children.Add(choices);
        var details=new StackPanel{Margin=new Thickness(18,9,18,9)};
        if(current==0){
            int mode=Looks.data.startMode;
            var toolbar=new DockPanel{Margin=new Thickness(0,0,0,7)};
            Right(toolbar,Button("还原材质",delegate{
                Looks.data.startStyles[mode]=Looks.StartPreset(mode);Looks.Save();Open(page,null);PreviewStart();
            },false,"\uE777"));
            var options=Row();options.Children.Add(new Border{Width=95,Child=T("独立材质",13,Ink,true)});
            foreach(int n in new[]{0,1,2}){
                bool selected=n==mode;
                string name=new[]{"液态玻璃","雾面玻璃","极光玻璃"}[n];
                var label=T(name,12.5,selected?Blue:Mute,true);
                label.HorizontalAlignment=HorizontalAlignment.Center;
                var button=Skin.Hit(label,delegate{
                    if(mode==n){PreviewStart();return;}
                    Looks.data.startMode=n;Looks.Save();Open(page,null);PreviewStart();
                },selected?"#E5EFFF":"#F2F5FA","#DCEBFF");
                button.Width=83;button.Height=31;button.Margin=new Thickness(0,0,6,0);
                AutomationProperties.SetName(button,name+(selected?"，已选中":""));options.Children.Add(button);
            }
            toolbar.Children.Add(options);details.Children.Add(toolbar);
            StackPanel left,right;StartColumns(details,out left,out right);
            var f=Looks.StartFinish;
            Slider(left,"不透明度",f.opacity,mode==1?45:0,100,v=>f.opacity=v,"%",PreviewCoating,true);
            Slider(right,"雾化程度",f.frost,mode==1?72:0,100,v=>f.frost=v,"%",PreviewStart,true);
            Slider(left,"边缘折射",f.refraction,0,100,v=>f.refraction=v,"%",PreviewStart,true);
            Slider(right,"镜面高光",f.highlight,0,100,v=>f.highlight=v,"%",PreviewStart,true);
            Slider(left,"投影强度",f.shadow,0,100,v=>f.shadow=v,"%",PreviewCoating,true);
            Slider(right,"圆角半径",f.radius,6,30,v=>f.radius=v," px",PreviewStart,true);
        }else details.Children.Add(T(current==1?"使用深色背景和浅色文字。":"使用浅色背景和深色文字。",13,Mute));
        content.Children.Add(Card(details));
        FavoriteSettings();
    }
}
