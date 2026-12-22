// A plan stores selection rules. Only the C# backend chooses and applies a theme.
// Shared by ordinary plans, inline destinations and the fallback.
function periodLabel(period){
  return period?.unit==='custom'?'每 '+period.days+' 天一款':
    ({day:'每日一款',week:'每周一款',month:'每月一款'})[period?.unit]||'每次触发';
}

function drawSummary(draw){
  if(!draw)return '';
  const weighted=new Set(draw.weights?.map(row=>row.key).filter(Boolean)).size;
  return [draw.cooldown==='auto'?'智能冷却':draw.cooldown&&'冷却 '+draw.cooldown+' 款',
    ({rare:'冷门优先',stale:'久未使用优先'})[draw.prefer],draw.avoid&&'同系列避让',draw.balance&&'系列均衡',
    draw.favorite&&'收藏 ×'+draw.favorite,draw.fresh&&'新作 ×'+draw.fresh,
    weighted&&'单独加权 '+weighted+' 款'].filter(Boolean).join(' · ');
}

function drawEditor(host,mode,initial){
  host.innerHTML=`<details class="drawBox">
    <summary><strong>随机设置</strong><span></span></summary>
    <div class="drawTabs" role="group" aria-label="随机设置分类">
      <button type="button">主题冷却</button><button type="button">抽取偏好</button><button type="button">主题权重</button>
    </div>
    <div class="drawPage">
      <label>主题冷却<select class="drawCooling"><option value="">关闭</option><option value="auto">智能冷却</option><option value="fixed">自定义</option></select></label>
      <label class="drawFixed">避开最近使用的主题<span><input type="number" min="1" max="999" class="drawCool" aria-label="冷却数量"> 款</span></label>
      <p class="drawCoolNote"></p>
    </div>
    <div class="drawPage">
      <label>抽取偏好<select class="drawPrefer"><option value="">无偏好</option><option value="rare">冷门优先</option><option value="stale">久未使用优先</option></select></label>
      <p class="drawPreferNote"></p>
      <label><input type="checkbox" class="drawAvoid">同系列避让</label>
      <p>尽量避开当前系列。冷却后只剩同系列时，仍可抽取。</p>
      <label><input type="checkbox" class="drawBalance">系列均衡</label>
      <p>先等概率选择系列，再按权重选主题。没有系列的主题各自独立。</p>
    </div>
    <div class="drawPage">
      <label>我的收藏<span>× <input type="number" class="drawFavorite" min="0.1" max="100" step="0.1" aria-label="收藏权重"></span></label>
      <label>新作<span>最近 <input type="number" class="drawDays" min="1" max="365" aria-label="新作天数"> 天内安装</span>
        <span>× <input type="number" class="drawFresh" min="0.1" max="100" step="0.1" aria-label="新作权重"></span></label>
      <p>按用户主题安装目录的创建时间估算，内置主题不算新作。</p>
      <div class="drawCustom"><strong>单独设置</strong><button type="button" class="secondary drawAdd">${icon('add')}添加主题</button></div>
      <div class="drawRows"></div>
      <p>可设 0.1 至 100 倍，1 倍保持原样。只对范围内的主题生效，多项权重相乘。单轮随机只改变抽取顺序。</p>
    </div>
  </details>`;
  const find=sel=>host.querySelector(sel),box=find('.drawBox'),rows=find('.drawRows');
  const tabs=[...host.querySelectorAll('.drawTabs button')],pages=[...host.querySelectorAll('.drawPage')];
  function selectTab(index){
    tabs.forEach((tab,i)=>{tab.setAttribute('aria-pressed',index===i);pages[i].hidden=index!==i;});
  }
  tabs.forEach((tab,i)=>tab.onclick=()=>selectTab(i));
  const prefer=find('.drawPrefer'),cool=find('.drawCool'),avoid=find('.drawAvoid'),balance=find('.drawBalance'),
    favorite=find('.drawFavorite'),fresh=find('.drawFresh'),days=find('.drawDays');
  const d=initial||{};
  const cooling=find('.drawCooling');
  prefer.value=d.prefer||'';
  cooling.value=d.cooldown==='auto'?'auto':d.cooldown?'fixed':'';
  cool.value=cooling.value==='fixed'?d.cooldown:5;
  avoid.checked=!!d.avoid;balance.checked=!!d.balance;favorite.value=d.favorite??1;fresh.value=d.fresh??1;days.value=d.days??7;
  const addWeight=find('.drawAdd');
  let choices;
  function fillWeights(select,key){
    choices??=[...(planCatalog||byId).values()].filter(t=>t.installed!==false)
      .map(t=>[t.id,planTitle(t.id)]).sort((a,b)=>a[1].localeCompare(b[1],'zh-CN'));
    select.replaceChildren(new Option('选择已安装主题',''),...choices.map(([id,name])=>new Option(name,id)));
    if(key&&!choices.some(([id])=>id===key))select.add(new Option('未安装 · '+key,key));
    select.value=key;
  }
  function syncWeights(){
    const selects=[...rows.querySelectorAll('select')];
    const selected=new Set(selects.map(el=>el.value).filter(Boolean));
    for(const select of selects){
      for(const option of select.options){
        option.disabled=option.value!==select.value&&selected.has(option.value);
      }
    }
    addWeight.disabled=selects.some(el=>!el.value)||
      !(choices?choices.some(([key])=>!selected.has(key)):[...(planCatalog||byId).values()].some(t=>t.installed!==false));
  }
  rows.syncOptions=()=>{
    choices=null;
    for(const select of rows.querySelectorAll('select'))fillWeights(select,select.value);
    syncWeights();
  };
  function add(entry){
    const row=document.createElement('div');
    row.innerHTML=`<select aria-label="单独加权的主题"></select>
      <span>× <input aria-label="主题权重" type="number" min="0.1" max="100" step="0.1"></span>
      <button type="button" class="icon" title="移除权重">${icon('trash')}</button>`;
    const select=row.querySelector('select');
    fillWeights(select,entry?.key||'');
    row.querySelector('input').value=entry?.factor??2;
    select.oninput=syncWeights;
    row.querySelector('button').onclick=()=>{row.remove();syncWeights();box.dispatchEvent(new Event('input',{bubbles:true}));};
    rows.append(row);
    if(!entry)select.focus();
  }
  addWeight.onclick=()=>{add();syncWeights();box.dispatchEvent(new Event('input',{bubbles:true}));};
  d.weights?.forEach(add);
  syncWeights();
  const num=field=>field.value===''?null:Number(field.value);
  function read(){
    if(mode.value==='cycle')return null;
    const out={};
    if(avoid.checked)out.avoid=true;
    if(balance.checked)out.balance=true;
    if(prefer.value)out.prefer=prefer.value;
    if(cooling.value)out.cooldown=cooling.value==='auto'?'auto':num(cool)||null;
    if(num(favorite)!==1)out.favorite=num(favorite);
    if(num(fresh)!==1){out.fresh=num(fresh);out.days=num(days);}
    if(rows.children.length)out.weights=[...rows.children].map(row=>({key:row.querySelector('select').value,factor:num(row.querySelector('input'))}));
    return Object.keys(out).length?out:null;
  }
  function update(){
    box.hidden=mode.value==='cycle';
    find('.drawFixed').hidden=cooling.value!=='fixed';
    find('.drawCoolNote').textContent=cooling.value==='auto'?'按范围的 20% 计算，最多 10 款。当前主题另行排除，冷却时尽量留出两款可选。':
      cooling.value?'按 WTM 最近使用记录计算，包含当前主题。若全在冷却中，放回最早使用的一款。':'减少跨轮或在不同方案间连续抽到相同主题的机会。';
    find('summary span').textContent=drawSummary(read())||'冷却、抽取偏好与主题权重';
    find('.drawPreferNote').textContent=({rare:'在 WTM 里使用次数越少，越容易抽到。',stale:'离上次使用越久，越容易抽到。没有使用记录的主题按最高偏好计算。'})[prefer.value]||'不按使用记录加权。';
  }
  selectTab(0);update();
  mode.addEventListener('input',update);
  mode.addEventListener('change',update);
  box.oninput=update;
  return read;
}
// One preview per editor. Conditional previews follow the destination at the selected time.
function roundNote(info){
  if(!info.newRound)return '';
  return (info.used===info.keys.length?'本轮已完成':'本轮仅余当前主题')+'，下次抽取开启新一轮。';
}
function drawProbe(preview){
  const root=document.createElement('section');
  root.id='drawProbe';
  root.hidden=true;
  root.innerHTML=`<button type="button" id="drawToggle" aria-expanded="false" aria-controls="drawBody">随机试算</button>
    <div id="drawBody" hidden>
      <div class="probeBar"><strong role="status"></strong>
        <button class="secondary" data-samples="10">模拟 10 次</button><button class="secondary" data-samples="100">模拟 100 次</button>
      </div>
      <p class="probeNote"></p>
      <div class="probeTools">
        <input type="search" placeholder="搜索主题" aria-label="搜索试算主题">
        <button class="probeSeq" hidden></button>
      </div>
      <div class="probeScroll" tabindex="0">
        <table><thead></thead><tbody></tbody></table>
        <div class="probeOrder" hidden></div>
        <p class="probeEmpty" hidden>没有匹配的主题</p>
      </div>
    </div>`;
  const get=s=>root.querySelector(s),toggle=get('#drawToggle'),body=get('#drawBody'),table=get('table'),
    search=get('input'),seq=get('.probeSeq'),order=get('.probeOrder'),scroll=get('.probeScroll');
  const name=planTitle;
  function filter(){
    const term=search.value.trim().toLowerCase();
    let shown=0;
    for(const row of get('tbody').rows){
      row.hidden=!row.dataset.term.includes(term);
      if(!row.hidden)shown++;
    }
    get('.probeEmpty').hidden=table.hidden||shown>0;
    scroll.scrollTop=0;
  }
  search.oninput=e=>{e.stopPropagation();filter();};
  function view(sequence){
    table.hidden=search.hidden=sequence;
    order.hidden=!sequence;
    seq.textContent=sequence?'查看分布':'查看顺序';
    filter();
  }
  seq.onclick=()=>view(order.hidden);
  function expand(on){
    body.hidden=!on;
    toggle.setAttribute('aria-expanded',String(on));
    $('#planKeys').hidden=on;
  }
  toggle.onclick=()=>{expand(body.hidden);if(!body.hidden)preview('live');};
  for(const btn of root.querySelectorAll('[data-samples]'))btn.onclick=()=>preview(+btn.dataset.samples);
  function place(conditional){
    expand(false);root.hidden=true;search.value='';
    if(conditional)$('#ruleResult').after(root);
    else $('#planKeys').before(root);
    $('#basicAdvice').hidden=conditional;
  }
  function start(count){
    if(body.hidden)return -1;
    body.setAttribute('aria-busy','true');
    return [10,100].includes(count)?count:0;
  }
  function show(info,conditional){
    body.removeAttribute('aria-busy');
    const notices=conditional?$$('#planConditions .drawAdvice'):[$('#basicAdvice')];
    notices.forEach((el,i)=>{
      const {warnings=[],hints=[]}=info.advice?.[i]||{};
      const lines=[...warnings,...hints];
      el.hidden=!lines.length;
      if(!lines.length)return;
      el.classList.toggle('caution',warnings.length>0);
      const first=esc(lines[0]);
      el.innerHTML=lines.length===1?first:`<details><summary>${first}<span>另 ${lines.length-1} 条</span></summary>${lines.slice(1).map(t=>`<div>${esc(t)}</div>`).join('')}</details>`;
    });
    toggle.textContent=info.routing?'组合试算':'随机试算';
    root.hidden=!!info.error||!info.keys?.length||(!info.routing&&!['random','round'].includes(info.targetMode||info.mode));
    if(root.hidden){expand(false);return;}
    if(body.hidden)return;
    const chances=info.chances||[],sequence=info.sequence||[],available=chances.filter(r=>r.chance>0).length;
    const period=info.targetPeriod,unit=({day:'天',week:'周',month:'个月',custom:'期'})[period?.unit]||'次';
    for(const btn of root.querySelectorAll('[data-samples]')){
      btn.textContent='模拟 '+btn.dataset.samples+' '+unit;
      btn.disabled=!available||chances.length<2;
    }
    get('strong').textContent=info.drawError||(!available?'当前没有其他可选主题':info.held?'本周期已选定':
      '下次可抽 '+available+' / '+chances.length+' 款'+(info.autoLimit!=null?' · 冷却上限 '+info.autoLimit+' 款':''));
    get('.probeNote').textContent=(info.newRound?'概率按新一轮计算。':'')+(info.routing?'固定模拟时间，逐次推进各层选择。':conditional?'固定本次命中的范围和规则。':'')+
      (chances.length===1?'只有一款主题，无法连续切换。':period?'从本期开始，按「'+periodLabel(period)+'」推演。':'')+'不切换主题，不改变真实进度。';
    get('.probeTools').hidden=scroll.hidden=!chances.length;
    const hits=new Map();
    for(const k of sequence)hits.set(k,(hits.get(k)||0)+1);
    seq.hidden=!sequence.length;
    get('thead').innerHTML=`<tr><th>主题</th><th>本次状态</th><th>本次概率</th>${sequence.length?`<th>${sequence.length} ${unit}内</th>`:''}</tr>`;
    const percent=v=>v===0?'—':v<0.0001?'&lt;0.01%':(v*100).toFixed(2).replace(/\.?0+$/,'')+'%';
    get('tbody').innerHTML=chances.map(({key,reason,chance})=>{
      const title=name(key);
      return `<tr data-term="${esc((title+' '+key).toLowerCase())}" class="${chance?'eligible':''}">
        <td title="${esc(key)}">${esc(title)}</td><td>${esc(reason)}</td>
        <td>${percent(chance)}</td>${sequence.length?`<td>${hits.get(key)||0} 次</td>`:''}</tr>`;
    }).join('');
    order.innerHTML=sequence.map((k,i)=>`<span><b>${i+1}</b>${info.sequencePaths?esc(info.sequencePaths[i].slice(1).join(' → '))+' → ':''}${esc(name(k))}</span>`).join('');
    view(false);
  }
  return {place,start,show};
}
// 既有来源可以原样保留或换掉。不能让 select 在当前模式下悄悄选中第一个可用项。
function retainedSource(key,label){
  return `<option disabled hidden selected value="${esc(key)}">${esc(label)}（已保留）</option>`;
}
function sourceLabel(scopes,key){
  return scopes[key]??(key==='mine'?'按制作者署名':'原有来源');
}
const selectionNames={time:'按时间选择',cycle:'目标轮换',random:'目标随机',round:'目标单轮随机'};
const isCombo=p=>p.mode==='conditional'||p.mode==='combine';
function conditionEditor(host,plan,targets,preview,scopes,modes,bindSource){
  const pick=$('#planPick'),timed=()=>pick.value==='time';
  const nested=!!plan.referencedBy?.length;
  const eligible=p=>!isCombo(p)?Object.hasOwn(scopes,p.scope):
    !nested&&p.depth===2&&!p.restricted&&!(timed()&&p.mode==='conditional')&&
    !p.rules.some(r=>r.target===plan.id)&&(!p.fallback||p.fallback!==plan.id);

  const weekdays='一二三四五六日';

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
      unit.parentElement.hidden=!timed()||backup&&!picker.value||targets.some(p=>p.id===picker.value&&isCombo(p));
      if(backup)el.querySelector('.fallbackNote').hidden=unit.parentElement.hidden||!unit.value;
      el.querySelector('.periodCustom').hidden=unit.parentElement.hidden||unit.value!=='custom';
    };
    el.readPeriod=()=>!unit.value||unit.parentElement.hidden?null:{unit:unit.value,slot:period?.slot,
      ...(unit.value==='custom'?{days:Number(days.value),anchor:anchor.value}:{})};
    const retained=initial?.scope&&!Object.hasOwn(scopes,initial.scope);
    function populate(value){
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
  function readTarget(picker){
    const row=picker.closest('.ruleDestination'),mode=row.querySelector('.directMode');
    return !mode?picker.value:{scope:picker.value,mode:mode.value,value:row.querySelector('.directValue')?.value||'',
      recursive:!!row.querySelector('.directRecursive')?.checked,draw:row.querySelector('.ruleExtra').readDraw()};
  }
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
  const list=$('#planRules'),probe=$('#ruleAt'),fallback=$('#planFallback'),result=$('#ruleResult');
  const coverage=coverageMap($('#coverMap'),probe,preview);
  destination(fallback.parentElement,plan.fallback,plan.fallbackPeriod,true);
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
    if(!timed())return {mode:'combine',pick:pick.value,rules:[...list.children].map(row=>({target:readTarget(field(row,'Target'))}))};
    return {fallback:readTarget(fallback),fallbackPeriod:fallback.parentElement.readPeriod(),rules:[...list.children].map(row=>{
      const dates=field(row,'Dates').value,from=dates?field(row,'From').value:'';
      return {target:readTarget(field(row,'Target')),period:row.querySelector('.ruleDestination').readPeriod(),allDay:field(row,'Day').checked,
        start:field(row,'Start').value,end:field(row,'End').value,
        days:[...row.querySelectorAll('.ruleWeek input:checked')].map(box=>box.value).join(''),
        from,to:dates==='range'?field(row,'To').value:from};
    })};
  }
  function syncClock(){
    const visible=timed()||[...list.querySelectorAll('.ruleTarget')].some(el=>
      targets.some(p=>p.id===el.value&&p.mode==='conditional'));
    probe.parentElement.hidden=$('#ruleNow').hidden=!visible;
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
    const route=$('#planRoute');
    route.hidden=true;
    route.replaceChildren();
    coverage(info);
    number();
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
    $('#pickTitle').textContent=timed()?'设置切换条件':'安排目标';
    $('#ruleAdd').innerHTML=icon('add')+(timed()?'添加条件':'添加目标');
    $('#pickNote').textContent=notes[pick.value]+' '+(nested?'本方案已被引用，下一级只能选主题。':'最多三层，同一路径只判断一次时间。');
    if(plan.id&&timed()!==(plan.mode==='conditional'))$('#pickNote').textContent+=' 保存后将替换原选择方式和对应的时间或轮换设置。';
    for(const el of host.querySelectorAll('.ruleDestination'))el.syncPick();
    number();syncClock();
  }
  sync();
  const original=JSON.stringify(read());
  $('#ruleAdd').onclick=()=>{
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
    preview(e.target===probe?'live':0);
  };
  $('#ruleNow').onclick=()=>{probe.value='';preview('live');};
  return {read,request,show,sync,changed:()=>JSON.stringify(read())!==original};
}
function openThemePlans(fromGroup=null){
  if(!enterPhrasePage('themePlans'))return;
  const scopes=data.settings.themeSources;
  const modes={round:'单轮随机',random:'普通随机',cycle:'顺序轮换'};
  const notes={round:'WTM 会记住本轮用过的主题，下次从还没用过的主题中随机选一款。',random:'每次都从当前主题以外的主题中抽取，之前用过的也可能再次抽中。',cycle:'按下方顺序依次切换，最后一款用完后从头开始。'};
  phrasePage.innerHTML=`
    ${phraseHeading({
      plan:true,
      lead:'按规则选主题，或组合多套方案',
      example:'例如，让浅色和深色分组轮流出场，每组内单轮随机。关联短语后，关闭 WTM 也能切换。'
    })}
    <section id="planPaths" hidden aria-label="关联短语路径"></section>
    <div class="pmLayout"><section class="pmIndex" aria-label="方案列表">
      <div class="phTools"><label>${icon('search')}<input type="search" id="pmSearch" placeholder="搜索方案" aria-label="搜索方案"></label></div>
      <div id="pmRows"></div>
      <div id="pmSplit" role="separator" tabindex="0" aria-orientation="vertical" aria-label="方案列表宽度" aria-controls="pmRows pmDetail" title="拖动调整列表宽度，双击恢复自动宽度"></div>
    </section><section id="pmDetail" aria-label="主题方案详情"></section></div>`;
  bindPhraseWidth();
  const rows=$('#pmRows'),detail=$('#pmDetail'),search=$('#pmSearch'),create=$('#planNew');
  let items=[],links=[],linkError='',active=null,refreshLinks;
  let snapshotError='',snapshotRequest=0;
  planCatalog=null;
  const paths=$('#planPaths'),layout=$('.pmLayout');
  const pathLabels={missing:'未找到原程序',exists:'原文件仍在',unknown:'无法确认原路径'};
  const opt=(value,name,selected)=>`<option value="${esc(value)}" ${value===selected?'selected':''}>${esc(name)}</option>`;
  const options=(map,selected)=>Object.entries(map).map(([key,title])=>opt(key,title,selected)).join('');
  function render(){
    const term=search.value.trim().toLowerCase();
    const matches=items.filter(p=>p.name.toLowerCase().includes(term));
    $('#pmTotal').textContent=items.length+' 个';
    function section(conditional){
      const group=matches.filter(p=>isCombo(p)===conditional);
      if(!group.length)return '';
      return `<section class="planGroup ${conditional?'conditionalList':''}">
        <h2>${icon(conditional?'time':'shuffle')}${conditional?'组合方案':'普通方案'}<span>${group.length}</span></h2>
        ${group.map(p=>`<button class="pmRow ${p.broken?'isBroken':''}" aria-pressed="${p.id===active?.id}" data-id="${p.id}">
          <strong class="truncate" title="${esc(p.name)}">${p.broken?'<em>已失效</em>':''}${esc(p.name)}</strong>
          ${conditional?`<small>${p.rules.length} ${p.mode==='conditional'?'条条件':'个目标'}</small><small>${p.broken?'暂停执行，请修复':p.targetWarning?'需检查':selectionNames[p.pick||'time']+' · '+p.depth+' 层'}</small>`:
            `<small>${p.keys.length} 款</small><small>${esc(sourceLabel(scopes,p.scope))}<span class="planMode">${modes[p.mode]}</span></small>
            <small>${p.error?'需检查':p.referencedBy?.length?'被引用 '+p.referencedBy.length:''}</small>`}</button>`).join('')}
      </section>`;
    }
    rows.innerHTML=section(true)+section(false)||
      '<p class="phraseHint">'+(items.length?'没有匹配的方案。':'还没有保存的方案。')+'</p>';
  }
  async function perform(task,options){
    if(busy)return false;
    let completed=false;
    await run(async()=>{
      phrasePage.inert=true;
      try{await task();completed=true;}
      catch(e){
        if(!rows.isConnected)return;
        const status=detail.querySelector('#planLinkStatus')||detail.querySelector('#phStatus')||detail;
        status.textContent=e.message;status.classList.add('error');
      }finally{phrasePage.inert=false;}
    },options);
    return completed;
  }
  async function syncPlans(){
    const i=++snapshotRequest;
    try{
      const snapshot=await send('planSnapshot');
      if(i!==snapshotRequest||!rows.isConnected)return;
      planCatalog=new Map(snapshot.items.map(t=>[t.id,t]));
      items=snapshot.plans;snapshotError='';
    }catch(e){
      if(i!==snapshotRequest||!rows.isConnected)return;
      const fallback=await send('themePlans');
      if(i!==snapshotRequest||!rows.isConnected)return;
      snapshotError='试算未更新 · '+e.message;
      items=fallback;
    }
    return i;
  }
  async function load(id,seed=null){
    const request=await syncPlans();
    if(!request)return;
    await readLinks();
    if(request!==snapshotRequest||!rows.isConnected)return;
    if(seed){
      const base=(seed.name.trim()||'分组方案').slice(0,64).replace(/[\uD800-\uDBFF]$/,'');
      let name=base;
      for(let i=2;items.some(item=>item.name.toLowerCase()===name.toLowerCase());i++){
        const suffix=' · '+i;
        name=base.slice(0,64-suffix.length).replace(/[\uD800-\uDBFF]$/,'')+suffix;
      }
      edit({...seed,name,id:'',scope:'group',tags:[],keys:[],fromGroup:true});
      $('#planName').focus();
    }else edit(items.find(p=>p.id===id)||items.find(isCombo)||items[0]);
  }
  async function readLinks(result=null){
    links=[];linkError='';
    let program='';
    try{({items:links,program}=await readThemePage('planLinks'));}catch(e){linkError='清风短语暂不可用。'+e.message;}
    if(rows.isConnected)showPaths(program,result);
  }
  function showPaths(program,result){
    const candidates=links.filter(l=>l.pathState);
    const groups=new Map();
    for(const link of candidates){
      const key=link.program.toLowerCase();
      if(!groups.has(key))groups.set(key,[]);
      groups.get(key).push(link);
    }
    const sets=[...groups.values()].sort((a,b)=>Number(b[0].pathState==='missing')-Number(a[0].pathState==='missing'));
    const counts=Object.keys(pathLabels).map(s=>[s,candidates.filter(l=>l.pathState===s).length])
      .filter(([,n])=>n).map(([s,n])=>pathLabels[s]+' '+n+' 条').join('，');
    layout.hidden=false;create.hidden=!!active&&!active.id;
    paths.hidden=!candidates.length&&!result;
    paths.replaceChildren();
    if(paths.hidden)return;
    paths.innerHTML=`<div id="pathResult" role="status" hidden></div>
      ${!sets.length?'':`<div class="pathBar"><strong>关联短语 · ${counts}</strong>
        <button id="pathDetails" aria-expanded="false" aria-controls="pathGroups">查看详情</button>
        <button class="primary" id="pathApply"></button></div>
      <div id="pathGroups" hidden>
        <div class="pathTarget"><strong>更新为当前程序</strong><div>${esc(program)}</div></div>
        <p>按原路径选择要更新的短语。只替换程序路径，保留名称、编码、方案和本轮进度。</p>
        ${sets.map(([first,...rest],i)=>`<label class="pathGroup">
          <input type="checkbox" value="${i}" ${first.pathState==='missing'?'checked':''}>
          <span><strong>${pathLabels[first.pathState]} · ${rest.length+1} 条</strong>
            <span>${esc(first.program)}</span>
            <span class="pathCodes">${[first,...rest].map(l=>`<span><b>${esc(l.code)}</b>　${esc(l.name)}${l.enabled?'':' · 已停用'}</span>`).join('')}</span>
          </span></label>`).join('')}
      </div>`}`;
    const message=$('#pathResult');
    if(result){
      message.hidden=false;
      const issues=[...result.errors,linkError].filter(Boolean);
      message.classList.toggle('error',!!issues.length);
      const summary=result.backupDir?'已更新 '+result.updated+' 条'+(result.errors.length?'，未确认 '+result.errors.length+' 条':'')+'。备份位置　'+result.backupDir:'';
      message.textContent=[summary,...issues].filter(Boolean).join('\n');
    }
    if(!sets.length)return;
    const toggle=$('#pathDetails'),panel=$('#pathGroups'),apply=$('#pathApply');
    const selection=()=>$$('#pathGroups input:checked').flatMap(el=>sets[+el.value]);
    function update(){
      const selected=selection();
      apply.disabled=!selected.length;
      apply.hidden=panel.hidden&&!selected.length;
      apply.textContent=selected.length?'备份并'+(selected.every(l=>l.pathState==='missing')?'修复':'更新')+' '+selected.length+' 条':'请选择路径';
      apply.title='更新为 '+program;
      toggle.textContent=panel.hidden?(selected.length?'查看详情':'选择路径'):'返回方案';
    }
    toggle.onclick=()=>{
      panel.hidden=!panel.hidden;
      layout.hidden=!panel.hidden;
      create.hidden=layout.hidden||!active?.id;
      toggle.setAttribute('aria-expanded',String(!panel.hidden));
      if(panel.hidden)for(const input of panel.querySelectorAll('input'))input.checked=input.defaultChecked;
      update();
    };
    panel.onchange=update;update();
    apply.onclick=()=>perform(async()=>{
      const ids=selection().map(l=>l.id);
      if(!ids.length)return;
      apply.textContent='正在核对并备份……';
      let outcome;
      try{outcome=await send('repairPlanPaths',{ids});}
      catch(e){outcome={errors:[e.message]};}
      await readLinks(outcome);
      refreshLinks();
    });
  }
  function edit(plan){
    paths.inert=false;
    create.hidden=false;
    active=plan||{id:'',name:'',scope:'all',value:'',tags:[],mode:'round',keys:[]};
    render();
    create.disabled=!active.id;
    const p=active,existing=!!p.id;
    const installed=[...(planCatalog||byId).values()].filter(t=>t.installed!==false);
    const targets=items.filter(item=>item.id!==p.id);
    const parents=p.referencedBy||[],isRule=isCombo(p);
    const targetIds=isRule?[...p.rules.map(r=>r.target),p.fallback]:[];
    const related=targets.filter(t=>targetIds.includes(t.id));
    const warning=parents.length?`删除「${p.name}」后，${parents.map(r=>'「'+r.name+'」').join('、')} 将失效并暂停执行。确定删除？`:
      isRule?'删除此组合方案？被引用的方案及进度会保留。':'删除此方案和本轮进度？';
    const tags=[...new Set([...(p.tags||[]),...installed.flatMap(t=>t.tags||[])])].sort((a,b)=>a.localeCompare(b,'zh-CN'));
    detail.innerHTML=`<div class="pmForm" id="planForm">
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
        <label hidden>选择目标<select id="planPick">${Object.entries(selectionNames).map(([k,v])=>opt(k,v,p.pick||'time')).join('')}</select></label>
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
    const name=$('#planName'),mode=$('#planMode'),scope=$('#planScope'),value=$('#planValue'),sub=$('#planChildren');
    const save=$('#planSave'),execute=$('#planRun'),reset=$('#planReset'),status=$('#phStatus');
    const refreshActivity=activityView($('#planActivity'),p.id);
    const editor=$('#planLinkEditor'),linkFooter=$('#planLinkFooter'),linkList=$('#planLinks'),addLink=$('#planAddLink'),linkNote=$('#planLinkNote');
    for(const button of $$('#planRefs button'))button.onclick=()=>{
      search.value='';edit(items.find(item=>item.id===button.dataset.ref));
      rows.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
    };
    function syncPlanOptions(){
      for(const field of detail.querySelectorAll('#planValue,.directValue,.drawRows'))field.syncOptions?.();
    }
    function bindSource(select,field,saved,ask=false){
      const group=field==='group';
      function refresh(selected){
        const pairs=group?data.groups.map(g=>[String(g.id),groupPath(g)]):
          [...new Set([...(planCatalog?.values()||installed)].filter(t=>t.installed!==false)
            .map(t=>t[field]?.trim()).filter(Boolean))].sort((a,b)=>a.localeCompare(b,'zh-CN')).map(s=>[s,s]);
        const absent=selected&&!pairs.some(([key])=>key===selected);
        if(absent){
          const matched=!group&&pairs.some(([key])=>key.toLowerCase()===selected.toLowerCase());
          pairs.unshift([selected,group?'已删除的分组':matched?selected:selected+' · 暂无']);
        }
        if(ask||!pairs.length||selected==='')pairs.unshift(['',pairs.length?'请选择':'暂无可选项']);
        select.innerHTML=pairs.map(([key,text])=>opt(key,text,selected)).join('');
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
    function fill(){
      const field=scope.value,group=field==='group',pick=group||field==='author'||field==='series';
      $('#planValueLabel').hidden=!pick;
      $('#planValueLabel span').textContent=group?'选择分组':field==='author'?'选择作者':'选择系列';
      sub.parentElement.hidden=!group;
      if(pick)bindSource(value,field,p.scope===field&&p.value?p.value:null);
      else{value.replaceChildren();value.syncOptions=null;value.classList.remove('invalid');}
    }
    const conditional=$('#planConditional'),conditions=$('#planConditions');
    const probe=drawProbe(preview);
    const readDraw=drawEditor($('#planDraw'),mode,p.draw),originalDraw=JSON.stringify(readDraw());
    $('#planDraw').oninput=preview;
    const pick=$('#planPick');
    const timeBlocked=parents.some(r=>items.some(t=>t.id===r.id&&t.mode==='conditional'));
    if(timeBlocked)pick.querySelector('[value=time]').disabled=true;
    pick.onchange=()=>{rules.sync();setType();};
    let rules;
    function setType(){
      const on=conditional.checked;
      conditions.hidden=!on;
      $('#planDraw').hidden=on;
      mode.parentElement.hidden=scope.parentElement.hidden=$('.planTags').hidden=$('.planPreview').hidden=on;
      pick.parentElement.hidden=!on;
      name.placeholder=on?(pick.value==='time'?'例如，早晚换主题':'例如，浅深交替'):'例如，日常随机';
      if(on){
        sub.parentElement.hidden=$('#planValueLabel').hidden=true;
        if(!rules)rules=conditionEditor(conditions,p,targets,preview,scopes,modes,bindSource);
        $('#planKindHint').textContent='可直接选择分组等来源，也可以引用已保存的方案。';
        execute.innerHTML=icon('shuffle')+(pick.value==='time'?'按当前时间执行':'执行一次');
      }else{
        sub.parentElement.hidden=scope.value!=='group';
        $('#planValueLabel').hidden=!['group','author','series'].includes(scope.value);
        $('#planKindHint').textContent=p.fromGroup?'已从分组带入名称、范围和切换方式。保存后可另行关联清风短语。':
          '普通方案直接选主题，组合方案先选目标，再选主题。';
      }
      probe.place(on);
      preview();
    }
    function draft(){
      const base={id:p.id,revision:p.revision,name:name.value.trim()};
      return conditional.checked?{...base,mode:'conditional',...rules.read()}:
        {...base,scope:scope.value,mode:mode.value,value:value.value,recursive:scope.value==='group'&&sub.checked,
          tags:$$('.planTags input:checked').map(el=>el.value).sort(),reset:reset.checked,draw:readDraw()};
    }
    function showLinks(message=''){
      const list=links.filter(l=>l.planId===p.id);
      linkList.innerHTML=list.map((l,i)=>`<div class="planLinkRow" data-index="${i}">
        <b class="truncate" title="${esc(l.code)}">${esc(l.code)}</b>
        <div class="planLinkTitle">${esc(l.name)}${l.enabled?'':' · 已停用'}${l.outdated?' · '+(pathLabels[l.pathState]||'指向其他路径'):''}</div>
        ${l.readOnly?'<small>只读</small>':'<button data-edit>编辑</button><button data-delete>删除</button>'}
      </div>`).join('');
      linkList.onclick=e=>{
        const btn=e.target.closest('button');
        if(btn)manageLink(list[+btn.parentElement.dataset.index],btn.hasAttribute('data-delete'));
      };
      linkNote.textContent=linkError||message||(p.broken?'方案失效期间，已有短语不会执行切换。修复并保存后继续使用原短语。':list.length?'在清风中选中关联短语时，WTM 会临时启动，按方案切换主题后自动退出。':'添加短语后，输入编码就能在清风中调用这个方案，无需一直开着 WTM。');
      addLink.disabled=!!linkError||!!p.broken;
    }
    let planDraft;
    function linkMode(on){
      paths.inert=on;
      editor.hidden=linkFooter.hidden=!on;
      addLink.hidden=linkList.hidden=linkNote.hidden=status.hidden=$('#pmActions').hidden=on;
      for(const el of $$('#planForm .planFields,#planForm>.phRemember,.planTags,.planPreview,#planConditions,#planDraw,#planRun,#planRefs'))el.inert=on;
    }
    function manageLink(row,remove=false){
      const editing=!!row;
      linkMode(true);
      editor.innerHTML=remove?`<strong>删除清风短语「${esc(row.name)}」（${esc(row.code)}）？</strong>`:
        `<div class="phraseFields">
          <label>短语名称<input id="planLinkName" maxlength="64" value="${esc(row?.name??p.name)}"></label>
          <label>编码<input id="planCode" placeholder="如 wtmss" maxlength="64" spellcheck="false" value="${esc(row?.code)}"></label>
          ${editing?`<label>权重<input type="number" id="planWeight" value="${row.weight}"></label>
          <label>顺序<input type="number" id="planPosition" value="${row.position}"></label>`:''}
        </div><p class="phraseHint">短语名称显示在清风候选窗里，可以和方案名称不同。</p>
        ${editing?`<label class="phRemember"><input type="checkbox" id="planEnabled" ${row.enabled?'checked':''}>在清风中启用</label>`+phraseExpressionHtml(true):''}`;
      linkFooter.innerHTML=`<p id="planLinkStatus" class="phraseHint" role="status"></p>
        <div class="actions"><button class="secondary" id="planLinkCancel">取消</button>
          <button id="planLink" class="${remove?'danger':'primary'}">${remove?'备份并删除':editing?'备份并保存':'确认新增'}</button></div>`;
      const cancel=$('#planLinkCancel'),confirm=$('#planLink'),feedback=$('#planLinkStatus');
      const title=$('#planLinkName'),code=$('#planCode'),expression=editing&&!remove?initPhraseExpression(editor):null;
      let generation=0,token=null,same=false;
      function close(message){
        phraseDraft=planDraft;
        linkMode(false);editor.replaceChildren();linkFooter.replaceChildren();showLinks(message);
        addLink.focus({preventScroll:true});
      }
      cancel.onclick=()=>close();
      async function validate(){
        const request=++generation;
        token=null;same=false;confirm.disabled=true;feedback.classList.remove('error');
        if(remove){
          feedback.textContent='只删除这条短语，方案、其他关联和本轮进度均保留。';
          confirm.disabled=false;return;
        }
        const name=title.value,trigger=code.value.trim();
        if(!name.trim()||!trigger){
          feedback.textContent=!name.trim()?'请填写短语名称。':'请输入触发编码。';
          if(expression)expression();
          return;
        }
        if(!editing){
          const valid=/^[a-zA-Z]{1,64}$/.test(trigger);
          feedback.textContent=valid?'将在清风中新增「'+name+'」，关联方案「'+p.name+'」。':'编码请填写 1 至 64 个英文字母。';
          confirm.disabled=!valid;
          return;
        }
        try{
          const result=await send('previewPhraseEdit',{id:row.id,mode:'plan',keys:[],name,code:trigger,
            enabled:$('#planEnabled').checked,weight:$('#planWeight').valueAsNumber,position:$('#planPosition').valueAsNumber});
          if(!confirm.isConnected||generation!==request)return;
          expression(result.text,'plan');
          token=result.token;confirm.disabled=same=result.same;
          feedback.textContent=phraseSize(result.text)+' · '+(trigger!==row.code?'先写入并核对新编码，再移除旧短语。':'修改短语不会改变方案名称或本轮进度。');
        }catch(e){
          if(!confirm.isConnected||generation!==request)return;
          expression();feedback.classList.add('error');feedback.textContent=e.message;
        }
      }
      if(!remove)for(const input of editor.querySelectorAll('input'))input.oninput=validate;
      confirm.onclick=()=>perform(async()=>{
        if(remove)await send('deleteThemePhrase',{id:row.id});
        else if(editing)await send('savePhraseEdit',{token});
        else await send('linkPlan',{id:p.id,revision:p.revision,name:title.value,code:code.value.trim()});
        await readLinks();
        close(remove?'已备份并删除短语，方案已保留。':editing?'已备份并更新短语。':'已新增关联短语。');
      });
      if(!remove){
        const content=()=>JSON.stringify([...editor.querySelectorAll('input')].map(el=>el.type==='checkbox'?el.checked:el.value));
        const original=content();
        phraseDraft={label:'关联短语',button:confirm,focus:code,changed:()=>!same&&content()!==original};
      }
      validate();
      (remove?cancel:editing?title:code).focus({preventScroll:true});
      editor.closest('.planBinding').scrollIntoView({block:'nearest'});
    }
    addLink.onclick=()=>manageLink(null);
    function changed(){
      const d=draft();
      if(conditional.checked)return !existing||d.name!==p.name||rules.changed();
      return !existing||d.reset||JSON.stringify(d.draw)!==originalDraw||d.tags.join('\n')!==[...p.tags].sort().join('\n')||
        ['name','scope','mode','value','recursive'].some(k=>d[k]!==p[k]);
    }
    let rev=0,delay;
    function preview(count=0){
      const i=++rev;
      clearTimeout(delay);
      const d=draft(),dirty=changed(),round=d.mode==='round';
      const drawCount=probe.start(count);
      save.disabled=true;execute.disabled=true;
      status.classList.remove('error');
      status.textContent=!existing?'保存后可以直接执行，也可以关联清风短语。':dirty?'保存后可执行或关联短语。':'';
      if(!conditional.checked)$('.planTags summary span').textContent=d.tags.length?' · '+d.tags.join(' + '):' · 不限';
      reset.parentElement.hidden=!existing||!round||p.mode!=='round';
      addLink.disabled=!!linkError||dirty||!!p.broken;
      if($('#planRefs'))$('#planRefs').hidden=dirty;
      for(const btn of $$('#planRefs button'))btn.disabled=dirty;
      linkList.inert=dirty;
      function show(result){
        if(i!==rev||!save.isConnected)return;
        probe.show(result,isCombo(d));
        if(isCombo(d)){
          rules.show(result,dirty);
          const problem=result.error||result.broken;
          save.disabled=!dirty||!d.name||!!problem;
          execute.disabled=dirty||!!problem||!!p.broken;
          if(problem&&(dirty||problem!==p.broken)){status.textContent=problem;status.classList.add('error');}
          else if(p.broken&&dirty&&!problem)status.textContent='引用已修复，保存后即可恢复执行。';
          return;
        }
        const keys=result.keys,used=result.used||0;
        const progress=$('#planProgress');
        progress.hidden=!round||!keys.length;progress.max=keys.length||1;progress.value=used;
        $('#planTotal').textContent='匹配 '+keys.length+' 款'+(round&&existing&&!dirty?' · 本轮已用 '+used+' 款':'');
        $('#planHint').textContent=result.error||(!keys.length?'暂无匹配，触发时保持当前主题。范围内有已安装主题后会自动纳入。':
          roundNote(result)||(d.scope==='group'&&d.mode==='cycle'?'按分组成员顺序依次切换，最后一款用完后从头开始。':notes[d.mode]));
        $('#planKeys').innerHTML=keys.map(k=>`<span title="${esc(k)}">${esc(planTitle(k))}</span>`).join('');
        save.disabled=!dirty||!d.name||!!result.error;
        execute.disabled=dirty||!keys.length||!!result.error;
      }
      delay=setTimeout(async()=>{
        if(!save.isConnected)return;
        try{
          if(count==='live'||drawCount>0||snapshotError){
            if(!await syncPlans()||i!==rev||!save.isConnected)return;
            syncPlanOptions();
            render();
          }
          if(snapshotError)throw Error(snapshotError);
          if(existing){
            const fresh=items.find(r=>r.id===p.id);
            if(!fresh||fresh.revision!==p.revision){
              addLink.disabled=true;
              linkList.inert=true;
              throw Error('已保存的方案发生变化。草稿仍在，点「还原」载入最新方案。');
            }
            if(fresh.broken!==p.broken){
              p.broken=fresh.broken;
              const title=detail.querySelector('.pmTitle h2');
              title.innerHTML=(p.broken?'<em>已失效</em>':'')+esc(p.name);
              detail.querySelector('.planBroken')?.remove();
              if(p.broken)$('#planActivity').insertAdjacentHTML('afterend',`<p class="planBroken" role="alert">${esc(p.broken)} 当前方案和关联短语已暂停执行。请修复后保存。</p>`);
              addLink.disabled=!!linkError||dirty||!!p.broken;
            }
          }
          show(await send('previewPlan',{...d,name:d.name||'预览',drawCount,useSnapshot:true,...(isCombo(d)?rules.request():{})}));
        }
        catch(e){show({error:e.message,keys:[]});}
      },100);
    }
    fill();
    $('#planBasic').onchange=conditional.onchange=setType;
    scope.onchange=()=>{fill();preview();};
    for(const field of [mode,value,sub,reset,...$$('.planTags input')])field.onchange=preview;
    refreshLinks=()=>{showLinks();addLink.disabled=!!linkError||changed()||!!p.broken;};
    name.oninput=preview;showLinks();
    save.onclick=()=>perform(async()=>{
      const saved=await send('savePlan',draft());search.value='';
      await load(saved.id);toast('已保存主题方案');
    });
    execute.onclick=()=>perform(async()=>{
      let key;
      try{key=await send('executePlan',{id:p.id});}
      catch(e){await refreshActivity();throw e;}
      if(key?.skipped){
        await refreshActivity();
        preview('live');
        toast(key.skipped);return;
      }
      await scan();
      // Refresh the saved progress without replacing the editor and its simulated time.
      const request=++snapshotRequest,updated=await send('themePlans');
      if(request!==snapshotRequest||!rows.isConnected||!save.isConnected)return;
      items=updated;
      planCatalog=new Map(data.items.map(t=>[t.id,t]));
      syncPlanOptions();
      snapshotError=data.error||'';
      render();
      await refreshActivity();
      preview();
      toast('当前主题 · '+planTitle(key));
    });
    $('#planCancel').onclick=()=>edit(items.find(item=>item.id===p.id)||items[0]);
    detail.syncPlan=async(manual=false)=>{
      await refreshActivity();
      if(!save.isConnected||!editor.hidden||!$('#planRemove').hidden)return;
      if(manual){
        await readLinks();
        refreshLinks();
      }
      preview('live');
    };
    function remove(on){paths.inert=on;$('#pmActions').hidden=on;$('#planRemove').hidden=!on;$('#planForm').inert=on;}
    $('#pmDelete').onclick=()=>remove(true);
    $('#planKeep').onclick=()=>remove(false);
    $('#planDelete').onclick=()=>perform(async()=>{
      remove(false);
      await send('deletePlan',{id:p.id,revision:p.revision,confirmed:parents.map(r=>r.id+':'+r.revision)});
      await load(parents[0]?.id);
    });
    setType();
    const original=JSON.stringify(draft());
    planDraft=phraseDraft={label:'主题方案',button:save,focus:name,
      changed:()=>!!p.fromGroup||JSON.stringify(draft())!==original};
  }
  search.oninput=render;
  rows.onclick=e=>{
    const id=e.target.closest('.pmRow')?.dataset.id;
    if(id&&id!==active?.id)changePhrase(()=>{
      const next=items.find(p=>p.id===id);
      if(next)edit(next);
      else toast('此方案已被删除，请重新选择。',true);
    });
  };
  create.onclick=()=>changePhrase(()=>{edit();$('#planName').focus();},'新增前');
  $('#pmRefresh').onclick=()=>perform(()=>detail.syncPlan(true),{readOnly:true});
  perform(()=>load(null,fromGroup),{readOnly:true});
}
