const navSorts={most:'主题数量从多到少',least:'主题数量从少到多',recent:'最近更新优先',oldest:'最早更新优先',manual:'手动排序'};
symbols.navSort='M3 5h11M3 11h8M3 17h5M18 4v16m-4-4 4 4 4-4';
symbols.sortUp='M3 5h5M3 11h8M3 17h11M18 20V4m-4 4 4-4 4 4';
symbols.sortRecent='M13 4a8 8 0 1 0 0 16M10 7v5l3 2M19 5v14m-3-3 3 3 3-3';
symbols.sortOldest='M13 4a8 8 0 1 0 0 16M10 7v5l3 2M19 19V5m-3 3 3-3 3 3';
symbols.sortManual='M7 4h1v1H7zM15 4h1v1h-1zM7 11h1v1H7zM15 11h1v1h-1zM7 18h1v1H7zM15 18h1v1h-1z';
symbols.sortTick='M5 12l4.5 4.5L19 7';
const navSortIcons={most:'navSort',least:'sortUp',recent:'sortRecent',oldest:'sortOldest',manual:'sortManual'};
const authorKey=t=>'a:'+(t.author||'').trim().toLowerCase();
function categoryItems(kind,items,prefs){
  const authors=kind==='authors', entries=new Map();
  for(const t of items){
    if(!authors&&(!t.mine||!t.series))continue;
    const name=authors?(t.author||'').trim()||'未署名':t.series;
    const key=authors?authorKey(t):'s:'+name;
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
function categorySection(kind,title,items,link){
  const prefs=data.settings.navigation[kind], rows=categoryItems(kind,items,prefs);
  if(!rows.length)return '';
  const label=kind==='authors'?'作者排序':'系列排序';
  const menuId='sort-'+kind;
  const options=Object.entries(navSorts).map(([value,text])=>
    '<button role="menuitemradio" tabindex="-1" aria-checked="'+(prefs.sort===value)+'" data-nav-order="'+value+'">'+
    icon(navSortIcons[value])+text+icon('sortTick')+'</button>').join('');
  const colors=['#567c92','#a06573','#497e6b','#937642','#746998','#92725d','#497d84'];
  const body=rows.map(({key,name,count})=>{
    let hash=0;
    for(const c of key)hash=(hash*31+c.codePointAt(0))>>>0;
    const color=colors[hash%colors.length];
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
  renderNav();
  send('navigation',{section:kind,...next}).catch(err=>{
    if(prefs[kind]===next){prefs[kind]=previous;renderNav();}
    toast(err.message,true);
  });
}
function toggleCategory(kind){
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
nav.addEventListener('click',e=>{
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
function closeSortMenu(){nav.querySelector('.navSortMenu:popover-open')?.hidePopover();}
nav.addEventListener('scroll',closeSortMenu);
window.addEventListener('resize',closeSortMenu);

// 设置页内的调整随保存生效，其他页面拖动后立即记住。
let draftMainOrder=null;
const navKey=row=>row.dataset.scope||row.id;
function arrangeMainNav(){
  const list=$('#mainNav'),order=draftMainOrder||data.settings.mainOrder;
  if(!list||!order)return;
  const rows=new Map([...list.children].map(row=>[navKey(row),row]));
  for(const key of order)if(rows.has(key))list.append(rows.get(key));
}
function saveMainOrder(order){
  if(!settingsPane.hidden){draftMainOrder=order;return;}
  const previous=data.settings.mainOrder;
  data.settings.mainOrder=order;
  send('navigation',{section:'main',order}).catch(err=>{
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
let navDrag=null;
function sortableRow(target){
  return target.closest(data.settings.mainOrder?'.categoryRows .navItem,#mainNav .navItem':'.categoryRows .navItem');
}
nav.addEventListener('pointerdown',e=>{
  const row=sortableRow(e.target);
  if(!row||e.button!==0||navDrag||e.pointerType==='touch')return;
  navDrag={row,list:row.parentElement,next:row.nextElementSibling,id:e.pointerId,y:e.clientY,start:e.clientY};
  if(e.isTrusted)row.setPointerCapture(e.pointerId);
});
function moveNavRow(){
  const d=navDrag;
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
  const box=nav.getBoundingClientRect(), bounds=d.list.getBoundingClientRect();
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
  if(!d.list.isConnected)return;
  if(cancel)d.list.insertBefore(d.row,d.next);
  else if(d.row.nextElementSibling!==d.next)saveRowOrder(d.list);
}
nav.addEventListener('pointerup',e=>endNavDrag(e,false));
nav.addEventListener('pointercancel',e=>endNavDrag(e,true));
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

function mountGroupDraft(draft){
  if(!draft.dataset.gid){$('#newGroup').parentElement.after(draft);return;}
  const row=nav.querySelector('[data-scope="g:'+draft.dataset.gid+'"]');
  if(row){row.hidden=true;row.after(draft);}
}
function startGroup(theme=null,group=null){
  const host=theme?modal:nav;
  if(!theme&&sidebar.collapsed)$('#collapseNav').click();
  const current=host.querySelector('.groupDraft input');
  if(current){current.focus();return;}
  const draft=document.createElement('div');
  draft.className='groupDraft';
  draft.id=theme?'pickerDraft':'groupDraft';
  if(group)draft.dataset.gid=group.id;
  draft.innerHTML='<input maxlength="32" placeholder="分组名称" aria-label="分组名称">'+
    '<button title="保存分组">'+icon('check')+'</button><button title="取消">'+icon('close')+'</button>';
  const add=theme?$('#addGroup'):$('#newGroup');
  if(theme){add.parentElement.before(draft);add.hidden=true;}
  else mountGroupDraft(draft);
  const input=draft.querySelector('input'), [save,cancel]=draft.querySelectorAll('button');
  if(group){input.value=group.name;input.setAttribute('aria-label','重命名分组');}
  function close(){
    draft.remove();add.hidden=false;
    if(group){
      const row=nav.querySelector('[data-scope="g:'+group.id+'"]');
      if(row){row.hidden=false;row.focus({preventScroll:true});}
    }
  }
  cancel.onclick=close;
  save.onclick=()=>run(async()=>{
    const name=input.value.trim();
    if(!name){input.focus();return;}
    if(group&&name===group.name){close();return;}
    if(data.groups.some(g=>g.id!==group?.id&&g.name.toLowerCase()===name.toLowerCase())){
      toast('已有同名分组，请换个名称。',true);input.select();return;
    }
    input.disabled=save.disabled=cancel.disabled=true;
    try{
      const state=group?await send('rename',{gid:group.id,name}):await send('create',{key:theme?.id,name});
      const showPicker=theme&&modal.open&&draft.isConnected;
      close();
      setState(state);
      if(showPicker)groups(theme);
      else if(!theme&&!group)choose('g:'+state.groups.at(-1).id);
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
