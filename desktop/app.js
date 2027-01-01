import { $, $$, albumView, big, icon, modal, phrasePage, room, settingsPane, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { connectHost } from './host.js';
import { busy, uiTasks } from './tasks.js';
import { data, initialized, libraryState, paneOpen, q, view } from './library-state.js';
import { dictionaryWorkspace } from './dictionary-workspace.js';
import { dropHint } from './drop-hint.js';
import { cancelPendingExit, guardWindowClose } from './editor-drafts.js';
import { bindGallery, favorite, restoreLibrary, stepTheme } from './gallery.js';
import { cancelGroupDrag, groupDrag, openGroupPhrase } from './group.js';
import { lastScan, refresh, scan } from './library-refresh.js';
import { bindStage, stageWindowImage, stageNativeImage } from './mode.js';
import { navDrag } from './navigation.js';
import { initNavigationHistory } from './navigation-history.js';
import { applyPosition, capturePosition, navigateHistory } from './navigation-position.js';
import { draggingPhoto, hasAlbumPhoto, savedScene, showAlbum } from './photo-library.js';
import { metaDrafts } from './project-drafts.js';
import { showMetadata } from './project-metadata.js';
import { initReader, reading, themeConfig } from './reader.js';
import { onRoomMessage, roomClosing, roomError, roomPending } from './room.js';
import { showDictionaryVersion } from './settings-about.js';
import { routeShortcut } from './shortcuts.js';
import { initThemePreview, themePreview } from './theme-preview.js';
import { onCaptionMessage } from './window-caption.js';
import { workspaceRouter } from './workspace-router.js';

$$('[data-icon]').forEach(el=>el.innerHTML=icon(el.dataset.icon));

const host=connectHost({
  shutdownError(message){
    cancelPendingExit();
    if(!room.hidden)roomError(message);
    else toast(message,true);
  },
  expirePreviews(urls){themePreview.expireThumbnails(urls);}
});
host.onMessage(message=>dictionaryWorkspace.onMessage(message,workspaceRouter,showDictionaryVersion));
host.onMessage(message=>message.toggleSettings?$('#settings').click():onCaptionMessage(message));
host.onMessage(message=>{
  if(message.roomEnded)cancelPendingExit();
  onRoomMessage(message);
});

// 初始化只接通窗口内的操作。所有工作区接好之后才发出首次读取请求。
initNavigationHistory({capture:capturePosition,applyPosition,navigate:navigateHistory});
initReader({refresh,scan,showMetadata,hasAlbumPhoto,showAlbum});
initThemePreview({stageNativeImage,stageWindowImage,savedScene});
bindGallery();
const runShortcut=e=>routeShortcut(e,workspaceRouter.go);
bindStage({favorite,stepTheme,runShortcut});
$('#phrase').onclick=()=>openGroupPhrase(workspaceRouter.go);

window.addEventListener('keydown',e=>{
  if(e.defaultPrevented||e.isComposing||e.keyCode===229||overlayStack.blocking)return;
  if(e.key==='Escape'&&(e.repeat||$(':popover-open')))return;
  if(groupDrag?.active){
    if(e.key==='Escape'){e.preventDefault();cancelGroupDrag();}
    return;
  }
  if(e.target.closest?.('#metaEditor')||modal.open||big.open)return;
  if(workspaceRouter.key(e)||reading.key(e))return;
  if(!navDrag&&!$('#groupDraft')&&runShortcut(e))return;
  if(view==='names'&&e.target.tagName!=='INPUT'&&e.ctrlKey&&e.key.toLowerCase()==='a'){
    e.preventDefault();$('#allNames').checked=true;$('#allNames').onchange();return;
  }
  if(view!=='names'&&paneOpen&&e.target.tagName!=='INPUT'&&e.target.tagName!=='SELECT'&&['ArrowLeft','ArrowRight'].includes(e.key)){
    e.preventDefault();stepTheme(e.key==='ArrowLeft'?-1:1);return;
  }
  if(e.key==='Escape'&&q.value)$('#clear').click();
});
window.addEventListener('focus',()=>{
  if(dictionaryWorkspace.active)return;
  if(!busy&&!phrasePage.hidden&&phrasePage.dataset.nav==='themePlans')$('#pmDetail')?.syncPlan?.();
  if(!room.hidden||roomPending||!$('#phrasePage').hidden||!$('#groupPhrasePane').hidden)return;
  const seconds=data.settings?.autoRefreshSeconds??60;
  if(!seconds||!lastScan||Date.now()-lastScan<seconds*1000)return;
  if(!busy&&dropHint.hidden&&!modal.open&&!big.open&&settingsPane.hidden&&!navDrag&&!groupDrag&&!$('#groupDraft')&&$('#album').hidden&&!reading.active)
    refresh(false,{incremental:true});
});

// 预览版热刷新只接续主题库，正在编辑、试打或阅读时暂缓刷新。
function previewState(){
  if(uiTasks.activeWrites||dictionaryWorkspace.active||roomClosing||draggingPhoto||overlayStack.active||themePreview.capturing)return null;
  if(!room.hidden||roomPending||metaDrafts.size||themeConfig.draftCount||reading.active||!$('#phrasePage').hidden||!$('#groupPhrasePane').hidden)return null;
  if(!initialized||busy||modal.open||big.open||!settingsPane.hidden||!albumView.hidden||navDrag||groupDrag||$('#groupDraft'))return null;
  return {...libraryState.captureLocation(),...libraryState.captureDisplay()};
}
function restoreView(){
  const encoded=document.body.dataset.restore;
  const bytes=Uint8Array.from(atob(encoded),v=>v.charCodeAt(0));
  const old=JSON.parse(new TextDecoder().decode(bytes));
  if(old?.scope)restoreLibrary(old,{keepSelectionIfMissing:true});
}

Object.defineProperty(window,'wtmWindow',{value:Object.freeze({guardWindowClose,previewState})});
refresh().then(restoreView).finally(()=>requestAnimationFrame(()=>{
  host.notify({id:0,op:'ready'});
  dictionaryWorkspace.start(data.settings);
}));
