import { $, aside, toast } from './dom.js';
import { savePreference } from './tasks.js';
import { data, pane } from './library-state.js';
import { dictionaryWorkspace } from './dictionary-workspace.js';

// 左右栏独立保存用户指定的宽度。窗口缩小时只约束显示值，不覆盖偏好。
const split=$('#split'), paneSplit=$('#paneSplit');
const minSide=88, railWidth=60, minPane=264, minLibrary=376;
let sidebar=null, paneWidth=0, drag=null;
export function initSidebar(prefs,detailWidth){
  if(sidebar)return;
  sidebar={...prefs};
  paneWidth=detailWidth||0;
  paintColumns();
}
function sideLimit(){return Math.max(minSide,Math.min(360,innerWidth-minLibrary-minPane));}
function paneLimit(left){
  // 分隔条位于详情栏内，画廊与详情栏之间不再预扣外边距。
  return Math.max(minPane,Math.min(760,innerWidth-left-minLibrary));
}
export function rangeValue(handle,width,min,max){
  handle.setAttribute('aria-valuenow',width);
  handle.setAttribute('aria-valuemin',min);
  handle.setAttribute('aria-valuemax',max);
}
function paintColumns(){
  const iconOnly=sidebar.collapsed;
  const preferred=sidebar.width||Math.min(128,Math.round(innerWidth*.065));
  const width=iconOnly?railWidth:Math.max(minSide,Math.min(preferred,sideLimit()));
  aside.style.width=width+'px';
  aside.classList.toggle('rail',iconOnly);
  aside.classList.toggle('tight',width<193);
  $('#collapseNav').title=iconOnly?'展开侧栏':'收起侧栏';
  $('#collapseNav').setAttribute('aria-label',$('#collapseNav').title);
  rangeValue(split,width,iconOnly?railWidth:minSide,sideLimit());
  split.setAttribute('aria-valuetext',iconOnly?'仅图标':width+' 像素，显示文字');
  const automatic=Math.max(288,Math.min(520,Math.round((innerWidth-width)*.30)));
  const right=Math.min(paneWidth||automatic,paneLimit(width));
  pane.style.setProperty('--pane-width',right+'px');
  rangeValue(paneSplit,right,minPane,paneLimit(width));
  dictionaryWorkspace.updateLayout();
}
function saveSide(){
  return savePreference('sidebar',sidebar).catch(e=>{
    const oldServer=e.message==='无效的侧栏宽度。'&&sidebar.width>0&&sidebar.width<156;
    toast(oldServer?'当前窗口已调窄。重新打开 WTM 后即可保存窄侧栏宽度。':e.message,true);
  });
}
function savePane(){
  if(data.settings.paneWidth===undefined){
    toast('重新打开 WTM 后即可保存详情栏宽度。');return;
  }
  savePreference('paneWidth',{width:paneWidth}).catch(e=>toast(e.message,true));
}
function resizeSide(x){
  sidebar.width=Math.max(minSide,Math.min(sideLimit(),Math.round(x)));
  sidebar.collapsed=false;
  paintColumns();
}
function resizePane(x){
  paneWidth=Math.max(minPane,Math.min(paneLimit(aside.offsetWidth),Math.round(x)));
  paintColumns();
}
$('#collapseNav').onclick=()=>{sidebar.collapsed=!sidebar.collapsed;paintColumns();saveSide();};
export function bindColumn(handle,column,direction,resize,save,reset){
  handle.onpointerdown=e=>{
    if(e.button!==0||!sidebar||drag)return;
    drag={id:e.pointerId,handle,pos:e.clientX,width:column.offsetWidth};
    handle.setPointerCapture(e.pointerId);
  };
  handle.onpointermove=e=>{
    if(drag?.handle!==handle||drag.id!==e.pointerId)return;
    const delta=(e.clientX-drag.pos)*direction;
    if(!drag.moved&&Math.abs(delta)<=2)return;
    if(drag.width===railWidth&&delta<=0)return;
    drag.moved=true;
    resize(drag.width+delta);
  };
  handle.onlostpointercapture=e=>{
    if(drag?.handle!==handle||drag.id!==e.pointerId)return;
    if(drag.moved)save();
    drag=null;
  };
  handle.ondblclick=()=>{reset();paintColumns();save();};
  handle.onkeydown=e=>{
    if(e.key==='Enter'&&handle===split){e.preventDefault();$('#collapseNav').click();return;}
    if(!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return;
    e.preventDefault();e.stopPropagation();
    if(handle===split&&sidebar.collapsed&&e.key==='ArrowLeft')return;
    resize(e.key==='Home'?0:e.key==='End'?Infinity:column.offsetWidth+direction*(e.key==='ArrowLeft'?-12:12));
    save();
  };
}
bindColumn(split,aside,1,resizeSide,saveSide,()=>{sidebar={width:0,collapsed:false};});
bindColumn(paneSplit,pane,-1,resizePane,savePane,()=>{paneWidth=0;});
window.addEventListener('resize',()=>{if(sidebar)paintColumns();});

export { sidebar };
