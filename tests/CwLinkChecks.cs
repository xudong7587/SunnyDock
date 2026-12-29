using System;
using System.IO;
using System.Text;

// Synthetic bridge responses only. No network or existing CW profile is needed.
internal static class CwLinkChecks {
    const string Host="https://hub.example.invalid:8443";
    const string Stats=@"{
        ""limits"": {""providers"": []},
        ""usage"": {
            ""costScope"": ""multi_device_logs"", ""deviceCount"": 3, ""usdCnyRate"": 6.75,
            ""accountUsage"": {""lifetimeTokens"": 9900000000},
            ""localPeriods"": {""day"": {""totalTokens"": 44,""costUsd"": 9}},
            ""periods"": {
                ""day"": {""totalTokens"": 10000, ""costUsd"": 0.32, ""estimated"": false},
                ""week"": {""totalTokens"": 32000, ""costUsd"": 1.25, ""estimated"": true},
                ""month"": {""totalTokens"": 90000, ""costUsd"": 3, ""costAvailable"": true},
                ""total"": {""totalTokens"": 5300000000, ""costUsd"": 1425.75, ""estimated"": true}
            }
        }
    }";

    static void Verify(QuotaValue.Snapshot s){
        DockChecks.Check(s!=null&&s.Cw&&s.Devices==3&&s.Rate==6.75,"CW global source and exchange rate");
        DockChecks.Check(s.Day.TokensAvailable&&s.Day.CostAvailable&&s.Day.Tokens==10000&&
            Math.Abs(s.Day.Usd-.32)<1e-9&&Math.Abs(s.Day.Cny-2.16)<1e-9&&!s.Day.Estimated,
            "CW period wins over local logs even when quota is missing");
        DockChecks.Check(s.Week.Estimated&&s.Week.Tokens==32000&&s.Week.Usd==1.25&&
            s.Month.Tokens==90000&&s.Month.Cny==20.25,"CW week, month and estimation flags");
        DockChecks.Check(s.Total.Tokens==5300000000L&&s.Total.Usd==1425.75&&s.Total.Estimated,
            "CW lifetime tokens stay 64-bit and the official floor is not applied twice");
    }
    static void RejectAddress(string address){
        try{CwLink.Endpoint(address);}
        catch(ArgumentException){return;}
        throw new InvalidOperationException("Unsafe CW endpoint accepted");
    }
    static void RejectStats(string json){
        try{CwLink.Parse(json);}
        catch(InvalidDataException){return;}
        throw new InvalidOperationException("Unavailable CW data was treated as zero");
    }
    static bool Contains(byte[] data,byte[] needle){
        for(int i=0;i<=data.Length-needle.Length;i++){
            int n=0;
            while(n<needle.Length&&data[i+n]==needle[n])n++;
            if(n==needle.Length)return true;
        }
        return false;
    }
    internal static void Run(){
        if(!Shell.StudioTesting)throw new InvalidOperationException();
        string path=Path.Combine(Shell.Dir,"cw-link.bin");
        DockChecks.Check(!File.Exists(path)&&!CwLink.Configured&&CwLink.ReadSaved()==null,
            "No CW account by default");
        foreach(var input in new[]{Host,Host+"/",Host+"/api/stats"})
            DockChecks.Check(CwLink.Endpoint(input).AbsoluteUri==Host+"/api/stats","Normalize CW stats path");
        DockChecks.Check(CwLink.Endpoint(Host+"/private/cw/").AbsoluteUri==Host+"/private/cw/api/stats",
            "CW reverse proxy prefix");
        foreach(var invalid in new[]{"","relative/path","http://hub.example.invalid",
            "https://user:pass@hub.example.invalid",Host+"/?key=example",Host+"/api/stats#fragment"})
            RejectAddress(invalid);
        RejectStats(@"{""limits"":{""providers"":[]}}");
        RejectStats(@"{""usage"":{""periods"":{}}}");
        RejectStats(@"{""usage"":{""periods"":{""total"":{""tokensAvailable"":false,""costAvailable"":false,
            ""totalTokens"":null,""costUsd"":null}}}}");
        var sparse=CwLink.Parse(@"{""usage"":{""periods"":{
            ""day"":{""totalTokens"":0,""costUsd"":0},
            ""week"":{""totalTokens"":null,""costUsd"":null,""tokensAvailable"":false,""costAvailable"":false},
            ""total"":{""totalTokens"":42,""costUsd"":1.5}
        }}}");
        DockChecks.Check(sparse.Day.TokensAvailable&&sparse.Day.CostAvailable&&sparse.Day.Cny==0,
            "CW valid zero counters");
        DockChecks.Check(!sparse.Week.TokensAvailable&&!sparse.Week.CostAvailable&&
            !sparse.Month.TokensAvailable&&!sparse.Month.CostAvailable,"Missing CW counters stay unavailable");
        DockChecks.Check(Math.Abs(sparse.Total.Cny-10.8)<1e-9,"CW fallback rate");

        var snapshot=CwLink.Parse(Stats);
        Verify(snapshot);
        string key="fixture-"+Guid.NewGuid().ToString("N");
        var request=CwLink.CreateRequest(Host+"/cw","Bearer "+key);
        DockChecks.Check(!request.AllowAutoRedirect&&request.Method=="GET"&&
            request.Address.AbsoluteUri==Host+"/cw/api/stats"&&request.Headers["Authorization"]=="Bearer "+key,
            "CW only reads stats, authenticates by header and never follows redirects");
        try{
            CwLink.Save(Host,key,snapshot);
            DockChecks.Check(CwLink.Address()==Host,"Round trip the configured CW server");
            DockChecks.Check(CwLink.Configured&&File.Exists(path),"CW profile saved");
            byte[] bytes=File.ReadAllBytes(path);
            DockChecks.Check(bytes.Length>0&&!Contains(bytes,Encoding.UTF8.GetBytes(key))&&
                !Contains(bytes,Encoding.Unicode.GetBytes(key)),
                "No plaintext device key in the persisted CW profile");
            Verify(CwLink.ReadSaved());
            DockChecks.Check(CwLink.ReadSaved().Stale,"cached CW result identified as such");
            var previous=File.ReadAllBytes(Path.Combine(Shell.Dir,"cw-value.bin"));
            CwLink.Save(Host+"/second",key,sparse);
            File.WriteAllBytes(Path.Combine(Shell.Dir,"cw-value.bin"),previous);
            DockChecks.Check(CwLink.ReadSaved()==null,"never use another connection's totals");
        }finally{CwLink.Disconnect();}
        DockChecks.Check(!File.Exists(path)&&!CwLink.Configured&&CwLink.ReadSaved()==null,
            "CW disconnect clears account and cached totals");
        Console.WriteLine("PASS CW endpoints, global usage, availability, protected settings and disconnect");
    }
}
