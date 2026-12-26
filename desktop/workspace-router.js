import { $, albumView, nav, phrasePage, room, settingsPane, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { busy } from './tasks.js';
import { data, libraryState } from './library-state.js';
import { dictionaryWorkspace } from './dictionary-workspace.js';
import { editorDraft, editorKey, settingsAndProjectDrafts } from './editor-drafts.js';
import { choose } from './gallery.js';
import { closeGroupPhrase, groupDrag } from './group.js';
import { refreshing } from './library-refresh.js';
import { navDrag, startGroup } from './navigation.js';
import { navigationHistory } from './navigation-history.js';
import { albumKey, globalAlbum, leaveAlbum } from './photo-library.js';
import { leaveThemePhrases, openThemePhrases } from './phrases.js';
import { openThemePlans } from './plans.js';
import { leaveSettings, showSettings } from './preferences.js';
import { leaveRoom, openRoom, roomPending } from './room.js';
import { shortcutAction } from './shortcut-keys.js';

// 所有入口传页面和业务参数。草稿处理或词库退出期间，侧栏可能已重新绘制。
export const workspaceRouter=(()=>{
  function current(){
    if(!room.hidden)return 'openRoom';
    if(dictionaryWorkspace.active)return dictionaryWorkspace.showingSettings?'dictionarySettings':'openDictionary';
    if(!settingsPane.hidden)return 'settings';
    if(!phrasePage.hidden)return phrasePage.dataset.nav;
    if(!albumView.hidden)return 'allPhotos';
    if(!$('#groupPhrasePane').hidden)return 'groupPhrase';
    return 'library';
  }
  function canOpenDictionary(settings){
    const drafts=settingsAndProjectDrafts();
    if(editorDraft.hasChanges())drafts.push('短语或方案');
    if($('#groupDraft'))drafts.push('分组');
    if(!drafts.length)return true;
    const action=settings?'切换到词库设置':'进入词库管理';
    const subject=settings&&drafts.length===1&&drafts[0]==='设置'?'当前设置':drafts.join('、');
    toast(action+'前，请先保存或取消'+subject+'的修改。',true);
    return false;
  }
  function activate(target,options,origin){
    const {scope,tab,fromGroup,restore}=options;
    const fromPhrases=options.capturePhrases?.();
    // 离开页面会露出下面的详情。只有从可见的主题库详情进入才沿用试打目标。
    if(target==='openRoom'&&(origin!=='library'||!$('#paneTitle').getClientRects().length))
      libraryState.clearTrialTarget();
    if(target!=='settings'||settingsPane.hidden)$('#groupRemoval')?.remove();
    if(!phrasePage.hidden)leaveThemePhrases();
    if(!settingsPane.hidden&&target!=='settings')leaveSettings();
    if(!albumView.hidden&&target!=='allPhotos')leaveAlbum();
    closeGroupPhrase();
    switch(target){
      case 'library':
        if(scope==null)return;
        if(origin==='allPhotos')return navigationHistory.withoutRecording(()=>choose(scope));
        return choose(scope);
      case 'newGroup':return startGroup();
      case 'themePhrases':return openThemePhrases(restore,go);
      case 'themePlans':return openThemePlans(fromGroup);
      case 'allPhotos':return globalAlbum();
      case 'openRoom':return openRoom();
      case 'openDictionary':return dictionaryWorkspace.open('browse');
      case 'settings':
        if(settingsPane.hidden)showSettings({fromPhrases},{go,closeSettings});
        if(tab==='dictionary')dictionaryWorkspace.open('settings');
        if(tab)settingsPane.selectTab(tab);
        if(options.focusProgram)$('#programPath')?.focus();
        return;
    }
  }
  // 标题栏把焦点交还网页时可能正好触发自动刷新。等待中若用户已选了另一页，保留后一次选择。
  let lastRequest=0;
  function blocked(request,target,origin){
    return request!==lastRequest||!data.settings||roomPending||!room.hidden||navigationHistory.travelling||
      overlayStack.blocking||$('dialog[open]')||(busy&&!(target==='library'&&origin==='library'));
  }
  async function go(target,options={}){
    const request=++lastRequest;
    if(refreshing&&(target==='openDictionary'||target==='settings'))await refreshing;
    const origin=current();
    if(blocked(request,target,origin))return;
    const dictionaryTab=target==='settings'&&options.tab==='dictionary';
    if(!dictionaryWorkspace.leaving){
      if(origin===target&&target!=='library'&&target!=='settings'&&target!=='allPhotos')return;
      if(dictionaryTab&&dictionaryWorkspace.showingSettings)return;
    }
    const enteringDictionary=target==='openDictionary'||dictionaryTab;
    if(enteringDictionary&&!canOpenDictionary(dictionaryTab))return;
    if(dictionaryWorkspace.active){
      if(!await dictionaryWorkspace.leave()||blocked(request,target,origin))return;
      if(enteringDictionary&&!canOpenDictionary(dictionaryTab))return;
    }
    const proceed=()=>activate(target,options,origin);
    if(!phrasePage.hidden&&editorDraft.guardLeave(proceed,options.prompt))return;
    return proceed();
  }
  function closeSettings(){
    const restore=settingsPane.fromPhrases;
    return go(restore?'themePhrases':'library',{restore});
  }
  function toggleSettings(){
    if(navDrag||groupDrag||$('#groupDraft')||settingsPane.inert)return;
    if(!settingsPane.hidden)return closeSettings();
    return go('settings',{tab:dictionaryWorkspace.active?'dictionary':null});
  }
  function back(){
    if(dictionaryWorkspace.showingSettings)return go('settings',{tab:'general'});
    if(!settingsPane.hidden)return closeSettings();
    return go('library',{prompt:'返回前'});
  }
  // The overlay stack has already handled any local confirmation at capture.
  // Keep global library shortcuts out of the other workspaces.
  function key(e){
    const page=current(),escape=e.key==='Escape';
    if(page==='openRoom'){
      if(escape){e.preventDefault();leaveRoom();}
      return true;
    }
    if(shortcutAction(e)==='settings'){
      e.preventDefault();
      if(!e.repeat)toggleSettings();
      return true;
    }
    switch(page){
      case 'openDictionary':return true;
      case 'dictionarySettings':
      case 'settings':
        if(escape){e.preventDefault();closeSettings();}
        return true;
      case 'themePhrases':
      case 'themePlans':
        editorKey(e);
        return true;
      case 'allPhotos':
        albumKey(e);
        return true;
      case 'groupPhrase':
        if(escape&&!busy){e.preventDefault();closeGroupPhrase();return true;}
        return !!e.target.closest?.('#groupPhrasePane');
      default:return false;
    }
  }
  $('#settings').onclick=toggleSettings;
  nav.addEventListener('click',e=>{
    const item=e.target.closest('[data-scope],#newGroup,[data-new],#themePhrases,#themePlans,#allPhotos,#openRoom,#openDictionary');
    if(!item||e.target.closest('[data-branch]'))return;
    if(item.hasAttribute('data-scope'))go('library',{scope:item.dataset.scope});
    else go(item.hasAttribute('data-new')?'newGroup':item.id);
  });
  return {go,back,key,toggleSettings,closeSettings};
})();
