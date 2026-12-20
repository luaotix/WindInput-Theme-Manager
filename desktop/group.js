// 所有分组入口共用后台返回的先序列表。成员仍只属于直接勾选的分组。
const groupById=id=>data.groups.find(g=>g.id===id);
const groupPath=g=>[...g.ancestors.map(id=>groupById(id)?.name),g.name].join(' / ');
const groupBranch=g=>data.groups.filter(item=>item.id===g.id||item.ancestors.includes(g.id));
const groupDepth=g=>g.ancestors.length+1;
const groupLimit=3;
function possibleParents(group=null){
  const branch=group?groupBranch(group):[];
  const height=group?Math.max(...branch.map(groupDepth))-groupDepth(group)+1:1;
  return data.groups.filter(g=>!branch.includes(g)&&groupDepth(g)+height<=groupLimit);
}
function parentOptions(group=null){
  return '<option value="">我的分组（顶层）</option>'+possibleParents(group)
    .map(g=>`<option value="${g.id}">${esc(groupPath(g))}</option>`).join('');
}
function parentSelector(id){
  return data.groups.length?`<label class="parentSelect">上级文件夹<select id="${id}">${parentOptions()}</select></label>`:'';
}
const folderStyles={
  default:['默认'],blue:['湖蓝','#5984ba'],jade:['青玉','#248e81'],amber:['琥珀','#d39239'],
  rose:['蔷薇','#c96983'],lilac:['藤紫','#906bba'],
  breeze:['清风','#168774','<path d="M5.4 13C9 9 14 17 17.6 12C19 9.7 15 9.4 15.2 11.4M6.4 16C10 13.2 13 18.3 16.6 16"/>'],
  moon:['月白','#505c99','<path fill="currentColor" stroke="none" d="M13 9.4a4.6 4.6 0 1 0 4 6 4.7 4.7 0 0 1-4-6Z"/><path d="M16.8 9.5V12M15.55 10.75h2.5"/>'],
  dawn:['朝阳','#d57549','<path d="M5.5 16h13M8.5 15a3.5 3.5 0 0 1 7 0M12 9V8M6 11l1 .8M18 11l-1 .8"/>'],
  hills:['山岚','#427c94','<path d="M5 16.7 10 10l3.5 4 2.4-2.3 3.2 5M12 15.7l1.5-1.7"/>'],
  leaf:['新叶','#619654','<path fill="currentColor" stroke="none" d="M7.2 16C5 10 12.8 11 17.8 8.8 17.1 15 15.3 18.2 9 17l5.5-4.6Z"/><path d="m7 18 2.8-2.7"/>'],
  petals:['花信','#c96694','<path fill="currentColor" stroke="none" fill-rule="evenodd" d="M12 9.8C15 6.1 17 10 15.4 11.6 20 11.8 18.6 16.3 15 15.1 15.9 19.4 11.3 19.8 11.6 16.2 8.7 20 5.7 16.4 8.6 14.4 4.2 13.5 6.3 9.6 9.4 11.4 8.1 7.5 11.3 7.4 12 9.8M13.5 13.2a1.5 1.5 0 1 0-3 0 1.5 1.5 0 0 0 3 0"/>'],
  star:['星芒','#9b6abb','<path fill="currentColor" stroke="none" d="m11 8 1.7 4 4 1.5-4 1.5L11 19l-1.6-4-4-1.5 4-1.5ZM17.3 8l.8 1.6 1.7.7-1.7.7-.8 1.6-.7-1.6-1.7-.7 1.7-.7Z"/>'],
  heart:['心愿','#c45962','<path fill="currentColor" stroke="none" d="M12 18.5C8 15.3 6.4 14 6.4 12.1c0-3.2 3.9-4.1 5.6-1.3 1.7-2.8 5.6-1.9 5.6 1.3 0 1.9-1.6 3.2-5.6 6.4Z"/>'],
  palette:['调色','#b47b49','<path fill="currentColor" stroke="none" fill-rule="evenodd" d="M12 8.4C4.5 8.4 4 18.4 11.4 18.4c3.6 0-.8-3 2.7-3.2C20.5 14.9 18.5 8.4 12 8.4M10 13.2a1 1 0 1 0-2 0 1 1 0 0 0 2 0M12.8 10.9a1 1 0 1 0-2 0 1 1 0 0 0 2 0M16 12a1 1 0 1 0-2 0 1 1 0 0 0 2 0"/>'],
  film:['放映','#4f7394','<path fill="currentColor" stroke="none" d="M9 9v9l8-4.5Z"/>'],
  notes:['音符','#8272b0','<path d="M10 16v-5.5L16 9v6"/><g fill="currentColor"><ellipse cx="8.6" cy="16" rx="1.5" ry="1.2"/><ellipse cx="14.6" cy="15" rx="1.5" ry="1.2"/></g>'],
  game:['游戏','#436d74','<path d="M5.5 13.5h5M8 11v5M14.2 14.6h.2M17.4 12h.2" stroke-width="2.1"/>']
};
function groupIcon(key){
  const style=folderStyles[key];
  if(!style?.[1])return icon('folder');
  return `<svg class="folderArt" viewBox="0 0 24 24" aria-hidden="true" fill="${style[1]}">
    <path d="M1.5 6a2.5 2.5 0 0 1 2.5-2.5h5L12 6h8a2.5 2.5 0 0 1 2.5 2.5V18a2.5 2.5 0 0 1-2.5 2.5H4A2.5 2.5 0 0 1 1.5 18Z"/>
    <path d="M1.5 9V6A2.5 2.5 0 0 1 4 3.5h5L12 6h8a2.5 2.5 0 0 1 2.5 2.5v.3Q22 7.6 20 7.6H4Q2 7.6 1.5 9" fill="#fff" opacity=".32"/>
    <g fill="none" color="#fff" stroke="currentColor" stroke-width="1.55" stroke-linecap="round" stroke-linejoin="round">${style[2]||''}</g>
  </svg>`;
}
function editGroupIcon(group){
  const children=groupBranch(group).length-1;
  const choices=Object.entries(folderStyles).map(([key,[name]])=>
    `<label><input type="radio" name="folderStyle" value="${key}" ${key===(group.icon||'default')?'checked':''}>${groupIcon(key)}<span>${name}</span></label>`).join('');
  show('修改图标',`<p class="meta">${esc(groupPath(group))}</p>
    <div class="folderPalette" role="radiogroup" aria-label="文件夹图标">${choices}</div>
    ${children?`<label class="phRemember"><input type="checkbox" id="applyChildren">应用到子文件夹（${children} 个）</label>`:''}
    <div class="actions"><button class="secondary" id="cancel">取消</button><button class="primary" id="save">应用</button></div>`);
  $('#cancel').onclick=()=>modal.close();
  $('.folderPalette input:checked').focus({preventScroll:true});
  $('#save').onclick=()=>run(async()=>{
    const chosen=$('.folderPalette input:checked').value;
    const recursive=!!$('#applyChildren')?.checked;
    if(chosen!==group.icon||recursive){
      setState(await send('groupIcon',{gid:group.id,icon:chosen,recursive}));
    }
    modal.close();
  });
}
function moveGroupFolder(group){
  show('移动分组',`<p class="meta">${esc(groupPath(group))}</p>
    <label class="parentSelect">移到<select id="destination">${parentOptions(group)}</select></label>
    <p class="meta">整个分支一起移动，最多三级。</p>
    <div class="actions"><button class="secondary" id="cancel">取消</button><button class="primary" id="save" disabled>移动</button></div>`);
  const destination=$('#destination');
  destination.value=group.parent||'';
  destination.onchange=()=>$('#save').disabled=destination.value===String(group.parent||'');
  $('#cancel').onclick=()=>modal.close();
  $('#save').onclick=()=>run(async()=>{
    const parent=Number(destination.value)||null;
    const state=await send('moveGroup',{gid:group.id,parent});
    revealGroup(state.groups.find(g=>g.id===group.id));
    setState(state);
    modal.close();
    groupButton(group.id)?.scrollIntoView({block:'nearest'});
  });
}

let generalSort=sort.value, currentGroupId=null, groupDrag=null;
function phraseThemes(group,recursive,sequence){
  const branch=recursive?groupBranch(group):[group];
  const ids=new Set(),rows=[];
  let duplicates=0,fromChildren=0;
  for(const folder of branch){
    const mode=sequence==='current'?(folder===activeGroup()?sort.value:folder.sort||generalSort):sequence;
    for(const t of orderedMembers(folder,mode)){
      if(t.installed===false)continue;
      if(ids.has(t.id)){duplicates++;continue;}
      ids.add(t.id);
      rows.push(t);
      if(folder!==group)fromChildren++;
    }
  }
  if(sequence!=='current'&&sequence!=='custom')rows.sort(order[sequence]);
  const skipped=new Set(branch.flatMap(folder=>folder.members)).size-rows.length;
  return {rows,skipped,duplicates,fromChildren};
}
function syncGroupSort(){
  const group=activeGroup(), custom=sort.querySelector('[value=custom]');
  const panel=$('#groupPhrasePane');
  if(!panel.hidden&&(panel.dataset.gid!==String(group?.id)||!data.current))closeGroupPhrase();
  $('#manage').hidden=!group;
  $('#phrase').disabled=!group||!data.current||
    !groupBranch(group).some(g=>g.members.some(k=>byId.has(k)&&byId.get(k).installed!==false));
  $('#phrase').title=$('#phrase').disabled?'需要连接清风且分组中有已安装的主题':'导入用户短语';
  custom.hidden=custom.disabled=!group;
  sort.title=group?'直接拖动组内主题即可自定义顺序':'主题排序';
  if(group){
    if(!currentGroupId&&sort.value!=='custom')generalSort=sort.value;
    if(group.id!==currentGroupId)sort.value=group.sort||generalSort;
  }else if(currentGroupId||sort.value==='custom'){
    sort.value=scope==='recent'?'recent':generalSort;
  }
  currentGroupId=group?.id||null;
}
function themeOrder(group,mode){
  if(!group||mode!=='custom')return order[mode]||order.updated;
  const rank=new Map(group.members.map((key,i)=>[key,i]));
  return (a,b)=>rank.get(a.id)-rank.get(b.id);
}
function changeGroupOrder(mode,keys=null){
  const group=activeGroup(), oldSort=group.sort, oldKeys=group.members;
  group.sort=sort.value=mode;
  if(keys)group.members=keys;
  render(!keys);
  send('sortGroup',{gid:group.id,sort:mode,order:keys}).catch(err=>{
    group.sort=oldSort;group.members=oldKeys;
    if(activeGroup()===group){sort.value=oldSort||generalSort;render();}
    toast(err.message,true);
  });
}
function orderedMembers(group,mode){
  return group.members.map(key=>byId.get(key)).filter(Boolean).sort(themeOrder(group,mode));
}
function moveGroupTheme(from,to){
  const group=activeGroup(), visible=matching().map(t=>t.id);
  if(from===to||from<0||to<0||from>=visible.length||to>=visible.length)return;
  const shown=new Set(visible);
  visible.splice(to,0,visible.splice(from,1)[0]);
  // Only shuffle visible slots. Keep hidden members and unavailable projects.
  let i=0,j=0;
  const ordered=orderedMembers(group,sort.value).map(t=>shown.has(t.id)?visible[i++]:t.id);
  changeGroupOrder('custom',group.members.map(key=>byId.has(key)?ordered[j++]:key));
}
const groupScroll=$('#scroll');
const reduceGroupMotion=matchMedia('(prefers-reduced-motion: reduce)');
const groupSlides=new WeakMap();
function rowRects(rows){return rows.map(row=>row.getBoundingClientRect());}
// 先读取当前画面再改变排版，快速反向拖动时也从上一帧的位置接着移动。
function slideGroupRows(rows,before){
  for(const row of rows)groupSlides.get(row)?.cancel();
  if(reduceGroupMotion.matches)return;
  const after=rowRects(rows);
  rows.forEach((row,i)=>{
    if(row.classList.contains('groupSlot'))return;
    const dx=before[i].left-after[i].left, dy=before[i].top-after[i].top;
    const scale=before[i].width/after[i].width;
    if(!Number.isFinite(scale)||(!dx&&!dy&&scale===1))return;
    const motion=row.animate([
      {transform:'translate('+dx+'px,'+dy+'px) scale('+scale+')',transformOrigin:'top left'},
      {transform:'none',transformOrigin:'top left'}
    ],{duration:175,easing:'cubic-bezier(.2,.75,.25,1)'});
    groupSlides.set(row,motion);
  });
}
function liftGroupTheme(d){
  hideDrop();
  d.rows=[...gallery.children];
  d.from=d.to=d.rows.indexOf(d.row);
  d.active=true;
  for(const row of d.rows)groupSlides.get(row)?.cancel();
  d.slots=rowRects(d.rows);
  d.scroll=groupScroll.scrollTop;
  const rect=d.slots[d.from];
  d.grabX=d.x-rect.left;
  d.grabY=d.y-rect.top;
  d.lift=document.createElement('div');
  d.lift.className='themeLift '+view;
  d.lift.inert=true;
  d.lift.style.width=$('.library').clientWidth+'px';
  const card=d.row.cloneNode(true);
  card.style.width=rect.width+'px';
  card.style.height=rect.height+'px';
  d.lift.append(card);
  document.body.append(d.lift);
  document.body.classList.add('reordering');
  d.row.classList.add('groupSlot');
  d.rows.forEach((row,i)=>row.style.order=i*2);
  d.frame=requestAnimationFrame(trackGroupDrag);
}
function trackGroupDrag(){
  const d=groupDrag;
  if(!d?.active)return;
  const box=groupScroll.getBoundingClientRect();
  if(d.x>=box.left&&d.x<=box.right){
    if(d.y<box.top+24)groupScroll.scrollTop-=10;
    else if(d.y>box.bottom-24)groupScroll.scrollTop+=10;
  }
  if(groupScroll.scrollTop!==d.lastScroll)locateGroupDrop(d);
  d.frame=requestAnimationFrame(trackGroupDrag);
}
function locateGroupDrop(d){
  d.lift.style.transform='translate3d('+(d.x-d.grabX)+'px,'+(d.y-d.grabY)+'px,0)';
  d.lastScroll=groupScroll.scrollTop;
  const box=groupScroll.getBoundingClientRect();
  let to=d.from;
  if(d.x>=box.left&&d.x<box.right&&d.y>=box.top&&d.y<box.bottom){
    // 固定按起拖时的格子命中，不能用正在移动的卡片作目标。
    const y=d.y+d.lastScroll-d.scroll;
    let best=Infinity;
    for(const [index,r] of d.slots.entries()){
      const dx=Math.max(r.left-d.x,0,d.x-r.right),dy=Math.max(r.top-y,0,y-r.bottom);
      const distance=dx*dx+dy*dy;
      if(distance<best){to=index;best=distance;}
      if(!distance)break;
    }
  }
  if(d.to===to)return;
  const before=rowRects(d.rows);
  d.to=to;
  d.row.style.order=2*to+Math.sign(to-d.from);
  slideGroupRows(d.rows,before);
}
gallery.addEventListener('pointerdown',e=>{
  if(!gallery.classList.contains('sortable')||groupDrag||e.button!==0||e.pointerType==='touch'||e.target.closest('button,input,.themeText'))return;
  const row=e.target.closest('article,.nameRow');
  if(!row)return;
  groupDrag={row,id:e.pointerId,x:e.clientX,y:e.clientY};
  row.setPointerCapture(e.pointerId);
});
gallery.addEventListener('pointermove',e=>{
  const d=groupDrag;
  if(!d||d.id!==e.pointerId)return;
  if(!d.active){
    if(Math.hypot(e.clientX-d.x,e.clientY-d.y)<6)return;
    liftGroupTheme(d);
  }
  d.x=e.clientX;d.y=e.clientY;
  locateGroupDrop(d);
});
function finishGroupDrag(cancel){
  const d=groupDrag;
  groupDrag=null;
  if(!d?.active)return;
  cancelAnimationFrame(d.frame);
  const before=rowRects(d.rows);
  before[d.from]=d.lift.firstElementChild.getBoundingClientRect();
  d.lift.remove();
  d.row.classList.remove('groupSlot');
  for(const row of d.rows)row.style.removeProperty('order');
  document.body.classList.remove('reordering');
  // Esc 可能早于松开鼠标。丢弃本次拖动产生的点击，下一次按下即恢复。
  const suppress=e=>{if(e.detail){e.preventDefault();e.stopImmediatePropagation();}};
  gallery.addEventListener('click',suppress,true);
  window.addEventListener('pointerdown',()=>gallery.removeEventListener('click',suppress,true),{once:true,capture:true});
  if(!d.row.isConnected)return;
  if(!cancel&&d.from!==d.to){
    before.splice(d.to,0,before.splice(d.from,1)[0]);
    moveGroupTheme(d.from,d.to);
  }
  slideGroupRows([...gallery.children],before);
}
function cancelGroupDrag(){finishGroupDrag(true);}
gallery.addEventListener('pointerup',e=>{
  if(e.pointerId!==groupDrag?.id)return;
  if(groupDrag.active){
    groupDrag.x=e.clientX;groupDrag.y=e.clientY;
    locateGroupDrop(groupDrag);
  }
  finishGroupDrag(false);
});
for(const type of ['lostpointercapture','pointercancel'])gallery.addEventListener(type,e=>{
  if(e.pointerId===groupDrag?.id)cancelGroupDrag();
});
window.addEventListener('blur',cancelGroupDrag);
window.addEventListener('resize',cancelGroupDrag);
gallery.addEventListener('keydown',e=>{
  if(!e.altKey||!gallery.classList.contains('sortable'))return;
  const delta={ArrowLeft:-1,ArrowRight:1,ArrowUp:-1,ArrowDown:1}[e.key];
  if(!delta)return;
  const row=e.target.closest('article,.nameRow');
  const i=[...gallery.children].indexOf(row);
  e.preventDefault();e.stopPropagation();
  if(!gallery.children[i+delta])return;
  moveGroupTheme(i,i+delta);
  const item=gallery.children[i+delta];
  (item.querySelector('input')||item).focus();
});

function closeGroupPhrase(restore=true){
  const panel=$('#groupPhrasePane');
  if(panel.hidden)return;
  panel.hidden=true;
  panel.replaceChildren();
  pane.classList.remove('groupEditing');
  pane.setAttribute('aria-label','右侧预览');
  $('#phrase').setAttribute('aria-expanded','false');
  if(restore)showPane();
}
$('#phrase').onclick=()=>{
  const group=activeGroup(), prefs=data.settings.phrase;
  if(!group||busy)return;
  const panel=$('#groupPhrasePane');
  if(!panel.hidden)return closeGroupPhrase();
  const nested=groupBranch(group).length>1;
  const ownCount=phraseThemes(group,false,'current').rows.length;
  const total=nested?phraseThemes(group,true,'current').rows.length:ownCount;
  const scopeInput=nested?`<div class="phraseScope"><strong>导入范围</strong>
    <div><label><input type="radio" name="phScope" id="phOwn" ${ownCount?'checked':''}>仅本文件夹 · ${ownCount}</label>
    <label><input type="radio" name="phScope" id="phNested" ${ownCount?'':'checked'}>包含子文件夹 · ${total}</label></div></div>`:'';
  const choices=[...sort.options].map(o=>'<option value="'+o.value+'">'+o.textContent+'</option>').join('');
  panel.dataset.gid=String(group.id);
  panel.innerHTML='<div class="phPanelHead"><h2>分组短语</h2><button id="phClose" class="icon" title="返回主题预览">'+icon('close')+'</button></div>'+
    '<div class="phPanelBody">'+
    (typeof openThemePlans==='function'?'<div class="phChoice"><strong>导入固定名单</strong><button type="button" id="phDynamic" class="secondary">创建动态方案</button>'+
      '<p class="phraseHint">直接导入后，分组变动不会更新短语。动态方案会跟随分组，只带入名称、范围和切换方式。</p></div>':'')+scopeInput+
    (typeof openThemePhrases==='function'?phraseModeFields(prefs.mode):'')+
    '<div class="phraseFields"><label>短语名称<input id="phName" maxlength="64" value="'+esc(group.name)+'"></label>'+
    '<label>编码<input id="phCode" maxlength="64" value="'+esc(prefs.code)+'" spellcheck="false"></label>'+
    '<label>权重<input type="number" id="phWeight" value="'+prefs.weight+'"></label>'+
    '<label>顺序<input type="number" id="phPosition" value="'+prefs.position+'"></label></div>'+
    '<p class="phraseHint">同编码时，权重高的靠前。权重相同时，顺序小的靠前。</p>'+
    '<div class="phraseSequence"><strong>主题轮换顺序</strong><select id="phSort" aria-label="主题轮换顺序">'+
    '<option value="current">沿用当前顺序</option>'+choices+'</select></div>'+
    '<div id="phList"></div><p class="phraseHint" id="phNote"></p>'+
    (typeof phraseExpressionHtml==='function'?phraseExpressionHtml():'<details class="phraseDetails"><summary>查看生成的表达式</summary><textarea readonly id="phText" aria-label="短语表达式"></textarea></details>')+
    '<label class="phRemember"><input type="checkbox" id="phRemember">记住编码、权重、顺序和切换方式</label></div>'+
    '<div class="phPanelFooter"><div id="phStatus" role="status"></div><div class="actions"><button class="secondary" id="phCancel">取消</button>'+
    '<button class="primary" id="phAccept" disabled>确认导入</button></div></div>';
  panel.hidden=false;
  pane.classList.add('groupEditing');
  pane.setAttribute('aria-label','分组短语');
  $('#phrase').setAttribute('aria-expanded','true');
  clearPaneFrames();showPane();
  const accept=$('#phAccept'),status=$('#phStatus'),sequence=$('#phSort'),text=$('#phText');
  const expression=typeof initPhraseExpression==='function'?initPhraseExpression(panel):value=>{text.value=value||'';};
  sequence.value=prefs.sequence;
  const nameField=$('#phName');
  let editedName=false;
  nameField.addEventListener('input',()=>editedName=true);
  function suggestName(){
    if(editedName)return;
    const base=group.name.slice(0,61).replace(/[\uD800-\uDBFF]$/,'');
    nameField.value=$('#phRandom')?.checked?base+'·随机':group.name;
  }
  suggestName();
  for(const field of $$('[name="phMode"]'))field.addEventListener('input',suggestName);
  let plan=null,delay,revision=0;
  function previewPhrase(){
    const id=++revision;
    clearTimeout(delay);
    accept.disabled=true;plan=null;expression();
    const recursive=!!$('#phNested')?.checked;
    const random=!!$('#phRandom')?.checked;
    sequence.parentElement.hidden=random;
    sequence.options[0].textContent=recursive?'按文件夹各自的顺序':'沿用当前顺序（'+sort.selectedOptions[0].textContent+'）';
    const {rows,skipped,duplicates,fromChildren}=phraseThemes(group,recursive,random?'current':sequence.value);
    $('#phList').innerHTML=rows.map((t,i)=>'<span title="'+esc(t.id)+'"><small>'+(i+1)+'</small>'+esc(titleOf(t))+'</span>').join('');
    const filtered=ownCount-matching().filter(t=>t.installed!==false).length;
    $('#phNote').textContent='共 '+rows.length+' 款'+(recursive?'，子文件夹补充 '+fromChildren+' 款':'')+
      (filtered?'，含本组筛选外的 '+filtered+' 款':'')+'。'+(duplicates?'已去除 '+duplicates+' 个重复项。':'')+
      (skipped?'已跳过 '+skipped+' 款未安装或不可用主题。':'')+
      (rows.length===1?'只有一款，直接切换到该主题。':random?'排除当前主题。随机短语会写入两份名单，名单较长时可创建动态方案。':'当前主题不在组内或已到末尾时，从第一款开始。');
    if(!rows.length){
      status.textContent='本文件夹没有已安装的主题，请选择「包含子文件夹」。';
      status.classList.remove('error');
      accept.textContent='确认导入';
      return;
    }
    status.textContent='正在核对清风用户短语…';
    status.classList.remove('error');
    const args={gid:group.id,recursive,keys:rows.map(t=>t.id),sequence:sequence.value,name:nameField.value,code:$('#phCode').value,
      weight:$('#phWeight').valueAsNumber,position:$('#phPosition').valueAsNumber};
    if(random)args.mode='random';
    delay=setTimeout(async()=>{
      if(!accept.isConnected)return;
      try{
        const result=await send('preparePhrase',args);
        if(id!==revision||!accept.isConnected)return;
        plan=result;expression(result.text,random&&rows.length>1?'random':'cycle');
        accept.textContent=({add:'确认导入',update:'备份并更新',same:'完成'})[result.action];
        status.textContent=(typeof phraseSize==='function'?phraseSize(result.text)+' · ':'')+({add:'将在清风中新增一条用户短语。',update:'同名短语已存在，将备份原文并更新、启用。',same:'清风中已有相同短语，无需重复导入。'})[result.action]+
          (result.others?'同编码的其他 '+result.others+' 条短语将保留。':'');
        accept.disabled=false;
      }catch(err){
        if(id===revision){status.textContent=err.message;status.classList.add('error');}
      }
    },180);
  }
  const dynamic=$('#phDynamic');
  if(dynamic)dynamic.onclick=()=>openThemePlans({value:String(group.id),recursive:!!$('#phNested')?.checked,
    mode:$('#phRandom')?.checked?'random':'cycle',name:nameField.value.trim()||group.name});
  $('#phCancel').onclick=$('#phClose').onclick=()=>closeGroupPhrase();
  for(const field of $$('.phraseFields input,#phSort,.phraseScope input'))field.oninput=previewPhrase;
  accept.onclick=()=>run(async()=>{
    if(!plan)return;
    const controls=$$('#groupPhrasePane input,#groupPhrasePane button,#groupPhrasePane select');
    controls.forEach(el=>el.disabled=true);
    try{
      const result=await send('importPhrase',{token:plan.token,remember:$('#phRemember').checked});
      if(typeof refreshThemeCounts==='function')refreshThemeCounts();
      if(result.defaults)data.settings.phrase=result.defaults;
      closeGroupPhrase();
      toast(({add:'已导入清风用户短语',update:'已备份并更新用户短语',same:'用户短语已是最新'})[result.action]);
    }catch(err){
      plan=null;status.textContent=err.message;status.classList.add('error');
    }finally{
      controls.forEach(el=>el.disabled=false);accept.disabled=!plan;
    }
  });
  previewPhrase();
};
