using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Point=System.Windows.Point;
using Color=System.Windows.Media.Color;
using Brushes=System.Windows.Media.Brushes;

// A real window can clear its client area on wake-up before its first paint.
// Watch the entire horizontal test stripe, including the two narrow edge
// markers. A single binary colour check misses a one-frame luminance dip.
internal static class RestoreFlashChecks {
    internal static async Task Run(Window sample,DockApp item,MinimizeMotion motion){
        var stripe=new System.Windows.Controls.Border{
            Background=new SolidColorBrush(Color.FromRgb(235,35,166)),
            BorderBrush=new SolidColorBrush(Color.FromRgb(30,205,121)),
            BorderThickness=new Thickness(18,0,18,0)
        };
        sample.Content=stripe;
        await Task.Delay(120);
        var a=stripe.PointToScreen(new Point(0,stripe.ActualHeight*.52));
        var b=stripe.PointToScreen(new Point(stripe.ActualWidth,stripe.ActualHeight*.52));
        var reset=new TaskCompletionSource<bool>();
        EventHandler handler=async delegate{
            if(sample.WindowState!=WindowState.Normal)return;
            sample.Content=null;
            sample.Background=Brushes.White;
            await Task.Delay(145);
            sample.Content=stripe;
            reset.TrySetResult(true);
        };
        sample.StateChanged+=handler;
        try{
            item.Click();
            await Task.Delay(650);
            DockChecks.Check(!motion.Playing,"test fixture failed to settle");
            int width=(int)Math.Round(b.X-a.X);
            var elapsed=Stopwatch.StartNew();
            item.Click();
            DockChecks.Check(motion.Playing&&motion.Restoring,"expected animated restore");
            await Task.Delay(450);
            int checks=0,bad=0,delta=0;
            await Task.Run(delegate{
                using(var bitmap=new Bitmap(width,1))
                using(var graphics=Graphics.FromImage(bitmap)){
                    while(elapsed.ElapsedMilliseconds<1020){
                        graphics.CopyFromScreen((int)Math.Round(a.X),(int)Math.Round(a.Y),0,0,bitmap.Size);
                        int frame=0;
                        for(int i=0;i<3;i++){
                            var c=bitmap.GetPixel(i==0?width/2:i==1?10:width-11,0);
                            frame=Math.Max(frame,Math.Max(Math.Abs(c.R-(i==0?235:30)),
                                Math.Max(Math.Abs(c.G-(i==0?35:205)),Math.Abs(c.B-(i==0?166:121)))));
                        }
                        delta=Math.Max(delta,frame);
                        if(frame>18){
                            Console.WriteLine("Unexpected stripe at {0}ms, centre {1}, edge {2}",elapsed.ElapsedMilliseconds,
                                bitmap.GetPixel(width/2,0),bitmap.GetPixel(10,0));
                            bad++;
                        }
                        checks++;
                        System.Threading.Thread.Sleep(1);
                    }
                }
            });
            Console.WriteLine("Restore stripe frames={0} peak channel delta={1} flashes={2}",checks,delta,bad);
            DockChecks.Check(reset.Task.IsCompleted&&checks>5&&bad==0&&!motion.Playing,
                "restore exposed the application's first blank paint or shifted the client edges");
        }finally{sample.StateChanged-=handler;}
    }
}
