import {
  $, $$, albumView, big, esc, gallery, modal, phrasePage, room, settingsPane, show, toast
} from './dom.js';
import { overlayStack } from './overlays.js';
import { bridge, send } from './host.js';
import { formatBytes } from './byte-size.js';
import { busy, run, runBatch, runRead } from './tasks.js';
import {
  byId, creator, data, hasUpgrade, installFilter, isUnpublished, libraryState, marketFor, pane, removable,
  selected, unpublishedHint, view
} from './library-state.js';
import { hasLocal, licenseMark, titleOf } from './theme-info.js';
import { dictionaryWorkspace } from './dictionary-workspace.js';
import { dropHint, hideDrop, highlightPath, pathDropField } from './drop-hint.js';
import { groupDrag } from './group.js';
import { groupPath, parentSelector } from './group-model.js';
import { refreshing, scan, setState } from './library-refresh.js';
import { navDrag } from './navigation.js';
import { draggingPhoto } from './photo-library.js';
import { draftKey, metaDrafts } from './project-drafts.js';
import { metaEditor } from './project-metadata.js';
import { reading, themeConfig } from './reader.js';
import { roomPending } from './room.js';
import { themePreview } from './theme-preview.js';

const picks=new Set(),selectAll=$('#allNames');
const verbs={backup:'备份',remove:'卸载',install:'安装',update:'更新'};
const removalHint=()=>data.settings.backupBeforeRemoval===false?'卸载时不备份':'卸载前自动备份';
function prepareUpdates(e,items){
  if(!e.isTrusted||busy||$('#marketCheck').disabled||!data.current)return;
  const keys=items.filter(t=>t&&hasUpgrade(t)).map(t=>t.id);
  if(keys.length)prepareThemes('update',keys);
}
$('#marketUpdate').onclick=e=>prepareUpdates(e,[byId.get(selected)]);
$('#marketUpdateAll').onclick=e=>prepareUpdates(e,data.items);
export function resetBatchSelection(){
  picks.clear();
  installFilter.value='all';
}
export function syncPicks(){
  const pending=$('#removal[data-backup]');
  if(pending&&pending.dataset.backup!==String(data.settings.backupBeforeRemoval!==false))closeRemoval();
  for(const key of picks)if(!byId.has(key))picks.delete(key);
  const project=creator&&hasLocal(data.settings);
  installFilter.querySelector('[value=local]').hidden=!project;
  if(!project&&installFilter.value==='local')installFilter.value='all';
}
export function nameRow(t){
  const pending=isUnpublished(t);
  return '<label class="nameRow'+(pending?' unpublished':'')+'" title="'+esc(t.id)+(pending?'&#10;'+esc(unpublishedHint()):'')+'"><input type="checkbox" data-key="'+esc(t.id)+'" '+
    (picks.has(t.id)?'checked':'')+'><span class="themeText cardTitle'+(pending?' pendingLabel':'')+'">'+esc(titleOf(t))+'</span>'+
    (creator?licenseMark(t,view):'')+(hasUpgrade(t)?'<span class="hasUpgrade" title="可更新至 '+esc(marketFor(t).version)+'">↑ 可更新</span>':'')+'</label>';
}
export function updateBatch(rows=libraryState.matching()){
  const n=rows.filter(t=>picks.has(t.id)).length;
  selectAll.checked=!!n&&n===rows.length;
  selectAll.indeterminate=n>0&&n<rows.length;
  selectAll.disabled=!rows.length;
  const hidden=picks.size-n;
  $('#batchCount').textContent='已选 '+picks.size+(hidden?'（含筛选外 '+hidden+'）':'');
  $('#uncheck').hidden=!picks.size;
  $('#batchGroup').disabled=!picks.size;
  const items=[...picks].map(key=>byId.get(key));
  const can={install:items.some(t=>t.installed===false),backup:items.some(t=>t.installed!==false),remove:items.some(removable)};
  for(const button of $$('[data-batch]')){
    const action=button.dataset.batch;
    button.disabled=!data.current||!can[action];
    button.hidden=action==='install'&&!(creator&&hasLocal(data.settings));
    button.title=!data.current?'请先连接清风':({install:'安装所选未安装作品',backup:'选择文件夹，每款导出一个主题包',remove:'仅卸载未使用的用户主题，'+removalHint()})[action];
  }
}
gallery.addEventListener('change',e=>{
  if(!e.target.matches('.nameRow input'))return;
  const key=e.target.dataset.key;
  if(e.target.checked)picks.add(key);else picks.delete(key);
  updateBatch();
});
selectAll.onchange=()=>{
  for(const input of $$('.nameRow input')){
    input.checked=selectAll.checked;
    if(input.checked)picks.add(input.dataset.key);else picks.delete(input.dataset.key);
  }
  updateBatch();
};
$('#uncheck').onclick=()=>{
  picks.clear();for(const input of $$('.nameRow input'))input.checked=false;
  updateBatch();
};
$('#batchGroup').onclick=()=>{
  const visible=libraryState.matching().filter(t=>picks.has(t.id)).map(t=>t.id);
  const shown=new Set(visible),outside=[...picks].filter(key=>!shown.has(key));
  show('批量加入分组',`
    <form id="groupBatchForm">
      <label for="batchTarget">目标分组</label>
      <select id="batchTarget">
        ${data.groups.length?'<option value="" disabled selected>选择分组</option>':''}
        ${data.groups.map(g=>`<option value="${g.id}">${esc(groupPath(g))}</option>`).join('')}
        <option value="new">＋ 新建分组</option>
      </select>
      <input id="batchName" type="text" maxlength="32" placeholder="输入新分组名称" aria-label="新分组名称">
      ${parentSelector('batchParent')}
      ${outside.length?`<label class="groupRow"><input id="includeOutside" type="checkbox">同时加入筛选外已勾选的 ${outside.length} 款</label>`:''}
      <p class="meta" id="groupSummary" aria-live="polite"></p>
      <div class="actions"><button type="button" class="secondary" id="cancel">取消</button>
        <button class="primary" id="joinGroup" type="submit">加入分组</button></div>
    </form>`);
  const target=$('#batchTarget'),name=$('#batchName'),include=$('#includeOutside'),join=$('#joinGroup');
  const keys=()=>include?.checked?visible.concat(outside):visible;
  function update(){
    const creating=target.value==='new',selected=keys();
    name.hidden=!creating;
    if($('#batchParent'))$('#batchParent').parentElement.hidden=!creating;
    const members=new Set(data.groups.find(g=>g.id===Number(target.value))?.members);
    const skip=selected.filter(key=>members.has(key)).length;
    $('#groupSummary').textContent='已选 '+selected.length+' 款'+(skip?'，其中 '+skip+' 款已在组内，将跳过':'');
    join.disabled=!target.value||selected.length===skip||(creating&&!name.value.trim());
    join.textContent=creating?'新建并加入':'加入分组';
  }
  target.onchange=()=>{update();if(!name.hidden)name.focus();};
  name.oninput=update;
  if(include)include.onchange=update;
  $('#cancel').onclick=()=>modal.close();
  $('#groupBatchForm').onsubmit=e=>{
    e.preventDefault();
    if(join.disabled)return;
    run(async()=>{
      const chosen=keys(),gid=target.value==='new'?null:Number(target.value);
      join.disabled=true;
      try{
        const parent=gid===null?Number($('#batchParent')?.value)||null:null;
        const result=await send('addMembers',{keys:chosen,gid,name:name.value.trim(),parent});
        for(const key of chosen)picks.delete(key);
        modal.close();setState(result.state);
        toast('已加入「'+result.name+'」'+result.added+' 款'+(chosen.length>result.added?'，跳过 '+(chosen.length-result.added)+' 款':''));
      }finally{if(modal.open)update();}
    });
  };
  update();
  (name.hidden?target:name).focus();
};
export function closeReinstall(restoreFocus=false){
  const box=$('#reinstallPanel');
  if(!box)return;
  const token=box.dataset.token;
  box.remove();overlayStack.close(box,restoreFocus);
  if(token)send('discardBatchItems',{tokens:[token]}).catch(()=>{});
}
function reinstallPanel(message,error=false){
  const box=document.createElement('section');
  box.id='reinstallPanel';
  box.innerHTML='<div role="status"></div><div class="row"><button class="secondary" id="cancelReinstall">关闭</button></div>';
  box.firstChild.textContent=message;
  box.classList.toggle('error',error);
  $('#paneActions').append(box);
  const cancel=box.querySelector('#cancelReinstall');
  overlayStack.confirm(box,cancel,()=>$('[data-single=reinstall]'));
  cancel.onclick=()=>closeReinstall(true);
  return box;
}
function prepareReinstall(t){
  return runRead(async()=>{
    const current=()=>byId.get(selected)===t&&!pane.hidden&&!reading.active&&settingsPane.hidden;
    const args={action:'reinstall',keys:[t.id]};
    const project=creator&&t.project?.editable;
    if(project&&(metaDrafts.has(draftKey(t.id))||themeConfig.hasDraft(t))){
      reinstallPanel('请先保存或取消当前工程的编辑，再重装。');
      return;
    }
    if(!project){
      args.files=await send('pickPackages');
      if(!args.files?.length||!current())return;
      if(args.files.length!==1){reinstallPanel('请选择一个同名主题包。',true);return;}
    }
    closeRemoval();
    const batch=await send('prepareThemeBatch',args);
    const entry=batch.entries[0];
    if(!current()){
      if(entry)await send('discardBatchItems',{tokens:[entry.token]});
      return;
    }
    if(!entry){reinstallPanel(batch.skipped[0]?.error||'没有可用的安装来源。',true);return;}
    const version=v=>v?'v'+v:'未标版本';
    const origin=project?'已保存的工程':entry.origin;
    const box=reinstallPanel('确认重装「'+t.id+'」？\n'+origin+' · '+version(entry.previous)+' → '+version(entry.version)+
      '\n先备份并卸载安装版，再安装新内容。');
    box.dataset.token=entry.token;
    box.firstChild.title='原版备份目录\n'+batch.folder;
    const cancel=box.querySelector('#cancelReinstall');
    cancel.textContent='取消';cancel.focus();
    const confirm=document.createElement('button');
    confirm.id='confirmReinstall';confirm.className='primary';confirm.textContent='确认重装';
    cancel.after(confirm);
    confirm.onclick=()=>runBatch(async()=>{
      if(!current()||!box.isConnected)return;
      if(project&&(metaDrafts.has(draftKey(t.id))||themeConfig.hasDraft(t))){
        closeReinstall();reinstallPanel('请先保存或取消当前工程的编辑，再重装。');return;
      }
      delete box.dataset.token;
      cancel.disabled=confirm.disabled=true;
      box.firstChild.textContent='正在重装「'+t.id+'」……';
      let result,error=false;
      try{result=await send('executeBatchItem',{token:entry.token,overwrite:true});}
      catch(err){error=true;result=err.message;}
      themePreview.invalidateTheme(t.id);
      try{await scan();}catch(err){error=true;result+='\n刷新失败。'+err.message;}
      if(selected===t.id&&!pane.hidden&&!reading.active&&settingsPane.hidden){
        closeReinstall();reinstallPanel(result,error);
      }else toast(result,error);
    });
  });
}
export function showThemeActions(t){
  const box=document.createElement('div');
  box.id='themeActions';
  $('#paneActions .space').after(box);
  const add=(action,label,disabled=false,tip='')=>{
    const btn=document.createElement('button');
    btn.textContent=label;btn.dataset.single=action;
    btn.disabled=disabled||!data.current;btn.title=!data.current?'请先连接清风':tip;
    btn.onclick=()=>action==='reinstall'?prepareReinstall(t):prepareThemes(action,[t.id]);
    box.append(btn);
  };
  if(t.installed===false)add('install','安装到清风');
  else{
    add('backup','备份',false,'选择文件夹，导出 .wtheme 主题包');
    if(!t.builtin){
      add('reinstall','重装',!removable(t),t.id===data.current?'请先换用其他主题':
        creator&&t.project?.editable?'从已保存的工程重新安装':'选择同名主题包重新安装');
      add('remove','卸载',!removable(t),t.id===data.current?'请先换用其他主题':removalHint());
    }
  }
}
for(const btn of $$('[data-batch]'))btn.onclick=()=>prepareThemes(btn.dataset.batch,[...picks]);
$('#import').onclick=()=>prepareThemes('install',[]);
// WebView2 也可能把从页面拖出的预览图当成文件。窗口内部用指针事件排序。
window.addEventListener('dragstart',e=>{
  if(e.target.closest('input,textarea'))return;
  e.preventDefault();
  hideDrop();
},true);
const fileDrag=e=>e.dataTransfer?.types.includes('Files');
const canDrop=()=>albumView.hidden&&settingsPane.hidden&&phrasePage.hidden&&$('#groupPhrasePane').hidden&&room.hidden&&
  !roomPending&&!reading.active&&metaEditor.hidden&&!draggingPhoto&&!groupDrag&&!navDrag&&!$('#groupDraft')&&
  !overlayStack.active&&!dictionaryWorkspace.active&&(!busy||!!refreshing)&&!modal.open&&!big.open&&!!data.current;
function pathTarget(e){
  if(settingsPane.hidden||settingsPane.inert||overlayStack.active||dictionaryWorkspace.active||busy||modal.open||big.open)return null;
  return e.target.closest?.('input[data-path-picker]:enabled')||null;
}
for(const type of ['dragenter','dragover'])window.addEventListener(type,e=>{
  if(!fileDrag(e))return;
  e.preventDefault();
  highlightPath(pathTarget(e));
  dropHint.hidden=!canDrop();
  e.dataTransfer.dropEffect=pathDropField||!dropHint.hidden?'copy':'none';
});
window.addEventListener('dragleave',e=>{if(!e.relatedTarget)hideDrop();});
window.addEventListener('blur',hideDrop);
window.addEventListener('dragend',hideDrop);
window.addEventListener('drop',async e=>{
  hideDrop();
  if(!fileDrag(e))return;
  e.preventDefault();
  const files=Array.from(e.dataTransfer.files);
  const field=pathTarget(e);
  if(field){
    if(files.length!==1)return toast('每次只能拖入一个文件夹或程序。',true);
    if(!bridge.canSendFiles)return toast('当前系统无法接收拖放，请点击选择按钮。',true);
    const before=field.value;
    return runRead(async()=>{
      const path=await send('droppedPath',{target:field.dataset.pathPicker},files);
      if(!field.isConnected||field.disabled||field.value!==before)return;
      field.value=path;
      field.focus({preventScroll:true});
      field.setSelectionRange(path.length,path.length);
    });
  }
  if(!canDrop())return;
  if(!files.some(f=>/\.wtheme$/i.test(f.name)))return toast('请拖入 .wtheme 主题包。',true);
  if(!bridge.canSendFiles)return toast('当前系统无法接收拖入的文件，请点击「导入主题」。',true);
  // 拖动文件切回 WTM 时，窗口激活可能已触发自动刷新。
  if(refreshing)await refreshing;
  if(!canDrop())return toast('请确认清风已连接，再拖入主题包。',true);
  prepareThemes('install',[],files);
});
function summaryRows(items,confirm=false){
  return items.map(x=>{
    if(confirm&&x.replace){
      const version=v=>v?'v'+v:'版本未知';
      return '<li class="replaceRow'+(x.market?' updateRow':'')+'"><div><strong>'+esc(x.key)+'</strong><small>'+esc(x.origin)+'</small>'+
        '<small class="conflictNote">'+(x.active?'正在使用':'已安装')+' '+esc(version(x.previous))+' → '+esc(version(x.version))+'</small></div>'+
        '<label><input type="checkbox" data-replace="'+x.token+'"'+(x.market?' checked':'')+'>'+(x.market?'更新':'覆盖')+'</label></li>';
    }
    return '<li><strong>'+esc(x.key)+'</strong><small>'+
      esc(x.error||x.output||[x.version?'v'+x.version:'',x.origin].filter(Boolean).join(' · '))+'</small></li>';
  }).join('');
}
function summaryList(items,issues,confirm=false){
  return '<div class="jobList"><ul>'+summaryRows(items,confirm)+'</ul>'+
    (issues.length?'<p>跳过或未完成 '+issues.length+' 款</p><ul class="issues">'+summaryRows(issues)+'</ul>':'')+'</div>';
}
// 宿主只保留一批待确认的操作，更换任务时一并撤下旧确认。
function closeRemoval(restoreFocus=false){
  const box=$('#removal');
  if(!box)return;
  box.remove();
  overlayStack.close(box,restoreFocus);
  box.discard?.();
}
function confirmRemoval(batch,discard){
  const box=document.createElement('section');
  box.id='removal';
  box.setAttribute('aria-label','卸载主题');
  $('#scroll').after(box);
  const {entries,skipped,folder}=batch,n=entries.length;
  box.dataset.backup=String(!!folder);
  const title=n===1?'卸载「'+esc(entries[0].key)+'」？':n?'卸载 '+n+' 款主题？':'没有可卸载的主题';
  const note=folder?'保留工程、收藏和分组。自动备份失败时跳过该款。':
    '本次不备份，恢复需另备主题包。保留工程、收藏和分组。';
  box.innerHTML=`<div class="removalInfo"><strong>${title}</strong>
    ${n?'<div>'+note+'</div>':''}
    ${n>1||skipped.length?summaryList(n>1?entries:[],skipped):''}
    ${n&&folder?'<details><summary>备份位置</summary><div class="jobPath">'+esc(folder)+'</div></details>':''}</div>
    <div class="removalBar"><button class="secondary" id="cancelRemoval">${n?'取消':'关闭'}</button>
    ${n?'<button class="danger" id="acceptRemoval">'+(folder?'确认卸载':'不备份并卸载')+(n>1?' '+n+' 款':'')+'</button>':''}</div>`;
  const cancel=$('#cancelRemoval');
  box.discard=discard;
  overlayStack.confirm(box,cancel);
  cancel.onclick=()=>closeRemoval(true);
  cancel.focus({preventScroll:true});
  if(!n)return;
  $('#acceptRemoval').onclick=()=>runBatch(async()=>{
    if(!box.isConnected)return;
    overlayStack.close(box);
    delete box.dataset.backup;
    delete box.discard;
    try{await processThemes('remove',batch,box);}
    finally{await discard();}
  });
}
function showRemovalResult(box,done,issues,left){
  const success=!issues.length&&!left;
  const files=done.filter(x=>x.output);
  const summary=success&&done.length===1?'已卸载「'+esc(done[0].key)+'」':
    '已卸载 '+done.length+' 款'+(left?'，已停止，剩余 '+left+' 款未处理':'');
  box.innerHTML=`<div class="removalBar"><strong role="status">${summary}</strong>
    ${files.length?'<button id="removalBackups" aria-expanded="false">查看备份</button>':''}
    <button class="secondary" id="dismissRemoval">关闭</button></div>
    ${issues.length?summaryList([],issues):''}
    ${files.length?'<div id="removalFiles" hidden>'+summaryList(files,[])+'</div>':''}`;
  $('#dismissRemoval').onclick=()=>closeRemoval();
  const backups=$('#removalBackups');
  if(backups)backups.onclick=()=>{
    const files=$('#removalFiles');
    files.hidden=!files.hidden;
    backups.setAttribute('aria-expanded',String(!files.hidden));
  };
  if(success)setTimeout(()=>{
    if(!box.isConnected||backups?.getAttribute('aria-expanded')==='true')return;
    const dismiss=()=>{
      if(box.isConnected&&!box.matches(':hover,:focus-within')&&!box.querySelector('#removalFiles:not([hidden])'))closeRemoval();
    };
    box.addEventListener('pointerleave',dismiss);
    box.addEventListener('focusout',()=>queueMicrotask(dismiss));
    dismiss();
  },4000);
}
function prepareThemes(action,keys,files=null){
  return runRead(async()=>{
    const args={action,keys};
    if(!keys.length){
      if(action!=='install')return;
      args.files=files?await send('droppedPackages',{},files):await send('pickPackages');
      if(!args.files?.length)return;
    }
    if(action==='backup'){
      args.folder=await send('pickBackup');
      if(!args.folder)return;
    }
    closeRemoval();
    closeReinstall();
    const batch=await send('prepareThemeBatch',args);
    const discard=()=>send('discardBatchItems',{tokens:batch.entries.map(x=>x.token)}).catch(()=>{});
    if(action==='remove')return confirmRemoval(batch,discard);
    const n=batch.entries.length,verb=args.files?'导入':verbs[action];
    const conflicts=batch.entries.filter(x=>x.replace).length;
    const updating=action==='update';
    const info={
      update:'确认后从清风主题市场逐款下载，自动备份并覆盖安装。未勾选的主题保留原版，更新不会切换主题。',
      install:conflicts?'已有 '+conflicts+' 款主题。是否覆盖？请勾选要替换的版本，未勾选的保留原版。覆盖前会自动备份。':'安装到清风，保留当前使用的主题。',
      backup:'每款主题保存为一个 .wtheme 文件，同名文件自动另存。'
    }[action];
    show(verb+'主题 · '+n+' 款','<p>'+info+'</p>'+
      (batch.folder?'<p class="jobPath">'+(conflicts?'自动备份到 ':'')+esc(batch.folder)+'</p>':'')+
      summaryList(batch.entries,batch.skipped,true)+
      (updating&&n?'<p id="downloadTotal"></p>':'')+
      '<div class="actions"><div class="space"></div><button id="cancelJob" class="secondary">'+(n?'取消':'关闭')+'</button>'+
      (n?'<button id="acceptJob" class="primary">确认'+verb+' '+n+' 款</button>':'')+'</div>',false);
    $('#cancelJob').onclick=()=>modal.close();
    // The shared dialog can reopen before the previous close event is dispatched.
    const cancelButton=$('#cancelJob');
    const onClosed=()=>{
      if(modal.open&&cancelButton.isConnected)return;
      modal.removeEventListener('close',onClosed);
      discard();
    };
    modal.addEventListener('close',onClosed);
    const chosen=()=>new Set($$('#content [data-replace]:checked').map(el=>el.dataset.replace));
    if(conflicts){
      const update=()=>{
        const selection=chosen(),replace=selection.size, count=n-conflicts+replace, accept=$('#acceptJob');
        accept.disabled=!count;
        if(updating){
          const bytes=batch.entries.reduce((sum,x)=>sum+(selection.has(x.token)?x.bytes:0),0);
          $('#downloadTotal').textContent=bytes?'预计下载 '+formatBytes(bytes,'theme'):'';
          accept.textContent=count?'确认更新 '+count+' 款':'请选择要更新的主题';
          return;
        }
        accept.className=replace?'danger':'primary';
        accept.textContent=!count?'请选择要覆盖的主题':replace===count?'备份并覆盖 '+count+' 款':
          '确认导入 '+count+' 款'+(replace?'（含覆盖 '+replace+' 款）':'');
      };
      for(const el of $$('#content [data-replace]'))el.onchange=update;
      update();
    }
    if(n)$('#acceptJob').onclick=e=>{
      if(updating&&!e.isTrusted)return;
      return runBatch(async()=>{
        const approved=chosen();
        const entries=batch.entries.filter(x=>!x.replace||approved.has(x.token));
        if(!entries.length)return;
        const skipped=batch.skipped.concat(batch.entries.filter(x=>x.replace&&!approved.has(x.token)).map(x=>({key:x.key,error:'保留原版'})));
        modal.removeEventListener('close',onClosed);
        try{await processThemes(action,{...batch,entries,skipped,folder:conflicts&&!approved.size?'':batch.folder});}
        finally{modal.oncancel=null;await discard();}
      });
    };
  });
}
async function processThemes(action,batch,removal=null){
  const verb=verbs[action],done=[],issues=[...batch.skipped];
  let stop=false;
  const total=batch.entries.length;
  const progress='<progress aria-label="'+verb+'进度" max="'+total+'"'+(removal?'':' id="jobProgress" value="0"')+'></progress>';
  const button='<button id="'+(removal?'stopRemoval':'stopJobs')+'" class="secondary">完成当前项后停止</button>';
  if(removal){
    removal.innerHTML='<div class="removalBar"><span role="status"></span>'+button+'</div>'+progress;
  }else{
    show('正在'+verb,'<p id="jobName" role="status"></p>'+progress+
      '<div class="actions"><div class="space"></div>'+button+'</div>',false);
    $('#close').hidden=true;
    modal.oncancel=e=>e.preventDefault();
  }
  const root=removal||$('#content'),status=root.querySelector('[role=status]');
  const bar=root.querySelector('progress'),stopButton=root.querySelector(removal?'#stopRemoval':'#stopJobs');
  stopButton.onclick=()=>{
    stop=true;
    stopButton.disabled=true;
    if(removal)stopButton.textContent='正在停止…';
  };
  for(const [i,x] of batch.entries.entries()){
    if(stop)break;
    if(removal)stopButton.hidden=i===total-1;
    status.textContent=(removal?'正在卸载 ':'')+(removal&&total===1?'':(i+1)+' / '+total+'　')+x.key;
    status.title=x.key;
    try{
      const output=await send('executeBatchItem',{token:x.token,overwrite:!!x.replace});
      done.push({...x,output});
      picks.delete(x.key);
    }catch(err){issues.push({key:x.key,error:err.message});}
    bar.value=i+1;
  }
  const left=total-bar.value;
  if(removal){
    for(const entry of done)themePreview.invalidateTheme(entry.key);
  }else if(action!=='backup')themePreview.afterBatch();
  try{await scan();}catch(err){issues.push({key:'刷新失败',error:err.message});}
  if(removal)return showRemovalResult(removal,done,issues,left);
  show(verb+'结果','<p>成功 '+done.length+' 款'+(left?'，已停止，剩余 '+left+' 款未处理':'')+'</p>'+
    (batch.folder&&(action!=='update'||done.length)?'<p class="jobPath">'+esc(batch.folder)+'</p>':'')+summaryList(done,issues)+
    '<div class="actions"><div class="space"></div><button class="primary" id="jobDone">完成</button></div>',false);
  $('#jobDone').onclick=()=>modal.close();
}
