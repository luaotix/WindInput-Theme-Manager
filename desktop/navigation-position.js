import { $, albumView, big, modal, nav, phrasePage, room, settingsPane } from './dom.js';
import { overlayStack } from './overlays.js';
import { busy } from './tasks.js';
import { byId, initialized, installFilter, libraryState, pane, selected } from './library-state.js';
import { dictionaryWorkspace } from './dictionary-workspace.js';
import { restoreLibrary } from './gallery.js';
import { groupDrag } from './group.js';
import { openStage, renderStage } from './mode.js';
import { navDrag } from './navigation.js';
import { navigationHistory } from './navigation-history.js';
import {
  activePhoto, albumOwner, folderPath, globalAlbum, leaveAlbum, loadAlbum, overview, photoFilter,
  photoQuery, photoView, restoreAlbumPosition, showAlbum, treeBox, wall
} from './photo-library.js';
import { reading } from './reader.js';
import { roomPending } from './room.js';
import { workspaceRouter } from './workspace-router.js';

function pageKind(){
  if(!albumView.hidden)return albumOwner?'album':'global';
  return big.open?'stage':'library';
}
export function capturePosition(){
  const display=libraryState.captureDisplay();
  const record=reading.snapshot();
  const key={kind:pageKind(),...libraryState.captureLocation(),install:installFilter.value,documentName:record?.name};
  if(!albumView.hidden)Object.assign(key,{
    folder:folderPath,category:photoFilter,search:photoQuery.value,photo:activePhoto?.id||null
  });
  // 宽屏阅读会临时替换列表与详情，返回时应使用阅读前的滚动位置。
  if(record?.wide)display.scroll=record.listTop;
  display.right=record?.detailTop??display.right;
  return {...key,identity:JSON.stringify(key),...display,record,
    side:nav.scrollTop,wall:wall.scrollTop,tree:treeBox.scrollTop};
}

export async function applyPosition(position){
  const {kind,record}=position;
  const sameAlbum=overview&&!albumView.hidden&&kind===pageKind()&&position.selected===selected;
  if(!sameAlbum){
    if(!albumView.hidden)leaveAlbum();
    reading.leave();
    if(big.open&&kind!=='stage')big.close();
    restoreLibrary(position,{needsDetails:kind==='album'});
    if(record&&record.key===selected&&reading.available(record)&&!pane.hidden)
      await reading.display({...record});
    if(kind==='stage'){
      if(big.open)renderStage();else openStage();
    }
    if(kind==='global')await globalAlbum();
    if(kind==='album'){
      await loadAlbum(byId.get(selected),true);
      await showAlbum();
    }
  }
  restoreAlbumPosition(position);
}

export async function navigateHistory(delta,move){
  if(overlayStack.blocking)return;
  // 先让当前工作区处理返回和草稿确认，只有真正移动浏览位置时才出栈。
  if(dictionaryWorkspace.active){if(delta<0)await workspaceRouter.back();return;}
  if(photoView.open){photoView.immersive(false);return;}
  if(!initialized||navigationHistory.travelling||busy||(!albumView.hidden&&!overview)||modal.open||roomPending||
     !room.hidden||navDrag||groupDrag||$('#groupDraft'))return;
  if(!phrasePage.hidden||!$('#groupPhrasePane').hidden||!settingsPane.hidden){
    if(delta<0)await workspaceRouter.back();
    return;
  }

  return move(delta);
}
