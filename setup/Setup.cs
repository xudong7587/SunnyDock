using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading;
using System.Security.Principal;
[assembly:AssemblyTitle("SunnyDock Setup")]
[assembly:AssemblyVersion("1.1.19.0")]
[assembly:AssemblyCompany("xudong7587")]
class Setup {
 static string Folder(Environment.SpecialFolder f){return Environment.GetFolderPath(f);}
 static void Link(string dir,string name,string exe,string args){
    Directory.CreateDirectory(dir);
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    dynamic link=shell.CreateShortcut(Path.Combine(dir,name+".lnk"));
    link.TargetPath=exe;link.Arguments=args;link.WorkingDirectory=Path.GetDirectoryName(exe);link.Save();
 }
 // Avoid waiting for Explorer's delayed Startup folder queue. Run only
 // for this interactive user, without elevation or stored credentials.
 static void LoginTask(string exe,bool validateOnly){
    using(var user=WindowsIdentity.GetCurrent()){
       dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
       service.Connect();
       dynamic task=service.NewTask(0);
       task.RegistrationInfo.Description="用户登录后启动 SunnyDock 桌面程序";
       task.Principal.UserId=user.User.Value;
       task.Principal.LogonType=3; // TASK_LOGON_INTERACTIVE_TOKEN
       task.Principal.RunLevel=0;
       task.Settings.DisallowStartIfOnBatteries=false;
       task.Settings.StopIfGoingOnBatteries=false;
       task.Settings.ExecutionTimeLimit="PT0S";
       task.Settings.MultipleInstances=2; // Ignore a second login while running.
       dynamic trigger=task.Triggers.Create(9);
       trigger.UserId=user.User.Value;
       dynamic action=task.Actions.Create(0);
       action.Path=exe;
       action.WorkingDirectory=Path.GetDirectoryName(exe);
       // TASK_VALIDATE_ONLY never registers a task.
       service.GetFolder(@"\").RegisterTaskDefinition("SunnyDock - "+user.User.Value,task,
            validateOnly?1:6,user.User.Value,null,3,null);
    }
 }
 static void AutoStart(string exe){
    string dir=Folder(Environment.SpecialFolder.Startup);
    try{LoginTask(exe,false);}
    catch{Link(dir,"SunnyDock",exe,"");return;}
    // Only retire the shortcut created by an earlier SunnyDock install.
    string file=Path.Combine(dir,"SunnyDock.lnk");
    if(!File.Exists(file))return;
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    if(String.Equals((string)shell.CreateShortcut(file).TargetPath,exe,StringComparison.OrdinalIgnoreCase))
        File.Delete(file);
 }
 static void Extract(string app,string profile){
    using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))
    using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
       foreach(var entry in zip.Entries){
          if(entry.Name.Length==0)continue;
          string root=Path.GetFullPath(entry.FullName.StartsWith("icons/")?profile:app)+Path.DirectorySeparatorChar;
          string path=Path.GetFullPath(Path.Combine(root,entry.FullName));
          if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
          Directory.CreateDirectory(Path.GetDirectoryName(path));
          entry.ExtractToFile(path,true);
       }
    }
 }
 [STAThread] static int Main(string[] args){
    Application.EnableVisualStyles();
    try{
       if(args.Length==1&&args[0]=="/testLogin"){
          LoginTask(Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData),"Programs","SunnyDock","SunnyDock.exe"),true);
          return 0;
       }
       if(args.Length==1&&args[0]=="/test"){
          string temp=Path.Combine(Path.GetTempPath(),"SunnyDock-Test-"+Guid.NewGuid().ToString("N"));
          try{
             Extract(temp,temp);
             return File.Exists(Path.Combine(temp,"SunnyDock.exe"))&&Directory.GetFiles(Path.Combine(temp,"icons"),"*.png").Length>0?0:2;
          }finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
       }
       if(Environment.OSVersion.Platform!=PlatformID.Win32NT||!Environment.Is64BitOperatingSystem)throw new Exception("请使用 64 位 Windows。");
       string local=Folder(Environment.SpecialFolder.LocalApplicationData);
       string dir=Path.Combine(local,"Programs","SunnyDock"),exe=Path.Combine(dir,"SunnyDock.exe");
       // Explicit local upgrade. Fresh installs still require confirmation.
       bool installOnly=args.Length==1&&args[0]=="/updateOnly";
       bool update=installOnly||(args.Length==1&&args[0]=="/update");
       if(update&&!File.Exists(exe))return 3;
       if(!update&&MessageBox.Show("安装 SunnyDock 和配套图标，并为当前用户设置登录时启动？\n\n将使用 Windows 任务计划程序加快启动，若不可用则使用启动文件夹。\n运行时会隐藏 Dock 所在屏幕的系统任务栏，单按 Win 键开关 SunnyDock 开始菜单。按 Ctrl + Alt + F12 可退出并恢复。\n如已安装，请先保存工作并退出旧版。","SunnyDock 1.1.19",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return 0;
       foreach(var p in Process.GetProcessesByName("SunnyDock"))if(!p.HasExited)throw new Exception("请先退出正在运行的 SunnyDock，再重试。");
       Extract(dir,Path.Combine(local,"SunnyDock"));
       string menu=Path.Combine(Folder(Environment.SpecialFolder.Programs),"SunnyDock");
       Link(menu,"SunnyDock",exe,"");Link(menu,"恢复 Windows 任务栏",exe,"/restore");
       // During troubleshooting keep the existing login preference and
       // Windows taskbar untouched until the next explicit launch.
       if(installOnly)return 0;
       var main=Process.Start(exe);Thread.Sleep(2300);
       if(main.HasExited){
          Process.Start(exe,"/restore");throw new Exception("启动失败，已请求恢复任务栏。请确认系统为 Windows 11 x64。");
       }
       AutoStart(exe);
       return 0;
    }catch(Exception e){
       if(args.Length==0)MessageBox.Show(e.Message,"SunnyDock 安装未完成");
       return 1;
    }
 }
}
