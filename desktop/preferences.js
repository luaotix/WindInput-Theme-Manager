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
    case 'search':q.focus();q.select();showSearchHistory(q);break;
    case 'refresh':$('#refresh').click();break;
    case 'rename':
      renameGroup(activeGroup());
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
  if(activeGroup())hint($('#heading'),'rename','右键管理分组 · 重命名');
  else $('#heading').removeAttribute('aria-keyshortcuts');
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
  delete settingsPane.hasDraft;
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
  const roles={originals:'原稿素材',drafts:'试作图片',projects:'主题工程',packages:'成品包',archive:'已停做'};
  if(!saved){
    $('#folderPrefs').textContent='请重新启动 WTM 以载入工作区设置。';
    return ()=>{throw new Error('请先重新启动 WTM。');};
  }
  function addRow(role,value=''){
    const row=document.createElement('div'),single=!!roles[role];
    const title=roles[role]||(role==='extras'?'附加图片':'排除目录');
    row.className='workspaceRow';row.dataset.role=role;
    const kind=sourceKinds.get(title);
    if(kind)row.dataset.source=kind;
    row.innerHTML='<span>'+(kind?sourceIcon(kind):'')+title+'</span><input type="text" spellcheck="false" aria-label="'+title+
      '" placeholder="未设置"><button class="secondary">选择</button>'+
      (single?'<label><input type="checkbox">忽略</label>':'<button class="removeDir">移除</button>');
    const field=row.querySelector('input'),pick=row.querySelector('.secondary');
    field.value=value;
    field.onmouseenter=()=>{field.title=field.value;};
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
function setupAbout(){
  const check=$('#checkUpdate'),status=$('#updateStatus'),details=$('#updateDetails');
  for(const button of $$('#aboutPrefs [data-site]')){
    button.onclick=e=>{
      if(e.isTrusted||button.dataset.site==='data')send('aboutLink',{key:button.dataset.site}).catch(err=>toast(err.message,true));
    };
  }
  check.onclick=async e=>{
    if(!e.isTrusted||check.disabled)return;
    check.disabled=true;
    details.hidden=true;status.hidden=false;
    status.textContent='正在向 GitHub 查询最新正式版…';
    try{
      const result=await send('checkUpdate',{version:$('#currentRelease').textContent});
      if(!check.isConnected)return;
      const v=result.version;
      status.textContent=result.state==='new'?'发现新版本 '+v:
        result.state==='stable'?'当前预览版对应的正式版 '+v+' 已发布。':
        '最新正式版为 '+v+'，没有更高版本。';
      details.hidden=false;
      details.querySelector('button').hidden=result.state==='current';
      const notes=details.querySelector('details');
      notes.hidden=!result.notes;notes.open=false;
      notes.querySelector('summary').textContent=v+' 更新说明';
      $('#releaseNotes').textContent=result.notes;
    }catch(err){status.textContent=err.message;}
    finally{check.disabled=false;}
  };
}
function setupStorage(initial){
  const box=$('#storagePrefs'),list=$('#storageList'),total=$('#storageTotal'),status=$('#storageStatus');
  const refresh=$('#storageRefresh'),root=$('#storageRoot');
  const size=bytes=>{
    const unit=Math.min(4,Math.floor(Math.log(Math.max(1,bytes))/Math.log(1024)));
    return +(bytes/1024**unit).toFixed(2)+' '+['B','KB','MB','GB','TB'][unit];
  };
  const describe=g=>g.count+' 个文件 · '+size(g.bytes);
  const mode=$('#activityMode'),limit=$('#activityLimit'),unit=$('#activityUnit'),help=$('#activityHelp');
  const approval=$('#activityConsent'),confirm=$('#activityConfirm');
  let stats=null;
  const drafts={count:100,size:10};
  if(initial.mode!=='forever')drafts[initial.mode]=initial.limit;
  mode.value=initial.mode;
  const changed=()=>mode.value!==initial.mode||(mode.value!=='forever'&&limit.valueAsNumber!==initial.limit);
  function explain(){
    const count=mode.value==='count',permanent=mode.value==='forever';
    limit.hidden=unit.hidden=permanent;
    unit.textContent=count?'条':'MB';
    limit.setAttribute('aria-label',count?'保留条数':'容量上限（MB）');
    help.textContent=permanent?'保留全部执行记录，空间占用会随使用增加。':
      count?'所有方案合计保留最近的记录，超出后从最早的开始清理。':
      '按记录正文的大小计算，不含数据库索引。超出上限时优先清理最早的记录。';
    const excess=stats&&!permanent&&limit.validity.valid&&changed()&&
      (count?stats.count>limit.valueAsNumber:stats.bytes>limit.valueAsNumber*1024**2);
    help.classList.toggle('error',!permanent&&!limit.validity.valid);
    if(!permanent&&!limit.validity.valid)help.textContent=limit.validity.rangeOverflow?'数值过大，请调低上限或选择永久保留。':'请填写大于零的整数。';
    approval.hidden=!excess;confirm.checked=false;
    if(excess)approval.querySelector('span').textContent='确认保存时删除'+(count?'最早的 '+(stats.count-limit.valueAsNumber)+' 条':'超出上限的早期')+'执行记录，删除后无法恢复。';
  }
  mode.onchange=()=>{limit.value=drafts[mode.value]??'';explain();};
  limit.oninput=()=>{drafts[mode.value]=limit.value;explain();};
  mode.onchange();
  function readPolicy(){
    if(!changed())return null;
    if(mode.value!=='forever'&&!limit.validity.valid)return false;
    if(!approval.hidden&&!confirm.checked)return false;
    return mode.value==='forever'?{mode:'forever'}:{mode:mode.value,limit:limit.valueAsNumber,confirmed:!approval.hidden&&confirm.checked};
  }
  let request=0,clearing=false;
  function report(message,error=false){
    status.textContent=message;
    status.classList.toggle('error',error);
    if(message)status.scrollIntoView({block:'nearest'});
  }
  async function load(message='',error=false){
    if(clearing)return;
    const current=++request;
    refresh.disabled=true;
    list.replaceChildren();total.textContent='正在统计…';report('');
    try{
      const usage=await send('activityStorage');
      if(!box.isConnected||request!==current)return;
      if(!stats||stats.count!==usage.count||stats.bytes!==usage.bytes){
        stats=usage;explain();
      }
      $('#activityUsage').textContent=usage.count.toLocaleString('zh-CN')+' 条 · '+size(usage.bytes);
      const info=await send('backupStorage');
      if(!box.isConnected||request!==current)return;
      total.textContent=describe(info);
      root.textContent=info.path;
      const labels={
        Phrases:['用户短语','保留最近 '+info.phrases+' 条'],
        ThemeMetadata:['主题描述与标签','每款主题保留最近 '+info.versions+' 个版本'],
        Uninstalled:['卸载前的主题包','保留 '+info.days+' 天'],
        Overwritten:['覆盖前的主题包','保留 '+info.days+' 天'],
        Other:['数据库迁移与其他备份','单独保留，仅通过文件夹管理']
      };
      list.innerHTML=info.groups.map(g=>{
        const [name,rule]=labels[g.key];
        return `<div class="backupRow" data-kind="${g.key}">
          <div class="backupName"><strong>${name}</strong><small>${rule}</small></div>
          <div class="backupSize">${size(g.bytes)}<small>${g.count} 个文件</small></div>
          <button data-folder title="${esc(g.path)}" aria-label="打开${name}目录" ${g.exists?'':'disabled'}>${icon('folder')}</button>
          ${g.key==='Other'?'<small class="backupKeep">保留</small>':`<button data-clear ${g.token?'':'disabled'} aria-label="清理${name}">清理</button>`}
          ${g.warning?'<small class="backupWarning">部分文件未能清理，请检查文件格式、占用或访问权限。</small>':''}
        </div>`;
      }).join('');
      list.onclick=e=>{
        const row=e.target.closest('.backupRow'),button=e.target.closest('button');
        if(!row||!button||clearing)return;
        const group=info.groups.find(g=>g.key===row.dataset.kind),name=labels[group.key][0];
        if(button.hasAttribute('data-folder')){
          send('openBackupFolder',{key:group.key}).catch(err=>report(err.message,true));
          return;
        }
        if(!button.hasAttribute('data-clear')||!group.token)return;
        list.querySelector('.backupConfirm')?.remove();
        report('');
        const panel=document.createElement('div');
        panel.className='backupConfirm';
        panel.innerHTML=`<span>永久删除「${name}」的全部备份（${describe(group)}）？包括保留期内的文件，清理后无法撤销。</span>
          <button class="secondary" id="cancelClearBackups">取消</button>
          <button class="danger" id="confirmClearBackups">确认清理</button>`;
        row.append(panel);
        const cancel=panel.querySelector('#cancelClearBackups');
        cancel.onclick=()=>{panel.remove();button.focus({preventScroll:true});};
        cancel.focus({preventScroll:true});
        panel.scrollIntoView({block:'nearest'});
        panel.querySelector('#confirmClearBackups').onclick=()=>run(async()=>{
          clearing=true;settingsPane.inert=true;
          let text,failed;
          try{
            const result=await send('clearBackups',{token:group.token});
            failed=result.skipped>0;
            text='已清理 '+result.removed+' 个文件，合计 '+size(result.bytes)+'。'+
              (failed?result.skipped+' 个文件未通过核对或无法删除，已保留。':'');
          }catch(err){text=err.message;failed=true;}
          finally{clearing=false;settingsPane.inert=false;}
          if(box.isConnected)await load(text,failed);
        });
      };
      report(message,error);
    }catch(err){
      if(box.isConnected&&request===current){total.textContent='';report([message,err.message].filter(Boolean).join(' '),true);}
    }finally{if(request===current)refresh.disabled=false;}
  }
  refresh.onclick=()=>load();
  return {load,readPolicy};
}
function showSettings(){
  if(!data.settings||busy||modal.open||big.open||!settingsPane.hidden)return;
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
    <div class="settingsTabs" role="group" aria-label="设置分类">
      <button id="generalTab">常规</button><button id="themeTab">外观</button>
      <button id="workspaceTab">工作区</button><button id="keyTab">快捷键</button>
      <button id="storageTab">存储管理</button><button id="aboutTab">关于</button>
    </div>
  </div>
  <div id="prefScroll">
    <div id="generalPrefs">
      <h3>使用模式</h3>
      <div class="modeChoice">
        <button id="reader">${icon('grid')}<span>浏览模式<small>浏览和管理主题</small></span></button>
        <button id="creator">${icon('work')}<span>制作模式<small>管理工程和素材</small></span></button>
      </div>
      <section class="commonPrefs">
        <h3>常用选项</h3>
        <div class="settingRow">
          <label for="searchLimit">${icon('history')}<span>搜索历史<small id="historyHelp"></small></span></label>
          <select id="searchLimit" aria-describedby="historyHelp">
            <option value="0">关闭并清空</option>
            ${Array.from({length:s.maxSearchLimit},(_,i)=>`<option value="${i+1}">${i+1} 条</option>`).join('')}
          </select>
        </div>
        <div class="settingRow">
          <label for="defaultCount">${icon('keyboard')}默认候选数</label>
          <select id="defaultCount">${countOptions}</select>
        </div>
        <div class="settingRow noticeSetting">
          <label for="planNotices" title="关联短语执行失败时，5 分钟内同类问题只提示一次。执行记录照常保留。">${icon('shuffle')}<span>关联短语失败提示<small>关联短语执行失败时，5 分钟内同类问题只提示一次。执行记录照常保留。</small></span></label>
          <select id="planNotices"><option value="on">开启</option><option value="off" ${s.planNotices===false?'selected':''}>关闭</option></select>
        </div>
        <div class="settingRow" ${s.mainDefaults?'':'hidden'}>
          <div class="settingName" title="拖动左栏菜单即可排序，两个模式共用顺序。">${icon('list')}<span>左侧主菜单顺序<small>拖动左栏菜单即可排序，两个模式共用顺序。</small></span></div>
          <button id="resetMainNav">${icon('undo')}恢复默认</button>
        </div>
      </section>
      <section>
        <h3>程序与文件</h3>
        <div class="settingRow pathSetting">
          <label for="opener">${icon('folder')}文件管理器</label>
          <div class="pathRow"><input id="opener" type="text" placeholder="系统默认" spellcheck="false" value="${esc(s.opener)}"><button id="resetManager" aria-label="恢复系统默认文件管理器" title="恢复系统默认">${icon('undo')}</button><button class="secondary" id="pickManager">选择程序</button></div>
        </div>
        <div class="settingRow pathSetting">
          <label for="programPath">${icon('keyboard')}清风输入法</label>
          <div class="pathRow"><input type="text" id="programPath" title="${esc(s.detected)}" spellcheck="false" placeholder="自动识别正在运行的清风" value="${esc(s.program)}"><button class="secondary" id="pickApp">选择程序</button></div>
        </div>
      </section>
    </div>
    <div id="workspacePrefs" hidden>
      <div id="sourcePanel">
        <h3>制作者</h3>
        <div class="settingRow pathSetting"><label for="authorName">${icon('work')}作者名</label>
          <div class="pathRow"><input type="text" id="authorName" autocomplete="off" placeholder="填写主题中的作者名" maxlength="128" value="${esc(s.author)}"></div>
        </div>
        <section id="folderPrefs">
          <div class="prefLabel"><h3>工作目录</h3><button id="detectDirs">${icon('folder')}从目录识别…</button></div>
          <small>所有目录均可留空。勾选「忽略」会保留路径，暂停收录。</small>
          <div id="workspaceRows"></div>
          <details id="moreDirs"><summary>附加图片与排除目录</summary>
            <p>附加目录仅用于图片库。排除目录及其子目录中的图片不会收录。</p>
            <div id="extrasRows"></div><button data-add-dir="extras">＋ 添加图片目录</button>
            <div id="excludeRows"></div><button data-add-dir="exclude">＋ 排除文件夹</button>
          </details>
          <details><summary>预览图与停做原稿子目录</summary>
            <label class="subPath">单款预览图<input id="previewName" type="text" placeholder="留空不启用图片留存"></label>
            <label class="subPath">停做作品的原稿<input id="archiveSource" type="text" placeholder="可选"></label>
          </details>
        </section>
      </div>
    </div>
    <div id="themePrefs" hidden>
      <h3 id="themeLabel">界面配色</h3>
      <p>选择后即时预览，取消时恢复原配色。</p>
      <div id="themeChoices" role="radiogroup" aria-labelledby="themeLabel">
        ${themeChoice('nord','Nord 浅色')}
        ${themeChoice('green','青绿')}
      </div>
      <div id="fontPrefs">
        <p id="fontLoading">正在读取已安装字体…</p>
        <section id="fontsReady" hidden>
          <h3>界面字体</h3>
          <div class="fontLine"><select id="uiFamily" aria-label="界面字体"></select><label for="uiSize">字号</label><input type="number" id="uiSize" min="12" max="18" aria-label="界面字号" title="12 至 18"> px</div>
          <div id="axisList"></div>
          <div id="sampleText">清风拂过山间 · Wind 123</div>
          <h3>候选窗字体</h3>
          <div class="fontLine"><select id="candidateFont" aria-label="候选字体"></select><label for="points">字号</label><input type="number" id="points" min="10" max="72" aria-label="候选字号" title="字号 10 至 72"></div>
          <label class="axisRow">字重<input type="range" id="weight" min="1" max="950" step="1"><output id="weightValue"></output></label>
          <p>只影响 WTM 内的候选窗预览，不改变清风的日用字体。</p>
          <button id="fontReset">恢复默认字体设置</button>
        </section>
      </div>
    </div>
    <div id="keyPrefs" hidden>
      <div class="prefLabel"><h3>主题库快捷键</h3><button id="keyReset">恢复默认快捷键</button></div>
      <p id="keyHint" role="status"></p>
      <div id="keyList"></div>
      <p>快捷键仅在 WTM 内生效。输入文字时，单个字母和数字仍用于打字。</p>
    </div>
    <div id="storagePrefs" hidden>
      <div id="activityPrefs">
        <div class="activitySetting">
          <h3>主题方案执行记录 <span id="activityUsage"></span></h3>
          <div class="activityControls">
            <select id="activityMode" aria-label="执行记录保留方式">
              <option value="count">按条数</option><option value="size">按容量</option><option value="forever">永久保留</option>
            </select>
            <input id="activityLimit" type="number" required min="1" max="2147483647" step="1" aria-describedby="activityHelp">
            <span id="activityUnit"></span>
          </div>
        </div>
        <p id="activityHelp"></p>
        <label id="activityConsent" hidden><input type="checkbox" id="activityConfirm"><span></span></label>
      </div>
      <div class="prefLabel"><h3>本地备份 <span id="storageTotal"></span></h3>
        <button id="storageRefresh">${icon('refresh')}刷新</button></div>
      <div id="storageRoot"></div>
      <div id="storageList"></div>
      <p id="storageNote">打开主窗口时自动整理过期备份。手动清理会立即生效，无需保存设置。</p>
      <p id="storageStatus" role="status"></p>
    </div>
    <div id="aboutPrefs" hidden>
      <div id="wtmInfo">
        <div class="wtmTitle">
          <img alt="" src="${$('.brand img').src}">
          <strong>{{WTM_NAME}}</strong>
          <div lang="en">{{WTM_EN}} · {{WTM_SHORT}}</div>
        </div>
        <p>为清风输入法打造的主题画廊与管理工具。</p>
        <div class="wtmDivider" aria-hidden="true">
          <svg viewBox="0 0 108 32" fill="none" stroke-linecap="round">
            <path stroke="#248e81" stroke-width="2" d="M5 20C35 -3 68 37 103 12"/>
            <path stroke="#69baa5" stroke-width="1.5" d="M21 23C49 12 67 37 94 22"/>
            <path stroke="#eab35e" stroke-width="2" d="M63 10Q85 16 96 7"/>
          </svg>
        </div>
      </div>
      <div class="settingRow releaseRow">
        <div>当前版本 <strong id="currentRelease">{{WTM_VERSION}}</strong></div>
        <button id="checkUpdate" class="secondary">${icon('refresh')}检查更新</button>
      </div>
      <div id="updateStatus" role="status" hidden></div>
      <div id="updateDetails" hidden>
        <button data-site="latest" hidden>前往下载 ${icon('external')}</button>
        <details><summary>更新说明</summary><div id="releaseNotes"></div></details>
      </div>
      <div class="aboutLinks">
        ${[['github','code','GitHub 项目主页'],['releases','time','版本记录'],['guide','book','使用手册'],['issues','phrase','问题反馈']].map(([key,glyph,title])=>
          `<button data-site="${key}">${icon(glyph)}${title}${icon('external')}</button>`).join('')}
      </div>
      <div class="settingRow"><label for="dataDir">个人数据目录</label>
        <input id="dataDir" type="text" readonly value="${esc(s.dataDir)}" title="${esc(s.dataDir)}">
        <button data-site="data" title="打开个人数据目录" aria-label="打开个人数据目录">${icon('folder')}</button>
      </div>
      <div class="settingRow">开源许可<button data-site="license">LGPL-3.0-only ${icon('external')}</button></div>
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
    $('#workspaceTab').disabled=!enabled;
    $('#workspaceTab').title=enabled?'配置制作目录':'选择制作模式后可配置工作区';
  }
  $('#reader').onclick=()=>mode(false);
  $('#creator').onclick=()=>mode(true);
  mode(enabled);
  $('#defaultCount').value=s.quantity;
  $('#searchLimit').value=s.searchLimit??0;
  const history=$('#searchLimit');
  history.onchange=()=>$('#historyHelp').textContent=+history.value===0?'保存后将清空三个搜索框的记录。':
    +history.value<s.searchLimit?'保存后只保留最近 '+history.value+' 条记录。':'主题库、图片库和试打室分别记录。';
  history.onchange();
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
  const pages=['general','theme','workspace','key','storage','about'];
  const storage=setupStorage(s.activityPolicy||{mode:'count',limit:100});
  // Compare only editable values. Opening a tab can populate font options and
  // storage statistics asynchronously without changing any saved preference.
  const settingsValues=()=>JSON.stringify([
    enabled,$('#defaultCount').value,$('#searchLimit').value,$('#planNotices').value,
    $('#authorName').value,exe.value,opener.value,choices.querySelector(':checked')?.value,
    s.directories?readDirectories():null,prefs,shortcuts,draftMainOrder||s.mainOrder,
    !$('#fontsReady').hidden&&$$('#fontPrefs input[type=number]').some(el=>!el.value||!el.validity.valid)
  ]);
  const initialValues=settingsValues();
  settingsPane.hasDraft=()=>storage.readPolicy()!==null||settingsValues()!==initialValues;
  let loadingFonts=false;
  async function tab(name){
    for(const id of pages){
      $('#'+id+'Prefs').hidden=id!==name;
      const button=$('#'+id+'Tab');
      button.classList.toggle('selected',id===name);
      button.setAttribute('aria-pressed',String(id===name));
    }
    $('#prefScroll').scrollTop=0;
    if(name==='storage')return storage.load();
    if(name!=='theme'||loadingFonts||!$('#fontsReady').hidden)return;
    loadingFonts=true;
    try{
      const inventory=await send('fonts',{includeSaved:true});
      if(fontBox.isConnected){
        fontList=inventory.families||inventory;
        $('#fontLoading').hidden=true;$('#fontsReady').hidden=false;
        setupFonts(prefs,inventory.saved);
      }
    }catch(err){
      if(fontBox.isConnected)$('#fontLoading').textContent='暂时无法读取字体，重新打开外观页可重试。';
    }finally{loadingFonts=false;}
  }
  for(const name of pages)$('#'+name+'Tab').onclick=()=>tab(name);
  tab('general');
  setupAbout();
  $('#saveOptions').onclick=()=>run(async()=>{
    const activityPolicy=storage.readPolicy();
    if(activityPolicy===false){
      if($('#storagePrefs').hidden)await tab('storage');
      $('#activityPrefs').scrollIntoView({block:'nearest'});
      $($('#activityConsent').hidden?'#activityLimit':'#activityConfirm').focus();
      return;
    }
    for(const field of $$('#fontPrefs input[type=number]')){
      if(!$('#fontsReady').hidden&&(!field.value||!field.validity.valid)){
        tab('theme');field.reportValidity();return;
      }
    }
    const uiTheme=choices.querySelector(':checked').value;
    if(!s.uiTheme&&uiTheme!=='nord')throw new Error('请重新打开 WTM，载入新版后台后再保存主题。');
    const button=$('#saveOptions');button.disabled=true;
    choices.inert=true;
    back.disabled=discard.disabled=true;
    try{
      const next=await send('settings',{creator:enabled,quantity:+$('#defaultCount').value,author:$('#authorName').value,
        ...(s.maxSearchLimit?{searchLimit:+$('#searchLimit').value}:{}),
        planNotices:$('#planNotices').value==='on',
        ...(activityPolicy?{activityPolicy}:{}),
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
function setupFonts(f,saved={}){
  const names=Object.keys(fontList).sort((a,b)=>a.localeCompare(b,'zh-CN'));
  const options=[true,false].map(variable=>'<optgroup label="'+(variable?'可变字体':'常规字体')+'">'+
    names.filter(n=>!!fontList[n].length===variable).map(n=>'<option value="'+esc(n)+'">'+esc(n)+'</option>').join('')+'</optgroup>').join('');
  const ui=$('#uiFamily'), cand=$('#candidateFont'), weight=$('#weight');
  function choices(select,name,empty){
    select.innerHTML='<option value="">'+empty+'</option>'+options;
    if(name&&!Object.hasOwn(fontList,name)){
      const caption=Object.hasOwn(saved,name)?name:name+'（未安装）';
      // A numeric option index would put the alias inside the first optgroup.
      select.firstElementChild.after(new Option(caption,name));
    }
    select.value=name;
  }
  const axesFor=name=>Object.hasOwn(fontList,name)?fontList[name]:Object.hasOwn(saved,name)?saved[name]:[];
  choices(ui,f.ui,'系统默认');
  choices(cand,f.candidate,'跟随清风');
  const sample=()=>styleText($('#sampleText'),f);
  function axes(){
    $('#axisList').replaceChildren();
    for(const a of axesFor(f.ui)){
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
    const axis=axesFor(f.candidate).find(a=>a.tag==='wght');
    weight.min=axis?Math.max(1,Math.ceil(axis.min)):100;
    weight.max=axis?Math.min(950,Math.floor(axis.max)):900;
    weight.value=f.weight||400;
    $('#weightValue').textContent=f.weight||'默认';
  }
  ui.onchange=()=>{f.ui=ui.value;f.axes={};axes();};
  cand.onchange=()=>{f.candidate=cand.value;f.weight=0;weightRange();};
  weight.oninput=()=>{$('#weightValue').textContent=weight.value;f.weight=+weight.value;};
  $('#uiSize').value=f.size;$('#points').value=f.points;
  $('#uiSize').oninput=e=>{if(e.target.validity.valid&&e.target.value){f.size=+e.target.value;sample();}};
  $('#points').oninput=e=>{f.points=+e.target.value;};
  $('#fontReset').onclick=()=>{Object.assign(f,{ui:'',size:14,axes:{},candidate:'',points:28,weight:0});setupFonts(f);};
  axes();weightRange();
}
