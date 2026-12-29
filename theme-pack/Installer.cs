using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly:AssemblyTitle("SunnyDock Theme Installer")]
[assembly:AssemblyVersion("1.2.11.0")]
[assembly:AssemblyCompany("xudong7587")]

namespace SunnyDockTheme {
    internal sealed class Installer:Form {
        readonly Bundle bundle;
        readonly string local;
        readonly Label note;
        readonly Button apply,add;
        bool installing,done;
        static readonly Color Ink=Color.FromArgb(28,39,59),Muted=Color.FromArgb(78,92,115);

        [STAThread] static int Main(string[] args){
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try{
                using(var pack=Bundle.Open()){
                    if(args.Length==1&&args[0]=="/test"){pack.Verify();return 0;}
                    if(args.Length!=0)return 2;
                    var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var app=Bundle.Locate(local);
                    if(app==null)throw new FileNotFoundException("请先为当前用户安装 SunnyDock，再运行此主题包。\n官网下载地址 https://dunn.fun/sunnydock/");
                    using(var window=new Installer(pack,local,Bundle.SupportsApply(app)))
                        Application.Run(window);
                }
                return 0;
            }catch(Exception ex){
                if(args.Length==0)MessageBox.Show(ex.Message,"SunnyDock 主题安装",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return 1;
            }
        }
        Label Caption(string text,int y,int height,float size,Color ink,bool bold=false){
            var label=new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,
                ForeColor=ink,Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular)};
            label.SetBounds(28,y,492,height);Controls.Add(label);return label;
        }
        Button ActionButton(string title,int x,bool primary){
            var b=new Button{Text=title,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,
                Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold),
                BackColor=primary?Color.FromArgb(28,104,220):Color.FromArgb(235,241,251),
                ForeColor=primary?Color.White:Color.FromArgb(34,81,150)};
            b.SetBounds(x,273,136,41);b.FlatAppearance.BorderSize=0;
            Controls.Add(b);return b;
        }
        Installer(Bundle pack,string local,bool canApply){
            this.local=local;bundle=pack;
            SuspendLayout();
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(548,338);StartPosition=FormStartPosition.CenterScreen;
            Text="SunnyDock  ·  图标主题";BackColor=Color.White;
            Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedSingle;
            Caption(pack.Design.Name,17,46,20,Ink,true);
            Caption(pack.IconCount+" 张图标    ·    "+pack.Design.Icons.Count+" 条匹配规则    ·    仅供 SunnyDock 个人使用",
                65,28,10,Muted);
            var art=pack.Design.Icons.Select(i=>i.Asset).Distinct().ToArray();
            for(int n=0;n<Math.Min(7,art.Length);n++){
                var pic=new PictureBox{SizeMode=PictureBoxSizeMode.Zoom};
                pic.SetBounds(28+n*72,108,60,60);
                using(var stream=new MemoryStream(pack.Picture(art[n])))
                using(var image=Image.FromStream(stream)){
                    var preview=new Bitmap(180,180);
                    using(var g=Graphics.FromImage(preview)){
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.DrawImage(image,0,0,180,180);
                    }
                    pic.Image=preview;
                }
                pic.Disposed+=delegate{pic.Image.Dispose();};
                Controls.Add(pic);
            }
            note=Caption(canApply
                ?"已找到 SunnyDock。加入主题库会保留当前外观。\n选择「安装并应用」会启动 SunnyDock 并替换匹配的图标。"
                :"已找到 SunnyDock。加入主题库后可在设置中手动应用。\n更新到 1.1.22 或更高版本即可在安装时应用。",
                187,67,10,Muted);
            add=ActionButton("加入主题库",canApply?236:384,true);
            apply=ActionButton("安装并应用",384,false);
            apply.Visible=canApply;
            add.Click+=delegate{if(done)Close();else Install(false);};
            apply.Click+=delegate{Install(true);};
            AcceptButton=add;
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(installing&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
            ResumeLayout(false);
        }
        async void Install(bool activate){
            if(installing||done)return;
            installing=true;add.Enabled=apply.Enabled=false;
            UseWaitCursor=true;note.Text="正在校验并安装主题…";
            try{
                string name=await Task.Run(()=>bundle.Install(local));
                done=true;
                add.Text="完成";add.Left=apply.Left;apply.Visible=false;
                note.Text="「"+name+"」已加入主题库。\n在设置 → 图标 → 本机主题中选择它，点击「应用整套」。";
                if(activate){
                    using(var p=Bundle.RequestApply(local,name)){
                        if(p==null)throw new IOException("请在 SunnyDock 设置中手动应用主题。");
                    }
                    note.Text="已安装「"+name+"」，并已通知 SunnyDock 应用图标。\n之后可在设置 → 图标 → 本机主题中切换。";
                }
            }catch(Exception ex){
                note.Text=(done?"主题已安装，未能自动应用。":"安装未完成。")+"\n"+ex.Message;
            }finally{
                installing=false;UseWaitCursor=false;add.Enabled=apply.Enabled=true;add.Focus();
            }
        }
    }
}
