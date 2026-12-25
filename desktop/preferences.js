// 左右栏独立保存用户指定的宽度。窗口缩小时只约束显示值，不覆盖偏好。
const aside=$('aside'), split=$('#split'), paneSplit=$('#paneSplit');
const minSide=88, railWidth=60, minPane=264, minLibrary=376;
let sidebar=null, paneWidth=0, drag=null;
function initSidebar(prefs,detailWidth){
  if(sidebar)return;
  sidebar={...prefs};
  paneWidth=detailWidth||0;
  paintColumns();
}
function sideLimit(){return Math.max(minSide,Math.min(360,innerWidth-minLibrary-minPane));}
function paneLimit(left){
  // 分隔条位于详情栏内，画廊与详情栏之间不再预扣外边距。
  return Math.max(minPane,Math.min(760,innerWidth-left-minLibrary));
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
  if(dictionaryActive)bridge.postMessage({op:'dictionaryLayout',args:dictionaryBounds()});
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
  search:'搜索主题',refresh:'刷新主题库',useTheme:'使用主题',favorite:'收藏或取消收藏',
  group:'管理主题所属分组',preview:'放大预览',random:'随机查看一款',room:'打开试打室',allPhotos:'打开图片库',
  togglePane:'展开或收起详情栏',toggleTags:'展开或收起标签栏',clearTags:'清除标签筛选',rename:'重命名当前分组',settings:'打开或关闭设置'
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
    case 'useTheme':
    case 'favorite':
    case 'group':
    case 'preview':{
      if(reading.active||!$('#groupPhrasePane').hidden||!metaEditor.hidden||$('#groupRemoval'))break;
      // 空筛选可能仍显示上一款的详情，只对当前结果中高亮的主题操作。
      if(pane.hidden||!paneOpen||$('#gallery article.focused')?.dataset.key!==selected){
        toast('请先在主题库中选择一款主题，打开右侧详情。');
        break;
      }
      if(id==='preview'){openStage();break;}
      const button=$({useTheme:'#useTheme',favorite:'#paneActions [data-do=fav]',group:'#paneActions [data-do=group]'}[id]);
      if(button&&!button.disabled&&button.getClientRects().length)button.click();
      break;
    }
    case 'random':
    case 'togglePane':
    case 'clearTags':
    case 'toggleTags':{
      if(id==='clearTags'&&!tags.size)break;
      const button=$('#'+id);
      if(button&&!button.hidden&&!reading.active&&$('#groupPhrasePane').hidden&&!$('#groupRemoval'))button.click();
      break;
    }
    case 'search':q.focus();q.select();showSearchHistory(q);break;
    case 'refresh':$('#refresh').click();break;
    case 'allPhotos':
      if(!$('#groupPhrasePane').hidden||$('#groupRemoval'))break;
      if($('#allPhotos'))$('#allPhotos').click();
      else toast(creator?'请先在工作区启用图片来源。':'图片库仅在制作模式下可用。');
      break;
    case 'rename':
      renameGroup(activeGroup());
      break;
    case 'room':
      if(data.current)$('#openRoom').click();
      else toast('请先连接清风，再打开试打室。');
      break;
  }
  return true;
}
function shortcutHint(node,id,title=shortcutLabels[id]){
  if(!node)return;
  const key=data.settings.shortcuts[id];
  node.title=title+(key?' ('+key+')':'');
  if(key)node.setAttribute('aria-keyshortcuts',key.replace('Ctrl+','Control+'));
  else node.removeAttribute('aria-keyshortcuts');
}
function syncShortcutHints(){
  const keys=data.settings.shortcuts;
  $('#searchKey').textContent=keys.search;
  shortcutHint(q,'search');
  shortcutHint($('#refresh'),'refresh','重新读取主题列表并重绘当前主题');
  shortcutHint($('#togglePane'),'togglePane');
  shortcutHint($('#nativeImage'),'preview');
  shortcutHint($('#random'),'random','从筛选结果中随机查看一款');
  if(activeGroup())shortcutHint($('#heading'),'rename','右键管理分组 · 重命名');
  else $('#heading').removeAttribute('aria-keyshortcuts');
  shortcutHint($('#openRoom'),'room','试打室 · 使用日用清风，退出后恢复设置');
  shortcutHint($('#allPhotos'),'allPhotos','图片库');
  shortcutHint($('#settings'),'settings','设置');
}
function setupShortcutEditor(s,keys){
  const hint=$('#keyHint'),list=$('#keyList');
  const help='点击键位后按下新快捷键。Esc 取消录入，Delete 清除绑定。';
  function feedback(message,other){
    list.querySelector('.keyConflict')?.classList.remove('keyConflict');
    if(other)list.querySelector('[data-action="'+other+'"]').closest('.keyRow').classList.add('keyConflict');
    hint.classList.toggle('conflict',!!message);
    hint.textContent=message||help;
  }
  function paint(button){
    const id=button.dataset.action,value=keys[id];
    button.nextElementSibling.disabled=value===s.shortcutDefaults[id];
    button.classList.remove('listening');
    button.setAttribute('aria-label',shortcutLabels[id]+'，'+(value||'未设置'));
    button.replaceChildren();
    if(!value)button.textContent='未设置';
    else for(const key of value.split('+')){
      const kbd=document.createElement('kbd');
      kbd.textContent=key;
      button.append(kbd);
    }
    feedback();
  }
  function assign(button,combo,reset=false){
    const id=button.dataset.action;
    const other=combo&&Object.keys(keys).find(k=>k!==id&&keys[k]===combo);
    if(other)return feedback(combo+' 已用于「'+shortcutLabels[other]+'」，'+
      (reset?'请先修改或清除该项，再恢复默认。':'请换一个快捷键。'),other);
    keys[id]=combo;
    paint(button);
  }
  function addBinding(group,id){
    if(!(id in keys))return;
    const label=shortcutLabels[id];
    const row=document.createElement('div'),button=document.createElement('button');
    const actions=document.createElement('div'),reset=document.createElement('button');
    row.className='keyRow';
    actions.className='keyActions';
    button.dataset.action=id;
    reset.className='icon';
    reset.dataset.resetKey=id;
    reset.title='恢复「'+label+'」默认快捷键（'+s.shortcutDefaults[id]+'）';
    reset.setAttribute('aria-label',reset.title);
    reset.innerHTML=icon('undo');
    reset.onclick=()=>assign(button,s.shortcutDefaults[id],true);
    actions.append(button,reset);
    row.append(label,actions);
    group.append(row);
    paint(button);
    button.onclick=()=>{
      feedback();
      button.focus({preventScroll:true});
      button.classList.add('listening');
      button.textContent='请按键……';
    };
    button.onblur=()=>paint(button);
    button.onkeydown=e=>{
      if(!button.classList.contains('listening')||e.key==='Tab')return;
      e.stopPropagation();e.preventDefault();
      if(e.repeat||e.isComposing||e.keyCode===229||['Control','Shift','Alt','Meta'].includes(e.key))return;
      if(e.key==='Escape'){paint(button);return;}
      const clear=['Delete','Backspace'].includes(e.key)&&!e.ctrlKey&&!e.shiftKey&&!e.altKey&&!e.metaKey;
      const combo=shortcutCombo(e);
      if(!clear&&!combo)return feedback('请选择字母、数字、逗号、句号或 F1–F12，可搭配 Ctrl、Alt、Shift。');
      if(s.reservedKeys.includes(combo))return feedback(combo+' 已用于常用操作，请换一个快捷键。');
      assign(button,combo);
    };
  }
  for(const [title,symbol,ids] of [
    ['搜索与筛选','search',['search','refresh','toggleTags','clearTags']],
    ['使用与整理','folder',['useTheme','favorite','group','rename']],
    ['浏览与预览','panel',['preview','random','togglePane']],
    ['页面切换','grid',['room','allPhotos','settings']]
  ]){
    const group=document.createElement('div');
    group.className='keyGroup';
    group.innerHTML='<h4>'+icon(symbol)+title+'</h4>';
    for(const id of ids)addBinding(group,id);
    list.append(group);
  }
  $('#keyReset').onclick=()=>{
    Object.assign(keys,s.shortcutDefaults);
    list.querySelectorAll('[data-action]').forEach(paint);
  };
}

let fontList;
const settingsPane=$('#settingsPane');
function applyUiTheme(theme){
  document.documentElement.dataset.uiTheme=theme||'nord';
  bridge.postMessage({op:'windowTheme',args:{theme:document.documentElement.dataset.uiTheme}});
}
function themeChoice(id,name){
  return `<label>
    <svg aria-hidden="true" viewBox="0 0 320 154" data-ui-theme="${id}">
      <path fill="var(--rail)" d="M0 0h78v154H0z"/>
      <path stroke="var(--line)" d="M78 0v154"/>
      <circle cx="19" cy="21" r="7" fill="var(--focus)"/>
      <rect x="8" y="39" width="62" height="18" rx="2" fill="var(--pale)"/>
      <g stroke-width="5" stroke-linecap="round" fill="none">
        <path stroke="var(--ink)" d="M34 21h24 M94 48h41"/>
        <path stroke="var(--accent)" d="M18 48h31"/>
        <path stroke="var(--muted)" opacity=".55" d="M18 69h39 M18 87h26 M18 105h34"/>
      </g>
      <rect x="91" y="13" width="148" height="17" rx="2" fill="var(--control)" stroke="var(--line)"/>
      <rect x="249" y="13" width="57" height="17" rx="2" fill="var(--accent)"/>
      <rect x="91" y="65" width="102" height="75" rx="3" fill="var(--card)" stroke="var(--focus)" stroke-width="2"/>
      <rect x="204" y="65" width="102" height="75" rx="3" fill="var(--card)" stroke="var(--line)"/>
      <rect x="97" y="71" width="90" height="43" rx="2" fill="var(--pale)"/>
      <rect x="210" y="71" width="90" height="43" rx="2" fill="var(--inset)"/>
      <path stroke="var(--edge-accent)" stroke-linecap="round" stroke-width="12" d="M120 93h44 M233 93h44"/>
      <path stroke="var(--text)" stroke-linecap="round" stroke-width="5" d="M103 126h43 M216 126h35"/>
      ${id==='cartridge'?`<g>
        <rect x="249" y="13" width="57" height="17" rx="2" fill="#ff796b"/>
        <rect x="8" y="39" width="62" height="18" rx="5" fill="var(--focus)"/>
        <path d="M19 48h31" stroke="var(--on-accent)" stroke-width="5" stroke-linecap="round"/>
        <rect x="12" y="64" width="11" height="11" rx="3" fill="#f5b52b"/>
        <rect x="12" y="82" width="11" height="11" rx="3" fill="#22b298"/>
        <rect x="12" y="100" width="11" height="11" rx="3" fill="#ff685b"/>
        <path fill="#97dacb" d="M90 72v-8l6-6h91l7 6v8z"/>
        <path fill="var(--focus)" d="M203 72v-8l6-6h91l7 6v8z"/>
        <rect x="204" y="67" width="102" height="73" rx="6" stroke="var(--focus)" stroke-width="4" fill="none"/>
      </g>`:''}
    </svg>
    <span><input type="radio" name="uiTheme" value="${id}">${name}</span>
  </label>`;
}
function syncSettingsActions(){
  // 查看关于时仍可拖动侧栏入口，出现草稿就要能直接保存或取消。
  $('#settingsPane > .actions').hidden=!!$('#dictionaryPrefs:not([hidden])')||!$('#aboutPrefs').hidden&&!settingsPane.hasDraft();
}
function leaveSettings(){
  if(settingsPane.hidden)return;
  applyUiTheme(data.settings.uiTheme);
  if(draftMainOrder){draftMainOrder=null;arrangeMainNav();}
  settingsPane.hidden=true;
  UiType.release($('#sampleText'));
  delete settingsPane.hasDraft;
  settingsPane.replaceChildren();
  $('main').hidden=false;
  $('#settings').setAttribute('aria-expanded','false');
  const previous=settingsPane.returnFocus;
  delete settingsPane.returnFocus;
  (previous?.isConnected&&previous.offsetWidth&&!previous.disabled?previous:q).focus({preventScroll:true});
}
// 先恢复主题库，再让原来的导航事件处理目标分组、图集或试打室。
nav.addEventListener('click',e=>{
  if(settingsPane.hidden||!e.target.closest('[data-scope],#openRoom,#allPhotos,#newGroup,[data-new]'))return;
  if(busy){e.stopImmediatePropagation();return;}
  leaveSettings();
},true);
// 标题栏与快捷键复用同一个入口，保留短语、方案等页面原有的草稿确认。
async function requestSettings(){
  // 原生按钮将焦点还给网页时，主题库可能刚开始自动刷新。
  if(refreshing)await refreshing;
  if(!data.settings||busy||roomPending||!room.hidden||$('dialog[open]')||settingsPane.inert||
     navDrag||groupDrag||$('#groupDraft')||$('#exitGuard'))return;
  $('#settings').click();
}
function syncCaptionSettings(){
  const button=$('#settings');
  button.disabled=!$('#room').hidden||!!$('dialog[open]')||settingsPane.inert;
  bridge.postMessage({op:'captionSettings',args:{open:!settingsPane.hidden,enabled:!button.disabled,tip:button.title}});
}
const settingsState=new MutationObserver(syncCaptionSettings);
for(const node of [settingsPane,$('#room'),...$$('dialog')])
  settingsState.observe(node,{attributes:true,attributeFilter:['hidden','open','inert']});
settingsState.observe($('#settings'),{attributes:true,attributeFilter:['title','aria-expanded']});
let captionType,captionKey,captionDpi=0;
bridge.addEventListener('message',({data})=>{
  if(data.toggleSettings){requestSettings();return;}
  if(!Number.isInteger(data.captionDpi))return;
  // 使用系统标题栏时，保留侧栏顶部的无障碍入口。
  $('#settings').hidden=data.captionDpi>0;
  if(data.captionDpi===captionDpi)return;
  captionDpi=data.captionDpi;
  if(captionType)syncCaption(captionType);
});
// The title text uses the same shaping engine as the page. Rebuild on type or DPI changes.
async function syncCaption(type){
  captionType=type;
  // WebView zoom and the native window DPI can differ even on one display.
  const dpi=captionDpi,key=JSON.stringify([dpi,devicePixelRatio,type]);
  if(key===captionKey)return;
  captionKey=key;
  const width=Math.round(448*dpi/96),height=Math.round(34*dpi/96);
  if(width>2688||height<1)return;
  const fail=()=>{if(key===captionKey)bridge.postMessage({op:'captionMask',args:{}});};
  try{
    await type.ready;
    if(key!==captionKey)return;
    const canvas=document.createElement('canvas');
    canvas.width=width;canvas.height=height;
    const ctx=canvas.getContext('2d'),text='{{WTM_NAME}}　·　{{WTM_VERSION}}';
    const size=Math.min(height*.62,Math.max(12,type.size-1)*devicePixelRatio);
    const setFont=px=>{ctx.font=type.weights.body+' '+px+'px '+type.face;};
    setFont(size);
    const m=ctx.measureText(text);
    const fit=Math.min(1,(width-10)/m.width,(height-6)/(m.actualBoundingBoxAscent+m.actualBoundingBoxDescent));
    if(fit<1)setFont(size*fit);
    const {actualBoundingBoxAscent:up,actualBoundingBoxDescent:down}=ctx.measureText(text);
    ctx.fillText(text,Math.round(2*dpi/96),Math.round((height+up-down)/2));
    const pixels=ctx.getImageData(0,0,width,height).data;
    const alpha=new Uint8Array(width*height);
    for(let i=0;i<alpha.length;i++)alpha[i]=pixels[i*4+3];
    if(!alpha.some(Boolean))return fail();
    let bytes='';
    for(let i=0;i<alpha.length;i+=8192)bytes+=String.fromCharCode(...alpha.subarray(i,i+8192));
    bridge.postMessage({op:'captionMask',args:{dpi,mask:btoa(bytes)}});
  }catch{fail();}
}
window.addEventListener('resize',()=>{if(captionType)syncCaption(captionType);});
function styleText(node,f,available=data?.settings?.uiAxes,renderName=null){
  const type=UiType.apply(node,UiType.resolve(f,available,renderName));
  if(node===document.documentElement)syncCaption(type);
}
function bindPathPicker(field,button,op,fallback=''){
  field.dataset.pathPicker=op;
  field.onmouseenter=()=>{field.title=field.value||fallback||'';};
  // 资源管理器的「复制文件地址」会给完整路径加上双引号。
  field.oninput=()=>{
    const match=field.value.match(/^\s*"([^"]+)"\s*$/);
    if(match)field.value=match[1];
  };
  button.onclick=()=>run(async()=>{
    const path=await send(op,{current:field.value.trim()||fallback});
    if(path)field.value=path;
  });
}
function setupStageRules(saved){
  const list=$('#stageRows'), error=$('#stageError');
  const rows=()=>[...list.children];
  function sync(){
    error.textContent='';
    $('#stageHelp').hidden=!list.children.length;
    for(const row of rows()){
      row.querySelector('.moveUp').disabled=!row.previousElementSibling;
      row.querySelector('.moveDown').disabled=!row.nextElementSibling;
    }
  }
  function add(rule){
    const row=document.createElement('div');
    row.className='stageRule';
    row.innerHTML='<input type="text" class="stageName" aria-label="阶段名称" maxlength="20" placeholder="阶段名称">'+
      '<input type="text" class="stagePattern" aria-label="版本条件" placeholder="版本条件" spellcheck="false">'+
      '<select aria-label="定稿归类"><option value="draft">未定稿</option><option value="final">已定稿</option></select>'+
      '<select class="stageInk" aria-label="阶段颜色" title="自动时沿用定稿归类的颜色"></select>'+
      '<div><button class="icon moveUp" title="上移">'+icon('up')+'</button>'+
      '<button class="icon moveDown" title="下移">'+icon('down')+'</button>'+
      '<button class="icon removeRule" title="移除阶段">'+icon('trash')+'</button></div>';
    const name=row.querySelector('.stageName'), pattern=row.querySelector('.stagePattern');
    name.value=rule?.name||'';
    pattern.value=rule?.pattern||'';
    const group=row.querySelector('select'), ink=row.querySelector('.stageInk');
    group.value=rule?.final?'final':'draft';
    for(const [id,label] of Object.entries(stageColors)){
      const option=new Option(label,id);
      if(id!=='auto')option.className='stageTint tint-'+id;
      ink.add(option);
    }
    ink.value=rule?.color||'auto';
    const preview=()=>{
      ink.className='stageInk '+(ink.value==='auto'?group.value:'stageTint tint-'+ink.value);
    };
    ink.onchange=group.onchange=preview;
    preview();
    row.querySelector('.moveUp').onclick=()=>{list.insertBefore(row,row.previousElementSibling);sync();};
    row.querySelector('.moveDown').onclick=()=>{row.nextElementSibling.after(row);sync();};
    row.querySelector('.removeRule').onclick=()=>{row.remove();sync();};
    const last=list.lastElementChild;
    if(!rule&&last?.querySelector('.stagePattern').value.trim()==='*')last.before(row);
    else list.append(row);
    if(!rule)name.focus();
  }
  for(const rule of saved||[])add(rule);
  sync();
  $('#addStage').onclick=()=>{add();sync();};
  list.oninput=()=>{error.textContent='';};
  function read(){
    return rows().map(row=>({name:row.querySelector('.stageName').value.trim(),
      pattern:row.querySelector('.stagePattern').value.trim(),final:row.querySelector('select').value==='final',
      color:row.querySelector('.stageInk').value}));
  }
  async function validate(tab){
    const names=new Set(), patterns=new Set(), rules=read();
    for(const [i,{name,pattern}] of rules.entries()){
      const fail=async(field,message)=>{
        if($('#workspacePrefs').hidden)await tab('workspace');
        error.textContent='第 '+(i+1)+' 行'+message;
        list.children[i].querySelector(field).focus();
        error.scrollIntoView({block:'nearest'});
        return false;
      };
      if(!name||names.has(name.toLowerCase()))return fail('.stageName','请填写不重复的阶段名称。');
      if(!/^(?:\*|\d+(?:\.\d+)?\.\*|(?:>=?)?\d+\.\d+(?:\.\d+)?)$/.test(pattern)||
         pattern.match(/\d+/g)?.some(n=>+n>2147483647))return fail('.stagePattern','请按示例填写版本条件。');
      if(patterns.has(pattern))return fail('.stagePattern','版本条件重复。');
      if(pattern==='*'&&i!==rules.length-1)return fail('.stagePattern','请将 * 移到最后。');
      names.add(name.toLowerCase());patterns.add(pattern);
    }
    return true;
  }
  return {read,validate};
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
    if(role==='projects')field.id='workspacePath';
    if(single){
      const ignore=row.querySelector('[type=checkbox]');
      ignore.checked=saved.disabled?.includes(role)||false;
      ignore.onchange=()=>{field.disabled=pick.disabled=ignore.checked;};
      ignore.onchange();
    }else row.querySelector('.removeDir').onclick=()=>row.remove();
    bindPathPicker(field,pick,'pickWorkspace');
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
function showDictionaryVersion(){
  const label=$('#dictionaryVersion');
  if(!label||!dictionaryVersions)return;
  const {workspace,core}=dictionaryVersions;
  label.textContent=workspace===core?'词库管理 · WDM '+workspace:
    'WDM 工作区 '+workspace+' · 核心库 '+core+'（版本不一致）';
}
function setupAbout(){
  const check=$('#checkUpdate'),status=$('#updateStatus'),details=$('#updateDetails');
  showDictionaryVersion();
  $('#wtmInfo').prepend($('#aboutLandscape').content.cloneNode(true));
  for(const button of $$('#aboutPrefs [data-site]')){
    button.onclick=e=>{
      if(e.isTrusted)send('aboutLink',{key:button.dataset.site}).catch(err=>toast(err.message,true));
    };
  }
  check.onclick=async e=>{
    if(!e.isTrusted||check.disabled)return;
    check.disabled=true;
    details.hidden=true;status.hidden=false;status.classList.remove('error');
    status.textContent='正在向 GitHub 查询最新正式版……';
    try{
      const result=await send('checkUpdate',{version:$('#currentRelease').textContent});
      if(!check.isConnected)return;
      const v=result.version;
      status.textContent=result.state==='new'?'发现新版本 '+v:
        result.state==='stable'?'正式版 '+v+' 已发布':'最新正式版为 '+v+'，暂无更新。';
      details.hidden=result.state==='current'&&!result.notes;
      details.querySelector('button').hidden=result.state==='current';
      const notes=details.querySelector('details');
      notes.hidden=!result.notes;notes.open=false;
      $('#releaseNotes').textContent=result.notes;
    }catch(err){status.classList.add('error');status.textContent=err.message;}
    finally{check.disabled=false;}
  };
}
function setupStorage(initial,initialLimit,defaultLimit){
  const box=$('#storagePrefs'),list=$('#storageList'),total=$('#storageTotal'),status=$('#storageStatus');
  const refresh=$('#storageRefresh'),root=$('#storageRoot');
  const dataDir=$('#dataDir'),openData=$('#openDataDir'),dataError=$('#dataDirError');
  dataDir.onfocus=()=>getSelection().selectAllChildren(dataDir);
  dataDir.onblur=()=>{
    const selection=getSelection();
    if(dataDir.contains(selection.anchorNode))selection.removeAllRanges();
  };
  openData.onclick=async e=>{
    if(!e.isTrusted||openData.disabled)return;
    openData.disabled=true;dataError.hidden=true;
    try{await send('aboutLink',{key:'data'});}
    catch(err){dataError.textContent=err.message;dataError.hidden=false;}
    finally{openData.disabled=false;}
  };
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
  const cacheButton=$('#clearPreviews'),cacheConfirm=$('#previewConfirm'),cacheStatus=$('#cacheStatus');
  const cacheLimit=$('#cacheLimit'),consent=$('#cacheConsent'),accept=$('#confirmCacheTrim'),cacheHelp=$('#cacheHelp');
  let cacheBytes=null;
  cacheLimit.value=initialLimit;
  function explainCache(){
    const valid=cacheLimit.validity.valid,mb=cacheLimit.valueAsNumber;
    const excess=valid&&mb<initialLimit&&cacheBytes!==null&&cacheBytes>mb*1024**2;
    cacheHelp.classList.toggle('error',!valid);
    cacheHelp.textContent=valid?`默认 ${defaultLimit} MB。超出上限时，优先清理最久未查看的预览。`:
      cacheLimit.validity.rangeOverflow?'上限过大，请调低数值。':'请填写大于零的整数。';
    consent.hidden=!excess;
    accept.checked=false;
    if(excess)consent.querySelector('span').textContent='确认保存时清理最久未查看的预览，将缓存从 '+size(cacheBytes)+' 降至 '+mb+' MB 以内。清理后可重新生成。';
  }
  cacheLimit.oninput=explainCache;
  explainCache();
  function readCache(){
    const mb=cacheLimit.valueAsNumber;
    if(mb===initialLimit)return null;
    if(!cacheLimit.validity.valid||(!consent.hidden&&!accept.checked))return false;
    return {previewLimitMB:mb,confirmPreviewTrim:!consent.hidden&&accept.checked};
  }
  function cacheUsage(info){
    if(cacheBytes!==info.bytes){cacheBytes=info.bytes;explainCache();}
    $('#cacheUsage').textContent=info.count+' 组 · '+size(info.bytes);
    cacheButton.disabled=!info.count;
  }
  cacheButton.onclick=()=>{
    list.querySelector('.backupConfirm')?.remove();
    cacheConfirm.hidden=false;cacheStatus.textContent='';
    $('#cancelPreviewClear').focus({preventScroll:true});
    cacheConfirm.scrollIntoView({block:'nearest'});
  };
  $('#cancelPreviewClear').onclick=()=>{cacheConfirm.hidden=true;cacheButton.focus({preventScroll:true});};
  $('#confirmPreviewClear').onclick=()=>run(async()=>{
    cacheConfirm.hidden=true;cacheButton.disabled=true;
    try{
      images.clear();loading.clear();sceneCache.clear();
      shownCase='';auxKey='';
      const skipped=await send('clearPreviews',{confirmed:true});
      cacheUsage(await send('previewStorage'));
      cacheStatus.textContent=skipped?skipped+' 组预览无法删除，已保留。':'已清理预览缓存。';
    }catch(err){cacheStatus.textContent=err.message;cacheButton.disabled=false;}
  });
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
    list.replaceChildren();total.textContent='正在统计……';report('');
    try{
      cacheConfirm.hidden=true;
      cacheStatus.textContent='';
      try{
        const info=await send('previewStorage');
        if(!box.isConnected||request!==current)return;
        cacheUsage(info);
      }catch(err){cacheStatus.textContent=err.message;}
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
        ThemeMetadata:['工程配置与文案','每款主题保留最近 '+info.versions+' 个版本'],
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
        cacheConfirm.hidden=true;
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
  return {load,readPolicy,readCache};
}
// Writes here affect WindInput immediately. Keep them independent of the
// settings draft, and only request the list when the row is expanded.
function setupLaunchPhrase(){
  const box=$('#launchSetting'),toggle=$('#launchToggle'),panel=$('#launchEditor'),
    hint=$('#launchHint'),pick=$('#launchTarget'),field=$('#launchCode'),apply=$('#launchApply'),
    form=$('#launchForm'),refresh=$('#launchRefresh'),status=$('#launchStatus'),confirm=$('#launchConfirm');
  let snapshot,entry,loading=false;
  function summary(item){
    const code='<b>'+esc(item?.code||'wtm')+'</b>';
    $('#launchCompact').textContent=(!item?'默认编码 ':!item.current?'其他位置 · ':item.enabled?'编码 ':'已停用 · ')+(item?.code||'wtm');
    hint.innerHTML=item&&!item.current?'编码 '+code+' 指向另一处 WTM，可在这里核对程序位置。':
      item&&!item.enabled?'编码 '+code+' 已在清风中停用。':
      (item?'':'添加后，')+'在清风输入 '+code+'，选中「打开 WTM」即可启动或唤回窗口。';
    toggle.innerHTML=(panel.hidden?(item?'管理短语':'设置短语'):'收起')+icon(panel.hidden?'down':'up');
    toggle.setAttribute('aria-expanded',String(!panel.hidden));
  }
  function report(message='',error=false){
    status.textContent=message;
    status.hidden=!message;
    status.classList.toggle('error',error);
  }
  const original=()=>entry?.code??'wtm';
  const dirty=()=>!!snapshot&&field.value.trim()!==original();
  function sync(){
    const code=field.value.trim();
    const conflict=snapshot.items.some(row=>row!==entry&&row.code===code);
    const error=!/^[A-Za-z]{1,64}$/.test(code)?'编码请填写 1 至 64 个英文字母。':
      conflict?'已有一条「打开 WTM」使用这个编码，请换一个编码。':'';
    field.setAttribute('aria-invalid',String(!!error));
    apply.disabled=!!error||(!dirty()&&entry?.current&&entry.enabled);
    $('#launchUndo').hidden=!dirty();
    $('#launchRemove').hidden=!entry||dirty();
    pick.disabled=dirty();
    refresh.disabled=dirty();
    refresh.title=dirty()?'还原编码后可重新读取':'重新读取清风用户短语';
    summary(entry);
    if(!error&&dirty())hint.innerHTML='写入后，在清风输入 <b>'+esc(code)+'</b>，选中「打开 WTM」即可启动或唤回窗口。';
    report(error,!!error);
  }
  function choose(){
    entry=snapshot.items.find(row=>row.id===pick.value);
    const other=entry&&!entry.current;
    field.value=original();
    $('#launchOld').hidden=!other;
    $('#launchHere').hidden=!other;
    $('#launchOld span').textContent=other?entry.program:'';
    $('#launchPath').textContent=snapshot.program;
    apply.title='启动短语将打开\n'+snapshot.program;
    apply.textContent=!entry?'添加到清风':other?(entry.enabled?'改用当前程序':'改用当前程序并启用'):
      entry.enabled?'保存编码':'启用短语';
    form.hidden=false;confirm.hidden=true;
    sync();
  }
  async function read({focus=false,preferred='',message=''}={}){
    if(loading)return;
    loading=true;refresh.disabled=true;
    snapshot=null;form.hidden=confirm.hidden=true;pick.hidden=true;
    report('正在读取清风用户短语……');
    try{
      const result=await send('launchPhrases');
      if(!box.isConnected)return;
      snapshot=result;
      const {items,add}=snapshot;
      const first=items[0];
      themeCounts.launch=first&&{code:first.code,enabled:first.enabled,current:first.current};
      pick.replaceChildren(...items.map(row=>new Option(row.code+' · '+(row.current?'当前程序':'其他位置')+(row.enabled?'':' · 已停用'),row.id)));
      if(add)pick.add(new Option('为当前程序另建短语',add));
      pick.hidden=pick.options.length<2;
      pick.value=items.find(row=>row.current&&row.code===preferred)?.id||first?.id||add;
      choose();
      if(message)report(message);
      if(!panel.hidden&&!$('#generalPrefs').hidden&&focus&&document.activeElement===toggle){
        field.focus({preventScroll:true});field.select();
        box.scrollIntoView({block:'nearest'});
      }
    }catch(err){
      report([message,'未能读取用户短语，请确认清风正在运行后刷新。',err.message].filter(Boolean).join(' '),true);
    }finally{loading=false;refresh.disabled=dirty();}
  }
  function commit(remove){
    if(!snapshot||busy||(!remove&&apply.disabled)||(remove&&!entry))return;
    const code=field.value.trim(),action=remove?'remove':!entry?'add':entry.current?'save':'rebind';
    const id=entry?.id||snapshot.add;
    run(async()=>{
      settingsPane.inert=true;
      try{
        await send('changeLaunchPhrase',{action,id,code});
        await read({preferred:code,message:remove?'已从清风移除这条启动短语。':'已写入清风，编码 '+code+' 即刻生效。'});
      }catch(err){
        confirm.hidden=true;form.hidden=false;
        sync();
        report(err.message,true);
      }finally{
        settingsPane.inert=false;
        if(box.isConnected&&!panel.hidden){
          (form.hidden?refresh:field).focus({preventScroll:true});
          box.scrollIntoView({block:'nearest'});
        }
      }
    });
  }
  toggle.onclick=()=>{
    if(busy)return;
    panel.hidden=!panel.hidden;
    summary(themeCounts.launch);
    if(!panel.hidden){
      toggle.focus({preventScroll:true});
      if(!dirty())read({focus:true});
      else{sync();field.focus();}
    }else{confirm.hidden=true;form.hidden=!snapshot;toggle.focus({preventScroll:true});}
  };
  field.oninput=sync;
  field.onkeydown=e=>{
    if(e.key==='Enter'&&!e.isComposing&&e.keyCode!==229&&!e.repeat){e.preventDefault();apply.click();}
  };
  pick.onchange=choose;
  refresh.onclick=()=>read();
  apply.onclick=()=>commit(false);
  $('#launchUndo').onclick=()=>{choose();field.focus();field.select();};
  $('#launchRemove').onclick=()=>{
    $('#launchQuestion').textContent='从清风移除编码为「'+entry.code+'」的启动短语？';
    form.hidden=true;confirm.hidden=false;pick.disabled=true;report();
    $('#launchKeep').focus();
  };
  $('#launchKeep').onclick=()=>{
    confirm.hidden=true;form.hidden=false;sync();$('#launchRemove').focus();
  };
  $('#launchDelete').onclick=()=>commit(true);
  box.onkeydown=e=>{
    if(e.key!=='Escape'||e.isComposing||e.keyCode===229)return;
    e.preventDefault();
    if(e.repeat||busy)return;
    if(!confirm.hidden)$('#launchKeep').click();
    else if(dirty())$('#launchUndo').click();
    else if(!panel.hidden)toggle.click();
    else $('#exitSettings').click();
  };
  box.refreshSummary=()=>{if(panel.hidden)summary(themeCounts.launch);};
  box.refreshSummary();
  return {dirty,showDraft(){
    panel.hidden=false;summary(themeCounts.launch);
    if(!confirm.hidden)$('#launchKeep').click();
    report('编码尚未写入清风，请先在这里确认或还原。',true);
    field.focus();box.scrollIntoView({block:'nearest'});
  }};
}
function showSettings(origin){
  if(!data.settings||busy||modal.open||big.open||!settingsPane.hidden)return;
  settingsPane.returnFocus=document.activeElement===document.body?null:document.activeElement;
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
      ${s.dictionaryEnabled?'<button id="dictionaryTab">词库</button>':''}
      <button id="storageTab">存储管理</button><button id="aboutTab">关于</button>
    </div>
  </div>
  <div id="prefScroll">
    ${s.dictionaryEnabled?'<div id="dictionaryPrefs" hidden role="status">正在加载词库设置……</div>':''}
    <div id="generalPrefs">
      <h3>使用模式</h3>
      <div class="modeChoice">
        <button id="reader">${workspaceMark(false)}<span>浏览模式<small>浏览、试打与管理主题</small></span></button>
        <button id="creator">${workspaceMark(true)}<span>制作模式<small>增加工程、素材与版本管理</small></span></button>
      </div>
      <section class="commonPrefs">
        <h3>常用选项</h3>
        <div class="settingRow" id="launchSetting">
          <div class="settingName">${icon('phrase')}<span>快速打开 WTM<small id="launchHint"></small><small id="launchCompact"></small></span></div>
          <button id="launchToggle" aria-controls="launchEditor" aria-describedby="launchHint"></button>
          <div id="launchEditor" hidden>
            <div class="launchOptions">
              <select id="launchTarget" aria-label="选择要管理的启动短语" hidden></select>
              <button id="launchRefresh" title="重新读取清风用户短语" aria-label="重新读取清风用户短语">${icon('refresh')}</button>
            </div>
            <div id="launchForm" hidden>
              <div class="launchLine">
                <label for="launchCode">短语编码</label>
                <input id="launchCode" type="text" maxlength="64" autocomplete="off" spellcheck="false" aria-describedby="launchStatus launchNote">
                <button id="launchApply" class="secondary"></button>
                <button id="launchUndo" hidden>还原</button>
                <button id="launchRemove" hidden>移除</button>
              </div>
              <small class="launchPath" id="launchOld" hidden>原程序<span></span></small>
              <small class="launchPath" id="launchHere" hidden>当前程序<span id="launchPath"></span></small>
              <small id="launchNote">直接写入清风用户短语，无需另存设置。</small>
            </div>
            <div class="launchLine" id="launchConfirm" hidden>
              <span id="launchQuestion"></span>
              <button id="launchKeep" class="secondary">取消</button>
              <button id="launchDelete" class="danger">确认移除</button>
            </div>
            <small id="launchStatus" role="status" hidden></small>
          </div>
        </div>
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
        <div class="settingRow noticeSetting">
          <label for="dictionaryEnabled">${icon('book')}<span>词库管理<small>开启并保存后，主菜单显示词库管理，设置中增加「词库」页。</small></span></label>
          <select id="dictionaryEnabled"><option value="off">关闭</option><option value="on" ${s.dictionaryEnabled?'selected':''}>开启</option></select>
        </div>
        <div class="settingRow" ${s.mainDefaults?'':'hidden'}>
          <div class="settingName" title="拖动左栏菜单即可排序，两个模式共用顺序。">${icon('list')}<span>左侧主菜单顺序<small>拖动左栏菜单即可排序，两个模式共用顺序。</small></span></div>
          <button id="resetMainNav">${icon('undo')}恢复默认</button>
        </div>
      </section>
      <section>
        <div class="prefLabel"><h3>程序与文件</h3><small>可直接拖入 .exe 文件</small></div>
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
        <div class="settingRow" id="unpublishedPrefs">
          <div><label class="pendingLabel" for="unpublishedFrom">待发布标记</label>
            <small>用暖色预览底和名称旁的短条标出达到起始版本、上次检查时市场中没有同名主题的个人作品。</small>
            <small>在「主题更新」中检查更新可刷新市场目录。留空关闭标记。</small>
            <small id="unpublishedError" role="alert" hidden></small>
          </div>
          <label>起始版本<input id="unpublishedFrom" type="text" autocomplete="off" spellcheck="false" placeholder="关闭" maxlength="32"></label>
        </div>
        <section id="stagePrefs">
          <div class="prefLabel"><h3>作品阶段</h3><button id="addStage">＋ 添加阶段</button></div>
          <small>只标记自己的作品，按顺序匹配第一条规则。删除全部规则即可关闭。</small>
          <div id="stageHelp">
            <small>版本条件可填 2.0.0、2.1.*（版本段）、&gt;2.0（高于）、&gt;=2.0（不低于）或 *（其余版本）。</small>
            <div class="stageRule stageHead"><span>阶段名称</span><span>版本条件</span><span>归类</span><span>颜色</span></div>
          </div>
          <div id="stageRows"></div><small id="stageError" role="alert"></small>
        </section>
        <section id="folderPrefs">
          <div class="prefLabel"><h3>工作目录</h3><button id="detectDirs">${icon('folder')}从目录识别……</button></div>
          <small>可直接拖入文件夹，也可留空。勾选「忽略」会保留路径，暂停收录。</small>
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
        ${themeChoice('nord-dark','Nord 深色')}
        ${themeChoice('green','青绿')}
        ${themeChoice('cartridge','彩色机匣')}
      </div>
      <div id="fontPrefs">
        <p id="fontLoading">正在读取已安装字体……</p>
        <section id="fontsReady" hidden>
          <h3>界面字体</h3>
          <div class="fontLine"><select id="uiFamily" aria-label="界面字体"></select><label for="uiSize">字号</label><input type="number" id="uiSize" min="12" max="18" required aria-label="界面字号" title="12 至 18"> px</div>
          <div id="axisList"></div>
          <div id="sampleText" class="uiType">
            <span class="sampleGlyph" aria-hidden="true">清 Aa</span>
            <strong>清风拂过山间</strong>
            <span>湖面泛起涟漪，远山渐入薄雾。</span>
            <span class="sampleMeta">Wind 123 · 主题预览</span>
          </div>
          <h3>候选窗字体</h3>
          <div class="fontLine"><select id="candidateFont" aria-label="候选字体"></select><label for="points">字号</label><input type="number" id="points" min="10" max="72" required aria-label="候选字号" title="字号 10 至 72"></div>
          <div class="axisRow" id="candidateWeight"></div>
          <p>只影响 WTM 内的候选窗预览，不改变清风的日用字体。</p>
          <button id="fontReset">恢复默认字体设置</button>
        </section>
      </div>
    </div>
    <div id="keyPrefs" hidden>
      <div class="prefLabel"><h3>主题库快捷键</h3><button id="keyReset">${icon('undo')}全部恢复默认</button></div>
      <p id="keyHint" role="status"></p>
      <div id="keyList"></div>
      <p>快捷键仅在 WTM 内生效。「使用主题」会直接切换到右侧详情中的主题。</p>
    </div>
    <div id="storagePrefs" hidden>
      <div id="personalData">
        <h3>个人数据目录</h3>
        <bdi id="dataDir" dir="ltr" tabindex="0" title="按 Ctrl+C 复制完整路径">${esc(s.dataDir)}</bdi>
        <p>收藏、分组、主题方案、使用记录和设置保存在这里。</p>
        <button id="openDataDir" class="secondary" aria-label="打开文件夹（个人数据目录）">${icon('folder')}打开文件夹</button>
        <p id="dataDirError" role="alert" hidden></p>
      </div>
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
      <div id="cachePrefs">
        <div class="activitySetting"><h3>预览缓存 <span id="cacheUsage"></span></h3>
          <div class="activityControls">
            <label for="cacheLimit">容量上限</label>
            <input id="cacheLimit" type="number" required min="1" max="2147483647" step="1" aria-label="预览缓存容量上限（MB）" aria-describedby="cacheHelp">
            <span>MB</span>
            <button id="clearPreviews" class="secondary" disabled>清理缓存</button>
          </div>
        </div>
        <p id="cacheHelp"></p>
        <label id="cacheConsent" hidden><input type="checkbox" id="confirmCacheTrim"><span></span></label>
        <div id="previewConfirm" class="backupConfirm" hidden>
          <span>删除全部预览缓存？下次查看时会重新生成，主题和留存图片不受影响。</span>
          <button id="cancelPreviewClear" class="secondary">取消</button>
          <button id="confirmPreviewClear" class="danger">确认清理</button>
        </div>
        <div id="cacheStatus" role="status"></div>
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
          ${$('#productLogo').innerHTML}
          <h3>{{WTM_NAME}}</h3>
          <div lang="en">{{WTM_EN}} · {{WTM_SHORT}}</div>
        </div>
        <p>为清风输入法打造的主题画廊与管理工具。</p>
        ${s.dictionaryEnabled?'<p id="dictionaryVersion">词库管理 · WDM 尚未就绪</p>':''}
      </div>
      <div class="aboutBody">
        <div class="releaseRow">
          <div>当前版本 <strong id="currentRelease">{{WTM_VERSION}}</strong></div>
          <button id="checkUpdate" class="secondary" aria-controls="updateStatus updateDetails">${icon('refresh')}检查更新</button>
        </div>
        <div class="releaseReply">
          <div id="updateStatus" role="status" hidden></div>
          <div id="updateDetails" hidden>
            <button data-site="latest" hidden>前往下载 ${icon('external')}</button>
            <details><summary>更新说明</summary><div id="releaseNotes"></div></details>
          </div>
        </div>
        <div class="aboutLinks">
          ${[['guide','book','使用手册'],['releases','time','版本记录'],['issues','phrase','问题反馈'],['github','code','GitHub 项目主页']].map(([key,glyph,title])=>
            `<button data-site="${key}">${icon(glyph)}<span>${title}${icon('external')}</span></button>`).join('')}
        </div>
        <button data-site="license">开源许可 <span>LGPL-3.0-only</span>${icon('external')}</button>
      </div>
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
  const fromPhrases=origin?.fromPhrases;
  if(fromPhrases){
    back.title='返回主题短语 (Esc)';
    back.setAttribute('aria-label','返回主题短语');
  }
  back.onclick=discard.onclick=()=>{
    if(busy)return;
    leaveSettings();
    if(fromPhrases)openThemePhrases(fromPhrases);
  };
  back.focus({preventScroll:true});
  const readDirectories=setupDirectories(s.directories);
  const stages=setupStageRules(s.stageRules);
  const minimum=$('#unpublishedFrom'), minimumError=$('#unpublishedError');
  minimum.value=s.unpublishedFrom??'1.0.0';
  minimum.oninput=()=>{minimumError.hidden=true;minimum.removeAttribute('aria-invalid');};
  bindPathPicker(exe,$('#pickApp'),'pickProgram',s.detected);
  bindPathPicker(opener,$('#pickManager'),'pickManager');
  $('#resetManager').onclick=()=>{opener.value='';};
  setupShortcutEditor(s,shortcuts);
  const choices=$('#themeChoices');
  for(const radio of choices.querySelectorAll('input')){
    radio.checked=radio.value===(s.uiTheme||'nord');
    radio.onchange=()=>applyUiTheme(radio.value);
  }
  const pages=['general','theme','workspace','key','storage','about'];
  if(s.dictionaryEnabled)pages.push('dictionary');
  const storage=setupStorage(s.activityPolicy||{mode:'count',limit:100},s.previewLimitMB??s.previewDefaultLimitMB,s.previewDefaultLimitMB);
  const launch=setupLaunchPhrase();
  // Compare only editable values. Opening a tab can populate font options and
  // storage statistics asynchronously without changing any saved preference.
  const invalidFontField=()=>!$('#fontsReady').hidden&&$('#fontPrefs input[type=number]:invalid');
  const settingsValues=()=>JSON.stringify([
    enabled,$('#defaultCount').value,$('#searchLimit').value,$('#planNotices').value,$('#dictionaryEnabled').value,
    $('#authorName').value,exe.value,opener.value,choices.querySelector(':checked')?.value,
    s.directories?readDirectories():null,stages.read(),minimum.value.trim(),prefs,shortcuts,draftMainOrder||s.mainOrder,
    !!invalidFontField()
  ]);
  const initialValues=settingsValues();
  settingsPane.hasDraft=()=>launch.dirty()||storage.readPolicy()!==null||storage.readCache()!==null||settingsValues()!==initialValues;
  let loadingFonts=false;
  async function tab(name){
    if(name==='dictionary'){
      await openDictionary(true);
      if(!dictionaryOptions)return;
    }
    for(const id of pages){
      $('#'+id+'Prefs').hidden=id!==name;
      const button=$('#'+id+'Tab');
      button.classList.toggle('selected',id===name);
      button.setAttribute('aria-pressed',String(id===name));
    }
    syncSettingsActions();
    $('#prefScroll').scrollTop=0;
    if(name==='storage')return storage.load();
    if(name!=='theme'||loadingFonts||!$('#fontsReady').hidden)return;
    loadingFonts=true;
    try{
      const inventory=await send('fonts',{includeSaved:true});
      if(fontBox.isConnected){
        fontList=inventory.families||inventory;
        $('#fontLoading').hidden=true;$('#fontsReady').hidden=false;
        setupFonts(prefs,inventory.saved,inventory.renderNames);
      }
    }catch(err){
      if(fontBox.isConnected)$('#fontLoading').textContent='暂时无法读取字体，重新打开外观页可重试。';
    }finally{loadingFonts=false;}
  }
  for(const name of pages)$('#'+name+'Tab').onclick=()=>tab(name);
  tab('general');
  setupAbout();
  if(fromPhrases)$('#launchToggle').click();
  $('#saveOptions').onclick=()=>run(async()=>{
    if(launch.dirty()){
      await tab('general');
      launch.showDraft();
      return;
    }
    const activityPolicy=storage.readPolicy();
    if(activityPolicy===false){
      if($('#storagePrefs').hidden)await tab('storage');
      $('#activityPrefs').scrollIntoView({block:'nearest'});
      $($('#activityConsent').hidden?'#activityLimit':'#activityConfirm').focus();
      return;
    }
    const cachePolicy=storage.readCache();
    if(cachePolicy===false){
      if($('#storagePrefs').hidden)await tab('storage');
      $('#cachePrefs').scrollIntoView({block:'nearest'});
      $($('#cacheConsent').hidden?'#cacheLimit':'#confirmCacheTrim').focus();
      return;
    }
    const field=invalidFontField();
    if(field){
      await tab('theme');field.focus();field.reportValidity();return;
    }
    const uiTheme=choices.querySelector(':checked').value;
    if(!s.uiTheme&&uiTheme!=='nord')throw new Error('请重新打开 WTM，载入新版后台后再保存主题。');
    const unpublishedFrom=minimum.value.trim();
    if(enabled&&unpublishedFrom&&(!/^\d+\.\d+(?:\.\d+)?$/.test(unpublishedFrom)||
        unpublishedFrom.split('.').some(n=>+n>2147483647))){
      await tab('workspace');
      minimumError.textContent='请填写 1.0.0 这样的版本号，或留空关闭。';
      minimumError.hidden=false;minimum.setAttribute('aria-invalid','true');minimum.focus();return;
    }
    if(enabled&&!await stages.validate(tab))return;
    const directories=enabled?readDirectories():null;
    const leaving=leavingProjects(enabled,directories);
    if(leaving.labels.length){
      if(typeof confirmWindowExit!=='function')throw Error('请先保存或取消工程修改。');
      const discardDrafts=await new Promise(resolve=>confirmWindowExit(leaving.labels,()=>resolve(true),()=>resolve(false)));
      if(!discardDrafts)return;
    }
    const button=$('#saveOptions');button.disabled=true;
    choices.inert=true;
    back.disabled=discard.disabled=true;
    try{
      const next=await send('settings',{creator:enabled,quantity:+$('#defaultCount').value,author:$('#authorName').value,
        ...(s.maxSearchLimit?{searchLimit:+$('#searchLimit').value}:{}),
        planNotices:$('#planNotices').value==='on',
        dictionaryEnabled:$('#dictionaryEnabled').value==='on',
        ...(activityPolicy?{activityPolicy}:{}),...(cachePolicy||{}),
        ...(enabled?{directories,stageRules:stages.read(),unpublishedFrom}:{}),program:exe.value,opener:opener.value,font:prefs,shortcuts,uiTheme,...(draftMainOrder?{mainOrder:draftMainOrder}:{})});
      leaving.discard();
      photoIndexCache=null;clearPaneFrames();albumToken++;collection=null;overview=null;filteredPhotos=[];
      $('#links').replaceChildren();$('#strip').replaceChildren();$('#versions').replaceChildren();
      images.clear();loading.clear();sceneCache.clear();contrast=false;lastDefault=null;
      const modeChanged=creator!==next.settings.creator;
      if(modeChanged){
        tags.clear();q.value='';stage.value='all';licenseScope='all';scope='all';paneOpen=true;
        $('#paneBody').scrollTop=0;
      }
      leaveSettings();setState(next,modeChanged);lastScan=Date.now();
      if(fromPhrases&&!afterBusy)afterBusy=()=>openThemePhrases(fromPhrases);
      if(next.previewTrimPending)toast('设置已保存，部分预览缓存暂时无法清理。',true);
      else toast('设置已保存');
    }finally{choices.inert=button.disabled=back.disabled=discard.disabled=false;}
  });
}
function setupFonts(f,saved={},renderNames={}){
  const names=Object.keys(fontList).sort((a,b)=>a.localeCompare(b,'zh-CN'));
  const options=[true,false].map(variable=>'<optgroup label="'+(variable?'可变字体':'常规字体')+'">'+
    names.filter(n=>!!fontList[n].length===variable).map(n=>'<option value="'+esc(n)+'">'+esc(n)+'</option>').join('')+'</optgroup>').join('');
  const ui=$('#uiFamily'), cand=$('#candidateFont');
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
  const sample=()=>{
    const missing=f.ui&&!Object.hasOwn(fontList,f.ui)&&!Object.hasOwn(saved,f.ui);
    styleText($('#sampleText'),f,missing?null:axesFor(f.ui),Object.hasOwn(renderNames,f.ui)?renderNames[f.ui]:null);
  };
  function axes(){
    $('#axisList').replaceChildren();
    for(const a of axesFor(f.ui)){
      const label=document.createElement('div');
      label.className='axisRow';
      const name=({wght:'正文字重',wdth:'字宽',opsz:'光学尺寸',slnt:'倾斜',ital:'斜体'})[a.tag]||a.name;
      const value=Math.max(a.min,Math.min(a.max,f.axes[a.tag]??(a.tag==='wght'?400:a.default)));
      const {range,field}=UiType.slider(label,{...a,name,value},n=>{f.axes[a.tag]=n;sample();});
      $('#axisList').appendChild(label);
      if(a.tag==='opsz'){
        const auto=document.createElement('label'), toggle=document.createElement('input');
        auto.className='opticalAuto';toggle.type='checkbox';
        toggle.checked=!Object.hasOwn(f.axes,'opsz');
        label.classList.add('opticalRow');
        auto.title='光学尺寸跟随字号';toggle.setAttribute('aria-label',auto.title);
        auto.append(toggle,'自动');label.firstChild.after(auto);
        field.placeholder='—';
        function refresh(){
          range.disabled=field.disabled=toggle.checked;
          field.value=toggle.checked?'':f.axes.opsz;
        }
        toggle.onchange=()=>{
          if(toggle.checked)delete f.axes.opsz;
          else f.axes.opsz=+range.value;
          refresh();sample();
        };
        refresh();
      }
    }
    sample();
  }
  function weightRange(){
    const axis=axesFor(f.candidate).find(a=>a.tag==='wght');
    const min=axis?Math.max(1,Math.ceil(axis.min)):100,max=axis?Math.min(950,Math.floor(axis.max)):900;
    const {range,field}=UiType.slider($('#candidateWeight'),{name:'字重',tag:'wght',min,max,
      value:f.weight||null,optional:true},n=>{f.weight=n??0;});
    range.id='weight';field.id='weightValue';
  }
  ui.onchange=()=>{f.ui=ui.value;f.axes={};axes();};
  cand.onchange=()=>{f.candidate=cand.value;f.weight=0;weightRange();};
  $('#uiSize').value=f.size;$('#points').value=f.points;
  $('#uiSize').oninput=e=>{if(e.target.validity.valid&&e.target.value){f.size=+e.target.value;sample();}};
  $('#points').oninput=e=>{f.points=+e.target.value;};
  $('#fontReset').onclick=()=>{Object.assign(f,{ui:'',size:14,axes:{},candidate:'',points:28,weight:0});setupFonts(f,saved,renderNames);};
  axes();weightRange();
}
