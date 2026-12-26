import { $, esc, icon, toast } from './dom.js';
import { send } from './host.js';
import { runRead, savePreference } from './tasks.js';
import { creator, data, seen, selected } from './library-state.js';
import { versionOf, when } from './theme-info.js';
import { reading } from './reader.js';

export function showThemeFacts(t){
  const project=creator&&t.project?.editable?t.project:null;
  const source=project?'工程':t.builtin?'内置':'已安装';
  const created=project?project.tomlCreated:t.tomlCreated;
  const facts=[['作者',t.author||'未署名']];
  if(project?.firstDraft)facts.push(['首稿日期',project.firstDraft,'来自工程版本记录中的 0.0.1']);
  if(created>0)facts.push(['TOML 创建时间',when(created),source+'文件的系统创建时间，复制或重新安装后可能变化'+
    (project?.tomlModified?'。文件修改于 '+when(project.tomlModified):'')]);
  facts.push(['最近更新',when(t.updated)],['最近使用',when(seen(t))],['主题 ID',t.id]);
  if(t.project)facts.push([t.project.packageOnly?'成品路径':'工程路径',t.project.path]);
  $('#facts').innerHTML=facts.map(([key,val,hint])=>'<dt title="'+esc(hint)+'">'+key+'</dt><dd title="'+esc(hint)+'">'+esc(val)+'</dd>').join('');
}

export function openFolder(name){return runRead(()=>send('folder',{key:selected,name}));}
// 两个开关属于窗口布局。只在初次载入时恢复，换款、刷新或临时隐藏目录都不改偏好。
export function initDetailSections(settings){
  for(const [box,key] of [[$('#factsBox'),'paneFactsExpanded'],[$('#workFolders'),'paneFilesExpanded']]){
    let open=box.open=settings[key]===true;
    box.ontoggle=()=>{
      if(open===box.open)return;
      open=box.open;
      if(key in settings)savePreference(key,{open}).catch(e=>toast('未能保存展开状态。'+e.message,true));
    };
  }
}
let inspected=null,compareToken=0;
export function showWorkSummary(t){
  const pr=creator&&t.project,part=$('#engineering'),jump=$('#versionJump');
  if(inspected===t)return;
  inspected=t;
  ++compareToken;
  $('#readIntro').hidden=$('#pictureBlock').hidden=$('#workNotice').hidden=true;
  $('#workFolders').hidden=$('#timelineBox').hidden=true;
  $('#workDiff').hidden=true;$('#workDiff').replaceChildren();
  const compare=$('#compareWork');
  compare.disabled=false;compare.textContent='核对差异';compare.setAttribute('aria-expanded','false');
  jump.hidden=part.hidden=!pr;
  if(!pr)return;
  const kind=pr.packageOnly?'成品包':pr.shelved?'归档版':'工程版';
  $('#workHeading').textContent=pr.packageOnly?'成品与版本':pr.shelved?'归档与版本':'工程与版本';
  $('#projectLabel').textContent=pr.packageOnly?'打开成品目录':pr.shelved?'打开归档':'打开工程';
  $('#project').title='在 '+data.settings.fileManager+' 中打开 · '+pr.path;
  const installed=!!data.current&&t.installed!==false;
  const versions=[['安装版',!data.current?'未连接':installed?versionOf(t):'未安装'],[kind,versionOf(pr)]];
  $('#versions').innerHTML=versions.map(([k,v])=>'<small>'+k+'</small><b>'+esc(v)+'</b>').join('');
  compare.hidden=!installed||pr.shelved||pr.packageOnly||t.builtin;
  compare.title='逐文件核对 theme.toml 与 assets，仅读取';
  const mismatch=installed&&!!t.version&&!!pr.version&&pr.version!==t.version;
  const hint=$('#versionHint');
  jump.hidden=hint.hidden=!mismatch;
  if(mismatch){
    jump.textContent=kind+' '+versionOf(pr)+' ↓';
    jump.title='查看版本差异';
    const numeric=v=>/^\d+\.\d+\.\d+$/.test(v);
    const diff=numeric(pr.version)&&numeric(t.version)?pr.version.localeCompare(t.version,'en',{numeric:true}):0;
    hint.textContent=diff>0?kind+'较新':diff<0?'安装版较新':'两个版本的版号不同';
  }
}
$('#versionJump').onclick=()=>{
  $('#engineering').scrollIntoView({block:'start'});
  ($('#compareWork').hidden?$('#project'):$('#compareWork')).focus({preventScroll:true});
};
$('#compareWork').onclick=async()=>{
  const button=$('#compareWork'),box=$('#workDiff');
  if(!box.hidden){
    ++compareToken;box.hidden=true;button.textContent='核对差异';button.setAttribute('aria-expanded','false');return;
  }
  const key=selected,request=++compareToken;
  button.setAttribute('aria-expanded','true');button.textContent='收起';
  box.hidden=false;box.textContent='正在核对配置与运行素材……';
  try{
    const rows=await send('compare',{key});
    if(request!==compareToken||selected!==key)return;
    if(!Array.isArray(rows))throw Error('当前作品没有可核对的安装版和工程版。');
    const config=[],assets=[];
    for(const row of rows){
      const match=/^【(.+?)】 (.+)$/.exec(row);
      const path=match?.[2]||row;
      (path==='theme.toml'?config:assets).push('<li><span>'+esc(path)+'</span><small>'+esc(match?.[1]||'')+'</small></li>');
    }
    let html='<div class="diffHead">'+(rows.length?'发现 '+rows.length+' 处差异':icon('check')+'配置与运行素材一致')+'</div>';
    for(const [title,items] of [['配置',config],['运行素材',assets]]){
      if(items.length)html+='<strong>'+title+' · '+items.length+'</strong><ul>'+items.join('')+'</ul>';
    }
    box.innerHTML=html;
  }catch(error){
    if(request!==compareToken||selected!==key)return;
    box.textContent=error.message;
  }
  const retry=document.createElement('button');
  retry.textContent='重新核对';
  retry.onclick=()=>{box.hidden=true;button.click();button.focus({preventScroll:true});};
  box.querySelector('.diffHead')?.append(retry);
  if(!retry.isConnected)box.append(retry);
};
export function paintInfo(t,album){
  if(t.id===selected&&t.project?.editable){
    t.project.firstDraft=album.firstDraft;
    showThemeFacts(t);
  }
  const read=$('#readIntro'),hasLog=album.docs.includes('CHANGELOG.md');
  read.hidden=!album.docs.includes('README.md');
  read.onclick=()=>reading.open('README.md');
  const links=$('#links');links.replaceChildren();
  const names={originals:'原稿素材',drafts:'试作目录',assets:'工程素材',previews:'预览留存',packages:'成品包'};
  for(const name of Object.keys(names)){
    if(!album.folders.includes(name))continue;
    const b=document.createElement('button');
    b.innerHTML=icon('folder')+names[name]+icon('external');
    b.title='在 '+data.settings.fileManager+' 中打开';
    b.onclick=()=>openFolder(name);links.append(b);
  }
  $('#workFolders').hidden=!links.childElementCount;
  const tlBox=$('#timelineBox');
  tlBox.hidden=!hasLog;
  if(!hasLog)return;
  const timeline=(album.timeline||[]).filter(x=>x.version||x.title||x.summary).slice(0,2);
  tlBox.innerHTML='<div class="sectionHead"><strong>版本记录</strong><button id="fullLog">'+(timeline.length?'查看全部':'阅读记录')+' ›</button></div>'+
    '<div class="tlList">'+timeline.map(item=>'<div class="tlItem"><div class="tlHead">'+
      (item.version?'<span class="tlVer">v'+esc(item.version)+'</span>':'')+
      (item.title?'<strong>'+esc(item.title)+'</strong>':'')+(item.date?'<time>'+esc(item.date)+'</time>':'')+'</div>'+
      (item.summary?'<p>'+esc(item.summary)+'</p>':'')+'</div>').join('')+'</div>';
  $('#fullLog').onclick=()=>reading.open('CHANGELOG.md');
}

export { inspected };
