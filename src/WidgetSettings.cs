using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

public partial class Settings {
    bool editWidgetGlass;

    void WidgetGlassPage(){
        // Go through Open on entry so a pending paint, the clock list and
        // the previous widget panel follow the normal page lifecycle.
        if(!editWidgetGlass){editWidgetGlass=true;Open(2,null);return;}
        var header=new DockPanel{Margin=new Thickness(0,2,0,10)};
        var back=Button("返回小组件",delegate{FlushAppearance();editWidgetGlass=false;Open(2,null);},false,"\uE72B");
        back.Margin=new Thickness(0,0,13,0);header.Children.Add(back);
        string material=new[]{"液态玻璃","雾面玻璃","极光玻璃"}[Looks.data.mode];
        Right(header,T("材质随 Dock · "+material,12.5,Mute));
        header.Children.Add(T("默认按钮玻璃",17,Ink,true));
        content.Children.Add(header);
        Demo(true);
        var panel=new StackPanel{Margin=new Thickness(18,13,18,10)};
        var card=Card(panel);card.Margin=new Thickness(0,12,0,0);
        content.Children.Add(card);
        WidgetGlassEditor(panel);
        var note=Row();note.Margin=new Thickness(4,10,0,0);
        var info=Skin.Mark("\uE946",13,Mute);info.Margin=new Thickness(0,0,7,0);
        note.Children.Add(info);
        note.Children.Add(T("预览显示默认按钮。已选用的主题图标保持不变。",12,Mute));
        content.Children.Add(note);
    }

    void SetWidgetGlassMode(StackPanel panel,bool manual,bool reset=false){
        var d=Looks.data;
        if(reset)d.widgetGlass=null;
        // While following, WidgetFinish is a detached copy. Seed only once
        // so temporarily following the Dock preserves a custom finish.
        if(manual&&d.widgetGlass==null)d.widgetGlass=Looks.WidgetFinish;
        d.manualWidgetGlass=manual;
        d.ClampWidgetForMode();
        SaveAppearance(true);
        WidgetGlassEditor(panel);
        QueueAppearance(false);
    }

    void WidgetGlassEditor(StackPanel panel){
        panel.Children.Clear();
        var d=Looks.data;
        bool manual=d.manualWidgetGlass,dense=d.mode==1;
        var toolbar=new DockPanel();
        var reset=Button("还原跟随",delegate{SetWidgetGlassMode(panel,false,true);},false,"\uE777");
        reset.ToolTip="清除手动参数，重新跟随 Dock";
        if(!manual&&d.widgetGlass==null){reset.IsEnabled=false;reset.Opacity=.48;}
        Right(toolbar,reset);
        var defaults=Button("还原默认",delegate{
            d.widgetGlass=Looks.WidgetPreset();
            SetWidgetGlassMode(panel,true);
        });
        defaults.ToolTip="恢复默认的手动玻璃参数，保留当前 Dock 材质";
        defaults.Margin=new Thickness(0,0,8,0);
        Right(toolbar,defaults);
        var modes=new UniformGrid{Columns=2,Rows=1,Width=224,Height=30};
        foreach(bool custom in new[]{false,true}){
            bool selected=manual==custom;
            string name=custom?"手动调节":"跟随 Dock";
            var label=T(name,13,selected?Blue:Mute,true);
            label.HorizontalAlignment=HorizontalAlignment.Center;
            var choice=Skin.Hit(label,delegate{
                if(!selected)SetWidgetGlassMode(panel,custom);
            },selected?"#FFFFFF":"#00FFFFFF",selected?"#FFFFFF":"#E4EBF7",8);
            if(selected)choice.Effect=Skin.Shadow(.12,4,1);
            AutomationProperties.SetName(choice,name);
            AutomationProperties.SetItemStatus(choice,selected?"已选中":"未选中");
            modes.Children.Add(choice);
        }
        toolbar.Children.Add(new Border{Child=modes,Background=B("#EDF0F5"),Padding=new Thickness(3),
            HorizontalAlignment=HorizontalAlignment.Left,CornerRadius=new CornerRadius(11)});
        panel.Children.Add(toolbar);
        string message=!manual?"默认按钮和 Dock 共用同一层玻璃，圆角和边缘高光随 Dock 调整。":
            dense?"雾面玻璃的不透明度最低为 45%，雾化程度最低为 72%。":
            "切回跟随时会保留手动参数。选择「还原跟随」可清除这些参数。";
        var hint=T(message,12,Mute);hint.Margin=new Thickness(1,9,0,11);panel.Children.Add(hint);
        panel.Children.Add(new Border{Height=1,Background=B("#E5EAF1")});

        var rows=new StackPanel{Margin=new Thickness(0,5,0,0),IsEnabled=manual,Opacity=manual?1:.58};
        var f=Looks.WidgetFinish;
        Slider(rows,"不透明度",f.opacity,dense?45:0,100,v=>f.opacity=v);
        Slider(rows,"雾化程度",f.frost,dense?72:0,100,v=>f.frost=v);
        Slider(rows,"边缘折射",f.refraction,0,100,v=>f.refraction=v);
        Slider(rows,"镜面高光",f.highlight,0,100,v=>f.highlight=v);
        Slider(rows,"投影强度",f.shadow,0,100,v=>f.shadow=v);
        Slider(rows,"圆角半径",f.radius,6,30,v=>f.radius=v," px");
        foreach(FrameworkElement row in rows.Children)row.Margin=new Thickness(0,2,0,2);
        panel.Children.Add(rows);
    }
}
