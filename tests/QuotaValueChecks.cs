using System;
using System.Globalization;
using System.IO;
using System.Text;

// Only synthetic records under DockChecks' isolated profile.
internal static class QuotaValueChecks {
    static readonly Encoding Utf8=new UTF8Encoding(false);
    static string Model(string model){
        return "{\"type\":\"turn_context\",\"payload\":{\"model\":\""+model+"\"}}\n";
    }
    static string Event(DateTime when,long input,long cached,long output,long total,long cumulative){
        string stamp=when.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture);
        string counters=String.Format(CultureInfo.InvariantCulture,
            "{{\"input_tokens\":{0},\"cached_input_tokens\":{1},\"output_tokens\":{2},\"reasoning_output_tokens\":3,\"total_tokens\":{3}}}",
            input,cached,output,total);
        string previous=cumulative<0?"":"\"total_token_usage\":{\"total_tokens\":"+cumulative.ToString(CultureInfo.InvariantCulture)+"},";
        return "{\"timestamp\":\""+stamp+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"info\":{"+
            previous+"\"last_token_usage\":"+counters+"}}}\n";
    }
    static void Verify(QuotaValue.Period p,long tokens,double usd,bool estimated,string name){
        DockChecks.Check(p.Tokens==tokens&&Math.Abs(p.Usd-usd)<1e-9&&Math.Abs(p.Cny-usd*7.2)<1e-9&&
                         p.Estimated==estimated,"Local API valuation: "+name);
    }
    internal static void Run(){
        if(!Shell.StudioTesting)throw new InvalidOperationException();
        string root=Path.Combine(Shell.Dir,"value-fixture");
        string cache=Path.Combine(Shell.Dir,"value-test.bin");
        string live=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"sessions","nested")).FullName,"fixture-a.jsonl");
        string archive=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"archived_sessions")).FullName,"fixture-b.jsonl");
        var now=new DateTime(2026,12,30,13,0,0,DateTimeKind.Local);
        DockChecks.Check(QuotaValue.ReadAt(root,cache,now)==null,"Missing counters stay unavailable");
        string first=Event(now,1000,300,10,1010,1010);
        string week=Model("gpt-5.6-sol-2026-01-01")+Event(now.AddDays(-2),272001,1200,40,272041,272041);
        string month=Model("synthetic-unknown-model")+Event(now.AddDays(-29),120,100,15,200,200);
        string earlier=Model("gpt-5.4")+Event(now.AddMonths(-1),272000,999999,12,0,272012);
        File.WriteAllText(archive,earlier+month+week,Utf8);
        string ignored="{\"type\":\"response_item\",\"payload\":{\"type\":\"token_count\",\"data\":\""+
            new String('x',600000)+"private-fixture\"}}\n";
        File.WriteAllText(live,ignored+Model("GPT-6-ASTRA")+first+first.TrimEnd(),Utf8);
        File.SetLastWriteTimeUtc(archive,DateTime.UtcNow.AddMinutes(-5));
        QuotaValue.Snapshot preview=null;
        var read=QuotaValue.ReadAt(root,cache,now,s=>preview=s);
        double dayUsd=7800d/1000000,weekUsd=(270801*8+1200*.8+40*30)/1000000;
        double monthUsd=(20*8+100*.8+80*30)/1000000,priorUsd=(272000*.25+12*15)/1000000;
        DockChecks.Check(read!=null&&!read.Partial&&read.At==now&&preview!=null&&preview.Partial,"Cold scan progress");
        Verify(preview.Total,1010,dayUsd,false,"recent records first, no mutable preview");
        Verify(read.Day,1010,dayUsd,false,"adjacent duplicates and cached input");
        Verify(read.Week,273051,dayUsd+weekUsd,false,"Monday and long context");
        Verify(read.Month,273251,dayUsd+weekUsd+monthUsd,true,"unknown model with residual tokens");
        Verify(read.Total,545263,dayUsd+weekUsd+monthUsd+priorUsd,true,"archive, threshold and clamped cached input");
        string disk=Encoding.UTF8.GetString(File.ReadAllBytes(cache));
        foreach(string forbidden in new[]{"fixture-a","private-fixture","synthetic-unknown-model","GPT-6-ASTRA","last_token_usage",root})
            DockChecks.Check(!disk.Contains(forbidden),"No source strings in statistics cache");
        DockChecks.Check(QuotaValue.CachedAt(root+"-other",cache,now)==null,"Different local source");
        using(File.Open(live,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        using(File.Open(archive,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            var cached=QuotaValue.CachedAt(root,cache,now);
            Verify(cached.Total,545263,read.Total.Usd,true,"cached summary");
            var hit=QuotaValue.ReadAt(root,cache,now);
            DockChecks.Check(!hit.Partial&&hit.Total.Tokens==545263,"Unchanged inputs must not be opened");
            var tomorrow=QuotaValue.CachedAt(root,cache,now.AddDays(1));
            Verify(tomorrow.Day,0,0,false,"cache rollover at local midnight");
            Verify(tomorrow.Week,273051,dayUsd+weekUsd,false,"rollover keeps this week");
        }
        string appended=Event(now,1000,300,10,1010,2020);
        File.AppendAllText(live,"\n"+first+appended.Substring(0,appended.Length/2),Utf8);
        Verify(QuotaValue.ReadAt(root,cache,now).Day,1010,dayUsd,false,"append boundary and incomplete record");
        File.AppendAllText(live,appended.Substring(appended.Length/2),Utf8);
        Verify(QuotaValue.ReadAt(root,cache,now).Day,2020,dayUsd*2,false,"same last usage, changed cumulative");
        File.WriteAllText(live,Model("gpt-5.6-luna")+Event(now,100,25,10,110,-1)+Event(now,100,25,10,110,-1),Utf8);
        Verify(QuotaValue.ReadAt(root,cache,now).Day,220,55d/1000000,false,"truncation and no cumulative counters");
        File.Delete(archive);
        Verify(QuotaValue.ReadAt(root,cache,now).Total,220,55d/1000000,false,"drop removed sessions");
        File.WriteAllText(cache,"truncated",Utf8);
        Verify(QuotaValue.ReadAt(root,cache,now).Total,220,55d/1000000,false,"recover corrupt cache");
        Console.WriteLine("PASS local API valuation, date windows, progress, append, privacy and warm-cache isolation");
    }
}
