let generalSort=sort.value, currentGroupId=null, groupDrag=null;
function syncGroupSort(){
  const group=activeGroup(), custom=sort.querySelector('[value=custom]');
  $('#manage').hidden=!group;
  $('#phrase').disabled=!group||!data.current||!!data.trial||!group.members.some(k=>byId.has(k)&&byId.get(k).installed!==false);
  $('#phrase').title=$('#phrase').disabled?'需要连接清风且分组中有已安装的主题':'导入用户短语 · 按分组顺序循环切换';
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

$('#phrase').onclick=()=>{
  const group=activeGroup(), prefs=data.settings.phrase;
  if(!group||busy)return;
  const choices=[...sort.options].map(o=>'<option value="'+o.value+'">'+o.textContent+'</option>').join('');
  show('导入用户短语',
    '<div class="phraseFields"><label>短语名称<input id="phName" maxlength="64" value="'+esc(group.name)+'"></label>'+
    '<label>编码<input id="phCode" maxlength="64" value="'+esc(prefs.code)+'" spellcheck="false"></label>'+
    '<label>权重<input type="number" id="phWeight" value="'+prefs.weight+'"></label>'+
    '<label>顺序<input type="number" id="phPosition" value="'+prefs.position+'"></label></div>'+
    '<p class="phraseHint">同编码时，权重高的靠前。权重相同时，顺序小的靠前。</p>'+
    '<div class="phraseSequence"><strong>主题轮换顺序</strong><select id="phSort" aria-label="主题轮换顺序">'+
    '<option value="current">沿用当前顺序（'+sort.selectedOptions[0].textContent+'）</option>'+choices+'</select></div>'+
    '<div id="phList"></div><p class="phraseHint" id="phNote"></p>'+
    '<details class="phraseDetails"><summary>查看生成的表达式</summary><textarea readonly id="phText" aria-label="短语表达式"></textarea></details>'+
    '<label class="phRemember"><input type="checkbox" id="phRemember">将编码、权重、顺序和轮换方式设为默认</label>'+
    '<div id="phStatus" role="status"></div><div class="actions"><button class="secondary" id="phCancel">取消</button>'+
    '<button class="primary" id="phAccept" disabled>确认导入</button></div>',false);
  modal.classList.add('phraseDialog');
  const accept=$('#phAccept'),status=$('#phStatus'),sequence=$('#phSort'),text=$('#phText');
  sequence.value=prefs.sequence;
  let plan=null,delay,revision=0;
  function previewPhrase(){
    const id=++revision;
    clearTimeout(delay);
    accept.disabled=true;plan=null;text.value='';
    const rows=orderedMembers(group,sequence.value==='current'?sort.value:sequence.value).filter(t=>t.installed!==false);
    const skipped=group.members.length-rows.length;
    $('#phList').innerHTML=rows.map((t,i)=>'<span title="'+esc(t.id)+'"><small>'+(i+1)+'</small>'+esc(titleOf(t))+'</span>').join('');
    const filtered=rows.length-matching().filter(t=>t.installed!==false).length;
    $('#phNote').textContent='共 '+rows.length+' 款'+(filtered?'，含筛选外的 '+filtered+' 款':'')+'。'+(skipped?'已跳过 '+skipped+' 款未安装或不可用主题。':'')+
      '当前主题不在组内或已到末尾时，从第一款开始。';
    status.textContent='正在核对清风用户短语…';
    status.classList.remove('error');
    const args={gid:group.id,keys:rows.map(t=>t.id),sequence:sequence.value,name:$('#phName').value,code:$('#phCode').value,
      weight:$('#phWeight').valueAsNumber,position:$('#phPosition').valueAsNumber};
    delay=setTimeout(async()=>{
      if(!accept.isConnected||!modal.open)return;
      try{
        const result=await send('preparePhrase',args);
        if(id!==revision||!accept.isConnected)return;
        plan=result;text.value=result.text;
        accept.textContent=({add:'确认导入',update:'备份并更新',same:'完成'})[result.action];
        status.textContent=({add:'将在清风中新增一条用户短语。',update:'同名轮换短语已存在，将备份原文并更新、启用。',same:'清风中已有相同短语，无需重复导入。'})[result.action]+
          (result.others?'同编码的其他 '+result.others+' 条短语将保留。':'');
        accept.disabled=false;
      }catch(err){
        if(id===revision){status.textContent=err.message;status.classList.add('error');}
      }
    },180);
  }
  $('#phCancel').onclick=()=>modal.close();
  for(const field of $$('.phraseFields input,#phSort'))field.oninput=previewPhrase;
  accept.onclick=()=>run(async()=>{
    if(!plan)return;
    const controls=$$('#content input,#content button,#content select');
    controls.forEach(el=>el.disabled=true);
    const hold=e=>e.preventDefault();
    modal.addEventListener('cancel',hold);
    try{
      const result=await send('importPhrase',{token:plan.token,remember:$('#phRemember').checked});
      if(result.defaults)data.settings.phrase=result.defaults;
      modal.close();
      toast(({add:'已导入清风用户短语',update:'已备份并更新用户短语',same:'用户短语已是最新'})[result.action]);
    }catch(err){
      plan=null;status.textContent=err.message;status.classList.add('error');
    }finally{
      controls.forEach(el=>el.disabled=false);accept.disabled=!plan;
      modal.removeEventListener('cancel',hold);
    }
  });
  previewPhrase();
};
