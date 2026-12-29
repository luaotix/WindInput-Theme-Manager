import { $, albumView, esc, icon, modal, nav, phrasePage, settingsPane, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { busy, run, savePreference } from './tasks.js';
import { activeGroup, authorKey, byId, data, seriesKey } from './library-state.js';
import { dictionaryWorkspace } from './dictionary-workspace.js';
import { editGroupIcon, moveGroupFolder } from './group.js';
import {
  groupButton, groupById, groupDepth, groupIcon, groupLimit, groupPath, parentSelector, possibleParents
} from './group-model.js';
import { sidebar } from './layout-columns.js';
import { setState } from './library-refresh.js';
import { reading } from './reader.js';
import { shortcutAction } from './shortcut-keys.js';

let navActions;
export function bindNavigation({renderNav,render,groups,removeGroup,choose}){
  navActions={renderNav,render,groups,removeGroup,choose};
}

const navSorts={most:'主题数量从多到少',least:'主题数量从少到多',recent:'最近更新优先',oldest:'最早更新优先',manual:'手动排序'};
const navSortIcons={most:'navSort',least:'sortUp',recent:'sortRecent',oldest:'sortOldest',manual:'sortManual'};
function categoryItems(kind,items,prefs){
  const authors=kind==='authors', entries=new Map();
  for(const t of items){
    const name=authors?(t.author||'').trim()||'未署名':
      t.series==='无系列'?'无系列（系列名）':t.series||'无系列';
    const key=authors?authorKey(t):seriesKey(t);
    if(!entries.has(key))entries.set(key,{key,name,count:0,time:0});
    const item=entries.get(key);
    item.count++;
    item.time=Math.max(item.time,Number(t.updated)||0);
  }
  const rank=new Map(prefs.order.map((key,i)=>[key,i]));
  return [...entries.values()].sort((a,b)=>{
    let diff=0;
    switch(prefs.sort){
      case 'manual':diff=(rank.get(a.key)??rank.size)-(rank.get(b.key)??rank.size);break;
      case 'recent':case 'oldest':
        diff=a.time&&b.time&&prefs.sort==='oldest'?a.time-b.time:b.time-a.time;break;
      case 'least':diff=a.count-b.count;break;
    }
    return diff||b.count-a.count||a.name.localeCompare(b.name,'zh-CN',{numeric:true});
  });
}
export function categorySection(kind,title,items,link){
  const prefs=data.settings.navigation[kind], rows=categoryItems(kind,items,prefs);
  if(!rows.length)return '';
  const label=kind==='authors'?'作者排序':'系列排序';
  const menuId='sort-'+kind;
  const options=Object.entries(navSorts).map(([value,text])=>
    '<button role="menuitemradio" tabindex="-1" aria-checked="'+(prefs.sort===value)+'" data-nav-order="'+value+'">'+
    icon(navSortIcons[value])+text+icon('sortTick')+'</button>').join('');
  const colors=['mark-blue','mark-rose','mark-teal','warn','mark-purple','mark-orange','mark-cyan'];
  const body=rows.map(({key,name,count})=>{
    let hash=0;
    for(const c of key)hash=(hash*31+c.codePointAt(0))>>>0;
    const color='var(--'+colors[hash%colors.length]+')';
    const marker=kind==='authors'?'<i class="authorMark" aria-hidden="true" style="color:'+color+'">'+
      esc([...name][0].toUpperCase())+'</i>':'<i style="background:'+color+'"></i>';
    return link(key,name,count,'',marker);
  }).join('');
  return '<section class="navCategory" data-section="'+kind+'"><div class="navTitle">'+
    '<button data-fold="'+kind+'" aria-expanded="'+!prefs.folded+'" title="'+(prefs.folded?'展开':'收起')+title+'">'+
    icon('right')+'<span>'+title+'</span></button>'+
    '<button class="navSort" data-sort-category="'+kind+'" popovertarget="'+menuId+'" aria-haspopup="menu" '+
    'aria-label="'+label+'" title="'+label+' · '+navSorts[prefs.sort]+'，可拖动条目调整顺序">'+icon('navSort')+'</button></div>'+
    '<div class="navSortMenu" id="'+menuId+'" popover="auto" role="menu" aria-label="'+label+'">'+options+'</div>'+
    '<div class="categoryRows"'+(prefs.folded?' hidden':'')+'>'+body+'</div></section>';
}
function saveCategory(kind,change){
  const prefs=data.settings.navigation, previous=prefs[kind];
  const next=prefs[kind]={...previous,...change};
  navActions.renderNav();
  savePreference('navigation',{section:kind,...next}).catch(err=>{
    if(prefs[kind]===next){prefs[kind]=previous;navActions.renderNav();}
    toast(err.message,true);
  });
}
export function toggleCategory(kind){
  saveCategory(kind,{folded:!data.settings.navigation[kind].folded});
}
function placeSortMenu(menu){
  if(!menu.matches(':popover-open'))return;
  const anchor=menu.parentElement.querySelector('.navSort').getBoundingClientRect();
  const below=innerHeight-anchor.bottom, above=anchor.top;
  const up=below<menu.scrollHeight+18&&above>below;
  menu.style.maxHeight=Math.max(0,(up?above:below)-15)+'px';
  menu.style.left=Math.max(8,Math.min(anchor.left-7,innerWidth-menu.offsetWidth-8))+'px';
  menu.style.top=(up?anchor.top-menu.offsetHeight-6:anchor.bottom+6)+'px';
  menu.style.visibility='visible';
}
nav.addEventListener('toggle',e=>{
  const menu=e.target;
  if(!menu.matches('.navSortMenu'))return;
  if(e.newState==='closed'){menu.style.visibility='';return;}
  placeSortMenu(menu);
  menu.querySelector('[aria-checked=true]').focus({preventScroll:true});
},true);
function menuBlocked(){
  return busy||overlayStack.blocking||$('#groupDraft')||$('dialog[open]');
}
nav.addEventListener('click',async e=>{
  const sortButton=e.target.closest('[data-sort-category]');
  if(sortButton&&dictionaryWorkspace.active){
    e.preventDefault();
    const kind=sortButton.dataset.sortCategory;
    if(!menuBlocked()&&await dictionaryWorkspace.leave()&&!menuBlocked())
      nav.querySelector('[data-sort-category="'+kind+'"]')?.popoverTargetElement?.showPopover();
    return;
  }
  const item=e.target.closest('[data-nav-order]');
  if(!item)return;
  const kind=item.closest('[data-section]').dataset.section;
  item.parentElement.hidePopover();
  if(item.dataset.navOrder!==data.settings.navigation[kind].sort)saveCategory(kind,{sort:item.dataset.navOrder});
  nav.querySelector('[data-sort-category="'+kind+'"]').focus({preventScroll:true});
});
nav.addEventListener('keydown',e=>{
  const menu=e.target.closest('.navSortMenu');
  if(!menu)return;
  if(e.key==='Tab'){menu.hidePopover();return;}
  const items=[...menu.children], i=items.indexOf(e.target), n=items.length;
  const next={ArrowUp:(i+n-1)%n,ArrowDown:(i+1)%n,Home:0,End:n-1}[e.key];
  if(next!==undefined){e.preventDefault();items[next].focus();}
});
export function closeSortMenu(){nav.querySelector('.navSortMenu:popover-open')?.hidePopover();}
nav.addEventListener('scroll',closeSortMenu);
window.addEventListener('resize',closeSortMenu);

// 设置页内的调整随保存生效，其他页面拖动后立即记住。
export let draftMainOrder=null;
const navKey=row=>row.dataset.scope||row.id;
export function arrangeMainNav(){
  const list=$('#mainNav'),order=draftMainOrder||data.settings.mainOrder;
  if(!list||!order)return;
  const rows=new Map([...list.children].map(row=>[navKey(row),row]));
  for(const key of order)if(rows.has(key))list.append(rows.get(key));
}
export function previewMainOrder(order){
  draftMainOrder=order;
  arrangeMainNav();
}
export function clearMainOrderDraft(saved){
  if(!draftMainOrder)return;
  draftMainOrder=null;
  if(!saved)arrangeMainNav();
}
function saveMainOrder(order){
  if(!settingsPane.hidden){draftMainOrder=order;syncSettingsActions();return;}
  const previous=data.settings.mainOrder;
  data.settings.mainOrder=order;
  savePreference('navigation',{section:'main',order}).catch(err=>{
    if(data.settings.mainOrder===order){data.settings.mainOrder=previous;arrangeMainNav();}
    toast(err.message,true);
  });
}
// 仅在可见条目占用的位置之间交换，保留另一模式的隐藏项。
function saveRowOrder(list){
  const kind=list.parentElement.dataset.section;
  const keys=[...list.children].map(navKey), visible=new Set(keys);
  const prior=kind?data.settings.navigation[kind].order:draftMainOrder||data.settings.mainOrder;
  let i=0;
  const order=prior.map(key=>visible.has(key)?keys[i++]:key);
  if(!kind)return saveMainOrder(order);
  saveCategory(kind,{sort:'manual',order:order.concat(keys.slice(i))});
}
export let navDrag=null;
function folderDrag(row){
  const group=groupById(+row.dataset.scope.slice(2));
  const parent=group.parent;
  const previous=data.groups.filter(g=>g.parent===parent).map(g=>g.id);
  const nodes=new Map([...nav.querySelectorAll('.groupNode .navItem')].map(b=>[+b.dataset.scope.slice(2),b.parentElement]));
  const blocks=[];
  for(const g of data.groups){
    const node=nodes.get(g.id);
    if(!node)continue;
    if(g.parent===parent)blocks.push({id:g.id,first:node,last:node});
    else if(blocks.length&&g.ancestors.includes(blocks.at(-1).id))blocks.at(-1).last=node;
  }
  return {parent,previous,blocks,index:previous.indexOf(group.id)};
}
function locateFolderDrop(d){
  const f=d.folder;
  let target=f.index;
  for(const [i,block] of f.blocks.entries()){
    const r=block.first.getBoundingClientRect();
    if(i<f.index&&d.y<r.top+r.height/2){target=i;break;}
    if(i>f.index&&d.y>=r.top+r.height/2)target=i;
  }
  if(target===f.target)return;
  f.marker?.classList.remove('dropAbove','dropBelow');
  f.target=target;
  if(target===f.index)return;
  const above=target<f.index;
  f.marker=above?f.blocks[target].first:f.blocks[target].last;
  f.marker.classList.add(above?'dropAbove':'dropBelow');
}
function saveFolderOrder(f){
  const order=f.previous.slice(),[gid]=order.splice(f.index,1);
  order.splice(f.target,0,gid);
  run(async()=>{
    const state=await send('orderGroups',{parent:f.parent,previous:f.previous,order});
    data.groups=state.groups;
    navActions.renderNav();
    if(activeGroup()?.id===f.parent&&$('.childLinks'))navActions.render();
    groupButton(gid)?.scrollIntoView({block:'nearest'});
  });
}
function sortableRow(target){
  const folder=target.closest('.groupNode .navItem');
  if(folder)return !busy&&!$('#groupDraft')?folder:null;
  return target.closest(data.settings.mainOrder?'.categoryRows .navItem,#mainNav .navItem':'.categoryRows .navItem');
}
nav.addEventListener('pointerdown',e=>{
  const row=sortableRow(e.target);
  if(!row||e.button!==0||navDrag||overlayStack.active||e.pointerType==='touch')return;
  navDrag={row,list:row.parentElement,next:row.nextElementSibling,id:e.pointerId,y:e.clientY,start:e.clientY};
  if(row.parentElement.matches('.groupNode'))navDrag.folder=folderDrag(row);
  if(e.isTrusted)row.setPointerCapture(e.pointerId);
});
function moveNavRow(){
  const d=navDrag;
  if(d.folder)return locateFolderDrop(d);
  const before=[...d.list.children].find(el=>{
    if(el===d.row)return false;
    const r=el.getBoundingClientRect();
    return d.y<r.top+r.height/2;
  })||null;
  if(d.row.nextElementSibling!==before)d.list.insertBefore(d.row,before);
}
function scrollNavDrag(){
  const d=navDrag;
  if(!d?.active)return;
  const box=nav.getBoundingClientRect(), blocks=d.folder?.blocks;
  const bounds=blocks?{top:blocks[0].first.getBoundingClientRect().top,bottom:blocks.at(-1).last.getBoundingClientRect().bottom}:d.list.getBoundingClientRect();
  const delta=d.y<box.top+25&&bounds.top<box.top?-7:d.y>box.bottom-25&&bounds.bottom>box.bottom?7:0;
  if(delta){nav.scrollTop+=delta;moveNavRow();}
  d.frame=requestAnimationFrame(scrollNavDrag);
}
nav.addEventListener('pointermove',e=>{
  const d=navDrag;
  if(!d||d.id!==e.pointerId)return;
  d.y=e.clientY;
  if(!d.active){
    if(Math.abs(d.y-d.start)<5)return;
    d.active=true;
    if(e.isTrusted)nav.setPointerCapture(d.id);
    d.row.classList.add('moving');
    d.frame=requestAnimationFrame(scrollNavDrag);
  }
  moveNavRow();
});
function endNavDrag(e,cancel){
  const d=navDrag;
  if(!d||d.id!==e.pointerId)return;
  navDrag=null;
  if(!d.active)return;
  cancelAnimationFrame(d.frame);
  d.row.classList.remove('moving');
  if(d.folder){
    const f=d.folder;
    f.marker?.classList.remove('dropAbove','dropBelow');
    if(!cancel&&d.list.isConnected&&f.target!==f.index)saveFolderOrder(f);
    return;
  }
  if(!d.list.isConnected)return;
  if(cancel)d.list.insertBefore(d.row,d.next);
  else if(d.row.nextElementSibling!==d.next)saveRowOrder(d.list);
}
nav.addEventListener('pointerup',e=>endNavDrag(e,false));
nav.addEventListener('pointercancel',e=>endNavDrag(e,true));
window.addEventListener('keydown',e=>{
  if(e.key==='Escape'&&navDrag?.folder&&navDrag.active){
    e.preventDefault();e.stopImmediatePropagation();
    endNavDrag({pointerId:navDrag.id},true);
  }
},true);
nav.addEventListener('lostpointercapture',e=>{
  if(e.target===nav||!navDrag?.active)endNavDrag(e,true);
});
nav.addEventListener('keydown',e=>{
  const row=e.target.closest('.categoryRows .navItem');
  if(!row||!e.altKey||!['ArrowUp','ArrowDown'].includes(e.key))return;
  e.preventDefault();
  const other=e.key==='ArrowUp'?row.previousElementSibling:row.nextElementSibling;
  if(!other)return;
  const list=row.parentElement;
  if(e.key==='ArrowUp')other.before(row);else other.after(row);
  saveRowOrder(list);
  [...nav.querySelectorAll('[data-scope]')].find(el=>el.dataset.scope===row.dataset.scope)?.focus();
});

const foldedGroups=new Set();
export function restoreFoldedGroups(ids){
  for(const id of ids||[])foldedGroups.add(id);
}
const groupHint=(g,count)=>groupPath(g)+' · 本文件夹 '+count+' 款 · 右键管理';
// 点击别处保存时只更新名称，避免重绘侧栏打断这次点击或关掉刚打开的菜单。
function showGroupName(group,name){
  group.name=name;
  const row=groupButton(group.id);
  if(row)row.querySelector('span').textContent=name;
  const toggle=nav.querySelector('[data-branch="'+group.id+'"]');
  if(toggle)toggle.setAttribute('aria-label',(toggle.ariaExpanded==='true'?'收起':'展开')+name);
  for(const g of data.groups){
    if(g!==group&&!g.ancestors.includes(group.id))continue;
    const item=groupButton(g.id);
    if(item)item.title=groupHint(g,item.querySelector('small').textContent);
  }
  const current=activeGroup();
  if(current===group)$('#heading').textContent=name;
  if(current)$('#heading').title=groupPath(current)+' · 右键管理分组';
  const child=$('#empty [data-child="'+group.id+'"]');
  if(child)child.lastChild.textContent=name;
}
export function groupNavigation(draft){
  // 编辑时只临时显示输入框所在的路径，不改动手动收起的分组。
  const hidden=new Set(foldedGroups);
  if(draft){
    const owner=groupById(+(draft.dataset.gid||draft.dataset.parent));
    for(const id of owner?.ancestors||[])hidden.delete(id);
    if(draft.dataset.parent)hidden.delete(+draft.dataset.parent);
  }
  const parents=new Set(data.groups.map(g=>g.parent));
  const selectedGroup=activeGroup();
  if(selectedGroup)$('#heading').textContent=selectedGroup.name;
  return data.groups.map(g=>{
    if(g.ancestors.some(id=>hidden.has(id)))return '';
    const hasChildren=parents.has(g.id),folded=hidden.has(g.id);
    const current=albumView.hidden&&selectedGroup===g, activeBelow=folded&&selectedGroup?.ancestors.includes(g.id);
    const count=g.members.filter(key=>byId.has(key)).length;
    const toggle=hasChildren?`<button class="branchToggle" data-branch="${g.id}" aria-expanded="${!folded}" aria-label="${folded?'展开':'收起'}${esc(g.name)}">${icon('right')}</button>`:'';
    return `<div class="groupNode${activeBelow?' activeBelow':''}" style="--indent:${g.ancestors.length}">
      ${toggle}<button class="navItem${current?' selected':''}" data-scope="g:${g.id}" aria-haspopup="menu"
        title="${esc(groupHint(g,count))}">
        ${groupIcon(g.icon)}<span>${esc(g.name)}</span><small>${count}</small>
      </button></div>`;
  }).join('');
}
export function toggleBranch(gid){
  const draft=$('#groupDraft');
  if(draft){
    const owner=groupById(+(draft.dataset.gid||draft.dataset.parent));
    if(owner&&(owner.id===gid||owner.ancestors.includes(gid))){
      draft.querySelector('input').focus();
      return;
    }
  }
  const folded=!foldedGroups.has(gid);
  if(folded)foldedGroups.add(gid);else foldedGroups.delete(gid);
  savePreference('groupFolded',{gid,folded}).catch(e=>toast('未能保存分组折叠状态。'+e.message,true));
  navActions.renderNav();
  groupButton(gid)?.focus({preventScroll:true});
}
export function renameGroup(group){
  if(!group)return toast('请先选择要重命名的分组。');
  startGroup(null,group);
}
const groupMenu=$('#groupMenu');
let menuAnchor=null;
export function closeGroupMenu(){
  if(groupMenu.matches(':popover-open'))groupMenu.hidePopover();
}
async function showGroupMenu(e,group,anchor,keyboard=false){
  e.preventDefault();
  if(!group||menuBlocked())return;
  if(dictionaryWorkspace.active){
    if(!await dictionaryWorkspace.leave()||menuBlocked())return;
    group=groupById(group.id);
    if(!group||!(anchor=groupButton(group.id)))return;
  }
  closeSortMenu();closeGroupMenu();
  menuAnchor=anchor;
  const canNest=groupDepth(group)<groupLimit;
  const canMove=!!group.parent||possibleParents(group).length>0;
  const shortcut=data.settings.shortcuts.rename;
  groupMenu.innerHTML=`<button role="menuitem" data-folder-action="create" ${canNest?'':'disabled title="已到第三级"'}>${icon('group')}新建子文件夹</button>
    <button role="menuitem" data-folder-action="rename">${icon('edit')}重命名<small>${esc(shortcut)}</small></button>
    <button role="menuitem" data-folder-action="icon">${groupIcon(group.icon)}修改图标</button>
    <button role="menuitem" data-folder-action="move" ${canMove?'':'disabled title="没有可用的上级文件夹"'}>${icon('undo')}移动到……</button>
    <button role="menuitem" data-folder-action="delete">${icon('trash')}删除分组</button>`;
  groupMenu.onclick=event=>{
    const button=event.target.closest('button');
    if(!button||button.disabled)return;
    closeGroupMenu();
    switch(button.dataset.folderAction){
      case 'create':startGroup(null,null,group);break;
      case 'rename':renameGroup(group);break;
      case 'icon':editGroupIcon(group);break;
      case 'move':moveGroupFolder(group);break;
      case 'delete':navActions.removeGroup(group);break;
    }
  };
  const rect=anchor.getBoundingClientRect();
  groupMenu.showPopover();
  const x=keyboard?rect.right: e.clientX, y=keyboard?rect.top:e.clientY;
  groupMenu.style.left=Math.max(6,Math.min(x,innerWidth-groupMenu.offsetWidth-8))+'px';
  groupMenu.style.top=Math.max(6,Math.min(y,innerHeight-groupMenu.offsetHeight-8))+'px';
  (keyboard?groupMenu.querySelector('button:enabled'):groupMenu).focus({preventScroll:true});
}
groupMenu.addEventListener('keydown',e=>{
  const items=[...groupMenu.querySelectorAll('button:enabled')],n=items.length,i=items.indexOf(e.target);
  const next={ArrowUp:i<0?n-1:(i+n-1)%n,ArrowDown:(i+1)%n,Home:0,End:n-1}[e.key];
  if(next!==undefined){e.preventDefault();items[next].focus();}
  if(e.key==='Escape'||e.key==='Tab'){
    e.preventDefault();closeGroupMenu();menuAnchor?.focus({preventScroll:true});
  }else if(shortcutAction(e)==='rename'){
    e.preventDefault();groupMenu.querySelector('[data-folder-action=rename]').click();
  }
  e.stopPropagation();
});
nav.addEventListener('contextmenu',e=>{
  const row=e.target.closest('.groupNode');
  if(!row)return;
  const button=row.querySelector('[data-scope]');
  showGroupMenu(e,groupById(+button.dataset.scope.slice(2)),button,!e.clientX&&!e.clientY);
});
$('#heading').oncontextmenu=e=>{
  if(activeGroup())showGroupMenu(e,activeGroup(),$('#heading'));
};
nav.addEventListener('keydown',e=>{
  const row=e.target.closest('.groupNode .navItem');
  if(!row)return;
  const g=groupById(+row.dataset.scope.slice(2));
  if(e.key==='ContextMenu'||(e.shiftKey&&e.key==='F10')){
    e.stopPropagation();showGroupMenu(e,g,row,true);return;
  }
  if(e.altKey||e.ctrlKey||e.shiftKey||!['ArrowLeft','ArrowRight'].includes(e.key))return;
  e.preventDefault();e.stopPropagation();
  const child=data.groups.find(item=>item.parent===g.id);
  const right=e.key==='ArrowRight';
  if(child&&foldedGroups.has(g.id)===right)toggleBranch(g.id);
  else groupButton(right?child?.id:g.parent)?.focus();
});
nav.addEventListener('scroll',closeGroupMenu);
window.addEventListener('resize',closeGroupMenu);
window.addEventListener('blur',closeGroupMenu);

export function mountGroupDraft(draft){
  if(draft.dataset.parent){
    const parent=groupButton(draft.dataset.parent)?.closest('.groupNode');
    if(parent)parent.after(draft);
    return;
  }
  if(!draft.dataset.gid){$('#newGroup').parentElement.after(draft);return;}
  const row=groupButton(draft.dataset.gid)?.closest('.groupNode');
  if(row){row.hidden=true;row.after(draft);}
}

// 新建回执可能晚于下一次点击。只插入新分组，保留正在操作的页面、菜单和其他分组的修改。
function insertCreatedGroup(groups,name){
  const index=groups.findIndex(g=>g.name===name);
  if(index<0)throw new Error('未找到刚创建的分组，请刷新主题库。');
  const created=groups[index];
  if(groupById(created.id))return;
  data.groups.splice(index,0,created);
  nav.querySelector('[data-new]')?.remove();
  const rows=document.createElement('template');
  rows.innerHTML=groupNavigation($('#groupDraft'));
  const node=rows.content.querySelector('[data-scope="g:'+created.id+'"]')?.parentElement;
  if(node){
    const next=groupButton(data.groups[index+1]?.id)?.parentElement;
    if(next)next.before(node);
    else ([...nav.querySelectorAll('.groupNode,#groupDraft')].at(-1)||$('#newGroup').parentElement).after(node);
  }
  if(created.parent){
    const parent=groupButton(created.parent),selector='[data-branch="'+created.parent+'"]';
    const toggle=rows.content.querySelector(selector);
    if(parent&&toggle&&!nav.querySelector(selector))parent.before(toggle);
    if(created.parent===activeGroup()?.id&&!$('#empty').hidden)navActions.render();
  }
  if(modal.open)$('#addGroup')?.insertGroup(created,index);
}

export function startGroup(theme=null,group=null,parent=null){
  const host=theme?modal:nav;
  if(!theme&&sidebar.collapsed)$('#collapseNav').click();
  const current=host.querySelector('.groupDraft input');
  if(current){current.focus();return;}
  const draft=document.createElement('div');
  draft.className='groupDraft';
  draft.id=theme?'pickerDraft':'groupDraft';
  if(group)draft.dataset.gid=group.id;
  if(parent){
    draft.dataset.parent=parent.id;
    draft.title='在「'+groupPath(parent)+'」中新建';
  }
  draft.innerHTML='<input maxlength="32" placeholder="分组名称" aria-label="分组名称">'+
    '<button title="保存分组">'+icon('check')+'</button><button title="取消">'+icon('close')+'</button>';
  const add=theme?$('#addGroup'):$('#newGroup');
  const reveal=parent?foldedGroups.has(parent.id)||!groupButton(parent.id):group&&!groupButton(group.id);
  if(theme){
    draft.insertAdjacentHTML('afterbegin',parentSelector('pickerParent'));
    add.parentElement.before(draft);add.hidden=true;
  }
  else if(reveal){nav.append(draft);navActions.renderNav();}
  else mountGroupDraft(draft);
  const input=draft.querySelector('input'), [save,cancel]=draft.querySelectorAll('button');
  if(parent)input.placeholder='子文件夹名称';
  if(group){input.value=group.name;input.setAttribute('aria-label','重命名分组');}
  function stopListening(){
    document.removeEventListener('click',finishOutside,true);
    document.removeEventListener('contextmenu',finishOutside,true);
    if(theme)modal.removeEventListener('close',discardPicker);
  }
  function discardPicker(){if(!modal.open)close(false);}
  function close(restoreFocus=true){
    stopListening();
    draft.remove();add.hidden=false;
    if(reveal)navActions.renderNav();
    if(group){
      const row=groupButton(group.id);
      if(row){
        row.closest('.groupNode').hidden=false;
        if(restoreFocus)row.focus({preventScroll:true});
      }
    }
  }
  const duplicate=name=>data.groups.some(g=>g.id!==group?.id&&g.name.toLowerCase()===name.toLowerCase());
  const creation=name=>({key:theme?.id,name,parent:parent?.id||Number(draft.querySelector('#pickerParent')?.value)||null});
  function finishOutside(e){
    if(!draft.isConnected)return stopListening();
    if(theme&&!modal.open)return discardPicker();
    if(draft.contains(e.target)||input.disabled)return;
    const name=input.value.trim(),args=!group&&creation(name);
    if(!theme&&!group&&!parent&&e.target.closest('#newGroup'))e.stopPropagation();
    close(false);
    if(!name)return;
    if(duplicate(name))return toast(group?'已有同名分组，已保留原名。':'已有同名分组，未重复创建。',true);
    if(!group){
      savePreference('create',args).then(state=>insertCreatedGroup(state.groups,name))
        .catch(err=>toast('未能新建分组。'+err.message,true));
      return;
    }
    const current=groupById(group.id);
    if(!current||name===group.name||name===current.name)return;
    const previous=current.name;
    showGroupName(current,name);
    savePreference('rename',{gid:group.id,name}).catch(err=>{
      if(groupById(group.id)===current&&current.name===name)showGroupName(current,previous);
      toast('未能重命名分组。'+err.message,true);
    });
  }
  // 等点击目标确定后再收起，避免窄栏恢复行高时点到相邻分组。
  document.addEventListener('click',finishOutside,true);
  document.addEventListener('contextmenu',finishOutside,true);
  if(theme)modal.addEventListener('close',discardPicker);
  cancel.onclick=()=>close();
  save.onclick=()=>run(async()=>{
    const name=input.value.trim();
    if(!name){if(group)input.focus();else close();return;}
    if(group&&name===group.name){close();return;}
    if(duplicate(name)){
      toast('已有同名分组，请换个名称。',true);input.select();return;
    }
    input.disabled=save.disabled=cancel.disabled=true;
    try{
      const state=group?await send('rename',{gid:group.id,name}):await send('create',creation(name));
      const showPicker=theme&&modal.open&&draft.isConnected;
      close();
      setState(state);
      if(showPicker)navActions.groups(theme);
      else if(!theme&&!group&&albumView.hidden&&settingsPane.hidden&&phrasePage.hidden&&
              $('#groupPhrasePane').hidden&&!reading.active){
        const created=state.groups.find(item=>item.name===name);
        navActions.choose('g:'+created.id);
        groupButton(created.id)?.scrollIntoView({block:'nearest'});
      }
    }finally{
      input.disabled=save.disabled=cancel.disabled=false;
      if(draft.isConnected)input.focus();
    }
  });
  draft.onkeydown=e=>{
    e.stopPropagation();
    if(e.isComposing||e.keyCode===229)return;
    if(e.key==='Escape'){e.preventDefault();cancel.click();}
    if(e.key==='Enter'&&e.target===input){e.preventDefault();save.click();}
  };
  input.focus();
  if(group)input.select();
  draft.scrollIntoView({block:'nearest'});
}

export function syncSettingsActions(){
  // 查看关于时仍可拖动侧栏入口，出现草稿就要能直接保存或取消。
  $('#settingsPane > .actions').hidden=!!$('#dictionaryPrefs:not([hidden])')||!$('#aboutPrefs').hidden&&!settingsPane.hasDraft();
}
