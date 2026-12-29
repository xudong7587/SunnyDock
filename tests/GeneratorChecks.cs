using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Edit=LocalGenerator.KeyEdit;

// Only synthetic credentials, the isolated DockChecks directory and local DPAPI.
internal static class GeneratorChecks {
    const string First="sk-fake-offline-first",Second="sk-fake-offline-second",Env="sk-fake-offline-env";
    static string PathToKeys {get{return Path.Combine(Shell.Dir,"generator.key");}}
    static void Check(bool ok,string message){DockChecks.Check(ok,"generator: "+message);}
    static Edit Row(string id,string name,string key=null){return new Edit{id=id,name=name,key=key};}
    static void NoSecrets(string text){
        Check(!text.Contains(First)&&!text.Contains(Second)&&!text.Contains(Env),"secret disclosed");
    }
    static void Reject(Action save){
        var before=File.ReadAllBytes(PathToKeys);
        try{save();}
        catch(InvalidOperationException ex){
            NoSecrets(ex.Message);
            Check(before.SequenceEqual(File.ReadAllBytes(PathToKeys)),"rejected change modified storage");
            return;
        }
        throw new InvalidOperationException("generator: invalid change accepted");
    }
    static void WriteFixture(string payload){
        var bytes=Encoding.UTF8.GetBytes(payload);
        try{File.WriteAllBytes(PathToKeys,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));}
        finally{Array.Clear(bytes,0,bytes.Length);}
    }
    static void Stored(bool first,bool second){
        var encrypted=File.ReadAllBytes(PathToKeys);
        NoSecrets(Encoding.UTF8.GetString(encrypted));
        var bytes=ProtectedData.Unprotect(encrypted,null,DataProtectionScope.CurrentUser);
        try{
            var raw=Encoding.UTF8.GetString(bytes);
            Check(raw.StartsWith("\0SunnyDock.Keys.v2\n",StringComparison.Ordinal),"versioned DPAPI payload");
            Check(raw.Contains(First)==first&&raw.Contains(Second)==second&&!raw.Contains(Env),"persisted local keys");
        }finally{Array.Clear(bytes,0,bytes.Length);}
        NoSecrets(new JavaScriptSerializer().Serialize(LocalGenerator.GetSettings()));
    }
    internal static void Run(){
        GeneratedIconChecks.Run();
        var modelPath=Path.Combine(Shell.Dir,"generator.model");
        Check(Shell.StudioTesting&&!File.Exists(PathToKeys)&&!File.Exists(modelPath),"requires a fresh isolated profile");
        try{
            LocalGenerator.TestEnvironment=null;
            Check(!LocalGenerator.Ready&&LocalGenerator.Model=="gpt-image-2.5-flare","defaults");
            LocalGenerator.TestEnvironment=Env;
            var state=LocalGenerator.GetSettings();
            Check(state.active=="env"&&state.keys.Single().environment&&!File.Exists(PathToKeys),"environment only");
            NoSecrets(new JavaScriptSerializer().Serialize(state));

            File.WriteAllText(modelPath,"custom-model");
            WriteFixture(First);
            var before=File.ReadAllBytes(PathToKeys);
            state=LocalGenerator.GetSettings();
            string a=state.keys.Single(k=>!k.environment).id,b=Guid.NewGuid().ToString("N");
            Check(state.active==a&&state.model=="custom-model"&&LocalGenerator.Ready,"local token precedes environment");
            Check(before.SequenceEqual(File.ReadAllBytes(PathToKeys)),"cancelling migration keeps legacy bytes");
            var rows=new[]{Row(a,"工作"),Row(b,"Personal",Second)};
            string version=state.version;
            state=LocalGenerator.SaveSettings(state.model,a,rows,version);
            Check(rows[0].key==null&&state.active==a&&state.keys.Length==3,"add keeps selection and never fills a password field");
            Stored(true,true);
            Reject(()=>LocalGenerator.SaveSettings(state.model,a,rows,version));
            Reject(()=>LocalGenerator.SaveSettings(state.model,a,new[]{Row(a,"Personal"),Row(b,"personal")}));
            Reject(()=>LocalGenerator.SaveSettings(state.model,a,new[]{Row(a,First)}));
            Reject(()=>LocalGenerator.SaveSettings(Second,a,rows));
            Reject(()=>LocalGenerator.SaveSettings(state.model,a,new[]{Row(a,"工作","invalid key")}));
            Reject(()=>LocalGenerator.SaveSettings(state.model,a,new[]{Row(a,"工作"),Row(a,"重复")}));
            Reject(()=>LocalGenerator.SaveSettings(state.model,a,new[]{Row(b,"仅剩一项")}));
            Reject(()=>LocalGenerator.SaveSettings(state.model,"env",new[]{Row("env","环境",Second)}));
            Reject(()=>LocalGenerator.SaveSettings(state.model,"",new[]{Row(Guid.NewGuid().ToString("N"),"无值")}));

            rows=new[]{Row(b,"个人"),Row(a,"项目")};
            state=LocalGenerator.SaveSettings(state.model,b,rows,state.version);
            var saved=LocalGenerator.GetSettings();
            Check(saved.version==state.version&&saved.active==b&&saved.keys[0].name=="个人"&&saved.model=="custom-model",
                "switch and rename across reload");
            Stored(true,true);
            rows=new[]{Row(a,"项目")};
            state=LocalGenerator.SaveSettings("new-model","",rows,state.version);
            Check(!LocalGenerator.Ready&&LocalGenerator.Model=="new-model","delete active does not select a different account");
            Stored(true,false);
            state=LocalGenerator.SaveSettings(state.model,"env",rows,state.version);
            Check(LocalGenerator.Ready&&state.active=="env","explicit environment selection");
            Stored(true,false);
            LocalGenerator.TestEnvironment=null;
            Check(!LocalGenerator.Ready&&LocalGenerator.GetSettings().active=="","missing environment does not select a local key");
            LocalGenerator.TestEnvironment=Env;
            state=LocalGenerator.SaveSettings(state.model,a,new[]{Row(a,"项目",Second)},state.version);
            Stored(false,true);
            state=LocalGenerator.SaveSettings(state.model,"",new Edit[0],state.version);
            Check(!LocalGenerator.Ready&&state.keys.Single().environment,"empty local list does not reactivate environment");
            Stored(false,false);
            Check(Directory.GetFiles(Shell.Dir,"generator.key.*.tmp").Length==0,"no temporary files left");

            foreach(string invalid in new[]{"bad legacy key","\0SunnyDock.Keys.v9\n{}","\0SunnyDock.Keys.v2\n{"}){
                WriteFixture(invalid);
                Check(!LocalGenerator.Ready&&LocalGenerator.GetSettings().error.Length!=0,"unreadable file fails closed");
                Reject(()=>LocalGenerator.SaveSettings("",a,new[]{Row(a,"覆盖",First)}));
            }
            File.WriteAllBytes(PathToKeys,new byte[0]);
            Check(!LocalGenerator.Ready&&LocalGenerator.GetSettings().error.Length!=0,"empty file fails closed");
            Console.WriteLine("PASS offline generator migration, key selection, edits, deletion and DPAPI storage");
        }finally{
            LocalGenerator.TestEnvironment=null;
            File.Delete(PathToKeys);File.Delete(modelPath);
        }
    }
}
