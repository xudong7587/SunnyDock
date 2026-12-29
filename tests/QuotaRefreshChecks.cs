using System;
using System.IO;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal static class QuotaRefreshChecks {
    internal static void Run(){
        if(!Shell.StudioTesting)throw new InvalidOperationException();
        var path=Path.Combine(Shell.Dir,"native-quota.txt");
        var profile=Looks.data.codexBound;
        try{
            Looks.data.codexBound=true;
            var unix=DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds();
            var reply=new JavaScriptSerializer().Deserialize<Map>(
                "{\"rateLimitsByLimitId\":{\"codex\":{}},\"rateLimits\":{\"primary\":{\"usedPercent\":3,"+
                "\"windowDurationMins\":10080,\"resetsAt\":"+unix+"}}}");
            var sample=QuotaFace.ParseLimits(reply);
            DockChecks.Check(sample.Weekly==97&&sample.Session==-1,"weekly-only response without profile lookup");
            DockChecks.Check(QuotaCache.Publish(sample),"background fetch writes quota");
            var cached=QuotaCache.Read();
            DockChecks.Check(cached.Weekly==97&&cached.Reset==sample.Reset,"cache roundtrip with deadline");
            var before=File.ReadAllText(path);
            DockChecks.Check(!QuotaCache.Publish(new QuotaFace.Sample())&&File.ReadAllText(path)==before,
                "empty response keeps prior sample");
            sample.Account="masked@example.invalid";sample.Session=28;sample.Weekly=54;
            DockChecks.Check(QuotaCache.Publish(sample)&&QuotaCache.Read().Weekly==54&&QuotaCache.Read().Session==28&&
                !File.ReadAllText(path).Contains("example"),"manual refresh replaces shared limits without identity");
            File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(-11));
            DateTime last;
            DockChecks.Check(QuotaCache.Read(out last)==null&&last==File.GetLastWriteTime(path),"expired sample retains timestamp only");
            File.WriteAllText(path,"80|4h|65|1");
            DockChecks.Check(QuotaCache.Read()==null,"weekly reset invalidates stale percentage");
            File.WriteAllText(path,"44|4h|81");
            DockChecks.Check(QuotaCache.Read().Weekly==44,"old three-field cache stays readable");
            Looks.data.codexBound=false;
            DockChecks.Check(!QuotaCache.Publish(sample)&&QuotaCache.Read(out last)==null&&last==default(DateTime),"unbound cannot read or republish");
            foreach(var method in new[]{"account/read","account/rateLimits/read"})
                DockChecks.Check(CodexClient.RetryRead(method,"error sending request for url")&&
                    !CodexClient.RetryRead(method,"401 Unauthorized")&&!CodexClient.RetryRead(method,"429 Too Many Requests"),
                    "only transient network failures retry");
            DockChecks.Check(!CodexClient.RetryRead("account/login/start","error sending request")&&
                !CodexClient.RetryRead("account/logout","timed out"),"no repeated sign-in or sign-out");
            Console.WriteLine("PASS quota direct read, shared cache, reset, unbind and transient failure policy");
        }finally{QuotaCache.Clear();Looks.data.codexBound=profile;}
    }
}
