// 侧栏宽度是窗口偏好，独立保存，不触发主题列表重扫。
const aside=$('aside'), split=$('#split');
let sidebar=null,drag=null;
function initSidebar(prefs){
  if(!sidebar){sidebar={...prefs};paintSidebar();}
}
function sideLimit(){return Math.max(156,Math.min(360,innerWidth-674));}
function paintSidebar(){
  const iconOnly=sidebar.collapsed;
  aside.classList.toggle('rail',iconOnly);
  const preferred=sidebar.width||Math.round(Math.max(184,innerWidth*.15));
  const width=iconOnly?60:Math.min(preferred,sideLimit());
  aside.style.width=width+'px';
  aside.classList.toggle('tight',width<193);
  $('#collapseNav').title=iconOnly?'展开侧栏':'收起侧栏';
  $('#collapseNav').setAttribute('aria-label',$('#collapseNav').title);
  split.setAttribute('aria-valuenow',width);
  split.setAttribute('aria-valuemin',60);
  split.setAttribute('aria-valuemax',sideLimit());
}
function saveSide(){
  send('sidebar',sidebar).catch(e=>toast(e.message,true));
}
function resizeSide(x){
  if(x<118)sidebar.collapsed=true;
  else {sidebar.width=Math.max(156,Math.min(sideLimit(),Math.round(x)));sidebar.collapsed=false;}
  paintSidebar();
}
$('#collapseNav').onclick=()=>{sidebar.collapsed=!sidebar.collapsed;paintSidebar();saveSide();};
split.onpointerdown=e=>{
  if(e.button!==0||!sidebar)return;
  drag={pos:e.clientX,width:aside.offsetWidth};
  split.setPointerCapture(e.pointerId);
};
split.onpointermove=e=>{
  if(drag&&Math.abs(e.clientX-drag.pos)>2)resizeSide(drag.width+e.clientX-drag.pos);
};
split.onlostpointercapture=()=>{if(drag){drag=null;saveSide();}};
split.ondblclick=()=>{sidebar={width:0,collapsed:false};paintSidebar();saveSide();};
split.onkeydown=e=>{
  if(e.key==='Enter'){e.preventDefault();$('#collapseNav').click();return;}
  if(!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return;
  e.preventDefault();e.stopPropagation();
  resizeSide(e.key==='Home'?60:e.key==='End'?sideLimit():e.key==='ArrowLeft'?
    (aside.offsetWidth<=156?60:aside.offsetWidth-12):Math.max(156,aside.offsetWidth+12));
  saveSide();
};
window.addEventListener('resize',()=>{if(sidebar)paintSidebar();});

let fontList;
function styleText(node,f){
  const face=f.ui?'"'+CSS.escape(f.ui)+'",':'';
  node.style.setProperty('--face',face+'"Segoe UI","Microsoft YaHei UI","Microsoft YaHei",sans-serif');
  node.style.setProperty('--axes',Object.entries(f.axes).map(([key,v])=>'"'+key+'" '+v).join(',')||'normal');
  node.style.fontSize=f.size+'px';
}
function showSettings(){
  if(!data.settings||data.trial||busy||modal.open)return;
  const s=data.settings, prefs=structuredClone(s.font);
  let enabled=s.creator;
  show('设置',`
  <div class="settingsTabs"><button id="generalTab" class="selected">常规</button><button id="fontTab">字体与字号</button></div>
  <div id="prefScroll">
    <div id="generalPrefs">
      <div id="wtmInfo">
        <div class="wtmTitle"><img alt="" src="${$('.brand img').src}">
          <div><strong>{{WTM_NAME}}</strong><div lang="en">{{WTM_EN}} · {{WTM_SHORT}}</div></div>
        </div>
        <p>{{WTM_SUMMARY}}</p>
      </div>
      <div class="modeChoice">
        <button id="reader"><span>${icon('grid')}浏览模式</span><small>查看、收藏和使用主题</small></button>
        <button id="creator"><span>${icon('work')}制作模式</span><small>管理作品、工程和素材</small></button>
      </div>
      <section id="sourcePanel">
        <label for="authorName">制作者名字</label>
        <div class="pathRow"><input type="text" id="authorName" autocomplete="off" placeholder="填写主题中的作者名" maxlength="128" value="${esc(s.author)}"></div>
        <label for="workspacePath">主题工程 <small>可选</small></label>
        <div class="pathRow"><input type="text" id="workspacePath" spellcheck="false" placeholder="包含 themes 的目录" value="${esc(s.workspace)}"><button class="secondary" id="pickRoot">选择目录</button></div>
      </section>
      <label class="defaultCount">默认候选数<select id="defaultCount">${countOptions}</select></label>
      <section>
        <label for="opener">文件管理器</label>
        <div class="pathRow"><input id="opener" type="text" placeholder="系统默认" spellcheck="false" value="${esc(s.opener)}"><button class="secondary" id="pickManager">选择程序</button><button id="resetManager">恢复默认</button></div>
      </section>
      <section>
        <label for="programPath">清风输入法</label>
        <div class="pathRow"><input type="text" id="programPath" title="${esc(s.detected)}" spellcheck="false" placeholder="自动识别正在运行的清风" value="${esc(s.program)}"><button class="secondary" id="pickApp">选择程序</button></div>
      </section>
    </div>
    <div id="fontPrefs" hidden>
      <p id="fontLoading">正在读取已安装字体…</p>
      <section id="fontsReady" hidden>
        <h3>管理器界面</h3>
        <div class="fontLine"><select id="uiFamily" aria-label="界面字体"></select><input type="number" id="uiSize" min="12" max="18" aria-label="界面字号" title="12 至 18"> px</div>
        <div id="axisList"></div>
        <div id="sampleText">清风拂过山间 · Wind 123</div>
        <h3>清风候选窗</h3>
        <div class="fontLine"><select id="candidateFont" aria-label="候选字体"></select><input type="number" id="points" min="10" max="72" aria-label="候选字号" title="字号 10 至 72"></div>
        <label class="axisRow">字重<input type="range" id="weight" min="1" max="950" step="1"><output id="weightValue"></output></label>
        <p>候选窗设置仅影响管理器内的原生预览。清风支持字体、字号与字重，其他可变轴仅用于界面。</p>
        <button id="fontReset">恢复默认字体设置</button>
      </section>
    </div>
  </div>
  <div class="actions"><small>{{WTM_SHORT}} · {{WTM_VERSION}}</small><div class="space"></div><button class="secondary" id="discard">取消</button><button class="primary" id="saveOptions">保存设置</button></div>`,false);
  modal.className='options';
  const root=$('#workspacePath'), exe=$('#programPath'), opener=$('#opener'), fontBox=$('#fontPrefs');
  function mode(value){
    enabled=value;
    for(const [id,selected] of [['reader',!enabled],['creator',enabled]]){
      $('#'+id).classList.toggle('chosen',selected);
      $('#'+id).setAttribute('aria-pressed',String(selected));
    }
    $('#sourcePanel').hidden=!enabled;
  }
  $('#reader').onclick=()=>mode(false);
  $('#creator').onclick=()=>mode(true);
  mode(enabled);
  $('#defaultCount').value=s.quantity;
  $('#discard').onclick=()=>modal.close();
  const pick=(op,field)=>run(async()=>{const path=await send(op);if(path)field.value=path;});
  $('#pickRoot').onclick=()=>pick('pickWorkspace',root);
  $('#pickApp').onclick=()=>pick('pickProgram',exe);
  $('#pickManager').onclick=()=>pick('pickManager',opener);
  $('#resetManager').onclick=()=>{opener.value='';};
  function tab(fonts){
    $('#generalPrefs').hidden=fonts;fontBox.hidden=!fonts;
    $('#fontTab').classList.toggle('selected',fonts);$('#generalTab').classList.toggle('selected',!fonts);
    $('#prefScroll').scrollTop=0;
  }
  $('#generalTab').onclick=()=>tab(false);
  $('#fontTab').onclick=async()=>{
    tab(true);
    if(!$('#fontsReady').hidden)return;
    try{
      fontList??=await send('fonts');
      if(fontBox.isConnected){
        $('#fontLoading').hidden=true;$('#fontsReady').hidden=false;
        setupFonts(prefs);
      }
    }catch(err){toast(err.message,true);}
  };
  $('#saveOptions').onclick=()=>run(async()=>{
    for(const field of $$('#fontPrefs input[type=number]')){
      if(!$('#fontsReady').hidden&&(!field.value||!field.validity.valid)){
        tab(true);field.reportValidity();return;
      }
    }
    const button=$('#saveOptions');button.disabled=true;
    modal.oncancel=e=>e.preventDefault();$('#close').disabled=true;$('#discard').disabled=true;
    try{
      const next=await send('settings',{creator:enabled,quantity:+$('#defaultCount').value,author:$('#authorName').value,
        workspace:enabled?root.value:s.workspace,program:exe.value,opener:opener.value,font:prefs});
      clearPaneFrames();albumToken++;collection=null;overview=null;filteredPhotos=[];
      $('#links').replaceChildren();$('#strip').replaceChildren();$('#versions').replaceChildren();
      images.clear();contrast=false;lastDefault=null;
      if(creator!==next.settings.creator){
        tags.clear();q.value='';stage.value='all';scope='all';paneOpen=true;
        $('#paneBody').scrollTop=0;
      }
      setState(next,true);lastScan=Date.now();modal.close();
      toast('设置已保存');
    }finally{button.disabled=false;modal.oncancel=null;$('#close').disabled=false;$('#discard').disabled=false;}
  });
}
function setupFonts(f){
  const names=Object.keys(fontList).sort((a,b)=>a.localeCompare(b,'zh-CN'));
  const options=[true,false].map(variable=>'<optgroup label="'+(variable?'可变字体':'常规字体')+'">'+
    names.filter(n=>!!fontList[n].length===variable).map(n=>'<option value="'+esc(n)+'">'+esc(n)+'</option>').join('')+'</optgroup>').join('');
  const ui=$('#uiFamily'), cand=$('#candidateFont'), weight=$('#weight');
  ui.innerHTML='<option value="">系统默认</option>'+options;
  cand.innerHTML='<option value="">跟随清风</option>'+options;
  const sample=()=>styleText($('#sampleText'),f);
  function axes(){
    $('#axisList').replaceChildren();
    for(const a of fontList[f.ui]||[]){
      const label=document.createElement('label');
      label.className='axisRow';
      const name=({wght:'字重',wdth:'字宽',opsz:'光学尺寸',slnt:'倾斜',ital:'斜体'})[a.tag]||a.name;
      label.innerHTML=esc(name)+'<input type="range"><output></output>';
      const range=label.querySelector('input');
      range.min=a.min;range.max=a.max;range.step=a.max-a.min<5?0.01:0.1;
      range.value=f.axes[a.tag]??a.default;
      const value=label.querySelector('output');value.textContent=range.value;
      range.oninput=()=>{value.textContent=range.value;f.axes[a.tag]=+range.value;sample();};
      $('#axisList').appendChild(label);
    }
    sample();
  }
  function weightRange(){
    const axis=fontList[f.candidate]?.find(a=>a.tag==='wght');
    weight.min=axis?Math.max(1,Math.ceil(axis.min)):100;
    weight.max=axis?Math.min(950,Math.floor(axis.max)):900;
    weight.value=f.weight||400;
    $('#weightValue').textContent=f.weight||'默认';
  }
  ui.value=f.ui;cand.value=f.candidate;
  ui.onchange=()=>{f.ui=ui.value;f.axes={};axes();};
  cand.onchange=()=>{f.candidate=cand.value;f.weight=0;weightRange();};
  weight.oninput=()=>{$('#weightValue').textContent=weight.value;f.weight=+weight.value;};
  $('#uiSize').value=f.size;$('#points').value=f.points;
  $('#uiSize').oninput=e=>{if(e.target.validity.valid&&e.target.value){f.size=+e.target.value;sample();}};
  $('#points').oninput=e=>{f.points=+e.target.value;};
  $('#fontReset').onclick=()=>{Object.assign(f,{ui:'',size:14,axes:{},candidate:'',points:28,weight:0});setupFonts(f);};
  axes();weightRange();
}
