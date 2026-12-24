// 两个视图共用清风提供的同一份主题列表。切换模式不产生主题副本。
const big=$('#stageView');
const countOptions=quantity.innerHTML;
let lastDefault;
// 同一缕风，工作台用笔尖起笔。侧栏与设置里的模式选择共用图形。
function workspaceMark(studio){
  const wind='<path d="M1 16C9 4 23 21 27 11C28.4 6.8 23.1 5.7 22.6 9.8C20.2 5.2 27.1 2.2 29.5 6.8C32.7 13.1 26 19.1 17.8 16.6C10.1 14.1 7.6 12.4 1 16Z"/>'+
    '<path d="M1 22.4C7.8 10.6 20 25.4 27.7 18C22 30.9 9 16.3 1 22.4Z"/>'+
    '<path class="windTail" d="M2.5 28C8.2 18.1 16 30 22 25.4C17.8 34 8.9 23.4 2.5 28Z"/>';
  const nib='<path fill-rule="evenodd" d="M4 21.8L8.1 9.1 16 7.1 24.9 16 22.9 23.9 10.4 27 6.1 24.1 13.6 16.6A2.7 2.7 0 1 0 12 15L4 22.9Z"/>'+
    '<path class="windTail" d="M17.5 5.8L21 2.3Q22.3 1 23.6 2.3L29.7 8.4Q31 9.7 29.7 11L26.2 14.5Z"/>'+
    '<path d="M1 30C8.5 23.5 21 34.6 31 24.2C24.7 36.6 9.9 27.2 1 30Z"/>';
  return '<svg class="workspaceMark" aria-hidden="true" viewBox="0 0 32 32" fill="currentColor">'+(studio?nib:wind)+'</svg>';
}
function syncBrand(studio){
  const brand=$('.brand'),name=studio?'WTM 工作台':'WTM';
  const line=studio?'管理主题工程、素材与版本':'为清风输入法打造的主题画廊与管理工具';
  if(brand.dataset.studio===String(studio))return;
  brand.dataset.studio=String(studio);
  brand.querySelector('svg')?.remove();
  brand.insertAdjacentHTML('afterbegin',workspaceMark(studio));
  brand.querySelector('small').textContent=line;
  brand.title=name+'\n'+line;
  brand.setAttribute('aria-label',name+'，'+line);
}
function syncMode(s){
  creator=s.creator;
  document.body.classList.toggle('reader',!creator);
  syncBrand(creator);
  initSidebar(s.sidebar,s.paneWidth);
  if(settingsPane.hidden)applyUiTheme(s.uiTheme);
  styleText(document.documentElement,s.font,s.uiAxes,s.uiRenderName);
  syncStageFilter(s);
  $('#worksPanel').hidden=!creator||!hasLocal(s);
  if(!creator){
    stage.value='all';
    contrast=false;
  }
  if(s.quantity!==lastDefault){quantity.value=lastDefault=s.quantity;}
}
/*PREFERENCES*/
$('#settings').onclick=()=>settingsPane.hidden?showSettings():$('#exitSettings').click();
for(const id of ['editor','market']){
  $('#'+id).onclick=e=>{if(e.isTrusted)run(()=>send(id));};
}
function updateSteps(rows=matching()){
  const pos=rows.findIndex(t=>t.id===selected);
  const text=pos<0?'':(pos+1)+' / '+rows.length;
  $('#position').textContent=$('#stageCount').textContent=text;
  big.style.setProperty('--stage-progress',pos<0?'0%':((pos+1)/rows.length*100)+'%');
  $('#stepper').hidden=creator||rows.length<2;
  for(const b of [$('#prevTheme'),$('#nextTheme'),$('#stagePrev'),$('#stageNext')])b.disabled=rows.length<2;
}
function stepTheme(direction){
  const rows=matching();
  if(!rows.length)return;
  let i=rows.findIndex(t=>t.id===selected);
  i=(i+direction+rows.length)%rows.length;
  const item=rows[i];
  if(big.open&&view==='names'){remember();selected=item.id;}
  else details(item);
  const target=$$('#gallery [data-key]').find(a=>a.dataset.key===item.id);
  (target?.closest('.nameRow')||target)?.scrollIntoView({block:'nearest'});
  if(big.open)renderStage();
}
// 只采样原生预览的色相，避免修改候选窗的实际颜色或将图片另存到磁盘。
const stageImage=$('#large img');
stageImage.onload=()=>{
  // 小尺寸提示和工具栏在大屏上限制放大倍数，纯图模式仍可铺满。
  stageImage.style.setProperty('--window-width',stageImage.naturalWidth*1.5/devicePixelRatio+'px');
  if(!big.open||!(stageImage.src.startsWith('data:image/')||stageImage.src.startsWith('wtm-local://app/previews/')))return;
  const canvas=document.createElement('canvas');
  canvas.width=64;canvas.height=32;
  const ctx=canvas.getContext('2d');
  ctx.drawImage(stageImage,0,0,64,32);
  const pixels=ctx.getImageData(0,0,64,32).data;
  let x=0,y=0;
  for(let i=0;i<pixels.length;i+=4){
    const r=pixels[i],g=pixels[i+1],b=pixels[i+2],a=pixels[i+3]/255;
    const chroma=Math.max(r,g,b)-Math.min(r,g,b);
    if(a<.3||chroma<14)continue;
    x+=(2*r-g-b)*chroma*a;y+=Math.sqrt(3)*(g-b)*chroma*a;
  }
  const hue=Math.hypot(x,y)>1000?Math.round(Math.atan2(y,x)*180/Math.PI):164;
  big.style.setProperty('--hue',hue);
};
let stageRevision=0;
function renderStage(){
  const t=byId.get(selected);
  if(!t)return big.close();
  const revision=++stageRevision;
  const local=t.installed===false;
  updateSteps();
  big.classList.toggle('night',style==='dark');
  big.classList.toggle('artwork',local);
  big.classList.toggle('auxiliary',stageWindow>=0);
  $('#stageTitle').textContent=$('#stageTitle').title=titleOf(t);
  $('#stageByline').textContent=[t.author,t.version?'v'+t.version:'',local?'工程预览':!data.current?'离线预览':'',windowNames[stageWindow]].filter(Boolean).join('  ·  ');
  $('#stageDesc').textContent=t.description;
  $('#stageTags').innerHTML=t.tags.map(themeTag).join('');
  $('#stageInfo').hidden=!t.description&&!t.tags.length;$('#stageInfo').scrollTop=0;
  $('#stageLike').classList.toggle('liked',fav(t));
  $('#stageLike').title=fav(t)?'取消收藏':'收藏';
  for(const b of $$('[data-stage-layout]'))b.setAttribute('aria-pressed',b.dataset.stageLayout===layout);
  for(const b of $$('[data-stage-style]'))b.setAttribute('aria-pressed',b.dataset.stageStyle===style);
  $('.stageControls').hidden=(local||!data.current)&&!data.settings.windows;
  $('[data-stage-layout=expanded]').hidden=!data.settings.windows;
  $('[data-stage-layout]').parentElement.hidden=stageWindow>=0;
  $('#stageWindows').hidden=stageWindow<0;
  $('#stageQuantity').hidden=stageWindow>=0;
  for(const b of $$('#stageWindows button'))b.setAttribute('aria-pressed',Number(b.dataset.window)===stageWindow);
  $('#stageQuantity').value=quantity.value;
  const panel=$('#large');
  panel.className='preview '+style;
  if(stageWindow>=0){stageAuxImage();return;}
  if(local&&!data.settings.windows){
    if(view==='names')clearPaneFrames();
    stageImage.removeAttribute('src');
    big.style.removeProperty('--hue');
    panel.classList.add('waiting');
    imageFor(t,'horizontal','light').then(url=>{
      if(big.open&&revision===stageRevision)paint(panel,url);
    });
    return;
  }
  if(view==='names')drawNative(t,false);
  const src=$('#nativeImage img').getAttribute('src');
  if(src)paint(panel,src);
  else {stageImage.removeAttribute('src');panel.classList.add($('#nativeImage').classList.contains('missing')?'missing':'waiting');}
}
function openStage(){
  if(!selected||big.open)return;
  if(contrast){contrast=false;drawPane();}
  remember();big.showModal();renderStage();
}
$('#stageQuantity').innerHTML=countOptions;
function redrawStage(){
  redrawTheme();
  renderStage();
}
$('#stageQuantity').onchange=e=>{quantity.value=e.target.value;if(view!=='names')drawPane();renderStage();big.focus({preventScroll:true});};
$('#stageReload').onclick=redrawStage;
for(const b of $$('[data-stage-layout],[data-stage-style]'))b.onclick=()=>{
  const {stageLayout,stageStyle}=b.dataset;
  const target=stageLayout?'[data-layout='+stageLayout+']':'[data-style='+stageStyle+']';
  if($(target).classList.contains('selected'))return;
  $(target).click();renderStage();
};
function setStageFocus(on){
  big.classList.toggle('focusArt',on);
  const button=$('#stageFocus');
  button.setAttribute('aria-pressed',on);
  button.title=on?'显示详情 (F)':'纯图模式 (F)';
  button.innerHTML=icon(on?'collapse':'expand');
}
$('#stageFocus').onclick=()=>setStageFocus(!big.classList.contains('focusArt'));
$('#stageLike').onclick=async()=>{await favorite(byId.get(selected));renderStage();};
$('#stageClose').onclick=()=>big.close();
$('#stagePrev').onclick=$('#prevTheme').onclick=()=>stepTheme(-1);
$('#stageNext').onclick=$('#nextTheme').onclick=()=>stepTheme(1);
$('#nativeImage').onclick=openStage;
$('#nativeImage').onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();openStage();}};
big.onkeydown=e=>{
  if(e.target.tagName==='SELECT')return;
  if(!e.isComposing&&e.keyCode!==229&&!e.defaultPrevented&&shortcutAction(e)==='clearTags'){
    runShortcut(e);return;
  }
  if(e.key.toLowerCase()==='f'&&!e.ctrlKey&&!e.altKey&&!e.metaKey&&!e.repeat){e.preventDefault();$('#stageFocus').click();return;}
  if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();stepTheme(e.key==='ArrowLeft'?-1:1);}
};
big.onclose=()=>{
  ++stageRevision;
  stageWindow=-1;
  setStageFocus(false);
  big.style.removeProperty('--hue');
  stageImage.removeAttribute('src');
  if(view==='names')clearPaneFrames();
  if($('#toast').parentElement===big)document.body.appendChild($('#toast'));
};
big.onclick=e=>{if(e.target===big)big.close();};
function previewState(){
  if(!room.hidden||roomPending||metaDrafts.size||themeConfig.draftCount||reading.active||!$('#phrasePage').hidden||!$('#groupPhrasePane').hidden)return null;
  if(!initialized||busy||modal.open||big.open||!settingsPane.hidden||!albumView.hidden||navDrag||groupDrag||$('#groupDraft'))return null;
  return {selected,scope,paneOpen,layout,style,sort:sort.value,stage:stage.value,licenseScope,quantity:quantity.value,
          tags:[...tags],q:q.value,scroll:$('#scroll').scrollTop,right:$('#paneBody').scrollTop};
}
function restoreView(){
  const old=JSON.parse(new TextDecoder().decode(Uint8Array.from(atob(document.body.dataset.restore),v=>v.charCodeAt(0))));
  if(!old?.scope)return;
  if(byId.has(old.selected))selected=old.selected;
  scope=old.scope;paneOpen=old.paneOpen;q.value=old.q;tags=new Set(old.tags);
  validateScope();
  sort.value=old.sort;stage.value=old.stage;licenseScope=old.licenseScope||'all';quantity.value=old.quantity;
  layout=old.layout;style=old.style;
  $$('.tabs button[data-layout],.tabs button[data-style]').forEach(b=>b.classList.toggle('selected',b.dataset.layout===layout||b.dataset.style===style));
  renderNav();render();showPane();
  $('#scroll').scrollTop=old.scroll;$('#paneBody').scrollTop=old.right;
}
