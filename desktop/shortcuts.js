import { $, icon, toast } from './dom.js';
import { busy } from './tasks.js';
import { activeGroup, creator, data, pane, paneOpen, q, selected, tags } from './library-state.js';
import { openStage } from './mode.js';
import { closeSortMenu, renameGroup } from './navigation.js';
import { metaEditor } from './project-metadata.js';
import { reading } from './reader.js';
import { roomPending } from './room.js';
import { showSearchHistory } from './search-history.js';
import { shortcutAction, shortcutCombo, shortcutLabels } from './shortcut-keys.js';

export function routeShortcut(e,go){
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
      if($('#allPhotos'))go('allPhotos');
      else toast(creator?'请先在工作区启用图片来源。':'图片库仅在制作模式下可用。');
      break;
    case 'rename':
      renameGroup(activeGroup());
      break;
    case 'room':
      if(data.current)go('openRoom');
      else toast('请先连接清风，再打开试打室。');
      break;
  }
  return true;
}

export function shortcutHint(node,id,title=shortcutLabels[id]){
  if(!node)return;
  const key=data.settings.shortcuts[id];
  node.title=title+(key?' ('+key+')':'');
  if(key)node.setAttribute('aria-keyshortcuts',key.replace('Ctrl+','Control+'));
  else node.removeAttribute('aria-keyshortcuts');
}
export function syncShortcutHints(){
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
export function setupShortcutEditor(s,keys){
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

export function shortcutsSettingsMarkup(){
  return `    <div id="keyPrefs" hidden>
      <div class="prefLabel"><h3>主题库快捷键</h3><button id="keyReset">${icon('undo')}全部恢复默认</button></div>
      <p id="keyHint" role="status"></p>
      <div id="keyList"></div>
      <p>快捷键仅在 WTM 内生效。「使用主题」会直接切换到右侧详情中的主题。</p>
    </div>`;
}
