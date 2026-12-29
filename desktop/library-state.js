import { $, $$ } from './dom.js';
import { isSeriesSort, selectedSeries, seriesOrder } from './series-order.js';
import {
  hasLocal, hasShelf, isFinal, licenseFields, licenseInfo, licenseTitle, stageClasses, stageRules, unknownStageName, when
} from './theme-info.js';

// 主题库、详情和试打共用这一份主题数据和选择。控件的当前值直接从页面读取，不再保留副本。
const q=$('#query'), sort=$('#sort'), installFilter=$('#installFilter'), quantity=$('#quantity');
export const countOptions=Array.from({length:9},(_,i)=>'<option value="'+(i+2)+'">'+(i+2)+' 个候选</option>').join('');
export const defaultPreviewLayout=settings=>settings?.previewLayout==='vertical'?'vertical':'horizontal';
let data={items:[],recent:{},groups:[],favorites:[]}, byId=new Map();
export const views=['grid','compact','list','names'];
let scope='all', tags=new Set(), view='compact';
let selected=null, paneOpen=true, layout='horizontal', style='light';
let initialized=false,creator=false;
const stage=$('#stage'), pane=$('#pane');
export const licenseFilter=$('#licenseFilter');
export let licenseScope='all';

export const normalize=s=>s.toLowerCase().normalize('NFKD').replace(/[^\p{L}\p{N}]+/gu,'');
export const owns=(group,id)=>group.members.includes(id);
export const activeGroup=()=>data.groups.find(g=>'g:'+g.id===scope);
export const fav=t=>data.favorites.includes(t.id);
export const seen=t=>data.recent[t.id]?.[0]||0;
export const used=t=>data.recent[t.id]?.[1]||0;
const sortName=(a,b)=>a.title.localeCompare(b.title,'zh-CN',{numeric:true}) || a.id.localeCompare(b.id);
export const themeComparators={
  updated:(a,b)=>b.updated-a.updated||sortName(a,b),
  name:sortName,
  version:(a,b)=>b.version.localeCompare(a.version,'en',{numeric:true})||sortName(a,b),
  series:(a,b)=> (a.series||'～').localeCompare(b.series||'～','zh-CN')||sortName(a,b),
  recent:(a,b)=>seen(b)-seen(a)||sortName(a,b),
  used:(a,b)=>used(b)-used(a)||seen(b)-seen(a)||sortName(a,b)
};

export const authorKey=t=>'a:'+(t.author||'').trim().toLowerCase();
export const seriesKey=t=>'s:'+(t.series||'');

// 款号排序只适用于当前浏览范围，不写入分组或带到其他页面。
let beforeSeries='updated';
export const regularSort=()=>isSeriesSort(sort.value)?beforeSeries:sort.value;
export let series=null;
export function syncSeriesSort(restoreMode){
  const name=selectedSeries(data.items,scope,tags),hide=!name;
  for(const option of sort.options){
    if(isSeriesSort(option.value)&&option.hidden!==hide)option.hidden=option.disabled=hide;
  }
  if(!name&&isSeriesSort(sort.value))sort.value=beforeSeries;
  if(!isSeriesSort(sort.value))beforeSeries=sort.value;
  if(name&&isSeriesSort(restoreMode))sort.value=restoreMode;
  series=isSeriesSort(sort.value)?seriesOrder(data.items,name,sort.value,sortName):null;
}

export function themeOrder(group,mode){
  if(!group||mode!=='custom')return themeComparators[mode]||themeComparators.updated;
  const rank=new Map(group.members.map((key,i)=>[key,i]));
  return (a,b)=>rank.get(a.id)-rank.get(b.id);
}

export const removable=t=>t.installed!==false&&!t.builtin&&t.id!==data.current;
function matchesInstall(t){
  return ({all:true,installed:t.installed!==false,local:t.installed===false,removable:removable(t)})[installFilter.value];
}

function describeLicense(t){
  const project=creator&&t.project?.editable;
  const terms=project?t.project.terms:t.terms;
  const info=licenseInfo(terms);
  if(project&&t.installed!==false&&info.key!=='unknown'){
    const installed=licenseInfo(t.terms);
    if(installed.key!=='unknown'&&licenseFields.some(k=>(terms?.[k]||'')!==(t.terms?.[k]||'')))
      info.installed=installed;
  }
  return info;
}

function setCount(option,count){
  const amount=option.querySelector('.filterCount')||document.createElement('span');
  amount.className='filterCount';
  amount.textContent=`（${count}）`;
  if(!amount.parentNode)option.append(amount);
}
export function syncStageFilter(settings){
  const current=stage.value, rules=settings.creator?settings.stageRules||[]:[];
  stageRules.clear();
  const options=[new Option('全部状态','all')];
  if(settings.creator&&settings.unpublishedFrom&&data.market?.checkedAt)
    options.push(new Option('待发布','unpublished'));
  for(const rule of rules)stageRules.set('rule:'+rule.pattern,rule);
  if(rules.length){
    if(rules.filter(r=>r.final).length>1)options.push(new Option('全部已定稿','release'));
    if(rules.filter(r=>!r.final).length>1)options.push(new Option('全部未定稿','draft'));
    for(const [id,rule] of stageRules){
      const option=new Option(rule.name,id);
      option.className=stageClasses({stage:id});
      options.push(option);
    }
    options.push(new Option(unknownStageName,'unknown'),new Option('内置与其他','other'));
  }
  stage.replaceChildren(...options);
  stage.value=options.some(o=>o.value===current)?current:'all';
  stage.hidden=options.length===1;
}

export const marketFor=t=>data.market?.matches?.[t.id];
export const hasUpgrade=t=>marketFor(t)?.newer===true;
export const isUnpublished=t=>creator&&data.market?.unpublished?.[t.id]===true;
export const unpublishedHint=()=>'待发布 · '+when(data.market.checkedAt)+' 检查时，市场中没有同名主题';

export const libraryState=(()=>{
  let searchTerms=new Map();
  let viewedTheme=null;

  function initialize(state){
    view=state.view||'compact';
    $('#filters').classList.toggle('folded',state.settings.tagFiltersExpanded===false);
    initialized=true;
    q.focus({preventScroll:true});
  }

  function load(snapshot){
    // 刷新和换款保留临时排列，首次加载或默认值变更时才应用偏好。
    const preferred=defaultPreviewLayout(snapshot.settings);
    if(!data.settings||preferred!==defaultPreviewLayout(data.settings))setPreview({layout:preferred});
    data=snapshot;
    creator=data.settings.creator;
    for(const group of data.groups)group.ancestors??=[];
    byId=new Map(data.items.map(t=>[t.id,t]));
    if(!byId.has(selected))selected=defaultSelection();
    searchTerms=new Map();
    for(const t of data.items){
      t.licenseInfo=describeLicense(t);
      const fields=[t.id,t.label,t.author,t.description,t.version,t.licenseInfo.label,...t.tags,...t.spelling];
      searchTerms.set(t.id,fields.map(normalize));
    }
    validateScope();
  }
  function defaultSelection(){
    return data.current||data.items[0]?.id;
  }

  // 只有主动打开详情才指定试打主题。启动、筛选和历史恢复都可以选中主题，但不指定试打对象。
  function select(id){
    selected=id;
  }
  function togglePane(){
    paneOpen=!paneOpen;
  }
  function resetForMode(){
    resetFilters();
    paneOpen=true;
    $('#paneBody').scrollTop=0;
  }
  function openDetails(id){
    viewedTheme=selected=id;
    paneOpen=true;
  }
  function clearTrialTarget(){
    viewedTheme=null;
  }
  function syncTrialTarget(){
    if(viewedTheme!==selected||!paneOpen||view==='names')clearTrialTarget();
  }
  function selectFirstMatch(rows){
    if(view==='names'||!paneOpen||!rows.length||rows.some(t=>t.id===selected))return false;
    selected=rows[0].id;
    return true;
  }

  function matchesWords(id,words){
    return words.every(word=>searchTerms.get(id).some(field=>field.includes(word)));
  }
  function resetFilters(key='all',stageFilter='all'){
    scope=key;
    licenseScope='all';
    tags.clear();
    q.value='';
    stage.value=stageFilter;
    if(stageFilter==='unpublished')installFilter.value='all';
  }
  function pruneTags(counts){
    for(const name of tags)if(!counts.has(name))tags.delete(name);
  }
  function toggleTag(key,exclusive){
    if(exclusive){
      const cancel=tags.size===1&&tags.has(key);
      tags.clear();
      if(!cancel)tags.add(key);
    }
    else if(!key)tags.clear();
    else if(tags.has(key))tags.delete(key);
    else tags.add(key);
  }

  function validateScope(){
    if(scope==='updates'&&!data.current)scope='all';
    if(scope==='recent')scope='all'; // 兼容旧预览窗口恢复的浏览位置。
    if((scope==='mine'&&!data.settings.themeSources.mine)||(!creator&&['local','shelf'].includes(scope)))scope='all';
    if(scope.startsWith('g:')&&!activeGroup()||(scope==='local'&&!hasLocal(data.settings))||(scope==='shelf'&&!hasShelf(data.items)))scope='all';
    if(scope.startsWith('s:')&&!data.items.some(t=>seriesKey(t)===scope))scope='all';
    if(scope.startsWith('a:')&&!data.items.some(t=>authorKey(t)===scope))scope='all';
  }
  function buildScopeFilters(items){
    // 各状态可能重叠，按实际筛选条件独立计数。
    if(!stage.hidden)for(const option of stage.options){
      let total=0;
      for(const t of items)if(matchesStage(t,option.value))total++;
      setCount(option,total);
    }
    const counts=new Map(),labels=new Map();
    let declared=0,different=0;
    for(const {licenseInfo:info} of items){
      counts.set(info.key,(counts.get(info.key)||0)+1);
      if(info.key.startsWith('id:')){declared++;labels.set(info.key,info.label);}
      if(info.installed)different++;
    }
    const options=[];
    function add(id,name,count){
      const option=new Option(name,id);
      setCount(option,count);
      options.push(option);
    }
    add('all','全部协议',items.length);
    add('declared','已声明',declared);
    add('none','未声明',counts.get('none')||0);
    if(counts.has('unknown'))add('unknown','无法读取',counts.get('unknown'));
    if(creator)add('different','工程与安装版不一致',different);
    for(const [key,name] of [...labels].sort((a,b)=>counts.get(b[0])-counts.get(a[0])))add(key,name,counts.get(key));
    if(licenseScope.startsWith('id:')&&!labels.has(licenseScope))add(licenseScope,licenseTitle(licenseScope.slice(3))||'自定义协议',0);
    licenseFilter.dataset.scope=scope;
    licenseFilter.replaceChildren(...options);
    licenseFilter.value=licenseScope;
    if(!licenseFilter.value)licenseFilter.value=licenseScope='all';
    licenseFilter.dataset.choice=licenseScope;
    licenseFilter.title=licenseFilter.selectedOptions[0].text;
    licenseFilter.classList.toggle('active',licenseScope!=='all');
  }
  function setLicense(value){licenseScope=value;}
  function matchesLicense(info){
    switch(licenseScope){
      case 'all':return true;
      case 'different':return !!info.installed;
      case 'declared':return info.key.startsWith('id:');
      default:return info.key===licenseScope;
    }
  }
  function matchesStage(t,key=stage.value){
    switch(key){
      case 'all':case '':return true;
      case 'unpublished':return isUnpublished(t);
      case 'release':return isFinal(t);
      case 'draft':return stageRules.get(t.stage)?.final===false;
      case 'other':return !t.mine;
      default:return t.stage===key;
    }
  }
  // 标签数量取自左栏所选范围，搜索、状态和多选只进一步过滤结果。
  function scopeItems(){
    if(scope==='all')return data.items;
    if(scope==='updates')return data.items.filter(hasUpgrade);
    const group=activeGroup();
    return data.items.filter(t=>{
      if(scope==='fav'&&!fav(t)||scope==='mine'&&!t.mine) return false;
      if(scope==='local'&&t.installed!==false||scope==='shelf'&&!t.project?.shelved)return false;
      if(scope.startsWith('s:')&&seriesKey(t)!==scope)return false;
      if(scope.startsWith('a:')&&authorKey(t)!==scope)return false;
      return !group||owns(group,t.id);
    });
  }
  function matching(items=scopeItems()){
    const words=q.value.trim().split(/\s+/).map(normalize).filter(Boolean);
    return items.filter(t=>{
      if(view==='names'&&!matchesInstall(t))return false;
      if(!matchesLicense(t.licenseInfo))return false;
      if(!matchesStage(t))return false;
      if(![...tags].every(tag=>t.tags.includes(tag))) return false;
      return matchesWords(t.id,words);
    }).sort(series?.compare||themeOrder(activeGroup(),sort.value));
  }

  function setPreview({style:nextStyle,layout:nextLayout}){
    if(nextStyle)style=nextStyle;
    if(nextLayout)layout=nextLayout;
    for(const button of $$('.tabs button[data-layout],.tabs button[data-style]')){
      button.classList.toggle('selected',button.dataset.layout===layout||button.dataset.style===style);
    }
  }
  function setView(name){view=name;}

  // 同一个浏览位置可以换排列、候选数或滚动距离。这些显示细节随位置恢复，但不单独产生历史记录。
  function captureLocation(){
    return {selected,scope,paneOpen,q:q.value,tags:[...tags],stage:stage.value,licenseScope,sort:regularSort(),
      seriesSort:isSeriesSort(sort.value)?sort.value:undefined};
  }
  function captureDisplay(){
    return {layout,style,quantity:quantity.value,scroll:$('#scroll').scrollTop,right:$('#paneBody').scrollTop};
  }
  function restoreFilters(position){
    scope=position.scope;
    q.value=position.q;
    stage.value=position.stage;
    licenseScope=position.licenseScope||'all';
    sort.value=position.sort;
    tags=new Set(position.tags);
    validateScope();

  }
  function restoreSelection(position,keepSelectionIfMissing){
    if(position.install!==undefined)installFilter.value=view==='names'?position.install:'all';
    if(byId.has(position.selected))selected=position.selected;
    else if(!keepSelectionIfMissing)selected=defaultSelection();
    paneOpen=position.paneOpen;
    const supported=$$('.previewLayout [data-layout]').some(b=>b.dataset.layout===position.layout);
    setPreview({layout:supported?position.layout:defaultPreviewLayout(data.settings),style:position.style});
    quantity.value=position.quantity;
  }

  return {
    initialize,load,scopeItems,matching,matchesWords,resetFilters,pruneTags,toggleTag,buildScopeFilters,
    select,openDetails,togglePane,resetForMode,selectFirstMatch,syncTrialTarget,clearTrialTarget,
    get trialTarget(){return viewedTheme===selected?byId.get(selected):null;},
    captureLocation,captureDisplay,restoreFilters,restoreSelection,setLicense,setPreview,setView
  };
})();

export {
  byId, creator, data, initialized, installFilter, layout, pane, paneOpen, q, quantity, scope, selected,
  sort, stage, style, tags, view
};
