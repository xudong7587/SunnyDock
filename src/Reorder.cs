using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;

public partial class Dock {
 Tile pressed;
 Action startPress;
 Point pressedAt;
 double initial;
 int from,to;
 bool dragging;
 System.Collections.Generic.List<Tile> dragGroup;
 static void Slide(TranslateTransform tx,double x){
   double old=tx.X;
   // Crossing another slot must not restart a neighbour already sliding
   // to this destination. Its base value is the destination, not its pose.
   if(tx.HasAnimatedProperties?(double)tx.GetAnimationBaseValue(TranslateTransform.XProperty)==x:old==x)return;
   tx.BeginAnimation(TranslateTransform.XProperty,null);
   tx.X=x;
   if(SystemParameters.ClientAreaAnimation&&Math.Abs(old-x)>.1)
    tx.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(old,x,TimeSpan.FromMilliseconds(152)){
        FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
 }
 void Bind(Tile t,bool movable=true){
   if(t.app!=null){
      t.slot.MouseEnter+=delegate{if(pressed==null&&t.app.Windows.Count>0)shelf.Hover(t.slot,t.app);};
      t.slot.MouseLeave+=delegate{shelf.Leave();};
   }
   t.slot.MouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){
      if(pressed!=null)return;
      bool start=!movable&&t.click==(Action)ToggleStart;
      if(start)DismissPanels();
      else{shelf.Dismiss();if(t.right!="control")quick.Dismiss();}
      if(!t.slot.CaptureMouse())return;
      startPress=start?SunnyStart.StartButtonPress(this):null;
      pressed=t;pressedAt=e.GetPosition(canvas);initial=t.offset.X;dragging=false;
      t.icon.Opacity=.76;e.Handled=true;
   };
   t.slot.MouseMove+=delegate(object o,MouseEventArgs e){
      if(pressed!=t)return;
      if(e.LeftButton!=MouseButtonState.Pressed){End(t,false);return;}
      if(!movable)return;
      double dx=e.GetPosition(canvas).X-pressedAt.X;
      if(!dragging&&Math.Abs(dx)<SystemParameters.MinimumHorizontalDragDistance)return;
      bool start=!dragging;
      if(start){
         // Populate defers changes until End. Keep this one ordered group
         // for the whole gesture, including the final commit.
         dragGroup=tiles.Where(a=>t.right!=null?a.right!=null:a.app!=null).ToList();
         from=to=dragGroup.IndexOf(t);
         FinishMotion();
         dragging=true;t.icon.Opacity=1;quick.Dismiss();
         Canvas.SetZIndex(t.slot,20);
         foreach(var other in tiles){
            other.Magnify(1,0);other.weight=other.velocity=0;
            if(t.right!=null?other.right==null:other.app==null)Slide(other.offset,0);
         }
         stretch.ScaleX=1;
         t.Magnify(1.11,-6);
      }
      var apps=dragGroup;
      var tail=apps[apps.Count-1];
      double first=apps[0].start,last=tail.start+tail.pitch;
      double distance=Math.Min(last-t.pitch-t.start+6,Math.Max(first-t.start-6,dx+initial));
      t.offset.X=distance;
      int target=from;
      double best=Math.Abs(distance);
      for(int i=0;i<apps.Count;i++){
         double position=apps[i].start+(i>from?apps[i].pitch-t.pitch:0);
         double d=Math.Abs(t.start+distance-position);
         if(d<best){best=d;target=i;}
      }
      if(to!=target||start){
         to=target;
         for(int i=0;i<apps.Count;i++)if(i!=from)Slide(apps[i].offset,i>=to&&i<from?t.pitch:i<=to&&i>from?-t.pitch:0);
      }
      e.Handled=true;
   };
   t.slot.PreviewMouseLeftButtonUp+=delegate(object o,MouseButtonEventArgs e){
      if(pressed!=t)return;
      e.Handled=true;
      var pt=e.GetPosition(t.slot);
      // A magnified tile can move back under a stationary pointer.
      var delta=e.GetPosition(canvas)-pressedAt;
      bool stayed=(!movable||t.right=="cw")&&Math.Abs(delta.X)<=SystemParameters.MinimumHorizontalDragDistance
                          &&Math.Abs(delta.Y)<=SystemParameters.MinimumVerticalDragDistance;
      End(t,dragging||stayed||(pt.X>=0&&pt.X<t.pitch&&pt.Y>=0&&pt.Y<=boardH));
   };
   t.slot.LostMouseCapture+=delegate{if(pressed==t)End(t,false);};
 }
 void End(Tile t,bool commit){
    var click=startPress??t.click;startPress=null;
    bool move=dragging;dragging=false;pressed=null;
    var group=dragGroup;dragGroup=null;
    t.icon.Opacity=1;
    if(t.slot.IsMouseCaptured)t.slot.ReleaseMouseCapture();
    if(move){
       bool changed=commit&&to!=from;
       if(changed&&t.right==null)DockApps.SortApps(group.Select(a=>a.app).ToList(),from,to);
       if(changed&&t.right!=null){
          var visible=group.Select(a=>a.right).ToList();
          visible.RemoveAt(from);visible.Insert(to,t.right);
          // Keep positions of temporarily absent tray applications as well.
          var saved=(Looks.data.rightOrder??new System.Collections.Generic.List<string>())
            .Where(id=>!string.IsNullOrEmpty(id)).Distinct().ToList();
          foreach(string id in visible)if(!saved.Contains(id))saved.Add(id);
          int next=0;
          for(int i=0;i<saved.Count;i++)if(visible.Contains(saved[i]))saved[i]=visible[next++];
          Looks.data.rightOrder=saved;
       }
       foreach(var a in tiles){a.offset.BeginAnimation(TranslateTransform.XProperty,null);a.offset.X=0;a.Magnify(1,0);}
       Canvas.SetZIndex(t.slot,0);
       // Commit both sides before the next frame, without waiting for a
       // process scan. Populate also catches changes deferred during a drag.
       if(changed)Looks.Update();else Populate();
    }else if(commit){
       if(t.app!=null)t.app.Click();else if(click!=null)click();
    }
    Animate();
 }
}
