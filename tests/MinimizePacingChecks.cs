using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

// Count actual compositor submissions instead of sampling from a timer,
// whose resolution is often much lower than the monitor refresh rate.
internal sealed partial class MinimizeMotion {
    internal System.Drawing.Rectangle FullFrame {get{return origin;}}
    internal bool HasRestoreFrame {get{return !restoreFrame.IsEmpty&&backing!=IntPtr.Zero&&previousBacking==IntPtr.Zero;}}
    internal Action<IntPtr> OnNextCopy;
    partial void CopySubmitted(IntPtr handle){
        var observe=OnNextCopy;
        OnNextCopy=null;
        if(observe!=null)ui.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send,observe,handle);
    }
    readonly List<long> times=new List<long>(160);
    partial void TraceFrame(){times.Add(Stopwatch.GetTimestamp());}
    partial void ReportFrames(){
        if(times.Count>2){
            var ms=times.Skip(1).Select((t,i)=>(t-times[i])*1000.0/Stopwatch.Frequency).OrderBy(t=>t).ToArray();
            Console.WriteLine("{0} submissions={1} span={2:F1}ms median={3:F2}ms p95={4:F2}ms max={5:F2}ms",
                Restoring?"restore":"minimize",times.Count,ms.Sum(),ms[ms.Length/2],ms[(int)Math.Ceiling(ms.Length*.95)-1],ms.Last());
        }
        times.Clear();
    }
}
