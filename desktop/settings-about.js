import { $, $$, esc, icon, toast } from './dom.js';
import { send } from './host.js';
import { dictionaryWorkspace } from './dictionary-workspace.js';

export function aboutSettingsMarkup(s){
  return `    <div id="aboutPrefs" hidden>
      <div id="wtmInfo">
        <div class="wtmTitle">
          ${$('#productLogo').innerHTML}
          <h3>${esc(document.body.dataset.name)}</h3>
          <div lang="en">${esc(document.body.dataset.englishName)} · ${esc(document.body.dataset.shortName)}</div>
        </div>
        <p>为清风输入法打造的主题画廊与管理工具。</p>
        ${s.dictionaryEnabled?'<p id="dictionaryVersion">词库管理 · WDM 尚未就绪</p>':''}
      </div>
      <div class="aboutBody">
        <div class="releaseRow">
          <div>当前版本 <strong id="currentRelease">${esc(document.body.dataset.version)}</strong></div>
          <button id="checkUpdate" class="secondary" aria-controls="updateStatus updateDetails">${icon('refresh')}检查更新</button>
        </div>
        <div class="releaseReply">
          <div id="updateStatus" role="status" hidden></div>
          <div id="updateDetails" hidden>
            <button data-site="latest" hidden>前往下载 ${icon('external')}</button>
            <details><summary>更新说明</summary><div id="releaseNotes"></div></details>
          </div>
        </div>
        <div class="aboutLinks">
          ${[['guide','book','使用手册'],['releases','time','版本记录'],['issues','phrase','问题反馈'],['github','code','GitHub 项目主页']].map(([key,glyph,title])=>
            `<button data-site="${key}">${icon(glyph)}<span>${title}${icon('external')}</span></button>`).join('')}
        </div>
        <button data-site="license">开源许可 <span>LGPL-3.0-only</span>${icon('external')}</button>
      </div>
    </div>`;
}

export function showDictionaryVersion(versions=dictionaryWorkspace.versions){
  const label=$('#dictionaryVersion');
  if(!label||!versions)return;
  const {workspace,core}=versions;
  label.textContent=workspace===core?'词库管理 · WDM '+workspace:
    'WDM 工作区 '+workspace+' · 核心库 '+core+'（版本不一致）';
}
export function setupAbout(){
  const check=$('#checkUpdate'),status=$('#updateStatus'),details=$('#updateDetails');
  showDictionaryVersion();
  $('#wtmInfo').prepend($('#aboutLandscape').content.cloneNode(true));
  for(const button of $$('#aboutPrefs [data-site]')){
    button.onclick=e=>{
      if(e.isTrusted)send('aboutLink',{key:button.dataset.site}).catch(err=>toast(err.message,true));
    };
  }
  check.onclick=async e=>{
    if(!e.isTrusted||check.disabled)return;
    check.disabled=true;
    details.hidden=true;status.hidden=false;status.classList.remove('error');
    status.textContent='正在向 GitHub 查询最新正式版……';
    try{
      const result=await send('checkUpdate',{version:$('#currentRelease').textContent});
      if(!check.isConnected)return;
      const v=result.version;
      status.textContent=result.state==='new'?'发现新版本 '+v:
        result.state==='stable'?'正式版 '+v+' 已发布':'最新正式版为 '+v+'，暂无更新。';
      details.hidden=result.state==='current'&&!result.notes;
      details.querySelector('button').hidden=result.state==='current';
      const notes=details.querySelector('details');
      notes.hidden=!result.notes;notes.open=false;
      $('#releaseNotes').textContent=result.notes;
    }catch(err){status.classList.add('error');status.textContent=err.message;}
    finally{check.disabled=false;}
  };
}
