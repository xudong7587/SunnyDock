using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading;
[assembly:AssemblyTitle("SunnyDock Setup")]
[assembly:AssemblyVersion("1.0.0.0")]
[assembly:AssemblyCompany("xudong7587")]
class Setup {
 static string Folder(Environment.SpecialFolder f){return Environment.GetFolderPath(f);}
 static void Link(string dir,string name,string exe,string args){
    Directory.CreateDirectory(dir);
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    dynamic link=shell.CreateShortcut(Path.Combine(dir,name+".lnk"));
    link.TargetPath=exe;link.Arguments=args;link.WorkingDirectory=Path.GetDirectoryName(exe);link.Save();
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
       if(MessageBox.Show("安装 SunnyDock 和配套图标并设置登录时启动？\n\n运行时将隐藏 Windows 任务栏。按 Ctrl + Alt + F12 可退出并恢复。\n如已安装，请先保存工作并退出旧版。","SunnyDock 1.0",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return 0;
       foreach(var p in Process.GetProcessesByName("SunnyDock"))if(!p.HasExited)throw new Exception("请先退出正在运行的 SunnyDock，再重试。");
       Extract(dir,Path.Combine(local,"SunnyDock"));
       string menu=Path.Combine(Folder(Environment.SpecialFolder.Programs),"SunnyDock");
       Link(menu,"SunnyDock",exe,"");Link(menu,"恢复 Windows 任务栏",exe,"/restore");
       Link(Folder(Environment.SpecialFolder.Startup),"SunnyDock",exe,"");
       var main=Process.Start(exe);Thread.Sleep(2300);
       if(main.HasExited){
          File.Delete(Path.Combine(Folder(Environment.SpecialFolder.Startup),"SunnyDock.lnk"));
          Process.Start(exe,"/restore");throw new Exception("启动失败，已请求恢复任务栏。请确认系统为 Windows 11 x64。");
       }
       return 0;
    }catch(Exception e){
       if(args.Length==0)MessageBox.Show(e.Message,"SunnyDock 安装未完成");
       return 1;
    }
 }
}
