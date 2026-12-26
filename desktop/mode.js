import { $, $$, big, icon, paint, settingsPane, workspaceMark } from './dom.js';
import { send } from './host.js';
import { runRead } from './tasks.js';
import {
  byId, countOptions, creator, data, fav, layout, libraryState, quantity, selected, stage, style,
  syncStageFilter, tags, view
} from './library-state.js';
import { hasLocal, themeTag, titleOf } from './theme-info.js';
import { initSidebar } from './layout-columns.js';
import { navigationHistory } from './navigation-history.js';
import { applyUiTheme, styleText } from './settings-appearance.js';
import { shortcutAction } from './shortcut-keys.js';
import { themePreview } from './theme-preview.js';

// 两个视图共用清风提供的同一份主题列表。切换模式不产生主题副本。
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
export function syncMode(s){
  document.body.classList.toggle('reader',!creator);
  syncBrand(creator);
  initSidebar(s.sidebar,s.paneWidth);
  if(settingsPane.hidden)applyUiTheme(s.uiTheme);
  styleText(document.documentElement,s.font,s.uiAxes,s.uiRenderName);
  syncStageFilter(s);
  $('#worksPanel').hidden=!creator||!hasLocal(s);
  if(!creator)stage.value='all';
  themePreview.syncDefaults(s.quantity);
}
for(const id of ['editor','market']){
  $('#'+id).onclick=e=>{if(e.isTrusted)runRead(()=>send(id));};
}
export function updateSteps(rows=libraryState.matching()){
  const pos=rows.findIndex(t=>t.id===selected);
  const text=pos<0?'':(pos+1)+' / '+rows.length;
  $('#position').textContent=$('#stageCount').textContent=text;
  big.style.setProperty('--stage-progress',pos<0?'0%':((pos+1)/rows.length*100)+'%');
  $('#stepper').hidden=creator||rows.length<2;
  for(const b of [$('#prevTheme'),$('#nextTheme'),$('#stagePrev'),$('#stageNext')])b.disabled=rows.length<2;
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
let stageRevision=0,stageWindow=-1;
$('#auxGrid').onclick=e=>{
  const button=e.target.closest('button[data-window]');
  if(!button||button.disabled)return;
  stageWindow=Number(button.dataset.window);
  openStage();
};
$('#stageWindows').onclick=e=>{
  const button=e.target.closest('[data-window]');
  if(button){stageWindow=Number(button.dataset.window);renderStage();}
};

// The dialog owns the selected window. Frames for any other surface stay in the pane.
export function stageNativeImage(url){
  if(big.open&&stageWindow<0)paint($('#large'),url);
}
export function stageAuxImage(index=stageWindow){
  if(!big.open||stageWindow<0||stageWindow!==index)return;
  const frame=themePreview.auxiliaryWindow(index),panel=$('#large');
  panel.classList.remove('missing','waiting');
  if(frame.src)paint(panel,frame.src);
  else{
    stageImage.removeAttribute('src');
    panel.classList.add(frame.missing?'missing':'waiting');
  }
}
export function renderStage(){
  const t=byId.get(selected);
  if(!t)return big.close();
  const revision=++stageRevision;
  const local=t.installed===false;
  updateSteps();
  big.classList.toggle('night',style==='dark');
  big.classList.toggle('artwork',local);
  big.classList.toggle('auxiliary',stageWindow>=0);
  $('#stageTitle').textContent=$('#stageTitle').title=titleOf(t);
  $('#stageByline').textContent=[t.author,t.version?'v'+t.version:'',local?'工程预览':!data.current?'离线预览':'',themePreview.auxiliaryWindow(stageWindow)?.name].filter(Boolean).join('  ·  ');
  $('#stageDesc').textContent=t.description;
  $('#stageTags').innerHTML=t.tags.map(name=>themeTag(name,tags)).join('');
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
    if(view==='names')themePreview.clearFrames();
    stageImage.removeAttribute('src');
    big.style.removeProperty('--hue');
    panel.classList.add('waiting');
    themePreview.thumbnail(t).then(url=>{
      if(big.open&&revision===stageRevision)paint(panel,url);
    });
    return;
  }
  if(view==='names')themePreview.drawNative(t);
  const src=$('#nativeImage img').getAttribute('src');
  if(src)paint(panel,src);
  else {stageImage.removeAttribute('src');panel.classList.add($('#nativeImage').classList.contains('missing')?'missing':'waiting');}
}
export function openStage(){
  if(!selected||big.open)return;
  themePreview.leaveComparison();
  navigationHistory.remember();big.showModal();renderStage();
}
$('#stageQuantity').innerHTML=countOptions;
function redrawStage(){
  themePreview.redrawTheme();
  renderStage();
}
$('#stageQuantity').onchange=e=>{quantity.value=e.target.value;if(view!=='names')themePreview.render();renderStage();big.focus({preventScroll:true});};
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
$('#stageClose').onclick=()=>big.close();
$('#nativeImage').onclick=openStage;
$('#nativeImage').onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();openStage();}};
big.onclose=()=>{
  ++stageRevision;
  stageWindow=-1;
  setStageFocus(false);
  big.style.removeProperty('--hue');
  stageImage.removeAttribute('src');
  if(view==='names')themePreview.clearFrames();
  if($('#toast').parentElement===big)document.body.appendChild($('#toast'));
};
big.onclick=e=>{if(e.target===big)big.close();};

export function bindStage({favorite,stepTheme,runShortcut}){
  $('#stageLike').onclick=async()=>{await favorite(byId.get(selected));renderStage();};
  $('#stagePrev').onclick=$('#prevTheme').onclick=()=>stepTheme(-1);
  $('#stageNext').onclick=$('#nextTheme').onclick=()=>stepTheme(1);
  big.onkeydown=e=>{
    if(e.target.tagName==='SELECT')return;
    if(!e.isComposing&&e.keyCode!==229&&!e.defaultPrevented&&shortcutAction(e)==='clearTags'){
      runShortcut(e);return;
    }
    if(e.key.toLowerCase()==='f'&&!e.ctrlKey&&!e.altKey&&!e.metaKey&&!e.repeat){e.preventDefault();$('#stageFocus').click();return;}
    if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();stepTheme(e.key==='ArrowLeft'?-1:1);}
  };
}
