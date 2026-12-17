'use strict';
const $ = q => document.querySelector(q), $$ = q => [...document.querySelectorAll(q)];
const esc = s => String(s ?? '').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
const symbols = {
  rowView:'M3 6h18v12H3zM9 6v12M15 6v12',
  colView:'M6 3h12v18H6zM6 9h12M6 15h12',
  sun:'M16 12a4 4 0 1 1-8 0 4 4 0 0 1 8 0M12 2v2M12 20v2M2 12h2M20 12h2M5 5l1.5 1.5M17.5 17.5 19 19M5 19l1.5-1.5M17.5 6.5 19 5',
  moon:'M20.5 14A9 9 0 0 1 10 3.5 9 9 0 1 0 20.5 14Z',
  collapse:'M9 3v6H3M15 3v6h6M3 15h6v6M21 15h-6v6',
  phrase:'M4 4h16v13H9l-5 4zM8 9h8M8 13h4',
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
  expand:'M3 9V3h6M15 3h6v6M21 15v6h-6M9 21H3v-6',
  star:'M12 2.5l3 6.2 6.8 1-4.9 4.8 1.2 6.7-6.1-3.1-6.1 3.1 1.2-6.7-4.9-4.8 6.8-1z',
  work:'M3 21l1-5L17 3q1.5-1.5 3 0l1 1q1.5 1.5 0 3L8 20zM14 6l4 4M4 16l4 4M13 21h8',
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
  const req=requests.get(data.id);
  if(!req) return;
  if(data.frame&&req.onFrame){req.onFrame(data.index,data.frame);return;}
  requests.delete(data.id);
  if(data.error) req.reject(new Error(data.error)); else req.resolve(data.data);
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
let initialized=false,creator=false,preview=true;
const stage=$('#stage'), pane=$('#pane'), pad=$('#pad');
const stageNames={first:'首发定稿',release:'已定稿',draft:'未定稿',candidate:'首发候选',builtin:'内置',other:'其他',unknown:'未知'};
const isFinal=t=>['first','release'].includes(t.stage);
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
function setState(state,reset=false){
  if(data.settings&&(JSON.stringify(data.settings.directories)!==JSON.stringify(state.settings.directories)||data.settings.workspace!==state.settings.workspace||data.settings.creator!==state.settings.creator))resetTravel();
  const wasTrying=!!data.trial;
  if(!initialized){view=state.view||'compact';initialized=true;q.focus({preventScroll:true});}
  data=state;
  syncMode(state.settings);
  byId=new Map(data.items.map(t=>[t.id,t]));
  if(!byId.has(selected)||data.trial||wasTrying)selected=data.current||data.trial?.active||data.items[0]?.id;
  if(wasTrying&&!data.trial)pad.value='';
  if(data.trial)paneOpen=true;
  searchTerms=new Map(data.items.map(t=>[t.id,[t.id,t.label,t.author,t.description,t.version,...t.tags,...t.spelling].map(normalize)]));
  syncPicks();
  if(scope.startsWith('g:')&&!activeGroup()||(scope==='local'&&!hasLocal(state.settings))||(scope==='shelf'&&!hasShelf(state.items)))scope='all';
  if(scope.startsWith('s:')&&!data.items.some(t=>t.mine&&'s:'+t.series===scope)) scope='all';
  if(scope.startsWith('a:')&&!data.items.some(t=>authorKey(t)===scope))scope='all';
  document.body.classList.toggle('online',!!state.current);
  $('#status').textContent=state.current?'清风已连接':'清风未连接';
  $('.connection i').title=$('#status').textContent;
  $('.now').hidden=!state.current;
  $('#notice').hidden=!!state.current;
  $('#notice').textContent=state.items.length?'清风未连接，正在浏览本地工程。':'请打开清风输入法，或在设置中选择程序路径后刷新。';
  $('#notice').title=state.error||'';
  if(state.error?.startsWith('试打设置尚未恢复'))$('#notice').textContent=state.error;
  $('#active').textContent=byId.has(state.current)?titleOf(byId.get(state.current)):'';
  $('#active').title='查看当前主题 · '+$('#active').textContent;
  $('#back').hidden=!byId.has(state.previous);
  $('#back').title=byId.has(state.previous)?'返回 '+titleOf(byId.get(state.previous)):'';
  $('#import').disabled=!state.current||!!state.trial;
  document.body.classList.toggle('trying',!!state.trial);
  if(!state.trial)setWide(false);
  $('#activeLabel').textContent=state.trial?'正在试打':'正在使用';
  $('#returnInfo').textContent=state.trial?'退出后恢复 '+(byId.get(state.trial.original)?.title||state.trial.original):'';
  $('#tryText').textContent=state.trial?'退出试打':'临时试打';
  $('#try').disabled=!state.current&&!state.trial;
  $('#typing').hidden=!state.trial;
  $('#inspection').hidden=!!state.trial;
  $('#togglePane').disabled=!!state.trial;
  $('#hidePane').hidden=!!state.trial;
  pad.disabled=!data.current;
  if(state.notice)toast(state.notice);
  renderNav();
  render(reset);
  showPane();
}
/*NAVIGATION_JS*/
function renderNav(){
  const old=nav.scrollTop;
  const draft=nav.querySelector('#groupDraft'), focused=draft?.contains(document.activeElement);
  const link=(key,name,count,symbol,marker='')=>{
    if(scope===key) $('#heading').textContent=name;
    return `<button class="navItem ${albumView.hidden&&key===scope?'selected':''} ${marker?'series':''}" data-scope="${esc(key)}" title="${esc(name)}">${marker||icon(symbol)}<span>${esc(name)}</span><small>${count}</small></button>`;
  };
  const all=data.items;
  let html=link('all','全部主题',all.length,'grid')+
      '<button class="navItem" id="openRoom" title="试打室 · 使用日用清风，退出后恢复设置" '+(data.current?'':'disabled')+'>'+icon('keyboard')+'<span>试打室</span></button>'+
      (data.trial||!creator||!hasPhotos(data.settings)?'':'<button class="navItem '+(albumView.hidden?'':'selected')+'" id="allPhotos" title="图片库">'+icon('photos')+'<span>图片库</span></button>')+
      link('fav','我的收藏',all.filter(fav).length,'star')+
      link('recent','最近使用',all.filter(seen).length,'time')+
      (creator?link('mine','我的作品',all.filter(t=>t.mine).length,'work')+
      (hasLocal(data.settings)?link('local','未安装',all.filter(t=>t.installed===false).length,'folder'):'')+
      (hasShelf(all)?link('shelf','已停做',all.filter(t=>t.project?.shelved).length,'time'):''):'');
  html='<div id="mainNav">'+html+'</div>';
  html+='<div class="navTitle">我的分组<button class="icon" title="新建分组" id="newGroup">'+icon('add')+'</button></div>';
  for(const g of data.groups) html+=link('g:'+g.id,g.name,g.members.filter(id=>byId.has(id)).length,'folder');
  if(!data.groups.length) html+=`<button class="navItem" title="新建分组" data-new>${icon('folder')}<span>新建分组</span></button>`;
  html+=categorySection('authors','主题作者',all,link);
  if(creator)html+=categorySection('series','作品系列',all,link);
  nav.innerHTML=html;
  arrangeMainNav();
  if(draft){
    mountGroupDraft(draft);
    if(focused)draft.querySelector('input').focus({preventScroll:true});
  }
  nav.scrollTop=old;
  $('#openRoom').onclick=openRoom;
  syncShortcutHints();
  if($('#allPhotos'))$('#allPhotos').onclick=globalAlbum;
  syncGroupSort();
}
function choose(key){
  remember();
  scope=key; tags.clear(); q.value='';stage.value='all';
  if(key==='recent') sort.value='recent';
  renderNav();render(true);
}
function matching(){
  const words=q.value.trim().split(/\s+/).map(normalize).filter(Boolean);
  const group=activeGroup();
  return data.items.filter(t=>{
    if(view==='names'&&!matchesInstall(t))return false;
    if(scope==='fav'&&!fav(t)||scope==='mine'&&!t.mine||scope==='recent'&&!seen(t)) return false;
    if(scope==='local'&&t.installed!==false||scope==='shelf'&&!t.project?.shelved)return false;
    if(scope.startsWith('s:')&&(!t.mine||t.series!==scope.slice(2)))return false;
    if(scope.startsWith('a:')&&authorKey(t)!==scope)return false;
    if(group&&!owns(group,t.id)) return false;
    if(stage.value==='release'&&!isFinal(t))return false;
    if(stage.value==='first'&&t.stage!=='first')return false;
    if(stage.value==='draft'&&!['draft','candidate'].includes(t.stage))return false;
    if(stage.value==='other'&&t.mine)return false;
    if(![...tags].every(tag=>t.tags.includes(tag))) return false;
    return words.every(word=>searchTerms.get(t.id).some(field=>field.includes(word)));
  }).sort(themeOrder(group,sort.value));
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
const imageKey=(t,layout,style)=>[t.revision,layout,style].join('/');
async function imageFor(t,layout,style){
  const id=imageKey(t,layout,style);
  if(images.has(id)) return images.get(id);
  if(loading.has(id)) return loading.get(id);
  const pending=send('preview',{key:t.id,layout,style}).then(url=>{
    if(url) images.set(id,url);
    return url;
  }).catch(()=>null).finally(()=>loading.delete(id));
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
  while(visible.size){
    const el=visible.values().next().value; visible.delete(el);
    if(!el.isConnected)continue;
    observer.unobserve(el);
    const t=byId.get(el.closest('article').dataset.key);
    if(t)paint(el,await imageFor(t,'horizontal','light'));
  }
  rendering=false;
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
function card(t){
  const active=t.id===data.current;
  const tag=s=>'<span class="themeText">'+esc(s)+'</span>';
  const tags=t.tags.filter(s=>s!==t.series).slice(0,3).map(tag).join('');
  const origin=t.series||(t.builtin?'内置':t.author||'用户');
  const extra=sort.value==='used'?used(t)+' 次':when(t.updated,true);
  const mark=`<span class="version themeText ${isFinal(t)?'final':t.mine?'draft':''}" title="${stageNames[t.stage]||'未分类'}">${esc(versionOf(t))}</span>`;

  return `<article tabindex="0" data-key="${esc(t.id)}" class="${active?'current':''} ${paneOpen&&t.id===selected?'focused':''}" aria-label="${esc(t.label)}">
    <div class="preview waiting" style="--tint:${t.bg}"><img draggable="false" alt="">${t.installed===false?'<small class="onlyLocal">未安装</small>':''}${active?'<span class="using">'+icon('check')+(data.trial?'试打中':'使用中')+'</span>':''}</div>
    <div class="cardFoot"><div class="labels" title="${esc(t.id)}&#10;${creator?esc(stageNames[t.stage])+" · ":""}更新于 ${esc(when(t.updated))}"><strong class="truncate"><span class="themeText">${esc(t.title)}</span></strong>
    <small><span class="truncate"><span class="themeText">${esc(origin)}</span></span>${mark}<time class="themeText">${extra}</time></small></div>
    <div class="detailTags">${tags}</div>${star(t)}
    <button class="icon" data-do="group" title="加入或移出分组">${icon('group')}</button>
    </div>
    <div class="gridInfo"><p>${t.description?'<span class="themeText">'+esc(t.description)+'</span>':''}</p><div class="tags">${t.tags.map(tag).join('')}</div></div></article>`;
}
function render(reset=false){
  if(groupDrag)cancelGroupDrag();
  const rows=matching();
  if(view!=='names'&&!data.trial&&paneOpen&&rows.length&&!rows.some(t=>t.id===selected)){
    selected=rows[0].id;showPane();$('#paneBody').scrollTop=0;
  }
  $('#clear').hidden=!q.value; $('#searchKey').hidden=!!q.value||!$('#searchKey').textContent;
  $('#count').textContent=rows.length+' 款';
  const filters=$('#filters');
  if(!filters.children.length){
    filters.innerHTML=['全部','浅色','深色','动态','随机','图片'].map((name,i)=>
      `<button data-tag="${name}" class="filter" title="${i?'可多选，同时满足已选条件':'清除筛选条件'}">${i?icon('tick'):''}${name}</button>`).join('');
  }
  for(const button of filters.children){
    const pressed=button.dataset.tag==='全部'?!tags.size:tags.has(button.dataset.tag);
    button.classList.toggle('selected',pressed);
    button.setAttribute('aria-pressed',String(pressed));
  }
  for(const name of views)$('#'+name).classList.toggle('selected',view===name);
  $('#batchBar').hidden=view!=='names';
  $('#togglePane').hidden=$('#random').hidden=view==='names';
  $('#random').disabled=!rows.length;
  $('#random').title=data.trial?'在筛选结果中随机试打一款':'从筛选结果中随机查看一款';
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
    const filtered=q.value||tags.size||stage.value!=='all'||(view==='names'&&installFilter.value!=='all');
    const title=filtered?'没有匹配的主题':scope==='fav'?'还没有收藏':activeGroup()?'这个分组还没有主题':'暂无主题';
    const text=filtered?'试试更短的关键词，或清除筛选。':scope==='fav'?'点击主题卡片上的星标收藏。':activeGroup()?'点击主题卡片的文件夹图标即可加入。':'确认清风正在运行，然后刷新主题库。';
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

async function run(task){
  if(busy)return;
  busy=true;
  try{await task();}
  catch(err){toast(err.message,true);}
  finally{busy=false;}
}
async function scan(reset=false){
  const state=await send('refresh');
  photoIndexCache=null;
  for(const t of state.items)if(t.installed===false)images.delete(imageKey(t,'horizontal','light'));
  lastScan=Date.now();
  setState(state,reset);
}
let refreshing=null;
function refresh(manual=false){
  if(refreshing)return refreshing;
  refreshing=run(async()=>{
    $('#refresh').disabled=true;
    try{
      if(manual){images.clear();clearPaneFrames();}
      await scan();
      if(manual)toast(data.current?'主题库已刷新':data.error||'未能连接清风',!data.current);
    }finally{$('#refresh').disabled=false;}
  }).finally(()=>{refreshing=null;});
  return refreshing;
}
function apply(key){
  if(preview&&(!paneOpen||selected!==key||pane.hidden))return;
  if(data.trial)return tryTheme(key);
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
function showPane(){
  const t=byId.get(selected);
  pane.hidden=view==='names'||!paneOpen||!t;
  $('#togglePane').classList.toggle('selected',!pane.hidden);
  $$('#gallery article').forEach(el=>el.classList.toggle('focused',!pane.hidden&&el.dataset.key===selected));
  $('#try').disabled=!data.trial&&(!data.current||(!pane.hidden&&t.installed===false));
  if(pane.hidden){clearPaneFrames();return;}
  $('#paneTitle').textContent=titleOf(t);
  const badge=!creator?(t.builtin?'内置':'已安装'):t.project?.shelved?'已停做':stageNames[t.stage]||'未分类';
  $('#paneVersion').innerHTML=`<span class="statusTag ${isFinal(t)?'final':t.mine?'draft':''}">${badge}</span> ${esc(versionOf(t))}`;
  $('#paneTags').innerHTML=t.tags.map(s=>'<span>'+esc(s)+'</span>').join('');
  $('#description').textContent=t.description;
  showMetadata(t);
  const facts=[['作者',t.author||'未署名'],['最近更新',when(t.updated)],['最近使用',when(seen(t))],
    ['使用记录',used(t)+' 次'],['主题 ID',t.id]];
  if(t.bytes)facts.push(['安装体积',t.bytes>=1048576?(t.bytes/1048576).toFixed(2)+' MiB':Math.ceil(t.bytes/1024)+' KiB']);
  if(t.project)facts.push(['工程路径',t.project.path]);
  $('#facts').innerHTML=facts.map(([key,value])=>`<dt>${key}</dt><dd>${esc(value)}</dd>`).join('');
  $('#project').hidden=!t.project;
  $('#project').title=t.project?'在 '+data.settings.fileManager+' 打开 '+t.project.path:'';
  $('#paneActions').innerHTML=star(t)+`<button class="secondary" data-do="group">${icon('folder')}分组</button><div class="space"></div>`+
    (data.trial?`<button class="primary" id="finish">退出并还原</button>`:t.installed===false?'<button class="secondary" id="localAlbum">图片库</button>':
     `<button class="secondary" id="trialHere" ${data.current?'':'disabled'}>试打</button><button class="primary" data-do="use" ${!data.current||t.id===data.current?'disabled':''}>${t.id===data.current?'当前':'使用'}</button>`);
  if(preview){
    $('#paneActions').innerHTML=star(t)+'<button class="secondary" data-do="group" title="分组">'+icon('folder')+'<span>分组</span></button><div class="space"></div>'+
      (t.installed===false?'<button class="secondary" id="localAlbum">图片库</button>':
        '<button class="primary" data-do="use" id="useTheme" '+(!data.current||t.id===data.current?'disabled':'')+'>'+(t.id===data.current?'使用中':'使用主题')+'</button>');
  }
  if(!data.trial)showThemeActions(t);
  if(data.trial)$('#finish').onclick=finishTrial;
  else if(t.installed===false)$('#localAlbum').onclick=()=>$('#browsePhotos').click();
  else if(!preview)$('#trialHere').onclick=()=>tryTheme(t.id);
  if(data.trial){clearPaneFrames();return;}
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
  if(!t||data.trial||pane.hidden)return;
  if(caseId!==t.id||!data.current||!data.settings.tools){caseId=t.id;contrast=false;}
  $('#currentPreview').hidden=t.installed===false;
  if(t.installed===false){clearPaneFrames();return;}
  $('#contrast').setAttribute('aria-pressed',String(contrast));
  $('#contrast').textContent=contrast?'返回原生预览':'编码对照';
  $('#currentPreview .sectionHead strong').textContent=contrast?'隔离对照 · 5 候选':data.current?'清风预览':'离线缩略图';
  $('#contrast').hidden=!creator||!data.settings.tools;
  $('#contrast').disabled=!data.current;
  $('#quantity').disabled=contrast||!data.current;
  $('#quantity').hidden=contrast;
  $('#examples').hidden=!contrast;$('#nativeImage').hidden=contrast;
  if(contrast)return drawComparison(force);
  drawNative(t,force);
}
function drawComparison(force){
  const t=byId.get(selected);
  if(!t||data.trial||pane.hidden)return;
  const key=JSON.stringify([t.id,t.revision,layout,style]);
  if(!force&&key===shownCase)return;
  shownCase=key;
  stopDraw();
  const ticket=++drawNumber;
  const examples=$('#examples'), status=$('#sampleStatus');
  const cells=$$('#examples .detail');
  examples.classList.toggle('vertical',layout==='vertical');
  status.hidden=false;
  $('#retry').hidden=true;
  $('#sampleStatus span').textContent='正在渲染三种编码位置…';
  for(const el of cells){
    el.style.setProperty('--tint',t.bg);
    el.classList.toggle('vertical',layout==='vertical');
    el.classList.toggle('dark',style==='dark');
    el.classList.add('waiting');el.classList.remove('missing');el.querySelector('img').removeAttribute('src');
  }
  const args={key:t.id, revision:t.revision, layout, style};
  pendingDraw=setTimeout(async()=>{
    liveDraw=ticket;
    try {
      const complete=await send('examples',args,(index,frame)=>{
        if(ticket===drawNumber){paint(cells[index],frame);checkCapture(cells[index],ticket);}
      });
      if(ticket!==drawNumber)return;
      if(!complete||cells.some(el=>el.classList.contains('waiting')))throw new Error('未取得完整预览');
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
  ++drawNumber;
  shownCase='';
  $('#nativeImage img').removeAttribute('src');
  $$('#examples img').forEach(el=>el.removeAttribute('src'));
}
$('#retry').onclick=()=>drawPane(true);
$('#redraw').onclick=()=>drawPane(true);
$$('.tabs button').forEach(btn=>btn.onclick=()=>{
  if(btn.dataset.style)style=btn.dataset.style;
  if(btn.dataset.layout)layout=btn.dataset.layout;
  btn.parentElement.querySelectorAll('button').forEach(b=>b.classList.toggle('selected',b===btn));
  drawPane();
});
function details(t){
  if(!t)return;
  if(view==='names')changeView('compact');
  if(data.trial)return tryTheme(t.id);
  if(selected!==t.id||!paneOpen)remember();
  selected=t.id;paneOpen=true;showPane();$('#paneBody').scrollTop=0;
}
function tryTheme(key){
  if(byId.get(key)?.installed===false)return toast('这款作品尚未安装，可先看图片库。');
  if(!data.current||!byId.has(key))return;
  return run(async()=>{
    const starting=!data.trial;
    try{
      const state=await send('trial',{key,expected:data.current});
      setState(state);
      if(starting)pad.value='';
      $('#paneBody').scrollTop=0;
      pad.focus({preventScroll:true});
    }catch(err){await scan();throw err;}
  });
}
function finishTrial(){
  if(!data.trial)return;
  return run(async()=>{
    const original=data.trial.original;
    try{
      const state=await send('finish');
      setState(state);
      if(!state.notice && state.current===original)toast('已恢复 '+(byId.get(original)?.title||original));
    }catch(err){await scan();throw err;}
  });
}
$('#try').onclick=()=>data.trial?finishTrial():tryTheme((paneOpen&&selected)||data.current);
$('#erase').onclick=()=>{pad.value='';pad.focus();};
function setWide(wide){
  document.body.classList.toggle('writing',wide);
  $('#expandPad span:last-child').textContent=wide?'显示主题库':'展开试打区';
  $('#expandPad').setAttribute('aria-pressed',String(wide));
  $('#padHelp').textContent=wide?'点击「显示主题库」可继续切换，退出时恢复原主题并清空文字。':'点击左侧主题继续试打，退出时恢复原主题并清空文字。';
}
$('#expandPad').onclick=()=>{setWide(!document.body.classList.contains('writing'));pad.focus();};
$('#project').onclick=()=>run(()=>send('project',{key:selected}));
$('#togglePane').onclick=$('#hidePane').onclick=()=>{
  if(data.trial)return;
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
    `<label class="groupRow"><input type="checkbox" value="${g.id}" ${owns(g,t.id)?'checked':''}>${esc(g.name)}</label>`).join('')+
    `<div class="actions"><button class="secondary" id="addGroup">${icon('add')}新建分组</button><div class="space"></div><button class="primary" id="done">完成</button></div>`);
  $('#done').onclick=()=>modal.close();
  $('#addGroup').onclick=()=>startGroup(t);
  $$('.groupRow input').forEach(input=>input.onchange=async()=>{
    input.disabled=true;
    try{setState(await send('member',{key:t.id,gid:Number(input.value),on:input.checked}));}
    catch(err){input.checked=!input.checked;toast(err.message,true);}
    finally{input.disabled=false;}
  });
}
function removeGroup(){
  const g=activeGroup();
  show('删除分组',`<p>删除「${esc(g.name)}」分组？其中的主题仍会保留。</p>
    <div class="actions"><button id="cancel" class="secondary">取消</button><button id="save" class="danger">删除</button></div>`);
  $('#cancel').onclick=()=>modal.close();
  $('#save').onclick=()=>run(async()=>{
    const state=await send('remove',{gid:g.id});
    setState(state);modal.close();
  });
}
/*GROUP_JS*/
/*BATCH_JS*/
function action(e,t){
  const btn=e.target.closest('[data-do]');
  if(!btn||!t||btn.disabled)return;
  if(btn.dataset.do==='fav')favorite(t);
  if(btn.dataset.do==='group')groups(t);
  if(btn.dataset.do==='use'&&btn.closest('#paneActions'))apply(t.id);
}
$('#content').addEventListener('click',e=>action(e,dialogItem));
// 右栏首次展开会重排卡片，第二击可能落到另一款或刚出现的面板上。
let openingCard=null,selectingText=false;
gallery.addEventListener('mousedown',e=>{
  selectingText=e.button===0&&!!e.target.closest('.themeText');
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
  if(!first||e.detail!==2||modal.open||big.open||data.trial||selected!==first.key)return;
  if(Math.hypot(e.clientX-first.x,e.clientY-first.y)>8)return;
  e.preventDefault();e.stopPropagation();openStage();
},true);
gallery.addEventListener('click',e=>{
  const article=e.target.closest('article');
  if(!article)return;
  const t=byId.get(article.dataset.key);
  if(e.target.closest('button'))return action(e,t);
  if(e.detail<2){
    if(pane.hidden&&e.detail===1)openingCard={key:t.id,x:e.clientX,y:e.clientY};
    details(t);
  }
  else if(e.detail===2&&!data.trial){
    if(selected!==t.id||pane.hidden)details(t);
    openStage();
  }
});
gallery.addEventListener('dblclick',e=>{
  const row=e.target.closest('.nameRow');
  if(!row||e.target.matches('input')||data.trial)return;
  remember();
  selected=row.querySelector('input').dataset.key;
  openStage();
});
gallery.addEventListener('keydown',e=>{
  if(e.key==='Enter'&&e.target.matches('article'))details(byId.get(e.target.dataset.key));
});
nav.addEventListener('click',e=>{
  if(e.target.closest('#newGroup,[data-new]'))return startGroup();
  if(e.target.closest('[data-fold]'))return toggleCategory(e.target.closest('[data-fold]').dataset.fold);
  const item=e.target.closest('[data-scope]');
  if(item){
    if(albumView.hidden)choose(item.dataset.scope);
    else {leaveAlbum();withoutTravel(()=>choose(item.dataset.scope));}
  }
});
$('#rename').onclick=()=>startGroup(null,activeGroup());
$('#remove').onclick=removeGroup;
$('#active').onclick=()=>details(byId.get(data.current));
$('#back').onclick=()=>{if(!preview)apply(data.previous);};
$('#refresh').onclick=()=>refresh(true);
$('#clear').onclick=()=>{q.value='';render(true);q.focus();};
q.oninput=()=>render(true);
sort.onchange=()=>activeGroup()?changeGroupOrder(sort.value):render(true);
stage.onchange=()=>render(true);
for(const name of views)$('#'+name).onclick=()=>changeView(name);
$('#filters').onclick=e=>{
  const key=e.target.closest('[data-tag]')?.dataset.tag;
  if(!key)return;
  remember();
  if(key==='全部')tags.clear();
  else if(tags.has(key))tags.delete(key);
  else tags.add(key);
  render(true);
};
window.addEventListener('keydown',e=>{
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
  if(!settingsPane.hidden&&albumView.hidden){
    if(e.key==='Escape'||shortcutAction(e)==='settings'){
      e.preventDefault();$('#exitSettings').click();return;
    }
    return;
  }
  if(albumView.hidden&&!data.trial&&!navDrag&&!$('#groupDraft')&&runShortcut(e))return;
  if(view==='names'&&albumView.hidden&&e.target.tagName!=='INPUT'&&e.ctrlKey&&e.key.toLowerCase()==='a'){
    e.preventDefault();$('#allNames').checked=true;$('#allNames').onchange();return;
  }
  if(view!=='names'&&!data.trial&&albumView.hidden&&paneOpen&&e.target.tagName!=='INPUT'&&e.target.tagName!=='SELECT'&&['ArrowLeft','ArrowRight'].includes(e.key)){
    e.preventDefault();stepTheme(e.key==='ArrowLeft'?-1:1);return;
  }
  if(!$('#album').hidden){albumKey(e);return;}
  if(e.key==='Escape'&&data.trial&&document.activeElement!==q){e.preventDefault();finishTrial();return;}
  if(e.key==='Escape'&&q.value)$('#clear').click();
});
window.addEventListener('focus',()=>{
  if(!room.hidden||roomPending)return;
  if(lastScan&&!busy&&dropHint.hidden&&!modal.open&&!big.open&&settingsPane.hidden&&!navDrag&&!groupDrag&&!$('#groupDraft')&&$('#album').hidden&&Date.now()-lastScan>3000)refresh();
});
/*WORKS_JS*/
/*MODE_JS*/
/*ROOM_JS*/
refresh().then(restoreView).finally(()=>requestAnimationFrame(()=>bridge.postMessage({id:0,op:'ready'})));
