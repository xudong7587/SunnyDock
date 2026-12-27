'use strict';

// Only an active job keeps its DOM. Reopening an idle sheet always reads
// current coverage, and a running job is reattached instead of dispatched twice.
let supplementActive, supplementTheme;
const supplementSelections=new Map();
async function openSupplementPage(prefill={}){
  const host=page('图标生成','sunpanel');
  if(supplementActive){
    host.append(supplementActive);
    return;
  }
  const state=await dockCall('list');
  if(!host.isConnected)return;
  const target=state.themes.find(t=>t.id===(prefill.theme||supplementTheme))||
    state.themes.find(t=>t.name==='马克吐温')||state.themes[0];
  if(!target){
    host.append(el('p','先保存一套主题，就能在这里批量补充图标。','panel blank'),
      button('生成整套主题',()=>$('wholeMode').click()));
    return;
  }
  const drafts=await dockCall('supplementList',{theme:target.id});
  if(!host.isConnected)return;
  supplementTheme=target.id;
  const workspace=buildSupplement(state,target,drafts,prefill);
  host.append(workspace);
  if(prefill.focus)workspace.querySelector('[data-id="'+prefill.focus+'"]')?.scrollIntoView({block:'center'});
}
function buildSupplement(state,theme,drafts,prefill){
  const root=el('section',undefined,'supplement-page');
  const rows=new Map(),covered=new Set(theme.items);
  const checked=new Set(prefill.marked||supplementSelections.get(theme.id));
  supplementSelections.set(theme.id,checked);
  const style=theme.style?.trim()||'',themeId=theme.id;
  const modeDefault=localStorage.getItem('studio-dock-auto-logo')==='off'?'off':matchModeFor(style||'');
  const tools=el('div',undefined,'panel command-bar');
  const top=el('header',undefined,'sun-bar supplement-head');
  const picker=el('select'),total=el('span',undefined,'muted');
  picker.setAttribute('aria-label','补图主题');
  for(const t of state.themes)picker.add(new Option(t.name,t.id));
  picker.value=String(themeId);
  picker.onchange=()=>matchIcon({theme:Number(picker.value)});
  const source=el('span',undefined,'supplement-style-source');
  source.append(el('span','风格来源','muted'),picker);
  const editStyle=button('主题提示词 · '+style.length+' 字',openStyle,'mini-btn supplement-style');
  editStyle.setAttribute('aria-haspopup','dialog');
  editStyle.title='查看或修改「'+theme.name+'」的补图提示词';
  const samples=el('span',undefined,'supplement-samples');
  samples.title='「'+theme.name+'」已设计的图标，仅在本机预览';
  samples.append(el('small','本地预览','muted'));
  for(const asset of (theme.preview||[]).slice(0,3)){
    const image=el('img');
    image.alt='';image.decoding='async';image.src=dockUrl(asset);
    samples.append(image);
  }
  samples.hidden=!theme.preview?.length;
  const selectStale=button('',()=>{
    checked.clear();
    for(const r of rows.values()){
      r.check.checked=r.draft.stale&&!isTrayItem(r.item);
      if(r.check.checked)checked.add(r.id);
    }
    refresh();
    note.textContent='已勾选 '+checked.size+' 个使用旧提示词的图标。点击「生成所选」后才会重新生成。';
  },'inline-link supplement-select-stale');
  selectStale.title='只勾选使用旧提示词的项目，包含筛选之外的项目。已有候选会保留到重新生成成功。';
  const single=button('单个匹配',()=>matchIcon({theme:themeId,single:true}),'inline-link');
  const refs=strategySelect('批量',modeDefault);
  refs.add(new Option('逐项设置','mixed'));refs.lastElementChild.disabled=true;
  refs.onchange=()=>{
    for(const r of rows.values())r.mode.value=refs.value;
  };
  const reference=el('label','原图参考');reference.append(refs);
  top.append(el('strong','批量补图'),source,editStyle,samples,total,selectStale,reference,single);
  const bar=el('div',undefined,'sun-bar'),label=el('label'),all=el('input');
  all.type='checkbox';label.append(all,' 全选');
  const controls=iconListTools(label);
  const {filter,order,search,tool}=controls;
  filter.querySelector('option[value="undesigned"]').remove();
  filter.add(new Option('已选图待保存','picked'));
  filter.add(new Option('生成失败','failed'));
  filter.value=prefill.filter||'all';
  order.value=prefill.order||'default';search.value=prefill.query||'';
  const generate=button('生成所选',()=>run([...rows.values()].filter(r=>checked.has(r.id))),'mini-btn primary supplement-generate');
  const stop=button('全部停止',cancel,'mini-btn stop'),save=button('存入主题',commit,'mini-btn primary supplement-save');
  const pickAll=button('统一选第一张',()=>{
    for(const r of rows.values())if(!r.row.hidden&&r.draft.file&&r.draft.choice==null&&!r.busy()&&!isTrayItem(r.item))r.choose(0);
    refresh();
  },'mini-btn supplement-pick-first');
  pickAll.title='为显示的未选应用选第一张。关联托盘随应用选图，其他托盘可单独选图。';
  const note=el('output');note.setAttribute('role','status');
  bar.append(tool,generate,stop,pickAll,save);tools.append(top,bar,note);
  const table=el('div',undefined,'panel sun-table'),head=el('div',undefined,'sun-row sun-head');
  head.append(el('strong','图标 / 补充说明'),el('strong','候选图 · 三选一'),el('strong','操作'));
  const empty=el('p',undefined,'blank');table.append(head,empty);
  root.append(tools,table);
  let running=false,saving=false,stopped=false,cancelling,restoreAssets;
  function openStyle(){
    if(running||saving)return;
    const sheet=$('sheet'),content=dialog('「'+theme.name+'」的主题提示词');
    const form=el('form',undefined,'style-save-form supplement-style-form');
    const field=el('label','补图使用的风格提示词','style-editor'),editor=el('textarea');
    editor.rows=8;editor.maxLength=2000;editor.value=style;
    editor.placeholder='填写这套主题的材质、光影、造型和配色要求';
    field.append(editor);
    const message=el('output'),actions=el('div',undefined,'style-save-actions');
    const count=el('span',undefined,'style-count');
    const cancel=button('取消',()=>sheet.close());
    const submit=el('button','保存到当前主题','mini-btn primary supplement-bind-style');
    submit.type='submit';
    message.setAttribute('role','status');
    actions.append(count,cancel,submit);
    if(theme.derivedStyle)form.append(el('p','这套内置图标没有附带原始提示词。下方描述根据「马克吐温」的图标整理，可按需要修改。','muted'));
    const layout=el('details',undefined,'muted');
    layout.append(el('summary','查看这套主题的构图要求'),el('p',theme.basePrompt));
    form.append(field,layout,el('p','保存只影响这套主题之后的补图。已有图标和候选都会保留。','muted'),message,actions);
    content.append(form);
    let approved=false;
    function update(){
      const value=editor.value.trim();
      count.textContent=editor.value.length+' / 2000';
      submit.disabled=!value||value===style||value.length>2000;
      submit.textContent='保存到当前主题';
      approved=false;message.textContent='';
    }
    editor.oninput=update;update();
    form.onsubmit=async event=>{
      event.preventDefault();
      if(submit.disabled||saving)return;
      const value=editor.value.trim();
      if(!approved){
        approved=true;
        message.textContent='将提示词保存到「'+theme.name+'」？';
        submit.textContent='确认保存';return;
      }
      const preventClose=e=>e.preventDefault();
      saving=true;syncActions();
      sheet.addEventListener('cancel',preventClose);
      $('closeSheet').disabled=editor.disabled=cancel.disabled=submit.disabled=true;
      try{
        await dockCall('bindSupplementStyle',{theme:themeId,version:theme.version,style:value});
      }catch(error){
        update();message.textContent=error.message;return;
      }finally{
        saving=false;syncActions();
        sheet.removeEventListener('cancel',preventClose);
        $('closeSheet').disabled=editor.disabled=cancel.disabled=false;
      }
      sheet.close();
      await matchIcon({theme:themeId,filter:filter.value,order:order.value,query:search.value,styleSaved:true});
    };
    editor.focus();editor.setSelectionRange(0,0);
  }
  function syncActions(){
    const busy=running||saving;
    picker.disabled=single.disabled=refs.disabled=editStyle.disabled=selectStale.disabled=busy;
    const stale=[...rows.values()].filter(r=>r.draft.stale&&!isTrayItem(r.item)).length;
    selectStale.hidden=!stale;
    selectStale.textContent='仅勾选旧提示词（'+stale+'）';
    total.textContent='已设计 '+(state.items.length-rows.size)+' / '+state.items.length+' · 未设计 '+rows.size;
    const selected=[...rows.values()].filter(r=>r.draft.choice!=null).length;
    const hasTargets=[...checked].some(id=>rows.has(id)&&!isTrayItem(rows.get(id).item));
    generate.disabled=busy||!hasTargets||!style;
    generate.title='批量只生成应用和组件。托盘沿用对应软件的图标，需要独立设计时点该行的生成按钮。';
    stop.hidden=!running;stop.disabled=stopped;
    pickAll.disabled=busy||![...rows.values()].some(r=>!r.row.hidden&&r.draft.file&&r.draft.choice==null&&!isTrayItem(r.item));
    save.disabled=busy||!selected;
    save.textContent=selected?'存入主题（'+selected+'）':'存入主题';
    save.title='将所有已选定的候选图存入「'+theme.name+'」，保留未选的候选';
    for(const r of rows.values()){
      r.generate.disabled=busy||!style;
      r.pickTheme.disabled=busy;
      if(r.follow)r.follow.disabled=busy;
      r.mode.disabled=busy;
      r.description.disabled=r.busy()||saving;
    }
  }
  function syncMode(){
    const modes=new Set([...rows.values()].map(r=>r.mode.value));
    refs.value=modes.size>1?'mixed':modes.values().next().value||modeDefault;
  }
  function addRow(item){
    const id=item.id,stored=drafts[id];
    const row=el('div',undefined,'sun-row'),identity=el('div',undefined,'sun-identity');
    row.dataset.id=id;
    const check=el('input');check.type='checkbox';check.checked=checked.has(id);
    check.setAttribute('aria-label','选择 '+item.title);
    check.onchange=()=>check.checked?checked.add(id):checked.delete(id);
    const info=el('div'),title=el('strong',item.title),description=el('input');
    const descKey='icon-description:dock:'+id,choiceKey='supplement-pick:'+themeId+':'+id;
    description.type='text';description.maxLength=300;description.placeholder='补充图标描述';
    description.setAttribute('aria-label',item.title+' 的描述');
    description.value=localStorage.getItem(descKey)??stored?.description??state.descriptions?.[id]??'';
    description.oninput=()=>localStorage.setItem(descKey,description.value);
    const src=dockUrl(item.image||item.master);
    const zoom=button('',()=>inspectIcon([{src,name:item.title}],0),'reference-zoom');
    const icon=el('img');icon.alt=item.title;icon.src=src;icon.loading='lazy';zoom.append(icon);
    const kind={hidden:'隐藏托盘',tray:'托盘',system:'系统按钮'}[item.kind];
    if(kind)title.append(el('small',kind,'muted'));
    info.append(title);
    if(item.aliases?.length)info.append(el('small',item.aliases.join(' · '),'supplement-alias muted'));
    info.append(description);identity.append(check,zoom,info);
    const picks=el('div',undefined,'sun-picks'),ops=el('div',undefined,'sun-ops');
    const draft={file:stored?.file,signature:stored?.signature,choice:null,stale:!!stored?.stale};
    try{
      const saved=JSON.parse(localStorage.getItem(choiceKey));
      if(saved?.manual)draft.manual=true;
      else if(saved?.library){
        restoreAssets??=themeAssets(dockTheme(themeId));
        if(restoreAssets.has(saved.library)){
          draft.library=saved.library;draft.choice=-2;checked.delete(id);check.checked=false;
        }else localStorage.removeItem(choiceKey);
      }else if(stored&&saved?.file===draft.file&&[0,1,2].includes(saved.index))draft.choice=saved.index;
    }catch{}
    const mode=strategySelect(item.title,draft.stale?modeDefault:stored?.mode||modeDefault);mode.onchange=syncMode;
    const status=el('small'),one=button('生成',()=>run([r],true));
    const oldStyle=el('small','旧提示词','supplement-old-style');
    oldStyle.title='这些候选使用了之前的主题提示词。可以继续选用，也可以按当前提示词重新生成。';
    const pickTheme=themePickButton(item.title,()=>{
      if(running||saving)return;
      openThemeLibrary({themeId,title:item.title,selected:draft.library||dockSheet(draft.file)?.[draft.choice],
        onPick:({asset})=>{
          if(!row.isConnected||running||saving)return;
          const own=dockSheet(draft.file)?.indexOf(asset)??-1;
          checked.delete(id);check.checked=false;r.failed=false;
          choose(own>=0?own:-2,asset);refresh();
        }});
    });
    const follow=isTrayItem(item)?button('用软件图标',()=>{
      if(!r.match||running||saving)return;
      checked.delete(id);check.checked=false;choose(-2,r.match.asset);refresh();
    },'inline-link tray-use-owner'):null;
    if(follow){follow.hidden=true;ops.append(follow)}
    ops.append(pickTheme,mode,one,oldStyle,status);row.append(identity,picks,ops);table.append(row);
    const r={item,id,row,title,check,description,draft,generate:one,pickTheme,mode,status,picks,working:false,follow,
      busy:()=>r.working,paint,choose,choiceKey,updateSelection};
    rows.set(id,r);
    function choose(index,asset){
      draft.automatic=false;draft.manual=index==null&&isTrayItem(item);
      draft.choice=index;
      draft.library=index===-2?asset:null;
      if(draft.manual)localStorage.setItem(choiceKey,JSON.stringify({manual:true}));
      else if(index==null)localStorage.removeItem(choiceKey);
      else localStorage.setItem(choiceKey,JSON.stringify({index,file:draft.file,library:draft.library}));
      updateSelection();
      syncTrayMatches();
    }
    function updateSelection(){
      picks.querySelector('.library-picked')?.remove();
      for(const [i,tile] of [...picks.querySelectorAll('.candidate-tile')].entries()){
        tile.dataset.selected=String(i===draft.choice);
        tile.querySelector('input').checked=i===draft.choice;
      }
      const pending=picks.querySelector('.pending');
      if(pending){
        pending.hidden=!!draft.library;
        if(follow)pending.textContent=r.ownerName&&!draft.manual&&!item.status?'随软件选图':'待手选';
      }
      if(draft.library){
        const tile=el('div',undefined,'candidate-tile library-picked'),box=el('input');
        const entry={asset:draft.library,name:item.title+' · 本主题图库',src:dockUrl(draft.library)};
        const preview=button('',()=>inspectIcon([entry],0),'candidate-zoom');
        preview.setAttribute('aria-label','查看图库选图 '+item.title);
        const img=el('img');img.src=entry.src;img.alt='';img.decoding='async';
        preview.append(img);tile.dataset.selected='true';
        box.type='checkbox';box.checked=true;box.setAttribute('aria-label','选用本主题图库图片 '+item.title);
        box.onchange=()=>{choose(null);refresh()};
        tile.append(preview,box);picks.append(tile);
      }
      if(follow){
        follow.hidden=!r.match||draft.library===r.match.asset;
        follow.title=r.match?'选用「'+r.match.name+'」的图标':'';
      }
      if(!r.failed)status.textContent=draft.automatic?'自动匹配 · '+r.match.name:
        draft.library?'已选本主题图片':draft.choice!=null?'已选第 '+(draft.choice+1)+' 张':
        !follow?'':item.status?'状态图标 · 请手选':r.ownerName&&!draft.manual?'跟随「'+r.ownerName+'」':'从本主题选图或单独生成';
    }
    function paint(){
      picks.replaceChildren();
      oldStyle.hidden=!draft.stale;
      one.textContent=draft.file?'刷新':'生成';
      if(!draft.file){picks.append(el('span','待生成','pending'));updateSelection();return}
      const entries=dockSheet(draft.file).map((asset,i)=>({name:item.title+' · 候选 '+(i+1),src:dockUrl(asset),asset}));
      entries.forEach((entry,i)=>{
        const tile=el('div',undefined,'candidate-tile'),box=el('input');
        box.type='checkbox';box.checked=i===draft.choice;tile.dataset.selected=String(box.checked);
        box.setAttribute('aria-label','选用 '+entry.name);
        box.onchange=()=>{choose(box.checked?i:null);refresh()};
        const preview=button('',()=>inspectIcon(entries,i),'candidate-zoom');
        preview.setAttribute('aria-label','查看大图 '+entry.name);
        // Use one compact three-up preview per row. Fetch full-size assets
        // only when the user zooms in, and save their original IDs directly.
        const img=el('img');img.alt='';img.loading='lazy';img.decoding='async';
        img.style.objectPosition=['left','center','right'][i];
        img.src='/dock-draft/'+draft.file;
        preview.append(img);tile.append(preview,box);picks.append(tile);
      });
      updateSelection();
    }
    paint();
  }
  // Only share a saved design or the app's actual selection. The three
  // candidates stay owned by the app, as do any independent tray drafts.
  function syncTrayMatches(){
    const current=dockTheme(themeId);
    for(const r of rows.values()){
      if(!r.follow||r.busy())continue;
      const {item,draft}=r,owner=rows.get(item.ownerId);
      const chosen=owner?.draft;
      const asset=chosen?.library||(chosen?.choice!=null?dockSheet(chosen.file)?.[chosen.choice]:null);
      const match=asset?{asset,name:owner.item.title,status:item.status}:trayMatch(current,item.id);
      const eligible=match&&!match.status&&!item.status&&!draft.manual&&(draft.automatic||draft.choice==null);
      const ownerName=owner?.item.title||match?.name||'';
      const changed=r.match?.asset!==match?.asset||r.ownerName!==ownerName;
      r.match=match;r.ownerName=ownerName;
      if(eligible){
        if(draft.automatic&&draft.library===match.asset&&!changed)continue;
        Object.assign(draft,{automatic:true,choice:-2,library:match.asset});
      }else if(draft.automatic){
        Object.assign(draft,{automatic:false,choice:null,library:null});
      }else if(!changed)continue;
      r.updateSelection();
    }
  }
  for(const item of state.items)if(!covered.has(item.id))addRow(item);
  syncTrayMatches();
  syncMode();
  const refresh=bindIconFilters({...controls,table,rows,checked,all,label,empty,showDesigns:syncActions,
    noItems:'「'+theme.name+'」的本机图标已全部补齐。'});
  restoreAssets=null;
  if(!style)note.textContent='可以直接从本主题选图。生成新图标前，请先填写「主题提示词」。';
  else if(prefill.styleSaved)note.textContent='已保存「'+theme.name+'」的提示词。已有候选已保留。';

  function requestFor(r){
    const mode=r.mode.value,asset=mode==='off'?'':r.item.image||r.item.master||'';
    const description=r.description.value.trim();
    return {theme:themeId,id:r.id,style,description,mode,asset,
      signature:JSON.stringify([theme.basePrompt,style,description,asset,mode])};
  }
  async function run(items,force=false){
    if(running||saving)return;
    if(dockJobs){note.textContent='还有其他图标正在生成，请等当前任务结束。';return}
    const queue=items.map(r=>({r,data:requestFor(r)}))
      .filter(({r,data})=>force||(!isTrayItem(r.item)&&!r.draft.library&&(r.draft.stale||!r.draft.file||r.draft.signature!==data.signature)))
      .sort((a,b)=>a.r.row.style.order-b.r.row.style.order);
    const count=queue.length;
    if(!count){note.textContent='所选图标已有候选。需要重做时，点该行的「刷新」。';return}
    const hidden=queue.filter(t=>t.r.row.hidden).length;
    if(hidden&&!confirm('本批共 '+count+' 项，包含筛选外的 '+hidden+' 项，继续生成吗？'))return;
    if(!confirmDockImages(count,queue.some(t=>!['off','palette'].includes(t.data.mode))))return;
    running=true;stopped=false;dockJobs++;supplementActive=root;
    const tasks=[...queue];
    let completed=0,failed=0;
    for(const {r} of tasks){r.working=true;r.failed=false;r.status.textContent='排队中';r.picks.inert=true}
    syncActions();
    const progress=()=>note.textContent=(stopped?'已停止':'已生成')+' '+completed+' / '+count+
      (failed?' · 失败 '+failed:'')+(queue.length&&!stopped?' · 排队 '+queue.length:'');
    try{
      progress();
      const {generationId}=await dockCall('generationState');
      async function worker(){
        while(!stopped&&queue.length){
          const {r,data}=queue.shift();r.status.textContent='正在生成…';progress();
          try{
            const result=await dockCall('supplementGenerate',{...data,generation:generationId});
            Object.assign(r.draft,{file:result.file,signature:data.signature,choice:null,library:null,stale:false,
              automatic:false,manual:isTrayItem(r.item)});
            if(r.draft.manual)localStorage.setItem(r.choiceKey,JSON.stringify({manual:true}));
            else localStorage.removeItem(r.choiceKey);
            checked.delete(r.id);r.check.checked=false;r.paint();completed++;
            r.status.textContent='请选择一张';
          }catch(e){
            if(stopped)r.status.textContent='已停止';
            else{failed++;r.failed=true;r.status.textContent=e.message}
          }finally{
            r.working=false;r.picks.inert=false;r.description.disabled=false;
            progress();refresh();
          }
        }
      }
      await Promise.all(Array.from({length:Math.min(count,state.workers)},worker));
      progress();
    }catch(error){note.textContent=error.message}
    finally{
      if(cancelling)await cancelling;
      for(const {r} of tasks){
        if(r.working)r.status.textContent='未完成';
        r.working=false;r.picks.inert=false;
      }
      running=false;dockJobs--;supplementActive=null;syncTrayMatches();refresh();
    }
  }
  function cancel(){
    if(!running||stopped)return;
    stopped=true;stop.disabled=true;note.textContent='正在停止…';
    cancelling=dockCall('stop').catch(error=>{note.textContent=error.message}).finally(()=>{cancelling=null});
  }
  async function commit(){
    if(running||saving)return;
    const choices=[...rows.values()].filter(r=>r.draft.choice!=null).map(r=>({
      id:r.id,file:r.draft.file,index:r.draft.choice,library:r.draft.library,description:r.description.value.trim()
    }));
    if(!choices.length)return;
    saving=true;supplementActive=root;table.inert=true;syncActions();
    try{
      const result=await dockCall('supplementSave',{theme:themeId,style,choices});
      theme.version=result.version||theme.version;
      for(const id of result.covered){
        const r=rows.get(id);
        if(!r)continue;
        localStorage.removeItem(r.choiceKey);
        r.row.remove();checked.delete(id);rows.delete(id);
      }
      note.textContent='已将 '+result.added.length+' 个图标存入「'+theme.name+'」 · 还剩 '+rows.size+' 个未设计';
      syncTrayMatches();
      syncMode();
    }catch(error){note.textContent=error.message}
    finally{saving=false;table.inert=false;supplementActive=null;refresh()}
  }
  return root;
}
