using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Web.Script.Serialization;

partial class SunnyStart {
    public sealed class MenuView {
        public bool Grid=true,ShowNames=true;
        // Older preferences rendered the favorites as icons only.
        public bool ShowFavoriteNames=false;
        public int ListPx=23,GridPx=66,Favorites=68;
        internal static MenuView NewDesign(){return new MenuView{ShowFavoriteNames=true};}
    }
    static string ViewFile {get{return Path.Combine(Shell.Dir,"start-view.json");}}
    static int Clamp(int n,int min,int max){return Math.Max(min,Math.Min(n,max));}
    static MenuView ReadView(){
        try{
            if(File.Exists(ViewFile)){
                var v=new JavaScriptSerializer().Deserialize<MenuView>(File.ReadAllText(ViewFile));
                v.GridPx=Clamp(v.GridPx,18,84);
                v.ListPx=Clamp(v.ListPx,15,60);
                v.Favorites=Clamp(v.Favorites,20,92);
                return v;
            }
        }catch(Exception ex){Shell.Log("Menu layout: "+ex.Message);}
        return MenuView.NewDesign();
    }
    MenuView view;
    bool viewDirty;
    int appColumns=1,appWheel,favWheel;
    Border listButton,gridButton;
    ToggleButton namesToggle;
    static readonly ControlTemplate LineTemplate=new ControlTemplate(typeof(ListBoxItem)){
        VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))
    };
    void SaveView(){
        if(!viewDirty)return;
        try{
            Directory.CreateDirectory(Shell.Dir);
            var path=ViewFile;
            File.WriteAllText(path+".tmp",new JavaScriptSerializer().Serialize(view));
            if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
            viewDirty=false;
        }catch(Exception e){Shell.Log("Menu layout: "+e.Message);}
    }
    static int Wheel(ref int carry,int delta){
        carry+=delta;
        int steps=carry/120;carry%=120;
        return Clamp(steps,-8,8);
    }
    void ZoomFavorites(int delta,double y){
        int size=Clamp(view.Favorites+4*Wheel(ref favWheel,delta),20,92);
        if(size==view.Favorites)return;
        view.Favorites=size;
        ReflowFavorites(y);
    }
    void ReflowFavorites(double y){
        viewDirty=true;
        var offset=favoriteScroll.VerticalOffset;
        double ratio=(offset+y)/Math.Max(1,favoriteScroll.ExtentHeight);
        SizeFavorites(favoriteGrid.ActualWidth);
        DrawFavorites();
        favoriteScroll.UpdateLayout();
        if(offset>0)favoriteScroll.ScrollToVerticalOffset(Math.Max(0,ratio*favoriteScroll.ExtentHeight-y));
    }
    void ZoomApps(int delta,double y){
        int steps=Wheel(ref appWheel,delta);
        if(steps==0)return;
        if(view.Grid){
            int size=Clamp(view.GridPx+4*steps,18,84);
            if(size==view.GridPx)return;
            view.GridPx=size;
        }else{
            int size=Clamp(view.ListPx+2*steps,15,60);
            if(size==view.ListPx)return;
            view.ListPx=size;
        }
        ReflowApps(y);
    }
    void ChangeView(bool grid){
        if(view.Grid==grid)return;
        view.Grid=grid;appWheel=0;
        UpdateModes();ReflowApps(0);if(!preview)query.Focus();
    }
    static ScrollViewer Viewer(DependencyObject root){
        var result=root as ScrollViewer;
        if(result!=null)return result;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            result=Viewer(VisualTreeHelper.GetChild(root,i));if(result!=null)return result;
        }
        return null;
    }
    void ReflowApps(double pointer){
        viewDirty=true;
        var panel=Viewer(list);
        Border anchor=null;double target=0,nearest=Double.MaxValue;
        if(panel!=null&&panel.VerticalOffset>0){
            foreach(var item in visibleRows){
                var cell=item.Element;
                if(cell==null||!cell.IsVisible||!cell.IsLoaded)continue;
                double top=cell.TranslatePoint(new Point(),list).Y;
                double distance=Math.Abs(top+cell.ActualHeight*.5-Math.Max(0,pointer));
                if(distance<nearest){nearest=distance;target=top;anchor=cell;}
            }
        }
        var program=anchor==null?null:anchor.Tag as StartProgram;
        ShowRows();
        if(program==null||panel==null)return;
        var entry=visibleRows.FirstOrDefault(c=>c.Program==program);
        if(entry==null)return;
        list.ScrollIntoView(entry.Line);
        list.UpdateLayout();
        anchor=entry.Element;
        if(anchor!=null&&anchor.IsVisible){
            double next=anchor.TranslatePoint(new Point(),list).Y;
            panel.ScrollToVerticalOffset(Math.Max(0,panel.VerticalOffset+next-target));
        }
    }
    void Highlight(int index){
        if(SelectedApp!=null&&SelectedApp.Element!=null)SelectedApp.Element.Background=Brushes.Transparent;
        selection=index;
        var cell=SelectedApp;
        if(cell==null)return;
        if(cell.Element!=null)cell.Element.Background=SelectedTint;
        list.ScrollIntoView(cell.Line);
    }
    void UpdateModes(){
        namesToggle.Visibility=view.Grid?Visibility.Visible:Visibility.Collapsed;
        foreach(var b in new[]{listButton,gridButton}){
            bool selected=(b==gridButton)==view.Grid;
            b.Background=selected?BrushOf("#DDFFFFFF"):Brushes.Transparent;
            b.BorderBrush=selected?BrushOf("#20000000"):Brushes.Transparent;
            ((System.Windows.Shapes.Path)b.Child).Fill=BrushOf(selected?"#161B21":MenuInk);
            b.Child.Opacity=selected?1:.7;
        }
    }
    ToggleButton NameSwitch(){
        string label=main.ColumnDefinitions[1].Width.Value>=205?"名称":null;
        return NameSwitch(label,"应用名称",view.ShowNames,delegate(bool show){
            view.ShowNames=show;ReflowApps(0);
        });
    }
    ToggleButton NameSwitch(string label,string description,bool initial,Action<bool> apply){
        var thumb=new Border{Width=12,Height=12,Background=Brushes.White,CornerRadius=new CornerRadius(6),
            HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(2,0,0,0),
            Effect=Skin.Shadow(.32,2,.7)};
        var slide=new TranslateTransform();
        thumb.RenderTransform=slide;
        var track=new Border{Width=28,Height=16,CornerRadius=new CornerRadius(8),Child=thumb};
        var line=new StackPanel{Orientation=Orientation.Horizontal,Background=Brushes.Transparent,Height=26};
        if(label!=null){
            var title=LabelOf(label,12,false);
            title.Margin=new Thickness(0,0,5,0);
            line.Children.Add(title);
        }
        line.Children.Add(track);
        var toggle=new ToggleButton{Content=line,IsChecked=initial,Cursor=Cursors.Hand,
            Margin=new Thickness(4,0,5,4),VerticalAlignment=VerticalAlignment.Center,
            Template=new ControlTemplate(typeof(ToggleButton)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}};
        System.Windows.Automation.AutomationProperties.SetName(toggle,"显示"+description);
        Action<bool> display=delegate(bool animate){
            bool on=toggle.IsChecked==true;
            var position=on?12d:0d;
            double old=slide.X;
            slide.BeginAnimation(TranslateTransform.XProperty,null);
            slide.X=position;
            if(animate&&SystemParameters.ClientAreaAnimation)
                slide.BeginAnimation(TranslateTransform.XProperty,new System.Windows.Media.Animation.DoubleAnimation(
                    old,position,TimeSpan.FromMilliseconds(115)){FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
            track.Background=BrushOf(on?"#1385F5":(lightText?"#73000000":"#67313B4A"));
            toggle.ToolTip=(on?"隐藏":"显示")+description;
        };
        display(false);
        RoutedEventHandler changed=delegate{
            display(true);apply(toggle.IsChecked==true);query.Focus();
        };
        toggle.Checked+=changed;toggle.Unchecked+=changed;
        return toggle;
    }
    FrameworkElement ViewButtons(){
        var pair=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(bool grid in new[]{false,true}){
            var glyph=new System.Windows.Shapes.Path{Fill=BrushOf("#161B21"),Stretch=Stretch.Uniform,
                Data=Geometry.Parse(grid?
                 "M0,0H6V6H0Z M8,0H14V6H8Z M0,8H6V14H0Z M8,8H14V14H8Z":
                 "M0,1H2V3H0Z M4,1H14V3H4Z M0,6H2V8H0Z M4,6H14V8H4Z M0,11H2V13H0Z M4,11H14V13H4Z"),
                Width=13,Height=13,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            string label=grid?"图标视图":"列表视图";
            var b=new Border{Width=26,Height=24,CornerRadius=new CornerRadius(5),BorderThickness=new Thickness(.7),
                Child=glyph,ToolTip=label+"   Ctrl + 滚轮调整大小",Cursor=Cursors.Hand};
            System.Windows.Automation.AutomationProperties.SetName(b,label);
            if(grid)gridButton=b;else listButton=b;
            b.MouseEnter+=delegate{b.Child.Opacity=1;};
            b.MouseLeave+=delegate{UpdateModes();};
            b.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){e.Handled=true;ChangeView(grid);};
            pair.Children.Add(b);
        }
        var tools=new StackPanel{Orientation=Orientation.Horizontal};
        namesToggle=NameSwitch();
        tools.Children.Add(namesToggle);
        tools.Children.Add(new Border{Background=BrushOf(lightText?"#24000000":"#20000000"),Child=pair,Padding=new Thickness(2),
            CornerRadius=new CornerRadius(7),Margin=new Thickness(3,0,1,4),VerticalAlignment=VerticalAlignment.Center});
        UpdateModes();
        return tools;
    }
}
