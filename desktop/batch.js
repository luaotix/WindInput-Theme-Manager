const views=['grid','compact','list','names'];
const picks=new Set(),installFilter=$('#installFilter'),selectAll=$('#allNames');
const verbs={backup:'备份',remove:'卸载',install:'安装',update:'更新'};
let updatingMarket=false;
function prepareUpdates(e,items){
  if(!e.isTrusted||busy||$('#marketCheck').disabled||!data.current)return;
  const keys=items.filter(t=>t&&hasUpgrade(t)).map(t=>t.id);
  if(keys.length)prepareThemes('update',keys);
}
$('#marketUpdate').onclick=e=>prepareUpdates(e,[byId.get(selected)]);
$('#marketUpdateAll').onclick=e=>prepareUpdates(e,data.items);
const removable=t=>t.installed!==false&&!t.builtin&&t.id!==data.current;
function matchesInstall(t){
  return ({all:true,installed:t.installed!==false,local:t.installed===false,removable:removable(t)})[installFilter.value];
}
function syncPicks(){
  for(const key of picks)if(!byId.has(key))picks.delete(key);
  const project=creator&&hasLocal(data.settings);
  installFilter.querySelector('[value=local]').hidden=!project;
  if(!project&&installFilter.value==='local')installFilter.value='all';
}
function changeView(name){
  if(view===name)return;
  view=name;picks.clear();installFilter.value='all';
  render(true);showPane();
  send('view',{value:view}).catch(err=>toast(err.message,true));
}
function nameRow(t){
  const pending=isUnpublished(t);
  return '<label class="nameRow'+(pending?' unpublished':'')+'" title="'+esc(t.id)+(pending?'&#10;'+esc(unpublishedHint()):'')+'"><input type="checkbox" data-key="'+esc(t.id)+'" '+
    (picks.has(t.id)?'checked':'')+'><span class="truncate themeText'+(pending?' pendingLabel':'')+'">'+esc(titleOf(t))+'</span>'+
    (creator?licenseMark(t):'')+(hasUpgrade(t)?'<span class="hasUpgrade" title="可更新至 '+esc(marketFor(t).version)+'">↑ 可更新</span>':'')+'</label>';
}
function updateBatch(rows=matching()){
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
    button.title=!data.current?'请先连接清风':({install:'安装所选未安装作品',backup:'选择文件夹，每款导出一个主题包',remove:'仅卸载未使用的用户主题，卸载前自动备份'})[action];
  }
}
installFilter.onchange=()=>render(true);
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
  const visible=matching().filter(t=>picks.has(t.id)).map(t=>t.id);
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
function closeReinstall(){
  const box=$('#reinstallPanel');
  if(!box)return;
  const token=box.dataset.token;
  box.remove();
  if(token)send('cancelThemes',{tokens:[token]}).catch(()=>{});
}
function reinstallPanel(message,error=false){
  const box=document.createElement('section');
  box.id='reinstallPanel';
  box.innerHTML='<div role="status"></div><div class="row"><button class="secondary" id="cancelReinstall">关闭</button></div>';
  box.firstChild.textContent=message;
  box.classList.toggle('error',error);
  $('#paneActions').append(box);
  $('#cancelReinstall').onclick=()=>{
    closeReinstall();
    $('[data-single=reinstall]')?.focus();
  };
  return box;
}
function prepareReinstall(t){
  return run(async()=>{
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
    const plan=await send('planThemes',args);
    const entry=plan.entries[0];
    if(!current()){
      if(entry)await send('cancelThemes',{tokens:[entry.token]});
      return;
    }
    if(!entry){reinstallPanel(plan.skipped[0]?.error||'没有可用的安装来源。',true);return;}
    const version=v=>v?'v'+v:'未标版本';
    const origin=project?'已保存的工程':entry.origin;
    const box=reinstallPanel('确认重装「'+t.id+'」？\n'+origin+' · '+version(entry.previous)+' → '+version(entry.version)+
      '\n先备份并卸载安装版，再安装新内容。');
    box.dataset.token=entry.token;
    box.firstChild.title='原版备份目录\n'+plan.folder;
    const cancel=$('#cancelReinstall');
    cancel.textContent='取消';cancel.focus();
    const confirm=document.createElement('button');
    confirm.id='confirmReinstall';confirm.className='primary';confirm.textContent='确认重装';
    cancel.after(confirm);
    confirm.onclick=()=>run(async()=>{
      if(!current()||!box.isConnected)return;
      if(project&&(metaDrafts.has(draftKey(t.id))||themeConfig.hasDraft(t))){
        closeReinstall();reinstallPanel('请先保存或取消当前工程的编辑，再重装。');return;
      }
      delete box.dataset.token;
      cancel.disabled=confirm.disabled=true;
      box.firstChild.textContent='正在重装「'+t.id+'」……';
      let result,error=false;
      try{result=await send('runTheme',{token:entry.token,overwrite:true});}
      catch(err){error=true;result=err.message;}
      for(const cache of [images,loading])for(const key of cache.keys())if(JSON.parse(key)[0]===t.id)cache.delete(key);
      for(const key of sceneCache.keys())if(JSON.parse(key)[1]===t.id)sceneCache.delete(key);
      if(selected===t.id)clearPaneFrames();
      try{await scan();}catch(err){error=true;result+='\n刷新失败。'+err.message;}
      if(selected===t.id&&!pane.hidden&&!reading.active&&settingsPane.hidden){
        closeReinstall();reinstallPanel(result,error);
      }else toast(result,error);
    });
  });
}
function showThemeActions(t){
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
      add('remove','卸载',!removable(t),t.id===data.current?'请先换用其他主题':'卸载前自动备份');
    }
  }
}
for(const btn of $$('[data-batch]'))btn.onclick=()=>prepareThemes(btn.dataset.batch,[...picks]);
$('#import').onclick=()=>prepareThemes('install',[]);
const dropHint=$('#dropHint');
// WebView2 也可能把从页面拖出的预览图当成文件。窗口内部用指针事件排序。
window.addEventListener('dragstart',e=>{
  if(e.target.closest('input,textarea'))return;
  e.preventDefault();
  hideDrop();
},true);
const fileDrag=e=>e.dataTransfer?.types.includes('Files');
const canDrop=()=>albumView.hidden&&settingsPane.hidden&&phrasePage.hidden&&$('#groupPhrasePane').hidden&&room.hidden&&
  !roomPending&&!reading.active&&metaEditor.hidden&&!draggingPhoto&&!groupDrag&&!navDrag&&!$('#groupDraft')&&
  !$('#groupRemoval')&&!$('#exitGuard')&&(!busy||!!refreshing)&&!modal.open&&!big.open&&!!data.current;
let pathDropField=null;
function pathTarget(e){
  if(settingsPane.hidden||settingsPane.inert||$('#exitGuard')||busy||modal.open||big.open)return null;
  return e.target.closest?.('input[data-path-picker]:enabled')||null;
}
function highlightPath(field){
  if(field===pathDropField)return;
  pathDropField?.classList.remove('pathDrop');
  pathDropField=field;
  field?.classList.add('pathDrop');
}
function hideDrop(){dropHint.hidden=true;highlightPath(null);}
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
    if(!bridge.postMessageWithAdditionalObjects)return toast('当前系统无法接收拖放，请点击选择按钮。',true);
    const before=field.value;
    return run(async()=>{
      const path=await send('droppedPath',{target:field.dataset.pathPicker},null,files);
      if(!field.isConnected||field.disabled||field.value!==before)return;
      field.value=path;
      field.focus({preventScroll:true});
      field.setSelectionRange(path.length,path.length);
    });
  }
  if(!canDrop())return;
  if(!files.some(f=>/\.wtheme$/i.test(f.name)))return toast('请拖入 .wtheme 主题包。',true);
  if(!bridge.postMessageWithAdditionalObjects)return toast('当前系统无法接收拖入的文件，请点击「导入主题」。',true);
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
function prepareThemes(action,keys,files=null){
  return run(async()=>{
    const args={action,keys};
    if(!keys.length){
      if(action!=='install')return;
      args.files=files?await send('droppedPackages',{},null,files):await send('pickPackages');
      if(!args.files?.length)return;
    }
    if(action==='backup'){
      args.folder=await send('pickBackup');
      if(!args.folder)return;
    }
    const plan=await send('planThemes',args);
    const n=plan.entries.length,verb=args.files?'导入':verbs[action];
    const conflicts=plan.entries.filter(x=>x.replace).length;
    const updating=action==='update';
    const info={
      update:'确认后从清风主题市场逐款下载，自动备份并覆盖安装。未勾选的主题保留原版，更新不会切换主题。',
      install:conflicts?'已有 '+conflicts+' 款主题。是否覆盖？请勾选要替换的版本，未勾选的保留原版。覆盖前会自动备份。':'安装到清风，保留当前使用的主题。',
      backup:'每款主题保存为一个 .wtheme 文件，同名文件自动另存。',
      remove:'只移除清风中的安装副本，保留工程、收藏和分组。每款卸载前自动备份，备份不完整会跳过。'
    }[action];
    show(verb+'主题 · '+n+' 款','<p>'+info+'</p>'+
      (plan.folder?'<p class="jobPath">'+(action==='remove'||conflicts?'自动备份到 ':'')+esc(plan.folder)+'</p>':'')+
      summaryList(plan.entries,plan.skipped,true)+
      (updating&&n?'<p id="downloadTotal"></p>':'')+
      '<div class="actions"><div class="space"></div><button id="cancelJob" class="secondary">'+(n?'取消':'关闭')+'</button>'+
      (n?'<button id="acceptJob" class="'+(action==='remove'?'danger':'primary')+'">确认'+verb+' '+n+' 款</button>':'')+'</div>',false);
    $('#cancelJob').onclick=()=>modal.close();
    const discard=()=>send('cancelThemes',{tokens:plan.entries.map(x=>x.token)}).catch(()=>{});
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
          const bytes=plan.entries.reduce((sum,x)=>sum+(selection.has(x.token)?x.bytes:0),0);
          $('#downloadTotal').textContent=bytes?'预计下载 '+(bytes>=1048576?(bytes/1048576).toFixed(2)+' MiB':Math.ceil(bytes/1024)+' KiB'):'';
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
      return run(async()=>{
        const approved=chosen();
        const entries=plan.entries.filter(x=>!x.replace||approved.has(x.token));
        if(!entries.length)return;
        const skipped=plan.skipped.concat(plan.entries.filter(x=>x.replace&&!approved.has(x.token)).map(x=>({key:x.key,error:'保留原版'})));
        modal.removeEventListener('close',onClosed);
        updatingMarket=updating;
        try{await processThemes(action,{...plan,entries,skipped,folder:conflicts&&!approved.size?'':plan.folder});}
        finally{updatingMarket=false;modal.oncancel=null;discard();}
      });
    };
  });
}
async function processThemes(action,plan){
  const verb=verbs[action],done=[],issues=[...plan.skipped];
  let stop=false;
  show('正在'+verb,'<p id="jobName"></p><progress id="jobProgress" value="0" max="'+plan.entries.length+'"></progress>'+
    '<div class="actions"><div class="space"></div><button id="stopJobs" class="secondary">完成当前项后停止</button></div>',false);
  $('#close').hidden=true;
  modal.oncancel=e=>e.preventDefault();
  $('#stopJobs').onclick=()=>{stop=true;$('#stopJobs').disabled=true;};
  for(const [i,x] of plan.entries.entries()){
    if(stop)break;
    $('#jobName').textContent=(i+1)+' / '+plan.entries.length+'　'+x.key;
    try{
      const output=await send('runTheme',{token:x.token,overwrite:!!x.replace});
      done.push({...x,output});
      picks.delete(x.key);
    }catch(err){issues.push({key:x.key,error:err.message});}
    $('#jobProgress').value=i+1;
  }
  const left=plan.entries.length-$('#jobProgress').value;
  if(action!=='backup'){images.clear();sceneCache.clear();clearPaneFrames();}
  try{await scan();}catch(err){issues.push({key:'刷新失败',error:err.message});}
  show(verb+'结果','<p>成功 '+done.length+' 款'+(left?'，已停止，剩余 '+left+' 款未处理':'')+'</p>'+
    (plan.folder&&(action!=='update'||done.length)?'<p class="jobPath">'+esc(plan.folder)+'</p>':'')+summaryList(done,issues)+
    '<div class="actions"><div class="space"></div><button class="primary" id="jobDone">完成</button></div>',false);
  $('#jobDone').onclick=()=>modal.close();
}
