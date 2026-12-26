import { $, toast } from './dom.js';
import { send } from './host.js';
import { runRead } from './tasks.js';
import { byId, creator, data, initialized, libraryState, selected, stage } from './library-state.js';
import { navigationHistory } from './navigation-history.js';
import { reading } from './reader.js';
import { refreshThemeCounts } from './theme-counts.js';
import { themePreview } from './theme-preview.js';

// A refresh can originate in any workspace. Apply the snapshot before redrawing its views.
export let lastScan=0;
let libraryView;
export function bindLibraryView({prepareLibrary,renderSnapshot,invalidatePhotoIndex,resetWorkspacePhotos,leaveSettings}){
  libraryView={prepareLibrary,renderSnapshot,invalidatePhotoIndex,resetWorkspacePhotos,leaveSettings};
}

function resetStaleNavigation(previous,next){
  const sourcesChanged=previous.workspace!==next.workspace||previous.creator!==next.creator||
    JSON.stringify(previous.directories)!==JSON.stringify(next.directories);
  const stagesChanged=previous.unpublishedFrom!==next.unpublishedFrom||
    JSON.stringify(previous.stageRules)!==JSON.stringify(next.stageRules);
  if(sourcesChanged)reading.leave();
  if(stagesChanged)stage.value='all';
  if(sourcesChanged||stagesChanged)navigationHistory.reset();
}
export function setState(state,reset=false){
  if(!initialized){
    libraryView.prepareLibrary(state.settings);
    libraryState.initialize(state);
  }else if(data.settings)resetStaleNavigation(data.settings,state.settings);
  libraryState.load(state);
  libraryView.renderSnapshot(state,reset);
}

// Invalidate only after the host saved the settings. A failed save keeps the current workspace intact.
export function applySavedSettings(next){
  themePreview.resetForSettings();
  libraryView.resetWorkspacePhotos();
  const modeChanged=creator!==next.settings.creator;
  if(modeChanged)libraryState.resetForMode();
  libraryView.leaveSettings({saved:true});
  setState(next,modeChanged);
  lastScan=Date.now();
}
export async function scan(reset=false,savedConfig=null){
  const doc=reading.snapshot();
  const state=await send('refresh');
  libraryView.invalidatePhotoIndex();
  themePreview.retainInstalledThumbnails(state);
  lastScan=Date.now();
  setState(state,reset);
  // The saved draft already contains the exact bytes' text. Keep the native
  // editing session (undo, selection, scroll) when refreshing the library.
  if(doc&&reading.active&&doc.key===selected&&!(doc.config&&savedConfig===doc.key))
    await reading.display(doc);
}
export let refreshing=null;
export function refresh(manual=false){
  if(refreshing)return refreshing;
  refreshing=runRead(async()=>{
    $('#refresh').disabled=true;
    try{
      if(manual){
        themePreview.resetForRefresh();
        if(selected&&byId.has(selected))await send('resetPreview',{key:selected});
      }
      await scan();
      refreshThemeCounts();
      if(manual)toast(data.current?'主题库已刷新':data.error||'未能连接清风',!data.current);
    }finally{$('#refresh').disabled=false;}
  }).finally(()=>{refreshing=null;});
  return refreshing;
}
