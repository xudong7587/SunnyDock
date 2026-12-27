using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

partial class SunnyStart {
    const string RailInk="#161719";

    FrameworkElement RailLine(string path) {
        var icon=new System.Windows.Shapes.Path{
            Data=Geometry.Parse(path),Stroke=BrushOf(MenuInk),StrokeThickness=1.45,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round
        };
        var canvas=new Canvas{Width=24,Height=24};
        canvas.Children.Add(WatchInk(icon));
        return new Viewbox{Width=18,Height=18,Child=canvas};
    }

    static FrameworkElement RailAvatar() {
        var circle=new Border{Width=24,Height=24,CornerRadius=new CornerRadius(12),
            Background=BrushOf("#D5DFED"),Child=Skin.Mark("\uE77B",15,RailInk)};
        try {
            string sid;
            using(var user=WindowsIdentity.GetCurrent())sid=user.User.Value;
            using(var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\"+sid)){
                if(key==null)return circle;
                foreach(string name in new[]{"Image96","Image48","Image192","Image32","Image448"}){
                    var path=key.GetValue(name) as string;
                    if(String.IsNullOrEmpty(path)||path.StartsWith(@"\\")||!File.Exists(path))continue;
                    var photo=IconStore.Decode(path);
                    circle.Background=new ImageBrush(photo){Stretch=Stretch.UniformToFill};
                    circle.Child=null;
                    break;
                }
            }
        }catch{ /* Accounts without a readable photo use the outline above. */ }
        return circle;
    }

    void RailRun(Action action){
        DismissMenu();
        try{action();}
        catch(Exception ex){
            Shell.Log("Start shortcut: "+ex.Message);
            MessageBox.Show(ex.Message,"SunnyDock",MessageBoxButton.OK,MessageBoxImage.Information);
        }
    }

    void RailOpen(string target){
        RailRun(delegate{
            if(target.StartsWith("shell:",StringComparison.Ordinal)){
                // Known folders follow the current user's redirections.
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+target+"\""){UseShellExecute=true});
            }else Process.Start(new ProcessStartInfo(target){UseShellExecute=true});
        });
    }

    void RailPower(FrameworkElement anchor){
        var menu=new ContextMenu{PlacementTarget=anchor,Placement=PlacementMode.Right,
            FontFamily=new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI"),FontSize=13,MinWidth=154};
        Action<string,string,string> add=delegate(string text,string glyph,string args){
            var item=new MenuItem{Header=text,Icon=Skin.Mark(glyph,15,RailInk),MinHeight=34};
            item.Click+=delegate{
                RailRun(delegate{
                    string prompt=args==null?"要让电脑进入睡眠状态吗？":"确定要"+text+"吗？请先保存正在编辑的文件。";
                    if(MessageBox.Show(prompt,"SunnyDock · 电源",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                    if(args==null){
                        if(!Forms.Application.SetSuspendState(Forms.PowerState.Suspend,false,false))
                            throw new InvalidOperationException("当前设备无法进入睡眠状态。");
                    }else Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe"),args){UseShellExecute=false,CreateNoWindow=true});
                });
            };
            menu.Items.Add(item);
        };
        add("睡眠","\uE708",null);
        add("关机","\uE7E8","/s /t 0");
        add("重新启动","\uE777","/r /t 0");
        menu.IsOpen=true;
    }

    FrameworkElement BuildRail(){
        var stack=new UniformGrid{Rows=10,Columns=1,Width=46,Height=460};
        Action<string,FrameworkElement,Action> add=delegate(string text,FrameworkElement icon,Action action){
            icon.HorizontalAlignment=HorizontalAlignment.Center;
            icon.VerticalAlignment=VerticalAlignment.Center;
            if(icon is TextBlock)WatchInk((TextBlock)icon);
            var tile=Skin.Hit(icon,action,"#00FFFFFF",HoverTint,7);
            tile.Margin=new Thickness(3);
            tile.ToolTip=text;
            ToolTipService.SetInitialShowDelay(tile,600);
            ToolTipService.SetBetweenShowDelay(tile,0);
            AutomationProperties.SetName(tile,text);
            stack.Children.Add(tile);
        };
        add(Environment.UserName+" · 账户",RailAvatar(),delegate{RailOpen("ms-settings:yourinfo");});
        add("文档",RailLine("M5 4Q5 2 7 2H13L19 8V20Q19 22 17 22H7Q5 22 5 20Z M13 2V7Q13 8 14 8H19"),delegate{RailOpen("shell:Personal");});
        add("下载",RailLine("M12 2.5V17M6 11.5L12 17.5L18 11.5M4 21H20"),delegate{RailOpen("shell:Downloads");});
        add("音乐",Skin.Mark("\uE8D6",16,MenuInk),delegate{RailOpen("shell:My Music");});
        add("图片",RailLine("M5 3H19Q21 3 21 5V19Q21 21 19 21H5Q3 21 3 19V5Q3 3 5 3Z M3 16L9 10Q10 9 11 10L21 19M15 8A1 1 0 1 0 17 8A1 1 0 1 0 15 8"),delegate{RailOpen("shell:My Pictures");});
        add("用户文件夹",RailLine("M10 20H4Q2 20 2 18V6Q2 4 4 4H9L12 7H20Q22 7 22 9M2 9H10L12 7M15 13A2 2 0 1 0 19 13A2 2 0 1 0 15 13M13 19Q13 17 15 17H19Q21 17 21 19Q21 22 17 22Q13 22 13 19Z"),delegate{RailOpen("shell:Profile");});
        add("SunnyDock 设置",RailLine("M2 6H12M16 6H22M12 6A2 2 0 1 0 16 6A2 2 0 1 0 12 6 M2 12H6M10 12H22M6 12A2 2 0 1 0 10 12A2 2 0 1 0 6 12 M2 18H13M17 18H22M13 18A2 2 0 1 0 17 18A2 2 0 1 0 13 18"),delegate{RailRun(Dock.Configure);});
        add("Windows 设置",Skin.Mark("\uE713",16,MenuInk),delegate{RailOpen("ms-settings:");});
        add("Windows 安全中心",RailLine("M12 2L21 5V11Q21 18 12 22Q3 18 3 11V5ZM12 2V22M3 11H21"),delegate{RailOpen("windowsdefender:");});
        add("电源",RailLine("M12 2V11M7 4.6A9.3 9.3 0 1 0 17 4.6"),delegate{RailPower((FrameworkElement)stack.Children[stack.Children.Count-1]);});
        return new Viewbox{Width=46,VerticalAlignment=VerticalAlignment.Bottom,StretchDirection=StretchDirection.DownOnly,Child=stack};
    }
}
