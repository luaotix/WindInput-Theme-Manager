import { $, phrasePage, settingsPane, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { bridge } from './host.js';
import { busy, uiTasks } from './tasks.js';
import { projectDrafts } from './project-metadata.js';

// Only content that can be saved is a draft. Filters, probes and expanded sections stay local.
// The phrase, plan and linked-phrase forms share a single visible editor.
// Each form owns validation and saving. This guard only decides when leaving is safe.
export const editorDraft=(()=>{
  let current=null;
  function activate(draft){current=draft;}
  function clear(){current=null;}

  phrasePage.addEventListener('focusin',e=>{
    if(current&&e.target.matches('.pmForm input,.pmForm select'))current.focus=e.target;
  });
  function hasChanges(){
    return !!current?.button.isConnected&&current.changed();
  }
  function guardLeave(proceed,leaving='切换前'){
    if($('#pmGuard')){ $('#pmContinue').focus();return true; }
    if(!hasChanges())return false;
    const draft=current,button=draft.button;
    const focus=draft.focus;
    const bar=document.createElement('div');
    bar.id='pmGuard';
    bar.setAttribute('role','group');
    bar.setAttribute('aria-labelledby','pmUnsaved');
    bar.innerHTML='<strong id="pmUnsaved"></strong><div class="actions">'+
      '<button class="secondary" id="pmContinue">继续编辑</button>'+
      '<button id="pmDiscard">放弃修改</button><button id="pmSaveDraft" class="primary"></button></div>';
    const locksBehind=[...phrasePage.children];
    phrasePage.querySelector('.pmHeading').after(bar);
    const save=bar.querySelector('#pmSaveDraft'),stay=bar.querySelector('#pmContinue');
    const release=overlayStack.push({
      element:bar,onEscape:()=>stay.click(),locksBehind,blocking:true,
      returnFocus:()=>focus?.isConnected?focus:button
    });
    function update(){
      save.disabled=button.disabled;
      save.textContent=button.textContent;
      bar.querySelector('#pmUnsaved').textContent=save.disabled?draft.label+'尚未保存，请检查填写内容。':
        leaving+'保存'+draft.label+'的修改吗？';
    }
    // A preview may still be validating an edit. Only its own save button can authorise a write.
    const pending=new MutationObserver(update);
    pending.observe(button,{attributes:true,attributeFilter:['disabled']});
    update();
    function finish(restoreFocus=false){
      pending.disconnect();bar.remove();release(restoreFocus);
    }
    stay.onclick=()=>finish(true);
    bar.querySelector('#pmDiscard').onclick=()=>{
      finish();current=null;
      try{proceed(false);}
      finally{if(!current&&button.isConnected)current=draft;}
    };
    save.onclick=async()=>{
      if(busy||button.disabled||!button.isConnected||current!==draft)return;
      finish();
      if(await button.onclick())proceed(true);
      else if(button.isConnected)draft.focus?.focus({preventScroll:true});
    };
    stay.focus();
    return true;
  }
  function navigate(action,leaving){
    if(!busy&&!guardLeave(action,leaving))action(false);
  }
  return {activate,clear,hasChanges,guardLeave,navigate};
})();

export function settingsAndProjectDrafts(){
  const labels=[];
  if(!settingsPane.hidden&&settingsPane.hasDraft?.())labels.push('设置');
  labels.push(...projectDrafts().labels);
  return labels;
}
export function confirmSettingsDiscard(labels){
  return new Promise(resolve=>confirmDraftDiscard(labels,()=>resolve(true),()=>resolve(false)));
}
// Only the guard that requested native shutdown can be dismissed by a late reply.
export function cancelPendingExit(){
  $('#exitGuard[data-closing] #exitStay')?.click();
}
function confirmDraftDiscard(labels,discardDrafts,keepDrafts=null){
  const host=document.activeElement?.closest('dialog[open]')||$('dialog[open]')||document.body;
  const prior=document.activeElement;
  const locksBehind=[...host.children].filter(el=>el.id!=='toast'&&!el.matches('script,style'));
  const bar=document.createElement('div');
  bar.id='exitGuard';
  bar.setAttribute('role','group');
  bar.setAttribute('aria-labelledby','exitPending');
  bar.innerHTML='<strong id="exitPending"></strong><button class="secondary" id="exitDiscard">放弃并退出</button>'+
    '<button class="primary" id="exitStay">继续编辑</button>';
  host.appendChild(bar);
  bar.querySelector('#exitPending').textContent=labels.join('、')+'尚未保存。';
  const stay=bar.querySelector('#exitStay'),discard=bar.querySelector('#exitDiscard');
  const release=overlayStack.push({
    element:bar,onEscape:()=>stay.click(),returnFocus:prior,locksBehind,blocking:true
  });
  if(keepDrafts){
    discard.textContent='放弃草稿并保存设置';
    stay.textContent='保留草稿';
  }
  function dismiss(){
    bar.remove();
    release(true);
  }
  stay.onclick=()=>{dismiss();keepDrafts?.();};
  discard.onclick=()=>{
    if(keepDrafts)dismiss();
    else bar.dataset.closing='';
    discardDrafts();
  };
  bar.onkeydown=e=>e.stopPropagation();
  stay.focus();
}

// Also called by the native host on a window-close request.
export function guardWindowClose(){
  if($('#exitGuard')){$('#exitStay').focus();return true;}
  const other=settingsAndProjectDrafts();
  const close=()=>bridge.notify({op:'closeEditor'});
  // Read-only refreshes with no draft can go straight to the normal shutdown
  // queue. A write can clear or retain the draft, so inspect it after completion.
  if(uiTasks.activeWrites||uiTasks.activeBatch||(busy&&(editorDraft.hasChanges()||other.length))){
    if(uiTasks.deferClose(()=>{if(!guardWindowClose())close();})){
      toast('正在处理当前操作，完成后将继续退出。');
    }
    return true;
  }
  const finish=()=>{
    const remaining=settingsAndProjectDrafts();
    if(remaining.length)confirmDraftDiscard(remaining,close);
    else close();
  };
  // Closing takes precedence over an earlier navigation prompt.
  $('#pmContinue')?.click();
  if(!phrasePage.hidden&&editorDraft.guardLeave(finish,'退出前'))return true;
  if(!other.length)return false;
  confirmDraftDiscard(other,close);
  return true;
}

export function editorKey(e){
  if(e.key==='Escape'){
    e.preventDefault();
    if(!busy)editorEscape();
  }else if(e.ctrlKey&&e.key.toLowerCase()==='f'){
    e.preventDefault();
    (phrasePage.querySelector('#pmPicker:not([hidden]) #pmFind')||phrasePage.querySelector('#pmSearch'))?.focus();
  }else if(e.key==='F5'){
    e.preventDefault();phrasePage.querySelector('#pmRefresh')?.click();
  }
}

function editorEscape(){
  const field=document.activeElement;
  if(field?.type==='search'&&field.value){
    field.value='';field.dispatchEvent(new Event('input',{bubbles:true}));return;
  }
  const picker=$('#pmAdd[aria-expanded=true]');
  if(picker)return picker.click();
  const section=field?.closest?.('details[open]');
  if(section){section.open=false;section.querySelector('summary')?.focus();return;}
  const search=$('#pmSearch');
  if(search?.value){search.value='';search.dispatchEvent(new Event('input'));}
}
