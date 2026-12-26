import { $, $$, esc, icon, toast } from './dom.js';
import { send } from './host.js';
import { runRead } from './tasks.js';
import { stageColors } from './theme-info.js';
import { bindPathPicker } from './path-picker.js';
import { sourceIcon, sourceKinds } from './photo-folders.js';

export function workspaceSettingsMarkup(s){
  return `    <div id="workspacePrefs" hidden>
      <div id="sourcePanel">
        <h3>制作者</h3>
        <div class="settingRow pathSetting"><label for="authorName">${icon('work')}作者名</label>
          <div class="pathRow"><input type="text" id="authorName" autocomplete="off" placeholder="填写主题中的作者名" maxlength="128" value="${esc(s.author)}"></div>
        </div>
        <div class="settingRow" id="unpublishedPrefs">
          <div><label class="pendingLabel" for="unpublishedFrom">待发布标记</label>
            <small>用暖色预览底和名称旁的短条标出达到起始版本、上次检查时市场中没有同名主题的个人作品。</small>
            <small>在「主题更新」中检查更新可刷新市场目录。留空关闭标记。</small>
            <small id="unpublishedError" role="alert" hidden></small>
          </div>
          <label>起始版本<input id="unpublishedFrom" type="text" autocomplete="off" spellcheck="false" placeholder="关闭" maxlength="32"></label>
        </div>
        <section id="stagePrefs">
          <div class="prefLabel"><h3>作品阶段</h3><button id="addStage">＋ 添加阶段</button></div>
          <small>只标记自己的作品，按顺序匹配第一条规则。删除全部规则即可关闭。</small>
          <div id="stageHelp">
            <small>版本条件可填 2.0.0、2.1.*（版本段）、&gt;2.0（高于）、&gt;=2.0（不低于）或 *（其余版本）。</small>
            <div class="stageRule stageHead"><span>阶段名称</span><span>版本条件</span><span>归类</span><span>颜色</span></div>
          </div>
          <div id="stageRows"></div><small id="stageError" role="alert"></small>
        </section>
        <section id="folderPrefs">
          <div class="prefLabel"><h3>工作目录</h3><button id="detectDirs">${icon('folder')}从目录识别……</button></div>
          <small>可直接拖入文件夹，也可留空。勾选「忽略」会保留路径，暂停收录。</small>
          <div id="workspaceRows"></div>
          <details id="moreDirs"><summary>附加图片与排除目录</summary>
            <p>附加目录仅用于图片库。排除目录及其子目录中的图片不会收录。</p>
            <div id="extrasRows"></div><button data-add-dir="extras">＋ 添加图片目录</button>
            <div id="excludeRows"></div><button data-add-dir="exclude">＋ 排除文件夹</button>
          </details>
          <details><summary>预览图与停做原稿子目录</summary>
            <label class="subPath">单款预览图<input id="previewName" type="text" placeholder="留空不启用图片留存"></label>
            <label class="subPath">停做作品的原稿<input id="archiveSource" type="text" placeholder="可选"></label>
          </details>
        </section>
      </div>
    </div>`;
}

function setupStageRules(saved){
  const list=$('#stageRows'), error=$('#stageError');
  const rows=()=>[...list.children];
  function sync(){
    error.textContent='';
    $('#stageHelp').hidden=!list.children.length;
    for(const row of rows()){
      row.querySelector('.moveUp').disabled=!row.previousElementSibling;
      row.querySelector('.moveDown').disabled=!row.nextElementSibling;
    }
  }
  function add(rule){
    const row=document.createElement('div');
    row.className='stageRule';
    row.innerHTML='<input type="text" class="stageName" aria-label="阶段名称" maxlength="20" placeholder="阶段名称">'+
      '<input type="text" class="stagePattern" aria-label="版本条件" placeholder="版本条件" spellcheck="false">'+
      '<select aria-label="定稿归类"><option value="draft">未定稿</option><option value="final">已定稿</option></select>'+
      '<select class="stageInk" aria-label="阶段颜色" title="自动时沿用定稿归类的颜色"></select>'+
      '<div><button class="icon moveUp" title="上移">'+icon('up')+'</button>'+
      '<button class="icon moveDown" title="下移">'+icon('down')+'</button>'+
      '<button class="icon removeRule" title="移除阶段">'+icon('trash')+'</button></div>';
    const name=row.querySelector('.stageName'), pattern=row.querySelector('.stagePattern');
    name.value=rule?.name||'';
    pattern.value=rule?.pattern||'';
    const group=row.querySelector('select'), ink=row.querySelector('.stageInk');
    group.value=rule?.final?'final':'draft';
    for(const [id,label] of Object.entries(stageColors)){
      const option=new Option(label,id);
      if(id!=='auto')option.className='stageTint tint-'+id;
      ink.add(option);
    }
    ink.value=rule?.color||'auto';
    const preview=()=>{
      ink.className='stageInk '+(ink.value==='auto'?group.value:'stageTint tint-'+ink.value);
    };
    ink.onchange=group.onchange=preview;
    preview();
    row.querySelector('.moveUp').onclick=()=>{list.insertBefore(row,row.previousElementSibling);sync();};
    row.querySelector('.moveDown').onclick=()=>{row.nextElementSibling.after(row);sync();};
    row.querySelector('.removeRule').onclick=()=>{row.remove();sync();};
    const last=list.lastElementChild;
    if(!rule&&last?.querySelector('.stagePattern').value.trim()==='*')last.before(row);
    else list.append(row);
    if(!rule)name.focus();
  }
  for(const rule of saved||[])add(rule);
  sync();
  $('#addStage').onclick=()=>{add();sync();};
  list.oninput=()=>{error.textContent='';};
  function read(){
    return rows().map(row=>({name:row.querySelector('.stageName').value.trim(),
      pattern:row.querySelector('.stagePattern').value.trim(),final:row.querySelector('select').value==='final',
      color:row.querySelector('.stageInk').value}));
  }
  async function validate(tab){
    const names=new Set(), patterns=new Set(), rules=read();
    for(const [i,{name,pattern}] of rules.entries()){
      const fail=async(field,message)=>{
        if($('#workspacePrefs').hidden)await tab('workspace');
        error.textContent='第 '+(i+1)+' 行'+message;
        list.children[i].querySelector(field).focus();
        error.scrollIntoView({block:'nearest'});
        return false;
      };
      if(!name||names.has(name.toLowerCase()))return fail('.stageName','请填写不重复的阶段名称。');
      if(!/^(?:\*|\d+(?:\.\d+)?\.\*|(?:>=?)?\d+\.\d+(?:\.\d+)?)$/.test(pattern)||
         pattern.match(/\d+/g)?.some(n=>+n>2147483647))return fail('.stagePattern','请按示例填写版本条件。');
      if(patterns.has(pattern))return fail('.stagePattern','版本条件重复。');
      if(pattern==='*'&&i!==rules.length-1)return fail('.stagePattern','请将 * 移到最后。');
      names.add(name.toLowerCase());patterns.add(pattern);
    }
    return true;
  }
  return {read,validate};
}
function setupDirectories(saved){
  const roles={originals:'原稿素材',drafts:'试作图片',projects:'主题工程',packages:'成品包',archive:'已停做'};
  if(!saved){
    $('#folderPrefs').textContent='请重新启动 WTM 以载入工作区设置。';
    return ()=>{throw new Error('请先重新启动 WTM。');};
  }
  function addRow(role,value=''){
    const row=document.createElement('div'),single=!!roles[role];
    const title=roles[role]||(role==='extras'?'附加图片':'排除目录');
    row.className='workspaceRow';row.dataset.role=role;
    const kind=sourceKinds.get(role==='extras'?'extra':role);
    if(kind)row.dataset.source=kind;
    row.innerHTML='<span>'+(kind?sourceIcon(kind):'')+title+'</span><input type="text" spellcheck="false" aria-label="'+title+
      '" placeholder="未设置"><button class="secondary">选择</button>'+
      (single?'<label><input type="checkbox">忽略</label>':'<button class="removeDir">移除</button>');
    const field=row.querySelector('input'),pick=row.querySelector('.secondary');
    field.value=value;
    if(role==='projects')field.id='workspacePath';
    if(single){
      const ignore=row.querySelector('[type=checkbox]');
      ignore.checked=saved.disabled?.includes(role)||false;
      ignore.onchange=()=>{field.disabled=pick.disabled=ignore.checked;};
      ignore.onchange();
    }else row.querySelector('.removeDir').onclick=()=>row.remove();
    bindPathPicker(field,pick,'pickWorkspace');
    $(single?'#workspaceRows':'#'+role+'Rows').append(row);
    return field;
  }
  for(const key of Object.keys(roles))addRow(key,saved[key]);
  for(const key of ['extras','exclude'])for(const value of saved[key]||[])addRow(key,value);
  for(const key of ['previewName','archiveSource'])$('#'+key).value=saved[key]||'';
  for(const button of $$('[data-add-dir]'))button.onclick=()=>addRow(button.dataset.addDir).focus();
  $('#detectDirs').onclick=()=>runRead(async()=>{
    const root=await send('pickWorkspace');
    if(!root)return;
    const found=await send('detectDirectories',{root});
    let count=0;
    for(const row of $$('#workspaceRows .workspaceRow')){
      const field=row.querySelector('input'),path=found[row.dataset.role];
      if(path&&!field.value.trim()&&!field.disabled){field.value=path;count++;}
    }
    toast(count?'已填入 '+count+' 个目录，请核对后保存。':'没有可自动填入的目录，可逐项选择。');
  });
  return ()=>{
    const dirs={extras:[],exclude:[],disabled:[]};
    for(const row of $$('.workspaceRow')){
      const key=row.dataset.role,field=row.querySelector('input'),value=field.value.trim();
      if(roles[key]){
        if(value)dirs[key]=value;
        if(field.disabled)dirs.disabled.push(key);
      }else if(value)dirs[key].push(value);
    }
    for(const key of ['previewName','archiveSource'])dirs[key]=$('#'+key).value.trim();
    return dirs;
  };
}

export function setupWorkspacePreferences(s){
  const readDirectories=setupDirectories(s.directories);
  const stages=setupStageRules(s.stageRules);
  const minimum=$('#unpublishedFrom'),minimumError=$('#unpublishedError'),author=$('#authorName');
  minimum.value=s.unpublishedFrom??'1.0.0';
  minimum.oninput=()=>{minimumError.hidden=true;minimum.removeAttribute('aria-invalid');};

  function draft(){
    return {author:author.value,directories:s.directories?readDirectories():null,
      stageRules:stages.read(),unpublishedFrom:minimum.value.trim()};
  }
  async function readForSave(enabled,tab){
    if(!enabled)return {author:author.value};
    const unpublishedFrom=minimum.value.trim();
    if(unpublishedFrom&&(!/^\d+\.\d+(?:\.\d+)?$/.test(unpublishedFrom)||
        unpublishedFrom.split('.').some(n=>+n>2147483647))){
      await tab('workspace');
      minimumError.textContent='请填写 1.0.0 这样的版本号，或留空关闭。';
      minimumError.hidden=false;minimum.setAttribute('aria-invalid','true');minimum.focus();return;
    }
    if(!await stages.validate(tab))return;
    return {author:author.value,directories:readDirectories(),stageRules:stages.read(),unpublishedFrom};
  }
  return {draft,readForSave};
}
