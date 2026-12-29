using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading;
using System.Security.Principal;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
[assembly:AssemblyTitle("SunnyDock Setup")]
[assembly:AssemblyVersion("1.2.11.0")]
[assembly:AssemblyFileVersion("1.2.11.0")]
[assembly:AssemblyCompany("xudong7587")]
class Setup {
 static readonly string[] Binaries={
    "SunnyDock.exe","SunnyDock.Tools.exe",
    @"webview2\Microsoft.Web.WebView2.Core.dll",
    @"webview2\Microsoft.Web.WebView2.Wpf.dll",
    @"webview2\WebView2Loader.dll"
 };
 delegate bool WindowVisitor(IntPtr window,IntPtr state);
 [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor callback,IntPtr state);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int process);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder text,int length);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);

 static List<int> Running(string dir,string name,int session){
    var ids=new List<int>();
    string path=Path.Combine(dir,name+".exe");
    foreach(var p in Process.GetProcessesByName(name))using(p){
       try{
          if(p.SessionId!=session||p.HasExited)continue;
          if(String.Equals(p.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))ids.Add(p.Id);
          else if(name=="SunnyDock")throw new IOException("请先退出在其他目录运行的 SunnyDock。");
       }catch(InvalidOperationException){if(!p.HasExited)throw;}
        catch(System.ComponentModel.Win32Exception){if(!p.HasExited)throw;}
    }
    return ids;
 }
 static bool HasEditor(List<int> shell,List<int> tools){
    bool found=false;
    bool complete=EnumWindows(delegate(IntPtr h,IntPtr unused){
       int pid;
       GetWindowThreadProcessId(h,out pid);
       if((!shell.Contains(pid)&&!tools.Contains(pid))||!IsWindowVisible(h))return true;
       var title=new StringBuilder(128);
       GetWindowText(h,title,title.Capacity);
       string text=title.ToString();
       found=text.StartsWith("SunnyDock 设置",StringComparison.Ordinal)||
             text.StartsWith("SunnyDock 主题工作室",StringComparison.Ordinal)||
             text.StartsWith("SunnyDock · 图像服务",StringComparison.Ordinal);
       return !found;
    },IntPtr.Zero);
    if(!complete&&!found)throw new IOException("无法确认 SunnyDock 是否有未关闭的窗口。");
    return found;
 }
 static void Signal(string name){
    try{
       using(var e=EventWaitHandle.OpenExisting(name,System.Security.AccessControl.EventWaitHandleRights.Modify))e.Set();
    }catch(WaitHandleCannotBeOpenedException){}
 }
 static bool WaitForDock(string dir){
    int session;
    using(var self=Process.GetCurrentProcess())session=self.SessionId;
    var timer=Stopwatch.StartNew();
    for(;;){
       var shell=Running(dir,"SunnyDock",session);
       var tools=Running(dir,"SunnyDock.Tools",session);
       if(shell.Count==0&&tools.Count==0)return true;
       // Older shells host their own editors. A Start host can also have
       // handed off to an editor. Never terminate either process forcibly.
       if(HasEditor(shell,tools))return false;
       if(timer.ElapsedMilliseconds>=15000)throw new IOException("SunnyDock 仍在退出，请稍后重试。");
       if(shell.Count!=0)Signal(@"Local\SunnyDock.Exit.2026");
       else foreach(int pid in tools){
          Signal(@"Local\SunnyDock.Native.StopStart."+pid);
          Signal(@"Local\SunnyDock.Native.Dismiss."+pid);
       }
       Thread.Sleep(200);
    }
 }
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
          string root=Path.GetFullPath(entry.FullName.StartsWith("icons/",StringComparison.Ordinal)?profile:app)+Path.DirectorySeparatorChar;
          string path=Path.GetFullPath(Path.Combine(root,entry.FullName));
          if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
          Directory.CreateDirectory(Path.GetDirectoryName(path));
          entry.ExtractToFile(path,true);
       }
    }
 }
 static bool ValidPayload(string app,string profile){
    foreach(string name in Binaries){
       var file=new FileInfo(Path.Combine(app,name));
       if(!file.Exists||file.Length==0)return false;
    }
    string icons=Path.Combine(profile,"icons");
    return File.Exists(Path.Combine(icons,"index.json"))&&File.Exists(Path.Combine(icons,"LICENSE.txt"))&&
           Directory.GetFiles(icons,"sunny-*.png").Length>0&&File.Exists(Path.Combine(app,"LICENSE"))&&
           File.Exists(Path.Combine(app,@"webview2\LICENSE.txt"))&&File.Exists(Path.Combine(app,@"webview2\NOTICE.txt"))&&
           File.Exists(Path.Combine(app,"README.md"))&&File.Exists(Path.Combine(app,@"studio-web\appearance\liquid-glass-LICENSE.txt"))&&
           File.Exists(Path.Combine(app,@"studio-web\appearance\liquid-glass-NOTICE.txt"));
 }
 // The extracted files and backups are on the same volume as the install.
 // Replace only named package files. Never swap or erase the user's profile.
 static void Publish(string source,string target,Stack<Action> undo){
    foreach(string item in Directory.GetFiles(source,"*",SearchOption.AllDirectories)){
       string path=Path.Combine(target,item.Substring(source.Length+1));
       Directory.CreateDirectory(Path.GetDirectoryName(path));
       if(File.Exists(path)){
          string previous=item+".previous";
          File.Replace(item,path,previous);
          undo.Push(delegate{File.Replace(previous,path,null);});
       }else{
          File.Move(item,path);
          undo.Push(delegate{File.Delete(path);});
       }
    }
 }
 static int InstallFiles(string local,string dir,bool check,bool interactive){
    string stage=Path.Combine(check?Path.GetTempPath():local,"SunnyDock-Setup-"+Guid.NewGuid().ToString("N"));
    string app=Path.Combine(stage,"app"),profile=Path.Combine(stage,"profile");
    bool keep=false;
    try{
       Extract(app,profile);
       if(!ValidPayload(app,profile))throw new InvalidDataException("安装包缺少程序或配套资源。");
       if(check)return 0;
       if(!WaitForDock(dir)){
          if(interactive)MessageBox.Show("请先保存工作，关闭 SunnyDock 设置和主题工作室后再重试。","SunnyDock 安装未完成");
          return 4;
       }
       foreach(string name in Binaries){
          string path=Path.Combine(dir,name);
          if(File.Exists(path))using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
       }
       var undo=new Stack<Action>();
       try{
          Publish(profile,Path.Combine(local,"SunnyDock"),undo);
          Publish(app,dir,undo);
       }catch{
          while(undo.Count>0)try{undo.Pop()();}catch{keep=true;}
          if(keep)throw new IOException("安装未完成，已保留备份文件。\n"+stage);
          throw;
       }
       return 0;
    }finally{
       if(!keep&&Directory.Exists(stage))Directory.Delete(stage,true);
    }
 }
 [STAThread] static int Main(string[] args){
    Application.EnableVisualStyles();
    try{
       if(Environment.OSVersion.Platform!=PlatformID.Win32NT||!Environment.Is64BitOperatingSystem)throw new Exception("请使用 64 位 Windows。");
       string local=Folder(Environment.SpecialFolder.LocalApplicationData);
       string dir=Path.Combine(local,"Programs","SunnyDock"),exe=Path.Combine(dir,"SunnyDock.exe");
       if(args.Length>1)return 2;
       string mode=args.Length==1?args[0].ToLowerInvariant():"";
       if(mode=="/testlogin"){LoginTask(exe,true);return 0;}
       if(mode=="/check"||mode=="/test")return InstallFiles(local,dir,true,false);
       // Explicit local upgrade. Fresh installs still require confirmation.
       bool installOnly=mode=="/updateonly";
       bool update=installOnly||mode=="/update";
       if(!update&&args.Length!=0)return 2;
       if(update&&!File.Exists(exe))return 3;
       if(!update&&MessageBox.Show("安装 SunnyDock 和配套图标，并为当前用户设置登录时启动？\n\n将使用 Windows 任务计划程序加快启动，若不可用则使用启动文件夹。\n运行时会隐藏 Dock 所在屏幕的系统任务栏，单按 Win 键开关 SunnyDock 开始菜单。按 Ctrl + Alt + F12 可退出并恢复。\n安装程序会请求旧版正常退出，请先保存工作并关闭设置和主题工作室。","SunnyDock 1.2.11",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return 0;
       int result=InstallFiles(local,dir,false,!update);
       if(result!=0)return result;
       string menu=Path.Combine(Folder(Environment.SpecialFolder.Programs),"SunnyDock");
       Link(menu,"SunnyDock",exe,"");Link(menu,"恢复 Windows 任务栏",exe,"/restore");
       // During troubleshooting keep the existing login preference and
       // Windows taskbar untouched until the next explicit launch.
       if(installOnly)return 0;
       // Allow the first scan (up to 2.2 s) and guard handshake (4 s).
       using(var main=Process.Start(new ProcessStartInfo(exe){WorkingDirectory=dir,UseShellExecute=false})){
          if(main.WaitForExit(7000)){
             Process.Start(exe,"/restore");throw new Exception("启动失败，已请求恢复任务栏。请确认系统为 Windows 11 x64。");
          }
       }
       AutoStart(exe);
       return 0;
    }catch(Exception e){
       if(args.Length==0)MessageBox.Show(e.Message,"SunnyDock 安装未完成");
       return 1;
    }
 }
}
