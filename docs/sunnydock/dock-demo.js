// Same rest centers, cosine influence and critically damped spring as
// SunnyDock native/src/layout.rs. No network activity beyond the icon atlas.
(() => {
  'use strict';
  const host = document.getElementById('sunnydock-demo');
  if (!host || host.shadowRoot) return;
  const atlas = new URL('./dock-icons.webp?v=1.2.11', document.currentScript.src);
  const root = host.attachShadow({mode:'open'});
  root.innerHTML = `<style>
    :host{display:block;position:relative;isolation:isolate;border-radius:var(--art-radius,28px);overflow:hidden;
      height:clamp(186px,28vw,290px);background:radial-gradient(ellipse 50% 130% at 5% 3%,#b6f0ff,transparent),
        radial-gradient(ellipse 63% 139% at 97% 110%,#eab6ef,transparent),linear-gradient(124deg,#74abf6,#455ed2 54%,#6c53bd);
      touch-action:pan-y;user-select:none;-webkit-user-select:none;contain:layout paint}
    :host(:focus-visible){outline:3px solid #2b74f0;outline-offset:4px}
    .wave{position:absolute;width:141%;height:184%;left:-13%;top:23%;transform:rotate(-10deg);
      border-radius:49%;box-shadow:inset 0 2px 3px #fff3,inset 0 25px 65px #cbe7ff42;
      background:linear-gradient(163deg,#deefff58,#558bea00 29%,#715dc977)}
    .wave+.wave{top:-157%;left:32%;transform:rotate(18deg);background:linear-gradient(20deg,#b4dbff33,#3751bd05);
      box-shadow:0 1px 2px #fff2,0 10px 60px #5938b644}
    .plate{position:absolute;background:linear-gradient(#f7ffff40,#eff5ff20);box-shadow:inset 0 1.3px 1px #fff9,
      inset 0 -1px 1px #fff3,inset 1px 0 1px #fff5,inset -1px 0 1px #fff4,inset 0 0 10px #fff3,
      0 14px 30px -8px #15234f40,0 3px 5px #2931661a;will-change:transform}
    .line{position:absolute;width:1px;border-radius:2px;background:#fff9}
    .tile{position:absolute;top:0;left:0;transform-origin:0 0;will-change:transform;
      background-size:600% 200%;background-repeat:no-repeat;pointer-events:none}
    .label{position:absolute;top:0;left:0;white-space:nowrap;color:#233249;font:500 14px/1.3 system-ui,sans-serif;
      background:#fffffff0;border-radius:10px;box-shadow:0 4px 16px #16245522;padding:6px 12px;
      pointer-events:none;opacity:0;transition:opacity .12s ease}
    @media(prefers-reduced-motion:reduce){.label{transition:none}}
  </style><div class="wave"></div><div class="wave"></div>
    <div class="plate"></div><div class="line"></div><div class="label" aria-hidden="true"></div>`;
  const get = s => root.querySelector(s);
  const plate = get('.plate'), line = get('.line'), label = get('.label');
  const names = ['开始','文件资源管理器','Microsoft Edge','微信','Visual Studio Code','Photoshop','Steam','SunnyDock','展开','快速设置'];
  const icons = names.map((name,i)=>{
    const el = document.createElement('div');
    el.className='tile';
    el.style.backgroundImage='url("'+atlas.href+'")';
    el.style.backgroundPosition=(i%6*20)+'% '+(i>=6?100:0)+'%';
    root.append(el);
    return {el,name,weight:0,speed:0};
  });
  host.tabIndex=0;
  host.setAttribute('role','group');
  host.setAttribute('aria-label','Dock 放大演示，左右方向键移动，Esc 复位');
  const motion=matchMedia('(prefers-reduced-motion: reduce)');
  const offset=(x,y)=>'translate3d('+x+'px,'+y+'px,0)';
  let tiles=[],split,k,base,icon,pitch,width,top,reach,at=null,focus=-1,raf=0,last=0;
  let hint=-1,delay=0;
  function tooltip(index){
    if(hint===index)return;
    hint=index;
    label.style.opacity=0;
    clearTimeout(delay);
    if(index<0)return;
    delay=setTimeout(()=>{
      label.textContent=tiles[index].name;
      const half=label.offsetWidth/2;
      const x=Math.max(half+8,Math.min(width-half-8,tiles[index].center));
      label.style.transform=offset(x,Math.max(6,top-20*k-8))+' translate(-50%,-100%)';
      label.style.opacity=1;
    },390);
  }
  function draw(time){
    raf=0;
    const dt=Math.max(.001,Math.min(.032,(time-last)/1000));
    last=time;
    const freq=at===null?32:46,fall=Math.exp(-freq*dt);
    let moving=false,sum=0;
    for(const t of tiles){
      const d=at===null?1:Math.min(1,Math.abs(at-t.rest)/reach);
      const goal=.5+.5*Math.cos(Math.PI*d);
      const delta=t.weight-goal;
      if(motion.matches || (Math.abs(delta)<.00045 && Math.abs(t.speed)<.025)){
        t.weight=goal;t.speed=0;
      }else{
        const velocity=t.speed+freq*delta;
        t.weight=Math.max(0,Math.min(1,goal+(delta+velocity*dt)*fall));
        t.speed=(t.speed-freq*velocity*dt)*fall;
        moving=true;
      }
      sum+=t.weight*icon;
    }
    const gain=Math.min(.46,Math.max(0,(Math.min(width,base+126*k)-base-8*k)/Math.max(1,sum)));
    const board=base+gain*sum,left=(width-board)/2;
    plate.style.width=board+'px';plate.style.transform=offset(left,top);
    let x=left+6.25*k;
    tiles.forEach((t,i)=>{
      if(i===split){
        line.style.transform=offset(x+11.25*k,top+14*k);
        x+=22.5*k;
      }
      const size=icon*(1+t.weight*gain);
      const y=top+9*k-(size-icon)-2*k*t.weight;
      t.center=x+4*k+size/2;
      t.el.style.transform=offset(x+4*k,y)+' scale('+(size/128)+')';
      x+=pitch+size-icon;
    });
    if(moving)raf=requestAnimationFrame(draw);
  }
  function target(x){
    at=x;
    let nearest=-1;
    if(x!==null)tiles.forEach((t,i)=>{
      if(nearest<0 || Math.abs(t.rest-x)<Math.abs(tiles[nearest].rest-x))nearest=i;
    });
    tooltip(nearest);
    if(!raf){ last=performance.now()-8;raf=requestAnimationFrame(draw); }
  }
  function layout(){
    if(raf)cancelAnimationFrame(raf);
    width=host.clientWidth;
    tooltip(-1);at=null;focus=-1;
    const visible=width<460?[0,1,2,3,4,9]:width<690?[0,1,2,3,4,5,8,9]:names.map((_,i)=>i);
    split=visible.indexOf(8);if(split<0)split=visible.indexOf(9);
    tiles=visible.map(i=>icons[i]);
    const normal=12.5+50*tiles.length+22.5;
    k=Math.min(1.63,width/(normal+83));
    base=normal*k;pitch=50*k;icon=42*k;reach=2.4*pitch;
    top=host.clientHeight*.56-30*k;
    plate.style.height=60*k+'px';plate.style.borderRadius=15*k+'px';
    line.style.height=32*k+'px';
    icons.forEach(t=>{t.el.hidden=true;t.speed=t.weight=0;});
    tiles.forEach((t,i)=>{
      t.el.hidden=false;t.el.style.width=t.el.style.height='128px';
      t.rest=(width-base)*.5+6.25*k+(i+.5)*pitch+(i>=split?22.5*k:0);
    });
    draw(performance.now());
  }
  function point(e){
    if(!e.isPrimary)return;
    const r=host.getBoundingClientRect(),x=e.clientX-r.left,y=e.clientY-r.top;
    focus=-1;
    target(y>=top-21*k&&y<=top+62*k&&Math.abs(x-width/2)<base/2+18*k?x:null);
  }
  function reset(){focus=-1;target(null);}
  host.addEventListener('pointermove',point);
  host.addEventListener('pointerdown',point);
  host.addEventListener('pointerleave',reset);
  host.addEventListener('pointercancel',reset);
  host.addEventListener('pointerup',e=>{if(e.pointerType!=='mouse')reset();});
  host.addEventListener('blur',reset);
  host.addEventListener('keydown',e=>{
    if(e.key==='Escape'){reset();return;}
    if(e.key!=='ArrowLeft' && e.key!=='ArrowRight')return;
    e.preventDefault();
    const inc=e.key==='ArrowLeft'?-1:1;
    focus=focus<0?(inc>0?0:tiles.length-1):(focus+inc+tiles.length)%tiles.length;
    target(tiles[focus].rest);
  });
  layout();
  new ResizeObserver(layout).observe(host);
})();
