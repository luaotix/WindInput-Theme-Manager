import { $, esc, icon, settingsPane } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { formatBytes as storageSize } from './byte-size.js';
import { run } from './tasks.js';
import { themePreview } from './theme-preview.js';

export function storageSettingsMarkup(s){
  return `    <div id="storagePrefs" hidden>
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
            <input id="cacheLimit" type="number" required min="1" max="2147483647" step="1" aria-label="预览缓存容量上限（MiB）" aria-describedby="cacheHelp">
            <span>MiB</span>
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
      <div class="activitySetting" id="removalPreference">
        <label for="backupBeforeRemoval">卸载前自动备份<small>关闭后，单款和批量卸载都不会生成备份。重装、覆盖和更新仍会备份原版。</small></label>
        <div class="activityControls"><select id="backupBeforeRemoval">
          <option value="on">开启</option><option value="off" ${s.backupBeforeRemoval===false?'selected':''}>关闭</option>
        </select></div>
      </div>
      <div id="storageList"></div>
      <p id="storageNote">打开主窗口时自动整理过期备份。手动清理会立即生效，无需保存设置。</p>
      <p id="storageStatus" role="status"></p>
    </div>`;
}

const describeBackups=g=>g.count+' 个文件 · '+storageSize(g.bytes);

function bindDataDirectory(){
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
}

// Retention changes belong to the settings draft. Null means unchanged,
// false means the value or the confirmation is incomplete.
function setupActivityRetention(initial){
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
    unit.textContent=count?'条':'MiB';
    limit.setAttribute('aria-label',count?'保留条数':'容量上限（MiB）');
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
  function update(usage){
    if(!stats||stats.count!==usage.count||stats.bytes!==usage.bytes){
      stats=usage;explain();
    }
    $('#activityUsage').textContent=usage.count.toLocaleString('zh-CN')+' 条 · '+storageSize(usage.bytes);
  }
  return {readPolicy,update};
}

// Changing the limit takes effect on save. Explicitly clearing the cache acts now.
function setupPreviewStorage(initialLimit,defaultLimit,list){
  const cacheButton=$('#clearPreviews'),cacheConfirm=$('#previewConfirm'),cacheStatus=$('#cacheStatus');
  const cacheLimit=$('#cacheLimit'),consent=$('#cacheConsent'),accept=$('#confirmCacheTrim'),cacheHelp=$('#cacheHelp');
  let cacheBytes=null;
  cacheLimit.value=initialLimit;
  function explainCache(){
    const valid=cacheLimit.validity.valid,mib=cacheLimit.valueAsNumber;
    const excess=valid&&mib<initialLimit&&cacheBytes!==null&&cacheBytes>mib*1024**2;
    cacheHelp.classList.toggle('error',!valid);
    cacheHelp.textContent=valid?`默认 ${defaultLimit} MiB。超出上限时，优先清理最久未查看的预览。`:
      cacheLimit.validity.rangeOverflow?'上限过大，请调低数值。':'请填写大于零的整数。';
    if(valid&&mib<initialLimit&&cacheBytes===null)
      cacheHelp.textContent='保存时会核对缓存占用。若仍无法读取，将保留原上限，其他设置照常保存。';
    consent.hidden=!excess;
    accept.checked=false;
    if(excess)consent.querySelector('span').textContent='确认保存时清理最久未查看的预览，将缓存从 '+storageSize(cacheBytes)+' 降至 '+mib+' MiB 以内。清理后可重新生成。';
  }
  cacheLimit.oninput=explainCache;
  explainCache();
  function readCache(){
    const mib=cacheLimit.valueAsNumber;
    if(mib===initialLimit)return null;
    if(!cacheLimit.validity.valid||(!consent.hidden&&!accept.checked))return false;
    return {previewLimitMB:mib,confirmPreviewTrim:!consent.hidden&&accept.checked};
  }
  function cacheUsage(info){
    if(cacheBytes!==info.bytes){cacheBytes=info.bytes;explainCache();}
    $('#cacheUsage').textContent=info.count+' 组 · '+storageSize(info.bytes);
    cacheButton.disabled=!info.count;
  }
  function usageUnavailable(message){
    cacheBytes=null;
    explainCache();
    $('#cacheUsage').textContent='占用量未知';
    cacheButton.disabled=true;
    cacheStatus.textContent=message;
  }
  cacheButton.onclick=()=>{
    list.querySelector('.backupConfirm')?.remove();
    cacheConfirm.hidden=false;cacheStatus.textContent='';
    const cancel=cacheConfirm.querySelector('#cancelPreviewClear');
    overlayStack.confirm(cacheConfirm,cancel,cacheButton);
    cancel.focus({preventScroll:true});
    cacheConfirm.scrollIntoView({block:'nearest'});
  };
  cacheConfirm.querySelector('#cancelPreviewClear').onclick=()=>overlayStack.hide(cacheConfirm,true);
  async function clear(){
    startLoading();
    let skipped;
    try{
      skipped=await send('clearPreviews',{confirmed:true});
    }catch(err){
      if(cacheConfirm.isConnected){cacheStatus.textContent=err.message;cacheButton.disabled=false;}
      return;
    }
    themePreview.clearCache();
    const result=skipped?skipped+' 组预览无法删除，已保留。':'已清理预览缓存。';
    try{
      const info=await send('previewStorage');
      if(!cacheConfirm.isConnected)return;
      cacheUsage(info);
      cacheStatus.textContent=result;
    }catch{
      if(cacheConfirm.isConnected)usageUnavailable(result+'暂时无法更新占用统计，请刷新。');
    }
  }
  function startLoading(){
    overlayStack.hide(cacheConfirm);
    cacheButton.disabled=true;cacheStatus.textContent='';
  }
  return {
    readCache,cacheUsage,clear,startLoading,usageUnavailable,
    hideConfirmation(){overlayStack.hide(cacheConfirm);}
  };
}

export function setupStorage(s){
  const initial=s.activityPolicy||{mode:'count',limit:100},defaultLimit=s.previewDefaultLimitMB;
  const initialLimit=s.previewLimitMB??defaultLimit;
  const box=$('#storagePrefs'),list=$('#storageList'),total=$('#storageTotal'),status=$('#storageStatus');
  const refresh=$('#storageRefresh'),root=$('#storageRoot');
  bindDataDirectory();
  const activity=setupActivityRetention(initial);
  const previews=setupPreviewStorage(initialLimit,defaultLimit,list);
  let request=0,clearing=false;
  $('#confirmPreviewClear').onclick=()=>run(async()=>{
    if(clearing||!box.isConnected||box.querySelector('#previewConfirm').hidden)return;
    clearing=true;const unlock=overlayStack.lock(settingsPane);
    try{await previews.clear();}
    finally{clearing=false;unlock();}
  });
  function report(message,error=false){
    status.textContent=message;
    status.classList.toggle('error',error);
    if(message)status.scrollIntoView({block:'nearest'});
  }

  function showBackups(info){
    total.textContent=describeBackups(info);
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
          <div class="backupSize">${storageSize(g.bytes)}<small>${g.count} 个文件</small></div>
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
      previews.hideConfirmation();
      list.querySelector('.backupConfirm')?.remove();
      report('');
      const panel=document.createElement('div');
      panel.className='backupConfirm';
      panel.innerHTML=`<span>永久删除「${name}」的全部备份（${describeBackups(group)}）？包括保留期内的文件，清理后无法撤销。</span>
          <button class="secondary" id="cancelClearBackups">取消</button>
          <button class="danger" id="confirmClearBackups">确认清理</button>`;
      row.append(panel);
      const cancel=panel.querySelector('#cancelClearBackups');
      const release=overlayStack.confirm(panel,cancel,button);
      cancel.onclick=()=>{panel.remove();release(true);};
      cancel.focus({preventScroll:true});
      panel.scrollIntoView({block:'nearest'});
      panel.querySelector('#confirmClearBackups').onclick=()=>run(async()=>{
        clearing=true;const unlock=overlayStack.lock(settingsPane);
        let text,failed;
        try{
          const result=await send('clearBackups',{token:group.token});
          failed=result.skipped>0;
          text='已清理 '+result.removed+' 个文件，合计 '+storageSize(result.bytes)+'。'+
            (failed?result.skipped+' 个文件未通过核对或无法删除，已保留。':'');
        }catch(err){text=err.message;failed=true;}
        finally{clearing=false;unlock();}
        if(box.isConnected)await load(text,failed);
      });
    };
  }

  async function load(message='',error=false){
    if(clearing)return;
    const current=++request;
    refresh.disabled=true;
    list.replaceChildren();total.textContent='正在统计……';report('');
    try{
      previews.startLoading();
      try{
        const info=await send('previewStorage');
        if(!box.isConnected||request!==current)return;
        previews.cacheUsage(info);
      }catch(err){
        if(!box.isConnected||request!==current)return;
        previews.usageUnavailable(err.message);
      }
      const usage=await send('activityStorage');
      if(!box.isConnected||request!==current)return;
      activity.update(usage);
      const info=await send('backupStorage');
      if(!box.isConnected||request!==current)return;
      showBackups(info);
      report(message,error);
    }catch(err){
      if(box.isConnected&&request===current){total.textContent='';report([message,err.message].filter(Boolean).join(' '),true);}
    }finally{if(request===current)refresh.disabled=false;}
  }
  refresh.onclick=()=>load();
  const backup=$('#backupBeforeRemoval');
  const backupChanged=()=> (backup.value==='on')!==(s.backupBeforeRemoval!==false);
  const dirty=()=>backupChanged()||activity.readPolicy()!==null||previews.readCache()!==null;
  async function readForSave(tab){
    const activityPolicy=activity.readPolicy();
    if(activityPolicy===false){
      if($('#storagePrefs').hidden)await tab('storage');
      $('#activityPrefs').scrollIntoView({block:'nearest'});
      $($('#activityConsent').hidden?'#activityLimit':'#activityConfirm').focus();
      return;
    }
    const cachePolicy=previews.readCache();
    if(cachePolicy===false){
      if($('#storagePrefs').hidden)await tab('storage');
      $('#cachePrefs').scrollIntoView({block:'nearest'});
      $($('#cacheConsent').hidden?'#cacheLimit':'#confirmCacheTrim').focus();
      return;
    }
    return {...(activityPolicy?{activityPolicy}:{}),...(cachePolicy||{}),
      ...(backupChanged()?{backupBeforeRemoval:backup.value==='on'}:{})};
  }
  return {load,dirty,readForSave};
}
