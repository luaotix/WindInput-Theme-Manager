import { $, big, icon, modal, settingsPane, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { busy, run, uiTasks } from './tasks.js';
import { data, q } from './library-state.js';
import { confirmSettingsDiscard } from './editor-drafts.js';
import { applySavedSettings } from './library-refresh.js';
import { clearMainOrderDraft, closeSortMenu, draftMainOrder, syncSettingsActions } from './navigation.js';
import { leavingProjects } from './project-metadata.js';
import { aboutSettingsMarkup, setupAbout } from './settings-about.js';
import { appearanceSettingsMarkup, applyUiTheme, setupAppearance } from './settings-appearance.js';
import { generalSettingsMarkup, setupGeneralPreferences, setupLaunchPhrase } from './settings-general.js';
import { setupStorage, storageSettingsMarkup } from './settings-storage.js';
import { setupWorkspacePreferences, workspaceSettingsMarkup } from './settings-workspace.js';
import { setupShortcutEditor, shortcutsSettingsMarkup } from './shortcuts.js';
import { UiType } from './typography.js';

export function leaveSettings({saved=false}={}){
  if(settingsPane.hidden)return;
  if(!saved)applyUiTheme(data.settings.uiTheme);
  clearMainOrderDraft(saved);
  settingsPane.hidden=true;
  UiType.release($('#sampleText'));
  delete settingsPane.hasDraft;
  delete settingsPane.selectTab;
  delete settingsPane.fromPhrases;
  settingsPane.replaceChildren();
  $('main').hidden=false;
  $('#settings').setAttribute('aria-expanded','false');
  const previous=settingsPane.returnFocus;
  delete settingsPane.returnFocus;
  (previous?.isConnected&&previous.offsetWidth&&!previous.disabled?previous:q).focus({preventScroll:true});
}
function settingsMarkup(s){
  return `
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
${generalSettingsMarkup(s)}
${workspaceSettingsMarkup(s)}
${appearanceSettingsMarkup()}
${shortcutsSettingsMarkup()}
${storageSettingsMarkup(s)}
${aboutSettingsMarkup(s)}
  </div>
  <div class="actions"><button class="secondary" id="discard">取消</button><button class="primary" id="saveOptions">保存设置</button></div>`;
}

function setupSettingsTabs(s,appearance,storage,go){
  const pages=['general','theme','workspace','key','storage','about'];
  if(s.dictionaryEnabled)pages.push('dictionary');
  async function tab(name){
    for(const id of pages){
      $('#'+id+'Prefs').hidden=id!==name;
      const button=$('#'+id+'Tab');
      button.classList.toggle('selected',id===name);
      button.setAttribute('aria-pressed',String(id===name));
    }
    syncSettingsActions();
    $('#prefScroll').scrollTop=0;
    if(name==='storage')return storage.load();
    if(name==='theme')return appearance.load();
  }
  for(const name of pages)$('#'+name+'Tab').onclick=()=>go('settings',{tab:name});
  tab('general');
  return tab;
}

export function showSettings({fromPhrases},{go,closeSettings}){
  if(!data.settings||busy||modal.open||big.open||!settingsPane.hidden)return;
  settingsPane.returnFocus=document.activeElement===document.body?null:document.activeElement;
  const s=data.settings,shortcuts={...s.shortcuts};
  closeSortMenu();
  $('main').hidden=true;
  $('#settings').setAttribute('aria-expanded','true');
  settingsPane.hidden=false;
  settingsPane.innerHTML=settingsMarkup(s);
  const general=setupGeneralPreferences(s);
  const back=$('#exitSettings'), discard=$('#discard');
  if(fromPhrases){
    back.title='返回主题短语 (Esc)';
    back.setAttribute('aria-label','返回主题短语');
  }
  settingsPane.fromPhrases=fromPhrases;
  back.onclick=discard.onclick=closeSettings;
  back.focus({preventScroll:true});
  const workspace=setupWorkspacePreferences(s);
  setupShortcutEditor(s,shortcuts);
  const appearance=setupAppearance(s);
  const storage=setupStorage(s);
  const launch=setupLaunchPhrase(closeSettings);
  // Loading fonts or storage statistics is not a user edit.
  const settingsValues=()=>JSON.stringify([
    general.draft(),workspace.draft(),appearance.draft(),shortcuts,draftMainOrder||s.mainOrder
  ]);
  const initialValues=settingsValues();
  settingsPane.hasDraft=()=>launch.dirty()||storage.dirty()||settingsValues()!==initialValues;

  const tab=setupSettingsTabs(s,appearance,storage,go);
  settingsPane.selectTab=tab;
  setupAbout();
  if(fromPhrases)$('#launchToggle').click();

  async function saveSettings(){
    if(launch.dirty()){
      await tab('general');
      launch.showDraft();
      return;
    }
    const policies=await storage.readForSave(tab);
    if(!policies)return;
    const display=await appearance.readForSave(tab);
    if(!display)return;
    const projects=await workspace.readForSave(general.creator,tab);
    if(!projects)return;
    const leaving=leavingProjects(general.creator,projects.directories??null);
    if(leaving.labels.length){
      if(!await confirmSettingsDiscard(leaving.labels))return;
    }
    const button=$('#saveOptions');button.disabled=true;
    const unlock=overlayStack.lock(settingsPane);
    try{
      back.disabled=discard.disabled=true;
      const next=await send('settings',{
        ...general.readForSave(),...projects,...policies,...display,shortcuts,
        ...(draftMainOrder?{mainOrder:draftMainOrder}:{})
      });
      leaving.discard();
      applySavedSettings(next);
      if(fromPhrases)uiTasks.afterCurrent(()=>go('themePhrases',{restore:fromPhrases}));
      if(next.previewLimitUnchanged)toast('无法核实缓存占用，预览缓存上限仍为 '+s.previewLimitMB+' MiB。其他设置已保存。',true);
      else if(next.previewTrimPending)toast('设置已保存，部分预览缓存暂时无法清理。',true);
      else toast('设置已保存');
    }finally{unlock();button.disabled=back.disabled=discard.disabled=false;}
  }
  $('#saveOptions').onclick=()=>run(saveSettings);
}
