using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

public sealed partial class Workshop {
    internal static void CheckKeyDialog(Window owner,bool render){GeneratorDialog.Verify(owner,render);}
    sealed partial class GeneratorDialog {
        internal static void Verify(Window owner,bool render){
            if(!Shell.StudioTesting)throw new InvalidOperationException();
            var editor=new GeneratorDialog(owner);
            var surface=(Viewbox)editor.dialog.Content;
            editor.NewEntry();editor.NewEntry();
            var a=editor.entries[0];var b=editor.entries[1];
            a.name.Text="我的项目";b.name.Text="工作室";
            a.secret.Password="sk-offline-a";b.secret.Password="sk-offline-b";
            b.use.IsChecked=true;
            DockChecks.Check(editor.active==b.id&&!a.use.IsChecked.Value,"single selection");
            editor.SaveChanges();
            var again=new GeneratorDialog(owner);
            DockChecks.Check(again.active==b.id&&again.entries.Count==2&&again.entries.All(e=>e.secret.Password.Length==0),
                "no saved key reappears in password fields");
            again.entries[0].use.IsChecked=true;
            again.entries[0].name.Text="个人项目";
            surface=(Viewbox)again.dialog.Content;
            surface.Measure(new Size(684,542));surface.Arrange(new Rect(0,0,684,542));surface.UpdateLayout();
            if(render)DockChecks.Save(surface,684,542,"image-keys.png");
            again.dialog.Close();
            DockChecks.Check(LocalGenerator.GetSettings().active==b.id,"cancelled edit did not change selection");
            Console.WriteLine("PASS key dialog add, select, save, reopen, cancel");
        }
    }
}
public partial class QuotaFace {
    internal static void CheckDial(bool render){
        var all=new StackPanel();
        foreach(bool white in new[]{false,true}){
            var row=new StackPanel{Orientation=Orientation.Horizontal,Background=white?Brushes.MidnightBlue:Brushes.AliceBlue};
            all.Children.Add(row);
            foreach(int p in new[]{0,7,25,40,50,75,99,100}){
                var dial=new QuotaFace{Width=68,Height=68,Margin=new Thickness(3),LightInk=white,
                    remaining="3d 8h",shown=new Sample{Weekly=p}};
                dial.BuildDial(p,false);
                var b=dial.badge;double x=b.X+b.Width/2,y=b.Y+b.Height/2;
                DockChecks.Check(Math.Abs(x*x+y*y-Radius*Radius)<.001&&b.Left>=-50&&b.Right<=50&&
                    b.Top>=-50&&b.Bottom<=50,"badge centered on track");
                row.Children.Add(dial);
            }
        }
        all.Measure(new Size(592,148));all.Arrange(new Rect(0,0,592,148));all.UpdateLayout();
        if(render)DockChecks.Save(all,592,148,"dial.png");
        Console.WriteLine("PASS usage badge alignment and bounds");
    }
}
