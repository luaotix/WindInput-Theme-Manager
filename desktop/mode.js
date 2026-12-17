// 两个视图共用清风提供的同一份主题列表。切换模式不产生主题副本。
const big=$('#stageView');
const countOptions=quantity.innerHTML;
let lastDefault;
function syncMode(s){
  creator=s.creator;preview=s.preview;
  document.body.classList.toggle('reader',!creator);
  document.body.classList.toggle('previewBuild',preview);
  $('#brandMode').textContent=creator?'制作模式':'浏览模式';
  $('.brand').title='{{WTM_NAME}} · {{WTM_EN}} ({{WTM_SHORT}}) · {{WTM_VERSION}}';
  initSidebar(s.sidebar,s.paneWidth);
  if(settingsPane.hidden)applyUiTheme(s.uiTheme);
  styleText(document.documentElement,s.font);
  $('#stage').hidden=!creator;
  $('#worksPanel').hidden=!creator||!hasLocal(s);
  $('#settings').disabled=!!data.trial;
  if(!creator){
    if(['mine','local','shelf'].includes(scope)||scope.startsWith('s:'))scope='all';
    stage.value='all';
    contrast=false;
  }
  if(s.quantity!==lastDefault){quantity.value=lastDefault=s.quantity;}
}
/*PREFERENCES*/
$('#settings').onclick=()=>settingsPane.hidden?showSettings():$('#exitSettings').click();
$('#editor').onclick=()=>run(()=>send('editor'));
$('#market').onclick=()=>run(()=>send('market'));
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
  if(!rows.length||data.trial)return;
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
  if(!big.open||!stageImage.src.startsWith('data:image/'))return;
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
  $('#stageTitle').textContent=$('#stageTitle').title=titleOf(t);
  $('#stageByline').textContent=[t.author,t.version?'v'+t.version:'',local?'工程图片':!data.current?'离线预览':''].filter(Boolean).join('  ·  ');
  $('#stageDesc').textContent=t.description;
  $('#stageTags').innerHTML=t.tags.map(tag=>'<span>'+esc(tag)+'</span>').join('');
  $('#stageInfo').hidden=!t.description&&!t.tags.length;$('#stageInfo').scrollTop=0;
  $('#stageLike').classList.toggle('liked',fav(t));
  $('#stageLike').title=fav(t)?'取消收藏':'收藏';
  for(const b of $$('[data-stage-layout]'))b.setAttribute('aria-pressed',b.dataset.stageLayout===layout);
  for(const b of $$('[data-stage-style]'))b.setAttribute('aria-pressed',b.dataset.stageStyle===style);
  $('.stageControls').hidden=local||!data.current;
  $('#stageQuantity').value=quantity.value;
  const panel=$('#large');
  panel.className='preview '+style;
  if(local){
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
  if(data.trial||!selected||big.open)return;
  if(contrast){contrast=false;drawPane(true);}
  remember();big.showModal();renderStage();
}
$('#stageQuantity').innerHTML=countOptions;
function redrawStage(){
  if(view==='names')drawNative(byId.get(selected),true);else drawPane(true);
  renderStage();
}
$('#stageQuantity').onchange=e=>{quantity.value=e.target.value;redrawStage();big.focus({preventScroll:true});};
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
  if(e.key.toLowerCase()==='f'&&!e.ctrlKey&&!e.altKey&&!e.metaKey&&!e.repeat){e.preventDefault();$('#stageFocus').click();return;}
  if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();stepTheme(e.key==='ArrowLeft'?-1:1);}
};
big.onclose=()=>{
  ++stageRevision;
  setStageFocus(false);
  big.style.removeProperty('--hue');
  stageImage.removeAttribute('src');
  if(view==='names')clearPaneFrames();
  if($('#toast').parentElement===big)document.body.appendChild($('#toast'));
};
big.onclick=e=>{if(e.target===big)big.close();};
function previewState(){
  if(!room.hidden||roomPending||metaDrafts.size)return null;
  if(!initialized||busy||modal.open||big.open||!settingsPane.hidden||data.trial||!albumView.hidden||navDrag||groupDrag||$('#groupDraft'))return null;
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
