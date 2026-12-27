using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// DockChecks owns the disposable profile. Never point Shell.Dir, or the
// process-local test pipe derived from it, at a supplied fixture.
internal static class ThemeActivationChecks {
    static void Check(bool value,string message){DockChecks.Check(value,"theme activation: "+message);}
    static bool Send(string id){
        var ui=Dispatcher.CurrentDispatcher;
        var frame=new DispatcherFrame();
        var task=Task.Run(()=>ThemeActivation.Forward(id));
        task.ContinueWith(t=>ui.BeginInvoke(new Action(()=>frame.Continue=false)));
        Dispatcher.PushFrame(frame);
        return task.GetAwaiter().GetResult();
    }
    static void CopyFixture(string series,string icons){
        string source=Environment.GetEnvironmentVariable("SUNNYDOCK_TEST_THEME_DIR");
        Check(!String.IsNullOrWhiteSpace(source)&&Path.IsPathRooted(source),"set SUNNYDOCK_TEST_THEME_DIR to an extracted test package");
        string live=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SunnyDock");
        Check(!String.Equals(new DirectoryInfo(source).FullName.TrimEnd('\\'),live,StringComparison.OrdinalIgnoreCase),"refusing the live profile");
        string file=Directory.GetFiles(Path.Combine(source,"workshop","themes"),"*.json").Single();
        Directory.CreateDirectory(series);Directory.CreateDirectory(icons);
        File.Copy(file,Path.Combine(series,Path.GetFileName(file)));
        foreach(string png in Directory.GetFiles(Path.Combine(source,"icons"),"*.png"))
            File.Copy(png,Path.Combine(icons,Path.GetFileName(png)));
    }
    internal static int Run(bool fixture){
        Check(Shell.StudioTesting,"requires an isolated test profile");
        string series=Path.Combine(Shell.Dir,"workshop","themes"),icons=Path.Combine(Shell.Dir,"icons");
        string config=Path.Combine(Shell.Dir,"glass.json");
        Check(!File.Exists(config)&&!Directory.Exists(series),"requires a fresh profile");
        if(fixture)CopyFixture(series,icons);
        else{
            string png=LocalStudio.Store(BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[]{12,23,34,255},4));
            var theme=new DockTheme{Name="独立测试",Style="per-theme prompt"};
            theme.Icons.Add(new DockDesign{Key="win",Asset=png});
            theme.Icons.Add(new DockDesign{Key="cw",Asset=png});
            LocalStudio.SaveSeries(theme);
        }
        string file=Directory.GetFiles(series,"*.json").Single(),id=Path.GetFileNameWithoutExtension(file),parsed;
        Check(ThemeActivation.Parse(new[]{"/applyTheme",id},out parsed)&&parsed==id,"parse");
        Check(ThemeActivation.Parse(new[]{"/restore"},out parsed)&&parsed==null,"regular options");
        Check(!ThemeActivation.Parse(new[]{"/applyTheme",id,"/restore"},out parsed),"conflicting options");
        foreach(string invalid in new[]{"",id+"0",id+"\n",id.Substring(1),new string('A',64),"../"+id.Substring(3)})
            Check(!ThemeActivation.Parse(new[]{"/applyTheme",invalid},out parsed),"malformed id");
        var saved=Looks.data;int revision=Looks.revision;
        try{
            var installed=LocalStudio.InstalledTheme(id);
            var expected=LocalStudio.Matching(installed);
            Check(expected.Count>0&&(fixture||expected.Count==1),"usable assets");
            if(fixture)foreach(var icon in expected)Check(LocalStudio.Thumb(icon.Asset)!=null,"decode package PNG");
            Looks.data=new Looks{iconSize=37,primaryOnly=true};
            Looks.data.widgetThemes["up"]=false;
            Looks.data.art["unrelated"]="preserve.png";
            using(var activation=new ThemeActivation(Dispatcher.CurrentDispatcher)){
                string wrong=new string('0',64);
                File.Copy(file,Path.Combine(series,wrong+".json"));
                Check(!activation.ApplyAsync(wrong).GetAwaiter().GetResult()&&!File.Exists(config),"mismatched name");
                Check(activation.ApplyAsync(id).GetAwaiter().GetResult(),"cold launch");
                Check(!Looks.data.art.ContainsKey("cw"),"dynamic widget");
                string removed=Path.Combine(icons,expected[0].Asset);
                File.Move(removed,removed+".bak");
                byte[] before=File.ReadAllBytes(config);
                Check(!Send(id)&&File.ReadAllBytes(config).SequenceEqual(before),"missing PNG cannot partially apply");
                File.Move(removed+".bak",removed);
                Looks.data.art.Remove(expected[0].Key);
                Check(Send(id),"running instance");
                Check(Looks.revision==revision+2,"exactly two commits");
                Check(expected.All(d=>Looks.data.art[d.Key]==d.Asset),"matching artwork");
                Check(Looks.data.art["unrelated"]=="preserve.png"&&Looks.data.iconSize==37&&Looks.data.primaryOnly&&
                    !Looks.data.widgetThemes["up"],"preserve other assignments and preferences");
                var reply=StudioApi.Handle("POST","/native/installedTheme",Encoding.UTF8.GetBytes("{\"id\":\""+id+"\"}")).GetAwaiter().GetResult();
                Check(reply.Status==200,"refresh the open Studio library");
            }
            Console.WriteLine("PASS theme activation, cold + running, icons="+expected.Count);
            return 0;
        }finally{
            Looks.data=saved;Looks.revision=revision;
            File.Delete(config);File.Delete(file);File.Delete(Path.Combine(series,new string('0',64)+".json"));
        }
    }
}
