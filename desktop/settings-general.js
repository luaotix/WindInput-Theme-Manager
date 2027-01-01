import { $, esc, icon, nav, settingsPane, toast, workspaceMark } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { busy, run } from './tasks.js';
import { countOptions, defaultPreviewLayout } from './library-state.js';
import { previewMainOrder } from './navigation.js';
import { bindPathPicker } from './path-picker.js';
import { rememberLaunchPhrase, themeCounts } from './theme-counts.js';
import { fillLibraries, libraryName, libraryNote } from './phrase-library.js';

export function generalSettingsMarkup(s){
  return `    <div id="generalPrefs">
      <h3>使用模式</h3>
      <div class="modeChoice">
        <button id="reader">${workspaceMark(false)}<span>浏览模式<small>浏览、试打与管理主题</small></span></button>
        <button id="creator">${workspaceMark(true)}<span>制作模式<small>增加工程、素材与版本管理</small></span></button>
      </div>
      <section class="commonPrefs">
        <h3>常用选项</h3>
        <div class="settingRow" id="launchSetting">
          <div class="settingName">${icon('phrase')}<span>快速打开 WTM<small id="launchHint"></small><small id="launchCompact"></small></span></div>
          <button id="launchToggle" aria-controls="launchEditor" aria-describedby="launchHint"></button>
          <div id="launchEditor" hidden>
            <div class="launchOptions">
              <select id="launchTarget" aria-label="选择要管理的启动短语" hidden></select>
              <button id="launchRefresh" title="重新读取清风用户短语" aria-label="重新读取清风用户短语">${icon('refresh')}</button>
            </div>
            <div id="launchForm" hidden>
              <div class="launchLine">
                <label>短语编码<input id="launchCode" type="text" maxlength="64" autocomplete="off" spellcheck="false" aria-describedby="launchStatus launchNote"></label>
                <label>存放词库<select id="launchLibrary" aria-describedby="launchLibraryHint"></select></label>
                <button id="launchApply" class="secondary"></button>
                <button id="launchUndo" hidden>还原</button>
                <button id="launchRemove" hidden>移除</button>
              </div>
              <small id="launchLibraryHint" hidden></small>
              <small class="launchPath" id="launchOld" hidden>原程序<span></span></small>
              <small class="launchPath" id="launchHere" hidden>当前程序<span id="launchPath"></span></small>
              <small id="launchNote">直接写入清风用户短语，无需另存设置。</small>
            </div>
            <div class="launchLine" id="launchConfirm" hidden>
              <span id="launchQuestion"></span>
              <button id="launchKeep" class="secondary">取消</button>
              <button id="launchDelete" class="danger">确认移除</button>
            </div>
            <small id="launchStatus" role="status" hidden></small>
          </div>
        </div>
        <div class="settingRow previewSetting">
          <label for="searchLimit">${icon('history')}<span>搜索历史<small id="historyHelp"></small></span></label>
          <select id="searchLimit" aria-describedby="historyHelp">
            <option value="0">关闭并清空</option>
            ${Array.from({length:s.maxSearchLimit},(_,i)=>`<option value="${i+1}">${i+1} 条</option>`).join('')}
          </select>
        </div>
        <div class="settingRow previewSetting">
          <label for="autoRefreshSeconds">${icon('refresh')}<span>主题库自动刷新<small id="autoRefreshHelp">切回窗口时检查，间隔内跳过。</small></span></label>
          <select id="autoRefreshSeconds" aria-describedby="autoRefreshHelp">
            ${s.autoRefreshChoices.map(n=>`<option value="${n}">${n?n+' 秒':'关闭'}</option>`).join('')}
          </select>
        </div>
        <div class="settingRow previewSetting">
          <label for="defaultLayout" title="用于画廊、详情和大图预览，不改变清风的输入设置。">${icon('grid')}默认预览排列</label>
          <select id="defaultLayout"><option value="horizontal">横排</option><option value="vertical">竖排</option></select>
        </div>
        <div class="settingRow previewSetting">
          <label for="defaultCount">${icon('keyboard')}默认候选数</label>
          <select id="defaultCount">${countOptions}</select>
        </div>
        <div class="settingRow noticeSetting">
          <label for="planNotices" title="关联短语执行失败时，5 分钟内同类问题只提示一次。执行记录照常保留。">${icon('shuffle')}<span>关联短语失败提示<small>关联短语执行失败时，5 分钟内同类问题只提示一次。执行记录照常保留。</small></span></label>
          <select id="planNotices"><option value="on">开启</option><option value="off" ${s.planNotices===false?'selected':''}>关闭</option></select>
        </div>
        <div class="settingRow noticeSetting">
          <label for="dictionaryEnabled">${icon('book')}<span>词库管理<small>开启并保存后，主菜单显示词库管理，设置中增加「词库」页。</small></span></label>
          <select id="dictionaryEnabled"><option value="off">关闭</option><option value="on" ${s.dictionaryEnabled?'selected':''}>开启</option></select>
        </div>
        <div class="settingRow" ${s.mainDefaults?'':'hidden'}>
          <div class="settingName" title="拖动左栏菜单即可排序，两个模式共用顺序。">${icon('list')}<span>左侧主菜单顺序<small>拖动左栏菜单即可排序，两个模式共用顺序。</small></span></div>
          <button id="resetMainNav">${icon('undo')}恢复默认</button>
        </div>
      </section>
      <section>
        <div class="prefLabel"><h3>程序与文件</h3><small>可直接拖入 .exe 文件</small></div>
        <div class="settingRow pathSetting">
          <label for="opener">${icon('folder')}文件管理器</label>
          <div class="pathRow"><input id="opener" type="text" placeholder="系统默认" spellcheck="false" value="${esc(s.opener)}"><button id="resetManager" aria-label="恢复系统默认文件管理器" title="恢复系统默认">${icon('undo')}</button><button class="secondary" id="pickManager">选择程序</button></div>
        </div>
        <div class="settingRow pathSetting">
          <label for="programPath">${icon('keyboard')}清风输入法</label>
          <div class="pathRow"><input type="text" id="programPath" title="${esc(s.detected)}" spellcheck="false" placeholder="自动识别正在运行的清风" value="${esc(s.program)}"><button class="secondary" id="pickApp">选择程序</button></div>
        </div>
      </section>
    </div>`;
}

export function setupGeneralPreferences(s){
  let enabled=s.creator;
  function mode(value){
    enabled=value;
    for(const [id,selected] of [['reader',!enabled],['creator',enabled]]){
      $('#'+id).classList.toggle('chosen',selected);
      $('#'+id).setAttribute('aria-pressed',String(selected));
    }
    $('#sourcePanel').hidden=!enabled;
    $('#workspaceTab').disabled=!enabled;
    $('#workspaceTab').title=enabled?'配置制作目录':'选择制作模式后可配置工作区';
  }
  $('#reader').onclick=()=>mode(false);
  $('#creator').onclick=()=>mode(true);
  mode(enabled);
  $('#defaultLayout').value=defaultPreviewLayout(s);
  $('#defaultCount').value=s.quantity;
  $('#searchLimit').value=s.searchLimit??0;
  $('#autoRefreshSeconds').value=s.autoRefreshSeconds;
  const history=$('#searchLimit');
  history.onchange=()=>$('#historyHelp').textContent=+history.value===0?'保存后将清空三个搜索框的记录。':
    +history.value<s.searchLimit?'保存后只保留最近 '+history.value+' 条记录。':'主题库、图片库和试打室分别记录。';
  history.onchange();
  $('#resetMainNav').onclick=()=>{
    previewMainOrder([...s.mainDefaults]);nav.scrollTop=0;
    toast('已预览默认顺序，保存设置后生效');
  };
  const exe=$('#programPath'),opener=$('#opener');
  bindPathPicker(exe,$('#pickApp'),'pickProgram',s.detected);
  bindPathPicker(opener,$('#pickManager'),'pickManager');
  $('#resetManager').onclick=()=>{opener.value='';};
  function draft(){
    return {
      creator:enabled,previewLayout:$('#defaultLayout').value,quantity:$('#defaultCount').value,searchLimit:$('#searchLimit').value,
      autoRefreshSeconds:$('#autoRefreshSeconds').value,planNotices:$('#planNotices').value,dictionaryEnabled:$('#dictionaryEnabled').value,
      program:exe.value,opener:opener.value
    };
  }
  function readForSave(){
    const v=draft();
    return {
      creator:v.creator,previewLayout:v.previewLayout,quantity:+v.quantity,...(s.maxSearchLimit?{searchLimit:+v.searchLimit}:{}),
      autoRefreshSeconds:+v.autoRefreshSeconds,planNotices:v.planNotices==='on',dictionaryEnabled:v.dictionaryEnabled==='on',
      program:v.program,opener:v.opener
    };
  }
  return {get creator(){return enabled;},draft,readForSave};
}

// Writes here affect WindInput immediately. Keep them independent of the
// settings draft, and only request the list when the row is expanded.
export function setupLaunchPhrase(closeSettings){
  const box=$('#launchSetting'),toggle=$('#launchToggle'),panel=$('#launchEditor'),
    hint=$('#launchHint'),pick=$('#launchTarget'),field=$('#launchCode'),apply=$('#launchApply'),
    library=$('#launchLibrary'),libraryHint=$('#launchLibraryHint'),
    form=$('#launchForm'),refresh=$('#launchRefresh'),status=$('#launchStatus'),confirm=$('#launchConfirm');
  let snapshot,entry,loading=false;
  function summary(item){
    const code='<b>'+esc(item?.code||'wtm')+'</b>';
    $('#launchCompact').textContent=(!item?'默认编码 ':!item.current?'其他位置 · ':!item.enabled?'已停用 · ':
      item.libraryEnabled===false?'分库已停用 · ':'编码 ')+(item?.code||'wtm');
    hint.innerHTML=item&&!item.current?'编码 '+code+' 指向另一处 WTM，可在这里核对程序位置。':
      item&&(!item.enabled||item.libraryEnabled===false)?'编码 '+code+' '+(!item.enabled?'已在清风中停用。':'所在的分库已停用。'):
      (item?'':'添加后，')+'在清风输入 '+code+'，选中「打开 WTM」即可启动或唤回窗口。';
    toggle.innerHTML=(panel.hidden?(item?'管理短语':'设置短语'):'收起')+icon(panel.hidden?'down':'up');
    toggle.setAttribute('aria-expanded',String(!panel.hidden));
  }
  function report(message='',error=false){
    status.textContent=message;
    status.hidden=!message;
    status.classList.toggle('error',error);
  }
  const original=()=>entry?.code??'wtm';
  const moved=()=>library.value!==(entry?.library||'');
  const dirty=()=>!!snapshot&&(field.value.trim()!==original()||moved());
  function sync(){
    const code=field.value.trim();
    const conflict=snapshot.items.some(row=>row!==entry&&row.code===code&&row.library===library.value);
    const selected=snapshot.libraries.find(row=>row.name===library.value);
    library.title=libraryName(library.value);
    libraryHint.textContent=libraryNote(selected,entry?.library);
    libraryHint.hidden=!libraryHint.textContent;
    const error=!/^[A-Za-z]{1,64}$/.test(code)?'编码请填写 1 至 64 个英文字母。':
      conflict?'所选词库中已有一条「打开 WTM」使用这个编码，请换一个编码。':'';
    field.setAttribute('aria-invalid',String(!!error));
    apply.textContent=!entry?'添加到清风':!entry.current?(entry.enabled?'改用当前程序':'改用当前程序并启用'):
      !entry.enabled?'启用短语':moved()?'保存更改':'保存编码';
    apply.disabled=!!error||(!dirty()&&entry?.current&&entry.enabled);
    $('#launchUndo').hidden=!dirty();
    $('#launchRemove').hidden=!entry||dirty();
    pick.disabled=dirty();
    refresh.disabled=dirty();
    refresh.title=dirty()?'还原更改后可重新读取':'重新读取清风用户短语';
    summary(entry);
    if(!error&&dirty()&&selected.enabled)hint.innerHTML='写入后，在清风输入 <b>'+esc(code)+'</b>，选中「打开 WTM」即可启动或唤回窗口。';
    report(error,!!error);
  }
  function choose(){
    entry=snapshot.items.find(row=>row.id===pick.value);
    const other=entry&&!entry.current;
    field.value=original();
    library.value=entry?.library||'';
    $('#launchOld').hidden=!other;
    $('#launchHere').hidden=!other;
    $('#launchOld span').textContent=other?entry.program:'';
    $('#launchPath').textContent=snapshot.program;
    apply.title='启动短语将打开\n'+snapshot.program;
    form.hidden=false;overlayStack.hide(confirm);
    sync();
  }
  async function read({focus=false,preferred='',destination='',message=''}={}){
    if(loading)return;
    loading=true;refresh.disabled=true;
    snapshot=null;form.hidden=pick.hidden=true;overlayStack.hide(confirm);
    report('正在读取清风用户短语……');
    try{
      const result=await send('launchPhrases');
      if(!box.isConnected)return;
      snapshot=result;
      const {items,add,libraries}=snapshot;
      fillLibraries(library,libraries);
      const first=items[0];
      rememberLaunchPhrase(first);
      pick.replaceChildren(...items.map(row=>new Option(row.code+' · '+libraryName(row.library)+' · '+(row.current?'当前程序':'其他位置')+(row.enabled?'':' · 已停用'),row.id)));
      if(add)pick.add(new Option('为当前程序另建短语',add));
      pick.hidden=pick.options.length<2;
      pick.value=items.find(row=>row.current&&row.code===preferred&&row.library===destination)?.id||first?.id||add;
      choose();
      if(message)report(message);
      if(!panel.hidden&&!$('#generalPrefs').hidden&&focus&&document.activeElement===toggle){
        field.focus({preventScroll:true});field.select();
        box.scrollIntoView({block:'nearest'});
      }
    }catch(err){
      report([message,'未能读取用户短语，请确认清风正在运行后刷新。',err.message].filter(Boolean).join(' '),true);
    }finally{loading=false;refresh.disabled=dirty();}
  }
  function commit(remove){
    if(!snapshot||busy||(!remove&&apply.disabled)||(remove&&!entry))return;
    const code=field.value.trim(),action=remove?'remove':!entry?'add':entry.current?'save':'rebind';
    const id=entry?.id||snapshot.add,destination=library.value;
    run(async()=>{
      const unlock=overlayStack.lock(settingsPane);
      try{
        await send('changeLaunchPhrase',{action,id,code,library:destination});
        await read({preferred:code,destination,message:remove?'已从清风移除这条启动短语。':
          '已写入「'+libraryName(destination)+'」，编码 '+code+'。'});
      }catch(err){
        overlayStack.hide(confirm);form.hidden=false;
        sync();
        report(err.message,true);
      }finally{
        unlock();
        if(box.isConnected&&!panel.hidden){
          (form.hidden?refresh:field).focus({preventScroll:true});
          box.scrollIntoView({block:'nearest'});
        }
      }
    });
  }
  toggle.onclick=()=>{
    if(busy)return;
    panel.hidden=!panel.hidden;
    summary(themeCounts.launch);
    if(!panel.hidden){
      toggle.focus({preventScroll:true});
      if(!dirty())read({focus:true});
      else{sync();field.focus();}
    }else{overlayStack.hide(confirm);form.hidden=!snapshot;toggle.focus({preventScroll:true});}
  };
  field.oninput=sync;
  library.onchange=sync;
  field.onkeydown=e=>{
    if(e.key==='Enter'&&!e.isComposing&&e.keyCode!==229&&!e.repeat){e.preventDefault();apply.click();}
  };
  pick.onchange=choose;
  refresh.onclick=()=>read();
  apply.onclick=()=>commit(false);
  $('#launchUndo').onclick=()=>{choose();field.focus();field.select();};
  $('#launchRemove').onclick=()=>{
    $('#launchQuestion').textContent='从「'+libraryName(entry.library)+'」移除编码为「'+entry.code+'」的启动短语？';
    form.hidden=true;confirm.hidden=false;pick.disabled=true;report();
    overlayStack.confirm(confirm,$('#launchKeep'),$('#launchRemove'));
    $('#launchKeep').focus();
  };
  $('#launchKeep').onclick=()=>{
    form.hidden=false;sync();overlayStack.hide(confirm,true);
  };
  $('#launchDelete').onclick=()=>commit(true);
  box.onkeydown=e=>{
    if(e.key!=='Escape'||e.isComposing||e.keyCode===229)return;
    e.preventDefault();
    if(e.repeat||busy)return;
    if(dirty())$('#launchUndo').click();
    else if(!panel.hidden)toggle.click();
    else closeSettings();
  };
  box.refreshSummary=()=>{if(panel.hidden)summary(themeCounts.launch);};
  box.refreshSummary();
  return {dirty,showDraft(){
    panel.hidden=false;summary(themeCounts.launch);
    if(!confirm.hidden)$('#launchKeep').click();
    report('启动短语的更改尚未写入清风，请先在这里确认或还原。',true);
    field.focus();box.scrollIntoView({block:'nearest'});
  }};
}
