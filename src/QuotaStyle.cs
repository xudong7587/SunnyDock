using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

internal static class QuotaStyle {
    internal static FrameworkElement Fixed(int style,double size,bool preview){
        bool dark=style==2;
        var brush=new ImageBrush(SilverChevron.Surface(dark)){Stretch=Stretch.Fill};
        brush.Freeze();
        return new Grid{Width=size,Height=size,Background=brush,Children={
            new QuotaFace(preview){Width=size*.9,Height=size*.9,LightInk=dark}}};
    }
    internal static FrameworkElement Preview(int style,double size){
        if(style!=0)return Fixed(style,size,true);
        var f=Looks.WidgetFinish;
        // The chooser has a pale background. Keep it visible through the
        // shared glass and use dark ink for contrast on the card.
        if(!Looks.data.manualWidgetGlass)return new GlassPlate(f.radius*size/40,false){
            Width=size,Height=size,Background=Brushes.Transparent,BorderBrush=Glass.Rim(f),
            Child=new QuotaFace(true){Width=size*.9,Height=size*.9,LightInk=false}};
        // A separate sample background makes manual opacity changes visible.
        return new GlassPlate(f.radius*size/40,false){Width=size,Height=size,
            Background=new LinearGradientBrush(Color.FromRgb(105,166,224),Color.FromRgb(53,85,156),65),
            BorderBrush=Glass.Rim(f),FilmOpacity=Glass.Film(f,Looks.data.mode),
            Child=new QuotaFace(true){Width=size*.9,Height=size*.9,LightInk=true}};
    }
}

public partial class Settings {
    void QuotaChoices(){
        var panel=new StackPanel{Margin=new Thickness(15,11,15,12)};
        var header=new DockPanel{Margin=new Thickness(1,0,1,9)};
        Right(header,T("样式预览 · 玻璃随默认按钮一起调节",12,Mute));
        header.Children.Add(T("Codex 用量样式",14,Ink,true));
        panel.Children.Add(header);
        var choices=new UniformGrid{Columns=3,Rows=1,Margin=new Thickness(-4,0,-4,0)};
        string[] names={"玻璃","浅色","深色"};
        for(int i=0;i<names.Length;i++){
            int value=i;
            bool selected=Looks.data.quotaStyle==value;
            var row=Row();row.HorizontalAlignment=HorizontalAlignment.Center;
            row.Children.Add(QuotaStyle.Preview(value,40));
            var name=T(names[i],13,selected?Blue:Ink,true);
            name.Margin=new Thickness(10,0,0,0);row.Children.Add(name);
            var option=Skin.Hit(row,delegate{
                if(selected)return;
                Looks.data.quotaStyle=value;
                Looks.Update();Open(2,null);
            },selected?"#E7F1FF":"#F6F8FB","#EAF3FF",12);
            option.Height=60;option.Margin=new Thickness(4,0,4,0);
            option.BorderBrush=B(selected?"#5097FF":"#E5EAF2");
            option.BorderThickness=new Thickness(selected?1.5:.8);
            AutomationProperties.SetName(option,"Codex 用量 · "+names[i]);
            choices.Children.Add(option);
        }
        panel.Children.Add(choices);content.Children.Add(Card(panel));
    }
}
