// Theme phrases live in WindInput. Keep only the current view's snapshots in memory.
function phraseModeFields(mode,allowChoices=false){
  return `<div class="phraseScope"><strong>切换方式</strong><div>
    <label><input name="phMode" type="radio" id="phCycle" ${mode!=='random'?'checked':''}>顺序轮换</label>
    <label><input name="phMode" type="radio" id="phRandom" ${mode==='random'?'checked':''}>随机切换</label>
    ${allowChoices?'<label><input name="phMode" type="radio" id="phChoices">候选组</label>':''}
  </div></div>`;
}

// The formatted view is never used to build or submit a command.
function phraseExpressionHtml(plan=false){
  return '<details class="phraseDetails"><summary>查看短语表达式</summary>'+
    '<div class="phCodeHead"><span>点击表达式可查看配对括号</span><button type="button" class="phRaw">查看原文</button></div>'+
    '<pre class="phPretty" tabindex="0" aria-label="排版预览"></pre>'+
    '<textarea readonly hidden id="phText" aria-label="短语表达式原文"></textarea>'+
    (plan?'<p class="phExplain" hidden>清风通过 <code>proc.run</code> 启动 WTM，用 <code>--run-plan</code> 指定方案 ID。短语只负责启动，筛选规则和轮换进度保存在 WTM 中。</p>':
      '<p class="phExplain" hidden>清风先排除当前主题，再将 <code>uuid()</code> 的前 8 位按十六进制转成整数，除以剩余主题数，取余数加 1 作为序号。列表出现两次，分别用于取出主题和计算数量。每次独立抽取，之前用过的主题仍可能再次抽中。</p>')+'</details>';
}
function formatPhrase(code,text,mode){
  const tokens=text.match(/"(?:\\[\s\S]|[^"\\])*"|'(?:\\[\s\S]|[^'\\])*'|\$[A-Za-z]+\d*|[\w.]+|\s+|[^\s]/g)||[];
  const stack=[],parts=[],paired=new Set();
  let id=0;
  function line(depth){
    parts.push('<br><span style="padding-left:'+Math.min(6,depth)*1.45+'ch"></span>');
  }
  for(const [i,t] of tokens.entries()){
    let group=stack.at(-1),cls='',body=esc(t);
    if(t==='('){
      group={id:++id,breakArgs:!stack.length||mode==='random'&&['split','replace','calc'].includes(tokens[i-1])};
      stack.push(group);cls='phParen phDepth'+(stack.length%3);
    }else if(t===')'&&group){
      cls='phParen phDepth'+(stack.length%3);
      if(group.breakArgs&&group.newline)line(stack.length-1);
      paired.add(group.id);stack.pop();
    }else if(t==='$SS')cls='phSS';
    else if(t==='$CC'||t==='$CC1')cls='phCC';
    else if(t.startsWith('"')||t.startsWith("'")){
      cls='phString';
      if((mode==='cycle'||mode==='random')&&t.startsWith('"|')&&t.endsWith('|"')&&t.length>3&&stack.length>1){
        const indent='<br><span style="padding-left:'+Math.min(7,stack.length+1)*1.45+'ch"></span>';
        body='&quot;|'+t.slice(2,-2).split('|').map(key=>indent+esc(key)+'|').join('')+'&quot;';
      }
    }else if(tokens[i+1]==='(')cls='phFunction';
    parts.push('<span class="'+cls+'"'+(group?' data-pair="'+group.id+'"':'')+'>'+body+'</span>');
    if(t===','&&group?.breakArgs){line(stack.length);group.newline=true;}
  }
  code.innerHTML=parts.join('');
  code.onclick=event=>{
    for(const el of code.querySelectorAll('.phMatch'))el.classList.remove('phMatch');
    const pair=Number(event.target.closest('[data-pair]')?.dataset.pair);
    if(paired.has(pair))for(const el of code.querySelectorAll('.phParen[data-pair="'+pair+'"]'))el.classList.add('phMatch');
  };
}
function phraseSize(text){
  return new TextEncoder().encode(text).length+' 字节（UTF-8）';
}
function initPhraseExpression(parent){
  const box=parent.querySelector('.phraseDetails'),text=box.querySelector('#phText'),code=box.querySelector('.phPretty');
  const raw=box.querySelector('.phRaw'),hint=box.querySelector('.phCodeHead span');
  let mode,dirty=false;
  function draw(){
    if(!box.open||!dirty||code.hidden)return;
    formatPhrase(code,text.value,mode);dirty=false;
  }
  box.open=!!data.settings.phraseExpanded;
  box.ontoggle=()=>{
    if(!box.isConnected)return;
    draw();
    if(box.open===data.settings.phraseExpanded)return;
    data.settings.phraseExpanded=box.open;
    send('phraseExpanded',{open:box.open}).catch(e=>toast(e.message,true));
  };
  raw.onclick=()=>{
    text.hidden=!text.hidden;code.hidden=!text.hidden;
    raw.textContent=text.hidden?'查看原文':'查看排版';
    hint.textContent=text.hidden?'点击表达式可查看配对括号':'清风实际使用的原文';
    if(text.hidden)draw();else text.select();
  };
  return (value='',kind='')=>{
    text.value=value;mode=kind;dirty=true;
    box.querySelector('summary').textContent='查看短语表达式'+(value?' · '+phraseSize(value):'');
    box.querySelector('.phExplain').hidden=!value||!['random','plan'].includes(kind);
    draw();
  };
}
let phraseObserver;
function phraseHeading({plan=false,lead,example}){
  const subject=plan?'方案':'短语';
  return `<div class="pmHeading">
    <div class="pmIdentity">${icon(plan?'shuffle':'phrase')}<h1>主题${subject}</h1><span id="pmTotal"></span>
    </div>
    <strong class="pmLead">${esc(lead)}</strong>
    <div class="pmNotes">
      <p class="pmExample">${esc(example)}${plan?'':'<button id="pmLaunch">用短语打开 WTM'+icon('right')+'</button>'}</p>
      ${plan?`<p id="pmAi">${icon('sparkles')}<span>规则太复杂？让 AI 用 <code><span>--</span>ai</code> 参数运行 WTM，替你配置方案。</span></p>`:''}
    </div>
    <div class="pmTools">
      <button class="secondary" id="pmRefresh" aria-label="刷新" title="刷新">${icon('refresh')}<span>刷新</span></button>
      <button class="primary" id="${plan?'planNew':'pmNew'}" ${plan?'':'disabled'}>${icon('add')}新增${subject}</button>
    </div>
  </div>`;
}
function bindPhraseWidth(){
  const layout=$('.pmLayout'),index=$('.pmIndex'),handle=$('#pmSplit');
  const min=144,max=()=>Math.max(min,Math.min(760,layout.clientWidth-370));
  function paint(){
    const auto=Math.min(500,Math.round(layout.clientWidth*.34));
    const width=Math.min(max(),Math.max(min,data.settings.phraseWidth||auto));
    layout.style.setProperty('--phrase-width',width+'px');
    rangeValue(handle,width,min,max());
  }
  function change(width){
    data.settings.phraseWidth=Math.max(min,Math.min(max(),Math.round(width)));paint();
  }
  bindColumn(handle,index,1,change,()=>send('phraseWidth',{width:data.settings.phraseWidth}).catch(e=>toast(e.message,true)),
    ()=>{data.settings.phraseWidth=0;paint();});
  phraseObserver=new ResizeObserver(paint);phraseObserver.observe(layout);paint();
}
const phrasePage=$('#phrasePage');
// Only content that can be saved is a draft. Filters, probes and expanded sections stay local.
let phraseDraft=null;
phrasePage.addEventListener('focusin',e=>{
  if(phraseDraft&&e.target.matches('.pmForm input,.pmForm select'))phraseDraft.focus=e.target;
});
function hasPhraseDraft(){
  return !!phraseDraft?.button.isConnected&&phraseDraft.changed();
}
function guardPhraseDraft(proceed,leaving='切换前'){
  if($('#pmGuard')){ $('#pmContinue').focus();return true; }
  if(!hasPhraseDraft())return false;
  const draft=phraseDraft,button=draft.button;
  const focus=draft.focus;
  const bar=document.createElement('div');
  bar.id='pmGuard';
  bar.setAttribute('role','group');
  bar.setAttribute('aria-labelledby','pmUnsaved');
  bar.innerHTML='<strong id="pmUnsaved"></strong><div class="actions">'+
    '<button class="secondary" id="pmContinue">继续编辑</button>'+
    '<button id="pmDiscard">放弃修改</button><button id="pmSaveDraft" class="primary"></button></div>';
  const paused=[...phrasePage.children].filter(el=>!el.inert);
  for(const el of paused)el.inert=true;
  phrasePage.querySelector('.pmHeading').after(bar);
  const save=$('#pmSaveDraft'),stay=$('#pmContinue');
  function update(){
    save.disabled=button.disabled;
    save.textContent=button.textContent;
    $('#pmUnsaved').textContent=save.disabled?draft.label+'尚未保存，请检查填写内容。':
      leaving+'保存'+draft.label+'的修改吗？';
  }
  // A preview may still be validating an edit. Only its own save button can authorise a write.
  const pending=new MutationObserver(update);
  pending.observe(button,{attributes:true,attributeFilter:['disabled']});
  update();
  function finish(){
    pending.disconnect();bar.remove();
    for(const el of paused)el.inert=false;
  }
  stay.onclick=()=>{
    finish();
    (focus?.isConnected?focus:button)?.focus({preventScroll:true});
  };
  $('#pmDiscard').onclick=()=>{
    finish();phraseDraft=null;
    try{proceed(false);}
    finally{if(!phraseDraft&&button.isConnected)phraseDraft=draft;}
  };
  save.onclick=async()=>{
    if(busy||button.disabled||!button.isConnected||phraseDraft!==draft)return;
    finish();
    if(await button.onclick())proceed(true);
    else if(button.isConnected)draft.focus?.focus({preventScroll:true});
  };
  stay.focus();
  return true;
}
function changePhrase(action,leaving){
  if(!busy&&!guardPhraseDraft(action,leaving))action(false);
}
function otherWindowDrafts(){
  const labels=[];
  if(!settingsPane.hidden&&settingsPane.hasDraft?.())labels.push('设置');
  labels.push(...projectDrafts().labels);
  return labels;
}
function confirmWindowExit(labels,close,cancel=null){
  const host=document.activeElement?.closest('dialog[open]')||$('dialog[open]')||document.body;
  const prior=document.activeElement;
  const paused=[...host.children].filter(el=>!el.inert&&el.id!=='toast'&&!el.matches('script,style'));
  for(const el of paused)el.inert=true;
  const bar=document.createElement('div');
  bar.id='exitGuard';
  bar.setAttribute('role','group');
  bar.setAttribute('aria-labelledby','exitPending');
  bar.innerHTML='<strong id="exitPending"></strong><button class="secondary" id="exitDiscard">放弃并退出</button>'+
    '<button class="primary" id="exitStay">继续编辑</button>';
  host.appendChild(bar);
  $('#exitPending').textContent=labels.join('、')+'尚未保存。';
  const stay=$('#exitStay');
  const discard=$('#exitDiscard');
  if(cancel){
    discard.textContent='放弃草稿并保存设置';
    stay.textContent='保留草稿';
  }
  function dismiss(){
    bar.remove();
    for(const el of paused)el.inert=false;
    if(prior?.isConnected)prior.focus({preventScroll:true});
  }
  stay.onclick=()=>{dismiss();cancel?.();};
  discard.onclick=()=>{if(cancel)dismiss();close();};
  bar.onkeydown=e=>{
    e.stopPropagation();
    if(e.key==='Escape'&&!e.isComposing&&!e.repeat){e.preventDefault();stay.click();}
  };
  stay.focus();
}
function guardWindowClose(){
  if($('#exitGuard')){$('#exitStay').focus();return true;}
  const other=otherWindowDrafts();
  if(phrasePage.hidden&&!other.length&&!updatingMarket)return false;
  const close=()=>bridge.postMessage({op:'closeEditor'});
  // Read-only refreshes with no draft can go straight to the normal shutdown
  // queue. A write can clear or retain the draft, so inspect it after completion.
  if(busy&&(!busyReadOnly||hasPhraseDraft()||other.length)){
    if(!afterBusy){
      toast('正在处理当前操作，完成后将继续退出。');
      afterBusy=()=>{if(!guardWindowClose())close();};
    }
    return true;
  }
  const finish=()=>{
    const remaining=otherWindowDrafts();
    if(remaining.length)confirmWindowExit(remaining,close);
    else close();
  };
  // Closing takes precedence over an earlier navigation prompt.
  $('#pmContinue')?.click();
  if(!phrasePage.hidden&&guardPhraseDraft(finish,'退出前'))return true;
  if(!other.length)return false;
  confirmWindowExit(other,close);
  return true;
}
function phraseEscape(){
  const stay=$('#pmContinue');
  if(stay)return stay.click();
  const cancel=$('#pmDeleteConfirm:not([hidden]) #pmCancelDelete')||$('#planRemove:not([hidden]) #planKeep')||
    $('#pathDetails[aria-expanded=true]');
  if(cancel)return cancel.click();
  const link=$('#planLinkCancel');
  if(link)return changePhrase(saved=>{if(!saved)link.click();},'结束编辑前');
  const field=document.activeElement;
  if(field?.type==='search'&&field.value){
    field.value='';field.dispatchEvent(new Event('input',{bubbles:true}));return;
  }
  const picker=$('#pmAdd[aria-expanded=true]');
  if(picker)return picker.click();
  const section=field?.closest?.('details[open]');
  if(section){section.open=false;section.querySelector('summary')?.focus();return;}
  const search=$('#pmSearch');
  if(search?.value){search.value='';search.dispatchEvent(new Event('input'));}
}
function markPhraseNav(){
  const current=phrasePage.dataset.nav;
  for(const row of $$('#nav .navItem.selected:not(#'+current+')')){
    row.classList.remove('selected');row.classList.add('pmPrevious');
  }
  $('#'+current).classList.add('selected');
  $('#'+current).setAttribute('aria-current','page');
}
function leaveThemePhrases(){
  if(phrasePage.hidden)return;
  phraseDraft=null;
  phraseObserver?.disconnect();
  phrasePage.hidden=true;phrasePage.replaceChildren();
  $('main').hidden=false;
  const button=$('#'+phrasePage.dataset.nav);
  button.classList.remove('selected');
  button.removeAttribute('aria-current');
  for(const row of $$('#nav .pmPrevious')){
    row.classList.remove('pmPrevious');row.classList.add('selected');
  }
}
function enterPhrasePage(target){
  $('#groupRemoval')?.remove();
  if(busy||travelling||(!phrasePage.hidden&&phrasePage.dataset.nav===target))return false;
  leaveThemePhrases();
  phrasePage.dataset.nav=target;
  phrasePage.setAttribute('aria-label',target==='themePlans'?'主题方案':'主题短语');
  if(!settingsPane.hidden)leaveSettings();
  if(!albumView.hidden)leaveAlbum();
  closeGroupPhrase();
  if(!$('#toast').classList.contains('error'))$('#toast').hidden=true;
  $('main').hidden=true;
  phrasePage.hidden=false;markPhraseNav();
  return true;
}
let themeCounts={},countRequest=0;
function renderThemeCounts(counts=themeCounts){
  themeCounts=counts;
  $('#launchSetting')?.refreshSummary?.();
  for(const [id,total,label,unit] of [['themePhrases',counts.phrases,'主题短语','条'],['themePlans',counts.plans,'主题方案','个']]){
    const button=$('#'+id);
    if(!button)continue;
    const warning=id==='themePlans'&&counts.paths>0;
    button.querySelector('small').textContent=total??'—';
    button.classList.toggle('pathNotice',warning);
    button.title=label+' · '+(total==null?'暂未获取数量':total+' '+unit)+
      (warning?' · '+counts.paths+' 条关联短语指向其他程序路径':'');
    button.setAttribute('aria-label',button.title);
  }
}
async function readThemePage(op){
  const request=++countRequest;
  try{
    const result=await send(op);
    if(request===countRequest)renderThemeCounts(op==='themeCounts'?result:result.counts);
    return result;
  }catch(err){
    // Local plans are still available when WindInput cannot return user phrases.
    let plans=themeCounts.plans;
    try{plans=(await send('themePlans')).length;}catch{}
    if(request===countRequest)renderThemeCounts({plans});
    throw err;
  }
}
function refreshThemeCounts(){
  readThemePage('themeCounts').catch(()=>{}); // Details and retry live on the corresponding page.
}
function openThemePhrases(restore){
  if(!enterPhrasePage('themePhrases'))return;
  const types={cycle:'顺序轮换',random:'随机切换',choices:'候选组',custom:'自定义'};
  const installed=key=>byId.has(key)&&byId.get(key).installed!==false;
  const label=key=>byId.has(key)?titleOf(byId.get(key)):key;
  const kind=row=>row.mode==='cycle'&&row.keys.length===1?'指定主题':types[row.mode];
  phrasePage.innerHTML=`
    ${phraseHeading({
      lead:'清风直接切换，关闭 WTM 也能用',
      example:'短语保存固定名单，分组变动后需重新导入。想随分组更新，可用主题方案。'
    })}
    <div class="pmLayout">
      <section class="pmIndex" aria-label="短语列表">
        <div class="phTools"><label>${icon('search')}<input type="search" id="pmSearch" placeholder="名称、编码或主题" aria-label="搜索主题短语" autocomplete="off"></label>
        <select id="pmFilter" aria-label="筛选切换方式"><option value="">全部方式</option>
          ${[...Object.values(types),'指定主题'].map(t=>'<option>'+t+'</option>').join('')}</select></div>
        <div id="pmRows" aria-live="polite"></div>
        <div id="pmSplit" role="separator" tabindex="0" aria-orientation="vertical" aria-label="短语列表宽度" aria-controls="pmRows pmDetail" title="拖动调整列表宽度，双击恢复自动宽度"></div>
      </section>
      <section id="pmDetail" aria-label="短语详情"></section>
    </div>`;
  const rows=$('#pmRows'),search=$('#pmSearch'),filter=$('#pmFilter'),detail=$('#pmDetail');
  bindPhraseWidth();
  let items=[],active=null,loading=false,previous=null;
  $('#pmLaunch').onclick=()=>changePhrase(()=>{
    const fromPhrases={search:search.value,filter:filter.value,active,top:rows.scrollTop};
    leaveThemePhrases();
    showSettings({fromPhrases});
  },'设置启动短语前');
  $('#pmNew').onclick=()=>changePhrase(()=>{
    if(!$('#toast').classList.contains('error'))$('#toast').hidden=true;
    previous=active;
    select({...data.settings.phrase,name:'',enabled:true,keys:[],text:'',creating:true});
    $('#phName').focus();
  },'新增前');
  $('#pmRefresh').onclick=()=>changePhrase(saved=>{if(!saved)list(active);},'刷新前');
  function select(row){
    if(row===active&&row)return;
    phraseDraft=null;
    active=row;
    $('#pmNew').disabled=!!row?.creating;
    for(const el of rows.children)el.setAttribute('aria-pressed',String(el.dataset.id===row?.id));
    if(row)editor(row);
    else detail.innerHTML='<div class="pmEmpty">'+icon('phrase')+(items.length?'换个关键词或切换方式试试。':'点击「新增短语」，给常用主题设一个编码。')+'</div>';
  }
  function render(){
    if(loading)return;
    const term=search.value.trim().toLowerCase();
    const matches=items.filter(r=>(!filter.value||kind(r)===filter.value)&&
      [r.name,r.code,...r.keys,...r.keys.map(label),...Object.values(r.labels||{})].some(v=>v.toLowerCase().includes(term)));
    $('#pmTotal').textContent=(matches.length===items.length?'':matches.length+' / ')+items.length+' 条';
    rows.innerHTML=matches.map(r=>{
      const missing=r.keys.filter(k=>!installed(k)).length;
      const count=r.keys.length?' · '+r.keys.length+' 款':'';
      const state=r.readOnly?'只读':!r.enabled?'已停用':missing?missing+' 款未安装':'';
      return `<button class="pmRow" data-id="${r.id}" aria-pressed="${r===active}">
        <strong class="truncate" title="${esc(r.name)}">${esc(r.name||'未命名')}</strong>
        <b class="truncate" title="${esc(r.code)}">${esc(r.code)}</b>
        <small>${kind(r)}${count}</small><small class="pmState">${state}</small>
      </button>`;
    }).join('')||'<p class="phraseHint">'+(items.length?'没有匹配的短语。':'清风中还没有主题用户短语。')+'</p>';
    if(!active?.creating&&!matches.includes(active)&&!hasPhraseDraft())select(matches[0]||null);
  }
  async function list(prefer=null,returning=null){
    if(loading)return;
    loading=true;phraseDraft=null;
    const top=rows.scrollTop;
    $('#pmNew').disabled=$('#pmRefresh').disabled=true;
    rows.textContent='正在读取清风用户短语……';detail.replaceChildren();active=null;
    try{
      const {items:snapshot}=await readThemePage('themePhrases');
      if(!rows.isConnected)return;
      items=snapshot.sort((a,b)=>a.code.localeCompare(b.code)||b.weight-a.weight||a.position-b.position);
      const next=items.find(r=>r.code===prefer?.code&&r.text===prefer.text);
      loading=false;
      if(returning){search.value=returning.search;filter.value=returning.filter;}
      else if(next){search.value='';filter.value='';}
      render();
      if(next&&rows.querySelector('[data-id="'+next.id+'"]'))select(next);
      rows.scrollTop=returning?.top??top;
      rows.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
    }catch(err){
      if(rows.isConnected){items=[];$('#pmTotal').textContent='';rows.textContent=err.message;}
    }finally{loading=false;if(rows.isConnected)$('#pmRefresh').disabled=false;}
  }
  rows.onclick=e=>{
    const button=e.target.closest('.pmRow');
    const row=button&&items.find(r=>r.id===button.dataset.id);
    if(row&&row!==active)changePhrase(saved=>{
      // Saving refreshes WindInput's snapshot and assigns new, short-lived editor IDs.
      const next=saved?items.find(r=>r.code===row.code&&r.text===row.text):row;
      if(next)select(next);
      else toast('这条短语已发生变化，请重新选择。',true);
    });
  };
  search.oninput=filter.onchange=render;
  async function commit(op,args,preferred){
    if(busy)return false;
    let saved=false;
    await run(async()=>{
      phrasePage.inert=true;
      try{
        await send(op,args);
        if(!rows.isConnected)return;
        await list(preferred);saved=true;
        toast(op==='deleteThemePhrase'?'已备份并删除主题短语':preferred?.creating?'已新增主题短语':'已备份并更新主题短语');
      }catch(err){
        const status=$('#phStatus');
        if(status){
          detail.querySelector('.pmForm').inert=false;status.hidden=false;
          $('#pmDeleteConfirm').hidden=true;
          $('#pmActions').hidden=false;
          status.textContent=err.message;status.classList.add('error');
          $('#pmConfirm').disabled=true;
        }
      }finally{phrasePage.inert=false;}
    });
    return saved;
  }
  function editor(row){
    const custom=row.mode==='custom',choices=row.mode==='choices',keys=[...row.keys],creating=!!row.creating;
    const aliases=new Map(Object.entries(row.labels||{}));
    detail.innerHTML=`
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
          <strong>备份并删除「${esc(row.name)}」（${esc(row.code)}）？</strong>
          <button class="secondary" id="pmCancelDelete">取消</button>
          <button class="danger" id="pmRemove">确认删除</button>
        </div>
      </div>`;
    const add=$('#pmAdd'),members=$('#pmKeys'),status=$('#phStatus'),accept=$('#pmConfirm');
    const available=data.items.filter(t=>t.installed!==false).sort((a,b)=>titleOf(a).localeCompare(titleOf(b),'zh-CN'));
    const selectedMode=()=>custom||choices?row.mode:$('#phChoices')?.checked?'choices':$('#phRandom').checked?'random':'cycle';
    const expression=initPhraseExpression(detail);
    const picker=$('#pmPicker'),source=$('#pmSource'),find=$('#pmFind'),sub=$('#pmSub'),options=$('#pmOptions');
    let revision=0,plan,delay;
    function preview(){
      if(row.readOnly)return;
      const current=++revision;
      clearTimeout(delay);accept.disabled=true;plan=null;
      const mode=selectedMode();
      $('#pmRule').textContent=mode==='choices'?'输入编码后，从候选中挑选主题。下方可逐项修改候选名称，主题原名不变。':
        keys.length===1?'选中这条短语，清风就会切换到「'+label(keys[0])+'」。':
        !keys.length?'':mode==='random'?'每次排除当前主题。随机短语会写入两份名单，名单较长时可用主题方案。':
        '每次选中这条短语，清风都会按下方顺序切换到下一款。';
      const args={id:row.id,code:$('#phCode').value,name:$('#phName').value,enabled:$('#pmEnabled').checked,
        weight:$('#phWeight').valueAsNumber,position:$('#phPosition').valueAsNumber,keys:[...keys],mode};
      if(mode==='choices')args.labels=Object.fromEntries(keys.filter(k=>aliases.has(k)).map(k=>[k,aliases.get(k)]));
      status.classList.remove('error');status.textContent='';
      if(creating&&(!keys.length||!args.name.trim()||!args.code.trim())){
        expression();
        status.textContent=!args.name.trim()?'请填写短语名称。':!args.code.trim()?'请填写编码。':'请至少选择一款主题。';return;
      }
      delay=setTimeout(async()=>{
        if(!accept.isConnected)return;
        try{
          const result=await send(creating?'previewNewPhrase':'previewPhraseEdit',args);
          if(current!==revision||!accept.isConnected)return;
          plan={...result,code:args.code.trim(),creating};
          expression(plan.text,keys.length===1&&mode==='random'?'cycle':mode);
          if(creating&&items.some(r=>r.code===plan.code&&r.name===args.name)){
            status.classList.add('error');status.textContent='该编码下已有同名短语，请更换名称或编码。';return;
          }
          accept.disabled=result.same;
          status.textContent=result.same?'':phraseSize(plan.text)+' · '+(creating?'将在清风中新增一条用户短语。':args.code.trim()!==row.code?'将先核对新编码的写入结果，再移除原短语。':'只更新这条短语，不改变分组成员。');
        }catch(err){if(current===revision&&accept.isConnected){expression();status.classList.add('error');status.textContent=err.message;}}
      },120);
    }
    function togglePicker(){
      add.innerHTML=picker.hidden?icon('add')+'添加主题':'完成选择';
      add.setAttribute('aria-expanded',String(!picker.hidden));
      if(!picker.hidden)showOptions();
    }
    function paint(){
      $('#pmCount').textContent='主题 · '+keys.length;
      if(!picker.hidden)syncOptions();
      members.hidden=custom||!keys.length;
      const showNames=selectedMode()==='choices';
      members.innerHTML=keys.map((key,i)=>`<div data-i="${i}">
        <small>${i+1}</small><span class="truncate" title="${esc(key)}">${esc(label(key))}</span>
        ${installed(key)?'':'<small>未安装</small>'}
        ${showNames?`<input class="pmAlias" aria-label="${esc(label(key))} 的候选名称" maxlength="64" placeholder="候选名称" value="${esc(aliases.get(key)??label(key))}">`:''}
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
      $('#pmAll').textContent=term?'全选结果':folder?'全选本组':'全选';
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
      $('#pmMatches').textContent=count+' / '+visible.length+' 款';
      $('#pmAll').disabled=count===visible.length;
      $('#pmNone').disabled=!count;
    }
    function choose(ids,checked){
      const set=new Set(keys);
      for(const key of ids)if(checked)set.add(key);else set.delete(key);
      keys.splice(0,keys.length,...set);
      paint();
    }
    options.onchange=e=>choose([e.target.value],e.target.checked);
    $('#pmAll').onclick=()=>choose(visible.map(t=>t.id),true);
    $('#pmNone').onclick=()=>choose(visible.map(t=>t.id),false);
    find.oninput=sub.onchange=()=>{options.scrollTop=0;showOptions();};
    source.onchange=()=>{
      find.value='';options.scrollTop=0;sub.checked=false;
      const folder=groupById(+source.value);
      if(folder){
        sub.checked=!phraseThemes(folder,false,'current').rows.length;
        const name=$('#phName');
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
    if(row.readOnly){
      expression(row.text,row.mode);
      for(const el of $$('#pmDetail input,#pmDetail select,#pmKeys button,#pmAdd'))el.disabled=true;
      status.textContent='该条目覆盖系统短语，仅供查看。';
    }else{
      for(const el of $$('#pmDetail .phraseFields input,#pmEnabled'))el.oninput=preview;
      for(const el of $$('#pmDetail [name=phMode]'))el.oninput=paint;
    }
    if(row.readOnly)return;
    $('#pmReset').onclick=()=>{
      if(!creating)return editor(row);
      select(previous);render();
    };
    accept.onclick=()=>plan&&!plan.same&&commit('savePhraseEdit',{token:plan.token},plan);
    function content(){
      return JSON.stringify([$('#phName').value,$('#phCode').value,$('#pmEnabled').checked,
        $('#phWeight').value,$('#phPosition').value,selectedMode(),keys,
        selectedMode()==='choices'?keys.map(k=>aliases.get(k)??label(k)):null]);
    }
    const original=content();
    phraseDraft={label:'主题短语',button:accept,focus:$('#phName'),changed:()=>!plan?.same&&content()!==original};
    function deleting(yes){
      $('#pmActions').hidden=yes;$('#pmDeleteConfirm').hidden=!yes;
      detail.querySelector('.pmForm').inert=yes;
      status.hidden=yes;
      $(yes?'#pmCancelDelete':'#pmDelete').focus();
    }
    $('#pmDelete').onclick=()=>deleting(true);
    $('#pmCancelDelete').onclick=()=>deleting(false);
    $('#pmRemove').onclick=()=>commit('deleteThemePhrase',{id:row.id});
  }
  list(restore?.active,restore);
}
function guardNavigation(e,button){
  if(phrasePage.hidden||button.id===phrasePage.dataset.nav)return false;
  if(!busy&&!guardPhraseDraft(()=>button.click()))return false;
  e.preventDefault();e.stopImmediatePropagation();
  return true;
}
nav.addEventListener('click',e=>{
  const button=e.target.closest('[data-scope],#openRoom,#allPhotos,#newGroup,[data-new],#themePhrases,#themePlans');
  if(!button||guardNavigation(e,button)||button.matches('#themePhrases,#themePlans'))return;
  if(!busy)$('#groupRemoval')?.remove();
  if(phrasePage.hidden&&$('#groupPhrasePane').hidden)return;
  if(busy){e.stopImmediatePropagation();return;}
  leaveThemePhrases();closeGroupPhrase();
},true);
$('#settings').addEventListener('click',e=>{
  if(guardNavigation(e,e.currentTarget))return;
  if(!busy){$('#groupRemoval')?.remove();leaveThemePhrases();closeGroupPhrase();}
},true);
