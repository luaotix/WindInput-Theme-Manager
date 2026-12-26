import { esc, icon } from './dom.js';
import { isCombo, planTitle, retainedSource, sourceLabel } from './plan-catalog.js';
import { drawEditor, drawSummary, periodLabel, roundNote } from './plan-draw.js';
import { coverageMap } from './plan-insights.js';

function createRuleDestination({plan,getTargets,scopes,modes,timed,nested,bindSource}){
  const eligible=p=>!isCombo(p)?Object.hasOwn(scopes,p.scope):
    !nested&&p.depth===2&&!p.restricted&&!(timed()&&p.mode==='conditional')&&
    !p.rules.some(r=>r.target===plan.id)&&(!p.fallback||p.fallback!==plan.id);

  const options=pairs=>pairs.map(([key,text])=>`<option value="${esc(key)}">${esc(text)}</option>`).join('');
  function destination(el,initial,period,backup=false){
    el.insertAdjacentHTML('beforeend',`<label class="periodPick">周期<select class="rulePeriod" aria-label="切换周期">
      <option value="">每次触发</option><option value="day">每日一款</option><option value="week">每周一款</option>
      <option value="month">每月一款</option><option value="custom">自定义</option></select></label>
      <div class="periodCustom" hidden><label>每 <input type="number" min="1" max="3650" class="periodDays" aria-label="周期天数"> 天一款</label>
      <label>起算日<input type="date" class="periodAnchor"></label></div><div class="drawAdvice" hidden></div>`);
    const picker=el.querySelector('select'),more=el.querySelector('.ruleExtra');
    const unit=el.querySelector('.rulePeriod'),days=el.querySelector('.periodDays'),anchor=el.querySelector('.periodAnchor');
    if(backup)el.insertAdjacentHTML('beforeend','<p class="fallbackNote" hidden>备用目标按触发当天归期，午夜不会自动换肤。若要整夜沿用前一天的周期，请添加跨午夜条件。</p>');
    unit.value=period?.unit||'';
    days.value=period?.days??3;
    const today=new Date();
    anchor.value=period?.anchor||[today.getFullYear(),String(today.getMonth()+1).padStart(2,'0'),String(today.getDate()).padStart(2,'0')].join('-');
    unit.oninput=()=>{
      unit.parentElement.hidden=!timed()||backup&&!picker.value||getTargets().some(p=>p.id===picker.value&&isCombo(p));
      if(backup)el.querySelector('.fallbackNote').hidden=unit.parentElement.hidden||!unit.value;
      el.querySelector('.periodCustom').hidden=unit.parentElement.hidden||unit.value!=='custom';
    };
    el.readPeriod=()=>!unit.value||unit.parentElement.hidden?null:{unit:unit.value,slot:period?.slot,
      ...(unit.value==='custom'?{days:Number(days.value),anchor:anchor.value}:{})};
    const retained=initial?.scope&&!Object.hasOwn(scopes,initial.scope);
    function populate(value){
      const targets=getTargets();
      const original=targets.find(p=>p.id===value);
      const available=targets.filter(t=>eligible(t)&&!t.broken);
      const groups=[['引用组合方案',true],['引用普通方案',false]].map(([label,combo])=>{
        const list=available.filter(p=>isCombo(p)===combo);
        return list.length?`<optgroup label="${label}">${options(list.map(p=>[p.id,p.name]))}</optgroup>`:'';
      });
      const missing=value&&!original&&!Object.hasOwn(scopes,value)&&!(retained&&value===initial.scope);
      picker.innerHTML=`<option value="">${backup?'保持当前主题':'选择方案或来源'}</option>`+
        (missing?options([[value,'已删除 · '+(plan.lost?.[value]||'原方案')]]):'')+
        (retained?retainedSource(initial.scope,sourceLabel(scopes,initial.scope)):'')+
        (original&&!available.includes(original)?retainedSource(value,original.name):'')+
        groups.join('')+`<optgroup label="直接选择主题来源">${options(Object.entries(scopes))}</optgroup>`;
      picker.value=value;
      el.classList.toggle('invalid',!!missing||!!original?.broken);
    }
    populate(initial?.scope||initial||'');
    el.syncPick=()=>{populate(picker.value);unit.oninput();};
    function paint(saved){
      unit.oninput();
      const scope=picker.value;
      el.classList.remove('invalid');
      more.replaceChildren();
      if(!Object.hasOwn(scopes,scope)&&!(retained&&scope===initial.scope))return;
      const pick=['group','author','series'].includes(scope);
      more.innerHTML=`${pick?`<select class="directValue" aria-label="${scopes[scope]}"></select>`:''}
        <select class="directMode" aria-label="切换方式">${options(Object.entries(modes))}</select>
        ${scope==='group'?`<label><input class="directRecursive" type="checkbox" ${saved?.recursive?'checked':''}>含子文件夹</label>`:''}
        <div class="directDraw"></div>`;
      if(pick)bindSource(more.querySelector('.directValue'),scope,saved?.value||'',true);
      const mode=more.querySelector('.directMode');
      mode.value=saved?.mode||'round';
      more.readDraw=drawEditor(more.querySelector('.directDraw'),mode,saved?.draw);
    }
    picker.oninput=()=>paint(null);
    paint(initial);el.syncPick();
  }
  return destination;
}

function readRuleTarget(picker){
  const row=picker.closest('.ruleDestination'),mode=row.querySelector('.directMode');
  return !mode?picker.value:{scope:picker.value,mode:mode.value,value:row.querySelector('.directValue')?.value||'',
    recursive:!!row.querySelector('.directRecursive')?.checked,draw:row.querySelector('.ruleExtra').readDraw()};
}

function bindRuleRows(list,fallback,pick,timed,destination){
  const weekdays='一二三四五六日';
  const field=(el,key)=>el.querySelector('.rule'+key);
  function update(row){
    const all=field(row,'Day').checked,start=field(row,'Start'),end=field(row,'End');
    start.hidden=end.hidden=field(row,'Until').hidden=all;
    field(row,'Over').hidden=all||!start.value||!end.value||end.value>=start.value;
    const dates=field(row,'Dates').value;
    field(row,'From').hidden=!dates;
    field(row,'To').hidden=dates!=='range';
    const days=[...row.querySelectorAll('.ruleWeek input:checked')].map(box=>weekdays[+box.value-1]);
    const from=field(row,'From').value,to=field(row,'To').value;
    const week=days.join('');
    field(row,'Calendar').textContent=(days.length===7?'每天':week==='一二三四五'?'周一至周五':week==='六日'?'周末':days.length?'周'+days.join('、'):'请选择星期')+
      (dates?' · '+(from||'选择日期')+(dates==='range'?' 至 '+(to||'结束日期'):''):' · 不限日期');
  }
  function add(rule){
    const previous=list.lastElementChild;
    const start=rule?.start||(previous&&field(previous,'End').value)||'06:00';
    const end=rule?.end||String((Number(start.slice(0,2))+8)%24).padStart(2,'0')+start.slice(2);
    const row=document.createElement('section');
    row.className='planRule';
    row.innerHTML=`<div class="ruleOrder"><strong></strong>
      <div class="ruleSpan"><input type="time" aria-label="开始时间" class="ruleStart" value="${esc(start)}"><span class="ruleUntil">至</span>
        <input type="time" aria-label="结束时间" class="ruleEnd" value="${esc(end)}">
        <label><input type="checkbox" class="ruleDay" ${(rule?.allDay??!previous)?'checked':''}>全天</label></div>
      <button class="icon" title="上移" data-step="-1">${icon('up')}</button>
      <button class="icon" title="下移" data-step="1">${icon('down')}</button>
      <button class="icon" title="移除条件" data-step="0">${icon('trash')}</button></div>
      <div class="ruleDestination"><span>执行</span><select class="ruleTarget" aria-label="方案或主题来源"></select><div class="ruleExtra"></div></div>
      <details><summary><span class="ruleCalendar"></span><span class="ruleOver" hidden> · 跨午夜，按开始日判断</span></summary>
        <div class="ruleWeek">${[...weekdays].map((s,i)=>`<label><input type="checkbox" value="${i+1}"
          ${(rule?.days??'1234567').includes(i+1)?'checked':''}>周${s}</label>`).join('')}</div>
        <div class="ruleDatesRow"><select class="ruleDates" aria-label="日期限制">
          <option value="">不限日期</option><option value="day">指定日期</option><option value="range">日期范围</option></select>
          <input class="ruleFrom" type="date" aria-label="指定或开始日期" value="${esc(rule?.from)}">
          <input class="ruleTo" type="date" aria-label="结束日期（含）" value="${esc(rule?.to)}"></div>
      </details>`;
    field(row,'Dates').value=!rule?.from?'':rule.from===rule.to?'day':'range';
    destination(row.querySelector('.ruleDestination'),rule?.target,rule?.period);
    list.append(row);update(row);
    return row;
  }
  function number(){
    [...list.children].forEach((row,i)=>{
      row.classList.remove('matched');
      row.querySelector('strong').textContent=(timed()?'条件 ':'目标 ')+(i+1);
      row.querySelector('[data-step="0"]').title=timed()?'移除条件':'移除目标';
      row.querySelector('[data-step="-1"]').disabled=!i;
      row.querySelector('[data-step="1"]').disabled=!row.nextElementSibling;
    });
  }
  function read(){
    if(!timed())return {mode:'combine',pick:pick.value,rules:[...list.children].map(row=>({target:readRuleTarget(field(row,'Target'))}))};
    return {fallback:readRuleTarget(fallback),fallbackPeriod:fallback.parentElement.readPeriod(),rules:[...list.children].map(row=>{
      const dates=field(row,'Dates').value,from=dates?field(row,'From').value:'';
      return {target:readRuleTarget(field(row,'Target')),period:row.querySelector('.ruleDestination').readPeriod(),allDay:field(row,'Day').checked,
        start:field(row,'Start').value,end:field(row,'End').value,
        days:[...row.querySelectorAll('.ruleWeek input:checked')].map(box=>box.value).join(''),
        from,to:dates==='range'?field(row,'To').value:from};
    })};
  }
  return {add,read,number,update,field};
}

function showRuleResult(info,dirty,{list,result,route,timed,probe,modes}){
  for(const [i,row] of [...list.children].entries())row.classList.toggle('matched',info.matched===i+1);
  if(info.error){result.textContent=info.error;return;}
  const pathLine=p=>'<div class="planTrail">'+p.names.map((n,i)=>
    '<span><small>第 '+(i+1)+' 层 · '+esc(p.levels[i])+'</small>'+esc(n)+'</span>').join('')+
    (p.chance<1?'<b>'+Number((p.chance*100).toFixed(2))+'%</b>':'')+'</div>';
  if(info.routing){
    if(info.broken){result.textContent=info.broken;return;}
    if(!timed())for(const [i,row] of [...list.children].entries()){
      const t=info.targets[i];
      row.classList.toggle('matched',t.chance===1);
      row.querySelector('strong').textContent='目标 '+(i+1)+' · '+(t.status||t.size+' 款');
    }
    const paths=info.paths||[];
    if(paths.length===1&&!dirty&&!probe.value&&!timed()){
      const p=paths[0];
      route.innerHTML='<strong>下次执行</strong>'+pathLine(p);
      route.hidden=false;
      result.textContent=p.held?'沿用本期主题「'+planTitle(p.held)+'」':'下次从「'+p.names.at(-1)+'」的 '+p.size+' 款主题中选择。';
      return;
    }
    const headline=paths.length===1?(probe.value?'模拟执行':'下次执行'):paths.length?(probe.value?'模拟时可能执行 ':'下次可能执行 ')+paths.length+' 条路径':'没有可切换的目标，保持当前主题';
    result.innerHTML='<strong>'+headline+'</strong>'+paths.slice(0,3).map(pathLine).join('')+
      (paths.length>3?'<details><summary>查看其余 '+(paths.length-3)+' 条路径</summary>'+paths.slice(3).map(pathLine).join('')+'</details>':'');
    return;
  }
  const reason=info.matched?'条件 '+info.matched:(info.targetName||info.targetWarning)?'备用目标':'没有命中条件';
  const target=info.targetWarning||(info.targetName?'「'+info.targetName+'」 · '+modes[info.targetMode]+' · '+(info.keys.length?info.keys.length+' 款':'暂无匹配，保持当前主题'):'保持当前主题');
  const key=info.held||info.cycleNext;
  const selected=key?(info.held?'本期已选':'下次轮换')+'「'+planTitle(key)+'」':'';
  const range=info.periodStart&&info.periodStart+' 至 '+info.periodEnd;
  const summary=[info.targetMode==='round'&&info.keys.length?'本轮已用 '+info.used+' 款':'',roundNote(info),info.startDay&&'按 '+info.startDay+' 归期',info.targetName&&periodLabel(info.targetPeriod),range,drawSummary(info.targetDraw),selected].filter(Boolean).join(' · ');
  const detail=info.targetName&&!info.targetWarning?modes[info.targetMode]+' · '+(info.keys.length?info.keys.length+' 款':'暂无匹配，保持当前主题'):reason+' → '+target;
  result.textContent=(probe.value?'试算':'当前')+' · '+info.checkedAt.replace('T',' ')+' · '+detail+(summary?' · '+summary:'');
  if(info.targetName&&!info.targetWarning)result.insertAdjacentHTML('afterbegin',pathLine({
    names:[info.name,reason+' · '+info.targetName],
    levels:['按时段选择',({cycle:'主题轮换',round:'主题单轮随机',random:'主题随机'})[info.targetMode]]
  }));
}

export function conditionEditor(detail,plan,getTargets,preview,scopes,modes,bindSource){
  const query=selector=>detail.querySelector(selector);
  const host=query('#planConditions');
  const pick=query('#planPick'),timed=()=>pick.value==='time';
  const nested=!!plan.referencedBy?.length;
  const destination=createRuleDestination({plan,getTargets,scopes,modes,timed,nested,bindSource});
  host.innerHTML=`<div class="phraseSequence"><strong class="ruleStep"><b>1</b><span id="pickTitle"></span></strong>
    <button class="secondary" id="ruleAdd">${icon('add')}添加条件</button></div>
    <p id="pickNote" class="phraseHint"></p>
    <div id="planRules"></div>
    <div class="ruleDestination ruleFallback"><label for="planFallback">没有匹配时</label><select id="planFallback"></select><div class="ruleExtra"></div></div>
    <section class="rulePreview">
      <div class="phraseSequence"><strong class="ruleStep"><b>2</b>试算结果</strong>
        <button id="ruleNow" class="secondary">用当前时间</button></div>
      <label>模拟时间<input id="ruleAt" type="datetime-local"></label>
      <details id="coverMap" class="planInsight" hidden></details>
      <div id="ruleResult" role="status"></div>
      <p class="phraseHint">试算仅供预览，不消耗进度。引用的方案沿用各自的进度。</p>
    </section>`;
  const list=query('#planRules'),probe=query('#ruleAt'),fallback=query('#planFallback'),result=query('#ruleResult');
  const coverage=coverageMap(query('#coverMap'),probe,preview);
  destination(fallback.parentElement,plan.fallback,plan.fallbackPeriod,true);
  const {add,read,number,update,field}=bindRuleRows(list,fallback,pick,timed,destination);
  function syncClock(){
    const visible=timed()||[...list.querySelectorAll('.ruleTarget')].some(el=>
      getTargets().some(p=>p.id===el.value&&p.mode==='conditional'));
    probe.parentElement.hidden=query('#ruleNow').hidden=!visible;
    if(!visible)probe.value='';
  }
  function request(){
    syncClock();
    const missing=[...list.querySelectorAll('.ruleDatesRow input[type=date]:not([hidden])')].find(el=>!el.value);
    if(timed()&&missing)throw Error('请填写完整的指定日期或日期范围。');
    if(probe.validity.badInput)throw Error('请填写完整的试算时间。');
    return {previewAt:probe.value};
  }
  function show(info,dirty){
    const route=query('#planRoute');
    route.hidden=true;
    route.replaceChildren();
    coverage(info);
    number();
    showRuleResult(info,dirty,{list,result,route,timed,probe,modes});
  }
  if(plan.rules)plan.rules.forEach(add);else add();
  function sync(){
    host.classList.toggle('mixTargets',!timed());
    const notes={
      time:'按本地时间匹配第一条条件。跨夜时段按开始日判断。',
      cycle:'按列表顺序，每次使用一个目标。轮到空目标时自动跳过。',
      random:'每次等概率选择一个可用目标，可能连续选中同一个目标。',
      round:'每个可用目标选一次，再开始新一轮。组内主题另算进度。'
    };
    if(!timed()&&!plan.id&&list.children.length===1)add();
    query('#pickTitle').textContent=timed()?'设置切换条件':'安排目标';
    query('#ruleAdd').innerHTML=icon('add')+(timed()?'添加条件':'添加目标');
    query('#pickNote').textContent=notes[pick.value]+' '+(nested?'本方案已被引用，下一级只能选主题。':'最多三层，同一路径只判断一次时间。');
    if(plan.id&&timed()!==(plan.mode==='conditional'))query('#pickNote').textContent+=' 保存后将替换原选择方式和对应的时间或轮换设置。';
    syncTargets();
  }
  function syncTargets(){
    for(const el of host.querySelectorAll('.ruleDestination'))el.syncPick();
    number();syncClock();
  }
  sync();
  const original=JSON.stringify(read());
  query('#ruleAdd').onclick=()=>{
    const row=add();number();preview();field(row,'Target').focus();
  };
  list.onclick=e=>{
    const button=e.target.closest('[data-step]');
    if(!button||button.disabled)return;
    const row=button.closest('.planRule'),step=+button.dataset.step;
    if(!step)row.remove();
    else if(step<0)list.insertBefore(row,row.previousElementSibling);
    else list.insertBefore(row.nextElementSibling,row);
    number();preview();
  };
  host.oninput=e=>{
    const row=e.target.closest('.planRule');
    if(row)update(row);
    preview({refreshSnapshot:e.target===probe});
  };
  query('#ruleNow').onclick=()=>{probe.value='';preview({refreshSnapshot:true});};
  return {read,request,show,sync,syncTargets,changed:()=>JSON.stringify(read())!==original};
}
