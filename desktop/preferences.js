// 侧栏宽度是窗口偏好，独立保存，不触发主题列表重扫。
const aside=$('aside'), split=$('#split');
let sidebar=null,drag=null;
function initSidebar(prefs){
  if(!sidebar){sidebar={...prefs};paintSidebar();}
}
function sideLimit(){return Math.max(156,Math.min(360,innerWidth-674));}
function paintSidebar(){
  const iconOnly=sidebar.collapsed;
  aside.classList.toggle('rail',iconOnly);
  const preferred=sidebar.width||Math.round(Math.max(184,innerWidth*.15));
  const width=iconOnly?60:Math.min(preferred,sideLimit());
  aside.style.width=width+'px';
  aside.classList.toggle('tight',width<193);
  $('#collapseNav').title=iconOnly?'展开侧栏':'收起侧栏';
  $('#collapseNav').setAttribute('aria-label',$('#collapseNav').title);
  split.setAttribute('aria-valuenow',width);
  split.setAttribute('aria-valuemin',60);
  split.setAttribute('aria-valuemax',sideLimit());
}
function saveSide(){
  send('sidebar',sidebar).catch(e=>toast(e.message,true));
}
function resizeSide(x){
  if(x<118)sidebar.collapsed=true;
  else {sidebar.width=Math.max(156,Math.min(sideLimit(),Math.round(x)));sidebar.collapsed=false;}
  paintSidebar();
}
$('#collapseNav').onclick=()=>{sidebar.collapsed=!sidebar.collapsed;paintSidebar();saveSide();};
split.onpointerdown=e=>{
  if(e.button!==0||!sidebar)return;
  drag={pos:e.clientX,width:aside.offsetWidth};
  split.setPointerCapture(e.pointerId);
};
split.onpointermove=e=>{
  if(drag&&Math.abs(e.clientX-drag.pos)>2)resizeSide(drag.width+e.clientX-drag.pos);
};
split.onlostpointercapture=()=>{if(drag){drag=null;saveSide();}};
split.ondblclick=()=>{sidebar={width:0,collapsed:false};paintSidebar();saveSide();};
split.onkeydown=e=>{
  if(e.key==='Enter'){e.preventDefault();$('#collapseNav').click();return;}
  if(!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return;
  e.preventDefault();e.stopPropagation();
  resizeSide(e.key==='Home'?60:e.key==='End'?sideLimit():e.key==='ArrowLeft'?
    (aside.offsetWidth<=156?60:aside.offsetWidth-12):Math.max(156,aside.offsetWidth+12));
  saveSide();
};
window.addEventListener('resize',()=>{if(sidebar)paintSidebar();});

const shortcutLabels={
  search:'搜索主题',refresh:'刷新主题库',rename:'重命名当前分组',room:'打开试打室',settings:'打开或关闭设置'
};
function shortcutCombo(e){
  if(e.metaKey||e.getModifierState?.('AltGraph'))return '';
  let key=e.key.toUpperCase();
  if(/^Digit[0-9]$/.test(e.code))key=e.code.slice(-1);
  if(e.code==='Comma')key=',';
  if(e.code==='Period')key='.';
  if(!/^(?:[A-Z0-9,.]|F(?:[1-9]|1[0-2]))$/.test(key))return '';
  return (e.ctrlKey?'Ctrl+':'')+(e.altKey?'Alt+':'')+(e.shiftKey?'Shift+':'')+key;
}
function shortcutAction(e){
  const keys=data.settings?.shortcuts,combo=shortcutCombo(e);
  if(!keys||!combo)return;
  // 输入单个字符或用 Shift 输入大写时，不截走搜索框里的文字。
  if(!e.ctrlKey&&!e.altKey&&e.key.length===1&&
     (e.target.matches?.('input,textarea,select')||e.target.isContentEditable))return;
  return Object.keys(shortcutLabels).find(id=>keys[id]===combo);
}
function runShortcut(e){
  const id=shortcutAction(e);
  if(!id)return false;
  e.preventDefault();
  if(e.repeat||roomPending||busy)return true;
  closeSortMenu();
  switch(id){
    case 'search':q.focus();q.select();break;
    case 'refresh':$('#refresh').click();break;
    case 'rename':
      if(activeGroup())$('#rename').click();
      else toast('请先选择要重命名的分组。');
      break;
    case 'room':
      if(data.current)$('#openRoom').click();
      else toast('请先连接清风，再打开试打室。');
      break;
    case 'settings':showSettings();break;
  }
  return true;
}
function syncShortcutHints(){
  const keys=data.settings.shortcuts;
  function hint(node,id,title){
    const key=keys[id];
    node.title=title+(key?' ('+key+')':'');
    if(key)node.setAttribute('aria-keyshortcuts',key.replace('Ctrl+','Control+'));
    else node.removeAttribute('aria-keyshortcuts');
  }
  $('#searchKey').textContent=keys.search;
  hint(q,'search','搜索主题');
  hint($('#refresh'),'refresh','重新读取清风主题列表');
  hint($('#rename'),'rename','重命名分组');
  hint($('#openRoom'),'room','试打室 · 使用日用清风，退出后恢复设置');
  hint($('#settings'),'settings','设置 · '+(creator?'制作模式':'浏览模式'));
}
function setupShortcutEditor(s,keys){
  const hint=$('#keyHint'),list=$('#keyList');
  const help='点击右侧按键，再按下新快捷键。按 Esc 取消录入，按 Delete 清除绑定。';
  function paint(button){
    const value=keys[button.dataset.action];
    button.classList.remove('listening');
    button.setAttribute('aria-label',shortcutLabels[button.dataset.action]+'，'+(value||'未设置'));
    button.replaceChildren();
    if(!value)button.textContent='未设置';
    else for(const key of value.split('+')){
      const kbd=document.createElement('kbd');
      kbd.textContent=key;
      button.append(kbd);
    }
    hint.textContent=help;
    hint.classList.remove('conflict');
  }
  function warn(message){
    hint.classList.add('conflict');
    hint.textContent=message;
  }
  for(const [id,label] of Object.entries(shortcutLabels)){
    const row=document.createElement('div'),button=document.createElement('button');
    row.className='keyRow';
    button.dataset.action=id;
    row.append(label,button);
    list.append(row);
    paint(button);
    button.onclick=()=>{
      button.focus({preventScroll:true});
      button.classList.add('listening');
      button.textContent='请按下快捷键…';
    };
    button.onblur=()=>paint(button);
    button.onkeydown=e=>{
      if(!button.classList.contains('listening')||e.key==='Tab')return;
      e.stopPropagation();e.preventDefault();
      if(e.repeat||e.isComposing||e.keyCode===229||['Control','Shift','Alt','Meta'].includes(e.key))return;
      if(e.key==='Escape'){paint(button);return;}
      const clear=['Delete','Backspace'].includes(e.key)&&!e.ctrlKey&&!e.shiftKey&&!e.altKey&&!e.metaKey;
      const combo=shortcutCombo(e);
      if(!clear&&!combo)return warn('请选择字母、数字、逗号、句号或 F1–F12，可搭配 Ctrl、Alt、Shift。');
      if(s.reservedKeys.includes(combo))return warn(combo+' 已用于常用操作，请换一个快捷键。');
      const other=Object.keys(keys).find(k=>k!==id&&keys[k]===combo);
      if(combo&&other)return warn(combo+' 已用于「'+shortcutLabels[other]+'」，请换一个快捷键。');
      keys[id]=combo;
      paint(button);
    };
  }
  $('#keyReset').onclick=()=>{
    Object.assign(keys,s.shortcutDefaults);
    list.querySelectorAll('button').forEach(paint);
  };
}

let fontList;
const settingsPane=$('#settingsPane');
function leaveSettings(){
  if(settingsPane.hidden)return;
  settingsPane.hidden=true;
  settingsPane.replaceChildren();
  $('main').hidden=false;
  $('#settings').setAttribute('aria-expanded','false');
  $('#settings').focus({preventScroll:true});
}
// 先恢复主题库，再让原来的导航事件处理目标分组、图集或试打室。
nav.addEventListener('click',e=>{
  if(settingsPane.hidden||!e.target.closest('[data-scope],#openRoom,#allPhotos,#newGroup,[data-new]'))return;
  if(busy){e.stopImmediatePropagation();return;}
  leaveSettings();
},true);
function styleText(node,f){
  const face=f.ui?'"'+CSS.escape(f.ui)+'",':'';
  node.style.setProperty('--face',face+'"Segoe UI","Microsoft YaHei UI","Microsoft YaHei",sans-serif');
  node.style.setProperty('--axes',Object.entries(f.axes).map(([key,v])=>'"'+key+'" '+v).join(',')||'normal');
  node.style.fontSize=f.size+'px';
}
function showSettings(){
  if(!data.settings||data.trial||busy||modal.open||big.open||!settingsPane.hidden||!albumView.hidden)return;
  const s=data.settings, prefs=structuredClone(s.font), shortcuts={...s.shortcuts};
  let enabled=s.creator;
  closeSortMenu();
  $('main').hidden=true;
  $('#settings').setAttribute('aria-expanded','true');
  settingsPane.hidden=false;
  settingsPane.innerHTML=`
  <div class="prefHeading">
    <button class="icon" id="exitSettings" title="返回主题库 (Esc)" aria-label="返回主题库">${icon('left')}</button>
    <h2>设置</h2>
    <div class="settingsTabs"><button id="generalTab" class="selected">常规</button><button id="fontTab">字体与字号</button><button id="keyTab">快捷键</button></div>
  </div>
  <div id="prefScroll">
    <div id="generalPrefs">
      <div id="wtmInfo">
        <div class="wtmTitle"><img alt="" src="${$('.brand img').src}">
          <div><strong>{{WTM_NAME}}</strong><div lang="en">{{WTM_EN}}（{{WTM_SHORT}}）</div></div>
          <small>{{WTM_VERSION}}</small>
        </div>
        <p>{{WTM_SUMMARY}}</p>
      </div>
      <div class="modeChoice">
        <button id="reader"><span>${icon('grid')}浏览模式</span><small>浏览和管理主题</small></button>
        <button id="creator"><span>${icon('work')}制作模式</span><small>管理工程和素材</small></button>
      </div>
      <section id="sourcePanel">
        <label for="authorName">制作者名字</label>
        <div class="pathRow"><input type="text" id="authorName" autocomplete="off" placeholder="填写主题中的作者名" maxlength="128" value="${esc(s.author)}"></div>
        <label for="workspacePath">主题工程 <small>可选</small></label>
        <div class="pathRow"><input type="text" id="workspacePath" spellcheck="false" placeholder="包含 themes 的目录" value="${esc(s.workspace)}"><button class="secondary" id="pickRoot">选择目录</button></div>
      </section>
      <label class="defaultCount">默认候选数<select id="defaultCount">${countOptions}</select></label>
      <section>
        <div class="prefLabel"><label for="opener">文件管理器</label><button id="resetManager">恢复默认</button></div>
        <div class="pathRow"><input id="opener" type="text" placeholder="系统默认" spellcheck="false" value="${esc(s.opener)}"><button class="secondary" id="pickManager">选择程序</button></div>
      </section>
      <section>
        <label for="programPath">清风输入法</label>
        <div class="pathRow"><input type="text" id="programPath" title="${esc(s.detected)}" spellcheck="false" placeholder="自动识别正在运行的清风" value="${esc(s.program)}"><button class="secondary" id="pickApp">选择程序</button></div>
      </section>
      <section>
        <label for="dataDir">个人数据目录</label>
        <div class="pathRow"><input id="dataDir" type="text" readonly value="${esc(s.dataDir)}" title="${esc(s.dataDir)}"></div>
      </section>
    </div>
    <div id="keyPrefs" hidden>
      <div class="prefLabel"><h3>主题库快捷键</h3><button id="keyReset">恢复默认快捷键</button></div>
      <p id="keyHint" role="status"></p>
      <div id="keyList"></div>
      <p>快捷键仅在 WTM 内生效。输入文字时，单个字母和数字仍用于打字。</p>
    </div>
    <div id="fontPrefs" hidden>
      <p id="fontLoading">正在读取已安装字体…</p>
      <section id="fontsReady" hidden>
        <h3>管理器界面</h3>
        <div class="fontLine"><select id="uiFamily" aria-label="界面字体"></select><input type="number" id="uiSize" min="12" max="18" aria-label="界面字号" title="12 至 18"> px</div>
        <div id="axisList"></div>
        <div id="sampleText">清风拂过山间 · Wind 123</div>
        <h3>清风候选窗</h3>
        <div class="fontLine"><select id="candidateFont" aria-label="候选字体"></select><input type="number" id="points" min="10" max="72" aria-label="候选字号" title="字号 10 至 72"></div>
        <label class="axisRow">字重<input type="range" id="weight" min="1" max="950" step="1"><output id="weightValue"></output></label>
        <p>候选窗设置仅影响管理器内的原生预览。清风支持字体、字号与字重，其他可变轴仅用于界面。</p>
        <button id="fontReset">恢复默认字体设置</button>
      </section>
    </div>
  </div>
  <div class="actions"><button class="secondary" id="discard">取消</button><button class="primary" id="saveOptions">保存设置</button></div>`;
  const root=$('#workspacePath'), exe=$('#programPath'), opener=$('#opener'), fontBox=$('#fontPrefs');
  function mode(value){
    enabled=value;
    for(const [id,selected] of [['reader',!enabled],['creator',enabled]]){
      $('#'+id).classList.toggle('chosen',selected);
      $('#'+id).setAttribute('aria-pressed',String(selected));
    }
    $('#sourcePanel').hidden=!enabled;
  }
  $('#reader').onclick=()=>mode(false);
  $('#creator').onclick=()=>mode(true);
  mode(enabled);
  $('#defaultCount').value=s.quantity;
  const back=$('#exitSettings'), discard=$('#discard');
  back.onclick=discard.onclick=leaveSettings;
  back.focus({preventScroll:true});
  const pick=(op,field)=>run(async()=>{const path=await send(op);if(path)field.value=path;});
  $('#pickRoot').onclick=()=>pick('pickWorkspace',root);
  $('#pickApp').onclick=()=>pick('pickProgram',exe);
  $('#pickManager').onclick=()=>pick('pickManager',opener);
  $('#resetManager').onclick=()=>{opener.value='';};
  setupShortcutEditor(s,shortcuts);
  function tab(name){
    for(const id of ['general','font','key']){
      $('#'+id+'Prefs').hidden=id!==name;
      $('#'+id+'Tab').classList.toggle('selected',id===name);
    }
    $('#prefScroll').scrollTop=0;
  }
  $('#generalTab').onclick=()=>tab('general');
  $('#keyTab').onclick=()=>tab('key');
  $('#fontTab').onclick=async()=>{
    tab('font');
    if(!$('#fontsReady').hidden)return;
    try{
      fontList??=await send('fonts');
      if(fontBox.isConnected){
        $('#fontLoading').hidden=true;$('#fontsReady').hidden=false;
        setupFonts(prefs);
      }
    }catch(err){toast(err.message,true);}
  };
  $('#saveOptions').onclick=()=>run(async()=>{
    for(const field of $$('#fontPrefs input[type=number]')){
      if(!$('#fontsReady').hidden&&(!field.value||!field.validity.valid)){
        tab('font');field.reportValidity();return;
      }
    }
    const button=$('#saveOptions');button.disabled=true;
    back.disabled=discard.disabled=true;
    try{
      const next=await send('settings',{creator:enabled,quantity:+$('#defaultCount').value,author:$('#authorName').value,
        workspace:enabled?root.value:s.workspace,program:exe.value,opener:opener.value,font:prefs,shortcuts});
      clearPaneFrames();albumToken++;collection=null;overview=null;filteredPhotos=[];
      $('#links').replaceChildren();$('#strip').replaceChildren();$('#versions').replaceChildren();
      images.clear();contrast=false;lastDefault=null;
      const modeChanged=creator!==next.settings.creator;
      if(modeChanged){
        tags.clear();q.value='';stage.value='all';scope='all';paneOpen=true;
        $('#paneBody').scrollTop=0;
      }
      leaveSettings();setState(next,modeChanged);lastScan=Date.now();
      toast('设置已保存');
    }finally{button.disabled=back.disabled=discard.disabled=false;}
  });
}
function setupFonts(f){
  const names=Object.keys(fontList).sort((a,b)=>a.localeCompare(b,'zh-CN'));
  const options=[true,false].map(variable=>'<optgroup label="'+(variable?'可变字体':'常规字体')+'">'+
    names.filter(n=>!!fontList[n].length===variable).map(n=>'<option value="'+esc(n)+'">'+esc(n)+'</option>').join('')+'</optgroup>').join('');
  const ui=$('#uiFamily'), cand=$('#candidateFont'), weight=$('#weight');
  ui.innerHTML='<option value="">系统默认</option>'+options;
  cand.innerHTML='<option value="">跟随清风</option>'+options;
  const sample=()=>styleText($('#sampleText'),f);
  function axes(){
    $('#axisList').replaceChildren();
    for(const a of fontList[f.ui]||[]){
      const label=document.createElement('label');
      label.className='axisRow';
      const name=({wght:'字重',wdth:'字宽',opsz:'光学尺寸',slnt:'倾斜',ital:'斜体'})[a.tag]||a.name;
      label.innerHTML=esc(name)+'<input type="range"><output></output>';
      const range=label.querySelector('input');
      range.min=a.min;range.max=a.max;range.step=a.max-a.min<5?0.01:0.1;
      range.value=f.axes[a.tag]??a.default;
      const value=label.querySelector('output');value.textContent=range.value;
      range.oninput=()=>{value.textContent=range.value;f.axes[a.tag]=+range.value;sample();};
      $('#axisList').appendChild(label);
    }
    sample();
  }
  function weightRange(){
    const axis=fontList[f.candidate]?.find(a=>a.tag==='wght');
    weight.min=axis?Math.max(1,Math.ceil(axis.min)):100;
    weight.max=axis?Math.min(950,Math.floor(axis.max)):900;
    weight.value=f.weight||400;
    $('#weightValue').textContent=f.weight||'默认';
  }
  ui.value=f.ui;cand.value=f.candidate;
  ui.onchange=()=>{f.ui=ui.value;f.axes={};axes();};
  cand.onchange=()=>{f.candidate=cand.value;f.weight=0;weightRange();};
  weight.oninput=()=>{$('#weightValue').textContent=weight.value;f.weight=+weight.value;};
  $('#uiSize').value=f.size;$('#points').value=f.points;
  $('#uiSize').oninput=e=>{if(e.target.validity.valid&&e.target.value){f.size=+e.target.value;sample();}};
  $('#points').oninput=e=>{f.points=+e.target.value;};
  $('#fontReset').onclick=()=>{Object.assign(f,{ui:'',size:14,axes:{},candidate:'',points:28,weight:0});setupFonts(f);};
  axes();weightRange();
}
