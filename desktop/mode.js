// 两个视图共用清风提供的同一份主题列表。切换模式不产生主题副本。
const big=$('#stageView');
const countOptions=quantity.innerHTML;
let lastDefault;
function syncMode(s){
  creator=s.creator;preview=s.preview;
  document.body.classList.toggle('reader',!creator);
  document.body.classList.toggle('previewBuild',preview);
  $('#modeName').textContent=creator?'制作者':'浏览';
  $('#stage').hidden=!creator;
  $('#worksPanel').hidden=!creator;
  $('#settings').disabled=!!data.trial;
  if(!creator){
    if(['mine','local','shelf'].includes(scope)||scope.startsWith('s:'))scope='all';
    stage.value='all';
    contrast=false;
  }
  if(s.quantity!==lastDefault){quantity.value=lastDefault=s.quantity;}
}
function showSettings(){
  if(!data.settings||data.trial||busy)return;
  const s=data.settings;
  show('设置',`
    <div class="modeToggle">
      <div><strong>制作者模式</strong><p id="modeHint"></p></div>
      <label class="switch"><input type="checkbox" id="creator" role="switch" aria-label="制作者模式" ${creator?'checked':''}><i></i></label>
    </div>
    <section id="sourcePanel">
      <label for="workspacePath">主题工程</label>
      <div class="pathRow"><input type="text" id="workspacePath" spellcheck="false" placeholder="选择包含 themes 的文件夹" value="${esc(s.workspace)}"><button class="secondary" id="pickRoot">选择目录</button></div>
      <p>按主题 ID 关联工程、预览图和留存包。用 ${esc(s.fileManager)} 打开文件夹。</p>
    </section>
    <label class="defaultCount">默认候选数<select id="defaultCount">${countOptions}</select></label>
    <section class="sourceInfo">
      <label for="programPath">清风输入法</label>
      <div class="pathRow"><input type="text" id="programPath" spellcheck="false" placeholder="自动识别正在运行的清风" value="${esc(s.program)}"><button class="secondary" id="pickApp">选择程序</button></div>
      <p id="detected"></p>
    </section>
    <p class="policy">Preview 只读访问清风和工程。收藏、分组和偏好仅保存在本机预览版中。</p>
    <div class="actions"><small>0.4.1-preview</small><div class="space"></div><button class="secondary" id="discard">取消</button><button class="primary" id="saveOptions">保存设置</button></div>`,false);
  modal.className='options';
  const enabled=$('#creator'), root=$('#workspacePath'), exe=$('#programPath');
  const update=()=>{
    $('#sourcePanel').hidden=!enabled.checked;
    $('#modeHint').textContent=enabled.checked?'增加制作图集、工程版本和差异核对。':'浏览已安装的主题，收藏、分组和看大图。';
  };
  enabled.onchange=update;update();
  $('#detected').textContent=s.program?'清空路径即可恢复自动识别。':(data.current?'已连接 · ':'当前路径 · ')+s.detected;
  $('#defaultCount').value=s.quantity;
  $('#discard').onclick=()=>modal.close();
  const pick=(op,field)=>run(async()=>{const path=await send(op);if(path)field.value=path;});
  $('#pickRoot').onclick=()=>pick('pickWorkspace',root);
  $('#pickApp').onclick=()=>pick('pickProgram',exe);
  $('#saveOptions').onclick=()=>run(async()=>{
    const button=$('#saveOptions');button.disabled=true;
    modal.oncancel=e=>e.preventDefault();$('#close').disabled=true;$('#discard').disabled=true;
    try{
      const next=await send('settings',{creator:enabled.checked,quantity:+$('#defaultCount').value,
        workspace:enabled.checked?root.value:s.workspace,program:exe.value});
      clearPaneFrames();albumToken++;collection=null;overview=null;filteredPhotos=[];
      $('#links').replaceChildren();$('#strip').replaceChildren();$('#versions').replaceChildren();
      images.clear();contrast=false;lastDefault=null;
      if(creator!==next.settings.creator){
        tags.clear();q.value='';stage.value='all';scope='all';paneOpen=true;
        $('#paneBody').scrollTop=0;
      }
      setState(next,true);lastScan=Date.now();modal.close();
      toast(creator?'已开启制作者模式':'已保存浏览设置');
    }finally{button.disabled=false;modal.oncancel=null;$('#close').disabled=false;$('#discard').disabled=false;}
  });
}
$('#settings').onclick=showSettings;
$('#market').onclick=()=>run(()=>send('market'));
function updateSteps(rows=matching()){
  const pos=rows.findIndex(t=>t.id===selected);
  const text=pos<0?'':(pos+1)+' / '+rows.length;
  $('#position').textContent=$('#stageCount').textContent=text;
  $('#stepper').hidden=creator||rows.length<2;
  for(const b of [$('#prevTheme'),$('#nextTheme'),$('#stagePrev'),$('#stageNext')])b.disabled=rows.length<2;
}
function stepTheme(direction){
  const rows=matching();
  if(!rows.length||data.trial)return;
  let i=rows.findIndex(t=>t.id===selected);
  for(let n=0;n<rows.length;n++){
    i=(i+direction+rows.length)%rows.length;
    if(!big.open||rows[i].installed!==false)break;
  }
  const item=rows[i];
  if(big.open&&item.installed===false)return big.close();
  details(item);
  $$('#gallery article').find(a=>a.dataset.key===item.id)?.scrollIntoView({block:'nearest'});
  if(big.open)renderStage();
}
function renderStage(){
  const t=byId.get(selected);
  if(!t||t.installed===false)return big.close();
  $('#stageTitle').textContent=titleOf(t);
  $('#stageLike').classList.toggle('liked',fav(t));
  $('#stageLike').title=fav(t)?'取消收藏':'收藏';
  $('#stageLayout').textContent=layout==='horizontal'?'切换竖排':'切换横排';
  $('#stageStyle').textContent=style==='light'?'切换深色':'切换浅色';
  $('#stageQuantity').value=quantity.value;
  const panel=$('#large');
  panel.style.setProperty('--tint',t.bg);
  panel.className='preview '+style;
  const src=$('#nativeImage img').getAttribute('src');
  if(src)paint(panel,src);
  else {panel.querySelector('img').removeAttribute('src');panel.classList.add($('#nativeImage').classList.contains('missing')?'missing':'waiting');}
}
function openStage(){
  if(data.trial||!selected||byId.get(selected)?.installed===false||big.open)return;
  if(contrast){contrast=false;drawPane(true);}
  big.showModal();renderStage();
}
$('#stageQuantity').innerHTML=countOptions;
$('#stageQuantity').onchange=e=>{quantity.value=e.target.value;drawPane(true);renderStage();};
$('#stageReload').onclick=()=>{drawPane(true);renderStage();};
$('#stageLayout').onclick=()=>{$('[data-layout='+(layout==='horizontal'?'vertical':'horizontal')+']').click();renderStage();};
$('#stageStyle').onclick=()=>{$('[data-style='+(style==='light'?'dark':'light')+']').click();renderStage();};
$('#stageLike').onclick=async()=>{await favorite(byId.get(selected));renderStage();};
$('#stageClose').onclick=()=>big.close();
$('#stagePrev').onclick=$('#prevTheme').onclick=()=>stepTheme(-1);
$('#stageNext').onclick=$('#nextTheme').onclick=()=>stepTheme(1);
$('#nativeImage').onclick=openStage;
$('#nativeImage').onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();openStage();}};
big.onkeydown=e=>{
  if(e.target.tagName==='SELECT')return;
  if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();stepTheme(e.key==='ArrowLeft'?-1:1);}
};
big.onclose=()=>{
  $('#large img').removeAttribute('src');
  if($('#toast').parentElement===big)document.body.appendChild($('#toast'));
};
big.onclick=e=>{if(e.target===big)big.close();};
function previewState(){
  if(!initialized||busy||modal.open||big.open||data.trial||!albumView.hidden)return null;
  return {selected,scope,paneOpen,layout,style,sort:sort.value,stage:stage.value,quantity:quantity.value,
          tags:[...tags],q:q.value,scroll:$('#scroll').scrollTop,right:$('#paneBody').scrollTop};
}
function restoreView(){
  const old=JSON.parse(new TextDecoder().decode(Uint8Array.from(atob(document.body.dataset.restore),v=>v.charCodeAt(0))));
  if(!old?.scope)return;
  if(byId.has(old.selected))selected=old.selected;
  scope=old.scope;paneOpen=old.paneOpen;q.value=old.q;tags=new Set(old.tags);
  sort.value=old.sort;stage.value=old.stage;quantity.value=old.quantity;
  layout=old.layout;style=old.style;
  $$('.tabs button').forEach(b=>b.classList.toggle('selected',b.dataset.layout===layout||b.dataset.style===style));
  renderNav();render();showPane();
  $('#scroll').scrollTop=old.scroll;$('#paneBody').scrollTop=old.right;
}
