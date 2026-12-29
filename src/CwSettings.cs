using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

public partial class Settings {
    bool editCwLink;
    static Border CwInfo(){
        var label=T("!",12,Blue,true);
        label.TextAlignment=TextAlignment.Center;
        var popup=new Popup{AllowsTransparency=true,Placement=PlacementMode.Top,StaysOpen=false};
        var mark=Skin.Hit(label,delegate{popup.IsOpen=!popup.IsOpen;},"#E6EFFD","#D2E6FF",10);
        mark.Width=mark.Height=18;mark.Margin=new Thickness(6,0,0,0);
        mark.VerticalAlignment=VerticalAlignment.Center;
        mark.ToolTip="关于 CW";
        AutomationProperties.SetName(mark,"关于 CW");
        popup.PlacementTarget=mark;
        var text=new StackPanel{Margin=new Thickness(15,11,15,11)};
        text.Children.Add(T("CW 是 SunnyDock 作者的另一个项目。",13,Ink));
        var link=Button("查看 CW 项目",delegate{
            if(Shell.StudioTesting)return;
            try{Process.Start(new ProcessStartInfo(CwLink.Project){UseShellExecute=true});popup.IsOpen=false;}
            catch(Exception){ClipboardLink(text);}
        },false,"\uE8A7");
        link.Margin=new Thickness(0,8,0,0);link.Height=28;
        link.HorizontalAlignment=HorizontalAlignment.Left;
        link.ToolTip=CwLink.Project;
        text.Children.Add(link);
        var bubble=Card(text);
        bubble.Margin=new Thickness(10);
        bubble.Effect=Skin.Shadow(.21,10,2);
        popup.Child=bubble;
        mark.Unloaded+=delegate{popup.IsOpen=false;};
        return mark;
    }
    static void ClipboardLink(StackPanel text){
        if(text.Children.Count==2)text.Children.Add(new TextBox{Text=CwLink.Project,IsReadOnly=true,
            Margin=new Thickness(0,6,0,0),BorderThickness=new Thickness(0)});
    }
    void CwSettingsPage(){
        var header=new DockPanel{Margin=new Thickness(0,2,0,12)};
        var back=Button("返回小组件",delegate{editCwLink=false;Open(2,null);},false,"\uE72B");
        back.Margin=new Thickness(0,0,13,0);header.Children.Add(back);
        var title=Row();title.Children.Add(T("CW 令牌链接",17,Ink,true));title.Children.Add(CwInfo());
        header.Children.Add(title);content.Children.Add(header);
        var form=new StackPanel{Margin=new Thickness(20,16,20,16)};
        var connected=CwLink.Configured;
        var source=new DockPanel{Height=32};
        if(connected){
            var off=Button("断开连接",delegate{
                try{CwLink.Disconnect();Open(2,null);}
                catch(Exception){source.Children.Clear();source.Children.Add(T("无法清除连接，请重试。",13,"#BE3434"));}
            });
            Right(source,off);
        }
        source.Children.Add(T(connected?"金额来源 · CW 全局":"金额来源 · 本机",15,Ink,true));
        form.Children.Add(source);
        var note=T(connected?"使用 CW 汇总的各设备金额与汇率。断开后恢复本机统计。":
            "没有 CW 也可以使用本机统计。连接后，金额和 Token 数将显示 CW 全局数据。",12.5,Mute);
        note.Margin=new Thickness(0,5,0,17);form.Children.Add(note);
        var address=new TextBox{Text=CwLink.Address(),MaxLength=2048,FontSize=14,
            VerticalContentAlignment=VerticalAlignment.Center,BorderThickness=new Thickness(0),
            Background=Brushes.Transparent,Foreground=B(Ink),IsUndoEnabled=false};
        var key=new PasswordBox{MaxLength=4096,FontSize=14,VerticalContentAlignment=VerticalAlignment.Center,
            BorderThickness=new Thickness(0),Background=Brushes.Transparent,Foreground=B(Ink)};
        Action<string,Control> field=delegate(string name,Control input){
            AutomationProperties.SetName(input,name);
            form.Children.Add(T(name,13,Ink,true));
            var box=new Border{Child=input,Padding=new Thickness(10,0,10,0),Margin=new Thickness(0,6,0,13),
                CornerRadius=new CornerRadius(9),Height=37,Background=B("#F6F8FB"),BorderBrush=B("#D9E0EB"),
                BorderThickness=new Thickness(1)};
            input.GotKeyboardFocus+=delegate{box.BorderBrush=B(Blue);};
            input.LostKeyboardFocus+=delegate{box.BorderBrush=B("#D9E0EB");};
            form.Children.Add(box);
        };
        field("CW 地址（HTTPS）",address);
        field("设备连接 Key",key);
        var prompt=T("在 CW 管理页复制地址和连接 Key。请勿填写管理密码。",12,Mute);
        form.Children.Add(prompt);
        var actions=new DockPanel{Margin=new Thickness(0,20,0,0)};
        var status=T(connected?"更新连接时，请重新粘贴 Key。":"验证成功后才会切换到 CW。",12.5,Mute);
        Border save=null;
        bool working=false;
        Action connect=async delegate{
            if(working||Shell.StudioTesting)return;
            string url=address.Text.Trim(),token=key.Password;
            try{
                CwLink.Endpoint(url);
                if(String.IsNullOrWhiteSpace(token))throw new ArgumentException("请填写设备连接 Key。");
                working=true;save.IsEnabled=address.IsEnabled=key.IsEnabled=source.IsEnabled=false;
                save.Opacity=.5;status.Text="正在验证 CW 地址和 Key…";status.Foreground=B(Mute);
                var result=await Task.Run(()=>CwLink.Request(url,token));
                // Closing the page while verification is in flight cancels saving.
                if(!form.IsLoaded||!form.IsVisible||!editCwLink)return;
                CwLink.Save(url,token,result);
                key.Clear();Open(2,null);
            }catch(Exception e){
                status.Text=e is ArgumentException&& !working?e.Message:CwLink.Problem(e);
                status.Foreground=B("#B12929");status.ToolTip=status.Text;
            }finally{
                working=false;save.IsEnabled=address.IsEnabled=key.IsEnabled=source.IsEnabled=true;save.Opacity=1;
                token=null;
            }
        };
        save=Button(connected?"验证并更新":"验证并连接",connect,true);
        Right(actions,save);actions.Children.Add(status);form.Children.Add(actions);
        form.Unloaded+=delegate{key.Clear();};
        content.Children.Add(Card(form));
        var privacy=T("仅从 CW 读取统计。连接 Key 由 Windows 加密保存，不随主题导出。",12,Mute);
        privacy.Margin=new Thickness(3,11,3,0);content.Children.Add(privacy);
    }
}
