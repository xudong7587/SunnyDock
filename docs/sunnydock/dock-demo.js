// Same rest centers, cosine influence and critically damped spring as
// SunnyDock native/src/layout.rs. No network activity beyond the icon atlas.
(() => {
  'use strict';
  const host = document.getElementById('sunnydock-demo');
  if (!host || host.shadowRoot) return;
  const atlas = new URL('./dock-icons.webp?v=1.2.12', document.currentScript.src);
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

// Automatic, independent window demonstration. Reuse the existing icon atlas.
(() => {
  'use strict';
  const host=document.getElementById('sunnydock-window-demo');
  if(!host||host.shadowRoot)return;
  const root=host.attachShadow({mode:'open'});
  const atlas=new URL('./dock-icons.webp?v=1.2.12',document.currentScript.src);
  const icon=i=>`<i style="background-position:${i%6*20}% ${i>=6?100:0}%"></i>`;
  const drawing=(d,n=18)=>`<svg width="${n}" height="${n}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round" stroke-linecap="round"><path d="${d}"/></svg>`;
  // A tiny, self-contained Pictures folder. The desktop never loads any user files.
  const picture=(name,sky,art)=>`<figure>
    <svg viewBox="0 0 240 146" preserveAspectRatio="xMidYMid slice">
      <defs><linearGradient id="${name}" x2="0" y2="1">
        ${sky.map((color,i)=>`<stop offset="${i/2}" stop-color="${color}"/>`).join('')}
      </linearGradient></defs>
      <path fill="url(#${name})" d="M0 0H240V146H0Z"/>${art}
    </svg><figcaption>${name}.jpg</figcaption></figure>`;
  const album=picture('晨光',['#80bdf5','#ffdfb6','#ff9d81'],`
    <circle cx="151" cy="66" r="28" fill="#fff6ca"/>
    <path fill="#cc8292" d="M0 72 46 55 95 72 127 67 185 78 240 54V146H0Z"/>
    <path fill="#925b88" d="M0 37 61 66 109 78 153 94 218 83 240 61V146H0Z"/>
    <path fill="#ffc391" d="M0 90H240V120H0Z"/>
    <path fill="#ffefba" d="M139 92H175L159 95H132L164 98 125 101H179L146 104 165 107H139Z"/>
    <path fill="#563f79" d="M0 75 55 83 99 97 123 99 50 107 94 110 150 107 199 94 240 79V146H0Z"/>
    <path fill="#372959" d="M0 103Q60 108 108 146H0ZM240 100Q165 109 104 146H240Z"/>
    <path fill="none" stroke="#765168" stroke-width="1.7" d="M73 40q5-2 8 3 3-6 9-6m-35-5q4-2 7 2 1-4 6-5"/>`)+
  picture('雪山',['#388dd8','#c0eeff','#c9fffb'],`
    <path fill="#fff" opacity=".65" d="M60 29h67l-36 2-40 1zm100 14h54l-34 2h-40z"/>
    <path fill="#7fa2c8" d="M0 71 40 50 64 65 114 19 144 51 175 43 240 81V146H0Z"/>
    <path fill="#4b6799" d="M114 19 122 74 149 94H27L72 57ZM175 43 215 87 154 88Z"/>
    <path fill="#f6faff" d="M66 63 114 19 150 57 123 43 126 54 106 42 94 57 95 49ZM145 51 175 43 193 58 174 50 161 58 164 50Z"/>
    <path fill="#205775" d="M0 51 35 74 104 92H0ZM240 46 190 73 138 92H240Z"/>
    <path fill="#41b7be" d="M0 89H240V146H0Z"/>
    <path fill="#8de4d5" d="M46 89H174L138 103 124 101 113 121 74 97Z"/>
    <path stroke="#e1f9ec" d="M77 103h57m-43 6h51m-71 9h45"/>
    <path fill="#0f3c51" d="M0 122 36 125 67 146H0ZM240 89 202 108 191 112 155 146H240Z"/>
    ${[6,24,38,218,231].map((x,i)=>`<path transform="translate(${x} ${[66,83,100,67,51][i]})" fill="#123951" d="M0 0-9 30-5 28-12 46-8 44-14 64H14L8 44 12 46 5 28 9 30Z"/>`).join('')}`)+
  picture('晴海',['#689ce6','#b9eeff','#fffdf0'],`
    <path fill="#fff9f0" d="M37 52Q32 38 52 38Q61 8 84 26Q101 20 105 41Q129 41 133 52ZM160 32Q160 26 171 25Q194 1 202 27L225 33Z"/>
    <path fill="#668cb4" d="M0 75 44 58 106 79 172 69 240 75V96H0Z"/>
    <path fill="#287ec5" d="M0 77H240V146H0Z"/>
    <path fill="#52d1d1" d="M0 119 98 110 150 125 240 101V146H0Z"/>
    <path fill="#fff" d="M142 55V103L116 102ZM145 70 161 103H145Z"/>
    <path fill="#214e77" d="M113 106H166L158 112H122Z"/>
    <path stroke="#b5f6eb" stroke-width="2" d="M92 114H175M115 120H155M89 128H137"/>
    <path fill="#31516a" d="M0 60 29 69 53 109 78 126 99 146H0Z"/>
    <path fill="#348670" d="M0 56Q39 61 40 91L9 81 0 83ZM0 120Q30 111 82 146H0Z"/>`);

  const phases=['打开应用，图标入场','最大化，给 Dock 留出位置','还原到原来的大小','最小化，图标留在 Dock','从 Dock 恢复窗口','关闭最后一扇窗口，图标下沉补位'];
  root.innerHTML=`<style>
    :host{display:block;container-type:inline-size;contain:layout paint;isolation:isolate;overflow:hidden;
      border-radius:var(--art-radius,28px);font:500 14px/1.4 "Segoe UI","Microsoft YaHei",sans-serif;
      color:#25354a;user-select:none;-webkit-user-select:none}
    *{box-sizing:border-box} i{display:block;flex:none;background-image:url("${atlas.href}");background-size:600% 200%;background-repeat:no-repeat}
    .desk{--step:clamp(30px,9.75cqw,66px);--bar:clamp(44px,5cqw,58px);position:relative;height:clamp(400px,43cqw,506px);
      background:radial-gradient(ellipse 97% 76% at 14% 107%,#77dff8,transparent 90%),
      radial-gradient(ellipse 81% 107% at 101% 97%,#f3adca,transparent 95%),linear-gradient(132deg,#285ab3,#4852ba 49%,#8958bd)}
    .ribbon{position:absolute;inset:49% -15% -42% -19%;border-radius:50%;transform:rotate(-14deg);
      background:linear-gradient(160deg,#e6fbff70,#5097f119 26%,#225beb73 61%,#6043e7aa);box-shadow:inset 0 2px 4px #ffffff73,0 -8px 70px #afe3fd44}
    .ribbon+.ribbon{inset:41% -32% -55% 21%;transform:rotate(-25deg);background:linear-gradient(158deg,#fff2,#9679f052 46%,#5525ac77)}
    .stage{position:absolute;inset:var(--bar) 0 calc(1.7 * var(--step))}
    .caption{position:absolute;inset:0 0 auto;display:grid;place-items:center;height:var(--bar);color:#fff;
      text-shadow:0 1px 4px #1731744d;font-size:clamp(13px,1.55cqw,18px)}
    .caption span{grid-area:1/1;opacity:0}.caption span:first-child{opacity:1}
    .window{position:absolute;inset:0 1.2%;border:1px solid #ffffffab;border-radius:clamp(11px,1.6cqw,20px);
      display:flex;flex-direction:column;overflow:hidden;background:#fff;box-shadow:0 22px 50px -10px #1420534d,0 4px 13px #22244830;
      transform:scale(.72);transform-origin:50% 50%}
    .top,.path,.title,.row{display:flex;align-items:center}
    .top{height:clamp(35px,4cqw,49px);background:linear-gradient(98deg,#eaf4ff,#f2effe);padding-left:15px;font-size:clamp(14px,1.6cqw,19px)}
    .title{margin-right:auto;gap:9px}.title i{width:1.33em;height:1.33em}
    .control{position:relative;display:grid;place-items:center;width:clamp(36px,5.1cqw,62px);height:100%}
    .control b{position:absolute;inset:0;background:#193d771c;opacity:0}.control svg{position:absolute}.exit b{background:#e9444f}
    .restore{position:absolute;inset:0;display:grid;place-items:center;opacity:0}
    .path{gap:15px;padding:10px 19px;border-bottom:1px solid #e8edf4;color:#50627e;font-size:clamp(13px,1.5cqw,18px)}
    .path div{flex:1;display:flex;align-items:center;gap:10px;background:#f4f6fa;border-radius:7px;padding:6px 12px}
    .body{display:flex;min-height:0;flex:1}
    .side{width:19%;border-right:1px solid #e9edf3;padding:2% 1.2%;display:flex;flex-direction:column;justify-content:center}
    .row{padding:0 10%;gap:11px;height:24%;font-size:clamp(14px,1.6cqw,19px);color:#48576b}
    .row svg{color:#477ad0}.row.selected{background:#e3efff;color:#174988;border-radius:8px}
    .album{display:flex;flex:1;justify-content:center;gap:3%;padding:clamp(12px,2cqw,26px) 3.2%;min-width:0}
    figure{min-width:0;margin:0;display:flex;flex:1;flex-direction:column;justify-content:center;align-items:center;gap:10px}
    figure svg{border-radius:clamp(5px,.8cqw,11px);display:block;width:100%;height:100%;max-height:16cqw;min-height:0}
    figcaption{font-size:clamp(14px,1.5cqw,18px)}
    .dock{position:absolute;bottom:calc(.28 * var(--step));width:100%;height:calc(1.2 * var(--step))}
    .glass{position:absolute;inset:0 auto 0 50%;margin-left:calc(-3.85 * var(--step));width:calc(7.7 * var(--step));
      border-radius:calc(.3 * var(--step));background:linear-gradient(#ffffff52,#def0ff20);
      box-shadow:inset 0 1.4px 1px #fff9,inset 0 -1px 1px #fff4,inset 1px 0 1px #fff5,inset -1px 0 1px #fff4,
      inset 0 0 10px #fff3,0 14px 30px -8px #15234f40,0 3px 5px #2931661a}
    .app,.divider{position:absolute;top:15%;left:50%;height:70%;width:calc(.84 * var(--step))}
    .app i{width:100%;height:100%;filter:drop-shadow(0 2px 2px #15205a33)}
    .divider{height:54%;top:23%;width:1px;background:#ffffffa8;margin-left:calc(1.5 * var(--step))}
    .live:after{content:"";position:absolute;top:106%;left:46%;width:8%;aspect-ratio:1;border-radius:50%;background:white}
    @container(max-width:760px){.desk{height:clamp(350px,53cqw,400px)}.side{display:none}.path{padding:7px 12px;gap:9px}.album{padding:12px 3%}}
    @container(max-width:520px){
      .desk{height:clamp(310px,76cqw,350px)}
      .window{transform:scale(.88)}.top{padding-left:10px}.title{gap:6px}.path{gap:8px}.path div{padding:5px 8px}
      .album{gap:4%;padding:11px 4%}figure svg{max-height:none}figure:nth-child(3){display:none}figcaption{font-size:13px}
    }
    @media(prefers-reduced-motion:reduce){.caption span:first-child{opacity:0}.caption span:last-child{opacity:1}}
  </style>
  <div class="desk" aria-hidden="true">
    <div class="ribbon"></div><div class="ribbon"></div>
    <div class="caption">${[...phases,'窗口收放，Dock 图标自动补位'].map(v=>`<span>${v}</span>`).join('')}</div>
    <div class="stage">
      <div class="window">
        <div class="top">
          <div class="title">${icon(1)}图片</div>
          <div class="control min"><b></b>${drawing('M5 12h14')}</div>
          <div class="control max"><b></b>${drawing('M5 5h14v14H5Z')}<div class="restore">${drawing('M5 8h11v11H5ZM8 8V5h11v11h-3')}</div></div>
          <div class="control exit"><b></b>${drawing('M5 5l14 14M19 5 5 19')}</div>
        </div>
        <div class="path">${drawing('M19 12H5m7-7-7 7 7 7')}${drawing('M5 12h14m-7-7 7 7-7 7')}
          <div>此电脑${drawing('M9 6l6 6-6 6',14)}图片</div>${drawing('M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0Zm-2 5 6 6')}</div>
        <div class="body">
          <div class="side">
            <div class="row">${drawing('M3 10l9-7 9 7v10h-6v-7H9v7H3Z',22)}主页</div>
            <div class="row">${drawing('M3 4h18v13H3ZM8 21h8m-4-4v4',22)}桌面</div>
            <div class="row selected">${drawing('M3 4h18v16H3ZM3 17l6-7 4 5 3-3 5 6M16 8h.5',22)}图片</div>
            <div class="row">${drawing('M12 3v12m-5-5 5 5 5-5M4 16v4h16v-4',22)}下载</div>
          </div>
          <div class="album">${album}</div>
        </div>
      </div>
    </div>
    <div class="dock"><div class="glass"></div><div class="divider"></div>
      ${[0,2,3,4,1,8,9].map((id,j)=>`<div class="app${id===1?' live':''}" style="margin-left:calc(${j-3.645+(j>=5 ? .45 : 0)} * var(--step))">${icon(id)}</div>`).join('')}
    </div>
  </div>`;
  host.setAttribute('role','img');
  host.setAttribute('aria-label','窗口动态示意。最大化为 Dock 留位，最小化时保留图标，关闭最后一扇窗口后未固定的图标下沉，其余图标补位。');
  const get=s=>root.querySelector(s);
  const reduce=matchMedia('(prefers-reduced-motion: reduce)');
  const duration=11000,marks=[0,1750,3500,5250,7000,8800,duration];
  const out='cubic-bezier(0.23,1,0.32,1)',move='cubic-bezier(.77,0,.175,1)';
  const animations=[];
  function track(el,frames){
    const keys=frames.map(([ms,props,easing='linear'])=>({offset:ms/duration,easing,...props}));
    const a=el.animate(keys,{duration,iterations:Infinity,fill:'both'});
    a.pause();
    animations.push(a);
  }
  const alpha=(ms,opacity)=>[ms,{opacity}];
  function pulse(selector,at){
    track(get(selector),[alpha(0,0),...at.flatMap(ms=>[
      alpha(ms-200,0),alpha(ms-70,1),alpha(ms,1),alpha(ms+160,0)
    ]),alpha(duration,0)]);
  }
  // Sample the same 600 ms exit curve as native/src/layout/motion.rs.
  // All icons and the glass plate share one progress value, including the fade.
  function exitProgress(t){
    const a=.63,d=.25,v=2/(2-a-d);
    return t<a?v*t*t/(2*a):t>1-d?1-v*(1-t)**2/(2*d):v*(t-a*.5);
  }
  function dockTracks(pitch){
    const samples=Array.from({length:37},(_,i)=>i/36);
    function row(el,pose){
      track(el,[[0,pose(1,0)],[110,pose(1,0),out],[430,pose(0,1)],
        ...samples.map(t=>{
          const f=Math.max(0,(t-.625)/.375);
          return [9220+600*t,pose(exitProgress(t),1-f*f*(3-2*f))];
        }),[duration,pose(1,0)]]);
    }
    row(get('.glass'),p=>({transform:`scaleX(${1-p/7.7})`}));
    row(get('.divider'),p=>({transform:`translateX(${-pitch*.5*p}px)`}));
    root.querySelectorAll('.app').forEach((node,i)=>{
      if(i===4)row(node,(p,opacity)=>({opacity,transform:`translateY(${pitch*.72*p}px) scale(${1-p*.88})`}));
      else row(node,p=>({transform:`translateX(${pitch*(i<4?.5:-.5)*p}px)`}));
    });
  }
  function windowTracks(pitch){
    const w=get('.window'),stage=get('.stage'),dock=get('.dock');
    const scale=host.clientWidth<=520 ? .88 : .72;
    const width=w.offsetWidth*scale,height=w.offsetHeight*scale;
    const x=.775*pitch,y=dock.offsetTop+dock.offsetHeight/2-stage.offsetTop-stage.offsetHeight/2;
    const pose=(ms,s,opacity=1,easing=move)=>[ms,{opacity,transform:`translate(0px,0px) scale(${s},${s})`},easing];
    // Illustrate the 440 ms geometry in src/MinimizeTarget.cs. Windows
    // controls real window transitions on the Rust desktop.
    function frame(ms,t){
      const ease=t=>t*t*t*(10+t*(6*t-15));
      const pull=ease(t),sweep=ease(Math.max(0,(t-.135)/.865)),sides=ease(t+.24*t*(1-t));
      const end=.42*.84*pitch/Math.max(width,height);
      const lead=Math.max(0,y+height*end/2-height/2)*(pull-sweep);
      const stretch=height*.12*Math.tanh(lead/(height*.12));
      const sx=scale*(1-(1-end)*sides);
      const sy=scale*(1-(1-end)*sweep+stretch/height);
      return [ms,{opacity:1-ease(Math.max(0,(t-.66)/.34)),
        transform:`translate(${x*pull}px,${y*sweep+stretch/2}px) scale(${sx},${sy})`}];
    }
    const samples=Array.from({length:33},(_,i)=>i/32);
    track(w,[pose(0,scale*.95,0),pose(200,scale*.95,0,out),pose(550,scale),
      pose(1870,scale),pose(2350,1),pose(3620,1),pose(4100,scale),
      ...samples.map(t=>frame(5370+t*440,t)),
      ...samples.map(t=>frame(7120+t*440,1-t)),
      pose(8920,scale,1,out),pose(9200,scale*.95,0),pose(duration,scale*.95,0)]);
    pulse('.min b',[5370]);pulse('.max b',[1870,3620]);pulse('.exit b',[8920]);
    const restore=[alpha(0,0),alpha(2040,0),alpha(2180,1),alpha(3790,1),alpha(3930,0),alpha(duration,0)];
    track(get('.restore'),restore);
    track(get('.max>svg'),restore.map(([time,{opacity}])=>alpha(time,1-opacity)));
    [...root.querySelectorAll('.caption span')].slice(0,-1).forEach((node,i)=>{
      track(node,[alpha(0,0),alpha(marks[i],0),alpha(marks[i]+150,1),alpha(marks[i+1]-150,1),alpha(marks[i+1],0),alpha(duration,0)]);
    });
  }
  let visible=false;
  function sync(){
    const play=visible&&!document.hidden&&!reduce.matches;
    for(const a of animations)play?a.play():a.pause();
  }
  function reset(){
    const time=animations[0]?.currentTime||0;
    for(const a of animations)a.cancel();
    animations.length=0;
    if(reduce.matches||!host.clientWidth||!Element.prototype.animate)return;
    const pitch=get('.dock').offsetHeight/1.2;
    dockTracks(pitch);
    windowTracks(pitch);
    for(const a of animations)a.currentTime=time%duration;
    sync();
  }
  new ResizeObserver(reset).observe(host);
  new IntersectionObserver(([entry])=>{visible=entry.isIntersecting;sync()}).observe(host);
  document.addEventListener('visibilitychange',sync);
  reduce.addEventListener('change',reset);
})();
