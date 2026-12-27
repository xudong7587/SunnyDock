// Injected only in the isolated /studioTest WebView. The host polls each
// step and reads its result again before taking a screenshot.
(() => {
  'use strict';
  const reports = new Map();
  const find = selector => document.querySelector(selector);
  const check = (ok, message) => { if (!ok) throw Error(message); };
  const fire = (node, type) => node.dispatchEvent(new Event(type, {bubbles:true}));
  const box = row => row.querySelector('.sun-identity > input[type=checkbox]');
  const selected = row => box(row).checked;
  const supplementRows = () => [...document.querySelectorAll('.supplement-page .sun-row[data-id]')];
  async function until(ready, message) {
    for (let i=0; i<180; i++) {
      if (ready()) return;
      await new Promise(resolve=>setTimeout(resolve,40));
    }
    throw Error(message + ' ' + (find('.supplement-page output')?.textContent || ''));
  }
  const wait = async selector => {
    for (let i = 0; i < 90; i++) {
      const node = find(selector);
      if (node) return node;
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    throw Error('Missing ' + selector);
  };
  async function whole() {
    const filter = await wait('.batch-tools select[aria-label="图标筛选"]');
    const order = await wait('.batch-tools select[aria-label="图标排序"]');
    const search = find('.batch-tools input[type=search]');
    const all = find('.batch-tools input[type=checkbox]');
    const reset = [...document.querySelectorAll('.batch-tools button')].find(b => b.textContent.trim()==='取消选择');
    const rows = [...document.querySelectorAll('.sun-row[data-id]')];
    const visible = () => rows.filter(r => !r.hidden);
    const title = r => r.querySelector('.sun-identity strong').textContent;
    const change = (node, value) => {
      const other = node===order ? filter : order;
      const unchanged = other.value;
      node.value = value;
      check(node.value===value, 'Missing option ' + value);
      fire(node,'change');
      check(node.value===value && other.value===unchanged,'Controls coupled on ' + value);
    };
    const mode = value => change(filter,value);
    const sort = value => change(order,value);
    // Inspect the rendered flex order, independently of DOM insertion order.
    const displayed = () => visible().map(row => ({row,top:row.getBoundingClientRect().top}))
      .sort((a,b) => a.top-b.top).map(p => p.row);
    const collator = new Intl.Collator('zh-CN',{numeric:true,sensitivity:'base'});
    const checkNames = (items,direction) => {
      const actual = displayed();
      check(actual.length===items.size && actual.every(r => items.has(r)),'Sort changed filtered items');
      check(actual.length>=2 && actual.some(r => collator.compare(title(r),title(actual[0]))!==0),
        'Need distinct names for sorting');
      check(actual.every((r,i) => !i || direction*collator.compare(title(actual[i-1]),title(r))<=0),
        direction===1 ? 'Ascending Chinese names' : 'Descending Chinese names');
    };
    const query = value => { search.value=value; fire(search,'input'); };
    check(rows.length>=2 && all && reset && search, 'Incomplete generation workspace');
    if (rows.some(selected)) reset.click();
    mode('all'); sort('default');
    check(visible().length===rows.length,'Default list');
    // The host seeds a local theme containing only the system buttons.
    // Coverage is based on saved artwork even with Windows as reference.
    const reference=find('select[aria-label="选择参考主题"]');
    const useReference=reference.parentElement.querySelector('button');
    const theme=Array.from(reference.options).find(option=>option.value);
    const waitAction=async target=>{
      target.click();
      for(let i=0;i<150&&target.disabled;i++)await new Promise(resolve=>setTimeout(resolve,20));
      check(!target.disabled,'Reference change timed out');
    };
    const switchReference=async value=>{
      reference.value=value;
      await waitAction(useReference);
    };
    mode('undesigned');
    check(find('.sun-design-tools select').value===theme.value,'Wrong target for gaps');
    const {icons}=await dockCall('referenceIcons',{theme:Number(theme.value)});
    const gaps=new Set(rows.filter(row=>!icons[row.dataset.id]));
    check(gaps.size && gaps.size<rows.length && rows.every(r=>r.hidden!==gaps.has(r)),
      'Saved theme coverage does not match filtered rows');
    await switchReference(theme.value);
    sort('name'); checkNames(gaps,1);
    const gap=visible()[0], toggle=gap.querySelector('.reference-switch input');
    box(gap).click();
    await waitAction(toggle);
    check(!gap.hidden && selected(gap) && visible().length===gaps.size,'Disabled reference hid a design gap');
    await waitAction(toggle);
    check(!gap.hidden && selected(gap) && visible().length===gaps.size,'Re-enabled row missing');
    reset.click();
    const globalToggle=find('.reference-bar .reference-switch input');
    await waitAction(globalToggle);
    check(visible().length===gaps.size && !all.disabled,'Global reference toggle affected gaps');
    await waitAction(globalToggle);
    check(visible().length===gaps.size,'Coverage lost after re-enabling references');
    await switchReference('');
    check(visible().length===gaps.size && order.value==='name','Windows source changed design gaps');
    mode('all'); sort('default');
    // Set only the in-memory draft flag, without painting a fake URL or
    // touching any generator, saved theme, selection or billing setting.
    const drafts = themePages.get('dock').drafts;
    const sample = rows.find(r => {
      const d = drafts.get(Number(r.dataset.id));
      return d && !d.file && !d.picked && !d.theme && d.choice==null;
    });
    check(sample, 'Missing empty draft fixture');
    const draft = drafts.get(Number(sample.dataset.id));
    const {file,choice} = draft;
    try {
      draft.file='offline-candidates';
      mode('missing');
      check(sample.hidden,'Existing candidates in missing');
      mode('unpicked');
      check(!sample.hidden,'Unpicked candidates absent');
      draft.choice=0;
      mode('all'); mode('unpicked');
      check(sample.hidden,'First candidate treated as unpicked');
    } finally { draft.file=file; draft.choice=choice; }
    mode('missing');
    const missing = new Set(visible());
    check(missing.has(sample),'Missing filter omitted empty draft');
    sort('name'); checkNames(missing,1);
    sort('reverse'); checkNames(missing,-1);
    mode('unmarked');
    check(visible().length===rows.length,'Unchecked list');
    box(sample).click();
    check(sample.hidden && visible().length===rows.length-1,'Selected row still in unmarked');
    mode('missing');
    check(!sample.hidden && visible().length===missing.size,'Missing filter depends on check');
    mode('pending');
    check(sample.hidden && visible().length===missing.size-1,'Pending intersection');
    reset.click();
    check(!sample.hidden && !rows.some(selected),'Restore unchecked rows');
    box(sample).click();
    check(sample.hidden && selected(sample),'Selected row still in pending');
    reset.click();
    query('___sunnydock_no_matching_title_9087___');
    check(!visible().length && all.disabled,'Empty search');
    const term = title(sample);
    query(term);
    const matches = new Set(visible());
    check(matches.has(sample) && matches.size<rows.length && !all.disabled,'Search within pending');
    all.click();
    check(rows.every(r => selected(r)===matches.has(r)) && !visible().length,'Select only visible search results');
    mode('missing');
    for (const key of ['checked','unchecked','status','picked','name']) {
      sort(key);
      check(search.value===term && rows.every(r => selected(r)===matches.has(r) && r.hidden!==matches.has(r)),
        'Search or checks lost on ' + key);
    }
    mode('pending');
    check(search.value===term && !visible().length && rows.every(r => selected(r)===matches.has(r)),
      'Search or checks lost on filter change');
    query('');
    check(visible().length===missing.size-matches.size,'Clear search keeps pending filter');
    reset.click();
    check(!rows.some(selected) && rows.every(r => r.hidden!==missing.has(r)),'Restore all pending rows');
    const pending = visible().length;
    mode('all'); sort('default');
    check(visible().length===rows.length && displayed().every((r,i) => r===rows[i]),'Restore default order');
    sort('name'); mode('undesigned');
    checkNames(gaps,1);
    const picks=displayed().slice(1,3).map((pick,i)=>{
      const desc=pick.querySelector('.description-input input');
      desc.value='补充测试说明 '+(i+1);
      fire(desc,'input');
      box(pick).click();
      return {id:Number(pick.dataset.id),description:desc.value};
    });
    check(picks.length===2&&!find('.sun-design-tools button').disabled,'Missing batch action');
    window.scrollTo(0,0);
    return {rows:rows.length,pending,undesigned:gaps.size,searchMatches:matches.size,filter:filter.value,order:order.value,picks};
  }
  async function readSupplementPage() {
    await wait('.supplement-page .sun-row[data-id]');
    const entries=supplementRows();
    const {items,themes}=await dockCall('list');
    const saved=new Set(themes[0].items);
    const ids=new Set(entries.map(r=>Number(r.dataset.id)));
    check(!find('#sheet').open && entries.length===reports.get('whole').undesigned,'Expected full batch page');
    check(entries.length===ids.size&&items.every(app=>ids.has(app.id)!==saved.has(app.id)),'Batch rows differ from inventory gaps');
    const samples=[...document.querySelectorAll('.supplement-samples img')];
    check(samples.length===3&&samples.every((img,i)=>img.getAttribute('src')===dockUrl(themes[0].preview[i])),
      'Style samples must use local artwork from the selected theme');
    check(find('.supplement-style').textContent==='主题提示词 · '+themes[0].style.trim().length+' 字',
      'Missing saved style indicator');
    return entries;
  }
  // Exercise a fresh set without relying on any actual Windows tray process.
  // The native bridge is sealed for the fixture, including requests to make.
  async function verifyWholeTray({file,options}) {
    const original={snap:dockSnap,cfg:dockCfg,workspace:themePages.get('dock'),
      make:dockMake,confirm:confirmDockImages,native:dockNative};
    const ids=[71001,71002,71003,71004,71005];
    const [app,tray,hidden,status,unknown]=ids;
    const calls=[],confirmations=[];
    const row=id=>find('.sun-row[data-id="'+id+'"]');
    const choices=id=>row(id).querySelectorAll('.candidate-tile input');
    const draft=id=>themePages.get('dock').drafts.get(id);
    const selectedAsset=id=>draft(id).choice===-2?draft(id).picked?.split('/').pop():null;
    const act=async button=>{
      button.click();
      await until(()=>!button.disabled&&!dockJobs,'Tray fixture action did not settle');
    };
    try{
      dockSnap={...dockSnap,items:ids.map((id,i)=>({id,title:'Offline app '+i,image:options[0],aliases:[],
        kind:id===app?'app':id===hidden?'hidden':'tray',status:id===status,ownerId:id===unknown||id===app?null:app}))};
      dockCfg={...structuredClone(dockCfg),journal:[],style:'托盘联动离线测试'};
      dockCfg.sheetMap[file]=options;
      themePages.delete('dock');
      dockNative=async route=>{check(route==='state','Unexpected native operation '+route);return {}};
      confirmDockImages=count=>{confirmations.push(count);return true};
      dockMake=async data=>{calls.push(data.id);return {file,options}};
      await openIconPage();
      check(ids.every(id=>row(id)&&draft(id).choice==null),'Fresh workspace inherited artwork');
      const filter=find('.batch-tools select[aria-label="图标筛选"]');
      filter.value='undesigned';fire(filter,'change');
      box(row(app)).click();
      check(ids.every(id=>selected(row(id))===[app,tray,hidden].includes(id)),
        'Owner selection must include only linked, ordinary tray and hidden actions');
      filter.value='all';fire(filter,'change');
      find('.batch-tools input[type=checkbox]').click();
      check(ids.every(id=>selected(row(id))),'Incomplete tray fixture batch');
      const generate=[...document.querySelectorAll('.command-bar button')].find(b=>b.textContent==='生成所选');
      await act(generate);
      check(calls.length===1&&calls[0]===app&&confirmations.join(',')==='1'&&choices(app).length===3,
        'Whole-set generation must bill for the owner only');
      check(ids.slice(1).every(id=>!choices(id).length),'Unpicked owner candidate was copied');
      choices(app)[1].click();
      check(selectedAsset(tray)===options[1]&&selectedAsset(hidden)===options[1]&&
        draft(status).choice==null&&draft(unknown).choice==null,'Wrong automatic tray artwork');
      row(hidden).querySelector('.theme-pick-btn').click();
      const manual=find('.theme-picker img[data-src="'+dockUrl(options[2])+'"]');
      check(manual,'Missing same-set manual choice');manual.closest('button').click();
      choices(app)[0].click();
      check(selectedAsset(tray)===options[0]&&selectedAsset(hidden)===options[2],'Lost manual tray override');
      choices(tray)[0].click();
      choices(app)[1].click();
      check(draft(tray).choice==null&&draft(status).choice==null&&selectedAsset(hidden)===options[2],
        'Cancellation or status choice overridden by owner change');
      row(status).querySelector('.tray-use-software').click();
      check(selectedAsset(status)===options[1]&&draft(unknown).choice==null,'Explicit status selection failed');
      await act(generate);
      check(calls.length===1&&confirmations.length===1,'Repeated batch generated tray or unknown rows');
      await act(row(unknown).querySelector('.sun-ops .mini-btn'));
      check(calls.length===2&&calls[1]===unknown&&choices(unknown).length===3&&confirmations.join(',')==='1,1',
        'Standalone tray generation was blocked or fanned out');
    }finally{
      dockSnap=original.snap;dockCfg=original.cfg;dockMake=original.make;
      confirmDockImages=original.confirm;dockNative=original.native;
      themePages.set('dock',original.workspace);
    }
  }
  async function verifyBatch() {
    const entries=await readSupplementPage();
    const {picks}=reports.get('whole');
    const idOf=row=>Number(row.dataset.id);
    const chosen=picks.map(p=>entries.find(r=>idOf(r)===p.id));
    const third=entries.find(r=>!chosen.includes(r));
    const batch=[...chosen,third];
    for(const row of entries)if(selected(row)!==batch.includes(row))box(row).click();
    const target=(await dockCall('list')).themes[0], theme=target.id;
    const before=await dockCall('openTheme',{theme});
    const fixture=Object.values(before.details).find(d=>d.file&&d.options?.length===3);
    check(fixture,'Missing isolated candidate fixture');
    const {file,options}=fixture;
    const originalMake=dockMake, originalConfirm=confirmDockImages, originalNative=dockNative;
    const requests=[],confirmations=[],writes=[];
    const candidates=row=>row.querySelectorAll('.candidate-tile input');
    try {
      // Reuse three native fixture assets. The real controller, draft
      // persistence and append-only save run against the isolated profile.
      confirmDockImages=count=>{confirmations.push(count);return true};
      dockMake=async input=>{
        requests.push(input);
        dockCfg.sheetMap[file]=options;
        return {file,options};
      };
      dockNative=async (route,data)=>{
        if(route==='save')writes.push(data);
        return originalNative(route,data);
      };
      // An ungenerated tray or application row can reuse a theme image.
      const unused=entries.find(row=>!batch.includes(row));
      check(entries.every(row=>row.querySelector('.theme-pick-btn')),'Missing theme picker in supplement row');
      unused.querySelector('.theme-pick-btn').click();
      await wait('.theme-picker .icon-zoom');
      const library=themeAssets(dockTheme(theme));
      const shownAssets=()=>[...document.querySelectorAll('.theme-picker img')].map(img=>img.dataset.src.split('/').pop());
      check(shownAssets().length===library.size&&shownAssets().every(asset=>library.has(asset)),'Other themes leaked into picker');
      const source=find('.theme-library-source'),search=find('.theme-browse-tools input');
      source.value='saved';fire(source,'change');
      check(shownAssets().length&&shownAssets().every(asset=>library.get(asset).saved),'Library source filter failed');
      search.value='zero_results_9b137a';fire(search,'input');
      check(!shownAssets().length,'Library search did not filter');
      search.value='';fire(search,'input');
      const selectedImage=shownAssets()[0];
      await until(()=>find('.theme-picker img')?.naturalWidth>0,'Library thumbnail missing');
      find('.theme-picker .icon-zoom').click();
      check(!find('#sheet').open&&unused.querySelector('.library-picked img')?.src.endsWith(selectedImage)&&
        !find('.supplement-save').disabled&&!requests.length&&!writes.length&&!confirmations.length,'Local reuse must select without generating or saving');
      unused.querySelector('.library-picked input').click();
      check(!unused.querySelector('.library-picked')&&find('.supplement-save').disabled,'Cannot cancel a local choice');
      find('.supplement-generate').click();
      await until(()=>batch.every(row=>candidates(row).length===3),'Missing batch candidates.');
      check(confirmations.length===1&&confirmations[0]===batch.length,'Expected one batch confirmation');
      check(requests.length===batch.length&&batch.every(r=>requests.some(d=>d.id===idOf(r)&&d.style===target.style)),
        'Generated wrong targets or style');
      check(batch.every(r=>!selected(r)),'Completed rows remained queued for generation');
      check(entries.every(row=>batch.includes(row)||!candidates(row).length),'Unexpected candidates outside selection');
      chosen[1].querySelector('.theme-pick-btn').click();
      const external=[...document.querySelectorAll('.theme-picker .icon-zoom')].find(b=>
        !options.includes(b.querySelector('img').dataset.src.split('/').pop()));
      check(external,'Missing independent theme fixture');
      external.click();
      check(candidates(chosen[1]).length===4,'Original options lost after reuse');
      candidates(chosen[1])[2].click();
      check(candidates(chosen[1]).length===3&&!chosen[1].querySelector('.library-picked'),'Could not switch back to generated candidates');
      find('.supplement-pick-first').click();
      check(candidates(chosen[0])[0].checked && candidates(chosen[1])[2].checked && candidates(third)[0].checked,
        'Bulk first choice overwrote an existing selection');
      candidates(third)[0].click();
      await until(()=>!find('.supplement-save').disabled,'Batch save remained disabled.');
      find('.supplement-save').click();
      await until(()=>supplementRows().filter(r=>!r.hidden).length===entries.length-2,'Saved rows still visible.');
      check(writes.length===1&&writes[0].appendOnly&&Object.keys(writes[0].rows).length===2,'Expected one append-only save');
      const after=await dockCall('openTheme',{theme});
      check(after.name===before.name&&after.style===before.style&&Object.entries(before.icons).every(([id,asset])=>after.icons[id]===asset),
        'Changed existing theme artwork or style');
      check(after.icons[picks[0].id]===options[0]&&after.icons[picks[1].id]===options[2]&&!after.icons[idOf(third)],
        'Saved the wrong choices or an unpicked row');
      const drafts=await dockCall('supplementList',{theme});
      check(drafts[idOf(third)]?.file===file&&picks.every(p=>!drafts[p.id]),'Incorrect saved and pending drafts');
      check(supplementRows().some(r=>idOf(r)===idOf(third)&&candidates(r).length===3),'Unpicked candidates disappeared');
      // Simulate a full worker pool with one waiting item. Stop must release
      // the pool, retain completed drafts and never send the waiting item.
      const limit=(await dockCall('list')).workers;
      const blocked=supplementRows().filter(r=>r!==third).slice(0,limit+1);
      const abort=[];
      let stops=0;
      dockMake=()=>new Promise((resolve,reject)=>abort.push(reject));
      dockNative=async (route,data)=>{
        if(route!=='stop')return originalNative(route,data);
        stops++;
        abort.forEach(reject=>reject(Error('offline cancellation')));
        return {generationId:'stopped'};
      };
      for(const row of blocked)box(row).click();
      find('.supplement-generate').click();
      await until(()=>abort.length===limit,'Concurrency limit not reached');
      check(find('.supplement-style').disabled,'Prompt can change mid-batch');
      find('.supplement-page .stop').click();
      await until(()=>dockJobs===0,'Cancelled batch did not release workers');
      check(stops===1&&abort.length===limit&&blocked.every(selected)&&candidates(third).length===3,
        'Unexpected request after stop or missing completed draft');
      // The prompt belongs to this saved theme. Editing it after an append
      // must use the new version and leave both artwork and pending picks intact.
      const newStyle='保留应用标识与原有配色。\n使用细腻的暖色浮雕和柔和的边缘高光。';
      const globalStyle=(await dockCall('list')).style;
      const binds=[],redraws=[];
      dockNative=async (route,data)=>{
        if(route==='bindStyle')binds.push(data);
        return originalNative(route,data);
      };
      dockMake=async input=>{redraws.push(input);return {file,options}};
      candidates(third)[1].click();
      find('.supplement-style').click();
      const editor=find('.supplement-style-form textarea'), submit=find('.supplement-bind-style');
      check(editor.value===target.style&&submit.disabled,'Style editor did not load the theme prompt');
      editor.value='   ';fire(editor,'input');
      check(submit.disabled,'Allowed an empty style');
      editor.value=newStyle;fire(editor,'input');
      submit.click();
      check(!binds.length&&find('#sheet').open&&submit.textContent==='确认保存','Bound a prompt before confirmation');
      submit.click();
      await until(()=>!find('#sheet').open&&!third.isConnected&&supplementRows().length>0,'Prompt save did not reopen list');
      check(binds.length===1&&binds[0].theme===theme&&binds[0].version===after.version,'Stale version or wrong theme binding');
      const rebound=await dockCall('openTheme',{theme});
      check(rebound.style===newStyle&&(await dockCall('list')).style===globalStyle&&
        Object.entries(after.icons).every(([id,asset])=>rebound.icons[id]===asset),'Prompt edit leaked or changed artwork');
      check(!redraws.length&&supplementRows().filter(selected).length===blocked.length,'Saving launched jobs or lost checks');
      find('#gallery').click();
      (await wait('.theme-card .theme-undesigned')).click();
      await wait('.supplement-page .sun-row[data-id]');
      const kept=supplementRows().find(row=>idOf(row)===idOf(third));
      check(kept&&candidates(kept).length===3,'Unselected candidates lost across navigation');
      check(supplementRows().length===entries.length-2,'Saved rows restored as gaps');
      find('.supplement-style').click();
      const reopened=find('.supplement-style-form textarea');
      check(reopened.value===newStyle,'Reopened the whole-set prompt instead of the current theme');
      reopened.value='取消编辑';fire(reopened,'input');find('#closeSheet').click();
      check(binds.length===1&&candidates(kept)[1].checked&&!kept.querySelector('.supplement-old-style').hidden,
        'Cancelled edit changed theme or lost the old candidate selection');
      const stale=find('.supplement-select-stale');
      check(!stale.hidden,'Missing old style selection command');
      stale.click();
      check(!redraws.length&&selected(kept)&&supplementRows().filter(selected).length===1,'Unexpected automatic redraw or selection');
      find('.supplement-generate').click();
      await until(()=>redraws.length&&dockJobs===0,'Explicit refresh did not complete');
      check(redraws.length===1&&redraws[0].id===idOf(kept)&&redraws[0].style===newStyle&&
        stale.hidden&&kept.querySelector('.supplement-old-style').hidden,'Refresh did not use the new theme prompt');
      const destination=supplementRows().find(r=>idOf(r)===idOf(unused));
      destination.querySelector('.theme-pick-btn').click();
      const reused=find('.theme-picker img').dataset.src.split('/').pop();
      find('.theme-picker .icon-zoom').click();
      await matchIcon({theme});
      const restored=supplementRows().find(r=>idOf(r)===idOf(destination));
      check(restored.querySelector('.library-picked img')?.src.endsWith(reused),'Local library pick lost on navigation');
      find('.supplement-save').click();
      await until(()=>!restored.isConnected,'Library-only save failed');
      const result=await dockCall('openTheme',{theme});
      check(result.icons[idOf(restored)]===reused&&!result.details[idOf(restored)].file&&
        redraws.length===1&&requests.length===3,'Wrong library image, borrowed candidate sheet or paid request');
    } finally {
      dockMake=originalMake;confirmDockImages=originalConfirm;dockNative=originalNative;
    }
    find('#wholeMode').click();
    await wait('.sun-design-tools');
    check(find('.batch-tools select[aria-label="图标筛选"]').value==='undesigned','Missing return filter');
    check(picks.every(p=>find('.sun-row[data-id="'+p.id+'"]').hidden),'Saved designs still missing');
    check(document.querySelectorAll('.sun-row[data-id]:not([hidden])').length===entries.length-3,'Save changed unrelated items');
    check(!localStorage.getItem('sunnydock.image-cost-acknowledged.v1'),'Unexpected generation consent');
    await verifyWholeTray(fixture);
    return {generated:requests.length,added:chosen.length,localReuse:1,writes:writes.length,wholeTray:true};
  }
  async function run(step) {
    if (step==='whole') return whole();
    if (step==='match') {
      find('.sun-design-tools button').click();
      const entries=await readSupplementPage(),picks=reports.get('whole').picks;
      const checked=entries.filter(selected);
      check(checked.length===picks.length&&picks.every(p=>checked.some(r=>Number(r.dataset.id)===p.id&&
        r.querySelector('.sun-identity input[type=text]')?.value===p.description)),'Missing batch preselection or descriptions');
    } else if (step==='gallery') {
      find('#gallery').click();
      await wait('.theme-cards .theme-card');
      check(find('.theme-card .theme-preview'),'Theme preview');
      check(find('.theme-card .theme-undesigned').textContent==='未设计图标 '+reports.get('whole').undesigned,'Wrong gallery count');
    } else {
      check(step==='verify' && ['whole','match','gallery'].every(key => reports.get(key)?.ok),'Page checks');
      find('.theme-card .theme-undesigned').click();
      return verifyBatch();
    }
    return {};
  }
  window.sunnyDockChecks = step => {
    if (!reports.has(step)) {
      reports.set(step,{ready:false});
      run(step).then(result => reports.set(step,{ready:true,ok:true,...result}),
        error => reports.set(step,{ready:true,ok:false,error:error.message}));
    }
    return reports.get(step);
  };
})();
