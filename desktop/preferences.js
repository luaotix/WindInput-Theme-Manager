// 左右栏独立保存用户指定的宽度。窗口缩小时只约束显示值，不覆盖偏好。
const aside=$('aside'), split=$('#split'), paneSplit=$('#paneSplit');
const minSide=88, railWidth=60, minPane=264;
let sidebar=null, paneWidth=0, drag=null;
function initSidebar(prefs,detailWidth){
  if(sidebar)return;
  sidebar={...prefs};
  paneWidth=detailWidth||0;
  paintColumns();
}
function sideLimit(){return Math.max(minSide,Math.min(360,innerWidth-674));}
function paneLimit(left){
  // 留给主题库 376 px，另外预留 10 px 拖动区和最多 24 px 右边距。
  return Math.max(minPane,Math.min(760,innerWidth-left-410));
}
function rangeValue(handle,width,min,max){
  handle.setAttribute('aria-valuenow',width);
  handle.setAttribute('aria-valuemin',min);
  handle.setAttribute('aria-valuemax',max);
}
function paintColumns(){
  const iconOnly=sidebar.collapsed;
  const preferred=sidebar.width||Math.min(128,Math.round(innerWidth*.065));
  const width=iconOnly?railWidth:Math.max(minSide,Math.min(preferred,sideLimit()));
  aside.style.width=width+'px';
  aside.classList.toggle('rail',iconOnly);
  aside.classList.toggle('tight',width<193);
  $('#collapseNav').title=iconOnly?'展开侧栏':'收起侧栏';
  $('#collapseNav').setAttribute('aria-label',$('#collapseNav').title);
  rangeValue(split,width,iconOnly?railWidth:minSide,sideLimit());
  split.setAttribute('aria-valuetext',iconOnly?'仅图标':width+' 像素，显示文字');
  const automatic=Math.max(288,Math.min(520,Math.round((innerWidth-width)*.30)));
  const right=Math.min(paneWidth||automatic,paneLimit(width));
  pane.style.setProperty('--pane-width',right+'px');
  rangeValue(paneSplit,right,minPane,paneLimit(width));
}
function saveSide(){
  send('sidebar',sidebar).catch(e=>{
    const oldServer=e.message==='无效的侧栏宽度。'&&sidebar.width>0&&sidebar.width<156;
    toast(oldServer?'当前窗口已调窄。重新打开 WTM 后即可保存窄侧栏宽度。':e.message,true);
  });
}
function savePane(){
  if(data.settings.paneWidth===undefined){
    toast('重新打开 WTM 后即可保存详情栏宽度。');return;
  }
  send('paneWidth',{width:paneWidth}).catch(e=>toast(e.message,true));
}
function resizeSide(x){
  sidebar.width=Math.max(minSide,Math.min(sideLimit(),Math.round(x)));
  sidebar.collapsed=false;
  paintColumns();
}
function resizePane(x){
  paneWidth=Math.max(minPane,Math.min(paneLimit(aside.offsetWidth),Math.round(x)));
  paintColumns();
}
$('#collapseNav').onclick=()=>{sidebar.collapsed=!sidebar.collapsed;paintColumns();saveSide();};
function bindColumn(handle,column,direction,resize,save,reset){
  handle.onpointerdown=e=>{
    if(e.button!==0||!sidebar||drag)return;
    drag={id:e.pointerId,handle,pos:e.clientX,width:column.offsetWidth};
    handle.setPointerCapture(e.pointerId);
  };
  handle.onpointermove=e=>{
    if(drag?.handle!==handle||drag.id!==e.pointerId)return;
    const delta=(e.clientX-drag.pos)*direction;
    if(!drag.moved&&Math.abs(delta)<=2)return;
    if(drag.width===railWidth&&delta<=0)return;
    drag.moved=true;
    resize(drag.width+delta);
  };
  handle.onlostpointercapture=e=>{
    if(drag?.handle!==handle||drag.id!==e.pointerId)return;
    if(drag.moved)save();
    drag=null;
  };
  handle.ondblclick=()=>{reset();paintColumns();save();};
  handle.onkeydown=e=>{
    if(e.key==='Enter'&&handle===split){e.preventDefault();$('#collapseNav').click();return;}
    if(!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return;
    e.preventDefault();e.stopPropagation();
    if(handle===split&&sidebar.collapsed&&e.key==='ArrowLeft')return;
    resize(e.key==='Home'?0:e.key==='End'?Infinity:column.offsetWidth+direction*(e.key==='ArrowLeft'?-12:12));
    save();
  };
}
bindColumn(split,aside,1,resizeSide,saveSide,()=>{sidebar={width:0,collapsed:false};});
bindColumn(paneSplit,pane,-1,resizePane,savePane,()=>{paneWidth=0;});
window.addEventListener('resize',()=>{if(sidebar)paintColumns();});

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
function applyUiTheme(theme){
  document.documentElement.dataset.uiTheme=theme||'nord';
}
function themeChoice(id,name){
  return `<label>
    <svg aria-hidden="true" viewBox="0 0 320 154" data-ui-theme="${id}">
      <path fill="var(--panel)" d="M0 0h78v154H0z"/>
      <path stroke="var(--line)" d="M78 0v154"/>
      <circle cx="19" cy="21" r="7" fill="var(--focus)"/>
      <rect x="8" y="39" width="62" height="18" rx="5" fill="var(--pale)"/>
      <g stroke-width="5" stroke-linecap="round" fill="none">
        <path stroke="var(--ink)" d="M34 21h24 M94 48h41"/>
        <path stroke="var(--accent)" d="M18 48h31"/>
        <path stroke="var(--muted)" opacity=".55" d="M18 69h39 M18 87h26 M18 105h34"/>
      </g>
      <rect x="91" y="13" width="148" height="17" rx="5" fill="var(--card)" stroke="var(--line)"/>
      <rect x="249" y="13" width="57" height="17" rx="5" fill="var(--accent)"/>
      <rect x="91" y="65" width="102" height="75" rx="7" fill="var(--card)" stroke="var(--focus)" stroke-width="2"/>
      <rect x="204" y="65" width="102" height="75" rx="7" fill="var(--card)" stroke="var(--line)"/>
      <rect x="97" y="71" width="90" height="43" rx="4" fill="var(--pale)"/>
      <rect x="210" y="71" width="90" height="43" rx="4" fill="var(--inset)"/>
      <path stroke="var(--edge-accent)" stroke-linecap="round" stroke-width="12" d="M120 93h44 M233 93h44"/>
      <path stroke="var(--text)" stroke-linecap="round" stroke-width="5" d="M103 126h43 M216 126h35"/>
    </svg>
    <span><input type="radio" name="uiTheme" value="${id}">${name}</span>
  </label>`;
}
function leaveSettings(){
  if(settingsPane.hidden)return;
  applyUiTheme(data.settings.uiTheme);
  if(draftMainOrder){draftMainOrder=null;arrangeMainNav();}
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
function setupDirectories(saved){
  const roles={projects:'主题工程',originals:'原稿图片',packages:'成品包',archive:'停做作品',drafts:'试作图片'};
  if(!saved){
    $('#workspacePrefs').textContent='请重新启动 WTM 以载入工作区设置。';
    return ()=>{throw new Error('请先重新启动 WTM。');};
  }
  function addRow(role,value=''){
    const row=document.createElement('div'),single=!!roles[role];
    const title=roles[role]||(role==='extras'?'附加图片':'排除目录');
    row.className='workspaceRow';row.dataset.role=role;
    row.innerHTML='<span>'+title+'</span><input type="text" spellcheck="false" aria-label="'+title+
      '" placeholder="未设置"><button class="secondary">选择</button>'+
      (single?'<label><input type="checkbox">忽略</label>':'<button class="removeDir">移除</button>');
    const field=row.querySelector('input'),pick=row.querySelector('.secondary');
    field.value=value;
    if(role==='projects')field.id='workspacePath';
    if(single){
      const ignore=row.querySelector('[type=checkbox]');
      ignore.checked=saved.disabled?.includes(role)||false;
      ignore.onchange=()=>{field.disabled=pick.disabled=ignore.checked;};
      ignore.onchange();
    }else row.querySelector('.removeDir').onclick=()=>row.remove();
    pick.onclick=()=>run(async()=>{const path=await send('pickWorkspace');if(path)field.value=path;});
    $(single?'#workspaceRows':'#'+role+'Rows').append(row);
    return field;
  }
  for(const key of Object.keys(roles))addRow(key,saved[key]);
  for(const key of ['extras','exclude'])for(const value of saved[key]||[])addRow(key,value);
  for(const key of ['previewName','archiveSource'])$('#'+key).value=saved[key]||'';
  for(const button of $$('[data-add-dir]'))button.onclick=()=>addRow(button.dataset.addDir).focus();
  $('#detectDirs').onclick=()=>run(async()=>{
    const root=await send('pickWorkspace');
    if(!root)return;
    const found=await send('detectDirectories',{root});
    let count=0;
    for(const row of $$('#workspaceRows .workspaceRow')){
      const field=row.querySelector('input'),path=found[row.dataset.role];
      if(path&&!field.value.trim()&&!field.disabled){field.value=path;count++;}
    }
    toast(count?'已填入 '+count+' 个目录，请核对后保存。':'没有可自动填入的目录，可逐项选择。');
  });
  return ()=>{
    const dirs={extras:[],exclude:[],disabled:[]};
    for(const row of $$('.workspaceRow')){
      const key=row.dataset.role,field=row.querySelector('input'),value=field.value.trim();
      if(roles[key]){
        if(value)dirs[key]=value;
        if(field.disabled)dirs.disabled.push(key);
      }else if(value)dirs[key].push(value);
    }
    for(const key of ['previewName','archiveSource'])dirs[key]=$('#'+key).value.trim();
    return dirs;
  };
}
function showSettings(){
  if(!data.settings||data.trial||busy||modal.open||big.open||!settingsPane.hidden)return;
  if(!albumView.hidden)leaveAlbum();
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
    <div class="settingsTabs"><button id="generalTab" class="selected">常规</button><button id="themeTab">主题</button><button id="fontTab">字体与字号</button><button id="keyTab">快捷键</button></div>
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
        <div id="workspacePrefs">
          <div class="prefLabel"><strong>工作区</strong><button id="detectDirs">从目录识别…</button></div>
          <small>各项均可留空。勾选「忽略」会保留路径并停用该项。</small>
          <div id="workspaceRows"></div>
          <details id="moreDirs"><summary>图片目录与排除项</summary>
            <div id="extrasRows"></div><button data-add-dir="extras">＋ 添加图片目录</button>
            <div id="excludeRows"></div><button data-add-dir="exclude">＋ 排除文件夹</button>
            <p>附加图片目录只在图片库中展示。排除的文件夹及其子目录不参与收录。</p>
            <label for="previewName">单款预览图子目录</label>
            <input id="previewName" type="text" placeholder="留空不启用图片留存">
            <label for="archiveSource">停做作品的原稿子目录</label>
            <input id="archiveSource" type="text" placeholder="可选">
          </details>
        </div>
      </section>
      <label class="defaultCount">默认候选数<select id="defaultCount">${countOptions}</select></label>
      <section>
        <div class="prefLabel"><label for="resetMainNav">左侧主菜单顺序</label><button id="resetMainNav">全部恢复默认</button></div>
        <small>上下拖动左栏顶部的菜单项即可调整顺序。恢复默认时也会重置制作模式下的菜单项。</small>
      </section>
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
    <div id="themePrefs" hidden>
      <h3 id="themeLabel">管理器主题</h3>
      <p>选择配色即可预览。只改变 WTM 界面，不影响清风输入法和试打室稿纸。</p>
      <div id="themeChoices" role="radiogroup" aria-labelledby="themeLabel">
        ${themeChoice('nord','Nord 浅色')}
        ${themeChoice('green','青绿')}
      </div>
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
  const exe=$('#programPath'), opener=$('#opener'), fontBox=$('#fontPrefs');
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
  $('#resetMainNav').closest('section').hidden=!s.mainDefaults;
  $('#resetMainNav').onclick=()=>{
    draftMainOrder=[...s.mainDefaults];arrangeMainNav();nav.scrollTop=0;
    toast('已预览默认顺序，保存设置后生效');
  };
  const back=$('#exitSettings'), discard=$('#discard');
  back.onclick=discard.onclick=leaveSettings;
  back.focus({preventScroll:true});
  const pick=(op,field)=>run(async()=>{const path=await send(op);if(path)field.value=path;});
  const readDirectories=setupDirectories(s.directories);
  $('#pickApp').onclick=()=>pick('pickProgram',exe);
  $('#pickManager').onclick=()=>pick('pickManager',opener);
  $('#resetManager').onclick=()=>{opener.value='';};
  setupShortcutEditor(s,shortcuts);
  const choices=$('#themeChoices');
  for(const radio of choices.querySelectorAll('input')){
    radio.checked=radio.value===(s.uiTheme||'nord');
    radio.onchange=()=>applyUiTheme(radio.value);
  }
  function tab(name){
    for(const id of ['general','theme','font','key']){
      $('#'+id+'Prefs').hidden=id!==name;
      $('#'+id+'Tab').classList.toggle('selected',id===name);
    }
    $('#prefScroll').scrollTop=0;
  }
  $('#generalTab').onclick=()=>tab('general');
  $('#themeTab').onclick=()=>tab('theme');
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
    const uiTheme=choices.querySelector(':checked').value;
    if(!s.uiTheme&&uiTheme!=='nord')throw new Error('请重新打开 WTM，载入新版后台后再保存主题。');
    const button=$('#saveOptions');button.disabled=true;
    choices.inert=true;
    back.disabled=discard.disabled=true;
    try{
      const next=await send('settings',{creator:enabled,quantity:+$('#defaultCount').value,author:$('#authorName').value,
        ...(enabled?{directories:readDirectories()}:{}),program:exe.value,opener:opener.value,font:prefs,shortcuts,uiTheme,...(draftMainOrder?{mainOrder:draftMainOrder}:{})});
      photoIndexCache=null;clearPaneFrames();albumToken++;collection=null;overview=null;filteredPhotos=[];
      $('#links').replaceChildren();$('#strip').replaceChildren();$('#versions').replaceChildren();
      images.clear();contrast=false;lastDefault=null;
      const modeChanged=creator!==next.settings.creator;
      if(modeChanged){
        tags.clear();q.value='';stage.value='all';scope='all';paneOpen=true;
        $('#paneBody').scrollTop=0;
      }
      leaveSettings();setState(next,modeChanged);lastScan=Date.now();
      toast('设置已保存');
    }finally{choices.inert=button.disabled=back.disabled=discard.disabled=false;}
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
