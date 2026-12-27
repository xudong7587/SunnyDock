'use strict';
// The whole-theme, individual and matching tools share this local notice.
// A cancellation never acknowledges it or starts a job.
let dockCostAccepted=false;
function acceptDockCost(notice){
  const key='sunnydock.image-cost-acknowledged.v1';
  if(dockCostAccepted)return true;
  try{if(localStorage.getItem(key)==='1')return dockCostAccepted=true}catch{}
  if(!confirm(notice+'\n\n本次和之后的生成均由已配置的 API 账户付费。使用图片参考时，会发送所选参考图。确认后，本机不再重复提示。\n\n继续生成吗？'))return false;
  dockCostAccepted=true;
  try{localStorage.setItem(key,'1')}catch{}
  return true;
}
// Same-origin requests are resolved entirely by the SunnyDock process.
async function dockNative(route,data={}) {
  const response=await fetch('/native/'+route,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data)});
  const result=await response.json();
  if(!response.ok)throw Error(result.error||'本机工作室没有响应，请重新打开。');
  return result;
}
const dockBase='为 Windows 的 SunnyDock 绘制精细图标，按 40 像素显示校准轮廓。在小尺寸下保持识别度，统一光源、连续圆角和光学重心。在横向 3:1 画布上等分三个正方形，每格一个独立完整的图标。主体居中，保持自然比例，每格四周至少留出边长的 1/15 作为安全边距。配件、阴影和辉光全部收在本格内，三格视觉大小一致，分界线处留白，无文字编号或分隔线。背景完全透明。';
const dockDefault='生成三个独立的应用图标，背景完全透明。';
// Themes created before layout prompts were persisted use the original
// framing rules, independently of any later edits in the whole-set editor.
const themeLayout=t=>t.basePrompt?.trim()||dockBase;
let dockBoot, dockSnap, dockCfg, dockRevision=1, dockWrites=Promise.resolve();
function dockSheet(file){return dockCfg?.sheetMap?.[String(file).split('/').pop()]||null}
function completeSheet(options){
  return Array.isArray(options)&&options.length===3&&options.every(id=>typeof id==='string'&&id.length);
}
const dockUrl=image=>'/dock-asset/'+image;
const dockItem=id=>dockSnap.items.find(a=>a.id===Number(id));
function dockTheme(id){
  const t=dockSnap.themes.find(a=>a.id===Number(id));
  if(!t) throw Error('找不到这套主题，请重新打开工作室。');
  return t;
}
async function dockInit(){
  const [snap,presets]=await Promise.all([dockNative('snapshot'),fetch('/presets.json').then(r=>r.json())]);
  dockSnap=snap;
  const cfg=dockCfg={style:snap.draft.style||snap.themes[0]?.style||dockDefault,base:dockBase,
    references:{all:true,rows:{},mode:'shape',modes:{}},descriptions:{},presets,journal:[],sheetMap:{},modes:{},supplements:{},...snap.state};
  const seen=new Set();
  for(const t of [snap.draft,...snap.themes]){
    const prompt=t.style?.trim();
    for(const [id,detail] of Object.entries(t.details)){
      if(detail.file)cfg.sheetMap[detail.file]=detail.options;
      if(!prompt||snap.state?.journal || seen.has(id+'|'+prompt))continue;
      seen.add(id+'|'+prompt);
      if(detail.description) cfg.descriptions[id]??=detail.description;
      if(!detail.file&&!t.icons[id])continue;
      const item=dockItem(id);
      if(item)cfg.journal.push({item:item.id,file:detail.file||null,description:detail.description||'',prompt,
        picked:t.icons[id],style:JSON.stringify([[themeLayout(t),prompt].join('\n\n'),item.image,'shape'])});
    }
  }
}
function dockPersist(){
  const next=structuredClone(dockCfg);
  return dockWrites=dockWrites.catch(()=>{}).then(()=>dockNative('state',next));
}
function isTrayItem(item){return item?.kind==='tray'||item?.kind==='hidden'}
function trayMatch(theme,id){
  if(!theme||!isTrayItem(dockItem(id))||theme.icons?.[id]||theme.items?.includes(Number(id)))return null;
  const match=theme.trayMatches?.[id];
  return match?.asset?match:null;
}
function dockList(){
  const c=dockCfg;
  const current=new Set(dockSnap.items.map(a=>a.id));
  const journal=c.journal.filter(d=>current.has(Number(d.item)));
  // Project() resolves portable keys and aliases onto current inventory IDs.
  // An original image, a generated draft and a saved design are distinct.
  const themes=dockSnap.themes.map(({id,name,style,derivedStyle,basePrompt,icons,version,trayMatches})=>{
    const items=Object.keys(icons).map(Number).filter(key=>current.has(key)&&icons[key]);
    const preview=items.slice(0,3).map(key=>icons[key]);
    return {id,name,style,derivedStyle,basePrompt:themeLayout({basePrompt}),version,items,count:items.length,styleIcon:preview[0],preview,trayMatches};
  });
  return structuredClone({items:dockSnap.items,themes,style:c.style,defaultStyle:dockDefault,base:c.base,presets:c.presets,
    references:c.references,descriptions:c.descriptions,workers:dockSnap.workers,generationId:dockSnap.generation,
    drafts:journal.filter(d=>d.prompt===c.style.trim()),previousDrafts:journal.filter(d=>d.prompt!==c.style.trim())});
}
function dockBook(id){
  const t=structuredClone(dockTheme(id));
  for(const [key,d] of Object.entries(t.details))Object.assign(d,dockCfg.modes[t.id]?.[key]);
  return t;
}
async function dockSave(op,d){
  const name=d.name.trim();
  const match=dockSnap.themes.find(t=>t.name===name);
  const src=op==='save'?match:dockBook(d.theme);
  if(match&&(op==='copyTheme'||match.id!==src?.id||op==='save'&&!d.confirmOverwrite))throw Error('已有同名主题，请换一个名称。');
  if(src&&d.version&&src.version!==d.version)throw Error('主题已更新，请重新打开。');
  const modes={},rows={};
  const entries=d.rows||Object.fromEntries(Object.entries(d.selected).map(([id,image])=>[id,{image,description:d.descriptions?.[id]}]));
  for(const [id,row] of Object.entries(entries)){
    const last=src?.details[id], image=row.image;
    const file=Object.hasOwn(row,'file')?row.file:(src?.icons[id]===image?last?.file:null)||
      Object.keys(dockCfg.sheetMap).find(f=>dockSheet(f)?.includes(image));
    rows[id]={image,description:row.description??last?.description??'',file};
    const mode=row.referenceMode??dockCfg.modes[src?.id]?.[id]?.referenceMode;
    if(mode)modes[id]={referenceMode:mode,referenceTheme:row.referenceMode?row.referenceTheme:dockCfg.modes[src.id][id].referenceTheme};
  }
  const original=op==='copyTheme'?null:src?.id;
  if(original)checkSupplementIdle(original);
  const basePrompt=d.basePrompt||(op==='save'?dockCfg.base:themeLayout(src));
  const t=await dockNative('save',{name,original,style:d.style,basePrompt,rows});
  dockSnap.themes=[t,...dockSnap.themes.filter(v=>v.id!==original&&v.id!==t.id)];
  if(original)delete dockCfg.modes[original];
  if(original && original!==t.id && dockCfg.supplements[original]){
    dockCfg.supplements[t.id]=dockCfg.supplements[original];
    delete dockCfg.supplements[original];
  }
  pruneSupplements(t);
  dockCfg.modes[t.id]=modes;
  dockRevision++;
  await dockPersist();
  return {...structuredClone(t),updated:Boolean(original)};
}
// A supplement belongs to a particular saved theme. Even themes with the
// same prompt have separate candidates and never use the whole-set journal.
const supplementPending=new Set(), supplementSaving=new Set();
function checkSupplementIdle(id){
  if(supplementSaving.has(id)||[...supplementPending].some(key=>key.startsWith(id+':')))
    throw Error('请等这套主题的补图任务完成再修改。');
}
async function bindSupplementStyle(d){
  const src=dockTheme(d.theme),style=d.style?.trim();
  if(!style||style.length>2000)throw Error('请提供 1–2000 字的风格提示词。');
  if(!d.version||src.version!==d.version)throw Error('主题已更新，请重新打开补图清单。');
  checkSupplementIdle(src.id);
  supplementSaving.add(src.id);
  try{
    // Let the native store change only Style. Rebuilding rows from the
    // projection would drop unmapped apps and collapse portable keys.
    const updated=await dockNative('bindStyle',{theme:src.id,version:src.version,style});
    dockSnap.themes=dockSnap.themes.map(t=>t.id===src.id?updated:t);
    dockRevision++;
    return structuredClone(updated);
  }finally{supplementSaving.delete(src.id)}
}
function supplementTarget(d,allowEmpty=false){
  const theme=dockTheme(d.theme);
  if((!allowEmpty&&!theme.style?.trim())||(theme.style||'').trim()!==(d.style||'').trim())
    throw Error('主题风格已变更，请重新打开补图清单。');
  return theme;
}
function pruneSupplements(theme){
  const cache=dockCfg.supplements[theme.id];
  if(!cache)return;
  for(const id of Object.keys(theme.icons))if(theme.icons[id])delete cache.rows[id];
  if(!Object.keys(cache.rows).length)delete dockCfg.supplements[theme.id];
}
function supplementList(theme){
  const cache=dockCfg.supplements[theme.id],result={};
  if(!cache)return result;
  for(const {id} of dockSnap.items){
    const entry=cache.rows[id],options=entry && dockSheet(entry.file);
    if(!theme.icons[id] && completeSheet(options))
      result[id]={...entry,stale:(entry.style??cache.style)!==theme.style?.trim()||themeLayout(entry)!==themeLayout(theme)};
  }
  return result;
}
// Reuse the original local PNG. Only this theme's saved designs, their
// alternatives and its own supplement sheets may be shared between rows.
function themeAssets(theme,extra=[]){
  const entries=new Map();
  function add(asset,name,aliases=[],saved=false){
    if(!asset)return;
    const entry=entries.get(asset)||{asset,name:name||'图标',aliases:[],saved};
    for(const term of [name,...aliases])if(term&&term!==entry.name&&!entry.aliases.includes(term))entry.aliases.push(term);
    entries.set(asset,entry);
  }
  function options(images,name,aliases){
    images?.forEach((image,i)=>add(image,(name||'图标')+' · '+(i+1),[name,...(aliases||[])]));
  }
  if(theme){
    const byId=new Map(dockSnap.items.map(item=>[String(item.id),item]));
    for(const [id,asset] of Object.entries(theme.icons)){
      const item=byId.get(id);
      add(asset,item?.title,item?.aliases,true);
    }
    for(const row of theme.artwork||[])add(row.asset,row.name,[],true);
    for(const [id,detail] of Object.entries(theme.details||{})){
      const item=byId.get(id);
      options(detail.options,item?.title,item?.aliases);
    }
    for(const row of theme.artwork||[])options(row.options,row.name);
    for(const [id,draft] of Object.entries(supplementList(theme))){
      const item=byId.get(id);
      options(dockSheet(draft.file),item?.title,item?.aliases);
    }
  }
  for(const row of extra)add(row.asset,row.name,row.aliases);
  return entries;
}
async function supplementGenerate(d){
  const theme=supplementTarget(d),item=dockItem(d.id);
  if(!item)throw Error('当前项目不在可生成的图标列表中，请重新选择。');
  if(theme.icons[item.id])throw Error('这套主题已有该图标。');
  if(d.asset && ![item.image,item.master].includes(d.asset))throw Error('本机参考图已变更，请重新选择。');
  const mode=d.asset ? d.mode : 'off';
  if(!validReferenceMode(mode))throw Error('参考方式无效。');
  const key=theme.id+':'+item.id;
  if(supplementPending.has(key)||supplementSaving.has(theme.id))throw Error('此项正在处理，请稍候。');
  supplementPending.add(key);
  try{
    const style=theme.style.trim(), description=(d.description||'').trim().slice(0,300);
    const basePrompt=themeLayout(theme);
    const result=await dockMake({id:item.id,title:item.title,style,basePrompt,description,mode,asset:d.asset,generation:d.generation});
    if(supplementTarget(d).icons[item.id])throw Error('这套主题已有该图标。');
    const cache=(dockCfg.supplements[theme.id]??={style,rows:{}});
    // Older caches stored one prompt for every row. Keep each old prompt
    // when the first successful refresh changes the shared default.
    if(cache.style!==style){
      for(const row of Object.values(cache.rows))row.style??=cache.style;
      cache.style=style;
    }
    cache.rows[item.id]={file:result.file,description,signature:d.signature||'',mode,basePrompt};
    await dockPersist();
    return result;
  }finally{supplementPending.delete(key)}
}
async function supplementSave(d){
  const src=supplementTarget(d,true);
  if(supplementSaving.has(src.id))throw Error('正在保存补图，请稍候。');
  if(!Array.isArray(d.choices)||!d.choices.length)throw Error('请先选择候选图标。');
  const drafts=supplementList(src),rows={};
  let available;
  for(const {id,file,index,library,description} of d.choices){
    if(!Number.isSafeInteger(id)||!dockItem(id))throw Error('本机应用清单已变化，请重新打开。');
    if(src.icons[id])continue;
    if(supplementPending.has(src.id+':'+id))throw Error('候选正在生成，请稍候。');
    const draft=drafts[id];
    let image;
    if(library!=null){
      available??=themeAssets(src);
      if(!available.has(library))throw Error('这张图片已不在本主题图库中，请重新选择。');
      image=library;
    }else{
      if(!draft||draft.file!==file||![0,1,2].includes(index))throw Error('候选与补图清单不匹配，请重新选择。');
      image=dockSheet(file)[index];
    }
    if(rows[id]&&rows[id].image!==image)throw Error('每个图标只能选择一枚候选。');
    rows[id]={image,file:draft?.file||null,description:(description??draft?.description??'').trim().slice(0,300)};
  }
  const ids=Object.keys(rows).map(Number);
  const covered=t=>dockSnap.items.filter(item=>t.icons[item.id]).map(item=>item.id);
  if(!ids.length)return {added:[],covered:covered(src),version:src.version};
  supplementSaving.add(src.id);
  try{
    // Only send additions. The native store is authoritative for existing
    // designs, including portable keys and apps not installed on this PC.
    const t=await dockNative('save',{appendOnly:true,original:src.id,version:src.version,name:src.name,style:src.style,rows});
    dockSnap.themes=dockSnap.themes.map(theme=>theme.id===src.id?t:theme);
    dockRevision++;
    const added=ids.filter(id=>t.icons[id]===rows[id].image);
    const modes=(dockCfg.modes[src.id]??={});
    for(const id of added)if(drafts[id]?.mode)modes[id]={referenceMode:drafts[id].mode,referenceTheme:null};
    pruneSupplements(t);
    await dockPersist();
    return {added,covered:covered(t),version:t.version};
  }finally{supplementSaving.delete(src.id)}
}
function logoMode(style) {
  if (/(?:不使用|不用|不要|禁止|避免|不加|去掉|不出现|无)\s*(?:任何|完整的|品牌|品牌的|应用)?\s*(?:logo|商标|标志|标识)|no logos?\b/i.test(style)) return 'off';
  if (/品牌色.{0,12}(?:只|仅|点缀)|[5５]\s*[%％]\s*以内|仅取色/.test(style)) return 'palette';
  if (/(?:保留|还原|保持|中央|中心|主体为).{0,12}(?:logo|标志|标识|品牌轮廓)|central.{0,12}logo/i.test(style)) return 'shape';
  if (/物件|机身|拟物|小标签|铭牌|实物|实体物品|skeuomorph/i.test(style)) return 'accent';
  return 'motif';
}

function palette(bytes) {
  const data=bytes;
  const colors = new Map();
  for (let i=0; i<data.length; i+=4) {
    if (data[i+3]<160) continue;
    const r=data[i],g=data[i+1],b=data[i+2];
    if (Math.max(r,g,b)-Math.min(r,g,b)<30) continue;
    const bin=(r>>5)*64+(g>>5)*8+(b>>5);
    const color=colors.get(bin)||[0,0,0,0];
    color[0]++;color[1]+=r;color[2]+=g;color[3]+=b;
    colors.set(bin,color);
  }
  const result=[];
  for (const [n,r,g,b] of [...colors.values()].sort((a,b)=>b[0]-a[0])) {
    const rgb=[r,g,b].map(v=>Math.round(v/n));
    if (result.some(c=>Math.hypot(...c.map((v,i)=>v-rgb[i]))<80)) continue;
    result.push(rgb);
    if (result.length===3) break;
  }
  return result.map(rgb=>'#'+rgb.map(n=>n.toString(16).padStart(2,'0')).join('')).join('、') || '中性灰阶';
}

const treatments = {
  shape:'保留品牌标志最有辨识度的轮廓、缺口、比例和负空间。每格都以参考图中的同一个标志作为唯一主图形，居中放大。只改变表面工艺、浮雕深浅和底面衔接。三格轮廓保持一致，任何一格都不可改画成功能物件、其他商标或通用符号。',
  motif:'只提取标志的一处局部形状，把它放大为唯一的主体。三格围绕这段几何关系做连续的凸面、凹面或切面变化。除主体外四周留空。省去完整商标和附加小图案。',
  accent:'每格选择一件能直接表达功能的实物。以材质、外轮廓和开合结构表达用途。原标志最多借用一处曲线或一段配色，直接构成物件边缘，无法自然融合就省略。禁止把整个 Logo 贴在物件上。物件表面留白。',
  palette:'只从指定颜色中取色，色彩占画面约 5%，用于一处材质或边缘。每格只画一件实物，不画任何品牌轮廓、图案或印记。',
  off:'不用 Logo。按主题的造型、材质和配色要求，用一个简洁主体表达应用的核心功能。'
};
const validReferenceMode = mode => typeof mode==='string' && Object.hasOwn(treatments,mode);

function referenceDirection(mode, colors, style) {
  const treatment = mode==='shape' && style.includes('小徽记')
    ? '保留品牌标志最有辨识度的轮廓、缺口和负空间。每格一件实物。仅在实物本身有自然标记位置时，可用一次原标志替换原本的通用符号，宽约主体的六分之一。根据材质选择金属压印、原色珐琅镶嵌或浅浮雕。没有合适位置就留白。严禁改画成相似的其他标志。'
    : treatments[mode];
  return '标志的使用方式以本段为准。沿用主题的材质、视角、光线与外形。'+
    treatment+(mode==='palette'?' 可选点缀色为 '+colors+'。':'')+
    '每格只保留一个视觉主体。功能描述只帮助理解用途，不要把各项功能逐个画出来。除主图形本身的必要结构外，不叠加角标、悬浮按钮、箭头、链接符号、分享节点、播放键或缩小的应用图标。三款的变化来自主体本身，禁止靠增添小图案区分。';
}

// The editor chooses a saved image rather than uploading a logo. Palette
// mode uses the same local sampler as matching and never sends image bytes.

// Keep the selected billing account stable until the entire queue drains,
// including gaps between two requests and time spent decoding references.
let dockJobs=0;
function configureImages(){
  if(dockJobs){alert('仍有图标正在生成，请在任务完成或停止后切换 API Key。');return}
  window.chrome.webview.postMessage('configure');
}
async function dockMake(input){
  dockJobs++;
  try{return await makeWithSelection(input)}
  finally{dockJobs--}
}
async function makeWithSelection(input){
  const {style,title,description,asset,generation}=input;
  const mode=asset&&validReferenceMode(input.mode)?input.mode:'off';
  let colors='';
  if(mode==='palette'){
    const img=new Image();img.src=dockUrl(asset);await img.decode();
    const canvas=document.createElement('canvas');
    canvas.width=canvas.height=128;
    const ctx=canvas.getContext('2d');
    ctx.drawImage(img,0,0,128,128);
    colors=palette(ctx.getImageData(0,0,128,128).data);
  }
  const result=await dockNative('make',{id:input.id,title,style,description,mode,generation:generation||dockSnap.generation,
    asset:mode==='off'||mode==='palette'?'':asset,base:input.basePrompt||dockCfg.base,direction:referenceDirection(mode,colors,style)});
  if(!result.file||!completeSheet(result.options))throw Error('没有收到三枚完整候选。');
  dockCfg.sheetMap[result.file]=result.options;
  return result;
}
function dockFolders(){
  const metadata=Object.fromEntries(dockSnap.items.map(item=>[item.id,{aliases:item.aliases,tags:[item.kind],description:dockCfg.descriptions[item.id]}]));
  const themes=dockSnap.themes.map(t=>({id:t.id,name:t.name,style:t.style,entries:Object.entries(t.icons).map(([key,hash])=>
    ({item:Number(key),name:dockItem(key)?.title||key,src:dockUrl(hash)}))}));
  return {themes,metadata,revision:String(dockRevision)};
}
async function dockCall(op,d={}){
  await (dockBoot??=dockInit().catch(e=>{dockBoot=null;throw e}));
  const cfg=dockCfg, snap=dockSnap;
  switch(op){
    case 'list':return dockList();
    case 'bindSupplementStyle':return bindSupplementStyle(d);
    case 'supplementList':return supplementList(dockTheme(d.theme));
    case 'supplementGenerate':return supplementGenerate(d);
    case 'supplementSave':return supplementSave(d);
    case 'referenceIcons':{
      if(d.theme){
        const t=dockTheme(d.theme);
        return {name:t.name,theme:t.id,icons:{...t.icons}};
      }
      return {name:'Windows 原图',theme:null,icons:Object.fromEntries(snap.items.map(a=>[a.id,a.image]))};
    }
    case 'reference':{
      const ref=cfg.references;
      const on=d.enabled??d.mode!=='off';
      if(d.all){
        ref.all=on;ref.rows={};ref.modes={};
        if(d.mode&&d.mode!=='off')ref.mode=d.mode;
      }else{
        ref.rows[d.id]=on;
        if(d.mode&&d.mode!=='off')ref.modes[d.id]=d.mode;
      }
      await dockPersist();
      return structuredClone(ref);
    }
    case 'basePrompt':
      cfg.base=d.reset?dockBase:d.value.trim()||dockBase;
      await dockPersist();return {base:cfg.base};
    case 'style':if(cfg.style===d.style)return {};cfg.style=d.style;break;
    case 'savePreset':{
      const p=cfg.presets.find(v=>v.name===d.name);
      if(p)p.style=d.style;else cfg.presets.unshift({name:d.name,style:d.style});
      break;
    }
    case 'deletePreset':cfg.presets=cfg.presets.filter(p=>p.name!==d.name);break;
    case 'description':cfg.descriptions[d.id]=d.value;break;
    case 'saveDescriptions':Object.assign(cfg.descriptions,d.values);break;
    case 'generationState':return {generationId:snap.generation};
    case 'stop':{
      const result=await dockNative('stop');snap.generation=result.generationId;return result;
    }
    case 'make':case 'themeGenerate':case 'generate':{
      const target=dockItem(d.id);
      if(!target)throw Error('当前项目不在可生成的图标列表中，请重新选择。');
      const theme=d.theme?dockTheme(d.theme):null;
      const style=(d.style??(theme?theme.style:cfg.style)??'').trim(),asset=d.asset??d.referenceImage,mode=d.referenceMode??d.mode??'shape';
      if(theme&&!style)throw Error('请先填写这套主题的提示词。');
      const basePrompt=theme?themeLayout(theme):cfg.base;
      const result=await dockMake({id:target.id,style,asset,mode,basePrompt,title:d.title||target.title,description:d.description||'',generation:d.generationId});
      if(op==='generate'){
        result.ids=(d.ids||[d.id]).filter(id=>dockItem(id));
        const signature=JSON.stringify([[basePrompt,style].join('\n\n'),asset||'',mode]);
        cfg.journal=cfg.journal.filter(r=>r.prompt!==style||!result.ids.includes(r.item));
        for(const item of result.ids)cfg.journal.push({item,file:result.file,description:d.description||'',style:signature,prompt:style});
      }
      await dockPersist();
      return result;
    }
    case 'clear':cfg.journal=cfg.journal.filter(r=>r.prompt!==d.prompt||(!d.all&&r.item!==d.id));break;
    case 'stageIcon':return dockNative('stage',{png:d.png});
    case 'themeSources':return {convert:[]};
    case 'apply':{
      const image=d.masterId||(await dockNative('stage',{png:d.master||d.png})).image;
      await dockNative('apply',{id:d.id,image});
      const item=dockItem(d.id);item.applied=item.master=image;
      return {image};
    }
    case 'applyProgress':return {};
    case 'applyTheme':{
      const t=dockTheme(d.theme);
      const result=await dockNative('applyTheme',{theme:t.id});
      if(!result.count)throw Error('这套主题还没有可匹配的本机应用。');
      for(const a of snap.items)if(t.icons[a.id])a.applied=a.master=t.icons[a.id];
      return {applied:{...t.icons}};
    }
    case 'folders':return dockFolders();
    case 'themeChanges':return {revision:String(dockRevision),changed:d.revision!==String(dockRevision)};
    case 'openTheme':return dockBook(d.theme);
    case 'editTheme':case 'save':case 'copyTheme':return dockSave(op,d);
    case 'deleteTheme':{
      const t=dockTheme(d.theme);
      checkSupplementIdle(t.id);
      if(d.version&&d.version!==t.version)throw Error('主题已更新，请重新打开。');
      await dockNative('archive',{theme:t.id});
      snap.themes=snap.themes.filter(v=>v!==t);
      delete cfg.modes[t.id];delete cfg.supplements[t.id];dockRevision++;break;
    }
    default:throw Error('本机工作室不支持此操作。');
  }
  await dockPersist();return {};
}
window.chrome?.webview?.addEventListener('message',async e=>{
  const key=e.data?.focus;
  if(!key||key==='win'||key==='start')return;
  try{
    await (dockBoot??=dockInit());
    if(key.startsWith('installed-theme:')){
      const t=await dockNative('installedTheme',{id:key.slice('installed-theme:'.length)});
      dockSnap.themes=[t,...dockSnap.themes.filter(v=>v.id!==t.id)];
      for(const a of dockSnap.items)if(t.icons[a.id])a.applied=a.master=t.icons[a.id];
      dockRevision++;
      if(stopGallery)await themes();
      return;
    }
    const {id}=await dockNative('focus',{key});
    if(!id)return;
    if(!document.querySelector('.sun-page')){generationMode='whole';await generate()}
    for(let i=0;i<40;i++){
      const row=document.querySelector('.sun-row[data-id="'+id+'"]');
      if(row){
        row.scrollIntoView({block:'center'});
        row.animate([{backgroundColor:'rgba(0,122,255,.16)'},{backgroundColor:'transparent'}],{duration:1300});
        break;
      }
      await new Promise(resolve=>setTimeout(resolve,80));
    }
  }catch(e){fail(e)}
});

