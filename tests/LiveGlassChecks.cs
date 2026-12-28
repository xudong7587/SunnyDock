using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

public partial class Settings {
    // Use a hidden, local HWND. No actual Dock, mouse capture, keyboard
    // simulation, taskbar operations or changes to the user's profile.
    internal static async Task CheckLiveGlass(){
        if(!Shell.StudioTesting||Shell.NativeMode||Shell.views.Count!=0)throw new InvalidOperationException();
        Looks.data=Looks.NewDesign();
        Looks.InitStartGlass(true);
        Looks.Save();
        string path=Path.Combine(Shell.Dir,"glass.json");
        var initial=File.ReadAllText(path);
        using(var sink=new HwndSource(new HwndSourceParameters("Isolated glass receiver"){
            WindowStyle=0,Width=1,Height=1
        })){
            int count=0;
            byte[] dock=null,widget=null;
            sink.AddHook(delegate(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
                if(msg==0x8000+23){
                    dock=BitConverter.GetBytes(w.ToInt64());
                    widget=BitConverter.GetBytes(l.ToInt64());
                    handled=true;count++;
                }
                return IntPtr.Zero;
            });
            var editor=new Settings();
            DockChecks.Check(editor.glassTarget()==IntPtr.Zero,"tests never look up the real Dock");
            editor.glassTarget=()=>sink.Handle;
            Func<Task> settle=async delegate{
                await editor.WaitForWidgetPaint();
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            };
            try{
                await settle();
                var crop=editor.previewSample;
                var lens=editor.demo.Background;
                for(int value=9;value<=42;value++){
                    Looks.Now.opacity=value;
                    editor.QueueAppearance();
                }
                await settle();
                DockChecks.Check(count==1&&dock.SequenceEqual(new byte[]{42,0,33,12,10,15,0,0x53})&&
                    widget.SequenceEqual(new byte[]{32,0,33,12,10,15,1,0x53}),"Dock drag preserves the widget preset");
                DockChecks.Check(File.ReadAllText(path)==initial&&crop==editor.previewSample&&
                    lens==editor.demo.Background&&editor.demo.FilmOpacity==Glass.Film(Looks.Now,0),
                    "opacity preview reuses the wallpaper and lens without writing the profile");

                Looks.Now.opacity=43;
                editor.QueueAppearance();
                var track=WidgetControl(editor.content,"不透明度");
                track.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){
                    RoutedEvent=Mouse.LostMouseCaptureEvent
                });
                await settle();
                DockChecks.Check(count==2&&dock[0]==43&&dock[7]==0x53&&widget[0]==32&&widget[7]==0x54&&
                    File.ReadAllText(path)!=initial,"release saves the last value without a stale timer update");

                Looks.data.mode=2;
                editor.ApplyGlass();
                await settle();
                DockChecks.Check(count==3&&dock.SequenceEqual(new byte[]{30,48,68,42,52,15,2,0x53})&&
                    widget.SequenceEqual(new byte[]{32,0,33,12,10,15,1,0x54}),"Dock material switch");
                editor.editWidgetGlass=true;
                editor.Open(2,null);
                var panel=new StackPanel();
                editor.SetWidgetGlassMode(panel,false);
                await settle();
                DockChecks.Check(count==4&&widget.SequenceEqual(new byte[]{30,48,68,42,52,15,0,0x54}),
                    "following Dock sends current glass");
                editor.SetWidgetGlassMode(panel,true);
                await settle();
                DockChecks.Check(count==5&&widget.SequenceEqual(new byte[]{32,0,33,12,10,15,1,0x54}),
                    "manual widget switch restores the previous finish");
                var f=Looks.data.widgetGlass;
                f.opacity=61;f.frost=62;f.highlight=63;f.shadow=64;f.refraction=65;f.radius=17;
                editor.QueueAppearance();
                await settle();
                DockChecks.Check(count==6&&widget.SequenceEqual(new byte[]{61,62,63,64,65,17,1,0x53}),
                    "independent widget live settings in wire order");
                editor.SaveAppearance(true);
                await settle();
                DockChecks.Check(count==7&&widget[7]==0x54,"release after the last paint still commits");
                editor.SetWidgetGlassMode(panel,false,true);
                await settle();
                DockChecks.Check(count==8&&widget.SequenceEqual(new byte[]{30,48,68,42,52,15,0,0x54}),
                    "restored widget follows current Dock");
                Console.WriteLine("PASS live glass transport, latest value, commit, switch, reset and preview reuse");
            }finally{editor.Close();}
        }
    }
}
