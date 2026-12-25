'use strict';
const $ = q => document.querySelector(q), $$ = q => [...document.querySelectorAll(q)];
const esc = s => String(s ?? '').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const symbols = {
  sparkles:'M9.5 4.5Q10.5 12 17 13Q10.5 14 9.5 21.5Q8.5 14 2 13Q8.5 12 9.5 4.5ZM18 2v6M15 5h6M19.5 16.5v4M17.5 18.5h4',
  cc:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M10.5 9.8a2.85 2.85 0 1 0 0 4.4M18 9.8a2.85 2.85 0 1 0 0 4.4',
  document:'M5 3h9l5 5v13H5zM14 3v6h5M9 13h6M9 17h4',
  emptyCircle:'M20 12a8 8 0 1 1-16 0 8 8 0 1 1 16 0',
  external:'M7 17 18 6M7 6h11v11',
  code:'M7 7l-5 5 5 5M17 7l5 5-5 5M14 4l-4 16',
  book:'M12 6Q7 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14',
  history:'M3 4v5h5M3.5 9a9 9 0 1 1 .7 8M12 7v5l3.5 2',
  rowView:'M3 6h18v12H3zM9 6v12M15 6v12',
  colView:'M6 3h12v18H6zM6 9h12M6 15h12',
  sun:'M16 12a4 4 0 1 1-8 0 4 4 0 0 1 8 0M12 2v2M12 20v2M2 12h2M20 12h2M5 5l1.5 1.5M17.5 17.5 19 19M5 19l1.5-1.5M17.5 6.5 19 5',
  moon:'M20.5 14A9 9 0 0 1 10 3.5 9 9 0 1 0 20.5 14Z',
  collapse:'M9 3v6H3M15 3v6h6M3 15h6v6M21 15h-6v6',
  phrase:'M4 4h16v13H9l-5 4zM8 9h8M8 13h4',
  up:'M6 15l6-6 6 6',down:'M6 9l6 6 6-6',
  checks:'M3 6l2 2 4-5 M12 6h9 M3 15l2 2 4-5 M12 15h9',
  left:'M15 5l-7 7 7 7',right:'M9 5l7 7-7 7',
  market:'M3 10h18L19 4H5z M4 10v10h16V10M9 20v-6h6v6M8 4l-1 6m9-6 1 6',
  settings:'M10 2h4l.7 2.7 2.1 1.2 2.7-.7 2 3.5-2 2v2.6l2 2-2 3.5-2.7-.7-2.1 1.2L14 22h-4l-.7-2.7-2.1-1.2-2.7.7-2-3.5 2-2v-2.6l-2-2 2-3.5 2.7.7 2.1-1.2z M15.4 12a3.4 3.4 0 1 1-6.8 0 3.4 3.4 0 1 1 6.8 0',
  expand:'M3 9V3h6M15 3h6v6M21 15v6h-6M9 21H3v-6',
  compact:'M3 3h4v4H3zM10 3h4v4h-4zM17 3h4v4h-4zM3 10h4v4H3zM10 10h4v4h-4zM17 10h4v4h-4zM3 17h4v4H3zM10 17h4v4h-4zM17 17h4v4h-4z',
  panel:'M3 4h18v16H3zM14 5v14',
  keyboard:'M2 5h20v14H2zM5 9h1m3 0h1m3 0h1m3 0h1M5 12h1m3 0h1m3 0h1m3 0h1M8 15h8',
  shuffle:'M3 6h3c5 0 7 12 12 12h3m-3-3 3 3-3 3M3 18h3q2 0 4-3M14 9q2-3 4-3h3m-3-3 3 3-3 3',
  grid:'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
  list:'M3 5h2M9 5h12M3 12h2M9 12h12M3 19h2M9 19h12',
  search:'M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 1 1 15 0M16 16l5 5',
  tick:'M4 12l5 5L20 6',
  check:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M8 12l3 3 5-6',
  undo:'M9 4l-6 6 6 6M3 10h11q7 0 7 6v3',
  time:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M12 7v5l4 2',
  star:'M12 2.5l3 6.2 6.8 1-4.9 4.8 1.2 6.7-6.1-3.1-6.1 3.1 1.2-6.7-4.9-4.8 6.8-1z',
  work:'M3 21l1-5L17 3q1.5-1.5 3 0l1 1q1.5 1.5 0 3L8 20zM14 6l4 4M4 16l4 4M13 21h8',
  lock:'M5 10h14v11H5zM8 10V7a4 4 0 0 1 8 0v3M12 14v3',
  refresh:'M20 10A8.4 8.4 0 0 0 5 7L3 10m0-6v6h6M4 14a8.4 8.4 0 0 0 15 3l2-3m0 6v-6h-6',
  upload:'M12 15V3m-5 5 5-5 5 5M4 14v5q0 2 2 2h12q2 0 2-2v-5',
  folder:'M3 7q0-2 2-2h5l2 2h7q2 0 2 2v9q0 2-2 2H5q-2 0-2-2z',
  group:'M3 7q0-2 2-2h5l2 2h7q2 0 2 2v9q0 2-2 2H5q-2 0-2-2zM9 13h6m-3-3v6',
  add:'M12 4v16M4 12h16', close:'M5 5l14 14M19 5 5 19',
  trash:'M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4-7v7',
  edit:'M4 20l1-5L17 3l4 4L9 19zM14 6l4 4'
};
const icon = name => `<svg aria-hidden="true" viewBox="0 0 24 24" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" fill="none"><path d="${symbols[name]}"/></svg>`;
$$('[data-icon]').forEach(el=>el.innerHTML=icon(el.dataset.icon));
const modal=$('#modal'), gallery=$('#gallery'), nav=$('#nav'), q=$('#query'), sort=$('#sort');
const bridge=window.chrome.webview, requests=new Map();
let serial=crypto.getRandomValues(new Uint32Array(1))[0]%1700000000, busy=false, timer, dialogItem=null, lastScan=0;
function send(op,args={},onFrame=null,files=null) {
  return new Promise((resolve,reject)=>{
    const id=++serial;
    requests.set(id,{resolve,reject,onFrame});
    try{
      if(files)bridge.postMessageWithAdditionalObjects({id,op,args},files);
      else bridge.postMessage({id,op,args});
    }catch(error){requests.delete(id);reject(error);}
  });
}
bridge.addEventListener('message',({data})=>{
  if(data.shutdownError){
    $('#exitStay')?.click();
    toast(data.shutdownError,true);
    return;
  }
  if(data.expiredPreviews?.length){
    const expired=new Set(data.expiredPreviews);
    for(const [key,url] of images)if(expired.has(url))images.delete(key);
  }
  const req=requests.get(data.id);
  if(!req) return;
  if(data.frame&&req.onFrame){req.onFrame(data.index,data.frame);return;}
  requests.delete(data.id);
  if(data.error) req.reject(Object.assign(new Error(data.error),{code:data.code})); else req.resolve(data.data);
});
function toast(text,error=false){
  clearTimeout(timer);
  const el=$('#toast');
  (modal.open ? modal : $('#photoFocus').open ? $('#photoFocus') : $('#stageView').open ? $('#stageView') : document.body).appendChild(el);
  el.textContent=text; el.classList.toggle('error',error); el.hidden=false;
  timer=setTimeout(()=>el.hidden=true,error?4900:2200);
}
let data={items:[],recent:{},groups:[],favorites:[]}, byId=new Map();
let scope='all', tags=new Set(), view='compact', searchTerms=new Map();
let selected=null, paneOpen=true, layout='horizontal', style='light', drawNumber=0;
// 只把主动查看的主题带入试打室，排除启动和筛选时自动选中的首项。
let viewedTheme=null;
let initialized=false,creator=false;
const stage=$('#stage'), pane=$('#pane');
const licenseFilter=$('#licenseFilter');
let licenseScope='all';
const licenseFields=['license','license_text','license_url'];
const licensePresets=new Map([
  ['reserved','保留权利'],
  ['CC-BY-4.0','署名'],['CC-BY-SA-4.0','署名－相同方式共享'],['CC-BY-ND-4.0','署名－禁止演绎'],
  ['CC-BY-NC-4.0','署名－非商业性使用'],['CC-BY-NC-SA-4.0','署名－非商业性使用－相同方式共享'],
  ['CC-BY-NC-ND-4.0','署名－非商业性使用－禁止演绎'],['CC0-1.0','CC0 1.0']
]);
function licenseTitle(id){
  if(id==='reserved')return '保留权利';
  if(id==='custom')return '自定义协议';
  return licensePresets.has(id)?id.replace(/^CC-/,'CC ').replace(/-(\d\.\d)$/,' $1'):id;
}
function licenseInfo(terms){
  if(terms===null||licenseFields.some(k=>terms?.[k]!=null&&typeof terms[k]!=='string'))
    return {key:'unknown',label:'无法读取',icon:'document'};
  const id=terms?.license?.trim(),note=terms?.license_text?.trim(),url=terms?.license_url?.trim();
  if(!id&&!note&&!url)return {key:'none',label:'未声明',icon:'emptyCircle'};
  return {key:'id:'+(id||''),label:licenseTitle(id)||'自定义协议',note,url,
    icon:id==='reserved'?'lock':licensePresets.has(id)?'cc':'document',
    summary:id!=='reserved'&&licensePresets.get(id)};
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
function licenseMark(t){
  const info=t.licenseInfo;
  const title=info.label+(info.installed?' · 与安装版不同':'')+(info.note?'\n'+info.note:'');
  if(view==='grid'||view==='compact'){
    return '<button class="icon licenseMark'+(info.key==='none'?' unset':'')+'" data-do="license" title="'+
      esc(title)+'" aria-label="查看协议 · '+esc(info.label)+'">'+icon(info.icon)+'</button>';
  }
  return '<span class="licenseMark'+(info.key==='none'?' unset':'')+'" title="'+esc(title)+'" aria-label="'+esc(info.label)+'">'+
    icon(info.icon)+'<span class="truncate">'+esc(info.label)+'</span></span>';
}
function matchesLicense(info){
  switch(licenseScope){
    case 'all':return true;
    case 'different':return !!info.installed;
    case 'declared':return info.key.startsWith('id:');
    default:return info.key===licenseScope;
  }
}
function buildLicenseFilter(items){
  const counts=new Map(),labels=new Map();
  let declared=0,different=0;
  for(const {licenseInfo:info} of items){
    counts.set(info.key,(counts.get(info.key)||0)+1);
    if(info.key.startsWith('id:')){declared++;labels.set(info.key,info.label);}
    if(info.installed)different++;
  }
  const options=[new Option('全部协议','all')];
  const add=(id,name,count)=>options.push(new Option(name+'  '+count,id));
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
const stageRules=new Map();
const stageName=t=>stageRules.get(t.stage)?.name||
  ({builtin:'内置',other:'其他',mine:'我的作品',unknown:'未分类'})[t.stage]||'未分类';
const isFinal=t=>stageRules.get(t.stage)?.final===true;
const stageColors={auto:'自动',green:'绿色',blue:'蓝色',purple:'紫色',orange:'橙色',cyan:'青色',rose:'玫红'};
function stageClasses(t){
  const rule=stageRules.get(t.stage);
  if(!rule)return '';
  const group=rule.final?'final':'draft';
  return rule.color&&rule.color!=='auto'&&Object.hasOwn(stageColors,rule.color)
    ? group+' stageTint tint-'+rule.color : group;
}
function syncStageFilter(settings){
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
    options.push(new Option('未分类','unknown'),new Option('内置与其他','other'));
  }
  stage.replaceChildren(...options);
  stage.value=options.some(o=>o.value===current)?current:'all';
  stage.hidden=options.length===1;
}
function matchesStage(t){
  switch(stage.value){
    case 'all':case '':return true;
    case 'unpublished':return isUnpublished(t);
    case 'release':return isFinal(t);
    case 'draft':return stageRules.get(t.stage)?.final===false;
    case 'other':return !t.mine;
    default:return t.stage===stage.value;
  }
}
const versionOf=t=>t.version?'v'+t.version:'未标版本';
function when(date,short=false){
  if(!date)return '暂无记录';
  const d=new Date(date), n=i=>String(i).padStart(2,'0');
  const day=d.getFullYear()+'-'+n(d.getMonth()+1)+'-'+n(d.getDate());
  return short?day:day+' '+n(d.getHours())+':'+n(d.getMinutes());
}
const normalize=s=>s.toLowerCase().normalize('NFKD').replace(/[^\p{L}\p{N}]+/gu,'');
const titleOf=t=>t.series? t.series+' · '+t.title:t.title;
const owns=(group,id)=>group.members.includes(id);
const activeGroup=()=>data.groups.find(g=>'g:'+g.id===scope);
const fav=t=>data.favorites.includes(t.id);
const seen=t=>data.recent[t.id]?.[0]||0;
const used=t=>data.recent[t.id]?.[1]||0;
const sortName=(a,b)=>a.title.localeCompare(b.title,'zh-CN',{numeric:true}) || a.id.localeCompare(b.id);
const order={
  updated:(a,b)=>b.updated-a.updated||sortName(a,b),
  name:sortName,
  version:(a,b)=>b.version.localeCompare(a.version,'en',{numeric:true})||sortName(a,b),
  series:(a,b)=> (a.series||'～').localeCompare(b.series||'～','zh-CN')||sortName(a,b),
  recent:(a,b)=>seen(b)-seen(a)||sortName(a,b),
  used:(a,b)=>used(b)-used(a)||seen(b)-seen(a)||sortName(a,b)
};

function hasLocal(s){return s.hasProjects??!!s.workspace;}
function hasPhotos(s){return s.hasPictures??!!s.workspace;}
function hasShelf(items){return items.some(t=>t.project?.shelved);}
const marketFor=t=>data.market?.matches?.[t.id];
const hasUpgrade=t=>marketFor(t)?.newer===true;
const isUnpublished=t=>creator&&data.market?.unpublished?.[t.id]===true;
const unpublishedHint=()=>'待发布 · '+when(data.market.checkedAt)+' 检查时，市场中没有同名主题';
let pendingReturn=null;
function showingAllPending(){
  return scope==='all'&&stage.value==='unpublished'&&!q.value&&!tags.size&&licenseScope==='all'&&
    (view!=='names'||installFilter.value==='all');
}
const pendingCount=()=>creator&&data.market?.checkedAt?Object.keys(data.market.unpublished||{}).length:0;
const canLeavePending=(count=pendingCount())=>showingAllPending()||!!pendingReturn&&!count;
function syncPendingShortcut(){
  if(scope!=='all'||stage.value!=='unpublished')pendingReturn=null;
  const count=pendingCount(),active=canLeavePending(count),link=$('#pendingFilter'),badge=$('#pendingBadge');
  const action=active?(pendingReturn?'返回原筛选':'查看全部主题'):'查看全部待发布作品';
  link.hidden=!count&&!active;
  link.textContent=active?action:count+' 款待发布';
  link.title=action;
  badge.setAttribute('aria-label','待发布，'+action);
  badge.setAttribute('aria-pressed',String(active));
  badge.title=badge.hidden?'':unpublishedHint()+' · '+action;
}
$('#pendingFilter').onclick=$('#pendingBadge').onclick=()=>run(async()=>{
  if(canLeavePending()){
    const previous=pendingReturn;
    pendingReturn=null;
    if(previous){
      remember();
      await restorePlace(previous);
    }else choose('all');
    return;
  }
  // 待发布列表内再次清除搜索、标签等条件时，仍返回最初进入前的位置。
  pendingReturn??=place();
  choose('all','unpublished');
});
function syncMarket(){
  const count=data.items.filter(hasUpgrade).length,checked=data.market?.checkedAt;
  const toggle=$('#marketToggle'),badge=toggle.querySelector('small'),filter=$('#marketFilter');
  badge.hidden=!count;badge.textContent=count;
  toggle.title=checked?'上次检查 '+when(checked)+' · '+count+' 款可更新':'查看主题市场版本';
  $('#marketPanel').hidden=!data.current||toggle.getAttribute('aria-expanded')!=='true';
  $('#marketSummary').textContent=$('#marketCheck').disabled?'正在查询清风主题市场…':
    !checked?'尚未检查主题更新':count?count+' 款主题可更新':'未发现可更新的主题';
  $('#marketTime').textContent=checked?'上次检查 '+when(checked):'点击检查更新时才会联网';
  filter.hidden=!count&&scope!=='updates';
  $('#marketUpdateAll').hidden=!count;
  $('#marketUpdateAll').disabled=$('#marketUpdate').disabled=$('#marketCheck').disabled;
  filter.textContent=scope==='updates'?'查看全部主题':'查看可更新';
}
$('#marketToggle').onclick=()=>{
  const toggle=$('#marketToggle');
  toggle.setAttribute('aria-expanded',String(toggle.getAttribute('aria-expanded')!=='true'));
  syncMarket();
};
$('#marketFilter').onclick=()=>{
  installFilter.value='all';
  choose(scope==='updates'?'all':'updates');
};
$('#marketCheck').onclick=async e=>{
  const button=$('#marketCheck'),error=$('#marketError');
  if(!e.isTrusted||button.disabled||busy)return;
  button.disabled=true;error.hidden=true;syncMarket();
  try{
    const market=await send('checkThemeUpdates');
    data.market=market;
    syncStageFilter(data.settings);
    render(false,true);
    showMarketDetail(byId.get(selected));
  }catch(err){
    error.textContent=err.message+(data.market?.checkedAt?' 仍显示上次结果。':'');
    error.hidden=false;
  }finally{button.disabled=false;syncMarket();}
};
function showMarketDetail(t){
  const box=$('#marketDetail'),entry=t&&marketFor(t);
  const pending=$('#pendingBadge');
  pending.hidden=!t||!isUnpublished(t);
  syncPendingShortcut();
  $('#marketRow').hidden=box.hidden=!entry;
  $('#marketUpdate').hidden=!entry?.newer;
  if(!entry){box.open=false;return;}
  if(box.dataset.key!==t.id){box.open=false;box.dataset.key=t.id;}
  box.querySelector('summary').textContent=(entry.newer?'有更新 · ':'')+'市场版本 '+entry.version;
  box.querySelector('div').textContent=[
    entry.published>0?'发布于 '+when(entry.published,true):'',
    entry.bytes>0?(entry.bytes>=1048576?(entry.bytes/1048576).toFixed(2)+' MiB':Math.ceil(entry.bytes/1024)+' KiB'):'',
    '检查于 '+when(data.market.checkedAt)
  ].filter(Boolean).join(' · ');
  box.querySelector('p').textContent=entry.notes||'暂无更新说明';
}
function validateScope(){
  if(scope==='updates'&&!data.current)scope='all';
  if(scope==='recent')scope='all'; // 兼容旧预览窗口恢复的浏览位置。
  if((scope==='mine'&&!data.settings.themeSources.mine)||(!creator&&['local','shelf'].includes(scope)))scope='all';
  if(scope.startsWith('g:')&&!activeGroup()||(scope==='local'&&!hasLocal(data.settings))||(scope==='shelf'&&!hasShelf(data.items)))scope='all';
  if(scope.startsWith('s:')&&!data.items.some(t=>t.series&&'s:'+t.series===scope))scope='all';
  if(scope.startsWith('a:')&&!data.items.some(t=>authorKey(t)===scope))scope='all';
}
function setState(state,reset=false){
  if(data.settings&&(JSON.stringify(data.settings.directories)!==JSON.stringify(state.settings.directories)||data.settings.workspace!==state.settings.workspace||data.settings.creator!==state.settings.creator)){
    reading.leave();
    resetTravel();
  }
  if(!initialized){
    view=state.view||'compact';
    for(const id of state.settings.foldedGroups||[])foldedGroups.add(id);
    $('#filters').classList.toggle('folded',state.settings.tagFiltersExpanded===false);
    initDetailSections(state.settings);
    initialized=true;q.focus({preventScroll:true});
  }
  if(data.settings&&(JSON.stringify(data.settings.stageRules)!==JSON.stringify(state.settings.stageRules)||
      data.settings.unpublishedFrom!==state.settings.unpublishedFrom)){
    stage.value='all';
    resetTravel();
  }
  data=state;
  syncDictionaryAvailability();
  for(const group of data.groups)group.ancestors??=[];
  for(const button of $$('.searchHistoryButton'))button.hidden=!state.settings.searchLimit;
  syncMode(state.settings);
  byId=new Map(data.items.map(t=>[t.id,t]));
  if(!byId.has(selected))selected=data.current||data.items[0]?.id;
  for(const t of data.items)t.licenseInfo=describeLicense(t);
  searchTerms=new Map(data.items.map(t=>[t.id,[t.id,t.label,t.author,t.description,t.version,t.licenseInfo.label,...t.tags,...t.spelling].map(normalize)]));
  syncPicks();
  validateScope();
  document.body.classList.toggle('online',!!state.current);
  $('#connectionState').textContent=state.current?'已连接':'未连接';
  $('.connection').title=$('#status').textContent;
  $('.connection').setAttribute('aria-label',$('#status').textContent);
  $('.now').hidden=!state.current;
  $('#notice').hidden=!!state.current;
  $('#notice').textContent=state.items.length?'清风未连接，正在浏览本地工程。':'请打开清风输入法，或在设置中选择程序路径后刷新。';
  $('#notice').title=state.error||'';
  if(state.error?.startsWith('试打设置尚未恢复'))$('#notice').textContent=state.error;
  $('#active').textContent=byId.has(state.current)?titleOf(byId.get(state.current)):'';
  $('#active').title='查看当前主题 · '+$('#active').textContent;
  $('#import').disabled=!state.current;
  if(state.notice)toast(state.notice);
  renderNav();
  render(reset,true);
  showPane();
}
/*NAVIGATION_JS*/
function renderNav(){
  syncMarket();
  if(scope==='updates')$('#heading').textContent='可更新主题';
  closeGroupMenu();
  const old=nav.scrollTop;
  const draft=nav.querySelector('#groupDraft'), focused=draft?.contains(document.activeElement);
  const link=(key,name,count,symbol,marker='')=>{
    if(scope===key) $('#heading').textContent=name;
    return `<button class="navItem ${albumView.hidden&&key===scope?'selected':''} ${marker?'series':''}" data-scope="${esc(key)}" title="${esc(name)}">${marker||icon(symbol)}<span>${esc(name)}</span><small>${count}</small></button>`;
  };
  const all=data.items;
  let html=link('all','全部主题',all.length,'grid')+
      '<button class="navItem" id="openRoom" title="试打室 · 使用日用清风，退出后恢复设置" '+(data.current?'':'disabled')+'>'+icon('keyboard')+'<span>试打室</span></button>'+
      (!creator||!hasPhotos(data.settings)?'':'<button class="navItem '+(albumView.hidden?'':'selected')+'" id="allPhotos" title="图片库">'+icon('photos')+'<span>图片库</span></button>')+
      link('fav','我的收藏',all.filter(fav).length,'star')+
      (data.settings.themeSources.mine?link('mine',data.settings.themeSources.mine,all.filter(t=>t.mine).length,'work'):'')+
      (creator&&hasLocal(data.settings)?link('local','未安装',all.filter(t=>t.installed===false).length,'folder'):'')+
      (creator&&hasShelf(all)?link('shelf','已停做',all.filter(t=>t.project?.shelved).length,'time'):'');
  if(typeof openThemePhrases==='function')
    html+='<button class="navItem" id="themePhrases" title="清风原生主题短语">'+icon('phrase')+'<span>主题短语</span><small></small></button>';
  if(typeof openThemePlans==='function')
    html+='<button class="navItem" id="themePlans" title="管理动态主题方案">'+icon('shuffle')+'<span>主题方案</span><small></small></button>';
  if(data.settings.dictionaryEnabled)
    html+='<button class="navItem" id="openDictionary" title="词库管理">'+icon('book')+'<span>词库管理</span></button>';
  html='<div id="mainNav">'+html+'</div>';
  html+='<div class="navTitle">我的分组<button class="icon" title="新建分组" id="newGroup">'+icon('add')+'</button></div>';
  html+=groupNavigation(draft);
  if(!data.groups.length) html+=`<button class="navItem" title="新建分组" data-new>${icon('folder')}<span>新建分组</span></button>`;
  html+=categorySection('authors','主题作者',all,link);
  html+=categorySection('series','主题系列',all,link);
  nav.innerHTML=html;
  if(typeof renderThemeCounts==='function')renderThemeCounts();
  arrangeMainNav();
  if(!$('#phrasePage').hidden)markPhraseNav();
  if(draft){
    mountGroupDraft(draft);
    if(focused)draft.querySelector('input').focus({preventScroll:true});
  }
  nav.scrollTop=old;
  $('#openRoom').onclick=openRoom;
  if($('#openDictionary')){
    $('#openDictionary').onclick=()=>openDictionary();
    markDictionary();
  }
  syncShortcutHints();
  if($('#allPhotos'))$('#allPhotos').onclick=globalAlbum;
  syncGroupSort();
  $('#heading').title=activeGroup()?groupPath(activeGroup())+' · 右键管理分组':$('#heading').textContent;
}
function choose(key,stageFilter='all'){
  closeGroupPhrase();
  remember();
  reading.leave();
  scope=key;licenseScope='all';tags.clear(); q.value='';stage.value=stageFilter;
  if(stageFilter==='unpublished')installFilter.value='all';
  renderNav();render(true);
}
// 标签数量取自左栏所选范围，搜索、状态和多选只进一步过滤结果。
function scopeItems(){
  if(scope==='all')return data.items;
  if(scope==='updates')return data.items.filter(hasUpgrade);
  const group=activeGroup();
  return data.items.filter(t=>{
    if(scope==='fav'&&!fav(t)||scope==='mine'&&!t.mine) return false;
    if(scope==='local'&&t.installed!==false||scope==='shelf'&&!t.project?.shelved)return false;
    if(scope.startsWith('s:')&&t.series!==scope.slice(2))return false;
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
    return words.every(word=>searchTerms.get(t.id).some(field=>field.includes(word)));
  }).sort(themeOrder(activeGroup(),sort.value));
}

// scroll 不冒泡。捕获实际滚动的容器，让嵌套列表、弹窗和试打稿纸独立计时。
const scrollTimers=new WeakMap();
document.addEventListener('scroll',event=>{
  const area=event.target;
  if(!(area instanceof Element))return;
  area.classList.add('scrolling');
  clearTimeout(scrollTimers.get(area));
  scrollTimers.set(area,setTimeout(()=>{
    area.classList.remove('scrolling');
    scrollTimers.delete(area);
  },800));
},{capture:true,passive:true});

// 可见卡片依次读取原生候选窗。当前窗口内只复用相同版本的预览，离屏卡片不会触发新的渲染。
const images=new Map(), loading=new Map();
const imageKey=(t,layout,style,font=data.settings?.font)=>JSON.stringify([t.id,t.version,t.installed,layout,style,font]);
function cacheThumbnail(id,url){
  images.delete(id);
  images.set(id,url);
  if(images.size>128)images.delete(images.keys().next().value);
}
async function imageFor(t,layout,style,force=false){
  const id=imageKey(t,layout,style);
  if(force){images.delete(id);loading.delete(id);}
  if(images.has(id)) return images.get(id);
  if(loading.has(id)) return loading.get(id);
  const pending=send('preview',{key:t.id,layout,style,force}).then(url=>{
    if(loading.get(id)!==pending)return null;
    if(url)cacheThumbnail(id,url);
    return url;
  }).catch(err=>{
    console.warn('读取主题缩略图失败',err.message);
    return null;
  }).finally(()=>{if(loading.get(id)===pending)loading.delete(id);});
  loading.set(id,pending);
  return pending;
}
function paint(el,url){
  el.classList.remove('waiting');
  el.classList.toggle('missing',!url);
  if(url) el.querySelector('img').src=url;
}
let rendering=false;
const visible=new Set();
async function pump(){
  if(rendering) return;
  rendering=true;
  try{
    while(visible.size){
      const el=visible.values().next().value; visible.delete(el);
      if(!el.isConnected)continue;
      observer.unobserve(el);
      const t=byId.get(el.closest('article')?.dataset.key);
      if(!t)continue;
      const url=await imageFor(t,'horizontal','light');
      if(el.isConnected&&el.classList.contains('waiting'))paint(el,url);
    }
  }finally{rendering=false;}
}
const observer=new IntersectionObserver(entries=>{
  for(const entry of entries){
    if(entry.isIntersecting) visible.add(entry.target);
    else visible.delete(entry.target);
  }
  pump();
},{root:$('#scroll'),rootMargin:'110px'});
function star(t){
  return `<button class="icon ${fav(t)?'liked':''}" data-do="fav" aria-pressed="${fav(t)}" title="${fav(t)?'取消收藏':'收藏'}">${icon('star')}</button>`;
}
function themeTag(name){
  return `<button class="themeTag" data-tag="${esc(name)}" aria-pressed="${tags.has(name)}" title="单选标签「${esc(name)}」，再次点击取消"><span>${esc(name)}</span></button>`;
}
function card(t){
  const active=t.id===data.current;
  const listTags=view==='list'?t.tags.filter(s=>s!==t.series).slice(0,3).map(themeTag).join(''):'';
  const origin=t.series||(t.builtin?'内置':t.author||'用户');
  const recent=sort.value==='recent',date=recent?seen(t):t.updated;
  const extra=sort.value==='used'?used(t)+' 次':when(date,true);
  const dateHint=(recent?'最近使用 ':'更新于 ')+when(date);
  const pending=isUnpublished(t), hint=pending?unpublishedHint():'';
  const newer=hasUpgrade(t);
  const mark=`<span class="version themeText ${newer?'hasUpgrade':stageClasses(t)}" title="${newer?'可更新至 '+esc(marketFor(t).version):esc(stageName(t))}">${esc(versionOf(t))}${newer?' ↑':''}</span>`;

  return `<article tabindex="0" data-key="${esc(t.id)}" class="${active?'current':''} ${paneOpen&&t.id===selected?'focused':''}${pending?' unpublished':''}" aria-label="${esc(t.label)}${pending?' · 待发布':''}"${pending?' title="'+esc(hint)+'"':''}>
    <div class="preview waiting" style="--tint:${/^#[\da-f]{6}$/i.test(t.bg)?t.bg:'#ccd9e6'}"><img draggable="false" alt="">${t.installed===false?'<small class="onlyLocal">未安装</small>':''}${active?'<span class="using">'+icon('check')+'使用中</span>':''}</div>
    <div class="cardFoot"><div class="labels" title="${esc(t.id)}&#10;${creator?esc(stageName(t))+" · ":""}${esc(dateHint)}${pending?'&#10;'+esc(hint):''}"><strong class="truncate${pending?' pendingLabel':''}"><span class="themeText">${esc(t.title)}</span></strong>
    <small><span class="truncate"><span class="themeText">${esc(origin)}</span></span>${mark}<time class="themeText">${esc(extra)}</time></small></div>
    <div class="detailTags">${listTags}</div>${licenseMark(t)}${star(t)}
    <button class="icon" data-do="group" title="加入或移出分组">${icon('group')}</button>
    </div>
    <div class="gridInfo"><p>${t.description?'<span class="themeText">'+esc(t.description)+'</span>':''}</p><div class="tags">${view==='grid'?t.tags.map(themeTag).join(''):''}</div></div></article>`;
}
const primaryTags=['浅色','深色','动态','随机','图片'];
let tagScope=null,tagCounts=new Map(),topTags=[];
function buildTagFilters(items){
  tagCounts=new Map();
  for(const t of items)for(const name of new Set(t.tags)){
    if(name)tagCounts.set(name,(tagCounts.get(name)||0)+1);
  }
  const rest=[...tagCounts.keys()].filter(name=>!primaryTags.includes(name))
    .sort((a,b)=>tagCounts.get(b)-tagCounts.get(a)||a.localeCompare(b,'zh-CN'));
  const names=primaryTags.filter(name=>tagCounts.has(name)).concat(rest);
  topTags=names.slice(0,primaryTags.length);
  const extra=names.slice(topTags.length);
  const filters=$('#filters'),focused=document.activeElement;
  if(tagScope!==scope)filters.scrollTop=0;
  tagScope=scope;
  filters.hidden=!names.length;
  if(filters.hidden){filters.replaceChildren();return;}
  const button=name=>`<button data-tag="${esc(name)}" class="filter" title="${esc(name)} · 当前范围 ${tagCounts.get(name)} 款，同时满足已选标签">${icon('tick')}<span class="truncate">${esc(name)}</span><small>${tagCounts.get(name)}</small></button>`;
  filters.innerHTML=`<button id="clearTags" class="filter" data-tag="">全部<small>${items.length}</small></button>`+
    topTags.map(button).join('')+
    (extra.length?'<button id="toggleTags" aria-controls="extraTags"></button><div id="extraTags">'+extra.map(button).join('')+'</div>':'');
  shortcutHint($('#clearTags'),'clearTags');
  if(focused?.classList.contains('filter'))
    [...filters.querySelectorAll('[data-tag]')].find(b=>b.dataset.tag===focused.dataset.tag)?.focus({preventScroll:true});
}
function updateTagFilters(){
  for(const name of tags)if(!tagCounts.has(name))tags.delete(name);
  const filters=$('#filters'),toggle=$('#toggleTags');
  if(toggle){
    const folded=filters.classList.contains('folded');
    toggle.setAttribute('aria-expanded',String(!folded));
    const count=[...tags].filter(name=>!topTags.includes(name)).length;
    toggle.textContent=folded?'展开标签'+(count?'（已选 '+count+'）':''):'收起标签';
    shortcutHint(toggle,'toggleTags',toggle.textContent);
    $('#extraTags').hidden=folded;
  }
  for(const button of $$('#filters [data-tag],#paneTags [data-tag],#stageTags [data-tag]')){
    const pressed=button.dataset.tag?tags.has(button.dataset.tag):!tags.size;
    button.classList.toggle('selected',pressed);
    button.setAttribute('aria-pressed',String(pressed));
  }
}
function render(reset=false,refreshTags=false){
  syncPendingShortcut();
  const items=scopeItems();
  if(refreshTags||tagScope!==scope)buildTagFilters(items);
  if(refreshTags||licenseFilter.dataset.scope!==scope||licenseFilter.dataset.choice!==licenseScope)buildLicenseFilter(items);
  updateTagFilters();
  if(groupDrag)cancelGroupDrag();
  const rows=matching(items);
  if(view!=='names'&&paneOpen&&rows.length&&!rows.some(t=>t.id===selected)){
    selected=rows[0].id;showPane();$('#paneBody').scrollTop=0;
  }
  $('#clear').hidden=!q.value; $('#searchKey').hidden=!!q.value||!$('#searchKey').textContent;
  $('#count').textContent=rows.length+' 款';
  for(const name of views)$('#'+name).classList.toggle('selected',view===name);
  $('#batchBar').hidden=view!=='names';
  $('#togglePane').hidden=$('#random').hidden=view==='names';
  $('#random').disabled=!rows.length;
  const scroll=$('#scroll'), position=scroll.scrollTop;
  visible.clear();observer.disconnect();
  gallery.className=view;
  gallery.classList.toggle('sortable',!!activeGroup()&&rows.length>1);
  gallery.innerHTML=rows.map(view==='names'?nameRow:card).join('');
  if(view==='names')updateBatch(rows);
  $$('#gallery .preview').forEach((el,i)=>{
    const url=images.get(imageKey(rows[i],'horizontal','light'));
    if(url)paint(el,url);else observer.observe(el);
  });
  $('#empty').hidden=!!rows.length;
  if(!rows.length){
    const group=activeGroup(),children=group&&data.groups.filter(g=>g.parent===group.id);
    const filtered=q.value||tags.size||licenseScope!=='all'||stage.value!=='all'||(view==='names'&&installFilter.value!=='all');
    if(!filtered&&children?.length){
      $('#empty').innerHTML='<h2>子文件夹</h2><div class="childLinks">'+children.map(g=>
        `<button class="secondary" data-child="${g.id}">${groupIcon(g.icon)}${esc(g.name)}</button>`).join('')+'</div>';
      for(const btn of $$('#empty [data-child]'))btn.onclick=()=>choose('g:'+btn.dataset.child);
      if(reset)scroll.scrollTop=0;
      updateSteps(rows);
      return;
    }
    const title=filtered?'没有匹配的主题':scope==='updates'?'暂无可更新的主题':scope==='fav'?'还没有收藏':activeGroup()?'这个分组还没有主题':'暂无主题';
    const text=filtered?'试试更短的关键词，或清除筛选。':scope==='updates'?'上次检查 '+when(data.market?.checkedAt):scope==='fav'?'点击主题卡片上的星标收藏。':activeGroup()?'点击主题卡片的文件夹图标即可加入。':'确认清风正在运行，然后刷新主题库。';
    if(scope==='mine'&&!data.settings.author&&!filtered){
      $('#empty').innerHTML='<h2>设置制作者名字</h2><p>填写主题中的作者名，自动找到你的作品。</p><button id="setAuthor" class="secondary">前往设置</button>';
      $('#setAuthor').onclick=showSettings;
      return;
    }
    $('#empty').innerHTML=`<h2>${title}</h2><p>${text}</p><button class="secondary" id="reset">${filtered?'清除筛选':'查看全部主题'}</button>`;
    $('#reset').onclick=()=>{installFilter.value='all';choose(filtered?scope:'all');};
  }
  scroll.scrollTop=reset?0:position;
  updateSteps(rows);
}

let busyReadOnly=false,afterBusy=null;
const dictionaryPage=$('#dictionaryPage');
let dictionaryActive=false,dictionaryLeaving=false,dictionaryReady=false,dictionaryWarm=null,dictionaryEnabled=false,dictionaryProgram='';
let dictionaryOptions=false,dictionaryMount=0;
let dictionaryVersions=null;
const dictionaryBounds=()=>({
  left:Math.round(aside.getBoundingClientRect().right*devicePixelRatio),
  top:dictionaryOptions?Math.round($('#prefScroll').getBoundingClientRect().top*devicePixelRatio):0
});
const dictionaryResize=new ResizeObserver(()=>{
  if(dictionaryOptions)bridge.postMessage({op:'dictionaryLayout',args:dictionaryBounds()});
});
function prepareDictionary(){
  if(!dictionaryWarm){
    const pending=send('openDictionary');
    dictionaryWarm=pending;
    pending.catch(()=>{if(dictionaryWarm===pending)dictionaryWarm=null;});
  }
  return dictionaryWarm;
}
function syncDictionaryAvailability(){
  if(!dictionaryReady)return;
  const program=data.settings.program||data.settings.detected||'';
  if(dictionaryEnabled===!!data.settings.dictionaryEnabled&&dictionaryProgram===program)return;
  dictionaryProgram=program;
  if(dictionaryEnabled&&!dictionaryActive){
    dictionaryWarm=null;
    bridge.postMessage({op:'releaseDictionary'});
  }
  dictionaryEnabled=!!data.settings.dictionaryEnabled;
  if(!dictionaryEnabled)return;
  requestIdleCallback(()=>{
    // 预加载失败时保留菜单，主动进入时再试并在页面内提示。
    if(dictionaryEnabled&&room.hidden)prepareDictionary().catch(()=>{});
  },{timeout:750});
}
function markDictionary(){
  const button=$('#openDictionary');
  if(!button)return;
  button.classList.toggle('selected',dictionaryActive&&!dictionaryOptions);
  if(dictionaryActive&&!dictionaryOptions)button.setAttribute('aria-current','page');
  else button.removeAttribute('aria-current');
}
function displayDictionary(active,options=false){
  dictionaryMount++;
  const leavingOptions=dictionaryOptions&&!active;
  dictionaryActive=active;
  dictionaryOptions=options;
  dictionaryPage.hidden=!active||options;
  $('main').hidden=active||!settingsPane.hidden;
  dictionaryResize.disconnect();
  if(options)dictionaryResize.observe($('#prefScroll'));
  if(leavingOptions)$('#generalTab')?.click();
  document.body.classList.toggle('dictionaryOpen',active);
  markDictionary();
}
bridge.addEventListener('message',({data:message})=>{
  if(message.dictionaryVersions){
    dictionaryVersions=message.dictionaryVersions;
    showDictionaryVersion();
  }
  if(message.dictionaryGeneral&&dictionaryActive){
    leaveDictionary(()=>{
      if(settingsPane.hidden)$('#settings').click();
      $('#generalTab')?.click();
      $('#programPath')?.focus();
    });
    return;
  }
  if(message.dictionaryBrowse&&dictionaryOptions){
    $('#openDictionary').click();
    return;
  }
  if(message.dictionarySettings&&dictionaryActive){
    (dictionaryOptions?$('#exitSettings'):$('#settings')).click();
    return;
  }
  if(!message.dictionaryFailure)return;
  dictionaryWarm=null;
  if(dictionaryActive){displayDictionary(false);toast(message.dictionaryFailure,true);}
});
async function openDictionary(options=false){
  if(refreshing)await refreshing;
  if(options&&settingsPane.hidden)return;
  if(dictionaryActive||busy||travelling||roomPending||!room.hidden||$('dialog[open]')||$('#exitGuard'))return;
  const drafts=otherWindowDrafts();
  if(hasPhraseDraft())drafts.push('短语或方案');
  if($('#groupDraft'))drafts.push('分组');
  if(drafts.length){
    const action=options?'切换到词库设置':'进入词库管理';
    const subject=options&&drafts.length===1&&drafts[0]==='设置'?'当前设置':drafts.join('、');
    toast(action+'前，请先保存或取消'+subject+'的修改。',true);
    return;
  }
  if(!options&&!settingsPane.hidden)leaveSettings();
  if(!phrasePage.hidden)leaveThemePhrases();
  if(!albumView.hidden)leaveAlbum();
  closeGroupPhrase();
  displayDictionary(true,options);
  mountDictionary(options);
}
async function mountDictionary(options){
  const mount=dictionaryMount;
  try{
    for(let attempt=0;attempt<2;attempt++){
      await prepareDictionary();
      if(mount!==dictionaryMount)return;
      if(await send('showDictionary',{...dictionaryBounds(),options,font:data.settings.font}))return;
      if(mount!==dictionaryMount)return;
      dictionaryWarm=null;
    }
    throw new Error('词库界面有变动，请重新进入。');
  }catch(err){
    if(mount!==dictionaryMount)return;
    dictionaryWarm=null;
    if(dictionaryActive){displayDictionary(false);toast(err.message,true);}
  }
}
async function leaveDictionary(next){
  if(dictionaryLeaving)return;
  dictionaryLeaving=true;
  try{
    if(!await send('hideDictionary'))return;
    displayDictionary(false);
    refreshThemeCounts();
    next();
  }catch(err){toast(err.message,true);}
  finally{dictionaryLeaving=false;}
}
// 原有菜单照常处理目标页面。先让词库确认可以隐藏，再将这一点击交回菜单。
window.addEventListener('click',e=>{
  if(!dictionaryActive)return;
  const item=e.target.closest('#settings,#exitSettings,.settingsTabs button,#openDictionary,#nav [data-scope],#openRoom,#allPhotos,#newGroup,#nav [data-new],#themePhrases,#themePlans,#nav [data-sort-category]');
  if(item?.id===(dictionaryOptions?'dictionaryTab':'openDictionary'))return;
  if(!item||e.target.closest('[data-branch]'))return;
  e.preventDefault();e.stopImmediatePropagation();
  const toSettings=item.id==='settings'&&!dictionaryOptions;
  leaveDictionary(()=>{
    item.click();
    if(toSettings)$('#dictionaryTab')?.click();
  });
},true);
nav.addEventListener('contextmenu',e=>{
  if(!dictionaryActive||!e.target.closest('.groupNode'))return;
  e.preventDefault();e.stopImmediatePropagation();
  leaveDictionary(()=>e.target.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,clientX:e.clientX,clientY:e.clientY})));
},true);
async function run(task,{readOnly=false}={}){
  if(busy)return;
  busy=true;busyReadOnly=readOnly;
  try{await task();}
  catch(err){toast(err.message,true);}
  finally{
    busy=busyReadOnly=false;
    const resume=afterBusy;
    afterBusy=null;
    resume?.();
  }
}
async function scan(reset=false,savedConfig=null){
  const doc=reading.snapshot();
  const state=await send('refresh');
  photoIndexCache=null;
  // Refresh unregisters all local photos. Keep only installed thumbnails
  // with a matching version and font, including for in-flight requests.
  const keep=new Set(state.items.filter(t=>t.installed!==false).map(t=>imageKey(t,'horizontal','light',state.settings.font)));
  for(const cache of [images,loading])for(const key of cache.keys())if(!keep.has(key))cache.delete(key);
  lastScan=Date.now();
  setState(state,reset);
  // The saved draft already contains the exact bytes' text. Keep the native
  // editing session (undo, selection, scroll) when refreshing the library.
  if(doc&&reading.active&&doc.key===selected&&!(doc.config&&savedConfig===doc.key))
    await reading.display(doc);
}
let refreshing=null;
function refresh(manual=false){
  if(refreshing)return refreshing;
  refreshing=run(async()=>{
    $('#refresh').disabled=true;
    try{
      if(manual){
        clearPaneFrames();images.clear();loading.clear();sceneCache.clear();
        if(selected&&byId.has(selected))await send('resetPreview',{key:selected});
      }
      await scan();
      if(typeof refreshThemeCounts==='function')refreshThemeCounts();
      if(manual)toast(data.current?'主题库已刷新':data.error||'未能连接清风',!data.current);
    }finally{$('#refresh').disabled=false;}
  }).finally(()=>{refreshing=null;});
  return refreshing;
}
function apply(key){
  if(!paneOpen||selected!==key||pane.hidden)return;
  if(byId.get(key)?.installed===false){details(byId.get(key));return;}
  if(!data.current||!key||data.current===key)return;
  return run(async()=>{
    if(modal.open)modal.close();
    try{
      const state=await send('apply',{key,expected:data.current,intent:'pane'});
      selected=key;
      setState(state);
      toast('已使用 '+titleOf(byId.get(key)));
    }catch(err){await scan();throw err;}
  });
}
function favorite(t){
  return run(async()=>{
    const state=await send('favorite',{key:t.id,on:!fav(t)});
    setState(state);
    toast(fav(t)?'已加入收藏':'已取消收藏');
  });
}
function show(title,html,narrow=true){
  modal.className=narrow?'narrow':'';
  $('#content').innerHTML=`<div class="row"><h2>${esc(title)}</h2><button class="icon" id="close" title="关闭">${icon('close')}</button></div>`+html;
  $('#close').onclick=()=>modal.close();
  if(!modal.open)modal.showModal();
}
modal.addEventListener('close',()=>{
  if($('#toast').parentElement===modal)document.body.appendChild($('#toast'));
  dialogItem=null;
});
modal.addEventListener('click',e=>{
  if(e.target===modal&&!busy){
    const box=modal.getBoundingClientRect();
    if(e.clientX<box.left||e.clientX>box.right||e.clientY<box.top||e.clientY>box.bottom)modal.close();
  }
});
function showThemeFacts(t){
  const project=creator&&t.project?.editable?t.project:null;
  const source=project?'工程':t.builtin?'内置':'已安装';
  const created=project?project.tomlCreated:t.tomlCreated;
  const facts=[['作者',t.author||'未署名']];
  if(project?.firstDraft)facts.push(['首稿日期',project.firstDraft,'来自工程版本记录中的 0.0.1']);
  if(created>0)facts.push(['TOML 创建时间',when(created),source+'文件的系统创建时间，复制或重新安装后可能变化'+
    (project?.tomlModified?'。文件修改于 '+when(project.tomlModified):'')]);
  facts.push(['最近更新',when(t.updated)],['最近使用',when(seen(t))],['主题 ID',t.id]);
  if(t.project)facts.push([t.project.packageOnly?'成品路径':'工程路径',t.project.path]);
  $('#facts').innerHTML=facts.map(([key,val,hint])=>'<dt title="'+esc(hint)+'">'+key+'</dt><dd title="'+esc(hint)+'">'+esc(val)+'</dd>').join('');
}
function showPane(){
  closeReinstall();
  reading.sync();
  if(selected!==viewedTheme||!paneOpen||view==='names')viewedTheme=null;
  if(!$('#groupPhrasePane').hidden){
    pane.hidden=false;
    $('#togglePane').classList.add('selected');
    return;
  }
  const t=byId.get(selected);
  pane.hidden=view==='names'||!paneOpen||!t;
  $('#togglePane').classList.toggle('selected',!pane.hidden);
  $$('#gallery article').forEach(el=>el.classList.toggle('focused',!pane.hidden&&el.dataset.key===selected));
  if(pane.hidden){clearPaneFrames();return;}
  $('#paneTitle').textContent=titleOf(t);
  showMarketDetail(t);
  const badge=$('#stageBadge');
  badge.className='statusTag '+stageClasses(t);
  badge.textContent=!creator?(t.builtin?'内置':'已安装'):t.project?.shelved?'已停做':stageName(t);
  $('#versionNumber').textContent=versionOf(t);
  $('#paneTags').innerHTML=t.tags.map(themeTag).join('');
  $('#description').textContent=t.description;
  showWorkSummary(t);
  showMetadata(t);
  const usage=$('#paneUsage'),size=$('#paneSize');
  usage.querySelector('b').textContent=used(t);
  usage.title='最近使用 · '+when(seen(t));
  size.hidden=!data.current||t.installed===false||!(t.bytes>0);
  if(!size.hidden){
    const mib=t.bytes>=1048576;
    size.querySelector('b').textContent=mib?(t.bytes/1048576).toFixed(2):Math.ceil(t.bytes/1024);
    size.querySelector('span').textContent=mib?'MiB':'KiB';
    size.title='安装体积 · '+t.bytes.toLocaleString('zh-CN')+' 字节';
  }
  themeConfig.details(t);
  showThemeFacts(t);
  $('#paneActions').innerHTML=star(t)+'<button class="secondary" data-do="group" title="分组">'+icon('folder')+'<span>分组</span></button><div class="space"></div>'+
      (t.installed===false?'<button class="secondary" id="localAlbum">图片库</button>':
        '<button class="primary" data-do="use" id="useTheme" '+(!data.current||t.id===data.current?'disabled':'')+'>'+(t.id===data.current?'使用中':'使用主题')+'</button>');
  showThemeActions(t);
  shortcutHint($('#useTheme'),'useTheme',t.id===data.current?'使用中':'使用主题');
  shortcutHint($('#paneActions [data-do=fav]'),'favorite',fav(t)?'取消收藏':'收藏');
  shortcutHint($('#paneActions [data-do=group]'),'group');
  if(t.installed===false)$('#localAlbum').onclick=()=>$('#browsePhotos').click();
  if(creator&&hasLocal(data.settings))loadAlbum(t);
  updateSteps();
  drawPane();
}
let shownCase='', pendingDraw, liveDraw=0;
function stopDraw(){
  clearTimeout(pendingDraw);
  if(liveDraw){
    liveDraw=0;
    send('cancelExamples').catch(()=>{});
  }
}
function drawPane(force=false){
  const t=byId.get(selected);
  if(!t||pane.hidden)return;
  if(caseId!==t.id||!data.current||!data.settings.tools){caseId=t.id;contrast=false;}
  const windows=data.settings.windows;
  $('#currentPreview').hidden=t.installed===false&&!windows;
  $('#projectConfig').hidden=!$('#currentPreview').hidden||!themeConfig.available(t);
  if($('#currentPreview').hidden){clearPaneFrames();return;}
  $('[data-layout=expanded]').hidden=!windows;
  if(layout==='expanded'||t.installed===false)contrast=false;
  auxWindows.hidden=!windows;
  drawAux(t,force);
  $('#contrast').setAttribute('aria-pressed',String(contrast));
  $('#contrast').textContent=contrast?'返回预览':'编码对照';
  $('#contrast').title=contrast?'返回清风原生预览':layout==='expanded'?'横排和竖排支持编码对照':'对照三种编码显示方式，固定为 5 个候选';
  $('#previewTitle').textContent=contrast?'编码对照':t.installed===false?'工程预览':data.current?'清风预览':'离线缩略图';
  $('#fixedCount').hidden=!contrast;
  for(const b of $$('.detailBar button'))b.setAttribute('aria-pressed',b.classList.contains('selected'));
  $('#contrast').hidden=!creator||!data.settings.tools||t.installed===false;
  $('#contrast').disabled=!data.current||layout==='expanded';
  $('#quantity').disabled=contrast||(!data.current&&t.installed!==false&&layout!=='expanded');
  $('#quantity').hidden=contrast;
  $('#examples').hidden=!contrast;$('#nativeImage').hidden=contrast;
  if(contrast)return drawComparison(force);
  drawNative(t,force);
}
function drawComparison(force){
  const t=byId.get(selected);
  if(!t||pane.hidden)return;
  const key=JSON.stringify(['examples',t.id,t.version,layout,style]);
  if(!force&&key===shownCase)return;
  shownCase=key;
  stopDraw();
  const ticket=++drawNumber;
  const examples=$('#examples'), status=$('#sampleStatus');
  const cells=$$('#examples .detail');
  examples.classList.toggle('vertical',layout==='vertical');
  status.hidden=false;
  $('#retry').hidden=true;
  $('#sampleStatus span').textContent='正在渲染三种编码位置……';
  for(const el of cells){
    el.style.setProperty('--tint',t.bg);
    el.classList.toggle('vertical',layout==='vertical');
    el.classList.toggle('dark',style==='dark');
    el.classList.add('waiting');el.classList.remove('missing');el.querySelector('img').removeAttribute('src');
  }
  if(force)sceneCache.delete(key);
  const cached=sceneCache.get(key);
  if(cached){cached.forEach((src,i)=>paint(cells[i],src));status.hidden=true;return;}
  const frames=[],args={key:t.id, revision:t.revision, layout, style, force};
  pendingDraw=setTimeout(async()=>{
    liveDraw=ticket;
    try {
      const complete=await send('examples',args,(index,frame)=>{
        if(ticket===drawNumber){frames[index]=frame;paint(cells[index],frame);}
      });
      if(ticket!==drawNumber)return;
      if(!complete||cells.some(el=>el.classList.contains('waiting')))throw new Error('未取得完整预览');
      const valid=(await Promise.all(cells.map(checkCapture))).every(Boolean);
      if(ticket!==drawNumber)return;
      if(!valid){
        contrast=false;redrawTheme();
        toast('隔离窗口疑似采集异常，已返回清风原生预览。',true);
        return;
      }
      cacheScene(key,frames);
      status.hidden=true;
    }catch(err){
      if(ticket!==drawNumber)return;
      cells.filter(el=>el.classList.contains('waiting')).forEach(el=>paint(el,null));
      $('#sampleStatus span').textContent=err.message||'预览暂不可用。';
      $('#retry').hidden=false;
    }finally{
      if(liveDraw===ticket)liveDraw=0;
    }
  },125);
}
function clearPaneFrames(){
  stopDraw();
  stopAux();
  ++drawNumber;
  shownCase='';
  $('#nativeImage img').removeAttribute('src');
  $$('#examples img').forEach(el=>el.removeAttribute('src'));
}
$('#retry').onclick=()=>drawPane(true);
let redrawRequest=0;
async function redrawTheme(){
  const t=byId.get(selected);
  if(!t)return;
  const request=++redrawRequest;
  const thumbKey=imageKey(t,'horizontal','light');
  try{
    const skipped=await send('resetPreview',{key:t.id});
    if(skipped)toast('部分旧预览无法清理，请稍后重试。',true);
  }catch(err){toast(err.message,true);return;}
  for(const key of sceneCache.keys())if(JSON.parse(key)[1]===t.id)sceneCache.delete(key);
  images.delete(thumbKey);loading.delete(thumbKey);
  if(request!==redrawRequest||selected!==t.id||byId.get(t.id)!==t)return;
  clearPaneFrames();
  const card=$$('#gallery article').find(el=>el.dataset.key===t.id)?.querySelector('.preview');
  if(card)imageFor(t,'horizontal','light',true).then(url=>{if(card.isConnected)paint(card,url);});
  if(view==='names')drawNative(t,true);
  else drawPane(true);
}
$('#redraw').onclick=redrawTheme;
$$('.tabs button[data-layout],.tabs button[data-style]').forEach(btn=>btn.onclick=()=>{
  if(btn.dataset.style)style=btn.dataset.style;
  if(btn.dataset.layout){layout=btn.dataset.layout;drawStrip();}
  btn.parentElement.querySelectorAll('button').forEach(b=>b.classList.toggle('selected',b===btn));
  drawPane();
});
function details(t){
  if(!t)return;
  closeGroupPhrase(false);
  if(view==='names')changeView('compact');
  if(selected!==t.id||!paneOpen)remember();
  reading.leave();
  viewedTheme=selected=t.id;paneOpen=true;showPane();$('#paneBody').scrollTop=0;
}
$('#project').onclick=()=>run(()=>send('project',{key:selected}));
$('#togglePane').onclick=$('#hidePane').onclick=()=>{
  if(!$('#groupPhrasePane').hidden)return closeGroupPhrase();
  remember();paneOpen=!paneOpen;showPane();
};
$('#random').onclick=()=>{
  const rows=matching(), others=rows.filter(t=>t.id!==selected);
  const t=others.length?others[Math.floor(Math.random()*others.length)]:rows[0];
  if(!t)return;
  details(t);
  $$('#gallery article').find(a=>a.dataset.key===t.id)?.scrollIntoView({block:'nearest'});
};
$('#paneActions').addEventListener('click',e=>action(e,byId.get(selected)));
function groups(t){
  dialogItem=t;
  show('将「'+t.title+'」加入分组',data.groups.map(g=>
    `<label class="groupRow" style="padding-left:${4+g.ancestors.length*18}px" title="${esc(groupPath(g))}"><input type="checkbox" value="${g.id}" ${owns(g,t.id)?'checked':''}>${groupIcon(g.icon)}${esc(g.name)}</label>`).join('')+
    `<div class="actions"><button class="secondary" id="addGroup">${icon('add')}新建分组</button><div class="space"></div><button class="primary" id="done">完成</button></div>`);
  $('#done').onclick=()=>modal.close();
  $('#addGroup').onclick=()=>startGroup(t);
  const fields=$$('.groupRow input'),add=$('#addGroup');
  fields.forEach(input=>input.onchange=()=>{
    if(busy){input.checked=!input.checked;return;}
    const on=input.checked;
    run(async()=>{
      for(const el of [...fields,add])el.disabled=true;
      try{setState(await send('member',{key:t.id,gid:Number(input.value),on}));}
      catch(err){input.checked=!on;throw err;}
      finally{for(const el of [...fields,add])el.disabled=false;}
    });
  });
}
function removeGroup(g){
  if(!g||busy)return;
  $('#groupRemoval')?.remove();
  const box=document.createElement('section');
  box.id='groupRemoval';
  box.setAttribute('aria-label','删除分组');
  const page=[albumView,settingsPane,phrasePage].find(el=>!el.hidden);
  if(page)page.prepend(box);
  else $('#scroll').before(box);
  const children=data.groups.filter(child=>child.parent===g.id);
  const note=children.length?`其下的 ${children.length} 个直接子文件夹将连同内容上移一级。`:'';
  box.innerHTML=`<strong>删除「${esc(groupPath(g))}」分组？</strong><div>${note}主题本身不会被删除。</div>
    <div class="groupImpact" role="status">正在核对方案引用……</div>
    <div class="actions"><button id="keepGroup" class="secondary">取消</button><button id="confirmGroup" class="danger" disabled>确认删除</button></div>`;
  const confirm=$('#confirmGroup'),cancel=$('#keepGroup'),impact=box.querySelector('.groupImpact');
  cancel.onclick=()=>{box.remove();groupButton(g.id)?.focus({preventScroll:true});};
  cancel.focus({preventScroll:true});
  let confirmed=[];
  function error(e){impact.textContent=e.message;confirm.disabled=true;}
  send('groupImpact',{gid:g.id}).then(list=>{
    confirmed=list.map(r=>r.token);
    impact.innerHTML=[true,false].map(broken=>{
      const affected=list.filter(r=>r.broken===broken);
      if(!affected.length)return '';
      return `<b>${broken?'以下方案将失效并暂停执行':'以下方案包含上级分组，匹配范围可能缩小'}</b>`+
        affected.map(r=>`<div>${esc(r.name)}${r.via?' · '+esc(r.via):''}</div>`).join('');
    }).join('');
    confirm.disabled=false;
  }).catch(error);
  confirm.onclick=()=>run(async()=>{
    confirm.disabled=cancel.disabled=true;
    try{
      const state=await send('remove',{gid:g.id,confirmed});
      setState(state);box.remove();
      if(!phrasePage.hidden)$('#pmDetail')?.syncPlan?.();
    }catch(e){cancel.disabled=false;error(e);}
  });
}
/*GROUP_JS*/
/*PHRASES_JS*/
/*PLANS_JS*/
/*BATCH_JS*/
function action(e,t){
  const btn=e.target.closest('[data-do]');
  if(!btn||!t||btn.disabled)return;
  if(btn.dataset.do==='license'){
    details(t);
    (metaEditor.hidden?$('#licenseRead'):licenseSelect).scrollIntoView({block:'center'});
    return;
  }
  if(btn.dataset.do==='fav')favorite(t);
  if(btn.dataset.do==='group')groups(t);
  if(btn.dataset.do==='use'&&btn.closest('#paneActions'))apply(t.id);
}
$('#content').addEventListener('click',e=>action(e,dialogItem));
// 右栏首次展开会重排卡片，第二击可能落到另一款或刚出现的面板上。
let openingCard=null,selectingText=false;
gallery.addEventListener('mousedown',e=>{
  selectingText=e.button===0&&!!e.target.closest('.themeText,.themeTag span');
  // 双击仍交给大图预览，避免同时选中整词。
  if(selectingText&&e.detail>1)e.preventDefault();
});
document.addEventListener('click',e=>{
  const first=openingCard;
  openingCard=null;
  // 鼠标拖选结束时 WebView 也会派发 click，不能让它切换详情或勾选极简行。
  const dragged=selectingText&&e.detail===1&&gallery.contains(e.target)&&!getSelection().isCollapsed;
  selectingText=false;
  if(dragged){e.preventDefault();e.stopPropagation();return;}
  if(!first||e.detail!==2||modal.open||big.open||selected!==first.key)return;
  if(Math.hypot(e.clientX-first.x,e.clientY-first.y)>8)return;
  e.preventDefault();e.stopPropagation();openStage();
},true);
gallery.addEventListener('click',e=>{
  const article=e.target.closest('article');
  if(!article)return;
  if(e.target.closest('.themeTag'))return toggleTagFilter(e);
  const t=byId.get(article.dataset.key);
  if(e.target.closest('button'))return action(e,t);
  if(e.detail<2){
    if(pane.hidden&&e.detail===1)openingCard={key:t.id,x:e.clientX,y:e.clientY};
    details(t);
  }
  else if(e.detail===2){
    if(selected!==t.id||pane.hidden)details(t);
    openStage();
  }
});
gallery.addEventListener('dblclick',e=>{
  const row=e.target.closest('.nameRow');
  if(!row||e.target.matches('input'))return;
  remember();
  selected=row.querySelector('input').dataset.key;
  openStage();
});
gallery.addEventListener('keydown',e=>{
  if(e.key==='Enter'&&e.target.matches('article'))details(byId.get(e.target.dataset.key));
});
nav.addEventListener('click',e=>{
  if(e.target.closest('#themePhrases'))return openThemePhrases();
  if(e.target.closest('#themePlans'))return openThemePlans();
  const branch=e.target.closest('[data-branch]');
  if(branch)return toggleBranch(+branch.dataset.branch);
  if(e.target.closest('#newGroup,[data-new]'))return startGroup();
  if(e.target.closest('[data-fold]'))return toggleCategory(e.target.closest('[data-fold]').dataset.fold);
  const item=e.target.closest('[data-scope]');
  if(item){
    if(albumView.hidden)choose(item.dataset.scope);
    else {leaveAlbum();withoutTravel(()=>choose(item.dataset.scope));}
  }
});
$('#remove').onclick=()=>removeGroup(activeGroup());
$('#active').onclick=()=>details(byId.get(data.current));
$('#refresh').onclick=()=>refresh(true);
$('#clear').onclick=()=>{q.value='';render(true);q.focus();};
q.oninput=()=>render(true);

// 三个搜索框共用浮层，筛选仍由各自的 input 处理。只提交完成的输入。
const showSearchHistory=(()=>{
  const menu=$('#recentSearches'),list=$('#searchOptions'),clear=$('#clearSearches');
  const fields=new Map([[q,'themes'],[$('#photoQuery'),'photos'],[$('#roomQuery'),'room']]);
  const pending=new Map();
  let current=null,index=-1,historyRequest=0;
  function close(){
    if(!current)return;
    current.setAttribute('aria-expanded','false');
    current.removeAttribute('aria-activedescendant');
    current=null;index=-1;menu.hidden=true;list.replaceChildren();
  }
  function show(field,explicit=false){
    close();
    const items=data.settings?.searchHistory?.[fields.get(field)]||[];
    if(!data.settings?.searchLimit||(!items.length&&!explicit)||document.activeElement!==field)return;
    clear.hidden=!items.length;
    $('#searchEmpty').hidden=!!items.length;
    const rect=(field.closest('label')||field).getBoundingClientRect();
    const width=Math.min(innerWidth-16,Math.max(rect.width,210));
    Object.assign(menu.style,{width:width+'px',left:Math.min(rect.left,innerWidth-width-8)+'px',top:rect.bottom+4+'px'});
    list.innerHTML=items.map((term,i)=>`<div id="recentTerm${i}" role="option" aria-selected="false">
      ${icon('time')}<span class="truncate" title="${esc(term)}">${esc(term)}</span>
      <button type="button" tabindex="-1" class="removeTerm" title="删除这条记录（Shift+Delete）" aria-label="删除搜索记录：${esc(term)}">${icon('close')}</button></div>`).join('');
    current=field;menu.hidden=false;list.scrollTop=0;
    field.setAttribute('aria-expanded','true');
  }
  async function save(field,term){
    if(!data.settings?.searchLimit||term.length>512)return;
    const request=++historyRequest;
    try{
      const history=await send('searchHistory',{scope:fields.get(field),term});
      if(request!==historyRequest||!data.settings?.searchLimit)return;
      data.settings.searchHistory=history;
      if(current!==field||document.activeElement!==field||index>=0)return;
      // 重选已有词条后，保存回执可能在删除按钮按下和松开之间到达。
      // 列表没变时保留原节点，否则浏览器会丢掉这次点击。
      const items=history[fields.get(field)]||[];
      if(items.length!==list.children.length||
         items.some((term,i)=>list.children[i].querySelector('span').textContent!==term))show(field);
    }catch(err){toast(err.message,true);}
  }
  function cancel(field){
    clearTimeout(pending.get(field));
    pending.delete(field);
  }
  function commit(field){
    if(!pending.has(field))return;
    cancel(field);
    const term=field.value.trim();
    if(term)save(field,term);
  }
  function schedule(field){
    cancel(field);
    if(data.settings?.searchLimit&&field.value.trim())
      pending.set(field,setTimeout(()=>commit(field),1200));
  }
  function choose(option){
    const field=current;
    field.value=option.querySelector('span').textContent;
    field.dispatchEvent(new Event('input',{bubbles:true}));
    field.select();
    commit(field);
  }
  function highlight(i){
    list.children[index]?.setAttribute('aria-selected','false');
    index=i;
    const option=list.children[i];
    option.setAttribute('aria-selected','true');
    current.setAttribute('aria-activedescendant',option.id);
    option.scrollIntoView({block:'nearest'});
  }
  async function removeTerm(option,keyboard=false){
    const field=current,term=option.querySelector('span').textContent;
    if(document.activeElement===clear)field.focus({preventScroll:true});
    if(field.value.trim().toLowerCase()===term.toLowerCase())cancel(field);
    const request=++historyRequest;
    try{
      const history=await send('removeSearchTerm',{scope:fields.get(field),term});
      if(request!==historyRequest||!data.settings?.searchLimit)return;
      data.settings.searchHistory=history;
      if(current!==field||document.activeElement!==field)return;
      const top=list.scrollTop,previous=index;
      show(field,true);
      list.scrollTop=top;
      if(keyboard&&previous>=0&&list.children.length)highlight(Math.min(previous,list.children.length-1));
    }catch(err){toast(err.message,true);}
  }
  // 按下鼠标时保留输入焦点，让点击和滚动先完成。
  menu.onmousedown=e=>e.preventDefault();
  list.onclick=e=>{
    const option=e.target.closest('[role=option]');
    if(!option)return;
    if(e.target.closest('.removeTerm'))removeTerm(option);
    else choose(option);
  };
  clear.onclick=()=>{
    const field=current;
    cancel(field);save(field,'');
    field.focus();close();
  };
  clear.onblur=e=>{if(current&&e.relatedTarget!==current){commit(current);close();}};
  clear.onkeydown=e=>{
    if(e.key!=='Escape'&&!(e.key==='Tab'&&e.shiftKey))return;
    e.preventDefault();e.stopPropagation();
    current.focus();if(e.key==='Escape')close();
  };
  window.addEventListener('resize',close);
  for(const field of fields.keys()){
    const button=document.createElement('button');
    button.type='button';button.className='searchHistoryButton';button.hidden=true;
    button.title='搜索历史';button.setAttribute('aria-label',button.title);
    button.setAttribute('aria-controls',menu.id);
    button.innerHTML=icon('history');
    button.onmousedown=e=>e.preventDefault();
    button.onclick=e=>{
      e.preventDefault();
      if(field.disabled)return;
      if(current===field){close();return;}
      commit(field);field.focus();show(field,true);
    };
    const label=field.closest('label');
    if(label)label.append(button);else field.after(button);
    field.setAttribute('role','combobox');
    field.setAttribute('aria-controls',list.id);
    field.setAttribute('aria-expanded','false');
    field.onclick=()=>show(field,true);
    field.addEventListener('compositionstart',()=>{cancel(field);close();});
    field.addEventListener('compositionend',e=>{if(e.data)schedule(field);});
    field.addEventListener('input',e=>{
      if(e.isComposing)cancel(field);else schedule(field);
      close();
    });
    field.addEventListener('blur',e=>{
      if(e.relatedTarget===clear)return;
      commit(field);close();
    });
    field.addEventListener('keydown',e=>{
      if(e.isComposing||e.keyCode===229||e.altKey||e.ctrlKey||e.metaKey)return;
      if(e.key==='Tab'&&current&&!clear.hidden&&!e.shiftKey)clear.focus();
      else if(e.key==='Delete'&&e.shiftKey&&index>=0){
        if(!e.repeat)removeTerm(list.children[index],true);
      }else if(e.key==='Enter'){
        if(index>=0)choose(list.children[index]);
        else{commit(field);close();}
      }else if(e.key==='Escape'&&current)close();
      else if(e.key==='ArrowDown'||e.key==='ArrowUp'){
        if(!current)show(field);
        if(!current||!list.children.length)return;
        highlight(e.key==='ArrowDown'?(index+1)%list.children.length:index<=0?list.children.length-1:index-1);
      }else return;
      e.preventDefault();e.stopPropagation();
    });
  }
  return show;
})();
sort.onchange=()=>activeGroup()?changeGroupOrder(sort.value):render(true);
stage.onchange=()=>render(true);
licenseFilter.onchange=()=>{licenseScope=licenseFilter.value;render(true);};
for(const name of views)$('#'+name).onclick=()=>changeView(name);
$('#filters').onclick=e=>{
  if(e.target.closest('#toggleTags')){
    const open=!$('#filters').classList.toggle('folded');
    updateTagFilters();
    send('tagFiltersExpanded',{open}).catch(e=>toast('未能保存标签栏展开状态。'+e.message,true));
    return;
  }
  toggleTagFilter(e);
};
$('#paneTags').onclick=$('#stageTags').onclick=toggleTagFilter;
function toggleTagFilter(e){
  const button=e.target.closest('[data-tag]');
  if(!button)return;
  const selection=getSelection();
  if(e.detail&&!selection.isCollapsed&&button.contains(selection.anchorNode))return;
  const key=button.dataset.tag;
  const focusCard=e.detail===0&&button===document.activeElement&&button.closest('article')?.dataset.key;
  remember();
  if(button.classList.contains('themeTag')){
    const cancel=tags.size===1&&tags.has(key);
    tags.clear();
    if(!cancel)tags.add(key);
  }
  else if(!key)tags.clear();
  else if(tags.has(key))tags.delete(key);
  else tags.add(key);
  render(true);
  if(focusCard){
    const card=$$('#gallery article').find(a=>a.dataset.key===focusCard);
    [...(card?.querySelectorAll('.themeTag')||[])].find(b=>b.dataset.tag===key)?.focus();
  }
}
window.addEventListener('keydown',e=>{
  if(dictionaryActive){
    if(dictionaryOptions&&e.key==='Escape'){$('#exitSettings').click();return;}
    if(shortcutAction(e)==='settings'){e.preventDefault();requestSettings();}
    return;
  }
  if(groupDrag?.active){
    if(e.key==='Escape'){e.preventDefault();cancelGroupDrag();}
    return;
  }
  if(!room.hidden){
    if(e.key==='Escape'&&!e.isComposing&&e.keyCode!==229&&!e.repeat){e.preventDefault();leaveRoom();}
    return;
  }
  if(e.target.closest?.('#metaEditor'))return;
  if(modal.open||e.isComposing||e.keyCode===229||big.open||e.defaultPrevented)return;
  if(e.key==='Escape'&&$('#cancelReinstall')?.getClientRects().length){e.preventDefault();$('#cancelReinstall').click();return;}
  if(e.key==='Escape'&&$('#keepGroup')?.getClientRects().length){e.preventDefault();$('#keepGroup').click();return;}
  if(settingsPane.hidden&&shortcutAction(e)==='settings'){
    e.preventDefault();
    if(!e.repeat)requestSettings();
    return;
  }
  if(!$('#phrasePage').hidden){
    if(e.key==='Escape'){
      e.preventDefault();
      if(!busy&&!e.repeat)phraseEscape();
    }
    else if($('#pmGuard'))return;
    else if(e.ctrlKey&&e.key.toLowerCase()==='f'){e.preventDefault();($('#pmPicker:not([hidden]) #pmFind')||$('#pmSearch'))?.focus();}
    else if(e.key==='F5'){e.preventDefault();$('#pmRefresh')?.click();}
    return;
  }
  if(!$('#groupPhrasePane').hidden){
    if(e.key==='Escape'&&!busy){e.preventDefault();closeGroupPhrase();return;}
    if(e.target.closest?.('#groupPhrasePane'))return;
  }
  if(!settingsPane.hidden&&albumView.hidden){
    if(e.key==='Escape'&&$('#storagePrefs:not([hidden]) #previewConfirm:not([hidden])')){
      e.preventDefault();$('#cancelPreviewClear').click();return;
    }
    if(e.key==='Escape'&&!$('#storagePrefs')?.hidden&&$('#cancelClearBackups')){
      e.preventDefault();$('#cancelClearBackups').click();return;
    }
    if(e.key==='Escape'||shortcutAction(e)==='settings'){
      e.preventDefault();$('#exitSettings').click();return;
    }
    return;
  }
  if(albumView.hidden&&reading.key(e))return;
  if(albumView.hidden&&!navDrag&&!$('#groupDraft')&&runShortcut(e))return;
  if(view==='names'&&albumView.hidden&&e.target.tagName!=='INPUT'&&e.ctrlKey&&e.key.toLowerCase()==='a'){
    e.preventDefault();$('#allNames').checked=true;$('#allNames').onchange();return;
  }
  if(view!=='names'&&albumView.hidden&&paneOpen&&e.target.tagName!=='INPUT'&&e.target.tagName!=='SELECT'&&['ArrowLeft','ArrowRight'].includes(e.key)){
    e.preventDefault();stepTheme(e.key==='ArrowLeft'?-1:1);return;
  }
  if(!$('#album').hidden){albumKey(e);return;}
  if(e.key==='Escape'&&q.value)$('#clear').click();
});
window.addEventListener('focus',()=>{
  if(dictionaryActive)return;
  if(!busy&&!phrasePage.hidden&&phrasePage.dataset.nav==='themePlans')$('#pmDetail')?.syncPlan?.();
  if(!room.hidden||roomPending||!$('#phrasePage').hidden||!$('#groupPhrasePane').hidden)return;
  if(lastScan&&!busy&&dropHint.hidden&&!modal.open&&!big.open&&settingsPane.hidden&&!navDrag&&!groupDrag&&!$('#groupDraft')&&$('#album').hidden&&!reading.active&&Date.now()-lastScan>3000)refresh();
});
/*WORKS_JS*/
/*MODE_JS*/
/*ROOM_JS*/
refresh().then(restoreView).finally(()=>requestAnimationFrame(()=>{
  bridge.postMessage({id:0,op:'ready'});
  dictionaryReady=true;
  if(data.settings)syncDictionaryAvailability();
}));
