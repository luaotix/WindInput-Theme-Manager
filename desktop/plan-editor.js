import { esc, icon } from './dom.js';
import { data } from './library-state.js';
import { groupPath } from './group-model.js';
import { isCombo, planThemes, retainedSource, selectionNames, sourceLabel } from './plan-catalog.js';
import { drawEditor, drawProbe } from './plan-draw.js';
import { activityView } from './plan-insights.js';
import { conditionEditor } from './plan-rules.js';

const planOption=(value,name,selected)=>`<option value="${esc(value)}" ${value===selected?'selected':''}>${esc(name)}</option>`;

function planEditorMarkup(p,items,installed,targets,scopes,modes){
  const existing=!!p.id;
  const options=(map,selected)=>Object.entries(map).map(([key,title])=>planOption(key,title,selected)).join('');
  const parents=p.referencedBy||[],isRule=isCombo(p);
  const targetIds=isRule?[...p.rules.map(r=>r.target),p.fallback]:[];
  const related=targets.filter(t=>targetIds.includes(t.id));
  const warning=parents.length?`删除「${p.name}」后，${parents.map(r=>'「'+r.name+'」').join('、')} 将失效并暂停执行。确定删除？`:
    isRule?'删除此组合方案？被引用的方案及进度会保留。':'删除此方案和本轮进度？';
  const tags=[...new Set([...(p.tags||[]),...installed.flatMap(t=>t.tags||[])])].sort((a,b)=>a.localeCompare(b,'zh-CN'));
  return `<div class="pmForm" id="planForm">
      <div class="pmTitle"><h2 class="truncate">${p.broken?'<em>已失效</em>':''}${esc(p.name||'新增方案')}</h2>
        <button id="planRun" class="primary" ${existing?'':'hidden'}>${icon('shuffle')}执行一次</button></div>
      <div id="planRoute" hidden></div>
      <details id="planActivity" class="planInsight" ${existing||!items.length?'':'hidden'}></details>
      ${p.broken?`<p class="planBroken" role="alert">${esc(p.broken)} 当前方案和关联短语已暂停执行。请修复后保存。</p>`:''}
      ${related.length||parents.length?`<div id="planRefs">
        ${[['引用',related],['被引用',parents]].map(([label,refs])=>refs.length?`<strong>${label}</strong>`+
        refs.map(r=>`<button data-ref="${r.id}">${esc(r.name)}${r.indirect?'（间接）':''}${icon('right')}</button>`).join(''):'').join('')}</div>`:''}
      <div class="phraseScope planType" ${existing?'hidden':''}><strong>方案类型</strong><div>
        <label><input type="radio" name="planType" id="planBasic" ${!isRule?'checked':''}>普通方案</label>
        <label><input type="radio" name="planType" id="planConditional" ${isRule?'checked':''}>组合方案</label>
      </div></div>
      <p class="phraseHint" id="planKindHint" ${existing?'hidden':''}>普通方案直接选主题，组合方案先选目标，再选主题。</p>
      <div class="phraseFields planFields">
        <label>方案名称<input id="planName" maxlength="64" placeholder="例如，日常随机" value="${esc(p.name)}"></label>
        <label hidden>选择目标<select id="planPick">${Object.entries(selectionNames).map(([k,v])=>planOption(k,v,p.pick||'time')).join('')}</select></label>
        <label>切换策略<select id="planMode">${options(modes,p.mode)}</select></label>
        <label>主题范围<select id="planScope">${p.scope&&!Object.hasOwn(scopes,p.scope)?retainedSource(p.scope,sourceLabel(scopes,p.scope)):''}${options(scopes,p.scope)}</select></label>
        <label id="planValueLabel"><span></span><select id="planValue"></select></label>
      </div>
      <label class="phRemember" hidden><input type="checkbox" id="planChildren" ${p.recursive?'checked':''}>包含子文件夹</label>
      <details class="planTags"><summary>筛选标签<span></span></summary><div>${tags.map(t=>`<label><input type="checkbox" value="${esc(t)}" ${p.tags?.includes(t)?'checked':''}>${esc(t)}</label>`).join('')||'暂无标签'}</div></details>
      <div id="planDraw"></div><div id="basicAdvice" class="drawAdvice" hidden></div>
      <section id="planConditions" hidden></section>
      <section class="planPreview"><div class="phraseSequence"><strong id="planTotal"></strong>
        <label class="phRemember" hidden><input type="checkbox" id="planReset">保存时重置本轮</label></div>
        <progress id="planProgress" hidden></progress><p id="planHint" class="phraseHint"></p><div id="planKeys"></div></section>
      <section class="planBinding" ${existing?'':'hidden'}>
        <div class="phraseSequence"><strong class="ruleStep">${isRule?'<b>3</b>':''}关联清风短语</strong>
          <button type="button" class="secondary" id="planAddLink">${icon('add')}新增短语</button></div>
        <div id="planLinks"></div>
        <div id="planLinkEditor" hidden></div>
        <p class="phraseHint" id="planLinkNote" role="status"></p>
      </section>
    </div><div class="pmFooter"><div id="planLinkFooter" hidden></div><div id="phStatus" role="status"></div>
    <div id="pmActions"><button id="pmDelete" ${existing?'':'hidden'}>${icon('trash')}删除方案</button><div class="space"></div>
      <button class="secondary" id="planCancel" ${!existing&&!items.length&&!p.fromGroup?'hidden':''}>${existing?'还原':'取消'}</button>
      <button class="primary" id="planSave" disabled>保存方案</button></div>
    <div id="planRemove" hidden><strong>${esc(warning)}</strong><button class="secondary" id="planKeep">取消</button>
      <button id="planDelete" class="danger">确认删除</button></div></div>`;
}

function bindPlanSource(installed,select,field,saved,ask=false){
  const group=field==='group';
  function refresh(selected){
    const pairs=group?data.groups.map(g=>[String(g.id),groupPath(g)]):
      [...new Set([...planThemes(installed)].filter(t=>t.installed!==false)
        .map(t=>t[field]?.trim()).filter(Boolean))].sort((a,b)=>a.localeCompare(b,'zh-CN')).map(s=>[s,s]);
    const absent=selected&&!pairs.some(([key])=>key===selected);
    if(absent){
      const matched=!group&&pairs.some(([key])=>key.toLowerCase()===selected.toLowerCase());
      pairs.unshift([selected,group?'已删除的分组':matched?selected:selected+' · 暂无']);
    }
    if(ask||!pairs.length||selected==='')pairs.unshift(['',pairs.length?'请选择':'暂无可选项']);
    select.innerHTML=pairs.map(([key,text])=>planOption(key,text,selected)).join('');
    select.oninput=()=>{
      select.classList.toggle('invalid',!!(group&&absent&&select.value===selected));
      select.title=select.selectedOptions[0]?.textContent||'';
    };
    select.oninput();
  }
  refresh(saved);
  // Keep filters stable when a live scan adds or removes the last matching theme.
  select.syncOptions=()=>refresh(select.value);
}

export function bindPlanFields(detail,p,getItems,{scopes,modes},preview){
  const existing=!!p.id,parents=p.referencedBy||[];
  const installed=[...planThemes()].filter(t=>t.installed!==false);
  const getTargets=()=>getItems().filter(item=>item.id!==p.id);
  detail.innerHTML=planEditorMarkup(p,getItems(),installed,getTargets(),scopes,modes);
  const query=selector=>detail.querySelector(selector);
  const name=query('#planName'),mode=query('#planMode'),scope=query('#planScope'),value=query('#planValue'),sub=query('#planChildren');
  const save=query('#planSave'),execute=query('#planRun'),reset=query('#planReset'),status=query('#phStatus');
  const refreshActivity=activityView(query('#planActivity'),p.id);

  const bindSource=(...args)=>bindPlanSource(installed,...args);
  function syncPlanOptions(){
    syncTimeChoice();
    rules?.syncTargets();
    for(const field of detail.querySelectorAll('#planValue,.directValue,.drawRows'))field.syncOptions?.();
  }
  function fill(){
    const field=scope.value,group=field==='group',pick=group||field==='author'||field==='series';
    query('#planValueLabel').hidden=!pick;
    query('#planValueLabel span').textContent=group?'选择分组':field==='author'?'选择作者':'选择系列';
    sub.parentElement.hidden=!group;
    if(pick)bindSource(value,field,p.scope===field&&p.value?p.value:null);
    else{value.replaceChildren();value.syncOptions=null;value.classList.remove('invalid');}
  }
  const conditional=query('#planConditional'),conditions=query('#planConditions');
  const probe=drawProbe(detail,preview);
  const readDraw=drawEditor(query('#planDraw'),mode,p.draw),originalDraw=JSON.stringify(readDraw());
  query('#planDraw').oninput=()=>preview();
  const pick=query('#planPick');
  function syncTimeChoice(){
    pick.querySelector('[value=time]').disabled=parents.some(r=>getItems().some(t=>t.id===r.id&&t.mode==='conditional'));
  }
  syncTimeChoice();
  pick.onchange=()=>{rules.sync();setType();};
  let rules;
  function setType(){
    const on=conditional.checked;
    conditions.hidden=!on;
    query('#planDraw').hidden=on;
    mode.parentElement.hidden=scope.parentElement.hidden=query('.planTags').hidden=query('.planPreview').hidden=on;
    pick.parentElement.hidden=!on;
    name.placeholder=on?(pick.value==='time'?'例如，早晚换主题':'例如，浅深交替'):'例如，日常随机';
    if(on){
      sub.parentElement.hidden=query('#planValueLabel').hidden=true;
      if(!rules)rules=conditionEditor(detail,p,getTargets,preview,scopes,modes,bindSource);
      query('#planKindHint').textContent='可直接选择分组等来源，也可以引用已保存的方案。';
      execute.innerHTML=icon('shuffle')+(pick.value==='time'?'按当前时间执行':'执行一次');
    }else{
      sub.parentElement.hidden=scope.value!=='group';
      query('#planValueLabel').hidden=!['group','author','series'].includes(scope.value);
      query('#planKindHint').textContent=p.fromGroup?'已从分组带入名称、范围和切换方式。保存后可另行关联清风短语。':
        '普通方案直接选主题，组合方案先选目标，再选主题。';
    }
    probe.place(on);
    preview();
  }
  function draft(){
    const base={id:p.id,revision:p.revision,name:name.value.trim()};
    return conditional.checked?{...base,mode:'conditional',...rules.read()}:
      {...base,scope:scope.value,mode:mode.value,value:value.value,recursive:scope.value==='group'&&sub.checked,
        tags:[...detail.querySelectorAll('.planTags input:checked')].map(el=>el.value).sort(),reset:reset.checked,draw:readDraw()};
  }
  function changed(){
    const d=draft();
    if(conditional.checked)return !existing||d.name!==p.name||rules.changed();
    return !existing||d.reset||JSON.stringify(d.draw)!==originalDraw||d.tags.join('\n')!==[...p.tags].sort().join('\n')||
      ['name','scope','mode','value','recursive'].some(k=>d[k]!==p[k]);
  }

  fill();
  query('#planBasic').onchange=conditional.onchange=setType;
  scope.onchange=()=>{fill();preview();};
  for(const field of [mode,value,sub,reset,...detail.querySelectorAll('.planTags input')])field.onchange=()=>preview();
  name.oninput=()=>preview();
  return {name,save,execute,reset,status,refreshActivity,syncPlanOptions,draft,changed,
    start:setType,probe,get rules(){return rules;}};
}
