using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

partial class SunnyStart {
    // Use the actual section and first program, not the first matching app:
    // a copy in Recent could occur much earlier in the list.
    sealed class LetterTarget {
        internal AppLine Line;
        internal int Index;
    }
    readonly Dictionary<string,LetterTarget> letterTargets=new Dictionary<string,LetterTarget>();
    const string Letters="ABCDEFGHIJKLMNOPQRSTUVWXYZ#";
    Grid appViewport;
    Border alphabetButton;
    TextBlock alphabetSearch;
    DockPanel alphabet;

    void AddAlphabetButton(Grid head,TextBlock search){
        alphabetSearch=search;
        var label=LabelOf("A–Z",11.5,true);
        label.TextAlignment=TextAlignment.Center;
        alphabetButton=Skin.Hit(label,delegate{
            if(alphabet==null)OpenAlphabet(null);else CloseAlphabet();
        },"#19000000",HoverTint,6);
        alphabetButton.Width=31;alphabetButton.Height=24;
        alphabetButton.HorizontalAlignment=HorizontalAlignment.Right;
        alphabetButton.ToolTip="按首字母跳转";
        AutomationProperties.SetName(alphabetButton,"按首字母跳转");
        head.Children.Add(alphabetButton);
    }
    void UpdateAlphabetButton(){
        bool available=letterTargets.Count!=0&&query.Text.Length==0&&
            (!view.Grid||main.ColumnDefinitions[1].Width.Value>=250);
        alphabetButton.Visibility=available?Visibility.Visible:Visibility.Collapsed;
        alphabetSearch.Margin=new Thickness(0,0,available?37:6,0);
        caption.Margin=new Thickness(7,0,available?54:22,0);
    }
    FrameworkElement SectionHeading(AppLine line){
        var title=LabelOf(line.Title,12.6,true);
        title.Margin=new Thickness(9,2,0,0);title.Height=29;
        LetterTarget target;
        if(!letterTargets.TryGetValue(line.Title,out target))return title;
        var button=Skin.Hit(title,delegate{OpenAlphabet(line.Title);},"#00FFFFFF",HoverTint,6);
        button.ToolTip="按首字母跳转";button.Tag=target;
        AutomationProperties.SetName(button,line.Title+"，按首字母跳转");
        return button;
    }
    void OpenAlphabet(string current){
        if(alphabet!=null||letterTargets.Count==0||closing)return;
        var panel=alphabet=new DockPanel{Margin=new Thickness(2,3,3,0)};
        KeyboardNavigation.SetTabNavigation(panel,KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(panel,KeyboardNavigationMode.Cycle);
        var back=Skin.Hit(WatchInk(Skin.Mark("\uE711",11,MenuInk)),delegate{CloseAlphabet();},"#00FFFFFF",HoverTint,7);
        back.Width=28;back.Height=28;back.ToolTip="返回所有应用   Esc";
        AutomationProperties.SetName(back,"返回所有应用");
        var head=new DockPanel{Margin=new Thickness(6,0,0,6)};
        DockPanel.SetDock(back,System.Windows.Controls.Dock.Right);head.Children.Add(back);
        head.Children.Add(LabelOf("按首字母跳转",12.5,true));
        DockPanel.SetDock(head,System.Windows.Controls.Dock.Top);panel.Children.Add(head);
        var keys=new UniformGrid{Columns=4,VerticalAlignment=VerticalAlignment.Top};
        Border focus=null;
        foreach(char c in Letters){
            string key=c.ToString();
            var label=LabelOf(key,17,true);label.TextAlignment=TextAlignment.Center;
            bool enabled=letterTargets.ContainsKey(key);
            var button=enabled?Skin.Hit(label,delegate{JumpToLetter(key);},
                key==current?(lightText?"#58000000":"#BDFFFFFF"):"#14000000",HoverTint,8)
                :new Border{Child=label,IsEnabled=false,Opacity=.30};
            button.Height=41;button.Margin=new Thickness(2);button.Tag=key;
            if(key=="#")button.ToolTip="数字及其他";
            AutomationProperties.SetName(button,key=="#"?"数字及其他":key);
            if(enabled&&(focus==null||key==current))focus=button;
            keys.Children.Add(button);
        }
        panel.Children.Add(new ScrollViewer{Content=keys,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
        // Hide the virtualized list without changing its viewport or offset.
        list.Visibility=Visibility.Hidden;
        appViewport.Children.Add(panel);
        if(focus!=null&&!preview){panel.UpdateLayout();focus.Focus();}
        QueueInk();
    }
    void CloseAlphabet(bool focusSearch=true){
        if(alphabet==null)return;
        appViewport.Children.Remove(alphabet);
        alphabet=null;list.Visibility=Visibility.Visible;
        if(focusSearch&&!preview&&!closing)query.Focus();
        QueueInk();
    }
    void AlphabetKey(KeyEventArgs e){
        if(e.Key==Key.Escape){e.Handled=true;CloseAlphabet();return;}
        if((Keyboard.Modifiers&~ModifierKeys.Shift)!=0)return;
        int key=(int)e.Key;
        if(key>=(int)Key.A&&key<=(int)Key.Z){
            e.Handled=true;JumpToLetter(e.Key.ToString());
        }else if((key>=(int)Key.D0&&key<=(int)Key.D9)||(key>=(int)Key.NumPad0&&key<=(int)Key.NumPad9)){
            e.Handled=true;JumpToLetter("#");
        }
    }
    void JumpToLetter(string key){
        LetterTarget target;
        if(alphabet==null||!letterTargets.TryGetValue(key,out target))return;
        CloseAlphabet();
        Highlight(target.Index);
        list.ScrollIntoView(target.Line);
        list.UpdateLayout();
        // ScrollIntoView may park a new section at the very bottom. Align it
        // after realization using the actual pixel position, including zoom.
        Action align=delegate{
            if(closing||alphabet!=null||selection!=target.Index)return;
            var row=list.ItemContainerGenerator.ContainerFromItem(target.Line) as FrameworkElement;
            var scroll=Viewer(list);
            if(row==null||scroll==null)return;
            double y=row.TranslatePoint(new Point(),list).Y;
            if(Math.Abs(y)>1)scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+y));
            QueueInk();
        };
        align();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,align);
    }
}
