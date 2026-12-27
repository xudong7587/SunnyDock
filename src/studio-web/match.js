'use strict';

// The WebView session keeps only local asset IDs, never image data or keys.
// Keep this separate from the DOM choices stored by createMatchPage().
const dockMatchState = 'sunnydock-match-job-v1';
let dockMatchCurrent;
const confirmedMatchTasks = new WeakSet();
function rememberMatch(job) {
  dockMatchCurrent = job;
  try {
    if (job) sessionStorage.setItem(dockMatchState, JSON.stringify(job));
    else sessionStorage.removeItem(dockMatchState);
  } catch {} // The in-memory job still survives navigation between sections.
}
function recoverMatch(ticket) {
  if (!ticket) return null;
  if (dockMatchCurrent === undefined) {
    try { dockMatchCurrent = JSON.parse(sessionStorage.getItem(dockMatchState)); } catch {}
  }
  return dockMatchCurrent?.ticket === ticket ? dockMatchCurrent : null;
}
function matchAppName(value) {
  return String(value || '').normalize('NFKC').trim().toLowerCase()
    .replace(/\.(?:exe|lnk)$/u, '').replace(/[\s._·‐‑–—-]/gu,'');
}
function matchAppRows(items, name, id) {
  const key = matchAppName(name);
  if (!key) return [];
  const direct = items.filter(app => matchAppName(app.title) === key);
  const rows = direct.length ? direct : items.filter(app => app.aliases?.some(a => matchAppName(a) === key));
  const selected = rows.find(app => app.id === id);
  return selected ? [selected] : rows;
}
function matchModeFor(style) {
  return logoMode(style);
}
// An open job can outlive a theme edit. Keep the original sheet and its
// selection, but let an automatic reference mode follow the new prompt.
function matchRefresh(task,hasReference){
  const theme=dockSnap.themes.find(t=>t.id===task.theme);
  const style=theme?.style?.trim();
  if(!style || (style===task.style?.trim()&&themeLayout(theme)===themeLayout(task)))return null;
  return {mode:!hasReference?'off':task.explicitMode?task.mode:matchModeFor(style)};
}
function matchCandidates(items,descriptions={}) {
  return items.map(app => ({
    ...app, key:String(app.id), aliases:app.aliases || [],
    description:descriptions[app.id]?.trim() || app.description || 'Windows 应用「'+app.title+'」，保留原图标中具有辨识度的视觉特征。',
    logo:app.image || app.master ? {sha256:app.image || app.master, source:app.image?'Windows 原图':'Dock 当前图标'} : null
  }));
}
// Count only the requested themes and only saved artwork. A picked draft
// or another theme's applied image must not hide an unfinished item.
function matchDesignGaps(suggestions,themes,queue) {
  const sets=themes.map(t=>new Set(t.items));
  const gaps=new Map();
  for(const app of suggestions) {
    app.missing=sets.reduce((n,set)=>n+Number(!set.has(app.id)),0);
    if(app.missing)gaps.set(app.id,app);
  }
  const next=queue ? queue.map(entry=>gaps.get(entry.item)).find(Boolean) : gaps.values().next().value;
  return {count:gaps.size,next};
}
function matchCopy(job) {
  return job && JSON.parse(JSON.stringify(job));
}
// A tray entry can inherit in one theme and require artwork in another.
// Use the same subset for the cost notice and the worker queue.
function initialMatchQueue(plan) {
  return plan.filter(task=>!task.matched);
}
function confirmMatch(name,plan,asset) {
  const uploads = asset && plan.some(t => !['palette','off'].includes(t.mode));
  return acceptDockCost('本次为「'+name+'」调用图像服务 '+plan.length+' 次，预计生成 '+plan.length*3+' 个候选。'+
    '\n将发送应用名称、说明和主题提示词。'+(uploads?'':'本次不发送参考图。'));
}
async function matchUpload(data) {
  if (typeof data !== 'string' || !/^data:image\/(?:png|jpeg|webp);base64,/i.test(data) || data.length > 5600000)
    throw Error('请选择不超过 4 MB 的 PNG、JPEG 或 WebP 图片');
  const img = new Image();
  img.src = data;
  await img.decode();
  const canvas = document.createElement('canvas');
  const scale = Math.min(1, 1024/Math.max(img.naturalWidth,img.naturalHeight));
  canvas.width = Math.max(1,Math.round(img.naturalWidth*scale));
  canvas.height = Math.max(1,Math.round(img.naturalHeight*scale));
  canvas.getContext('2d').drawImage(img,0,0,canvas.width,canvas.height);
  return (await dockCall('stageIcon',{png:canvas.toDataURL('image/png')})).image;
}
async function dockMatch(op,data={}) {
  if (op === 'List') {
    const {items,themes,workers,descriptions} = await dockCall('list');
    const sets = themes.map(theme=>({...theme,style:theme.style||'',logoMode:matchModeFor(theme.style)}));
    const job=matchCopy(recoverMatch(data.ticket));
    if(job)for(const task of job.plan)task.refresh=matchRefresh(task,job.hasReference);
    return {items, themes:sets, workers, suggestions:matchCandidates(items,descriptions), job};
  }
  if (op === 'Start') {
    const {items,themes} = await dockCall('list');
    const matches = matchAppRows(items,data.name,data.item);
    if (matches.length !== 1) throw Error('请从补图清单选择一个本机应用。');
    const app = matches[0], description = data.description?.trim() || '', libraryOnly = data.libraryOnly===true;
    if (!data.themes?.length || new Set(data.themes).size!==data.themes.length) throw Error('请至少选择一套主题。');
    const plan = data.themes.map(theme => {
      const row = themes.find(t => t.id===theme);
      if (!row) throw Error('找不到这套主题，请重新选择。');
      if (row.items.includes(app.id)) throw Error('「'+row.name+'」已包含这个图标。');
      const hit=trayMatch(row,app.id);
      if (!hit && !libraryOnly && !row.style?.trim()) throw Error('请先保存主题及提示词。');
      const task={theme,title:row.name,style:row.style,basePrompt:row.basePrompt,matched:!!hit};
      if (hit && !hit.status) {
        task.library=hit.asset;
        task.automatic=true;
      }
      return task;
    });
    const queue=libraryOnly?[]:initialMatchQueue(plan);
    if ((!description && queue.length) || description.length>300) throw Error('请填写 300 字以内的图标功能。');
    let asset = '';
    if (!libraryOnly && data.logo) {
      const source = items.find(item => String(item.id)===data.logo.key);
      if (!source || !data.logo.sha256 || ![source.image,source.master].includes(data.logo.sha256))
        throw Error('本机参考图已变更，请重新选择。');
      asset = data.logo.sha256;
    } else if (queue.length && data.reference) asset = await matchUpload(data.reference);
    for(const task of plan){
      const mode = asset ? data.logoModes?.[task.theme] || matchModeFor(task.style) : 'off';
      if (!Object.hasOwn(referenceStrategies,mode)) throw Error('参考方式无效。');
      task.mode=mode;
      task.explicitMode=!!(asset&&data.logoModes?.[task.theme]);
    }
    if (queue.length) {
      if (!confirmMatch(app.title,queue,asset)) throw Error('已取消生成。');
      queue.forEach(task=>confirmedMatchTasks.add(task));
    }
    const job = {ticket:crypto.randomUUID(),item:app.id,name:app.title,description,
      logo:libraryOnly?undefined:data.logo,asset,hasReference:!!asset,plan,libraryOnly};
    rememberMatch(job);
    return matchCopy(job);
  }
  const job = recoverMatch(data.ticket);
  if (op==='Discard') { if (job) rememberMatch(null); return {}; }
  if (!job) throw Error('本次匹配已结束，请重新开始。');
  if (op==='Generate') {
    if (job.libraryOnly) throw Error('本次仅从主题图库选图。');
    const task = job.plan.find(t => t.theme===data.theme);
    if (!task || data.replace!==task.file) throw Error('候选已更新，请刷新后重试。');
    if (task.matched && !data.manual) throw Error('已匹配对应软件，若需要新候选请手动生成。');
    const src=dockTheme(task.theme),style=src.style?.trim(),basePrompt=themeLayout(src);
    if(!style)throw Error('请先保存主题及提示词。');
    const mode = data.logoMode || matchRefresh(task,job.hasReference)?.mode || task.mode;
    const explicitMode=!!(job.hasReference&&(data.logoMode||task.explicitMode));
    if (!Object.hasOwn(referenceStrategies,mode)) throw Error('参考方式无效。');
    if (!confirmedMatchTasks.delete(task) && !confirmMatch(job.name,[{mode}],job.asset)) throw Error('已取消生成。');
    const {file,options} = await dockCall('make',{id:job.item,theme:task.theme,title:job.name,style,description:job.description,
      mode,asset:mode==='off'?'':job.asset});
    if (recoverMatch(job.ticket)!==job) throw Error('匹配已结束。');
    if (!file || options?.length!==3 || !options.every(Boolean)) throw Error('没有收到三枚完整候选。');
    Object.assign(task,{file,options,mode,style,basePrompt,explicitMode});
    delete task.library;
    delete task.automatic;
    rememberMatch(job);
    return {file,mode,style,basePrompt,explicitMode};
  }
  if (op==='Save') {
    const choices=data.choices;
    if (!choices?.length || new Set(choices.map(c=>c.theme)).size!==choices.length)
      throw Error('请为每套主题选择一个候选。');
    const {items}=await dockCall('list');
    if (!items.some(app=>app.id===job.item && app.title===job.name))
      throw Error('本机应用清单已变化，请重新匹配。');
    // Prepare all rows against their latest version before changing any set.
    // An interrupted multi-save can resume without overwriting a newer icon.
    const updates = await Promise.all(choices.map(async ({theme,file,index,library,automatic})=>{
      const task=job.plan.find(t=>t.theme===theme);
      if (!task || (file && file!==task.file)) throw Error('候选图与主题不匹配。');
      let image;
      if (library!==undefined) {
        if (automatic) {
          const hit=trayMatch(dockTheme(theme),job.item);
          if(!hit||hit.status||hit.asset!==library)throw Error('自动匹配已变更，请重新选择。');
        }
        if (index!==undefined || !themeAssets(dockTheme(theme)).has(library))
          throw Error('所选图片已不在本主题图库，请重新选择。');
        image=library;
      } else {
        if (!file || ![0,1,2].includes(index)) throw Error('候选图与主题不匹配。');
        image=task.options[index];
      }
      const {icons,details,name,style,version}=await dockCall('openTheme',{theme});
      if (icons[job.item] && icons[job.item]!==image) throw Error('「'+name+'」已有其他图标，请重新载入。');
      const rows=Object.fromEntries(Object.entries(icons).map(([id,image])=>
        [id,{image,description:details?.[id]?.description || '',file:details?.[id]?.file}]));
      // Keep this row's own candidates, even when reusing a different design.
      rows[job.item]={image,description:job.description,
        file:task.file||supplementList(dockTheme(theme))[job.item]?.file||null};
      return {edit:icons[job.item]!==image && {theme,version,name,style,rows},
        result:{theme,name,count:Object.keys(rows).length,image}};
    }));
    const results=[];
    for (const {edit,result} of updates) {
      try {
        if (edit) {
          const saved=await dockCall('editTheme',edit);
          result.items=Object.keys(saved.icons).map(Number);
          result.count=result.items.length;
        }
      }
      catch(error){throw Error('已完成 '+results.length+' 套。「'+result.name+'」保存失败，当前候选已保留。'+error.message);}
      results.push(result);
    }
    rememberMatch(null);
    return {item:job.item,results};
  }
  throw Error('无法识别的匹配操作。');
}

// Preserve form controls across navigation without resending generation requests.
const matchPages = new Map();

async function openMatchPage(scope, prefill = {}) {
  scope = 'dock';
  const host = page('图标生成', 'sunpanel');
  if (!matchPages.has(scope)) matchPages.set(scope, createMatchPage(scope));
  const workspace = matchPages.get(scope);
  host.append(workspace.root);
  await workspace.open(prefill);
}

function createMatchPage(scope) {
  const root = el('section', undefined, 'panel match-workspace');
  const call = (op, data) => request('/'+scope+'/match'+op, data);
  const storageKey = 'studio-match-'+scope;
  const message = el('output', undefined, 'match-message');
  message.setAttribute('role', 'status');
  function notify(text = '', error = false) {
    message.textContent = text;
    message.classList.toggle('match-error', error);
  }
  function readCache() {
    try { return JSON.parse(sessionStorage.getItem(storageKey)) || {}; } catch { return {}; }
  }
  function persist() {
    try {
      if (!job) sessionStorage.removeItem(storageKey);
      else sessionStorage.setItem(storageKey, JSON.stringify({
        ticket:job.ticket,
        choices:job.plan.map(({theme, file, index, library, automatic, skip, nextMode}) => ({theme, file, index, library, automatic, skip, nextMode}))
      }));
    } catch { /* Restricted browser storage still supports in-page navigation. */ }
  }
  function image(id) {
    const img = el('img');
    img.src = '/'+scope+'-asset/'+id;
    img.alt = '';
    img.loading = 'lazy';
    return img;
  }
  function field(label, control, placeholder, limit) {
    const wrapper = el('label', undefined, 'match-field');
    control.placeholder = placeholder;
    control.required = true;
    control.maxLength = limit;
    wrapper.append(el('span', label), control);
    return wrapper;
  }

  let job, reference, catalog, selectedItem, refreshId = 0, pending = false;
  const form = el('form', undefined, 'match-setup');
  const inputs = el('div', undefined, 'match-inputs');
  const title = el('input'), description = el('textarea');
  title.autocomplete = 'off';
  description.rows = 3;
  inputs.append(el('h2', '图标信息'),
    field('图标名称', title, '输入 Windows 应用名称或别名', 80),
    field('图标功能', description, '例如 归档、检索和编辑本地照片', 300));

  const upload = el('input'), pick = button('选择图片', () => upload.click());
  const clear = button('移除', () => {
    resetFile();
    suppressed = suggestedApp()?.key;
    syncLogo();
  }, 'inline-link');
  const referenceRow = el('div', undefined, 'match-upload');
  const optional = el('div', undefined, 'match-field match-reference');
  const refHeading = el('div',undefined,'match-ref-head');
  const preview = el('div',undefined,'match-preview');
  const credit = el('div'), fileNote = el('small', undefined, 'muted');
  const automatic = el('input'), autoLabel = el('label','自动匹配 Logo');
  const browseLogos = button('Logo 参考库', showLogos);
  const restore = button('用推荐 Logo', () => {
    const app = suggestedApp();
    if (app?.logo) setLogo(app, true);
  }, 'inline-link');
  upload.type = 'file';
  upload.accept = 'image/png,image/jpeg,image/webp';
  upload.hidden = preview.hidden = restore.hidden = true;
  preview.setAttribute('aria-live','polite');
  refHeading.append(el('span','参考图（可选）'));
  referenceRow.append(upload,pick);
  if (scope === 'dock') {
    automatic.type = 'checkbox';
    automatic.checked = true;
    try { automatic.checked = localStorage.getItem('studio-dock-auto-logo') !== 'off'; } catch {}
    autoLabel.prepend(automatic);
    refHeading.append(autoLabel);
    referenceRow.prepend(browseLogos);
    referenceRow.append(restore);
    automatic.onchange = () => {
      try { localStorage.setItem('studio-dock-auto-logo',automatic.checked?'on':'off'); } catch {}
      suppressed = null;
      syncLogo();
    };
  }
  optional.append(refHeading,preview,referenceRow,fileNote);
  inputs.append(optional);

  let selectedLogo, manualLogo = false, suppressed, logoLoading = false, previewId = 0;
  const logoUrl = app => '/dock-asset/'+app.logo.sha256;
  function resetFile() {
    ++previewId;
    reference = selectedLogo = suppressed = null;
    manualLogo = logoLoading = false;
    upload.value = '';
    preview.replaceChildren();
    preview.hidden = true;
    pick.textContent = '选择图片';
  }
  function updateNote() {
    const app = suggestedApp();
    restore.hidden = !app?.logo || app.key === selectedLogo?.key;
    fileNote.textContent = selectedLogo ? '可为每套主题调整参考方式。仅取配色或不用 Logo 时，不发送原图。'
      : scope==='dock' && automatic.checked && title.value.trim() && !app?.logo && !reference
        ? '未匹配到 Logo。可从库中选择、上传图片或直接按文字生成。'
        : 'PNG、JPEG 或 WebP，最大 4 MB';
  }
  function setLogo(app, manual) {
    resetFile();
    selectedLogo = app;
    manualLogo = manual;
    logoLoading = true;
    const id = previewId;
    const thumb = el('img');
    thumb.alt = app.title+' Logo';
    credit.replaceChildren(el('strong',app.title),el('small',app.logo.source,'muted'));
    preview.replaceChildren(thumb,credit,clear);
    preview.hidden = false;
    thumb.onload = () => {
      if (id !== previewId) return;
      logoLoading = false;
      refreshSelection();
    };
    thumb.onerror = () => {
      if (id !== previewId) return;
      resetFile();
      suppressed = suggestedApp()?.key;
      updateNote();
      notify('Logo 加载失败。可重新选择、上传图片或按文字生成。',true);
      refreshSelection();
    };
    thumb.src = logoUrl(app);
    updateNote();
    refreshSelection();
  }
  function syncLogo() {
    const app = suggestedApp();
    if (suppressed && app && app.key !== suppressed) suppressed = null;
    if (!reference && !manualLogo) {
      const target = automatic.checked && app?.logo && app.key!==suppressed ? app : null;
      if (target && target.key !== selectedLogo?.key) setLogo(target,false);
      else if (!target && selectedLogo) resetFile();
    }
    updateNote();
    refreshSelection();
  }
  function showLogos() {
    const content = dialog('Logo 参考库');
    const search = el('input'), filter = el('select');
    const tools = el('div',undefined,'match-logo-tools'), count = el('small',undefined,'muted');
    const grid = el('div',undefined,'match-logo-grid sunny-scroll-area');
    const logos = suggestions.filter(app=>app.logo).flatMap(app=>
      app.master && app.master!==app.logo.sha256
        ? [app,{...app,logo:{sha256:app.master,source:'Dock 当前图标'}}] : [app]);
    search.type = 'search';
    search.placeholder = '搜索名称或别名';
    search.setAttribute('aria-label','搜索 Logo');
    filter.setAttribute('aria-label','Logo 来源');
    for (const [label,value] of [['全部来源',''],['Windows 原图','Windows 原图'],['Dock 当前图标','Dock 当前图标']]) filter.add(new Option(label,value));
    count.setAttribute('role','status');
    tools.append(search,filter);
    content.append(tools,count,grid);
    function render() {
      const query = sameName(search.value);
      const shown = logos.filter(a=>(!filter.value || a.logo.source===filter.value) &&
        a.names.some(n=>n.includes(query)));
      const fill = !title.value.trim();
      count.textContent = '共 '+shown.length+' 枚 · '+(fill?'选择后填入应用和参考图':'选择后只替换参考图');
      grid.replaceChildren();
      for (const app of shown) {
        const item = button('', () => {
          if (fill) {
            selectedItem = app.id;
            title.value = app.title;
            syncDescription();
          }
          setLogo(app,true);
          notify();
          $('sheet').close();
        },'match-logo-item');
        const img = el('img');
        img.loading = 'lazy';
        img.alt = '';
        img.src = logoUrl(app);
        item.setAttribute('aria-label','使用 '+app.title+' Logo');
        item.setAttribute('aria-pressed',String(app.key===selectedLogo?.key && app.logo.sha256===selectedLogo?.logo.sha256));
        item.append(img,el('strong',app.title),el('small',app.logo.source,'muted'));
        grid.append(item);
      }
      if (!shown.length) grid.append(el('p','没有找到匹配的 Logo，可更换关键词或手动上传。','muted'));
      grid.scrollTop = 0;
    }
    search.oninput = filter.onchange = render;
    render();
    search.focus();
  }
  upload.onchange = async () => {
    const file = upload.files[0];
    if (!file) return;
    pending = true;
    form.inert = true;
    refreshSelection();
    try {
      if (!['image/png','image/jpeg','image/webp'].includes(file.type) || file.size > 4 * 1024 * 1024) {
        throw Error('请选择不超过 4 MB 的 PNG、JPEG 或 WebP 图片');
      }
      const data = await new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onerror = () => reject(Error('读取图片失败'));
        reader.onload = () => resolve(reader.result);
        reader.readAsDataURL(file);
      });
      const probe = new Image();
      probe.src = data;
      probe.alt = '参考图预览';
      await probe.decode().catch(() => { throw Error('无法识别这张图片，请重新选择'); });
      resetFile();
      reference = data;
      credit.replaceChildren(el('strong',file.name),el('small','手动上传','muted'));
      preview.replaceChildren(probe,credit,clear);
      preview.hidden = false;
      pick.textContent = '更换图片';
      updateNote();
      notify();
    } catch (error) {
      upload.value = '';
      notify(error.message, true);
    } finally {
      pending = form.inert = false;
      refreshSelection();
    }
  };

  const strategies = referenceStrategies;
  const modes = new Map();
  const targets = el('div', undefined, 'match-targets'), heading = el('header');
  const all = button('全选', () => {
    const enabled = rows.filter(row => !row.check.disabled);
    const select = !enabled.every(row => row.check.checked);
    for (const row of enabled) row.wanted = select;
    refreshSelection();
  }, 'inline-link');
  const list = el('div', undefined, 'match-list sunny-scroll-area');
  const hint = el('p', undefined, 'muted');
  heading.append(el('h2', '选择主题'), all);
  targets.append(heading, hint, list);
  const footer = el('footer', undefined, 'match-actions'), total = el('span', undefined, 'muted');
  const start = el('button', '生成候选', 'btn primary');
  start.type = 'submit';
  const reuse = button('从主题选图',()=>beginMatch(true));
  reuse.title = '直接使用每套主题已有的图片，不调用图像服务';
  footer.append(total, reuse, start);
  form.append(inputs, targets, footer);
  let rows = [];

  const sameName = matchAppName;
  function suggestedApp() {
    const matches = matchAppRows(suggestions,title.value,selectedItem);
    return matches.length === 1 ? matches[0] : undefined;
  }
  function refreshSelection() {
    const name = sameName(title.value);
    const matches = matchAppRows(catalog.items,title.value,selectedItem);
    const item=matches.length===1?matches[0]:null;
    const isTray=item?.kind==='tray'||item?.kind==='hidden';
    let available = 0, selected = 0, needsStyle = false, generateCount = 0;
    for (const {check, summary, theme, wanted, mode} of rows) {
      const reason = matches.length > 1 ? '请先区分同名应用'
        : theme.items.includes(matches[0]?.id) ? '已包含此图标' : '';
      const hit=item&&trayMatch(theme,item.id);
      mode.hidden = !(selectedLogo || reference) || !!reason || !!hit || !theme.style.trim();
      mode.disabled = pending || mode.hidden;
      check.checked = !reason && wanted;
      check.disabled = !!reason || pending;
      summary.textContent = reason || (hit ? (hit.status?'状态图标，需确认沿用 ':'自动沿用 ')+hit.name :
        isTray ? '未匹配，请从本主题选图' : !theme.style.trim() ? '仅可从本主题选图' : theme.items.length+' 个图标');
      if (!reason) available++;
      if (check.checked) {
        selected++;
        if (!hit) {
          generateCount++;
          if(!theme.style.trim()) needsStyle=true;
        }
      }
    }
    all.disabled = pending || !available;
    all.textContent = selected && selected === available ? '取消全选' : '全选';
    reuse.disabled = pending || !selected || matches.length!==1;
    start.disabled = reuse.disabled || (logoLoading && generateCount>0) || needsStyle;
    start.textContent=selected&&!generateCount?'查看匹配结果':isTray&&selected?'生成未匹配项':'生成候选';
    description.required=!!generateCount;
    total.textContent = selected ? `已选 ${selected} 套主题`+(needsStyle?' · 生成前请先保存提示词':
      generateCount?` · 可生成 ${generateCount*3} 个候选`:' · 无需生成') : '请选择要补充图标的主题';
    hint.textContent = name && !matches.length ? '未找到本机应用，请从补图清单选择。' :
      matches.length>1 ? '有同名应用，请从补图清单选择。' : !available ? '当前没有可补充的主题。' :
      isTray ? '托盘优先沿用本主题的软件图标。未匹配的可手动选图，状态图标需确认后才会替换。' :
      '可直接复用主题中的图片，也可按各主题的提示词生成候选。';
    updateSuggestions();
  }
  // Recommendations describe applications. They never create placeholder icons
  // or change the contents of a theme until a candidate has been saved.
  const suggest = el('div', undefined, 'match-suggest');
  const custom = button('手动匹配', () => {
    if ((reference || manualLogo || (description.value && description.value !== suggestedText)) &&
        !confirm('清空当前表单，重新匹配应用？')) return;
    selectedItem = undefined;
    title.value = description.value = suggestedText = '';
    resetFile();
    syncLogo();
    notify();
    title.focus();
  });
  const browse = button('补图清单', showSuggestions);
  const advance = button('', () => useSuggestion(nextSuggestion), 'inline-link');
  const progress = el('small', undefined, 'muted');
  let suggestions = [], nextSuggestion, suggestedText = '', designQueue, targetName = '';
  if (scope === 'dock') {
    suggest.append(button('批量补图',()=>matchIcon({theme:rows.find(r=>r.wanted)?.theme.id})),custom,browse,advance,progress);
    inputs.firstElementChild.after(suggest);
  }
  function syncDescription() {
    const found = suggestedApp();
    if (!description.value || description.value === suggestedText) {
      suggestedText = found?.description || '';
      description.value = suggestedText;
    }
  }
  function prepareSuggestions() {
    const notes=new Map(designQueue?.map(entry=>[entry.item,entry.description]));
    const categories={app:'应用',tray:'托盘',hidden:'隐藏托盘',system:'系统按钮'};
    suggestions = (catalog.suggestions || []).map(app => {
      let description=notes.get(app.id);
      if(description==null)try{description=localStorage.getItem('icon-description:dock:'+app.id)?.trim()}catch{}
      return {...app,description:description||app.description,category:categories[app.kind]||'应用',
        names:[app.title,...app.aliases].map(sameName)};
    });
  }
  function updateSuggestions() {
    const wanted=rows.filter(r=>r.wanted);
    const themes=(wanted.length?wanted:rows).map(r=>r.theme);
    const gaps=matchDesignGaps(suggestions,themes,designQueue);
    nextSuggestion = gaps.next;
    targetName=themes.length===1?'「'+themes[0].name+'」':themes.length+' 套主题';
    suggest.hidden = !suggestions.length || !themes.length;
    progress.textContent = targetName+' · 已设计 '+(suggestions.length-gaps.count)+' / '+suggestions.length+' · 未设计 '+gaps.count;
    advance.hidden = !nextSuggestion || selectedItem===nextSuggestion.id;
    if (nextSuggestion) advance.textContent = '填入 '+nextSuggestion.title;
  }
  function useSuggestion(app) {
    if (!app || pending) return;
    const same = suggestedApp() === app;
    if ((!same && (reference || manualLogo) || description.value && description.value !== suggestedText && description.value !== app.description)
        && !confirm('使用清单中的名称和说明？切换应用会移除已选的参考图。')) return;
    if (!same) resetFile();
    selectedItem = app.id;
    title.value = app.title;
    description.value = suggestedText = app.description;
    syncLogo();
    notify();
    if ($('sheet').open) $('sheet').close();
    description.focus({preventScroll:true});
  }
  function showSuggestions() {
    const content = dialog(targetName+' · 补图清单');
    const filters = el('div', undefined, 'match-filters');
    const search = el('input'), batch = el('select'), status = el('select');
    search.type = 'search';
    search.placeholder = '搜索本机应用、别名或功能';
    search.setAttribute('aria-label',search.placeholder);
    batch.setAttribute('aria-label','图标类型');
    status.setAttribute('aria-label','覆盖情况');
    for (const [value,name] of [['','全部应用'],['original','Windows 原图'],['custom','已替换图标']]) {
      batch.add(new Option(name,value));
    }
    status.add(new Option('未设计图标','missing'));
    status.add(new Option('全部','all'));
    status.add(new Option('已设计','done'));
    const count = el('small', undefined, 'muted'), choices = el('div', undefined, 'match-recipes sunny-scroll-area');
    count.setAttribute('role','status');
    filters.append(search,batch,status);
    content.append(filters,count,choices);
    function filter() {
      const q = sameName(search.value);
      const shown = suggestions.filter(app =>
        (!batch.value || (batch.value==='custom' ? !!app.master : !app.master)) &&
        (status.value === 'all' || Boolean(app.missing) === (status.value === 'missing')) &&
        (!q || app.names.some(n=>n.includes(q)) || app.tags?.some(tag=>sameName(tag).includes(q)) ||
          sameName(app.description+app.category).includes(q)));
      count.textContent = '显示 '+shown.length+' 项 · 已设计 '+
        suggestions.filter(app=>!app.missing).length+' / '+suggestions.length;
      choices.replaceChildren();
      for (const app of shown) {
        const pick = button('', () => useSuggestion(app), 'match-recipe');
        pick.setAttribute('aria-label','填入图标 '+app.title);
        const icon=app.image||app.master;
        if(icon)pick.append(image(icon));
        pick.append(el('strong',app.title),
          el('small',app.missing ? (app.missing===1?'未设计':'缺 '+app.missing+' 套') : '已设计'),
          el('span',app.category+' · '+(app.aliases.length ? app.aliases.join(' · ') : app.description)));
        choices.append(pick);
      }
      if (!shown.length) choices.append(el('p','没有符合条件的图标，请更换关键词或筛选范围。','muted'));
      choices.scrollTop = 0;
    }
    search.oninput = batch.onchange = status.onchange = filter;
    filter();
    search.focus();
  }
  title.oninput = () => { selectedItem = undefined; syncDescription(); syncLogo(); };
  function setup(prefill = {}) {
    const selected = new Set(rows.filter(r => r.wanted).map(r => r.theme.id));
    const first = !rows.length;
    const requested = prefill.themes?.map(Number) || (prefill.theme ? [Number(prefill.theme)] : null);
    const previousItem=selectedItem;
    if(requested||prefill.name||prefill.item)designQueue=prefill.queue;
    if(prefill.gaps){
      selectedItem=undefined;
      title.value=description.value=suggestedText='';
      resetFile();
    }
    if (prefill.name || prefill.item) {
      selectedItem = Number(prefill.item) || undefined;
      const match = catalog.items.find(app=>app.id===selectedItem);
      if (match) prefill = {...prefill,name:match.title};
    }
    if (prefill.name && (prefill.name !== title.value || previousItem!==selectedItem || prefill.queue)) {
      title.value = prefill.name;
      description.value = suggestedText = prefill.description || '';
      resetFile();
    } else if (prefill.description) description.value = prefill.description;
    prepareSuggestions();
    syncDescription();
    if (!catalog.themes.length) {
      const blank = el('div', undefined, 'blank');
      blank.append(el('h2', '还没有可匹配的主题'), el('p', '先生成并保存整套主题，再来补充新图标。'),
        button('查看我的主题', () => $('gallery').click()));
      root.replaceChildren(blank);
      return;
    }
    root.replaceChildren(form, message);
    list.replaceChildren();
    rows = catalog.themes.map(theme => {
      const row = el('div', undefined, 'match-option'), check = el('input'), text = el('span');
      const choice = el('label',undefined,'match-theme');
      const mode = strategySelect(theme.name,modes.get(theme.id) || theme.logoMode || 'motif');
      mode.onchange = () => {
        modes.set(theme.id,mode.value);
        entry.wanted = true;
        refreshSelection();
      };
      check.type = 'checkbox';
      check.setAttribute('aria-label', theme.name);
      const summary = el('small', undefined, 'muted');
      const entry = {check, theme, summary, mode, wanted:requested ? requested.includes(theme.id) : selected.has(theme.id)};
      check.onchange = () => { entry.wanted = check.checked; refreshSelection(); };
      text.append(el('strong', theme.name), summary);
      choice.title = theme.style;
      choice.append(check, text, ...theme.preview.map(image));
      row.append(choice,mode);
      list.append(row);
      return entry;
    });
    syncLogo();
    if (!requested && (first || !rows.some(r=>r.wanted))) {
      const row = rows.find(r => !r.check.disabled && r.theme.style.trim())||rows.find(r => !r.check.disabled);
      if (row) row.wanted = true;
      refreshSelection();
    }
  }

  const results = el('div', undefined, 'match-results'), summary = el('header');
  const resultName = el('h2'), details = el('p', undefined, 'muted'), caption = el('div');
  caption.append(resultName, details);
  const back = button('返回修改', async () => {
    if (!job.libraryOnly && !confirm('结束本次匹配并返回修改？尚未保存的候选将不再显示。')) return;
    back.disabled = true;
    try {
      await call('Discard', {ticket:job.ticket});
      const previous = job;
      selectedItem = previous.item;
      for (const task of previous.plan) if (task.nextMode||task.explicitMode) modes.set(task.theme,task.nextMode || task.mode);
      job = null;
      persist();
      notify();
      setup();
      if (previous.logo) {
        const app = suggestions.find(a=>a.key===previous.logo.key);
        if (app && app.master===previous.logo.sha256) setLogo({...app,logo:{sha256:app.master,source:'Dock 当前图标'}},true);
        else if (app?.logo?.sha256===previous.logo.sha256) setLogo(app,true);
      } else if (!reference) {
        resetFile();
        suppressed = suggestedApp()?.key;
        syncLogo();
        if (previous.hasReference) notify('请重新选择之前上传的参考图。');
      }
    } catch (error) { notify(error.message, true); }
    finally { back.disabled = false; }
  });
  summary.append(caption, back);
  const resultRows = el('div'), actions = el('footer', undefined, 'match-actions');
  const selectedCount = el('span', undefined, 'muted');
  selectedCount.setAttribute('role', 'status');
  const save = button('添加到主题', saveChoices, 'btn primary');
  actions.append(selectedCount, save);
  results.append(summary, resultRows, actions);
  function selectionStatus() {
    const active = job.plan.filter(t => !t.skip);
    const picked = active.filter(t => t.index !== undefined || t.library);
    const remaining = job.plan.filter(t => t.busy || t.queued).length;
    back.disabled = !!remaining;
    selectedCount.textContent = (remaining ? `正在生成 ${remaining} 套 · ` : '')+`已选择 ${picked.length} / ${active.length} 套`;
    save.disabled = !!remaining || !active.length || picked.length !== active.length;
    save.textContent = active.length ? '添加到 '+active.length+' 套主题' : '添加到主题';
  }
  function paintTask(task) {
    const {row, theme, title} = task;
    const src=dockSnap.themes.find(t=>t.id===theme);
    const hit=src&&trayMatch(src,job.item);
    if(task.automatic&&(!hit||hit.status||hit.asset!==task.library)){
      delete task.library;
      delete task.automatic;
    }
    task.refresh=matchRefresh(task,job.hasReference);
    const label = el('label'), use = el('input');
    use.type = 'checkbox';
    use.checked = !task.skip;
    use.onchange = () => {
      task.skip = !use.checked;
      row.classList.toggle('match-skipped', task.skip);
      selectionStatus();
      persist();
    };
    row.classList.toggle('match-skipped', !!task.skip);
    const caption = el('span');
    caption.append(el('strong', title));
    if(task.file&&task.refresh)caption.append(el('small','旧提示词 · 可保留或重新生成','muted'));
    label.append(use, caption);
    const picks = el('div', undefined, 'match-options');
    picks.setAttribute('role', 'group');
    picks.setAttribute('aria-label', title+' 的候选图标');
    const retry = button(task.busy ? '正在生成…' : task.refresh ? '按新提示词生成' : task.file ? '重新生成' : task.error ? '重试' : task.matched ? '单独生成' : '继续生成', () => {
      runTask(task,true);
    });
    retry.disabled = !!(task.busy || task.queued);
    const controls = el('div',undefined,'match-retry');
    function chooseLibrary({asset}){
      task.library=asset;
      task.skip=false;
      task.error='';
      delete task.index;
      delete task.automatic;
      paintTask(task);
      selectionStatus();
      persist();
    }
    const fromTheme = themePickButton(job.name,()=>openThemeLibrary({
      themeId:theme,title:job.name,selected:task.library,onPick:chooseLibrary
    }));
    fromTheme.setAttribute('aria-label','从「'+title+'」为「'+job.name+'」选择图标');
    fromTheme.disabled=retry.disabled;
    controls.append(fromTheme);
    if (job.hasReference && task.mode) {
      const fallback = task.refresh?.mode || task.mode;
      const select = strategySelect(title,task.nextMode || fallback);
      const changed = el('small','重做用','muted'), next = el('span');
      changed.append(next);
      if (task.file) {
        const current = el('small','当前候选 · ','muted');
        current.append(el('span',strategies[task.mode]));
        caption.append(current,changed);
      }
      function updateMode() {
        changed.hidden = select.value===task.mode;
        next.textContent = '「'+strategies[select.value]+'」';
        retry.classList.toggle('primary',!changed.hidden && !retry.disabled);
      }
      select.disabled = retry.disabled;
      select.onchange = () => {
          task.nextMode = select.value;
        updateMode();
        persist();
      };
      updateMode();
      controls.append(select);
    }
    if (!job.libraryOnly&&src?.style?.trim()) controls.append(retry);
    if (task.file) {
      for (let i = 0; i < 3; i++) {
        const option = button('', () => {
          task.index = i;
          delete task.library;
          delete task.automatic;
          task.skip = false;
          paintTask(task);
          selectionStatus();
          persist();
        }, 'match-candidate');
        option.disabled = retry.disabled;
        option.setAttribute('aria-pressed', String(task.index === i));
        option.setAttribute('aria-label', title+' 候选 '+(i+1));
        const icon = el('img');
        icon.alt = '';
        icon.src = '/'+scope+'-draft/'+task.file;
        icon.style.objectPosition = ['left','center','right'][i];
        option.append(icon);
        picks.append(option);
      }
    } else if (task.busy || task.queued) {
      picks.append(el('span', task.busy ? '正在生成…' : '等待生成…', 'muted'));
    } else if (!task.library && hit) {
      caption.append(el('small',hit.status?'状态图标，替换后可能看不到状态变化':'可沿用 '+hit.name,'muted'));
      const useApp=button('沿用软件图标',()=>chooseLibrary(hit));
      useApp.title='沿用「'+hit.name+'」';
      controls.prepend(useApp);
      const preview=button('',()=>chooseLibrary(hit),'match-candidate match-library-preview');
      preview.title=useApp.title;
      preview.setAttribute('aria-label',useApp.title);
      preview.append(image(hit.asset));
      picks.classList.add('match-only-library');
      picks.append(preview);
    } else if (!task.error && !task.library) picks.append(el('span',job.libraryOnly||task.matched?'从本主题的图库中选择一枚图标':'上次请求未完成','muted'));
    if (task.library) {
      const entry=src&&themeAssets(src).get(task.library);
      if (entry) {
        picks.classList.add(task.file?'match-with-library':'match-only-library');
        const option=button('',()=>{
          delete task.library;
          delete task.automatic;
          paintTask(task);
          selectionStatus();
          persist();
        },'match-candidate match-library-preview');
        option.disabled=retry.disabled;
        option.setAttribute('aria-pressed','true');
        option.setAttribute('aria-label','取消使用图库中的「'+entry.name+'」');
        option.title='来自本主题 · '+entry.name+'（点击取消）';
        option.append(image(task.library));
        picks.append(option);
        caption.append(el('small',task.automatic?'自动沿用 · '+hit.name:'本主题 · '+entry.name,'muted'));
      } else {
        delete task.library;
        caption.append(el('small','图库已更新，请重新选择','match-error'));
      }
    }
    row.replaceChildren(label, picks, controls);
    if (task.error) {
      const feedback = el('p', task.error, 'match-error');
      feedback.setAttribute('role', 'alert');
      if (/API (Key|密钥)|配置.*图像服务/i.test(task.error)) {
        feedback.append(' ', button('配置图片服务', configureImages, 'inline-link'));
      }
      row.append(feedback);
    }
    row.dataset.theme = theme;
  }
  async function runTask(task,manual=false) {
    const current = job;
    task.busy = true;
    task.queued = false;
    task.error = '';
    paintTask(task);
    selectionStatus();
    try {
      const response = await call('Generate', {ticket:current.ticket, theme:task.theme, replace:task.file,
        logoMode:task.nextMode,manual});
      Object.assign(task,response);
      delete task.nextMode;
      delete task.refresh;
      delete task.index;
      delete task.library;
      delete task.automatic;
    } catch (error) { task.error = error.message; }
    finally {
      task.busy = false;
      if (job === current) {
        persist();
        paintTask(task);
        selectionStatus();
      }
    }
  }
  function showTasks(fresh) {
    const current = job;
    resultName.textContent = job.name;
    const attached = suggestions.find(a=>a.key===job.logo?.key);
    details.textContent = job.description + (attached ? ' · 参考 '+attached.title+' Logo' : job.hasReference ? ' · 已附参考图' : '');
    title.value = job.name;
    description.value = job.description;
    root.replaceChildren(results, message);
    resultRows.replaceChildren();
    const queue=fresh?initialMatchQueue(current.plan):[];
    for (const task of job.plan) {
      task.row = el('div', undefined, 'match-task');
      task.queued = queue.includes(task);
      paintTask(task);
      resultRows.append(task.row);
    }
    selectionStatus();
    notify((job.libraryOnly?'从每套主题的图库中选一枚图标，不会调用图像服务。':'每套主题选一个图标。')+'取消勾选可跳过该主题。'+
      (job.hasReference?'更改参考方式后，点击生成按钮只重做该套。仅取配色或不用 Logo 时不发送原图。':''));
    if (queue.length) {
      if (root.isConnected) root.scrollIntoView({block:'start'});
      async function worker() {
        dockJobs++;
        try {while (current === job && queue.length) await runTask(queue.shift());}
        finally {dockJobs--;}
      }
      for (let i = 0,n=Math.min(catalog.workers, queue.length); i<n; i++) void worker();
    }
  }
  async function saveChoices() {
    const choices = job.plan.filter(t => !t.skip).map(({theme, file, index, library, automatic}) => ({theme, file, index, library, automatic}));
    results.inert = true;
    save.disabled = true;
    notify('正在保存到主题…');
    try {
      const response = await call('Save', {ticket:job.ticket, choices});
      for(const result of response.results){
        const row=rows.find(r=>r.theme.id===result.theme);
        if(row)row.theme.items=result.items||[...new Set([...row.theme.items,response.item])];
      }
      updateSuggestions();
      const done = el('div', undefined, 'match-done');
      done.append(el('h2', '已将「'+job.name+'」添加到 '+response.results.length+' 套主题'));
      for (const item of response.results) {
        const line = el('div');
        line.append(image(item.image), el('strong', item.name), el('span', item.count+' 个图标', 'muted'));
        done.append(line);
      }
      const commands = el('footer', undefined, 'match-actions');
      commands.append(button('继续匹配', () => {designQueue=undefined;open().then(()=>title.focus()).catch(fail)}));
      if (nextSuggestion) commands.append(button('下一项待补图标', () => open({next:true}).catch(fail), 'btn primary'));
      commands.append(button('查看我的主题', () => $('gallery').click(), nextSuggestion ? 'mini-btn' : 'btn primary'));
      done.append(commands);
      root.replaceChildren(done);
      job = null;
      persist();
      selectedItem = undefined;
      title.value = description.value = '';
      resetFile();
      notify();
    } catch (error) {
      notify(error.message, true);
      selectionStatus();
    } finally { results.inert = false; }
  }
  form.onsubmit = async event => {
    event.preventDefault();
    await beginMatch(false);
  };
  async function beginMatch(libraryOnly) {
    if (pending || (libraryOnly ? reuse.disabled : start.disabled)) return;
    pending = true;
    form.inert = true;
    start.disabled = true;
    notify(libraryOnly?'正在读取本主题图库…':'正在准备生成…');
    try {
      const themes = rows.filter(r => r.check.checked).map(r => r.theme.id);
      const logo = selectedLogo ? {key:selectedLogo.key,sha256:selectedLogo.logo.sha256} : undefined;
      const logoModes = (logo || reference) && Object.fromEntries(rows.filter(r=>r.check.checked&&modes.has(r.theme.id)).map(r=>[r.theme.id,r.mode.value]));
      job = await call('Start', {item:selectedItem, name:title.value, description:description.value, themes, libraryOnly,
        ...(libraryOnly?{}:{reference,logo,logoModes})});
      persist();
      showTasks(!libraryOnly);
      if(libraryOnly && job.plan.length===1&&!job.plan[0].matched)job.plan[0].row.querySelector('.theme-pick-btn').click();
    } catch (error) { notify(error.message, true); }
    finally { pending = form.inert = false; refreshSelection(); }
  }

  async function open(prefill = {}) {
    if (job || pending) {
      if(job){
        for(const task of job.plan)paintTask(task);
        selectionStatus();
        catalog.themes=(await call('List')).themes;
      }
      if(prefill.gaps||prefill.item)notify('已有匹配任务，请先完成当前任务或返回修改。');
      return;
    }
    if((prefill.gaps||prefill.item||prefill.name) &&
       (reference||manualLogo||description.value && description.value!==suggestedText) &&
       !confirm('切换补图目标会清除当前未保存的说明和参考图。继续切换吗？'))return;
    const id = ++refreshId;
    const cached = readCache();
    root.replaceChildren(el('div', '正在读取主题…', 'blank'));
    try {
      const loading = await call('List', {ticket:cached.ticket});
      if (id !== refreshId) return;
      catalog = loading;
      notify();
      setup(catalog.job?{item:catalog.job.item,themes:catalog.job.plan.map(t=>t.theme),description:catalog.job.description}:prefill);
      if(prefill.gaps && !catalog.job && root.isConnected)showSuggestions();
      if (prefill.next && !catalog.job) {
        if (nextSuggestion) useSuggestion(nextSuggestion);
        else notify('清单中的图标都已补齐。');
      }
      if (catalog.job) {
        job = catalog.job;
        for (const task of job.plan) {
          const found = Array.isArray(cached.choices) && cached.choices.find(c => c.theme === task.theme && c.file === task.file);
          if (found) {
            task.skip = found.skip;
            delete task.library;
            task.automatic=!!found.automatic;
            if (found.library) task.library=found.library;
            else if (task.file && [0,1,2].includes(found.index)) task.index = found.index;
            if (job.hasReference && task.mode && typeof found.nextMode==='string' && Object.hasOwn(strategies,found.nextMode)) {
              task.nextMode = found.nextMode;
            }
          }
        }
        showTasks(false);
      } else if (cached.ticket) {
        persist();
        notify('上次匹配已保存、取消或过期，请开始新的匹配。');
      }
    } catch (error) {
      if (id !== refreshId) return;
      const blank = el('div', undefined, 'blank');
      blank.append(el('p', error.message), button('重新加载', () => open(prefill)));
      root.replaceChildren(blank);
    }
  }
  return {root, open};
}
