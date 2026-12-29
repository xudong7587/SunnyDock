using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

public partial class Settings {
    internal static void RenderGlassPair(){
        var saved=Looks.data;
        var stack=new StackPanel{Width=560,Height=256};
        try{
            foreach(bool white in new[]{false,true}){
                Looks.data=Looks.NewDesign();
                Looks.data.whiteDivider=white;
                var scene=new Grid{Height=128,Background=white?
                    new LinearGradientBrush(Color.FromRgb(49,86,145),Color.FromRgb(21,26,55),24):
                    new LinearGradientBrush(Color.FromRgb(209,234,250),Color.FromRgb(145,165,207),24)};
                var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
                var plate=new GlassPlate(23,true){Width=508,Height=102,Child=row,
                    Background=Brushes.Transparent,BorderBrush=Glass.Rim(Looks.Now),FilmOpacity=Glass.Film(Looks.Now,0)};
                var ink=new WidgetInk(plate);
                ink.MakeDivider(1);
                foreach(var id in new[]{"up","control","cw","clock","date"}){
                    var widget=Widgets.Create(id,78,ink,true);
                    widget.Margin=new Thickness(9,0,9,0);
                    widget.VerticalAlignment=VerticalAlignment.Center;
                    row.Children.Add(widget);
                }
                ink.Refresh();
                new WidgetMaterial().Apply(plate,row.Children.OfType<GlassPlate>(),78d/40);
                scene.Children.Add(plate);stack.Children.Add(scene);
            }
            stack.Measure(new Size(560,256));stack.Arrange(new Rect(0,0,560,256));stack.UpdateLayout();
            DockChecks.Save(stack,560,256,"glass-pair.png");
        }finally{Looks.data=saved;}
    }
    static FrameworkElement WidgetControl(DependencyObject root,string name){
        var control=root as FrameworkElement;
        if(control!=null&&AutomationProperties.GetName(control)==name)return control;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var match=WidgetControl(VisualTreeHelper.GetChild(root,i),name);
            if(match!=null)return match;
        }
        return null;
    }

    // Exercise the same controls as keyboard navigation, without sending
    // any actual input to the system or activating the test window.
    void WidgetKey(string name,Key key=Key.Enter){
        UpdateLayout();
        var target=WidgetControl(content,name);
        DockChecks.Check(target!=null&&target.IsEnabled,"widget glass control "+name);
        var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),
            Environment.TickCount,key){RoutedEvent=Keyboard.KeyDownEvent};
        target.RaiseEvent(e);
        DockChecks.Check(e.Handled,"widget glass key handler "+name);
    }

    async Task WaitForWidgetPaint(){
        await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        for(int i=0;i<100&&(painting||(appearanceTimer!=null&&appearanceTimer.IsEnabled));i++)await Task.Delay(20);
        UpdateLayout();
        DockChecks.Check(!painting&&(appearanceTimer==null||!appearanceTimer.IsEnabled),"widget glass preview settled");
        DockChecks.Check(content.DesiredSize.Height<=482,"widget glass page height "+content.DesiredSize.Height);
    }

    async Task CheckQuotaStyles(bool render){
        if(!Shell.StudioTesting||Shell.views.Count!=0)throw new InvalidOperationException();
        string[] names={"玻璃","浅色","深色"};
        DockChecks.Check(page==2&&selectedWidget=="cw"&&Looks.data.quotaStyle==0&&
            names.All(s=>WidgetControl(content,"Codex 用量 · "+s)!=null),"all three Codex styles");
        foreach(int style in new[]{1,2,0}){
            WidgetKey("Codex 用量 · "+names[style]);
            await WaitForWidgetPaint();
            DockChecks.Check(Looks.data.quotaStyle==style&&selectedWidget=="cw"&&
                Widgets.Theme("cw")==null,"Codex style selection "+names[style]);
            // Inspect the live Dock row, not one of the three sample faces.
            var row=((Panel)demo.Child).Children;
            QuotaFace dial;
            if(style==0){
                var plate=row.OfType<GlassPlate>().Single(p=>p.Child is QuotaFace);
                dial=(QuotaFace)plate.Child;
                DockChecks.Check(demoInk.Quota==dial&&dial.LightInk==(demoInk.Brush.Color==Colors.White),
                    "glass quota follows the divider");
                CheckWidgetPreview();
            }else{
                bool dark=style==2;
                var key=row.OfType<Grid>().Single(g=>g.Children.OfType<QuotaFace>().Any());
                dial=key.Children.OfType<QuotaFace>().Single();
                var paint=key.Background as ImageBrush;
                DockChecks.Check(demoInk.Quota==null&&dial.LightInk==dark&&paint!=null&&
                    paint.ImageSource==SilverChevron.Surface(dark),"fixed Codex background and contrast "+names[style]);
                if(render)DockChecks.Save((Visual)Content,652,600,dark?"codex-dark.png":"codex-light.png");
            }
            dial.CheckLiveQuota();
            // Reload what the control actually persisted, without saving on
            // its behalf or replacing the live settings page's references.
            var selected=Looks.data;
            try{
                Looks.Load();
                DockChecks.Check(Looks.data!=selected&&Looks.data.quotaStyle==style&&
                    Looks.data.art["up"]==selected.art["up"],"persisted Codex style "+names[style]);
            }finally{Looks.data=selected;}
        }
        DockChecks.Check(WidgetControl(content,"关于 CW")!=null,"CW explanation");
        WidgetKey("CW 令牌链接");
        await WaitForWidgetPaint();
        DockChecks.Check(editCwLink&&WidgetControl(content,"验证并连接")!=null,"CW settings link");
        if(render)DockChecks.Save((Visual)Content,652,600,"cw-settings.png");
        WidgetKey("返回小组件");
        await WaitForWidgetPaint();
        DockChecks.Check(!editCwLink&&selectedWidget=="cw","return from CW settings");
        Console.WriteLine("PASS Codex light, dark and glass controls, CW link, live indicators and saved preferences");
    }

    void CheckWidgetPreview(){
        var buttons=((Panel)demo.Child).Children.OfType<GlassPlate>().ToList();
        var f=Looks.WidgetFinish;
        var film=Glass.WidgetFilm(Looks.Now,f,Looks.data.mode);
        DockChecks.Check(demo.Background is ImageBrush&&buttons.Count>0&&buttons.All(b=>
            Math.Abs(b.Radius-f.radius*37.0/40)<.01&&Math.Abs(b.FilmOpacity-film)<.001),
            "widget glass preview applies radius and film to default buttons");
        if(!Looks.data.manualWidgetGlass){
            DockChecks.Check(buttons.All(b=>b.Background==Brushes.Transparent&&b.FilmOpacity==0&&
                b.SurfaceLight==null&&b.Effect==null&&b.BorderBrush==demo.BorderBrush),
                "shared glass uses only the Dock rim without tint or glyph shadow");
            var sample=(GlassPlate)QuotaStyle.Preview(0,40);
            DockChecks.Check(sample.Background==Brushes.Transparent&&sample.FilmOpacity==0&&
                !((QuotaFace)sample.Child).LightInk,"glass quota sample uses the chooser background");
        }
    }

    internal async Task CheckWidgetGlass(bool render){
        if(!Shell.StudioTesting||Shell.views.Count!=0)throw new InvalidOperationException();
        var d=Looks.data;
        int savedMode=d.mode,savedPage=page;
        var savedSelection=selectedWidget;
        var savedFinish=d.widgetGlass;
        bool savedManual=d.manualWidgetGlass;
        string[] sliders={"不透明度","雾化程度","边缘折射","镜面高光","投影强度","圆角半径"};
        Func<Finish,int[]> values=f=>new[]{f.opacity,f.frost,f.refraction,f.highlight,f.shadow,f.radius};
        try{
            d.mode=0;
            var dock=values(Looks.Now);
            var defaults=new[]{32,0,10,33,12,15};
            editWidgetGlass=false;Open(2,null);
            WidgetKey("默认按钮玻璃");
            await WaitForWidgetPaint();
            DockChecks.Check(d.manualWidgetGlass&&values(Looks.WidgetFinish).SequenceEqual(defaults)&&
                sliders.All(s=>WidgetControl(content,s).IsEnabled),"fresh widget glass has independent controls");
            CheckWidgetPreview();
            WidgetKey("还原跟随");
            await WaitForWidgetPaint();
            var initial=values(Looks.WidgetFinish);
            DockChecks.Check(page==2&&editWidgetGlass&&initial.SequenceEqual(dock)&&
                sliders.All(s=>!WidgetControl(content,s).IsEnabled),"widget glass explicitly follows Dock");
            CheckWidgetPreview();
            if(render)DockChecks.Save((Visual)Content,652,600,"widget-glass-follow.png");

            var preview=demo;
            var backdrop=demo.Background;
            WidgetKey("手动调节");
            var manual=d.widgetGlass;
            DockChecks.Check(d.manualWidgetGlass&&manual!=null&&manual==Looks.WidgetFinish&&
                manual!=Looks.Now&&values(manual).SequenceEqual(initial),"manual finish seeded from current preview");
            for(int i=0;i<sliders.Length;i++){
                int delta=initial[i]==(i==5?30:100)?-1:1;
                WidgetKey(sliders[i],delta>0?Key.Right:Key.Left);
                DockChecks.Check(values(manual)[i]==initial[i]+delta,"manual slider "+sliders[i]);
            }
            await WaitForWidgetPaint();
            DockChecks.Check(demo==preview&&demo.Background==backdrop&&values(Looks.Now).SequenceEqual(dock),
                "preview reused without repainting or editing Dock");
            CheckWidgetPreview();
            if(render)DockChecks.Save((Visual)Content,652,600,"widget-glass-manual.png");

            WidgetKey("跟随 Dock");
            await WaitForWidgetPaint();
            CheckWidgetPreview();
            DockChecks.Check(!d.manualWidgetGlass&&d.widgetGlass==manual&&
                values(Looks.WidgetFinish).SequenceEqual(initial),"follow retains custom values");
            WidgetKey("手动调节");
            DockChecks.Check(Looks.WidgetFinish==manual,"manual values restored");
            WidgetKey("还原跟随");
            await WaitForWidgetPaint();
            DockChecks.Check(!d.manualWidgetGlass&&d.widgetGlass==null&&
                values(Looks.WidgetFinish).SequenceEqual(initial),"reset discards manual finish");
            CheckWidgetPreview();
            WidgetKey("还原默认");
            await WaitForWidgetPaint();
            DockChecks.Check(d.manualWidgetGlass&&values(d.widgetGlass).SequenceEqual(defaults)&&
                values(Looks.Now).SequenceEqual(dock),"restore default button glass without changing Dock");
            CheckWidgetPreview();
            if(render)DockChecks.Save((Visual)Content,652,600,"widget-glass-default.png");
            WidgetKey("还原跟随");
            WidgetKey("返回小组件");
            DockChecks.Check(!editWidgetGlass&&page==2&&WidgetControl(content,"默认按钮玻璃")!=null,
                "return to widget list");

            d.mode=1;d.widgetGlass=new Finish{opacity=0,frost=0,radius=14};
            WidgetKey("默认按钮玻璃");WidgetKey("手动调节");
            WidgetKey("不透明度",Key.Left);WidgetKey("雾化程度",Key.Left);
            DockChecks.Check(d.widgetGlass.opacity==45&&d.widgetGlass.frost==72,"frosted widget slider minima");
            WidgetKey("还原默认");
            DockChecks.Check(values(d.widgetGlass).SequenceEqual(new[]{45,72,10,33,12,15}),
                "restoring widget defaults respects frosted minima");
            Open(0,null);
            DockChecks.Check(!editWidgetGlass,"leaving widgets clears the glass subpage");
            Console.WriteLine("PASS Widget glass navigation, live preview, manual sliders, follow, reset and limits");
        }finally{
            d.mode=savedMode;d.widgetGlass=savedFinish;d.manualWidgetGlass=savedManual;
            selectedWidget=savedSelection;editWidgetGlass=false;
            Looks.Save();Open(savedPage,null);
        }
        await WaitForWidgetPaint();
    }
}

public partial class QuotaFace {
    internal void CheckLiveQuota(){
        // The isolated profile disables the account client. The real face
        // starts empty while a style thumbnail has a fixed example sample.
        DockChecks.Check(Shell.StudioTesting&&IsLoaded&&shown==null&&!Busy&&!timer.IsEnabled,
            "live quota face, no account or polling");
        var saved=current;
        var tip=ToolTip;
        try{
            foreach(int percent in new[]{74,29}){
                current=new Sample{Weekly=percent};
                Apply();
                DockChecks.Check(shown==current&&Convert.ToString(ToolTip).Contains(percent+"%"),
                    "Codex face receives updated quota");
            }
        }finally{
            current=saved;shown=null;remaining=null;ToolTip=tip;InvalidateVisual();
        }
    }
}
