using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

// Exercise the same post-hit-test handler used for short mouse presses.
// All HWNDs belong to the test. No clicks or movement on the user's desktop.
internal static partial class NativeTools {
    internal static async Task CheckOutsidePress(){
        if(!Shell.StudioTesting)throw new InvalidOperationException();
        using(var port=new PanelPort(delegate{}))await port.ExercisePress();
    }
    sealed partial class PanelPort {
        internal async Task ExercisePress(){
            var other=new Window{ShowActivated=false,ShowInTaskbar=false};
            var foreign=new WindowInteropHelper(other).EnsureHandle();
            try{
                foreach(int n in new[]{1,2,3}){
                    var sample=new Window{ShowActivated=false,ShowInTaskbar=false,Content=new Slider()};
                    var h=new WindowInteropHelper(sample).EnsureHandle();
                    try{
                        window=sample;kind=n;
                        automatic=false;Publish();
                        ClickTarget(h);
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        DockChecks.Check(kind==n,"interior press preserved "+n);
                        ClickTarget(foreign);
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        DockChecks.Check(kind==0,"outside press closes pinned "+n);
                        window=sample;kind=n;automatic=true;Publish();
                        ClickTarget(foreign);
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        DockChecks.Check(kind==0,"outside press closes hover "+n);
                    }finally{sample.Close();}
                }
            }finally{other.Close();}
            Console.WriteLine("PASS click inside and outside in manual and automatic modes");
        }
    }
}
