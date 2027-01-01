import {
  $, $$, albumView, big, esc, gallery, icon, modal, nav, paint, phrasePage, settingsPane, show, toast
} from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { formatBytes, sizeParts } from './byte-size.js';
import { busy, run, runRead, savePreference } from './tasks.js';
import {
  activeGroup, byId, creator, data, defaultPreviewLayout, fav, hasUpgrade, installFilter, isUnpublished, libraryState,
  licenseFilter, licenseScope, marketFor, owns, pane, paneOpen, q, scope, seen, selected, sort, stage,
  series, syncSeriesSort, syncStageFilter, tags, unpublishedHint, used, view, views
} from './library-state.js';
import { isSeriesSort } from './series-order.js';
import {
  hasLocal, hasPhotos, hasShelf, licenseMark, stageClasses, stageName, themeTag, titleOf, versionOf, when
} from './theme-info.js';
import {
  closeReinstall, nameRow, resetBatchSelection, showThemeActions, syncPicks, updateBatch
} from './batch.js';
import { dictionaryWorkspace } from './dictionary-workspace.js';
import {
  bindGroups, cancelGroupDrag, changeGroupOrder, closeGroupPhrase, groupDrag, syncGroupSort
} from './group.js';
import { groupButton, groupIcon, groupPath } from './group-model.js';
import { bindLibraryView, refresh, scan, setState } from './library-refresh.js';
import { openStage, renderStage, syncMode, updateSteps } from './mode.js';
import {
  arrangeMainNav, bindNavigation, categorySection, closeGroupMenu, groupNavigation, mountGroupDraft,
  restoreFoldedGroups, startGroup, toggleBranch, toggleCategory
} from './navigation.js';
import { navigationHistory } from './navigation-history.js';
import {
  bindAlbum, drawStrip, invalidatePhotoIndex, loadAlbum, resetWorkspacePhotos
} from './photo-library.js';
import { markPhraseNav } from './phrases.js';
import { leaveSettings } from './preferences.js';
import { licenseSelect, metaEditor, showMetadata } from './project-metadata.js';
import { reading, themeConfig } from './reader.js';
import { shortcutHint, syncShortcutHints } from './shortcuts.js';
import { renderThemeCounts } from './theme-counts.js';
import { themePreview } from './theme-preview.js';
import { initDetailSections, showThemeFacts, showWorkSummary } from './works.js';

let dialogItem=null;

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
$('#pendingFilter').onclick=$('#pendingBadge').onclick=()=>runRead(async()=>{
  if(navigationHistory.travelling)return;
  if(canLeavePending()){
    const previous=pendingReturn;
    pendingReturn=null;
    if(previous){
      navigationHistory.remember();
      await navigationHistory.restore(previous);
    }else choose('all');
    return;
  }
  // 待发布列表内再次清除搜索、标签等条件时，仍返回最初进入前的位置。
  pendingReturn??=navigationHistory.capture();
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
    entry.bytes>0?formatBytes(entry.bytes,'theme'):'',
    '检查于 '+when(data.market.checkedAt)
  ].filter(Boolean).join(' · ');
  box.querySelector('p').textContent=entry.notes||'暂无更新说明';
}
function prepareLibrary(settings){
  restoreFoldedGroups(settings.foldedGroups);
  initDetailSections(settings);
}
function renderSnapshot(state,reset){
  dictionaryWorkspace.syncAvailability(state.settings);
  for(const button of $$('.searchHistoryButton'))button.hidden=!state.settings.searchLimit;
  syncMode(state.settings);
  syncPicks();
  showConnection(state);
  if(state.notice)toast(state.notice);
  renderNav();
  render(reset,true);
  $('#groupPhrasePane').refreshGroup?.();
  showPane();
}
function showConnection(state){
  document.body.classList.toggle('online',!!state.current);
  $('#connectionState').textContent=state.current?'已连接':'未连接';
  $('.connection').title=$('#status').textContent;
  $('.connection').setAttribute('aria-label',$('#status').textContent);
  $('.now').hidden=!state.current;
  $('#notice').hidden=!!state.current;
  $('#notice').textContent=state.items.length?'清风未连接，正在浏览本地工程。':'请打开清风输入法，或在设置中选择程序路径后刷新。';
  $('#notice').title=state.error||'';
  if(state.errorCode==='trialRecoveryPending')$('#notice').textContent=state.error;
  $('#active').textContent=byId.has(state.current)?titleOf(byId.get(state.current)):'';
  $('#active').title='查看当前主题 · '+$('#active').textContent;
  $('#import').disabled=!state.current;
}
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
  html+='<button class="navItem" id="themePhrases" title="清风原生主题短语">'+icon('phrase')+'<span>主题短语</span><small></small></button>';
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
  renderThemeCounts();
  arrangeMainNav();
  if(!$('#phrasePage').hidden)markPhraseNav();
  if(draft){
    mountGroupDraft(draft);
    if(focused)draft.querySelector('input').focus({preventScroll:true});
  }
  nav.scrollTop=old;
  if($('#openDictionary'))dictionaryWorkspace.markNavigation();
  syncShortcutHints();
  syncGroupSort();
  $('#heading').title=activeGroup()?groupPath(activeGroup())+' · 右键管理分组':$('#heading').textContent;
}
export function choose(key,stageFilter='all'){
  closeGroupPhrase();
  navigationHistory.remember();
  reading.leave();
  libraryState.resetFilters(key,stageFilter);
  renderNav();render(true);
}

let rendering=false;
const visible=new Set();
async function pump(){
  if(rendering) return;
  rendering=true;
  try{
    while(visible.size){
      if(themePreview.paused){await themePreview.paused;continue;}
      const el=visible.values().next().value; visible.delete(el);
      if(!el.isConnected)continue;
      observer.unobserve(el);
      const t=byId.get(el.closest('article')?.dataset.key);
      if(!t)continue;
      const url=await themePreview.thumbnail(t);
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
function card(t){
  const active=t.id===data.current;
  const portrait=gallery.classList.contains('portrait');
  const badge=t.installed===false?'<span class="onlyLocal">未安装</span>':active?'<span class="using">'+icon('check')+'使用中</span>':'';
  const listTags=view==='list'?t.tags.filter(s=>s!==t.series).slice(0,3).map(name=>themeTag(name,tags)).join(''):'';
  const origin=t.series||(t.builtin?'内置':t.author||'用户');
  const recent=sort.value==='recent',date=recent?seen(t):t.updated;
  const number=series?.numbers.get(t);
  const extra=series?(number?'第 '+number+' 款':'—'):sort.value==='used'?used(t)+' 次':when(date,true);
  const dateHint=(recent?'最近使用 ':'更新于 ')+when(date);
  const pending=isUnpublished(t), hint=pending?unpublishedHint():'';
  const newer=hasUpgrade(t);
  const mark=`<span class="version themeText ${newer?'hasUpgrade':stageClasses(t)}" title="${newer?'可更新至 '+esc(marketFor(t).version):esc(stageName(t))}">${esc(versionOf(t))}${newer?' ↑':''}</span>`;

  return `<article tabindex="0" data-key="${esc(t.id)}" class="${active?'current':''} ${paneOpen&&t.id===selected?'focused':''}${pending?' unpublished':''}" aria-label="${esc(t.label)}${pending?' · 待发布':''}"${pending?' title="'+esc(hint)+'"':''}>
    <div class="preview waiting" style="--tint:${/^#[\da-f]{6}$/i.test(t.bg)?t.bg:'#ccd9e6'}"><img draggable="false" alt="">${portrait?'':badge}</div>
    <div class="cardFoot"><div class="labels" title="${esc(t.id)}&#10;${creator?esc(stageName(t))+" · ":""}${esc(dateHint)}${pending?'&#10;'+esc(hint):''}"><strong${pending?' class="pendingLabel"':''}><span class="themeText cardTitle">${esc(t.title)}</span>${portrait?badge:''}</strong>
    <small><span class="truncate"><span class="themeText">${esc(origin)}</span></span>${mark}<time class="themeText">${esc(extra)}</time></small></div>
    <div class="detailTags">${listTags}</div>${licenseMark(t,view)}${star(t)}
    <button class="icon" data-do="group" title="加入或移出分组">${icon('group')}</button>
    </div>
    <div class="gridInfo"><p>${t.description?'<span class="themeText">'+esc(t.description)+'</span>':''}</p><div class="tags">${view==='grid'?t.tags.map(name=>themeTag(name,tags)).join(''):''}</div></div></article>`;
}
// 以原字号测量单行文字，分批读写，避免每张卡片单独触发布局。
function fitGalleryTitles(){
  const titles=$$('#gallery .cardTitle');
  if(!titles.length)return;
  gallery.classList.add('measuringTitles');
  const range=document.createRange();
  const sizes=titles.map(title=>{
    range.selectNodeContents(title);
    const text=range.getBoundingClientRect(),space=title.getBoundingClientRect().right-text.left;
    return {title,ratio:text.width>space?(space-1)/text.width:1};
  });
  gallery.classList.remove('measuringTitles');
  for(const {title,ratio} of sizes){
    title.style.fontSize=ratio<1?'max(11px,'+Math.max(.85,ratio)+'em)':'';
    title.style.lineBreak='';
  }
  // 优先按词折行。只有挤到第三行才放宽断词限制，按两行重算并复测奇数字数和字体取整。
  let wrapped=sizes.filter(item=>item.ratio<1);
  for(let pass=0;wrapped.length&&pass<4;pass++){
    wrapped=wrapped.filter(({title})=>title.offsetHeight>2*parseFloat(getComputedStyle(title).lineHeight)+1);
    for(const item of wrapped){
      item.scale=pass?item.scale*.95:Math.min(.85,item.ratio*2);
      item.title.style.lineBreak='anywhere';
      item.title.style.fontSize=item.scale+'em';
    }
  }
}
// 滚动区宽度随窗口与分栏变化，独立于名称折行后的卡片高度。
new ResizeObserver(fitGalleryTitles).observe($('#scroll'));
document.fonts.addEventListener('loadingdone',fitGalleryTitles);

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
  filters.innerHTML=`<div class="primaryTags"><button id="clearTags" class="filter" data-tag="">全部<small>${items.length}</small></button>`+
    topTags.map(button).join('')+'</div>'+
    (extra.length?'<button id="toggleTags" aria-controls="extraTags"></button><div id="extraTags">'+extra.map(button).join('')+'</div>':'');
  shortcutHint($('#clearTags'),'clearTags');
  if(focused?.classList.contains('filter'))
    [...filters.querySelectorAll('[data-tag]')].find(b=>b.dataset.tag===focused.dataset.tag)?.focus({preventScroll:true});
}
function updateTagFilters(){
  libraryState.pruneTags(tagCounts);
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
function render(reset=false,refreshTags=false,restoreSeriesSort){
  syncPendingShortcut();
  const items=libraryState.scopeItems();
  if(refreshTags||tagScope!==scope)buildTagFilters(items);
  if(refreshTags||licenseFilter.dataset.scope!==scope||licenseFilter.dataset.choice!==licenseScope)libraryState.buildScopeFilters(items);
  stage.classList.toggle('active',stage.value!=='all');
  stage.title=stage.selectedOptions[0]?.text||'全部状态';
  updateTagFilters();
  syncSeriesSort(restoreSeriesSort);
  if(groupDrag)cancelGroupDrag();
  const rows=libraryState.matching(items);
  const notes=$('#seriesNotes'),text=series?.notes(rows).join('\n')||'';
  if(notes.textContent!==text){notes.textContent=text;notes.scrollTop=0;}
  notes.hidden=!text;
  if(libraryState.selectFirstMatch(rows)){
    showPane();$('#paneBody').scrollTop=0;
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
  gallery.classList.toggle('portrait',(view==='compact'||view==='grid')&&defaultPreviewLayout(data.settings)==='vertical');
  gallery.classList.toggle('sortable',!!activeGroup()&&rows.length>1);
  gallery.innerHTML=rows.map(view==='names'?nameRow:card).join('');
  fitGalleryTitles();
  if(view==='names')updateBatch(rows);
  $$('#gallery .preview').forEach((el,i)=>{
    const url=themePreview.cachedThumbnail(rows[i]);
    if(url)paint(el,url);else observer.observe(el);
  });
  $('#empty').hidden=!!rows.length;
  updateSteps(rows);
  if(!rows.length){
    const group=activeGroup(),children=group&&data.groups.filter(g=>g.parent===group.id);
    const filtered=q.value||tags.size||licenseScope!=='all'||stage.value!=='all'||(view==='names'&&installFilter.value!=='all');
    if(!filtered&&children?.length){
      $('#empty').innerHTML='<h2>子文件夹</h2><div class="childLinks">'+children.map(g=>
        `<button class="secondary" data-child="${g.id}">${groupIcon(g.icon)}${esc(g.name)}</button>`).join('')+'</div>';
      for(const btn of $$('#empty [data-child]'))btn.onclick=()=>choose('g:'+btn.dataset.child);
      if(reset)scroll.scrollTop=0;
      return;
    }
    const title=filtered?'没有匹配的主题':scope==='updates'?'暂无可更新的主题':scope==='fav'?'还没有收藏':activeGroup()?'这个分组还没有主题':'暂无主题';
    const text=filtered?'试试更短的关键词，或清除筛选。':scope==='updates'?'上次检查 '+when(data.market?.checkedAt):scope==='fav'?'点击主题卡片上的星标收藏。':activeGroup()?'点击主题卡片的文件夹图标即可加入。':'确认清风正在运行，然后刷新主题库。';
    if(scope==='mine'&&!data.settings.author&&!filtered){
      $('#empty').innerHTML='<h2>设置制作者名字</h2><p>填写主题中的作者名，自动找到你的作品。</p><button id="setAuthor" class="secondary">前往设置</button>';
      $('#setAuthor').onclick=()=>$('#settings').click();
      return;
    }
    $('#empty').innerHTML=`<h2>${title}</h2><p>${text}</p><button class="secondary" id="reset">${filtered?'清除筛选':'查看全部主题'}</button>`;
    $('#reset').onclick=()=>{installFilter.value='all';choose(filtered?scope:'all');};
  }
  scroll.scrollTop=reset?0:position;
}

function apply(key){
  if(!paneOpen||selected!==key||pane.hidden)return;
  if(byId.get(key)?.installed===false){details(byId.get(key));return;}
  if(!data.current||!key||data.current===key)return;
  return run(async()=>{
    if(modal.open)modal.close();
    try{
      const state=await send('apply',{key,expected:data.current,intent:'pane'});
      libraryState.select(key);
      setState(state);
      toast('已使用 '+titleOf(byId.get(key)));
    }catch(err){await scan();throw err;}
  });
}
export function favorite(t){
  return run(async()=>{
    const state=await send('favorite',{key:t.id,on:!fav(t)});
    setState(state);
    toast(fav(t)?'已加入收藏':'已取消收藏');
  });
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
  closeReinstall();
  reading.sync();
  libraryState.syncTrialTarget();
  if(!$('#groupPhrasePane').hidden){
    pane.hidden=false;
    $('#togglePane').classList.add('selected');
    return;
  }
  const t=byId.get(selected);
  pane.hidden=view==='names'||!paneOpen||!t;
  $('#togglePane').classList.toggle('selected',!pane.hidden);
  $$('#gallery article').forEach(el=>el.classList.toggle('focused',!pane.hidden&&el.dataset.key===selected));
  if(pane.hidden){themePreview.clearFrames();return;}
  $('#paneTitle').textContent=titleOf(t);
  showMarketDetail(t);
  const badge=$('#stageBadge');
  badge.className='statusTag '+stageClasses(t);
  badge.textContent=!creator?(t.builtin?'内置':'已安装'):t.project?.shelved?'已停做':stageName(t);
  $('#versionNumber').textContent=versionOf(t);
  $('#paneTags').innerHTML=t.tags.map(name=>themeTag(name,tags)).join('');
  $('#description').textContent=t.description;
  showWorkSummary(t);
  showMetadata(t);
  const usage=$('#paneUsage'),size=$('#paneSize');
  usage.querySelector('b').textContent=used(t);
  usage.title='最近使用 · '+when(seen(t));
  size.hidden=!data.current||t.installed===false||!(t.bytes>0);
  if(!size.hidden){
    const [value,unit]=sizeParts(t.bytes,'theme');
    size.querySelector('b').textContent=value;
    size.querySelector('span').textContent=unit;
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
  themePreview.render();
}
function details(t){
  if(!t)return;
  closeGroupPhrase(false);
  if(view==='names')changeView('compact');
  if(selected!==t.id||!paneOpen)navigationHistory.remember();
  reading.leave();
  libraryState.openDetails(t.id);
  showPane();$('#paneBody').scrollTop=0;
}
$('#project').onclick=()=>runRead(()=>send('project',{key:selected}));
$('#togglePane').onclick=$('#hidePane').onclick=()=>{
  if(!$('#groupPhrasePane').hidden)return closeGroupPhrase();
  navigationHistory.remember();
  libraryState.togglePane();
  showPane();
};
$('#random').onclick=()=>{
  const rows=libraryState.matching(), others=rows.filter(t=>t.id!==selected);
  const t=others.length?others[Math.floor(Math.random()*others.length)]:rows[0];
  if(!t)return;
  details(t);
  $$('#gallery article').find(a=>a.dataset.key===t.id)?.scrollIntoView({block:'nearest'});
};
$('#paneActions').addEventListener('click',e=>action(e,byId.get(selected)));
function groups(t){
  dialogItem=t;
  const choice=g=>`<label class="groupRow" style="padding-left:${4+g.ancestors.length*18}px" title="${esc(groupPath(g))}"><input type="checkbox" value="${g.id}" ${owns(g,t.id)?'checked':''}>${groupIcon(g.icon)}${esc(g.name)}</label>`;
  show('将「'+t.title+'」加入分组','<div id="groupChoices">'+data.groups.map(choice).join('')+'</div>'+
    `<div class="actions"><button class="secondary" id="addGroup">${icon('add')}新建分组</button><div class="space"></div><button class="primary" id="done">完成</button></div>`);
  $('#done').onclick=()=>modal.close();
  $('#addGroup').onclick=()=>startGroup(t);
  const choices=$('#groupChoices'),add=$('#addGroup');
  add.insertGroup=(group,index)=>{
    const next=choices.children[index];
    if(next)next.insertAdjacentHTML('beforebegin',choice(group));
    else choices.insertAdjacentHTML('beforeend',choice(group));
  };
  choices.onchange=e=>{
    const input=e.target;
    if(busy){input.checked=!input.checked;return;}
    const on=input.checked;
    run(async()=>{
      const fields=[...choices.querySelectorAll('input'),add];
      for(const el of fields)el.disabled=true;
      try{setState(await send('member',{key:t.id,gid:Number(input.value),on}));}
      catch(err){input.checked=!on;throw err;}
      finally{for(const el of fields)el.disabled=false;}
    });
  };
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
  const confirm=box.querySelector('#confirmGroup'),cancel=box.querySelector('#keepGroup'),impact=box.querySelector('.groupImpact');
  const release=overlayStack.confirm(box,cancel,()=>groupButton(g.id));
  cancel.onclick=()=>{box.remove();release(true);};
  cancel.focus({preventScroll:true});
  let confirmed=[];
  function error(e){impact.textContent=e.message;confirm.disabled=true;}
  send('groupImpact',{gid:g.id}).then(list=>{
    if(!box.isConnected)return;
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
      setState(state);box.remove();release();
      if(!phrasePage.hidden)$('#pmDetail')?.syncPlan?.();
    }catch(e){cancel.disabled=false;error(e);}
  });
}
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
  navigationHistory.remember();
  libraryState.select(row.querySelector('input').dataset.key);
  openStage();
});
gallery.addEventListener('keydown',e=>{
  if(e.key==='Enter'&&e.target.matches('article'))details(byId.get(e.target.dataset.key));
});
nav.addEventListener('click',e=>{
  const branch=e.target.closest('[data-branch]');
  if(branch)return toggleBranch(+branch.dataset.branch);
  const fold=e.target.closest('[data-fold]');
  if(fold)toggleCategory(fold.dataset.fold);
});
$('#remove').onclick=()=>removeGroup(activeGroup());
$('#active').onclick=()=>details(byId.get(data.current));
$('#refresh').onclick=()=>refresh(true);
$('#clear').onclick=()=>{q.value='';render(true);q.focus();};
q.oninput=()=>render(true);

sort.onchange=()=>activeGroup()&&!isSeriesSort(sort.value)?changeGroupOrder(sort.value):render(true);
stage.onchange=()=>render(true);
for(const name of views)$('#'+name).onclick=()=>changeView(name);
$('#filters').onclick=e=>{
  if(e.target.closest('#toggleTags')){
    const open=!$('#filters').classList.toggle('folded');
    updateTagFilters();
    savePreference('tagFiltersExpanded',{open}).catch(e=>toast('未能保存标签栏展开状态。'+e.message,true));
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
  navigationHistory.remember();
  libraryState.toggleTag(key,button.classList.contains('themeTag'));
  render(true);
  if(focusCard){
    const card=$$('#gallery article').find(a=>a.dataset.key===focusCard);
    [...(card?.querySelectorAll('.themeTag')||[])].find(b=>b.dataset.tag===key)?.focus();
  }
}

function changeView(name){
  if(view===name)return;
  libraryState.setView(name);
  resetBatchSelection();
  render(true);showPane();
  savePreference('view',{value:view}).catch(err=>toast(err.message,true));
}

licenseFilter.onchange=()=>{libraryState.setLicense(licenseFilter.value);render(true);};

export function restoreLibrary(position,{keepSelectionIfMissing=false,needsDetails=false}={}){
  libraryState.restoreFilters(position);
  if(needsDetails&&view==='names')changeView('compact');
  libraryState.restoreSelection(position,keepSelectionIfMissing);
  renderNav();render(false,false,position.seriesSort);showPane();
  $('#scroll').scrollTop=position.scroll;
  if(position.side!==undefined)nav.scrollTop=position.side;
  $('#paneBody').scrollTop=position.right;
}

installFilter.onchange=()=>render(true);

export function stepTheme(direction){
  const rows=libraryState.matching();
  if(!rows.length)return;
  let i=rows.findIndex(t=>t.id===selected);
  i=(i+direction+rows.length)%rows.length;
  const item=rows[i];
  if(big.open&&view==='names'){navigationHistory.remember();libraryState.select(item.id);}
  else details(item);
  const target=$$('#gallery [data-key]').find(a=>a.dataset.key===item.id);
  (target?.closest('.nameRow')||target)?.scrollIntoView({block:'nearest'});
  if(big.open)renderStage();
}

export function bindGallery(){
  $$('.tabs button[data-layout],.tabs button[data-style]').forEach(btn=>btn.onclick=()=>{
    libraryState.setPreview(btn.dataset);
    if(btn.dataset.layout)drawStrip();
    themePreview.render();
  });
  bindNavigation({renderNav,render,groups,removeGroup,choose});
  bindGroups({render,showPane});
  bindAlbum({showPane,choose,details});
  bindLibraryView({prepareLibrary,renderSnapshot,invalidatePhotoIndex,resetWorkspacePhotos,leaveSettings});
}
