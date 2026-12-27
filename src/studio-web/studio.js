'use strict';
const request=async(route,data)=>JSON.parse(await api(route,data));
function fail(err){$('notice').textContent=err.message}
function action(label,fn){return button(label,async e=>{const b=e.currentTarget;b.disabled=true;try{await fn()}catch(err){fail(err)}finally{b.disabled=false}})}
let stopGallery;
function page(title,mode){
 stopGallery?.();view=mode;render();$('heading').textContent=title;$('notice').textContent='';$('count').textContent='';$('grid').className='listing';const box=el('div',undefined,'sun-page');$('grid').replaceChildren(box);return box}
function inspectIcon(entries,index){
 const viewer=el('dialog',undefined,'detail icon-viewer'),title=el('h2'),position=el('span'),stage=el('div',undefined,'icon-stage'),img=el('img');
 const top=el('header',undefined,'sheet-head'),bottom=el('footer'),download=button('下载原图',saveOriginal,'inline-link');
 viewer.setAttribute('aria-label','图标大图');position.setAttribute('aria-live','polite');img.draggable=false;
 async function saveOriginal(){
  const entry=entries[index];
  if(download.disabled)return;
  download.disabled=true;
  try{
   const url=new URL(entry.src,location.href);
   const match=url.origin===location.origin&&url.pathname.match(/^\/dock-asset\/([a-z0-9_-]+)$/i);
   let hash=entry.asset||match?.[1];
   if(!hash&&entry.src.startsWith('data:image/png'))hash=(await dockCall('stageIcon',{png:entry.src})).image;
   if(!hash)throw new Error('找不到可导出的本机图标。');
   await dockNative('export',{image:hash});
  }catch(err){position.textContent=err.message}
  finally{download.disabled=false}
 }
 function show(next){
  index=next;const entry=entries[index];img.src=entry.src;img.alt=entry.name;title.textContent=entry.name;
  position.textContent=(index+1)+' / '+entries.length;prev.disabled=index===0;nextButton.disabled=index===entries.length-1;
 }
 function step(n){if(index+n>=0&&index+n<entries.length)show(index+n)}
 const prev=button('上一个',()=>step(-1)),nextButton=button('下一个',()=>step(1));
 top.append(title,button('关闭大图',()=>viewer.close()));stage.append(img);bottom.append(prev,position,nextButton,download);viewer.append(top,stage,bottom);
 viewer.onkeydown=e=>{if(e.key==='ArrowLeft'||e.key==='ArrowRight'){e.preventDefault();step(e.key==='ArrowLeft'?-1:1)}};
 let start;
 stage.onpointerdown=e=>{if(e.isPrimary){start=[e.clientX,e.clientY];stage.setPointerCapture(e.pointerId)}};
 stage.onpointercancel=()=>{start=null};
 stage.onpointerup=e=>{if(!start)return;const dx=e.clientX-start[0],dy=e.clientY-start[1];start=null;if(Math.abs(dx)>40&&Math.abs(dx)>1.4*Math.abs(dy))step(dx<0?1:-1)};
 document.body.append(viewer);viewer.onclose=()=>viewer.remove();show(index);viewer.showModal();
}
const iconTerm=text=>String(text||'').normalize('NFKC').toLowerCase().replace(/[\s._·‐‑–—-]/gu,'')
 .replace(/網絡|網路|网路/g,'网络').replace(/服務/g,'服务').replace(/音樂/g,'音乐')
 .replace(/視頻|影片/g,'视频').replace(/資料庫/g,'数据库').replace(/搜尋/g,'搜索');
// Permit one edit in longer English names, keeping short IDs and numbers precise.
function similarWord(a,b){
 if(Math.abs(a.length-b.length)>1||!/^[a-z]{4,32}$/.test(a)||!/^[a-z]{4,32}$/.test(b))return false;
 if(a.length>b.length)[a,b]=[b,a];
 let i=0;while(i<a.length&&a[i]===b[i])i++;
 if(a.length!==b.length)return a.slice(i)===b.slice(i+1);
 return a.slice(i+1)===b.slice(i+1)||(a[i]===b[i+1]&&a[i+1]===b[i]&&a.slice(i+2)===b.slice(i+2));
}
function iconWords(query){
 return [...new Set(query.slice(0,160).split(/[\s,，、;/；|]+/u).map(iconTerm).filter(Boolean))];
}
function iconMatch(entry,words){
 return words.every(word=>entry.terms.some(term=>term.includes(word)||similarWord(term,word)));
}
function iconThumbnail(entry){
 const img=el('img');img.alt='';img.loading='lazy';img.decoding='async';
 if(entry.thumbnail)img.onerror=()=>{img.onerror=null;img.src=entry.src};
 img.src=entry.thumbnail||entry.src;return img;
}
// Keep unchanged nodes attached. Recreating a no-store image reloads it,
// and replacing a whole grid would drop focus and reset its scroll area.
function syncChildren(parent,nodes){
 const keep=new Set(nodes);
 for(const child of [...parent.children])if(!keep.has(child))child.remove();
 nodes.forEach((node,i)=>{
  const at=parent.children[i];
  if(node!==at)parent.insertBefore(node,at||null);
 });
}
function updateThemeGaps(button,theme){
 const count=theme.missing;
 button.textContent='未设计图标 '+count;
 button.disabled=!count;
 button.title=!count?'本机图标已全部设计':!theme.hasStyle?'打开补图页填写这套主题的提示词':'在「匹配新图标」中补充「'+theme.name+'」的图标';
 button.setAttribute('aria-label',theme.name+' · '+button.textContent);
}
function openThemeLibrary({themeId,title,selected,extra=[],onPick}){
 const source=themeId==null?null:dockTheme(themeId);
 const query=iconTerm(title);
 const entries=[...themeAssets(source,extra).values()].map(entry=>{
  const terms=[entry.name,...entry.aliases].map(iconTerm).filter(Boolean);
  // Put a related desktop application next to its tray entry when possible.
  const related=query&&terms.some(t=>t===query||Math.min(t.length,query.length)>=3&&(t.includes(query)||query.includes(t)));
  return {...entry,terms,src:dockUrl(entry.asset),summary:entry.saved?'已存入主题':'候选图',
    rank:entry.asset===selected?0:related?1:entry.saved?2:3};
 }).sort((a,b)=>a.rank-b.rank||a.name.localeCompare(b.name,'zh-CN',{numeric:true}));
 const name=(source?'「'+source.name+'」':'当前主题')+' · 为「'+title+'」选图';
 browseTheme({name,entries},()=>{},{selected,onPick});
}
function browseTheme(theme,onClose,picker=null){
 const content=dialog(theme.name),icons=el('ul',undefined,'theme-icons sunny-scroll-area');
 const tools=el('div',undefined,'theme-browse-tools'),field=el('label',undefined,'search-field'),search=el('input');
 const views=el('div',undefined,'theme-browse-views'),counter=el('output'),empty=el('div',undefined,'blank');
 const gaps=button('',()=>{$('sheet').close();matchIcon({theme:theme.id,gaps:true})},'inline-link theme-undesigned');
 let observer;
 if(!picker)$('closeSheet').before(gaps);
 else{
  icons.classList.add('theme-picker');
  // A full set can have hundreds of high-resolution PNGs. Decode only the
  // visible rows and a single buffer row as the user scrolls.
  observer=new IntersectionObserver(changes=>{
   for(const {target,isIntersecting} of changes)if(isIntersecting){
    target.src=target.dataset.src;observer.unobserve(target);
   }
  },{root:icons,rootMargin:'120px 0px'});
 }
 $('sheet').addEventListener('close',()=>{
  gaps.remove();observer?.disconnect();
  if(picker&&icons.isConnected)content.replaceChildren();
  onClose();
 },{once:true});
 search.type='search';search.maxLength=160;search.placeholder='搜索名称或功能';search.setAttribute('aria-label',search.placeholder);
 field.append($('themeLookup').querySelector('svg').cloneNode(true),search,counter);
 const source=el('select',undefined,'theme-library-source');
 if(picker){
  source.setAttribute('aria-label','图片来源');
  for(const [value,label] of [['all','本主题全部'],['saved','已存入主题'],['draft','候选图']])source.add(new Option(label,value));
  source.onchange=()=>filter();
 }
 views.setAttribute('role','group');views.setAttribute('aria-label','图标视图');
 const modes=[
  ['large','大图标','M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z'],
  ['small','小图标','M3 3h4v4H3zM10 3h4v4h-4zM17 3h4v4h-4zM3 10h4v4H3zM10 10h4v4h-4zM17 10h4v4h-4zM3 17h4v4H3zM10 17h4v4h-4zM17 17h4v4h-4z'],
  ['list','列表','M3 5h2m4 0h12M3 12h2m4 0h12M3 19h2m4 0h12']
 ];
 let mode='large',names=false;
 try{
  const saved=localStorage.getItem('studio-icon-view');
  if(modes.some(([id])=>id===saved))mode=saved;
  names=!!picker||localStorage.getItem('studio-icon-names')==='true';
 }catch{}
 const toggle=button('名称',()=>{names=!names;layout()},'theme-name-toggle');
 toggle.setAttribute('aria-label','显示图标名称');
 for(const [id,label,path] of modes){
  const b=button('',()=>{mode=id;layout()},'theme-view');b.dataset.mode=id;b.title=label;b.setAttribute('aria-label',label);
  b.innerHTML='<svg class="glyph" viewBox="0 0 24 24" aria-hidden="true"><path d="'+path+'"/></svg>';
  b.append(el('span',label));views.append(b);
 }
 function layout(){
  const anchor=[...icons.children].find(li=>li.offsetTop+li.offsetHeight>icons.scrollTop);
  icons.dataset.mode=mode;icons.classList.toggle('show-names',names||mode==='list');
  for(const b of views.children)b.setAttribute('aria-pressed',String(b.dataset.mode===mode));
  toggle.disabled=mode==='list';toggle.setAttribute('aria-pressed',String(names||toggle.disabled));
  if(anchor)icons.scrollTop=anchor.offsetTop;
  if(!picker)try{localStorage.setItem('studio-icon-view',mode);localStorage.setItem('studio-icon-names',String(names))}catch{}
 }
 // Reuse the actual images during filtering. Studio serves private artwork
 // with no-store, so rebuilding the nodes would fetch it again per keystroke.
 const tiles=new WeakMap();
 let shown;
 function tile(entry){
  let li=tiles.get(entry);
  if(!li){
   li=el('li');
   const open=button('',()=>{
    if(!picker)return inspectIcon(shown,shown.indexOf(entry));
    picker.onPick(entry);$('sheet').close();
   },'icon-zoom');
   let image;
   if(picker){
    open.setAttribute('aria-pressed',String(entry.asset===picker.selected));
    image=el('img');image.alt='';image.decoding='async';image.dataset.src=entry.src;
    image.onerror=()=>{open.disabled=true;open.title='图片不可用'};
    observer.observe(image);
   }else image=iconThumbnail(entry);
   open.append(image,el('span'),el('small'));li.append(open);
   tiles.set(entry,li);
  }
  const open=li.firstElementChild;
  if(open.title!==entry.name){
   open.setAttribute('aria-label',(picker?'选用 ':'放大 ')+entry.name);open.title=entry.name;
   open.children[1].textContent=entry.name;
  }
  if(open.lastElementChild.textContent!==entry.summary)open.lastElementChild.textContent=entry.summary;
  return li;
 }
 function filter(preserve=false){
  const top=preserve?icons.scrollTop:0;
  const words=iconWords(search.value);
  shown=theme.entries.filter(entry=>(!picker||source.value==='all'||entry.saved===(source.value==='saved'))&&iconMatch(entry,words));
  counter.textContent=shown.length!==theme.entries.length?shown.length+' / '+theme.entries.length:theme.entries.length+' 个图标';
  syncChildren(icons,shown.map(tile));
  icons.hidden=!shown.length;empty.hidden=!!shown.length;icons.scrollTop=top;
 }
 const initial=picker?'':$('themeSearch').value.trim(),initialWords=iconWords(initial);
 if(initial&&theme.entries.some(entry=>iconMatch(entry,initialWords)))search.value=initial;
 search.oninput=()=>filter();
 search.onkeydown=e=>{
  if(e.key==='Escape'&&!e.isComposing&&search.value){e.preventDefault();search.value='';filter()}
 };
 const message=el('p'),clear=button(picker?'查看全部':'清除搜索',()=>{search.value='';source.value='all';filter();search.focus()});
 const add=button('匹配新图标',()=>{$('sheet').close();matchIcon({theme:theme.id,name:search.value.trim()})},'inline-link');
 empty.append(message,add,clear);
 function update(next){
  theme=next||{id:theme.id,name:theme.name,entries:[]};
  if($('sheetTitle').textContent!==theme.name)$('sheetTitle').textContent=theme.name;
  message.textContent=!next?'此主题已删除':theme.entries.length?'没有匹配的图标':picker?'这套主题还没有可以复用的图标。':'这个主题还没有图标。';
  gaps.hidden=!next;
  if(next)updateThemeGaps(gaps,theme);
  add.hidden=!theme.missing;clear.hidden=!theme.entries.length;
  filter(true);
 }
 tools.append(field);if(picker)tools.append(source);tools.append(views);if(!picker)tools.append(toggle);
 content.append(tools,icons,empty);layout();update(theme);
 if(picker)search.focus();
 return {id:theme.id,update,visible:()=>$('sheet').open&&icons.isConnected};
}
async function applyGalleryTheme(scope,theme,progress,label){
 progress.hidden=false;progress.removeAttribute('value');label.textContent='正在应用主题…';
 const result=await dockCall('applyTheme',{theme:theme.id});
 const count=typeof result.applied==='number'?result.applied:Object.keys(result.applied||{}).length;
 if(!count)throw Error('这套主题还没有与本机应用匹配的图标。');
 progress.max=1;progress.value=1;
 label.textContent='已应用到 SunnyDock · '+count+' 个图标';
}
async function themes(openId){
 const box=page('我的主题','gallery'),current=scope;
 box.append(el('p','正在读取主题…','muted'));
 const result=await request('/'+current+'/folders',{browse:true}).catch(err=>{box.replaceChildren();throw err});
 if(!box.isConnected)return;
 const grid=el('div',undefined,'theme-cards'),empty=el('div',undefined,'panel blank');
 const noThemes=el('div',undefined,'panel blank');
 noThemes.append(el('h2','还没有保存的主题'),el('p','生成一组图标后，就可以在这里预览和应用。'),action('前往图标生成',generate));
 box.replaceChildren(grid,empty,noThemes);
 const addMissing=button('匹配新图标',()=>matchIcon({name:$('themeSearch').value.trim()}));
 empty.append(el('p','没有找到匹配的主题或图标'),addMissing,button('清除搜索',()=>{$('themeSearch').value='';filter();$('themeSearch').focus()}));
 const icon=id=>$(id).content.cloneNode(true);
 const cards=new Map();
 let browser;
 function browse(theme){
  const opened=browseTheme(theme,()=>{if(browser===opened)browser=null});
  browser=opened;
 }
 function operation(title,run){
  return action(title,run);
 }
 function createCard(id){
  const t={id,entries:[]},images=new WeakMap(),placeholder=el('span','暂无图标');
  const card=el('article',undefined,'panel theme-card'),preview=el('div',undefined,'theme-preview'),ops=el('div',undefined,'theme-actions');
  const progress=el('progress'),label=el('output');progress.hidden=true;progress.setAttribute('aria-label','主题应用进度');label.setAttribute('role','status');
  const apply=operation('应用',async()=>{
   if(!confirm('将「'+t.name+'」应用到 SunnyDock？只会替换已匹配的图标，其他图标保持原样。'))return;
   try{await applyGalleryTheme(current,t,progress,label)}catch(e){progress.hidden=true;label.textContent='应用失败：'+e.message}
  });
  apply.classList.add('apply-theme');
  const edit=action('',()=>{
   stopGallery?.();
   document.querySelector('main').dataset.view='edit';
   $('themeLookup').hidden=$('createIcons').hidden=$('targets').hidden=true;
   window.scrollTo(0,0);return editGalleryTheme(current,t.id);
  }),remove=operation('',async()=>{
   if(!confirm('删除主题「'+t.name+'」？'))return;
   const {version}=await request('/'+current+'/openTheme',{theme:t.id});
   await request('/'+current+'/deleteTheme',{theme:t.id,version});
   if(box.isConnected)await themes();
  });
  for(const [b,title,symbol] of [[edit,'编辑','editMark'],[remove,'删除','trashMark']]){
   b.className='theme-tool';b.title=title;b.setAttribute('aria-label',title+'主题 '+t.name);b.append(icon(symbol));
  }
  ops.append(edit,remove,apply);
  const line=el('div',undefined,'theme-meta'),summary=el('div'),title=el('h2'),open=button('',()=>browse(t),'theme-open');
  const coverage=el('div',undefined,'theme-coverage'),count=el('span',undefined,'muted');
  const gaps=button('',()=>matchIcon({theme:t.id,gaps:true}),'inline-link theme-undesigned');
  const promptHint=el('small','可在补图页填写主题提示词。','muted');
  open.setAttribute('aria-haspopup','dialog');title.append(open);
  summary.append(title);line.append(summary,ops);
  coverage.append(count,gaps,promptHint);
  card.append(preview,line,coverage,progress,label);
  function update(next,index,metadata,inventory){
   if(next.name!==t.name){
    t.name=next.name;
    open.title=open.textContent=t.name;open.setAttribute('aria-label','浏览主题：'+t.name);
    for(const b of [edit,remove])b.setAttribute('aria-label',b.title+'主题 '+t.name);
   }
   // An item's ID survives title, tag and keyword edits. Only replacing its
   // artwork should replace its cached thumbnail in either view.
   const previous=new Map(t.entries.map(entry=>[entry.item,entry]));
   t.entries=next.entries.map(entry=>{
    const prior=previous.get(entry.item);
    const {aliases=[],tags=[],description=''}=metadata?.[entry.item]||{};
    entry.terms=[...new Set([entry.name,...aliases,...tags,description].map(iconTerm).filter(Boolean))];
    entry.summary=tags.slice(0,3).join(' · ')||description.split('。')[0];
    return prior && entry.item!=null && prior.src===entry.src && prior.thumbnail===entry.thumbnail ?
     Object.assign(prior,entry):entry;
   });
   if(preview.dataset.tint!==String(index%6))preview.dataset.tint=index%6;
   const thumbs=t.entries.slice(0,8).map(entry=>{
    if(!images.has(entry))images.set(entry,iconThumbnail(entry));
    return images.get(entry);
   });
   syncChildren(preview,thumbs.length?thumbs:[placeholder]);
   // Count only saved artwork for this machine's designable items. A draft,
   // a reference image and icons from other themes do not fill a gap.
   const saved=new Set(t.entries.map(e=>String(e.item)));
   t.missing=inventory.reduce((n,id)=>saved.has(id)?n:n+1,0);
   t.hasStyle=!!next.style?.trim();
   count.textContent='已设计 '+(inventory.length-t.missing)+' / '+inventory.length;
   updateThemeGaps(gaps,t);
   promptHint.hidden=t.hasStyle||!t.missing;
   apply.disabled=!t.entries.length;
  }
  return {theme:t,card,update};
 }
 function filter(){
  const query=$('themeSearch').value.toLowerCase().trim(),words=iconWords(query);
  let matches=0;
  for(const {theme:t,card} of cards.values()){
   const show=!query||t.name.toLowerCase().includes(query)||t.entries.some(e=>iconMatch(e,words));
   if(card.hidden===show)card.hidden=!show;
   if(show)matches++;
  }
  grid.hidden=!matches;empty.hidden=!!matches||!cards.size;noThemes.hidden=!!cards.size;
 }
 function refresh(data,initial=false){
  const top=window.scrollY,list=data.themes||data;
  const ids=new Set(list.map(t=>t.id)),inventory=Object.keys(data.metadata||{});
  for(const id of cards.keys())if(!ids.has(id))cards.delete(id);
  const nodes=list.map((t,i)=>{
   if(!cards.has(t.id))cards.set(t.id,createCard(t.id));
   const entry=cards.get(t.id);
   entry.update(t,i,data.metadata,inventory);
   return entry.card;
  });
  syncChildren(grid,nodes);
  $('count').textContent='SunnyDock · '+list.length+' 套主题';
  filter();
  if(browser?.visible())browser.update(cards.get(browser.id)?.theme);
  if(!initial&&window.scrollY!==top)window.scrollTo(0,top);
 }
 $('themeSearch').oninput=filter;refresh(result,true);
 if(openId){
  const entry=cards.get(Number(openId));
  if(entry)browse(entry.theme);else fail(Error('主题已被删除'));
 }
 stopGallery=()=>{$('themeSearch').oninput=null;stopGallery=null;};
}
function generate(prefill={}){
 stopGallery?.();
 if(generationMode!=='match')return openIconPage();
 if(prefill.single||prefill.name||prefill.item)return openMatchPage('dock',prefill);
 return openSupplementPage(prefill);
}
function matchIcon(prefill={}){generationMode='match';return generate(prefill).catch(fail)}
function tutorial(){
 const content=dialog('第一次制作图标');
 const steps=el('ol',undefined,'tutorial-steps');
 const topics=[
  ['先看本机应用','图标生成页列出本机应用、开始菜单和托盘图标。展开「主题参考」选择一套风格，也可以沿用应用原图。'],
  ['配置图片服务','在「系统设置」添加 API Key，分别命名并选中要用的密钥。保存后，生成任务会向图片服务发送应用名称、描述、提示词及所选参考图，可能产生费用。'],
  ['选择生成方式','制作新风格时选「生成整套主题」。给已有主题补图时，点该套的「未设计图标」，勾选多项后点「生成所选」。在每行选一枚候选，再点「存入主题」一次保存。'],
  ['保存并应用','每组候选中点选一枚，保存主题。在「我的主题」点「应用」即可替换 SunnyDock 内匹配的图标，其他应用的图标保持原样。']
 ];
 topics.forEach(([title,text],i)=>{
  const row=el('li'),details=el('div');
  details.append(el('strong',title),el('p',text));row.append(el('span',String(i+1)),details);steps.append(row);
 });
 const actions=el('div',undefined,'guide-actions');
 const next=fn=>()=>{$('sheet').close();fn?.()};
 actions.append(button('先看主题',next(()=>$('gallery').click())),button('匹配新图标',next(()=>matchIcon())),button('配置图片服务',next(()=>{$('preferences').click()}),'mini-btn primary'));
 content.append(steps,actions);
}
$('createIcons').onclick=()=>{generationMode='whole';generate().catch(fail)};
$('gallery').onclick=()=>themes().catch(fail);
$('generatePage').onclick=()=>generate().catch(fail);
$('preferences').onclick=configureImages;
$('tutorial').onclick=tutorial;
$('closeSheet').onclick=()=>$('sheet').close();
for(const [id,mode] of [['wholeMode','whole'],['matchMode','match']]){
 $(id).onclick=()=>{if(mode!==generationMode){generationMode=mode;generate().catch(fail)}};
}
generate().catch(fail);
