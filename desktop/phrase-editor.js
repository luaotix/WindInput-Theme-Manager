import { esc, icon } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { data } from './library-state.js';
import { titleOf } from './theme-info.js';
import { editorDraft } from './editor-drafts.js';
import { groupBranch, groupById, groupPath, phraseThemes } from './group-model.js';
import { createLatestAsync } from './latest-async.js';
import { bindLibrary, libraryField, libraryName } from './phrase-library.js';
import {
  initPhraseExpression, isPhraseThemeInstalled, phraseExpressionHtml, phraseModeFields, phraseSize,
  phraseThemeLabel
} from './phrase-expression.js';

function phraseEditorMarkup(row,creating,custom,choices){
  return `
      <div class="pmForm">
        <div class="pmTitle"><h2 class="truncate" title="${esc(row.name)}">${creating?'新增短语':esc(row.name||'未命名')}</h2>
          <label class="phRemember"><input type="checkbox" id="pmEnabled" ${row.enabled?'checked':''}>在清风中启用</label>
        </div>
        <div class="phraseFields">
          <label>短语名称<input id="phName" maxlength="64" value="${esc(row.name)}"></label>
          <label>编码<input id="phCode" maxlength="64" value="${esc(row.code)}" spellcheck="false"></label>
          <label>权重<input type="number" id="phWeight" value="${row.weight}"></label>
          <label>顺序<input type="number" id="phPosition" value="${row.position}"></label>
        </div>
        ${libraryField()}
        ${custom?'<p class="phraseHint">修改短语名称只改变候选窗中的显示文字，原有切换命令保持不变。</p>':choices?'':phraseModeFields(row.mode,creating)}
        <p class="phraseHint" id="pmRule"></p>
        <div class="phraseSequence pmMembers" ${custom?'hidden':''}><strong id="pmCount"></strong>
          <button id="pmAdd" aria-expanded="${creating}" aria-controls="pmPicker" class="secondary"></button></div>
        <div id="pmPicker" ${creating?'':'hidden'}>
          <div class="pmSources">
            <select id="pmSource" aria-label="选择主题来源"><option value="">全部已安装主题</option>
              ${data.groups.map(g=>`<option value="${g.id}">${esc(groupPath(g))}</option>`).join('')}</select>
            <input id="pmFind" type="search" placeholder="搜索主题" aria-label="搜索可选主题" autocomplete="off">
          </div>
          <div class="pmPickTools">
            <label class="phRemember" hidden><input type="checkbox" id="pmSub">包含子文件夹</label>
            <span id="pmMatches"></span><div class="space"></div>
            <button id="pmAll">全选</button><button id="pmNone">取消全选</button>
          </div>
          <div id="pmOptions"></div>
        </div>
        <div id="pmKeys" ${custom?'hidden':''}></div>
        ${phraseExpressionHtml()}
      </div>
      <div class="pmFooter">
        <div id="phStatus" role="status"></div>
        <div id="pmActions" ${row.readOnly?'hidden':''}>
          <button id="pmDelete" ${creating?'hidden':''}>${icon('trash')}删除短语</button><div class="space"></div>
          <button id="pmReset" class="secondary">${creating?'取消':'还原'}</button>
          <button id="pmConfirm" class="primary" disabled>${creating?'确认新增':'备份并保存'}</button>
        </div>
        <div id="pmDeleteConfirm" hidden>
          <strong>备份并删除「${esc(libraryName(row.library))}」中的「${esc(row.name)}」（${esc(row.code)}）？</strong>
          <button class="secondary" id="pmCancelDelete">取消</button>
          <button class="danger" id="pmRemove">确认删除</button>
        </div>
      </div>`;
}

function bindPhraseMembers(detail,{keys,aliases,custom,creating,selectedMode,preview}){
  const query=selector=>detail.querySelector(selector);
  const add=query('#pmAdd'),members=query('#pmKeys');
  const available=data.items.filter(t=>t.installed!==false).sort((a,b)=>titleOf(a).localeCompare(titleOf(b),'zh-CN'));
  const picker=query('#pmPicker'),source=query('#pmSource'),find=query('#pmFind'),sub=query('#pmSub'),options=query('#pmOptions');

  function togglePicker(){
    add.innerHTML=picker.hidden?icon('add')+'添加主题':'完成选择';
    add.setAttribute('aria-expanded',String(!picker.hidden));
    if(!picker.hidden)showOptions();
  }
  function paint(){
    query('#pmCount').textContent='主题 · '+keys.length;
    if(!picker.hidden)syncOptions();
    members.hidden=custom||!keys.length;
    const showNames=selectedMode()==='choices';
    members.innerHTML=keys.map((key,i)=>`<div data-i="${i}">
        <small>${i+1}</small><span class="truncate" title="${esc(key)}">${esc(phraseThemeLabel(key))}</span>
        ${isPhraseThemeInstalled(key)?'':'<small>未安装</small>'}
        ${showNames?`<input class="pmAlias" aria-label="${esc(phraseThemeLabel(key))} 的候选名称" maxlength="64" placeholder="候选名称" value="${esc(aliases.get(key)??phraseThemeLabel(key))}">`:''}
        <button class="icon" title="上移" data-move="-1" ${i===0?'disabled':''}>${icon('up')}</button>
        <button class="icon" title="下移" data-move="1" ${i===keys.length-1?'disabled':''}>${icon('down')}</button>
        <button class="icon" title="从短语移除" data-move="0">${icon('close')}</button></div>`).join('');
    preview();
  }
  let visible=[],suggested='';
  function showOptions(){
    const folder=groupById(+source.value),nested=folder&&groupBranch(folder).length>1;
    sub.parentElement.hidden=!nested;
    const term=find.value.trim().toLowerCase();
    const pool=folder?phraseThemes(folder,nested&&sub.checked,'current').rows:available;
    visible=pool.filter(t=>!term||[titleOf(t),t.id].some(s=>s.toLowerCase().includes(term)));
    query('#pmAll').textContent=term?'全选结果':folder?'全选本组':'全选';
    options.innerHTML=visible.map(t=>`<label title="${esc(titleOf(t))}（${esc(t.id)}）">
        <input type="checkbox" value="${esc(t.id)}"><span class="truncate">${esc(titleOf(t))}</span></label>`).join('')||
      '<span class="phraseHint">'+(term?'没有匹配的主题。':nested&&!sub.checked?'本组没有已安装主题，可勾选「包含子文件夹」。':'没有已安装的主题。')+'</span>';
    syncOptions();
  }
  function syncOptions(){
    const chosen=new Set(keys);
    let count=0;
    for(const box of options.querySelectorAll('input')){
      box.checked=chosen.has(box.value);
      if(box.checked)count++;
    }
    query('#pmMatches').textContent=count+' / '+visible.length+' 款';
    query('#pmAll').disabled=count===visible.length;
    query('#pmNone').disabled=!count;
  }
  function choose(ids,checked){
    const set=new Set(keys);
    for(const key of ids)if(checked)set.add(key);else set.delete(key);
    keys.splice(0,keys.length,...set);
    paint();
  }
  options.onchange=e=>choose([e.target.value],e.target.checked);
  query('#pmAll').onclick=()=>choose(visible.map(t=>t.id),true);
  query('#pmNone').onclick=()=>choose(visible.map(t=>t.id),false);
  find.oninput=sub.onchange=()=>{options.scrollTop=0;showOptions();};
  source.onchange=()=>{
    find.value='';options.scrollTop=0;sub.checked=false;
    const folder=groupById(+source.value);
    if(folder){
      sub.checked=!phraseThemes(folder,false,'current').rows.length;
      const name=query('#phName');
      if(creating&&(!name.value||(!keys.length&&name.value===suggested))){
        name.value=suggested=folder.name;preview();
      }
    }
    showOptions();
  };
  add.onclick=()=>{picker.hidden=!picker.hidden;togglePicker();};
  members.oninput=e=>{
    aliases.set(keys[e.target.parentElement.dataset.i],e.target.value);
    preview();
  };
  members.onclick=e=>{
    const button=e.target.closest('[data-move]');
    if(!button||button.disabled)return;
    const i=+button.parentElement.dataset.i,move=+button.dataset.move;
    const [key]=keys.splice(i,1);
    if(move)keys.splice(i+move,0,key);
    paint();
    members.children[i+move]?.querySelector('[data-move="'+move+'"]')?.focus();
  };
  togglePicker();paint();
  return paint;
}

export function editThemePhrase(detail,row,actions){
  const {hasName,cancelNew,commit}=actions;
  const custom=row.mode==='custom',choices=row.mode==='choices',keys=[...row.keys],creating=!!row.creating;
  const aliases=new Map(Object.entries(row.labels||{}));
  detail.innerHTML=phraseEditorMarkup(row,creating,custom,choices);
  const query=selector=>detail.querySelector(selector);
  const status=query('#phStatus'),accept=query('#pmConfirm');
  const library=query('#phLibrary');
  bindLibrary(library,actions.libraries,row.library,preview);
  const selectedMode=()=>custom||choices?row.mode:query('#phChoices')?.checked?'choices':query('#phRandom').checked?'random':'cycle';
  const expression=initPhraseExpression(detail);
  let plan;
  const validation=createLatestAsync(accept,120);
  function preview(){
    if(row.readOnly)return;
    validation.cancel();accept.disabled=true;plan=null;
    const mode=selectedMode();
    query('#pmRule').textContent=mode==='choices'?'输入编码后，从候选中挑选主题。下方可逐项修改候选名称，主题原名不变。':
      keys.length===1?'选中这条短语，清风就会切换到「'+phraseThemeLabel(keys[0])+'」。':
      !keys.length?'':mode==='random'?'每次排除当前主题。随机短语会写入两份名单，名单较长时可用主题方案。':
      '每次选中这条短语，清风都会按下方顺序切换到下一款。';
    const args={id:row.id,library:library.value,code:query('#phCode').value,name:query('#phName').value,enabled:query('#pmEnabled').checked,
      weight:query('#phWeight').valueAsNumber,position:query('#phPosition').valueAsNumber,keys:[...keys],mode};
    if(mode==='choices')args.labels=Object.fromEntries(keys.filter(k=>aliases.has(k)).map(k=>[k,aliases.get(k)]));
    status.classList.remove('error');status.textContent='';
    if(creating&&(!keys.length||!args.name.trim()||!args.code.trim())){
      expression();
      status.textContent=!args.name.trim()?'请填写短语名称。':!args.code.trim()?'请填写编码。':'请至少选择一款主题。';return;
    }
    validation.schedule(async current=>{
      try{
        const result=await send(creating?'previewNewPhrase':'previewPhraseEdit',args);
        if(!current())return;
        plan={...result,code:args.code.trim(),library:args.library,creating};
        expression(plan.text,keys.length===1&&mode==='random'?'cycle':mode);
        if(hasName(plan.code,args.name,args.library)){
          status.classList.add('error');status.textContent='所选词库中该编码下已有同名短语，请更换名称或编码。';return;
        }
        accept.disabled=result.same;
        status.textContent=result.same?'':phraseSize(plan.text)+' · '+(creating?'将在清风中新增一条用户短语。':args.code.trim()!==row.code||args.library!==row.library?'将先核对新条目的写入结果，再移除原短语。':'只更新这条短语，不改变分组成员。');
      }catch(err){if(current()){expression();status.classList.add('error');status.textContent=err.message;}}
    });
  }

  const paint=bindPhraseMembers(detail,{keys,aliases,custom,creating,selectedMode,preview});
  if(row.readOnly){
    expression(row.text,row.mode);
    for(const el of detail.querySelectorAll('input,select,#pmKeys button,#pmAdd'))el.disabled=true;
    status.textContent='该条目覆盖系统短语，仅供查看。';
  }else{
    for(const el of detail.querySelectorAll('.phraseFields input,#pmEnabled'))el.oninput=preview;
    for(const el of detail.querySelectorAll('[name=phMode]'))el.oninput=paint;
  }
  if(row.readOnly)return;
  query('#pmReset').onclick=()=>{
    if(!creating)return editThemePhrase(detail,row,actions);
    cancelNew();
  };
  accept.onclick=()=>plan&&!plan.same&&commit('savePhraseEdit',{token:plan.token},plan);
  function content(){
    return JSON.stringify([library.value,query('#phName').value,query('#phCode').value,query('#pmEnabled').checked,
      query('#phWeight').value,query('#phPosition').value,selectedMode(),keys,
      selectedMode()==='choices'?keys.map(k=>aliases.get(k)??phraseThemeLabel(k)):null]);
  }
  const original=content();
  editorDraft.activate({label:'主题短语',button:accept,focus:query('#phName'),changed:()=>!plan?.same&&content()!==original});
  function deleting(yes){
    const removal=query('#pmDeleteConfirm'),cancel=removal.querySelector('#pmCancelDelete');
    query('#pmActions').hidden=yes;removal.hidden=!yes;
    status.hidden=yes;
    if(yes){
      overlayStack.confirm(removal,cancel,query('#pmDelete'),[query('.pmForm')]);
      cancel.focus();
    }else overlayStack.close(removal,true);
  }
  query('#pmDelete').onclick=()=>deleting(true);
  query('#pmCancelDelete').onclick=()=>deleting(false);
  query('#pmRemove').onclick=()=>commit('deleteThemePhrase',{id:row.id});
}

export function showPhraseCommitError(detail,err){
  const status=detail.querySelector('#phStatus');
  if(status){
    status.hidden=false;
    overlayStack.hide(detail.querySelector('#pmDeleteConfirm'));
    detail.querySelector('#pmActions').hidden=false;
    status.textContent=err.message;status.classList.add('error');
    detail.querySelector('#pmConfirm').disabled=true;
  }
}
