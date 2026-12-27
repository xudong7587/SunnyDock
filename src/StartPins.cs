using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;

partial class SunnyStart {
    // Snapshot of the four groups in the reference. IDs are resolved from
    // Windows on each load, so the menu never needs Start11 or its registry.
    static List<FavoriteGroup> OriginalPins(List<StartProgram> programs){
        var apps=new Dictionary<string,StartProgram>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in programs)if(!apps.ContainsKey(p.Name))apps.Add(p.Name,p);

        var groups=new List<FavoriteGroup>();
        Action<string,string[]> group=delegate(string name,string[] order){
            var g=new FavoriteGroup{Name=name};
            foreach(string label in order){
                StartProgram item;
                if(apps.TryGetValue(label,out item))g.Items.Add(item.Id);
            }
            groups.Add(g);
        };
        group("办公软件",new[]{
            "ChatGPT","DeepSeek Harness","Excel","PowerPoint","Word","135editor",
            "飞书","FormatFactory","Adobe Photoshop 2026","Adobe Premiere Pro 2026","Adobe Acrobat","vivo办公套件",
            "TIM","Telegram Desktop","绿联云"
        });
        group("极客工具",new[]{
            "Tabby Terminal","Visual Studio Code","Geek Uninstaller","AIDA64 Business","图吧工具箱","NVIDIA App",
            "Hills Lite","UU远程","CloudDrive","Cockpit Tools","ReNamer","命令提示符",
            "任务管理器","CW Token 详情采集器","Windows PowerShell","RustDesk"
        });
        group("系统工具",new[]{
            "控制面板","Microsoft Store","Start11","记事本","WorkBuddy","计算器","Snipaste","洋芋田图像工具箱"
        });
        group("休闲娱乐",new[]{
            "Diodos","雷神加速器","黑神话：悟空","极限竞速：地平线 6","Steam"
        });
        return groups;
    }
}

