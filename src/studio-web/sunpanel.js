'use strict';
const themePages=new Map();
// Preserve the uploaded PNG for the server. Only formats the PNG decoder
// cannot read need a browser conversion before checking the whole selection.
async function iconCanvas(src){
 const img=new Image();img.src=src;await img.decode();
 const side=640,source=el('canvas');source.width=source.height=side;
 const ctx=source.getContext('2d'),fit=side/Math.max(img.naturalWidth,img.naturalHeight);
 const w=img.naturalWidth*fit,h=img.naturalHeight*fit;
 ctx.imageSmoothingQuality='high';ctx.drawImage(img,(side-w)/2,(side-h)/2,w,h);
 return source;
}
// Legacy themes can lack a thumbnail. Only the fallback renderer needs this.
async function themeImages(src){
 const source=await iconCanvas(src),side=source.width,ctx=source.getContext('2d');
 const raster=ctx.getImageData(0,0,side,side);
 const {left,right,top,bottom}=cleanIconPixels(raster.data,side,side);ctx.putImageData(raster,0,0);
 const cw=right-left+1,ch=bottom-top+1,scale=240/Math.max(cw,ch);
 const dw=Math.max(1,Math.round(cw*scale)),dh=Math.max(1,Math.round(ch*scale));
 const small=el('canvas');small.width=small.height=256;
 const paint=small.getContext('2d');paint.imageSmoothingQuality='high';
 paint.drawImage(source,left,top,cw,ch,Math.floor((256-dw)/2),Math.floor((256-dh)/2),dw,dh);
 return {small};
}
async function fitThemeSelection(call,scope,selected,onProgress){
 const images=[...new Set(Object.values(selected))],replacements=new Map();
 const {convert}=await call('themeSources',{images});
 for(const id of convert){
  const source=await iconCanvas('/'+scope+'-asset/'+id);
  const {image}=await call('stageIcon',{png:source.toDataURL('image/png')});
  replacements.set(id,image);onProgress?.(replacements.size,convert.length);
 }
 return Object.fromEntries(Object.entries(selected).map(([id,image])=>[id,replacements.get(image)||image]));
}
function confirmDockImages(count,sendImage){
 return acceptDockCost('本次将调用图像服务 '+count+' 次，预计生成 '+count*3+' 个候选。'+
  '\n将发送应用名称、说明和提示词。'+(sendImage?'':'本次不发送参考图。'));
}
// Opening a card only fills the input. Saving over an existing theme always
// needs a separate confirmation tied to its exact name.
function chooseThemeSave({themes,initial='',current=null,copy=false,single=''}){
 const sheet=$('sheet'),content=dialog(single?'存入主题 · '+single:copy?'另存主题':'保存主题');
 const form=el('form',undefined,'style-save-form theme-save-form'),label=el('label','主题名称'),name=el('input');
 name.type='text';name.value=initial;name.maxLength=80;name.autocomplete='off';
 name.placeholder='输入新名称，或点选下方已有主题';label.append(name);
 const head=el('div',undefined,'style-save-actions');
 head.append(el('span','本机已有主题 · '+themes.length,'style-count'),button('新建主题',()=>fill(''),'inline-link'));
 const list=el('div',undefined,'style-options sunny-scroll-area');
 list.setAttribute('role','group');list.setAttribute('aria-label','本机已有主题');
 const cards=themes.map(t=>{
  const card=button('',()=>fill(t.name),'style-option'),art=el('img',undefined,'style-art'),text=el('span',undefined,'style-option-text');
  art.alt='';art.loading='lazy';art.onerror=()=>{art.onerror=null;art.src='/app.png'};
  art.src=t.styleIcon?'/dock-asset/'+t.styleIcon:'/app.png';
  text.append(el('strong',t.name),el('small',(t.id===current?.id?'当前主题 · ':'')+t.count+' 个图标'));
  card.title=t.name;card.append(art,text);list.append(card);return card;
 });
 if(!themes.length)list.append(el('p','还没有本机主题，输入名称即可保存第一套。','muted'));
 const message=el('output'),actions=el('div',undefined,'style-save-actions'),submit=el('button','保存','mini-btn primary');
 message.setAttribute('role','status');submit.type='submit';
 actions.append(button('取消',()=>sheet.close()),submit);
 form.append(label,head,list,message,actions);content.append(form);
 let approved='',result=null;
 function refresh(){
  approved='';message.textContent='';
  const title=name.value.trim(),existing=themes.some(t=>t.name===title);
  cards.forEach((card,i)=>card.setAttribute('aria-pressed',String(themes[i].name===title)));
  submit.textContent=existing?(single?'存入主题':'更新主题'):current&&!copy?'重命名并保存':'保存新主题';
 }
 function fill(title){name.value=title;refresh();name.focus();name.select()}
 name.oninput=refresh;
 form.onsubmit=e=>{
  e.preventDefault();
  const title=name.value.trim();
  if(!title||title.length>80){message.textContent='请填写 1–80 字的主题名称。';name.focus();return}
  const target=themes.find(t=>t.name===title);
  const rename=!target&&current&&!copy;
  if((target||rename)&&approved!==title){
   approved=title;
   message.textContent=rename?'将「'+current.name+'」重命名为「'+title+'」并保存修改。':
    single?'将更新「'+title+'」中的「'+single+'」，其余图标保持不变。':
    '将用本次编辑的图标和风格覆盖「'+title+'」。可更换名称另存。';
   submit.textContent=rename?'确认重命名':single?'确认更新':'确认覆盖';return;
  }
  result={name:title,target};sheet.close();
 };
 refresh();name.focus();name.select();
 return new Promise(resolve=>sheet.addEventListener('close',()=>resolve(result),{once:true}));
}
async function openIconPage(){
 const scope='dock',prefix='/dock';
 const sunCall=(op,data={})=>request(prefix+'/'+op,data);
 if(!themePages.has(scope))themePages.set(scope,{drafts:new Map(),checked:new Set()});
 const {drafts,checked}=themePages.get(scope);
 view='sunpanel';render();for(const id of ['system','all','watch','preferences','gallery'])$(id)?.setAttribute('aria-pressed','false');
 $('heading').textContent='图标生成';$('count').textContent='';$('notice').textContent='';$('refresh').hidden=true;document.querySelector('.view-modes').hidden=true;
 const page=el('div',undefined,'sun-page');$('grid').classList.add('listing');$('grid').replaceChildren(page);
 const note=el('output');note.setAttribute('role','status');page.append(note);
 try{
 const state=await sunCall('list',{history:true});if(!page.isConnected)return;
 $('count').textContent=state.items.length+' 个图标 · 最多 '+state.workers+' 路并发';
 const action=(label,fn)=>button(label,async e=>{const b=e.currentTarget;b.disabled=true;try{await fn()}catch(err){note.textContent=err.message}finally{b.disabled=false}});
 const field=(tag,value,label)=>{const n=el(tag);n.value=value;n.setAttribute('aria-label',label);return n};
 const panel=el('section',undefined,'panel sun-settings'),style=field('textarea',state.style,'统一提示词');style.rows=3;
 const section=(name,...children)=>{const box=el('details',undefined,'work-section');box.append(el('summary',name),...children);return box};
 const top=el('header',undefined,'prompt-head'),tools=el('div',undefined,'prompt-tools');top.append(el('h2','提示词'),tools);panel.append(top);
 const columns=el('div',undefined,'prompt-columns'),baseBox=el('section'),promptSection=el('section');
 columns.append(baseBox,promptSection);panel.append(columns);
 const baseText=el('p',state.base,'base-preview'),baseHead=el('header');
 function editBase(){
  if(!confirm('编辑默认构图规则？保存后会用于这个页面之后的图标生成。'))return;
  const content=dialog('编辑默认提示词'),editor=field('textarea',state.base,'默认提示词');editor.rows=7;editor.maxLength=2000;
  content.append(editor,action('保存',async()=>{state.base=(await sunCall('basePrompt',{value:editor.value})).base;baseText.textContent=state.base;$('sheet').close()}));
 }
 baseHead.append(el('h3','默认构图'),action('编辑',editBase),action('重置',async()=>{if(confirm('恢复初始构图规则？')){state.base=(await sunCall('basePrompt',{reset:true})).base;baseText.textContent=state.base}}));
 baseBox.append(baseHead,baseText);
 const updateSaved=mountStudioStyles({state,scope,style,section:promptSection,tools,call:sunCall});
 const effectiveStyle=()=>[state.base,style.value.trim()].join('\n\n');
 page.prepend(panel);
 const bar=el('div',undefined,'sun-bar'),themes=el('select');themes.setAttribute('aria-label','选择参考主题');
 const table=el('div',undefined,'panel sun-table'),rows=new Map();let batch=false,stopCount=0;
 const descriptionOf=d=>d.description.trim().slice(0,300);
 const references={all:true,rows:{},mode:'shape',modes:{},...state.references},workspace=themePages.get(scope);
 async function loadSource(theme=null){
  const result=await sunCall('referenceIcons',{theme});
  return {...result,theme,name:result.name||state.themes.find(t=>t.id===theme)?.name||'Windows 原图'};
 }
 let defaultSource=await loadSource();
 const books=new Map([[state.style.trim(),state.drafts]]);
 for(const d of state.previousDrafts||[]){
  if(!books.has(d.prompt))books.set(d.prompt,[]);
  books.get(d.prompt).push(d);
 }
 let activePrompt=state.style.trim();
 const initialPrompt=activePrompt;
 const promptKeys=JSON.parse(localStorage.getItem('studio-prompts:'+scope)||'[]');
 if(!promptKeys.length)promptKeys.push(initialPrompt);
 function promptIndex(){
  let index=promptKeys.indexOf(activePrompt);
  if(index<0){index=promptKeys.push(activePrompt)-1}
  localStorage.setItem('studio-prompts:'+scope,JSON.stringify(promptKeys));
  return index;
 }
 promptIndex();
 if(!page.isConnected)return;
 if(!state.themes.some(t=>t.id===workspace.referenceTheme))delete workspace.referenceTheme;
 let source=workspace.referenceTheme?await loadSource(workspace.referenceTheme):defaultSource;
 if(!page.isConnected)return;
 const referenceTitle=el('span',source.name);
 referenceTitle.setAttribute('aria-live','polite');
 function options(){
  themes.replaceChildren();
  if(!defaultSource.theme)themes.add(new Option(defaultSource.name+'（默认）',''));
  for(const t of state.themes){
   const isDefault=t.id===defaultSource.theme;
   themes.add(new Option(t.name+(isDefault?'（默认）':''),isDefault?'':t.id));
  }
  themes.value=String(workspace.referenceTheme||'');
 }
 options();
 const controls=new Map();
 let updatingReference=false;
 const settingFor=id=>{
  const enabled=id==null?references.all:references.rows[id]??references.all;
  return enabled?(references.modes[id]||references.mode||'shape'):'off';
 };
 const refFor=id=>settingFor(id)!=='off'?source.icons[id]||'':'';
 const modeFor=id=>refFor(id)?settingFor(id):'off';
 const signatureFor=(style,ref,mode)=>JSON.stringify([style,ref||'',mode]);
 function showReferences(){
  referenceTitle.textContent=source.name;
  for(const repaint of controls.values())repaint();
  for(const r of rows.values())r.preview();
 }
 function switchFor(label,id){
  const wrap=el('span'),toggle=el('label',label,'reference-switch'),input=el('input');
  input.type='checkbox';input.setAttribute('role','switch');toggle.append(input);
  const mode=strategySelect(id==null?'统一':rows.get(id)?.item.title||state.items.find(app=>app.id===id)?.title||label,settingFor(id));
  wrap.style.cssText='display:flex;align-items:center;flex-wrap:wrap;gap:4px 8px';
  mode.style.cssText='width:auto;max-width:100%;min-height:26px;padding-block:2px;font-size:12px';
  toggle.style.marginTop='0';if(id!=null)wrap.style.marginTop='6px';
  if(id==null)wrap.append(toggle,el('span','参考图用法','muted'),mode);else wrap.append(toggle,mode);
  const repaint=()=>{mode.value=settingFor(id);input.checked=mode.value!=='off'};
  controls.set(id,repaint);repaint();
  input.onchange=mode.onchange=async e=>{
   if(updatingReference||batch||[...rows.values()].some(r=>r.busy())){
    repaint();note.textContent='请等当前任务完成后再调整参考方式。';return;
   }
   const previous=references.modes[id]||references.mode;
   const next=e.target===mode?mode.value:input.checked?(previous&&previous!=='off'?previous:'shape'):'off';
   updatingReference=input.disabled=mode.disabled=true;
   try{
    const target=id==null?{all:true}:{id};
    Object.assign(references,await sunCall('reference',{...target,enabled:next!=='off',mode:next}));
   }catch(e){note.textContent=e.message}
   finally{updatingReference=input.disabled=mode.disabled=false;showReferences()}
  };
  return wrap;
 }
 // The Windows catalogue already groups identical artwork. Different apps with the same short description must stay independent.
 const groupFor=id=>[[id,rows.get(id)]];
 const selectionKey=id=>'theme-selection:'+scope+':'+(promptKeys.indexOf(activePrompt)===0?'':promptKeys.indexOf(activePrompt)+':')+id;
 function remember(id,d){
  if(d.choice!=null&&!promptKeys.includes(activePrompt))promptIndex();
  if(d.choice==null){localStorage.removeItem(selectionKey(id));return}
  localStorage.setItem(selectionKey(id),JSON.stringify({generation:d.file||null,choice:d.choice,file:d.file||null,picked:d.choice===-2?d.picked:null,theme:d.choice===-1?d.theme:null}));
 }
 function choose(id,choice,source){
  for(const [key,r] of (choice===-1?[[id,rows.get(id)]]:groupFor(id))){
   r.draft.choice=choice;
   if(choice!=null&&choice>=0){r.draft.file=source;delete r.draft.picked}
   if(choice===-2)r.draft.picked=source;
   if(choice===-1)r.draft.theme=source;
   remember(key,r.draft);r.paint();
  }
 }
 const run=async(fn,ids)=>{
  if(batch)return;
  if(!ids.length)throw Error('请先勾选图标');
  const generating=fn==='generate';
  if(generating){
   if(updatingReference)throw Error('请等参考方式保存完成。');
   if(!confirmDockImages(ids.length,ids.some(id=>!['off','palette'].includes(modeFor(id)))))return;
  }
  batch=true;const started=stopCount;let ok=0,active=0,failed=0;
  try{
   if(generating){
    state.generationId=(await sunCall('generationState')).generationId;
    if(started!==stopCount)return;
    const prompt=style.value.trim();
    await sunCall('style',{style:prompt});updateSaved(prompt);
   }
   const queue=[...ids];
   const progress=()=>{
    if(generating&&started===stopCount)note.textContent='正在生成 '+active+' 项 · 排队 '+queue.length+' 项 · 已完成 '+ok+' / '+ids.length+(failed?' · 失败 '+failed+' 项':'');
   };
   const worker=async()=>{
    while(queue.length&&started===stopCount){
     const id=queue.shift(),row=rows.get(id);
     active++;progress();
     try{if(generating)await row.generate(false,true);else await row.apply();ok++}
     catch(e){failed++;row.status.textContent=e.message}
     finally{active--;progress()}
    }
   };
   await Promise.all(Array.from({length:generating?Math.min(state.workers,ids.length):1},worker));
   if(started===stopCount)note.textContent='完成 '+ok+' / '+ids.length+' 项'+(failed?' · 失败 '+failed+' 项':'');
  }finally{batch=false}
 };
 bar.append(themes,action('参考本套主题',async()=>{
  if(batch)throw Error('请等待当前批次结束后再切换参考主题');
  const theme=Number(themes.value)||null;
  source=theme?await loadSource(theme):defaultSource;
  workspace.referenceTheme=theme;
  showReferences();
  note.textContent='已载入「'+source.name+'」，开启「参考现有图标」的项目将使用这套图标。';
 }));
 async function saveIcons(single=null){
  if(single&&rows.get(single.id).draft.choice==null)throw Error('请先选择候选图');
  const choice=await chooseThemeSave({themes:state.themes,single:single?.title});
  if(!choice||!page.isConnected)return;
  const {name,target}=choice;
  const base=target?await sunCall('openTheme',{theme:target.id}):null;
  note.textContent='正在保存「'+name+'」…';
  const savedStyle=style.value;
  const selected={},snapshot=[...rows].filter(([id])=>!single||id===single.id).map(([id,r])=>[id,{...r.draft}]);
  for(const [id,d] of snapshot){
   if(d.choice==null){
    if(base?.icons[id]){selected[id]=base.icons[id];continue}
    const item=rows.get(id).item;selected[id]=item.master||item.image;continue;
   }
   if(d.choice===-1){selected[id]=d.theme;continue}
   if(d.choice===-2&&d.picked.startsWith(prefix+'-asset/')){selected[id]=d.picked.split('/').pop();continue}
   const src=d.choice===-2?d.picked:(await sheetChoices(prefix+'-draft/'+d.file))[d.choice].toDataURL('image/png');
   selected[id]=(await sunCall('stageIcon',{png:src})).image;
  }
  const fitted=await fitThemeSelection(sunCall,scope,selected);
  let saved;
  if(single&&base){
   const updated=Object.fromEntries(Object.entries(base.icons).map(([id,image])=>[id,{...base.details[id],image}]));
   const d=snapshot[0][1];
   updated[single.id]={image:fitted[single.id],description:d.description,file:d.choice>=0?d.file:null};
   saved=await sunCall('editTheme',{theme:target.id,version:base.version,name,style:base.style,rows:updated});
  }else{
   saved=await sunCall('save',{selected:fitted,setLayout:1,complete:!single,confirmOverwrite:!!target,version:base?.version||null,name,style:savedStyle,descriptions:Object.fromEntries(snapshot.map(([id,d])=>[id,d.description]))});
  }
  workspace.savedTheme=saved.id;state.themes=(await sunCall('list')).themes;options();
  source=workspace.referenceTheme?await loadSource(workspace.referenceTheme):defaultSource;
  showReferences();
  note.textContent=single?'已将「'+single.title+'」存入「'+name+'」':(saved.updated?'已更新':'已保存')+'「'+name+'」';
 }
 const saveTheme=action('保存当前主题',()=>saveIcons());
 const bulk=el('div',undefined,'sun-bar'),all=el('input');all.type='checkbox';const label=el('label');label.append(all,' 全选');all.onchange=()=>{for(const [id,r] of rows){r.check.checked=all.checked;all.checked?checked.add(id):checked.delete(id)}};
 bulk.append(label,action('生成所选',()=>{if(!checked.size)throw Error('请先勾选图标');const grouped=new Map();for(const id of checked){const d=rows.get(id).draft,key=id;const members=groupFor(id);if(members.some(([,r])=>!r.draft.file||r.draft.generatedDescription!==descriptionOf(r.draft)||r.draft.generatedStyle!==signatureFor(effectiveStyle(),refFor(r.id),modeFor(r.id))))grouped.set(key,id)}if(!grouped.size){note.textContent='所选图标已有候选。需要换一组时，点该行刷新。';return}return run('generate',[...grouped.values()])}),action('应用所选',()=>run('apply',[...checked])));
 bulk.append(action('全部停止',async()=>{stopCount++;const stopped=await sunCall('stop');state.generationId=stopped.generationId;note.textContent='已停止派发任务，并取消当前生成请求'}));
 bulk.append(action('清空全部候选',async()=>{if(!confirm('清空所有图标的候选图？'))return;await sunCall('clear',{all:true,prompt:activePrompt});for(const r of rows.values())r.reset()}));
 bulk.append(action('保存补充说明',async()=>{const values=Object.fromEntries([...rows].map(([id,r])=>[id,r.draft.description]));await sunCall('saveDescriptions',{values});for(const [id,r] of rows)r.markSaved(values[id]);note.textContent='全部图标的补充说明已保存'}));
 const commandBar=el('div',undefined,'command-bar');commandBar.append(bulk);if(references){const refBar=el('div',undefined,'reference-bar');refBar.append(switchFor('统一参考现有图标'),el('small','可逐项调整。参考主题未收录的图标仅按文字生成。'));commandBar.append(refBar)}
 const referenceSection=section('主题参考',bar);
 referenceSection.firstChild.append(referenceTitle);
 page.append(referenceSection,commandBar,table);const head=el('div',undefined,'sun-row sun-head');for(const h of ['图标 / 描述','候选图 · 三选一','操作'])head.append(el('strong',h));table.append(head);
 for(const item of state.items)addRow(item);
 arrangeWorkspace({page,table,rows,checked,all,panel,bar,bulk,saveTheme,commandBar,note,scope});
 const modes=el('div',undefined,'prompt-modes');
 const workingPrompt=()=>batch||[...rows.values()].some(r=>r.busy());

 const preset=button('默认参考词',()=>setPrompt(state.defaultStyle),'mini-btn');
 const custom=button('自定义参考词',()=>{
  if(columns.hidden)panel.querySelector('.prompt-toggle').click();
  style.focus();style.select();
 },'mini-btn');
 const history=el('select');history.setAttribute('aria-label','切换参考词草稿');
 function syncHistory(){
  history.replaceChildren(new Option('切换参考词草稿',''));
  for(const text of new Set([...books.keys(),...promptKeys])){
   if(!text||text===activePrompt)continue;
   const name=state.presets?.find(p=>p.style===text)?.name||text.replace(/\s+/g,' ').slice(0,32);
   history.add(new Option(name,text));
  }
  history.hidden=history.options.length<2;
 }
 history.onchange=()=>{if(history.value)setPrompt(history.value)};
 function setPrompt(text){style.value=text;style.dispatchEvent(new Event('input',{bubbles:true}))}
 function switchPrompt(){
  const next=style.value.trim();
  preset.setAttribute('aria-pressed',String(next===state.defaultStyle));
  custom.setAttribute('aria-pressed',String(next!==state.defaultStyle));
  if(next===activePrompt)return;
  if(workingPrompt()){
   style.value=activePrompt;note.textContent='请等当前任务结束后再切换参考词';return;
  }
  const wasEmpty=!books.has(activePrompt)&&!promptKeys.includes(activePrompt)&&!checked.size;
  activePrompt=next;
  if(wasEmpty&&!books.has(next)&&!promptKeys.includes(next))return;
  checked.clear();
  state.drafts=books.get(next)||[];
  for(const [id,r] of rows){
   const saved=state.drafts.find(d=>d.item===id);
   const d=r.draft;
   delete d.picked;delete d.theme;
   Object.assign(d,{file:saved?.file,choice:null,generatedStyle:saved?.style||'',generatedDescription:saved?.description||''});
   restoreExisting(d,saved);
   const last=JSON.parse(localStorage.getItem(selectionKey(id))||'null');
   if(last&&last.generation===(d.file||null))Object.assign(d,last);
   r.check.checked=false;r.status.textContent='';r.paint();
  }
  syncHistory();table.dispatchEvent(new Event('promptchange'));
 }
 style.addEventListener('promptchange',switchPrompt);
 modes.append(preset,custom,history);top.insertBefore(modes,tools);
 syncHistory();switchPrompt();
 function restoreExisting(d,saved){
  if(!saved?.picked)return;
  const pick=dockSheet(saved.file)?.indexOf(saved.picked)??-1;
  if(pick>=0)d.choice=pick;
  else {d.choice=-1;d.theme=saved.picked}
 }
 function addRow(item){
 const saved=state.drafts.find(r=>r.item===item.id);
 const draft={description:'',choice:null,file:saved?.file};restoreExisting(draft,saved);const last=JSON.parse(localStorage.getItem(selectionKey(item.id))||'null');if(last&&(last.generation??last.file??null)===(saved?.file||null))Object.assign(draft,last);const cacheKey='icon-description:'+scope+':'+item.id;
 draft.description=localStorage.getItem(cacheKey)??state.descriptions?.[item.id]??saved?.description??'';draft.generatedDescription=saved?.description||'';draft.generatedStyle=saved?.style||'';drafts.set(item.id,draft);
 const row=el('div',undefined,'sun-row'),identity=el('div',undefined,'sun-identity'),check=el('input'),current=el('img');check.type='checkbox';check.checked=checked.has(item.id);check.setAttribute('aria-label','选择 '+item.title);check.onchange=()=>{check.checked?checked.add(item.id):checked.delete(item.id);all.checked=checked.size===rows.size};current.loading='lazy';const info=el('div'),description=field('input',draft.description,item.title+' 的描述');description.placeholder='补充图标描述';description.maxLength=300;
 row.dataset.id=item.id;
 let committed=state.descriptions?.[item.id]??saved?.description??'';
 const wrap=el('div',undefined,'description-input'),save=button('',async()=>{
  const value=description.value;save.disabled=true;
  try{await sunCall('description',{id:item.id,value});markSaved(value)}catch(e){note.textContent=e.message}finally{paintSave()}
 },'desc-save');
 save.title='保存补充说明';save.setAttribute('aria-label','保存 '+item.title+' 的补充说明');
 save.innerHTML='<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 4h13l3 3v13H4z M8 4v6h8V4 M8 20v-7h8v7"/></svg>';
 function paintSave(){save.disabled=description.value===committed}
 function markSaved(value){committed=value;if(description.value===value)localStorage.removeItem(cacheKey);paintSave()}
 description.oninput=()=>{draft.description=description.value;localStorage.setItem(cacheKey,description.value);paintSave()};paintSave();
 wrap.append(description,save);
 const heading=el('strong',item.title);info.append(heading);
 if(item.aliases?.length){
  const names=el('small','同图标 · '+item.aliases.join('、'),'muted');
  names.title=item.aliases.join('、');
  names.style.cssText='display:block;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-size:11px;max-width:100%';
  info.append(names);
 }
 info.append(wrap);
 const zoom=button('',()=>{
  const images=[{name:item.title+' · Windows 原图',src:prefix+'-asset/'+item.image}];
  if(item.master)images.push({name:item.title+' · Dock 当前图标',src:prefix+'-asset/'+item.master});
  if(refFor(item.id)&&source.theme)images.push({name:item.title+' · '+source.name,src:prefix+'-asset/'+refFor(item.id)});
  inspectIcon(images,Math.max(0,images.findIndex(x=>x.src===current.getAttribute('src'))));
 },'reference-zoom');
 zoom.setAttribute('aria-label','查看大图 '+item.title);zoom.append(current);identity.append(check,zoom,info);
 const picks=el('div',undefined,'sun-picks'),ops=el('div',undefined,'sun-ops'),status=el('small');const paint=()=>{generateButton.textContent=draft.file?'刷新':'生成';picks.replaceChildren();const variants=draft.file?[0,1,2].map(i=>[i,prefix+'-draft/'+draft.file]):[];if(draft.picked)variants.push([-2,draft.picked]);if(draft.theme)variants.push([-1,prefix+'-asset/'+draft.theme]);if(!variants.length)picks.append(el('span','待生成','muted'));for(const [i,src] of variants){const name=i===-2?'图库图标':i===-1?'主题图标':'候选 '+(i+1);
   const tile=el('div',undefined,'candidate-tile'),box=el('input');box.type='checkbox';
   box.setAttribute('aria-label','选用 '+item.title+' '+name);box.checked=draft.choice===i;
   box.onchange=()=>choose(item.id,box.checked?i:null,i===-2?draft.picked:i===-1?draft.theme:draft.file);
   const pick=button('',async()=>{
    try{
     const entries=i<0?[{name:item.title+' · '+name,src}]:(await sheetChoices(src)).map((canvas,n)=>({name:item.title+' · 候选 '+(n+1),src:canvas.toDataURL()}));
     inspectIcon(entries,Math.max(i,0));
    }catch(error){note.textContent=error.message}
   },'candidate-zoom');
   pick.setAttribute('aria-label','查看大图 '+item.title+' '+name);
   tile.dataset.selected=String(box.checked);
   const img=el('img');img.alt='';img.loading='lazy';
   if(i>=0){img.style.objectFit='cover';img.style.objectPosition=['left','center','right'][i]}
   img.src=src;pick.append(img);tile.append(pick,box);picks.append(tile)
  }};
 let working=false;
 const work=async(fn)=>{if(working)throw Error('此项正在处理');working=true;try{await fn()}catch(e){status.textContent=e.message;throw e}finally{working=false}};
 const generate=(refresh=false,inBatch=false)=>work(async()=>{
  if(updatingReference)throw Error('请等参考方式保存完成。');
  if(batch&&!inBatch)throw Error('请等当前批次结束。');
  const referenceImage=refFor(item.id),referenceTheme=source.theme,referenceMode=modeFor(item.id);
  if(!inBatch&&!confirmDockImages(1,!['off','palette'].includes(referenceMode)))return;
  const started=stopCount,generationId=batch?state.generationId:(await sunCall('generationState')).generationId,members=groupFor(item.id),text=descriptionOf(draft),requestedStyle=style.value.trim(),signature=effectiveStyle();status.textContent='正在生成…';
  if(!inBatch){await sunCall('style',{style:requestedStyle});updateSaved(requestedStyle)}
  if(started!==stopCount)throw Error('生成已停止');
  const result=await sunCall('generate',{generationId,id:item.id,ids:members.map(([id])=>id),description:text,refresh,referenceTheme,referenceImage,referenceMode,style:requestedStyle});
  const set=books.get(requestedStyle)||[];
  books.set(requestedStyle,set);state.drafts=set;
  for(const id of result.ids){
   const saved={item:id,file:result.file,description:text,style:signatureFor(signature,referenceImage,referenceMode)};
   const old=set.find(d=>d.item===id);
   if(old)Object.assign(old,saved);else set.push(saved);
   if(activePrompt!==requestedStyle)continue;
   const r=rows.get(id);Object.assign(r.draft,{file:result.file,choice:null,generatedDescription:text,generatedStyle:signatureFor(signature,referenceImage,referenceMode)});delete r.draft.theme;delete r.draft.picked;remember(id,r.draft);r.paint();r.status.textContent='请选择一张'}
 });
 const pickLibrary=()=>galleryGrid(dialog('从图库选择 · '+item.title),async src=>{const {image}=await sunCall('stageIcon',{png:src});choose(item.id,-2,prefix+'-asset/'+image);$('sheet').close()});
 const apply=()=>work(async()=>{
  if(draft.choice==null)throw Error('请先选择候选图');
  status.textContent='正在应用…';
  const master=draft.choice===-1?prefix+'-asset/'+draft.theme:draft.choice===-2?draft.picked:(await sheetChoices(prefix+'-draft/'+draft.file))[draft.choice].toDataURL('image/png');
  const img=await iconCanvas(master);
  const result=await sunCall('apply',{id:item.id,master:img.toDataURL('image/png')});
  item.master=result.master||result.image;preview();status.textContent=result.skipped?'已是当前图标，已跳过':'已应用到 SunnyDock'});
 const reset=()=>{books.set(activePrompt,(books.get(activePrompt)||[]).filter(d=>d.item!==item.id));draft.file=null;draft.choice=null;delete draft.theme;delete draft.picked;status.textContent='';remember(item.id,draft);paint()};
 const generateButton=action('生成',()=>generate(!!draft.file));
 const refControl=switchFor('参考现有图标',item.id);
 const missing=el('small','未收录，仅按文字生成','muted');
 info.append(refControl,missing);
 function preview(){
  const image=refFor(item.id);
  missing.hidden=settingFor(item.id)==='off'||!!image;
  const src=prefix+'-asset/'+(image||item.master||item.image);
  if(current.getAttribute('src')!==src)current.src=src;
  current.alt=item.title+(image?' · '+source.name:' · 当前图标');zoom.title=current.alt;
  refControl.title=image?source.name+' · '+referenceStrategies[modeFor(item.id)]:'仅按文字生成';
 }
 preview();
 ops.append(generateButton,action('沿用当前',()=>choose(item.id,-1,item.master||item.image)),action('图库',pickLibrary),action('应用',apply),action('存入主题',()=>work(()=>saveIcons(item))),action('清空',async()=>{await sunCall('clear',{id:item.id,prompt:activePrompt});reset()}),status);row.append(identity,picks,ops);table.append(row);paint();rows.set(item.id,{id:item.id,item,generate,apply,status,check,paint,draft,reset,preview,busy:()=>working,markSaved,title:info.firstChild});
 }
 }catch(e){note.textContent=e.message}
};

// Keep one reference catalogue per source for this editor only. Never match
// projects by title, array position or a fallback image from a different item.
function themeReferencePicker({state,scope,theme,current,original,call}){
 const sources=new Map([[theme,current]]);
 if(original)sources.set(null,original);
 function sourceFor(key){
  if(!sources.has(key))sources.set(key,call('referenceIcons',{theme:key}).catch(err=>{
   sources.delete(key);throw err;
  }));
  return sources.get(key);
 }
 return function picker(id,title,detail,model,generate){
  const box=el('div',undefined,'theme-reference'),preview=el('span'),source=el('select');
  source.setAttribute('aria-label',title+' 参考来源');
  source.add(new Option('不使用参考图','off'));
  source.add(new Option(original?.name||'Windows 原图',''));
  const enabled=state.references?.rows?.[id]??state.references?.all;
  const saved=Object.hasOwn(referenceStrategies,detail.referenceMode);
  const initial=saved?detail.referenceMode:enabled?(state.references?.modes?.[id]||state.references?.mode||'shape'):'off';
  const selected=saved?detail.referenceTheme:theme;
  for(const entry of state.themes){
   if(entry.id===original?.theme&&entry.id!==selected)continue;
   source.add(new Option(entry.id===theme?'当前主题':entry.name,entry.id));
  }
  if(selected!=null&&!state.themes.some(entry=>entry.id===selected))source.add(new Option('已删除的主题',selected));
  source.value=initial==='off'?'off':String(selected??'');
  const mode=strategySelect(title,initial==='off'?'shape':initial,false);
  preview.setAttribute('aria-live','polite');
  box.append(preview,source,mode);
  let revision=0,image='';
  function settings(){
   const off=source.value==='off';
   return {referenceTheme:off||!source.value?null:Number(source.value),referenceMode:off?'off':mode.value};
  }
  function save(){Object.assign(model,settings())}
  async function refresh(){
   const token=++revision,off=source.value==='off';
   image='';
   preview.replaceChildren();
   mode.disabled=mode.hidden=preview.hidden=off;
   generate.disabled=!off;
   source.title=source.selectedOptions[0].text;
   if(off)return;
   preview.textContent='…';
   function missing(message){
    if(token!==revision)return;
    preview.textContent=message;
    image='';
    generate.disabled=true;
   }
   try{
    const result=await sourceFor(settings().referenceTheme);
    if(token!==revision)return;
    if(!Object.hasOwn(result.icons,id))return missing('未收录');
    const hash=result.icons[id];
    if(!/^[a-f0-9]{64}$/.test(hash))return missing('不可用');
    const img=el('img');
    if(token===1)img.loading='lazy'; // Hydrate saved, off-screen rows only when needed.
    img.alt=title+' · '+result.name+' 参考图';
    img.onload=()=>{if(token===revision){image=hash;generate.disabled=false}};
    img.onerror=()=>missing('不可用');
    img.src='/'+scope+'-asset/'+hash;
    preview.replaceChildren(img);
   }catch{missing('不可用')}
  }
  if(saved)save();
  source.onchange=()=>{save();refresh()};
  mode.onchange=save;
  refresh();
  return {box,input(){
   if(source.value!=='off'&&!image)throw Error('请选择可用的参考图');
   save();
   return {...settings(),referenceImage:image};
  }};
 };
}

async function editGalleryTheme(scope,theme){
 scope='dock';
 const call=(op,data={})=>request('/dock/'+op,{theme,...data});
 const page=el('div',undefined,'sun-page'),notice=el('output'),grid=$('grid');
 grid.replaceChildren(page);page.append(notice);notice.setAttribute('role','status');
 try{
  const [t,state,original]=await Promise.all([call('openTheme'),call('list'),call('referenceIcons',{theme:null}).catch(()=>null)]);
  if(!page.isConnected)return;
  const picker=themeReferencePicker({state,scope,theme,current:t,original,call});
  $('heading').textContent='编辑主题';$('count').textContent=t.name;
  const panel=el('section',undefined,'panel sun-settings'),name=el('input'),style=el('textarea'),table=el('div',undefined,'panel sun-table'),rows=new Map();
  name.value=t.name;name.maxLength=80;style.value=t.style;style.rows=3;style.maxLength=2000;
  const field=(label,input)=>{const node=el('label',label);node.append(input);return node};
  const section=el('section');
  panel.append(field('主题名称',name),section);page.prepend(panel);
  mountStudioStyles({state,scope,style,section,call,theme:t});
  if(t.legacy)notice.textContent='此主题未记录风格，已填入当前生成风格。保存主题后生效。';
  let pending=0;
  const act=(label,fn)=>button(label,async e=>{const b=e.currentTarget;b.disabled=true;pending++;try{await fn()}catch(err){notice.textContent=err.message}finally{pending--;b.disabled=false}});
  const actions=el('div',undefined,'sun-bar');
  async function saveEdits(copy){
   if(pending>1)throw Error('请等待当前图标操作完成');
   const initial=copy&&name.value===t.name?t.name.slice(0,76)+'（副本）':name.value;
   const choice=await chooseThemeSave({themes:state.themes,initial,current:t,copy});
   if(!choice||!page.isConnected)return;
   const {name:title,target}=choice;
   const destination=target&&target.id!==theme?await call('openTheme',{theme:target.id}):t;
   const selected=Object.fromEntries([...rows].map(([id,row])=>[id,row.image]));
   const fitted=await fitThemeSelection(call,scope,selected);
   await call(copy&&!target?'copyTheme':'editTheme',{theme:target?.id??theme,version:destination.version,name:title,style:style.value,setLayout:1,rows:Object.fromEntries([...rows].map(([id,row])=>[id,{...row,image:fitted[id]}]))});
   $('gallery').click();
  }
  actions.append(act('保存主题',()=>saveEdits(false)),act('保存为新主题',()=>saveEdits(true)),button('返回图库',()=>$('gallery').click()));page.append(actions,table);
  for(const [id,image] of Object.entries(t.icons)){
   const item=state.items.find(i=>String(i.id)===id),title=item?.title||id,detail=t.details?.[id]||{};
   const model={image,description:detail.description||'',file:detail.file||null};rows.set(id,model);
   const row=el('div',undefined,'sun-row'),identity=el('div',undefined,'sun-identity'),preview=el('img'),info=el('div'),description=el('input'),picks=el('div',undefined,'sun-picks'),ops=el('div',undefined,'sun-ops');
   row.dataset.id=id;
   description.placeholder='补充图标描述';description.maxLength=300;description.value=model.description;description.oninput=()=>model.description=description.value;description.setAttribute('aria-label',title+' 的补充描述');
   preview.src='/'+scope+'-asset/'+image;preview.alt='已选图标';info.append(el('strong',title),description);identity.append(preview,info);
   async function select(src){const staged=await call('stageIcon',{png:src});model.image=staged.image;preview.src='/'+scope+'-asset/'+model.image}
   function choice(src,label,png){
    const b=act('',async()=>{
     await select(await png(img));
     for(const p of picks.children)p.setAttribute('aria-pressed',String(p===b));
    });
    b.setAttribute('aria-label',title+' '+label);
    const img=el('img');img.alt='';img.loading='lazy';img.src=src;
    b.append(img);picks.append(b);
    return img;
   }
   function alternatives(){
    picks.replaceChildren();
    for(const [i,hash] of (t.variants?.[id]||[]).entries()){
     choice('/dock-asset/'+hash,'备选 '+(i+1),async img=>{
      await img.decode();
      const canvas=await iconCanvas(img.src);
      return canvas.toDataURL('image/png');
     });
    }
   }
   function paint(){
    if(!model.file)return alternatives();
    picks.replaceChildren();
    const src='/'+scope+'-draft/'+model.file;
    for(let i=0;i<3;i++){
     const img=choice(src,'候选 '+(i+1),async()=>(await sheetChoices(src))[i].toDataURL('image/png'));
     img.style.objectFit='cover';img.style.objectPosition=['left','center','right'][i];
     if(t.variants?.[id]?.length)img.onerror=()=>{if(picks.contains(img))alternatives()};
    }
   }
   const error=el('small');
   error.setAttribute('role','status');
   const generate=act('生成三张',async()=>{
    const input=reference.input();
    if(!confirmDockImages(1,!['off','palette'].includes(input.referenceMode)))return;
    error.textContent='';
    row.inert=true;
    try{
     const result=await call('themeGenerate',{version:t.version,id:Number(id),style:style.value,description:model.description,...input});
     model.file=result.file;paint();
    }catch(err){error.textContent=err.message}finally{row.inert=false}
   });
   const reference=picker(id,title,detail,model,generate);
   ops.append(reference.box,generate,act('从图库选择',()=>galleryGrid(dialog('选择图标'),async src=>{await select(src);$('sheet').close()})),button('移出主题',()=>{rows.delete(id);row.remove()}));
   ops.append(error);
   row.append(identity,picks,ops);table.append(row);paint();
  }
 }catch(e){notice.textContent=e.message}
}

// Share the controls across the board and the standalone studio. The existing
// handlers still own generation, image processing, storage and application.
function arrangeWorkspace({page,table,rows,checked,all,panel,bar,bulk,saveTheme,commandBar,note,scope}){
 const title=$('heading'),prompt=panel.querySelector('.prompt-head');
 if($('targets'))title.textContent='图标生成';
 const caption=prompt.querySelector('h2');
 const disclosure=button('生成设置',()=>setExpanded(form.hidden),'prompt-toggle');
 caption.replaceChildren(disclosure);
 // Keep Dock tools accessible alongside the collapsed library on phones.
 for(const [i,b] of [...prompt.querySelectorAll('.prompt-tools .mini-btn')].entries()){
  const label=el('span',b.textContent);
  b.title=label.textContent;b.setAttribute('aria-label',label.textContent);
  const mark=studioStyleIcon(i===0?'M9 15l6-6M10 7l2-2a5 5 0 0 1 7 7l-2 2M14 17l-2 2a5 5 0 0 1-7-7l2-2':'M4 11a8 8 0 1 1 2 7M4 5v6h6M12 8v5l3 2');
  b.replaceChildren(mark,label);
 }
 const form=panel.querySelector('.prompt-columns');
 const [base,style]=form.children;
 base.querySelector('.base-preview').classList.add('sunny-scroll-area');
 const editor=style.querySelector('textarea');
 editor.placeholder='描述图标的材质、配色和光影…';
 editor.rows=3;
 form.prepend(style);
 const manager=bar.closest('details');
 manager.classList.add('theme-manager');
 panel.append(manager);
 function setExpanded(expanded){
  disclosure.setAttribute('aria-expanded',String(expanded));form.hidden=!expanded;
 }
 form.id='promptOptions';disclosure.setAttribute('aria-controls',form.id);
 setExpanded(!!themePages.get(scope)?.styleDraft||!matchMedia('(max-width:580px)').matches);
 const tool=el('div',undefined,'batch-tools'),lookup=el('label',undefined,'search-field');
 const search=el('input');search.type='search';search.placeholder='搜索名称或别名';search.setAttribute('aria-label','按名称或别名搜索图标');
 const magnifier=document.createElementNS('http://www.w3.org/2000/svg','svg');
 magnifier.setAttribute('viewBox','0 0 24 24');magnifier.setAttribute('class','glyph');magnifier.setAttribute('aria-hidden','true');
 const path=document.createElementNS(magnifier.namespaceURI,'path');
 path.setAttribute('d','M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 1 1 15 0ZM16 16l5 5');magnifier.append(path);
 lookup.append(magnifier,search);
 const [label,generate,apply,stop,clear,save]=bulk.children;
 for(const task of [generate,apply]){
  task.addEventListener('click',event=>{
   const hidden=[...checked].filter(id=>rows.get(id)?.check.closest('.sun-row').hidden).length;
   if(hidden&&!confirm('已选 '+checked.size+' 个图标，其中 '+hidden+' 个在当前筛选之外。仍要'+task.textContent+'吗？'))event.stopImmediatePropagation();
  },true);
 }
 generate.classList.add('primary');stop.classList.add('stop');clear.classList.add('danger');
 const selection=el('span',undefined,'selection-count');selection.setAttribute('aria-live','polite');
 const reset=button('取消选择',()=>{checked.clear();for(const r of rows.values())r.check.checked=false;update()},'inline-link');
 const order=el('select');order.setAttribute('aria-label','图标排序');
 for(const [key,title] of [['default','默认顺序'],['name','名称 A–Z'],['reverse','名称 Z–A'],['checked','已勾选优先'],['unchecked','未勾选优先'],['status','按状态'],['picked','已选图优先']])order.add(new Option(title,key));
 const collator=new Intl.Collator('zh-CN',{numeric:true,sensitivity:'base'});
 function rank(r){
  if(order.value==='checked')return Number(!r.check.checked);
  if(order.value==='unchecked')return Number(r.check.checked);
  if(order.value==='picked')return Number(r.draft.choice==null);
  if(order.value==='status')return r.busy()?-1:r.draft.choice!=null?2:r.draft.file?1:0;
  return 0;
 }
 function sortRows(){
  const sorted=[...rows.values()].sort((a,b)=>rank(a)-rank(b)||(['name','reverse'].includes(order.value)?collator.compare(a.title.textContent,b.title.textContent)*(order.value==='reverse'?-1:1):0));
  sorted.forEach((r,i)=>r.check.closest('.sun-row').style.order=i);
 }
 order.onchange=sortRows;
 tool.append(lookup,order,label,selection,reset);
 const more=el('details',undefined,'extra-actions'),menu=el('div',undefined,'sun-bar');
 const finish=el('div',undefined,'theme-finish');
 saveTheme.classList.add('primary');
 finish.append(saveTheme);
 const themeTools=el('div',undefined,'theme-tools');themeTools.append(manager,finish);panel.append(themeTools);
 menu.append(save,clear);more.append(el('summary','更多操作'),menu);
 bulk.append(more);bulk.prepend(tool);
 commandBar.classList.add('panel');commandBar.append(note);
 const empty=el('p','','blank');table.append(empty);
 const noItems='暂时没有可用的 Windows 应用图标。';
 function update(){
  sortRows();
  const term=search.value.trim().toLowerCase();
  let selected=0,visible=0;
  for(const id of checked)if(!rows.has(id))checked.delete(id);
  for(const r of rows.values()){
   const row=r.check.closest('.sun-row');
   row.hidden=!!term&&![r.title.textContent,...(r.item.aliases||[])].some(name=>name.toLowerCase().includes(term));
   if(row.hidden)continue;
   visible++;
   if(r.check.checked)selected++;
  }
  all.checked=visible>0&&visible===selected;all.indeterminate=selected>0&&selected<visible;all.disabled=!visible;
  label.lastChild.textContent=term?' 全选结果':' 全选';
  const outside=checked.size-selected;
  selection.textContent='已选 '+checked.size+(outside?'（含筛选外 '+outside+' 项）':'');
  reset.hidden=!checked.size;
  empty.hidden=visible>0;empty.textContent=rows.size?'没有匹配的图标':noItems;
 }
 all.onchange=()=>{
  for(const [id,r] of rows){
   if(r.check.closest('.sun-row').hidden)continue;
   r.check.checked=all.checked;if(all.checked)checked.add(id);else checked.delete(id);
  }
  update();
 };
 search.oninput=update;
 table.addEventListener('promptchange',update);
 const changes=new MutationObserver(()=>{if(['status','picked'].includes(order.value))sortRows()});
 changes.observe(table,{childList:true,subtree:true});
 table.addEventListener('change',e=>{if(e.target.matches('.sun-identity > input[type=checkbox]'))update()});
 // A catalog refresh can add rows without navigating away from this page.
 new MutationObserver(update).observe(table,{childList:true});
 const closeMenu=()=>{more.open=false};
 more.onkeydown=e=>{if(e.key==='Escape'){closeMenu();more.firstChild.focus()}};
 menu.onclick=closeMenu;
 more.addEventListener('focusout',e=>{if(e.relatedTarget&&!more.contains(e.relatedTarget))closeMenu()});
 page.addEventListener('pointerdown',e=>{if(!more.contains(e.target))closeMenu()});
 update();
}

function studioStyleIcon(path){
 const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
 const shape=document.createElementNS(svg.namespaceURI,'path');
 shape.setAttribute('d',path);
 svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('class','glyph');svg.setAttribute('aria-hidden','true');
 svg.append(shape);return svg;
}

// The library is shared. Only the generator writes the current style.
function mountStudioStyles({state,scope,style,section,tools,call,theme}){
 const header=el('header'),icon=studioStyleIcon;
 const presets=new Map((state.presets||[]).map(p=>[p.name,p]));
 const sheet=$('sheet');
 const pageState=theme?null:themePages.get(scope);
 if(pageState?.styleDraft?.text.trim()===state.style.trim())delete pageState.styleDraft;
 const draft=pageState?.styleDraft;
 if(draft)style.value=draft.text;
 let saved=(theme?.style??state.style).trim(),undoValue=draft?.undo??null;
 let selected=draft?.selected||'',source=draft?.source||'',saving=false;
 const value=()=>style.value.trim();
 const studioLogo=document.querySelector('.wordmark img.emblem')?.getAttribute('src')||'/studio-icon.svg';
 const themeIcon=name=>state.themes.find(t=>t.name===name)?.styleIcon;
 const presetIcon=name=>presets.get(name)?.styleIcon||themeIcon(name);
 const currentIcon=()=>selected?presetIcon(selected):themeIcon(source||theme?.name);
 function mark(id){
  const image=el('img',undefined,'style-art');
  image.alt='';image.decoding='async';
  if(id)image.onerror=()=>{image.onerror=null;image.src=studioLogo};
  image.src=id?'/'+scope+'-asset/'+id:studioLogo;
  return image;
 }
 const library=button('',openLibrary,'style-switch');
 const titleText=el('strong'),totalText=el('small');
 library.append(titleText,totalText,icon('m9 5 7 7-7 7'));
 let preview,previewId;
 const shortcut=button('',openLibrary,'style-shortcut');
 for(const b of [library,shortcut])b.setAttribute('aria-haspopup','dialog');
 tools?.append(shortcut);
 const store=button('',openSave,'style-store');
 store.append(icon('M6 21V5a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v16l-6-4zM9 10h6M12 7v6'),el('span','存为预设'));
 store.setAttribute('aria-haspopup','dialog');
 header.append(el('h3','风格提示词'),store);
 section.classList.add('style-editor');
 style.setAttribute('aria-label','风格提示词');
 style.maxLength=2000;
 style.classList.add('sunny-scroll-area');
 const foot=el('div',undefined,'style-actions');
 const count=el('span',undefined,'style-count');
 const expand=button('',()=>{
  const large=style.classList.toggle('style-large');
  expand.setAttribute('aria-expanded',String(large));
  expand.title=large?'收起编辑区':'展开编辑区';
  expand.setAttribute('aria-label',expand.title);
  if(!large)style.scrollIntoView({block:'nearest'});
 },'style-expand');
 expand.append(icon('M9 4H4v5M15 4h5v5M20 15v5h-5M9 20H4v-5'));
 style.id='studioStylePrompt';
 style.placeholder='描述图标的材质、配色和光影…';
 expand.setAttribute('aria-controls',style.id);
 expand.setAttribute('aria-expanded','false');
 expand.title='展开编辑区';expand.setAttribute('aria-label',expand.title);
 const status=el('output',undefined,'style-message');
 status.setAttribute('role','status');
 const undo=button('撤销',()=>{
  if(undoValue===null)return;
  style.value=undoValue.text;selected=undoValue.selected;source=undoValue.source;undoValue=null;
  refresh('已恢复上一次编辑');style.focus({preventScroll:true});
 },'style-undo');
 const save=theme?el('span',undefined,'style-hint'):button('保存风格',async()=>{
  const text=value();
  if(!text||saving)return;
  saving=true;refresh();
  try{await call('style',{style:text});setSaved(text)}
  catch(e){refresh(e.message,true)}
  finally{saving=false;refresh(status.textContent,status.classList.contains('error'))}
 },'mini-btn primary');
 foot.append(expand,count,undo,save);
 section.append(header,library,style,foot,status);
 function setSaved(text){
  saved=text;
  if(pageState?.styleDraft?.text.trim()===text)delete pageState.styleDraft;
  if(text===value())undoValue=null;
  refresh(text===value()?'已保存当前风格':'');
 }
 function refresh(message='',error=false){
  const text=value();
  if(!selected||presets.get(selected)?.style!==text)
   selected=[...presets.values()].find(p=>p.style===text)?.name||'';
  const title=selected||source||(!theme&&text===state.defaultStyle?'默认参考词':'')||(theme&&text===saved&&!theme.legacy?'主题原风格':text?'自定义风格':'选择风格');
  const total=presets.size+' 款';
  // Theme images use no-store. Keep the same node while typing.
  const art=currentIcon();
  if(!preview||previewId!==art){
   preview?.remove();previewId=art;preview=mark(art);library.prepend(preview);
  }
  titleText.title=titleText.textContent=title;totalText.textContent='风格库 · '+total;
  library.setAttribute('aria-label','风格库，'+title+'，'+total);
  shortcut.replaceChildren(icon('m3 8 9-5 9 5-9 5zM3 12l9 5 9-5M3 16l9 5 9-5'),el('span','风格库'),el('small',String(presets.size)));
  shortcut.setAttribute('aria-label','风格库，'+total);
  count.textContent=style.value.length+' / 2000';
  store.disabled=!text||saving;
  if(theme){
   save.textContent='随主题保存';
  }else{
   save.disabled=!text||saving||text===saved;
   save.textContent=saving?'保存中…':text===saved?'已保存':'保存风格';
   if(section.isConnected){
    if(text===saved)delete pageState.styleDraft;
    else pageState.styleDraft={text:style.value,undo:undoValue,source,selected};
   }
  }
  if(!theme)style.dispatchEvent(new Event('promptchange'));
  undo.hidden=!undoValue||undoValue.text===style.value;
  status.classList.toggle('error',error);status.textContent=message;
 }
 function openLibrary(){
  const content=dialog('风格库');
  const wrap=el('div',undefined,'style-library');
  const finder=el('div',undefined,'style-search');
  const search=el('input');search.type='search';search.setAttribute('aria-label','搜索风格');
  finder.append(icon('M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 0 1 15 0ZM16 16l5 5'),search);
  const list=el('div',undefined,'style-options sunny-scroll-area');
  const tabs=el('div',undefined,'switcher style-tabs');
  tabs.setAttribute('role','group');tabs.setAttribute('aria-label','风格来源');
  let fromThemes=false,requestId=0;
  const savedTab=button('我的预设',()=>switchTab(false),'style-tab');
  const themeTab=button('从主题取用',()=>switchTab(true),'style-tab');
  tabs.append(savedTab,themeTab);
  const feedback=el('output',undefined,'style-feedback');feedback.setAttribute('role','status');
  const platform='SunnyDock';
  function switchTab(useThemes){
   fromThemes=useThemes;search.value='';
   savedTab.setAttribute('aria-pressed',String(!useThemes));
   themeTab.setAttribute('aria-pressed',String(useThemes));
   search.placeholder=useThemes?'搜索'+platform+'主题名称':'搜索名称或提示词';
   show();
  }
  function applyText(text,key,origin){
   if(text!==style.value){
    undoValue={text:style.value,selected,source};
    style.value=text;
   }
   selected=key;source=origin;style.scrollTop=0;
   const toggle=section.closest('.sun-settings').querySelector('.prompt-toggle');
   if(toggle?.getAttribute('aria-expanded')==='false')toggle.click();
   sheet.close();refresh();library.focus({preventScroll:true});
   library.scrollIntoView({block:'nearest'});
  }
  function show(){
   requestId++;feedback.textContent='';
   const q=search.value.trim().toLowerCase();
   list.replaceChildren();
   const entries=fromThemes?state.themes:[...presets.values()];
   const rows=entries.filter(r=>r.name.toLowerCase().includes(q)||(!fromThemes&&r.style.toLowerCase().includes(q)));
   if(!fromThemes)rows.sort((a,b)=>Number(b.name===selected)-Number(a.name===selected)||a.name.localeCompare(b.name,'zh-CN'));
   for(const {id,name,style:text,styleIcon} of rows){
    const active=!fromThemes&&name===selected;
    const pick=button('',async()=>{
     if(!fromThemes){applyText(text,name,'');return}
     // Fetch only the selected theme. Never replace images or the current theme's version.
     const token=++requestId;
     feedback.textContent='正在读取风格…';pick.disabled=true;
     try{
      const data=await call('openTheme',{theme:id});
      if(token!==requestId||!sheet.open||!wrap.isConnected||!section.isConnected)return;
      if(data.legacy||!data.style?.trim())
       throw Error('该主题没有单独保存风格提示词。');
      applyText(data.style,'',data.name);
     }catch(e){if(token===requestId)feedback.textContent=e.message}
     finally{pick.disabled=false}
    },'style-option');
    if(!fromThemes)pick.setAttribute('aria-pressed',String(active));
    pick.title=name;pick.setAttribute('aria-label',name);
    const copy=el('span',undefined,'style-option-text');
    copy.append(el('strong',name),el('small',fromThemes?platform:text.length+' 字'));
    pick.append(mark(fromThemes?styleIcon:presetIcon(name)),copy);
    if(active)pick.append(icon('m5 12 4 4L19 6'));
    if(fromThemes){
     pick.append(icon('m9 5 7 7-7 7'));list.append(pick);
     continue;
    }
    const row=el('div',undefined,'style-preset');
    const remove=button('',async()=>{
     if(!confirm('删除预设「'+name+'」？'))return;
     remove.disabled=true;feedback.textContent='';
     try{
      await call('deletePreset',{name,style:text});
      // The editor and saved themes keep their own copies of the prompt.
      if(presets.get(name)?.style!==text)return;
      presets.delete(name);
      refresh();
      if(!wrap.isConnected||!sheet.open||fromThemes)return;
      if(!row.isConnected){show();return}
      const next=row.nextElementSibling||row.previousElementSibling;
      row.remove();
      if(!next)show();
      (next?.querySelector('button')||search).focus();
     }catch(e){
      remove.disabled=false;
      if(row.isConnected){feedback.textContent=e.message;remove.focus()}
     }
    },'theme-tool style-delete');
    remove.title='删除预设';remove.setAttribute('aria-label','删除预设 '+name);
    remove.append($('trashMark').content.cloneNode(true));
    row.append(pick,remove);list.append(row);
   }
   if(!rows.length)list.append(el('p',q?'没有匹配项，换个关键词试试。':fromThemes?'当前平台还没有保存的主题。':'暂无预设，编辑提示词后可存为预设。','muted'));
   list.scrollTop=0;
  }
  search.oninput=show;
  search.onkeydown=e=>{
   if(e.key==='ArrowDown'&&!e.isComposing){e.preventDefault();list.querySelector('button')?.focus()}
  };
  wrap.append(tabs,finder,feedback,list);content.append(wrap);
  switchTab(!presets.size&&state.themes.length>0);
  if(matchMedia('(pointer:fine)').matches)search.focus();
 }
 function openSave(){
  const text=value();
  if(!text)return;
  const content=dialog('存为预设');
  const form=el('form',undefined,'style-save-form');
  const name=el('input');name.type='text';name.value=selected||source||theme?.name||'';name.maxLength=80;name.required=true;
  name.placeholder='给这套风格起个名字';name.autocomplete='off';
  const message=el('output');message.setAttribute('role','status');
  const cancel=button('取消',()=>sheet.close());
  const confirm=el('button','保存预设','mini-btn primary');confirm.type='submit';
  const actions=el('div',undefined,'style-save-actions');actions.append(cancel,confirm);
  const label=el('label','预设名称');label.append(name);
  form.append(label);
  form.append(message,actions);content.append(form);
  let approvedName='';
  name.oninput=()=>{approvedName='';message.textContent='';confirm.textContent='保存预设'};
  form.onsubmit=async e=>{
   e.preventDefault();
   if(confirm.disabled)return;
   const key=name.value.trim();
   if(!key){message.textContent='请输入预设名称';name.focus();return}
   if(presets.has(key)&&presets.get(key).style!==text&&approvedName!==key){
    approvedName=key;message.textContent='同名预设已存在。可修改名称或确认覆盖。';
    confirm.textContent='确认覆盖';return;
   }
   name.disabled=confirm.disabled=cancel.disabled=true;
   confirm.textContent='保存中…';
   try{
    if(presets.get(key)?.style!==text)await call('savePreset',{name:key,style:text});
    presets.set(key,{name:key,style:text,styleIcon:currentIcon()});selected=key;source='';
    if(form.isConnected&&sheet.open)sheet.close();
    refresh('已存入风格库');
   }catch(e){message.textContent=e.message}
   finally{
    name.disabled=confirm.disabled=cancel.disabled=false;
    confirm.textContent=approvedName===key?'确认覆盖':'保存预设';
   }
  };
  name.focus();name.select();
 }
 style.addEventListener('input',()=>{undoValue=null;source='';refresh()});
 refresh();
 return setSaved;
}
