using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public partial class Settings {
    // A common scene lets the three thumbnails show exactly what the
    // background changes. Only the glass sample passes through the Dock lens.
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
            surface=Glass.PaintLive(Looks.Now,Looks.data.mode,140,90,sample);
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
        var image=new Image{Source=new DrawingImage(drawing),Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return image;
    }
    void StartPage(){
        int current=Looks.data.startAppearance;
        if(current<0||current>2)current=0;
        var names=new[]{"玻璃","深色","浅色"};
        var header=new DockPanel{Margin=new Thickness(3,8,2,16)};
        Right(header,Button("打开开始菜单",delegate{
            var dock=Shell.views.FirstOrDefault(v=>v.IsVisible);
            if(dock!=null)dock.ToggleStart();
        },true,"\uE8A7"));
        header.Children.Add(T("开始菜单外观",17,Ink,true));content.Children.Add(header);
        var apps=Shell.apps.Take(7).Select(a=>IconStore.Get(a.Key)??a.Icon)
            .Where(icon=>icon!=null).Concat(new ImageSource[]{Logo}).ToArray();
        var choices=new UniformGrid{Columns=3,Rows=1,Margin=new Thickness(-5,0,-5,17)};
        foreach(int n in new[]{1,2,0}){
            bool chosen=current==n;
            var stack=new StackPanel{Margin=new Thickness(9)};
            stack.Children.Add(StartSample(n,apps));
            var label=new DockPanel{Margin=new Thickness(6,10,6,3),Height=22};
            if(chosen)Right(label,Skin.Mark("\uE73E",15,Blue));
            label.Children.Add(T(names[n],14,chosen?Blue:Ink,true));stack.Children.Add(label);
            var choice=Skin.Hit(stack,delegate{
                if(Looks.data.startAppearance==n)return;
                Looks.data.startAppearance=n;Looks.Save();Open(4,null);
            },chosen?"#ECF4FF":"#FFFFFF","#E4EFFF",16);
            choice.BorderBrush=B(chosen?"#4C91FB":"#DFE6EF");
            choice.BorderThickness=new Thickness(chosen?1.6:1);
            choice.Margin=new Thickness(5,0,5,0);
            AutomationProperties.SetName(choice,names[n]+(chosen?"，已选中":""));
            choices.Children.Add(choice);
        }
        content.Children.Add(choices);
        var details=new StackPanel{Margin=new Thickness(18,16,18,16)};
        var row=new DockPanel();
        var material=new[]{"液态玻璃","雾面玻璃","极光玻璃"}[Looks.data.mode];
        row.Children.Add(T(current==0?"跟随 Dock · "+material:names[current]+"背景",14,Ink,true));
        details.Children.Add(row);
        var message=T(current==0?"每次打开时，根据菜单背后的画面重新计算玻璃效果。":
            current==1?"使用深色背景和浅色文字，背景颜色保持不变。":"使用浅色背景和深色文字，背景颜色保持不变。",13,Mute);
        message.Margin=new Thickness(0,6,0,0);details.Children.Add(message);
        if(current==0){
            details.Children.Add(new Border{Height=1,Background=B("#E9EDF4"),Margin=new Thickness(0,14,0,12)});
            var tune=new DockPanel();var f=Looks.Now;
            Right(tune,Button("调整 Dock 玻璃",delegate{Open(0,null);},false,"\uE9E9"));
            tune.Children.Add(T("不透明度 "+f.opacity+"%      雾化程度 "+f.frost+"%      边缘折射 "+f.refraction+"%",12.5));
            details.Children.Add(tune);
        }
        content.Children.Add(Card(details));
    }
}
