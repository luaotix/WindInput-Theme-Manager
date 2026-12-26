import { esc, icon } from './dom.js';
import { planThemes, planTitle } from './plan-catalog.js';

// Shared by ordinary plans, inline destinations and the fallback.
export function periodLabel(period){
  return period?.unit==='custom'?'每 '+period.days+' 天一款':
    ({day:'每日一款',week:'每周一款',month:'每月一款'})[period?.unit]||'每次触发';
}

export function drawSummary(draw){
  if(!draw)return '';
  const weighted=new Set(draw.weights?.map(row=>row.key).filter(Boolean)).size;
  return [draw.cooldown==='auto'?'智能冷却':draw.cooldown&&'冷却 '+draw.cooldown+' 款',
    ({rare:'冷门优先',stale:'久未使用优先'})[draw.prefer],draw.avoid&&'同系列避让',draw.balance&&'系列均衡',
    draw.favorite&&'收藏 ×'+draw.favorite,draw.fresh&&'新作 ×'+draw.fresh,
    weighted&&'单独加权 '+weighted+' 款'].filter(Boolean).join(' · ');
}

export function drawEditor(host,mode,initial){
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
    choices??=[...planThemes()].filter(t=>t.installed!==false)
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
      !(choices?choices.some(([key])=>!selected.has(key)):[...planThemes()].some(t=>t.installed!==false));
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
export function roundNote(info){
  if(!info.newRound)return '';
  return (info.used===info.keys.length?'本轮已完成':'本轮仅余当前主题')+'，下次抽取开启新一轮。';
}
export function drawProbe(detail,preview){
  const keys=detail.querySelector('#planKeys'),advice=detail.querySelector('#basicAdvice');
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
    keys.hidden=on;
  }
  toggle.onclick=()=>{expand(body.hidden);if(!body.hidden)preview({refreshSnapshot:true});};
  for(const btn of root.querySelectorAll('[data-samples]'))btn.onclick=()=>preview({samples:+btn.dataset.samples});
  function place(conditional){
    expand(false);root.hidden=true;search.value='';
    if(conditional)detail.querySelector('#ruleResult').after(root);
    else keys.before(root);
    advice.hidden=conditional;
  }
  function start(samples){
    const includeChances=!body.hidden;
    if(includeChances)body.setAttribute('aria-busy','true');
    return {includeChances,drawCount:includeChances?samples:0};
  }
  function show(info,conditional){
    body.removeAttribute('aria-busy');
    const notices=conditional?detail.querySelectorAll('#planConditions .drawAdvice'):[advice];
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
