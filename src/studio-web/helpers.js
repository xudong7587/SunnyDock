'use strict';
const studioExactCandidates=true;
const scope='dock',studioCommunity=Object.freeze({enabled:false});
let view='gallery',generationMode='whole';
const iconSize=640,$=id=>document.getElementById(id);
function el(tag,text,cls){const n=document.createElement(tag);if(text!==undefined)n.textContent=text;if(cls)n.className=cls;return n}
function button(label,fn,cls='mini-btn'){const b=el('button',label,cls);b.type='button';b.onclick=fn;return b}
async function api(path,data={}){
 const op=path.split('/').pop();
 return JSON.stringify(await (op.startsWith('match')?dockMatch(op.slice(5),data):dockCall(op,data)));
}
function dialog(title){$('sheetTitle').textContent=title;$('content').replaceChildren();$('content').scrollTop=0;if(!$('sheet').open)$('sheet').showModal();return $('content')}
const referenceStrategies={shape:'保留轮廓',motif:'提取局部',accent:'物件点缀',palette:'仅取配色',off:'不用 Logo'};
function strategySelect(name,value,logo=true){
 const mode=el('select');
 mode.setAttribute('aria-label',name+(logo?' 参考方式':' 参考图用法'));
 for(const [key,label] of Object.entries(referenceStrategies)){
  if(key!=='off'||logo)mode.add(new Option(label,key));
 }
 mode.value=value;
 return mode;
}
function render(){
 const main=document.querySelector('main');main.dataset.view=view;
 const generating=['sunpanel','panelicons','dock','generate'].includes(view);
 $('themeLookup').hidden=$('createIcons').hidden=view!=='gallery';
 $('generationModes').hidden=!generating;
 $('targets').hidden=true;
 $('themeSearch').value='';window.scrollTo(0,0);
 for(const [id,active] of [['gallery',view==='gallery'],['generatePage',generating],['preferences',view==='settings']]){
   $(id).setAttribute('aria-pressed',String(active));
   if(active)$(id).setAttribute('aria-current','page');else $(id).removeAttribute('aria-current');
 }
 for(const [id,active] of [['wholeMode',generationMode==='whole'],['matchMode',generationMode==='match']]){
   $(id)?.setAttribute('aria-pressed',String(active));
 }
}
