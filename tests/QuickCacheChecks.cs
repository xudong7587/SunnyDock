using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Threading;

// No real device, radio access request or volume adjustment.
internal static class QuickCacheChecks {
    internal static async Task Run(){
        int actual=34,changes=0;
        var calls=new List<int>();
        TaskCompletionSource<int> read=null,write=null;
        var cache=new QuickState(delegate(int value){
            calls.Add(value);
            if(value<0)return read==null?Task.FromResult(actual):read.Task;
            return write==null?Task.FromResult(value):write.Task;
        });
        cache.Changed+=delegate{changes++;};
        DockChecks.Check(cache.Value==-2&&calls.Count==0,"quick cache starts cold");
        cache.Read();cache.Read();
        DockChecks.Check(cache.Value==34&&changes==1,"unchanged read must not redraw");
        actual=-1;cache.Read();
        DockChecks.Check(cache.Value==34&&changes==1,"preserve last success across transient read error");
        actual=53;cache.Read();
        DockChecks.Check(cache.Value==53&&changes==2,"external change applied");
        var other=new QuickState(v=>Task.FromResult(18));
        other.Read();
        DockChecks.Check(other.Value==18&&cache.Value==53,"independent monitor values");
        calls.Clear();
        read=new TaskCompletionSource<int>();write=new TaskCompletionSource<int>();
        cache.Read();cache.Read();
        DockChecks.Check(cache.Value==53&&calls.Count==1,"reopen reuses cached value and pending read");
        cache.Write(64);cache.Write(75);
        read.SetResult(41);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        DockChecks.Check(cache.Value==75&&cache.Writing&&calls.Count==2&&calls[1]==75,
            "stale read must not replace a gesture");
        cache.Read();cache.Write(47);cache.Write(43);
        var inFlight=write;write=null;
        inFlight.SetResult(75);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        DockChecks.Check(cache.Value==43&&!cache.Writing&&calls.Count==3&&calls[2]==43,
            "latest gesture wins while a write is pending");
        bool failed=false;
        var radio=new QuickState(v=>Task.FromResult(v<0?0:-1));
        radio.Read();radio.Write(1,delegate{failed=true;});
        DockChecks.Check(failed&&!radio.Writing&&radio.Value==-1,"failed radio toggle can open system settings");
        Console.WriteLine("PASS quick settings warm reopen, read coalescing, external changes, display isolation and write order");
    }
}
