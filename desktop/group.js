import { $, esc, gallery, icon, modal, show, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { busy, run, savePreference } from './tasks.js';
import { activeGroup, byId, data, libraryState, pane, regularSort, sort, view } from './library-state.js';
import { isSeriesSort } from './series-order.js';
import { titleOf } from './theme-info.js';
import { hideDrop } from './drop-hint.js';
import {
  folderStyles, generalSort, groupBranch, groupButton, groupById, groupIcon, groupPath, orderedMembers,
  parentOptions, phraseThemes, updateGroupSort
} from './group-model.js';
import { createLatestAsync } from './latest-async.js';
import { setState } from './library-refresh.js';
import {
  initPhraseExpression, phraseExpressionHtml, phraseModeFields, phraseSize
} from './phrase-expression.js';
import { refreshThemeCounts } from './theme-counts.js';
import { bindLibrary, libraryField, libraryName } from './phrase-library.js';
import { themePreview } from './theme-preview.js';

let groupActions;
export function bindGroups({render,showPane}){
  groupActions={render,showPane};
}

export function editGroupIcon(group){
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
export function moveGroupFolder(group){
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
    setState(state);
    modal.close();
    groupButton(group.id)?.scrollIntoView({block:'nearest'});
  });
}

export let groupDrag=null;
export function syncGroupSort(){
  const group=activeGroup(), custom=sort.querySelector('[value=custom]');
  const panel=$('#groupPhrasePane');
  if(!panel.hidden&&(panel.dataset.gid!==String(group?.id)||!data.current))closeGroupPhrase();
  $('#manage').hidden=!group;
  $('#phrase').disabled=!group||!data.current||
    !groupBranch(group).some(g=>g.members.some(k=>byId.has(k)&&byId.get(k).installed!==false));
  $('#phrase').title=$('#phrase').disabled?'需要连接清风且分组中有已安装的主题':'导入用户短语';
  custom.hidden=custom.disabled=!group;
  sort.title=group?'直接拖动组内主题即可自定义顺序':'主题排序';
  updateGroupSort(group);
}
export function changeGroupOrder(mode,keys=null){
  const group=activeGroup(), oldSort=group.sort, oldKeys=group.members;
  group.sort=sort.value=mode;
  if(keys)group.members=keys;
  groupActions.render(!keys);
  savePreference('sortGroup',{gid:group.id,sort:mode,order:keys}).catch(err=>{
    group.sort=oldSort;group.members=oldKeys;
    if(activeGroup()===group){sort.value=oldSort||generalSort;groupActions.render();}
    toast(err.message,true);
  });
}
function moveGroupTheme(from,to){
  const group=activeGroup(), visible=libraryState.matching().map(t=>t.id);
  if(from===to||from<0||to<0||from>=visible.length||to>=visible.length)return;
  const shown=new Set(visible);
  visible.splice(to,0,visible.splice(from,1)[0]);
  // Only shuffle visible slots. Keep hidden members and unavailable projects.
  let i=0,j=0;
  const ordered=orderedMembers(group,regularSort()).map(t=>shown.has(t.id)?visible[i++]:t.id);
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
  d.lift.classList.toggle('portrait',gallery.classList.contains('portrait'));
  d.lift.inert=true;
  d.lift.style.width=$('.library').clientWidth+'px';
  const card=d.row.cloneNode(true);
  if(d.lift.classList.contains('portrait'))card.style.padding=getComputedStyle(d.row).padding;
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
  if(!gallery.classList.contains('sortable')||overlayStack.active||groupDrag||e.button!==0||e.pointerType==='touch'||e.target.closest('button,input,.themeText'))return;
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
export function cancelGroupDrag(){finishGroupDrag(true);}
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

export function closeGroupPhrase(restore=true){
  const panel=$('#groupPhrasePane');
  if(panel.hidden)return;
  panel.hidden=true;
  delete panel.refreshGroup;
  panel.replaceChildren();
  pane.classList.remove('groupEditing');
  pane.setAttribute('aria-label','右侧预览');
  $('#phrase').setAttribute('aria-expanded','false');
  if(restore)groupActions.showPane();
}
export function openGroupPhrase(go){
  const initialGroup=activeGroup();
  const prefs=data.settings.phrase;
  if(!initialGroup||busy)return;
  const panel=$('#groupPhrasePane');
  if(!panel.hidden)return closeGroupPhrase();
  const scopeInput=`<div class="phraseScope" hidden><strong>导入范围</strong>
    <div><label><input type="radio" name="phScope" id="phOwn"><span></span></label>
    <label><input type="radio" name="phScope" id="phNested"><span></span></label></div></div>`;
  const choices=[...sort.options].filter(o=>!isSeriesSort(o.value)).map(o=>'<option value="'+o.value+'">'+o.textContent+'</option>').join('');
  const groupId=initialGroup.id;
  panel.dataset.gid=String(groupId);
  const getGroup=()=>groupById(groupId);
  panel.innerHTML='<div class="phPanelHead"><h2>分组短语</h2><button id="phClose" class="icon" title="返回主题预览">'+icon('close')+'</button></div>'+
    '<div class="phPanelBody">'+
    '<div class="phChoice"><strong>导入固定名单</strong><button type="button" id="phDynamic" class="secondary">创建动态方案</button>'+
      '<p class="phraseHint">直接导入后，分组变动不会更新短语。动态方案会跟随分组，只带入名称、范围和切换方式。</p></div>'+scopeInput+
    phraseModeFields(prefs.mode)+
    '<div class="phraseFields"><label>短语名称<input id="phName" maxlength="64" value="'+esc(initialGroup.name)+'"></label>'+
    '<label>编码<input id="phCode" maxlength="64" value="'+esc(prefs.code)+'" spellcheck="false"></label>'+
    '<label>权重<input type="number" id="phWeight" value="'+prefs.weight+'"></label>'+
    '<label>顺序<input type="number" id="phPosition" value="'+prefs.position+'"></label></div>'+
    libraryField()+
    '<p class="phraseHint">同编码时，权重高的靠前。权重相同时，顺序小的靠前。</p>'+
    '<div class="phraseSequence"><strong>主题轮换顺序</strong><select id="phSort" aria-label="主题轮换顺序">'+
    '<option value="current">沿用当前顺序</option>'+choices+'</select></div>'+
    '<div id="phList"></div><p class="phraseHint" id="phNote"></p>'+
    phraseExpressionHtml()+
    '<label class="phRemember"><input type="checkbox" id="phRemember">记住编码、权重、顺序和切换方式</label></div>'+
    '<div class="phPanelFooter"><div id="phStatus" role="status"></div><div class="actions"><button class="secondary" id="phCancel">取消</button>'+
    '<button class="primary" id="phAccept" disabled>确认导入</button></div></div>';
  panel.hidden=false;
  pane.classList.add('groupEditing');
  pane.setAttribute('aria-label','分组短语');
  $('#phrase').setAttribute('aria-expanded','true');
  themePreview.clearFrames();groupActions.showPane();
  const query=selector=>panel.querySelector(selector);
  const accept=query('#phAccept'),status=query('#phStatus'),sequence=query('#phSort');
  const library=query('#phLibrary');
  const expression=initPhraseExpression(panel);
  sequence.value=prefs.sequence;
  const nameField=query('#phName');
  let editedName=false;
  nameField.addEventListener('input',()=>editedName=true);
  function suggestName(){
    const group=getGroup();
    if(editedName||!group)return;
    const base=group.name.slice(0,61).replace(/[\uD800-\uDBFF]$/,'');
    nameField.value=query('#phRandom')?.checked?base+'·随机':group.name;
  }
  for(const field of panel.querySelectorAll('[name="phMode"]'))field.addEventListener('input',suggestName);
  let plan=null,preferred='';
  const validation=createLatestAsync(accept,180),libraryReads=createLatestAsync(library);
  function reportError(message){
    const retry=document.createElement('button');
    retry.id='phRetry';
    retry.textContent='重新读取';
    retry.onclick=()=>loadLibraries();
    status.replaceChildren(message+' ',retry);
    status.classList.add('error');
  }
  async function loadLibraries(failure=''){
    const current=libraryReads.begin();
    library.disabled=true;
    status.classList.remove('error');
    status.textContent='正在读取清风词库……';
    previewPhrase();
    try{
      const books=await send('phraseLibraries');
      if(!current())return;
      bindLibrary(library,books,undefined,()=>{
        preferred=library.value;
        previewPhrase();
      },preferred);
      if(failure)reportError(failure);
      else previewPhrase();
    }catch(err){
      if(current())reportError(failure?failure+' '+err.message:err.message);
    }
  }
  function previewPhrase(){
    const group=getGroup();
    validation.cancel();
    accept.disabled=true;plan=null;expression();
    if(!group)return;
    const recursive=!!query('#phNested')?.checked;
    const random=!!query('#phRandom')?.checked;
    sequence.parentElement.hidden=random;
    const orderLabel=[...sort.options].find(o=>o.value===regularSort()).textContent;
    sequence.options[0].textContent=recursive?'按文件夹各自的顺序':'沿用分组顺序（'+orderLabel+'）';
    const {rows,skipped,duplicates,fromChildren}=phraseThemes(group,recursive,random?'current':sequence.value);
    query('#phList').innerHTML=rows.map((t,i)=>'<span title="'+esc(t.id)+'"><small>'+(i+1)+'</small>'+esc(titleOf(t))+'</span>').join('');
    const own=recursive?phraseThemes(group,false,'current').rows:rows;
    const filtered=own.length-libraryState.matching(own).length;
    query('#phNote').textContent='共 '+rows.length+' 款'+(recursive?'，子文件夹补充 '+fromChildren+' 款':'')+
      (filtered?'，含本组筛选外的 '+filtered+' 款':'')+'。'+(duplicates?'已去除 '+duplicates+' 个重复项。':'')+
      (skipped?'已跳过 '+skipped+' 款未安装或不可用主题。':'')+
      (rows.length===1?'只有一款，直接切换到该主题。':random?'排除当前主题。随机短语会写入两份名单，名单较长时可创建动态方案。':'当前主题不在组内或已到末尾时，从第一款开始。');
    if(library.disabled)return;
    if(library.selectedIndex<0||library.selectedOptions[0].disabled){
      reportError('原词库已不可用，请重新选择存放词库。');
      return;
    }
    if(!rows.length){
      status.textContent='本文件夹没有已安装的主题，请选择「包含子文件夹」。';
      status.classList.remove('error');
      accept.textContent='确认导入';
      return;
    }
    status.textContent='正在核对清风用户短语……';
    status.classList.remove('error');
    const args={gid:group.id,library:library.value,recursive,keys:rows.map(t=>t.id),sequence:sequence.value,name:nameField.value,code:query('#phCode').value,
      weight:query('#phWeight').valueAsNumber,position:query('#phPosition').valueAsNumber};
    if(random)args.mode='random';
    validation.schedule(async current=>{
      try{
        const result=await send('preparePhrase',args);
        if(!current())return;
        plan=result;expression(result.text,random&&rows.length>1?'random':'cycle');
        accept.textContent=({add:'确认导入',update:'备份并更新',same:'完成'})[result.action];
        const elsewhere=result.otherLibraries.map(name=>'「'+libraryName(name)+'」').join('、');
        status.textContent=phraseSize(result.text)+' · '+libraryName(args.library)+' · '+({add:elsewhere?elsewhere+'已有同名同码短语，本次将另建一条。':'将新增一条用户短语。',update:'同名短语已存在，将备份原文并更新、启用。',same:'已有相同短语，无需重复导入。'})[result.action]+
          (result.others?'同编码的其他 '+result.others+' 条短语将保留。':'');
        accept.disabled=false;
      }catch(err){
        if(current())reportError(err.message);
      }
    });
  }
  query('#phDynamic').onclick=()=>{
    const group=getGroup();
    if(group)go('themePlans',{fromGroup:{
      value:String(group.id),recursive:!!query('#phNested')?.checked,
      mode:query('#phRandom')?.checked?'random':'cycle',name:nameField.value.trim()||group.name
    }});
  };
  query('#phCancel').onclick=query('#phClose').onclick=()=>closeGroupPhrase();
  for(const field of panel.querySelectorAll('.phraseFields input,#phSort,.phraseScope input'))field.oninput=previewPhrase;
  accept.onclick=()=>run(async()=>{
    if(!plan)return;
    const controls=[...panel.querySelectorAll('input,button,select')];
    controls.forEach(el=>el.disabled=true);
    try{
      const result=await send('importPhrase',{token:plan.token,remember:query('#phRemember').checked});
      refreshThemeCounts();
      if(result.defaults)data.settings.phrase=result.defaults;
      closeGroupPhrase();
      toast(({add:'已导入清风用户短语',update:'已备份并更新用户短语',same:'用户短语已是最新'})[result.action]);
    }catch(err){
      if(!accept.isConnected)return;
      controls.forEach(el=>el.disabled=false);
      loadLibraries(err.message);
    }
  });
  panel.refreshGroup=()=>{
    const group=getGroup();
    if(!group)return closeGroupPhrase();
    const own=query('#phOwn'),nested=query('#phNested'),section=own.closest('.phraseScope');
    const count=phraseThemes(group,false,'current').rows.length;
    const hasChildren=groupBranch(group).length>1;
    if(section.hidden||!hasChildren){
      nested.checked=hasChildren&&!count;
      own.checked=!nested.checked;
    }
    section.hidden=!hasChildren;
    own.nextElementSibling.textContent='仅本文件夹 · '+count;
    if(hasChildren)nested.nextElementSibling.textContent='包含子文件夹 · '+phraseThemes(group,true,'current').rows.length;
    suggestName();
    loadLibraries();
  };
  panel.refreshGroup();
}
