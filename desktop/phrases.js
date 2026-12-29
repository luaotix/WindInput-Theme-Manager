import { $, $$, esc, icon, phrasePage, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { busy, run, savePreference } from './tasks.js';
import { data } from './library-state.js';
import { editorDraft } from './editor-drafts.js';
import { bindColumn, rangeValue } from './layout-columns.js';
import { editThemePhrase, showPhraseCommitError } from './phrase-editor.js';
import { isPhraseThemeInstalled, phraseThemeLabel } from './phrase-expression.js';
import { readThemePage } from './theme-counts.js';
import { libraryName } from './phrase-library.js';

let phraseObserver;
export function phraseHeading({plan=false,lead,example}){
  const subject=plan?'方案':'短语';
  return `<div class="pmHeading">
    <div class="pmIdentity">${icon(plan?'shuffle':'phrase')}<h1>主题${subject}</h1><span id="pmTotal"></span>
    </div>
    <strong class="pmLead">${esc(lead)}</strong>
    <div class="pmNotes">
      <p class="pmExample">${esc(example)}${plan?'':'<button id="pmLaunch">用短语打开 WTM'+icon('right')+'</button>'}</p>
      ${plan?`<p id="pmAi">${icon('sparkles')}<span>规则太复杂？让 AI 用 <code><span>--</span>ai</code> 参数运行 WTM，替你配置方案。</span></p>`:''}
    </div>
    <div class="pmTools">
      <button class="secondary" id="pmRefresh" aria-label="刷新" title="刷新">${icon('refresh')}<span>刷新</span></button>
      <button class="primary" id="${plan?'planNew':'pmNew'}" ${plan?'':'disabled'}>${icon('add')}新增${subject}</button>
    </div>
  </div>`;
}
export function bindPhraseWidth(search){
  const layout=$('.pmLayout'),index=$('.pmIndex'),handle=$('#pmSplit');
  const hint=search?.placeholder;
  const min=144,max=()=>Math.max(min,Math.min(760,layout.clientWidth-370));
  function paint(){
    const auto=Math.min(500,Math.round(layout.clientWidth*.34));
    const width=Math.min(max(),Math.max(min,data.settings.phraseWidth||auto));
    layout.style.setProperty('--phrase-width',width+'px');
    rangeValue(handle,width,min,max());
  }
  function change(width){
    data.settings.phraseWidth=Math.max(min,Math.min(max(),Math.round(width)));paint();
  }
  bindColumn(handle,index,1,change,()=>savePreference('phraseWidth',{width:data.settings.phraseWidth}).catch(e=>toast(e.message,true)),
    ()=>{data.settings.phraseWidth=0;paint();});
  phraseObserver=new ResizeObserver(entries=>{
    for(const {target,contentRect} of entries){
      if(target===layout)paint();
      else{
        const needed=hint.length*parseFloat(getComputedStyle(search).fontSize);
        search.placeholder=contentRect.width>=needed+3?hint:'搜索短语';
      }
    }
  });
  phraseObserver.observe(layout);
  if(search)phraseObserver.observe(search);
  paint();
}
export function markPhraseNav(){
  const current=phrasePage.dataset.nav;
  for(const row of $$('#nav .navItem.selected:not(#'+current+')')){
    row.classList.remove('selected');row.classList.add('pmPrevious');
  }
  $('#'+current).classList.add('selected');
  $('#'+current).setAttribute('aria-current','page');
}
export function leaveThemePhrases(){
  if(phrasePage.hidden)return;
  editorDraft.clear();
  phraseObserver?.disconnect();
  phrasePage.hidden=true;phrasePage.replaceChildren();
  $('main').hidden=false;
  const button=$('#'+phrasePage.dataset.nav);
  button.classList.remove('selected');
  button.removeAttribute('aria-current');
  for(const row of $$('#nav .pmPrevious')){
    row.classList.remove('pmPrevious');row.classList.add('selected');
  }
}
export function enterPhrasePage(target){
  phrasePage.dataset.nav=target;
  phrasePage.setAttribute('aria-label',target==='themePlans'?'主题方案':'主题短语');
  if(!$('#toast').classList.contains('error'))$('#toast').hidden=true;
  $('main').hidden=true;
  phrasePage.hidden=false;markPhraseNav();
}
export function openThemePhrases(restore,go){
  enterPhrasePage('themePhrases');
  const types={cycle:'顺序轮换',random:'随机切换',choices:'候选组',custom:'自定义'};
  const kind=row=>row.mode==='cycle'&&row.keys.length===1?'指定主题':types[row.mode];
  phrasePage.innerHTML=`
    ${phraseHeading({
      lead:'清风直接切换，关闭 WTM 也能用',
      example:'短语保存固定名单，分组变动后需重新导入。想随分组更新，可用主题方案。'
    })}
    <div class="pmLayout">
      <section class="pmIndex" aria-label="短语列表">
        <div class="phTools"><label>${icon('search')}<input type="search" id="pmSearch" placeholder="名称、编码、主题或词库" title="按名称、编码、主题或词库搜索" aria-label="搜索主题短语" autocomplete="off"></label>
        <select id="pmFilter" aria-label="筛选切换方式"><option value="">全部方式</option>
          ${[...Object.values(types),'指定主题'].map(t=>'<option>'+t+'</option>').join('')}</select></div>
        <div id="pmRows" aria-live="polite"></div>
        <div id="pmSplit" role="separator" tabindex="0" aria-orientation="vertical" aria-label="短语列表宽度" aria-controls="pmRows pmDetail" title="拖动调整列表宽度，双击恢复自动宽度"></div>
      </section>
      <section id="pmDetail" aria-label="短语详情"></section>
    </div>`;
  const rows=$('#pmRows'),search=$('#pmSearch'),filter=$('#pmFilter'),detail=$('#pmDetail');
  bindPhraseWidth(search);
  let items=[],libraries=[],active=null,loading=false,previous=null;
  function findEntry(row){
    if(!row)return;
    const matches=items.filter(r=>r.code===row.code&&r.text===row.text);
    return matches.find(r=>r.library===row.library)||(matches.length===1?matches[0]:null);
  }
  $('#pmLaunch').onclick=()=>go('settings',{
    prompt:'设置启动短语前',
    capturePhrases:()=>({search:search.value,filter:filter.value,active,top:rows.scrollTop})
  });
  $('#pmNew').onclick=()=>editorDraft.navigate(()=>{
    if(!$('#toast').classList.contains('error'))$('#toast').hidden=true;
    previous=active;
    select({...data.settings.phrase,name:'',enabled:true,keys:[],text:'',creating:true});
    $('#phName').focus();
  },'新增前');
  $('#pmRefresh').onclick=()=>editorDraft.navigate(saved=>{if(!saved)list(active);},'刷新前');
  function select(row){
    if(row===active&&row)return;
    editorDraft.clear();
    active=row;
    $('#pmNew').disabled=!!row?.creating;
    for(const el of rows.children)el.setAttribute('aria-pressed',String(el.dataset.id===row?.id));
    if(row)editThemePhrase(detail,row,{
      libraries,hasName:(code,name,library)=>items.some(r=>r!==row&&r.library===library&&r.code===code&&r.name===name),
      cancelNew(){select(previous);render();},
      commit
    });
    else detail.innerHTML='<div class="pmEmpty">'+icon('phrase')+(items.length?'换个关键词或切换方式试试。':'点击「新增短语」，给常用主题设一个编码。')+'</div>';
  }
  function render(){
    if(loading)return;
    const term=search.value.trim().toLowerCase();
    const matches=items.filter(r=>(!filter.value||kind(r)===filter.value)&&
      [r.name,r.code,libraryName(r.library),...r.keys,...r.keys.map(phraseThemeLabel),...Object.values(r.labels||{})].some(v=>v.toLowerCase().includes(term)));
    $('#pmTotal').textContent=(matches.length===items.length?'':matches.length+' / ')+items.length+' 条';
    rows.innerHTML=matches.map(r=>{
      const missing=r.keys.filter(k=>!isPhraseThemeInstalled(k)).length;
      const count=r.keys.length?' · '+r.keys.length+' 款':'';
      const state=r.readOnly?'只读':!r.enabled?'已停用':missing?missing+' 款未安装':'';
      return `<button class="pmRow" data-id="${r.id}" aria-pressed="${r===active}">
        <strong class="truncate" title="${esc(r.name)}">${esc(r.name||'未命名')}</strong>
        <b class="truncate" title="${esc(r.code)}">${esc(r.code)}</b>
        <small class="pmSourceInfo" title="${esc(libraryName(r.library))}">${kind(r)}${count} · ${esc(libraryName(r.library))}</small><small class="pmState">${state}</small>
      </button>`;
    }).join('')||'<p class="phraseHint">'+(items.length?'没有匹配的短语。':'清风中还没有主题用户短语。')+'</p>';
    if(!active?.creating&&!matches.includes(active)&&!editorDraft.hasChanges())select(matches[0]||null);
  }
  async function list(prefer=null,returning=null){
    if(loading)return;
    loading=true;editorDraft.clear();
    const top=rows.scrollTop;
    $('#pmNew').disabled=$('#pmRefresh').disabled=true;
    rows.textContent='正在读取清风用户短语……';detail.replaceChildren();active=null;
    try{
      const {items:snapshot,libraries:books}=await readThemePage('themePhrases');
      if(!rows.isConnected)return;
      libraries=books;
      items=snapshot.sort((a,b)=>a.code.localeCompare(b.code)||b.weight-a.weight||a.position-b.position);
      const next=findEntry(prefer);
      loading=false;
      if(returning){search.value=returning.search;filter.value=returning.filter;}
      else if(next){search.value='';filter.value='';}
      render();
      if(next&&rows.querySelector('[data-id="'+next.id+'"]'))select(next);
      rows.scrollTop=returning?.top??top;
      rows.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
    }catch(err){
      if(rows.isConnected){items=[];$('#pmTotal').textContent='';rows.textContent=err.message;}
    }finally{loading=false;if(rows.isConnected)$('#pmRefresh').disabled=false;}
  }
  rows.onclick=e=>{
    const button=e.target.closest('.pmRow');
    const row=button&&items.find(r=>r.id===button.dataset.id);
    if(row&&row!==active)editorDraft.navigate(saved=>{
      // Saving refreshes WindInput's snapshot and assigns new, short-lived editor IDs.
      const next=saved?findEntry(row):row;
      if(next)select(next);
      else toast('这条短语已发生变化，请重新选择。',true);
    });
  };
  search.oninput=filter.onchange=render;
  async function commit(op,args,preferred){
    if(busy)return false;
    let saved=false;
    await run(async()=>{
      const unlock=overlayStack.lock(phrasePage);
      try{
        await send(op,args);
        if(!rows.isConnected)return;
        await list(preferred);saved=true;
        toast(op==='deleteThemePhrase'?'已备份并删除主题短语':preferred?.creating?'已新增主题短语':'已备份并更新主题短语');
      }catch(err){
        showPhraseCommitError(detail,err);
      }finally{unlock();}
    });
    return saved;
  }
  list(restore?.active,restore);
}
