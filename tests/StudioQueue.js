'use strict';
// Run the WebView scripts with a fixed local bridge. No HTTP or model access.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const snapshot = {
  items:[{id:123,title:'Example',image:'original',kind:'app',aliases:[]},
    {id:124,title:'隐藏图标',image:'original2',kind:'system',aliases:[]}],
  themes:[{id:9,name:'马克吐温',style:'test',basePrompt:'layout A',icons:{124:'silver'},details:{}}],
  state:{journal:[{item:99,prompt:'test'},{item:98,prompt:'previous'}]},
  draft:{style:'test',details:{}}, workers:1, generation:'offline'
};
const sent = [],saved = [],requests=[],bindings=[],edits=[];
let state,failNextSave=false,incomplete=false;
const ctx = vm.createContext({
  window:{}, structuredClone, confirm:()=>true, crypto:{randomUUID:()=>'test'},
  referenceStrategies:{off:{},shape:{},motif:{},accent:{}},
  async fetch(route,options){
    const body = options && JSON.parse(options.body);
    let result;
    if(route==='/presets.json') result=[];
    else if(route==='/native/snapshot') result=snapshot;
    else if(route==='/native/state'){state=body;result={};}
    else if(route==='/native/bindStyle'){
      assert.deepEqual(Object.keys(body).sort(),['style','theme','version']);
      const theme=snapshot.themes.find(t=>t.id===body.theme);
      assert.equal(body.version,theme.version);
      bindings.push(body);
      result={...structuredClone(theme),style:body.style,version:'bound-'+bindings.length};
    }
    else if(route==='/native/save'&&!body.appendOnly){
      const theme=snapshot.themes.find(t=>t.id===body.original);
      for(const id of Object.keys(theme.icons))assert.equal(body.rows[id].image,theme.icons[id]);
      edits.push(body);
      result={...structuredClone(theme),style:body.style,version:'edited'};
      for(const [id,row] of Object.entries(body.rows))result.icons[id]=row.image;
    }
    else if(route==='/native/save'){
      assert.equal(body.appendOnly,true);
      const theme=snapshot.themes.find(t=>t.id===body.original);
      assert.ok(theme);
      assert.equal(body.version,theme.version);
      assert.equal(body.style,theme.style);
      assert.equal(body.name,theme.name);
      if(failNextSave){failNextSave=false;throw Error('Store failed');}
      saved.push(body);
      result=structuredClone(theme);
      for(const [id,row] of Object.entries(body.rows)){
        assert.ok(!theme.icons[id],'sent an existing design');
        result.icons[id]=row.image;
        result.details[id]={file:row.file,description:row.description,options:state.sheetMap[row.file]};
      }
      result.version='version-'+saved.length;
    }
    else if(route==='/native/make'){
      sent.push(body.id);
      requests.push(body);
      const file='sheet-'+sent.length;
      result={file,options:incomplete?[]:['a','b','c'].map(n=>file+n)};
    }else throw Error('Unexpected call '+route);
    return {ok:true,json:async()=>result};
  }
});
for(const file of ['dock.js','match.js']){
  const src = fs.readFileSync(path.join(__dirname,'../src/studio-web',file),'utf8');
  vm.runInContext(src,ctx,{filename:file});
}
async function check(){
  const list = await ctx.dockCall('list');
  assert.equal(list.drafts.length+list.previousDrafts.length,0);
  const gallery = await ctx.dockCall('folders');
  assert.equal(gallery.themes[0].name,'马克吐温');
  assert.equal(gallery.themes[0].entries[0].name,'隐藏图标');
  assert.equal(gallery.themes[0].entries[0].src,'/dock-asset/silver');
  const match=await ctx.dockMatch('List');
  const other={id:100,items:[123]};
  const gaps=ctx.matchDesignGaps(match.suggestions,match.themes);
  assert.equal(gaps.count,1);
  assert.equal(gaps.next.title,'Example');
  assert.deepEqual(Array.from(match.themes[0].items),[124]);
  assert.equal(ctx.matchDesignGaps(match.suggestions,[other]).next.id,124);
  assert.equal(ctx.matchDesignGaps(match.suggestions,[other,...match.themes]).count,2);
  assert.equal(ctx.matchDesignGaps(match.suggestions,match.themes,[{item:124}]).next,undefined);
  assert.equal(ctx.matchDesignGaps(match.suggestions,match.themes,[{item:124},{item:123}]).next.id,123);
  for(const op of ['generate','themeGenerate','make']){
    await assert.rejects(ctx.dockCall(op,{id:99}),/不在可生成/);
  }
  assert.equal(sent.length,0);
  const batch=await ctx.dockCall('generate',{id:123,ids:[123,98,99]});
  assert.deepEqual(Array.from(batch.ids),[123]);
  await ctx.dockCall('basePrompt',{value:'layout B'});
  await ctx.dockCall('themeGenerate',{id:123,theme:9});
  assert.equal(requests.at(-1).base,'layout A');
  const job=await ctx.dockMatch('Start',{name:'Example',item:123,description:'Test',themes:[9]});
  await ctx.dockMatch('Generate',{ticket:job.ticket,theme:9});
  assert.equal(requests.at(-1).base,'layout A');
  assert.deepEqual(sent,[123,123,123]);
  console.log('PASS offline Studio batch, single and matching queues ignore stale targets');
  await supplements();
  await bindStyles();
  await refreshSingleMatch();
  await themeLibraries();
  await singleTrayMatches();
}
async function supplements(){
  snapshot.items.push(...[125,126,127].map(id=>({id,title:'App '+id,image:'original'+id})));
  snapshot.themes[0].version='v1';
  snapshot.themes.push({id:10,name:'另一套',style:'test',icons:{},details:{},version:'v2'});
  const list=(theme=9)=>ctx.dockCall('supplementList',{theme});
  const generate=(id,extra={})=>ctx.dockCall('supplementGenerate',
    {theme:9,id,style:'test',signature:'key-'+id,mode:'shape',asset:id===123?'original':'original'+id,
      generation:'offline',description:'note-'+id,...extra});
  const save=(choices,extra={})=>ctx.dockCall('supplementSave',{theme:9,style:'test',choices,...extra});
  const journal=structuredClone(state.journal),style=state.style;
  await assert.rejects(generate(99),/不在可生成/);
  await assert.rejects(generate(124),/已有/);
  await assert.rejects(generate(123,{style:'stale'}),/风格/);
  await assert.rejects(generate(123,{asset:'wrong'}),/参考图/);
  await assert.rejects(generate(123,{theme:20}),/找不到/);
  assert.equal(sent.length,3);
  const first=generate(123);
  await assert.rejects(generate(123),/正在处理/);
  const [a,b,c,other]=await Promise.all([first,generate(125),generate(126),generate(123,{theme:10})]);
  assert.ok(requests.slice(-4,-1).every(r=>r.base==='layout A'));
  assert.notEqual(requests.at(-1).base,'layout B');
  assert.deepEqual(Object.keys(await list()),['123','125','126']);
  assert.equal((await list())[125].signature,'key-125');
  assert.equal((await list(10))[123].file,other.file);
  assert.notEqual(a.file,other.file);
  const choose=(id,r,index)=>({id,file:r.file,index});
  const row1=choose(123,a,2),row2=choose(125,b,0);
  await assert.rejects(save([row1],{theme:10}),/不匹配/);
  await assert.rejects(save([row1],{style:'old'}),/风格/);
  await assert.rejects(save([row1,choose(125,b,3)]),/不匹配/);
  await assert.rejects(save([row1,choose(123,a,1)]),/只能选择/);
  await assert.rejects(save([choose(125,a,0)]),/不匹配/);
  await assert.rejects(save([choose(99,a,0)]),/已变化/);
  incomplete=true;
  await assert.rejects(generate(127),/完整候选/);
  incomplete=false;
  assert.equal((await list())[127],undefined);
  assert.equal(saved.length,0);
  failNextSave=true;
  await assert.rejects(save([row1,row2]),/Store failed/);
  assert.deepEqual(Object.keys(await list()),['123','125','126']);
  assert.equal(snapshot.themes[0].icons[123],undefined);
  const result=await save([row1,row1,{...row2,description:'updated'},choose(124,c,1)]);
  assert.deepEqual(Array.from(result.added),[123,125]);
  assert.deepEqual(Array.from(result.covered),[123,124,125]);
  assert.equal(saved.length,1);
  assert.deepEqual(Object.keys(saved[0].rows),['123','125']);
  assert.deepEqual(saved[0].rows[123],{file:a.file,image:a.options[2],description:'note-123'});
  assert.deepEqual(saved[0].rows[125],{file:b.file,image:b.options[0],description:'updated'});
  assert.equal(snapshot.themes[0].icons[124],'silver');
  assert.deepEqual(Object.keys(await list()),['126']);
  assert.equal((await list(10))[123].file,other.file);
  assert.deepEqual(Array.from((await save([row1,row2])).added),[]);
  assert.equal(saved.length,1);
  const c2=await generate(126);
  await assert.rejects(save([choose(126,c,1)]),/不匹配/);
  await save([choose(126,c2,1)]);
  assert.deepEqual(Object.keys(await list()),[]);
  assert.equal(state.supplements[9],undefined);
  assert.equal(state.supplements[10].rows[123].file,other.file);
  assert.equal(state.modes[9][123].referenceMode,'shape');
  assert.equal(state.style,style);
  assert.deepEqual(state.journal,journal);
  console.log('PASS offline multi-icon supplement, theme isolation, stale choices, retry and append-only saves');
}
async function bindStyles(){
  for(const style of ['保留应用标识与原有配色。','保持品牌标志','还原原始 Logo 的轮廓']){
    assert.equal(ctx.logoMode(style),'shape');
    assert.equal(ctx.matchModeFor(style),'shape');
  }
  assert.equal(ctx.matchModeFor('不使用应用标识'),'off');
  assert.equal(ctx.matchModeFor('仅取色'),'palette');
  const theme=10;
  const list=()=>ctx.dockCall('supplementList',{theme});
  const target=async()=> (await ctx.dockCall('list')).themes.find(t=>t.id===theme);
  const bind=(version,style)=>ctx.dockCall('bindSupplementStyle',{theme,version,style});
  const make=(id,style)=>ctx.dockCall('supplementGenerate',{id,theme,style,asset:'original'+id,
    mode:'shape',signature:JSON.stringify(['base',style,'','original'+id,'shape'])});
  const legacy=(await list())[123];
  assert.equal(legacy.stale,false);
  const job=await ctx.dockMatch('Start',{name:'Example',item:123,description:'Test',themes:[theme]});
  const a=await make(125,'test'),b=await make(126,'test');
  const style='保留应用标识，使用圆角方形底板。';
  await ctx.dockCall('style',{style});
  const before=structuredClone(state);
  const calls=sent.length;
  assert.equal((await target()).version,'v2');
  assert.equal((await target()).style,'test');
  await assert.rejects(bind('v1',style),/已更新/);
  await assert.rejects(bind('v2',' '),/提示词/);
  assert.equal(bindings.length,0);
  const updated=await bind('v2',style);
  assert.equal(updated.version,(await target()).version);
  assert.equal((await target()).style,style);
  assert.equal((await ctx.dockCall('openTheme',{theme:9})).style,'test');
  assert.deepEqual(state,before);
  assert.equal(sent.length,calls,'binding must not generate');
  assert.ok(Object.values(await list()).every(r=>r.stale));
  assert.equal((await list())[123].file,legacy.file);
  await ctx.dockMatch('Generate',{ticket:job.ticket,theme});
  assert.equal(requests.at(-1).style,style);
  await assert.rejects(make(125,'test'),/风格/);
  incomplete=true;
  await assert.rejects(make(125,style),/完整候选/);
  incomplete=false;
  assert.equal((await list())[125].file,a.file);
  const newer=await make(125,style);
  assert.equal(requests.at(-1).style,style);
  const mixed=await list();
  assert.equal(mixed[125].stale,false);
  assert.equal(mixed[125].file,newer.file);
  assert.equal(mixed[126].file,b.file);
  assert.equal(mixed[126].stale,true);
  assert.equal(mixed[123].stale,true);
  // Commit an old candidate under the new style; an unrelated old row survives.
  const result=await ctx.dockCall('supplementSave',{theme,style,choices:[{id:123,file:legacy.file,index:0}]});
  assert.deepEqual(Array.from(result.added),[123]);
  assert.equal(result.version,(await target()).version);
  assert.equal((await list())[126].file,b.file);
  const book=await ctx.dockCall('openTheme',{theme});
  await ctx.dockCall('editTheme',{theme,version:book.version,name:book.name,style:'edited style',
    rows:{123:{image:book.icons[123]}}});
  assert.equal((await list())[125].stale,true);
  assert.equal((await list())[126].file,b.file);
  // A launch after an offline migration also uses the saved theme, never editor.style.
  snapshot.themes.find(t=>t.id===theme).style='test';
  assert.equal((await list())[126].stale,false);
  assert.equal((await list())[125].stale,true);
  await make(127,'test');
  assert.equal(requests.at(-1).style,'test');
  assert.equal(state.style,style);
  assert.equal((await list())[125].file,newer.file);
  assert.equal((await list())[125].stale,true);
  console.log('PASS explicit style binding, saved prompt inheritance and mixed paid candidate recovery');
}
async function refreshSingleMatch(){
  const theme=10,src=snapshot.themes.find(t=>t.id===theme);
  const start=async mode=>ctx.dockMatch('Start',{name:'App 127',item:127,description:'Test',themes:[theme],
    logo:{key:'127',sha256:'original127'},logoModes:mode&&{[theme]:mode}});
  const generate=(job,replace,logoMode)=>ctx.dockMatch('Generate',{ticket:job.ticket,theme,replace,logoMode});
  const read=async job=>(await ctx.dockMatch('List',{ticket:job.ticket})).job.plan[0];
  const first=await start();
  const old=await generate(first);
  assert.equal(old.mode,'motif');
  src.style='保留应用标识';
  const count=sent.length;
  const stale=await read(first);
  assert.equal(stale.file,old.file);
  assert.equal(stale.refresh.mode,'shape');
  assert.equal(sent.length,count);
  const updated=await generate(first,old.file);
  assert.equal(updated.mode,'shape');
  assert.equal(requests.at(-1).style,src.style);
  assert.equal((await read(first)).refresh,null);
  const custom=await start('accent');
  const oldCustom=await generate(custom);
  src.style='保持 Logo';
  assert.equal((await read(custom)).refresh.mode,'accent');
  const revised=await generate(custom,oldCustom.file);
  assert.equal(revised.mode,'accent');
  const override=await generate(custom,revised.file,'motif');
  src.style='还原应用标识';
  const selected=await read(custom);
  assert.equal(selected.refresh.mode,'motif');
  await ctx.dockMatch('Save',{ticket:custom.ticket,choices:[{theme,file:override.file,index:2}]});
  assert.equal(snapshot.themes.find(t=>t.id===theme).icons[127],selected.options[2]);
  console.log('PASS single-match style change, explicit reference overrides and retaining old candidates');
}
async function themeLibraries(){
  const theme=11,style='test';
  snapshot.items.push(...[211,212,213,214,215,216,217,218].map(id=>({
    id,title:'Tray '+id,image:'source-'+id,kind:id%2?'tray':'hidden',aliases:['Alias '+id]
  })));
  snapshot.themes.push({id:theme,name:'托盘主题',style,version:'tray-v1',icons:{211:'existing'},
    details:{211:{file:'sheet-old',options:['existing','alt-2','alt-3']}},
    artwork:[{asset:'offline-icon',name:'未安装应用'}]});
  const make=id=>ctx.dockCall('supplementGenerate',{theme,style,id,asset:'source-'+id,mode:'shape'});
  const save=choices=>ctx.dockCall('supplementSave',{theme,style,choices});
  const src=await make(212),target=await make(213),regular=await make(214);
  const available=ctx.themeAssets(ctx.dockTheme(theme));
  for(const key of ['existing','alt-2','offline-icon',src.options[1]])assert.ok(available.has(key));
  for(const key of ['silver','source-211','source-212'])assert.ok(!available.has(key));
  const calls=sent.length,prior=saved.length;
  await assert.rejects(save([{id:215,library:'silver'}]),/本主题/);
  await assert.rejects(save([{id:215,library:'source-211'}]),/本主题/);
  await assert.rejects(save([{id:215,library:'existing'},{id:215,library:'alt-2'}]),/只能选择/);
  assert.equal(saved.length,prior);
  const mixed=await save([{id:215,library:'existing',description:'retained note'},
    {id:213,library:src.options[1]},{id:214,file:regular.file,index:2}]);
  assert.deepEqual(Array.from(mixed.added).sort(),[213,214,215]);
  const rows=saved.at(-1).rows;
  assert.equal(rows[213].image,src.options[1]);
  assert.equal(rows[213].file,target.file,'retain target candidates, never attach donor sheet');
  assert.equal(rows[214].image,regular.options[2]);
  assert.equal(rows[215].image,'existing');
  assert.ok(!rows[215].file);
  assert.equal(rows[215].description,'retained note');
  assert.equal((await ctx.dockCall('supplementList',{theme}))[212].file,src.file);
  assert.equal(sent.length,calls);
  const job=await ctx.dockMatch('Start',{item:216,name:'Tray 216',themes:[theme],libraryOnly:true,
    reference:'never upload a reference when reusing an icon'});
  assert.equal(job.hasReference,false);
  const commit=choice=>ctx.dockMatch('Save',{ticket:job.ticket,choices:[{theme,...choice}]});
  await assert.rejects(ctx.dockMatch('Generate',{ticket:job.ticket,theme}),/仅从主题/);
  await assert.rejects(commit({library:'silver'}),/本主题/);
  await assert.rejects(commit({library:'alt-2',index:2}),/本主题/);
  const next=await make(212);
  await assert.rejects(commit({library:src.options[2]}),/本主题/);
  const result=await commit({library:next.options[1]});
  assert.equal(result.results[0].image,next.options[1]);
  assert.ok(!edits.at(-1).rows[216].file);
  assert.equal(sent.length,calls+1);
  const withFile=await ctx.dockMatch('Start',{item:217,name:'Tray 217',themes:[theme],description:'Test'});
  const generated=await ctx.dockMatch('Generate',{ticket:withFile.ticket,theme});
  await ctx.dockMatch('Save',{ticket:withFile.ticket,choices:[{theme,library:'existing',file:generated.file}]});
  assert.equal(edits.at(-1).rows[217].image,'existing');
  assert.equal(edits.at(-1).rows[217].file,generated.file);
  const reuse=await ctx.dockMatch('Start',{item:212,name:'Tray 212',themes:[theme],libraryOnly:true});
  await ctx.dockMatch('Save',{ticket:reuse.ticket,choices:[{theme,library:'existing'}]});
  assert.equal(edits.at(-1).rows[212].file,next.file,'keep the target’s pending batch sheet');
  assert.equal(sent.length,calls+2);
  console.log('PASS theme library reuse, mixed tray rows, stale and foreign assets, single-match local saves');
}
async function singleTrayMatches(){
  const app=310,auto=31,other=32,noStyle=33;
  snapshot.items.push({id:app,kind:'app',title:'Desktop',image:'original-desktop'},
    ...[311,312,313,314,315,316,317].map(id=>({id,kind:id%2?'tray':'hidden',title:'Tray '+id,image:'logo-'+id})));
  const inherited=(asset,status=false)=>({asset,name:'Desktop',sourceId:app,status});
  snapshot.themes.push(
    {id:auto,name:'桌面图标',style:'shape',version:'a',icons:{[app]:'blue'},details:{},
      artwork:[{asset:'alternative',name:'备选应用'}],
      trayMatches:{311:inherited('blue'),312:inherited('blue',true),313:inherited('blue'),
        314:inherited('blue',true),315:inherited('blue'),316:inherited('blue'),317:inherited('blue')}},
    {id:other,name:'缺失桌面设计',style:'red',version:'b',icons:{},details:{},trayMatches:{}},
    {id:noStyle,name:'仅有设计',style:'',version:'c',icons:{[app]:'green'},details:{},trayMatches:{311:inherited('green')}});
  const paid=[],original=ctx.confirmMatch;
  const start=(item,themes=[auto],params={})=>ctx.dockMatch('Start',{item,name:'Tray '+item,themes,...params});
  const generate=(job,theme=auto,manual=false)=>ctx.dockMatch('Generate',{ticket:job.ticket,theme,manual});
  const save=(job,choices)=>ctx.dockMatch('Save',{ticket:job.ticket,choices});
  const initial=sent.length;
  try{
    ctx.confirmMatch=(name,plan)=>{paid.push(plan.map(t=>t.theme));return true};
    const both=await start(311,[auto,noStyle],{reference:'do not load when all matches are local'});
    assert.equal(ctx.initialMatchQueue(both.plan).length,0);
    assert.deepEqual(Array.from(both.plan,t=>t.library),['blue','green']);
    assert.ok(both.plan.every(t=>t.automatic));
    await assert.rejects(generate(both),/手动生成/);
    const applied=await save(both,both.plan.map(({theme,library,automatic})=>({theme,library,automatic})));
    assert.deepEqual(Array.from(applied.results,r=>r.image),['blue','green']);
    assert.equal(edits.at(-2).rows[311].file,null);
    await assert.rejects(start(311),/已包含/);
    const status=await start(312);
    assert.equal(status.plan[0].library,undefined,'state indicator must not be selected without consent');
    assert.equal(ctx.initialMatchQueue(status.plan).length,0);
    await assert.rejects(generate(status),/手动生成/);
    await assert.rejects(save(status,[{theme:auto,library:'blue',automatic:true}]),/自动匹配/);
    await save(status,[{theme:auto,library:'blue'}]);
    const manual=await start(313,[auto],{libraryOnly:true});
    await save(manual,[{theme:auto,library:'alternative'}]);
    assert.equal(edits.at(-1).rows[313].image,'alternative');
    assert.equal(paid.length,0);
    assert.equal(sent.length,initial);
    const mixed=await start(314,[auto,other],{description:'status'});
    assert.deepEqual(Array.from(ctx.initialMatchQueue(mixed.plan),t=>t.theme),[other]);
    assert.equal(paid.length,1);
    assert.deepEqual(Array.from(paid[0]),[other]);
    const made=await generate(mixed,other);
    assert.equal(sent.length,initial+1);
    await save(mixed,[{theme:other,file:made.file,index:1}]);
    assert.equal(edits.at(-1).rows[314].image,made.file+'b');
    const redo=await start(315);
    const fresh=await generate(redo,auto,true);
    const restored=await ctx.dockMatch('List',{ticket:redo.ticket});
    assert.ok(!restored.job.plan[0].library&&!restored.job.plan[0].automatic);
    await save(redo,[{theme:auto,file:fresh.file,index:0}]);
    assert.equal(edits.at(-1).rows[315].image,fresh.file+'a');
    const stale=await start(316);
    delete ctx.dockTheme(auto).trayMatches[316];
    await assert.rejects(save(stale,[{theme:auto,library:'blue',automatic:true}]),/自动匹配/);
    await ctx.dockMatch('Discard',{ticket:stale.ticket});
    const unmatched=await start(317,[other],{libraryOnly:true});
    assert.equal(unmatched.plan[0].library,undefined);
    assert.equal(sent.length,initial+2);
    assert.equal(paid.length,2);
    console.log('PASS per-theme tray matches, status consent, local picks, mixed generation billing and explicit redo');
  }finally{ctx.confirmMatch=original;}
}
check().catch(e=>{console.error(e);process.exitCode=1;});
