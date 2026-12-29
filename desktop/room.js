import { $, $$, darkUi, esc, icon, room, toast } from './dom.js';
import { send } from './host.js';
import { busy, savePreference } from './tasks.js';
import { byId, data, fav, libraryState, normalize, themeOrder } from './library-state.js';
import { titleOf } from './theme-info.js';
import { groupPath } from './group-model.js';
import { refresh } from './library-refresh.js';
import { themePreview } from './theme-preview.js';

const roomText=$('#roomText'),roomList=$('#roomList');
let roomState=null,roomPending=false,roomClosing=false,resumePreviews;
const roomMessage=$('#roomMessage'),roomRetry=$('#roomRetry');
let roomSyncTimer,roomSyncing=false,roomResumeTheme=null;

// 按稿纸上的可见行编号，输入和自动折行仍由原生文本框处理。
const paper=$('#roomPaper'),rules=$('#roomRules'),roomSplit=$('#roomSplit');
let roomWidth=0,roomDrag=null;
function rulePaper(){
  if(room.hidden)return;
  const style=getComputedStyle(roomText);
  const step=Math.round(parseFloat(style.fontSize)*1.95);
  if(paper.style.getPropertyValue('--step')!==step+'px')paper.style.setProperty('--step',step+'px');
  const offset=roomText.scrollTop-parseFloat(style.paddingTop);
  const first=Math.max(0,Math.floor(offset/step));
  const count=Math.ceil(roomText.clientHeight/step)+1;
  rules.style.transform='translateY('+(first*step-offset)+'px)';
  const range=first+'-'+count;
  if(rules.dataset.range===range)return;
  rules.dataset.range=range;
  rules.textContent=Array.from({length:count},(_,i)=>String(first+i+1).padStart(2,'0')).join('\n');
}
roomText.addEventListener('scroll',rulePaper);
new ResizeObserver(rulePaper).observe(roomText);
function setPaperTone(dark){
  paper.classList.toggle('dark',dark);
  const tone=dark?'dark':'light';
  for(const item of $$('#paperTone button'))item.setAttribute('aria-pressed',String(item.dataset.tone===tone));
}
// 切换稿纸时保留正在输入的组合串和选区，不调用清风的明暗设置。
$('#paperTone').onmousedown=e=>e.preventDefault();
$('#paperTone').onclick=e=>{
  const button=e.target.closest('[data-tone]');
  if(!button)return;
  const dark=button.dataset.tone==='dark';
  setPaperTone(dark);
  if(!darkUi()&&data.settings.lightUiDarkPaper!==dark){
    data.settings.lightUiDarkPaper=dark;
    savePreference('roomPaper',{dark}).catch(e=>toast(e.message,true));
  }
  roomText.focus({preventScroll:true});
};

function sizeRoom(width=roomWidth){
  if(room.hidden)return;
  const rem=parseFloat(getComputedStyle(document.documentElement).fontSize);
  const min=Math.max(256,Math.ceil(16.7*rem));
  const max=Math.max(min,Math.min(Math.floor(room.clientWidth*.55),room.clientWidth-Math.max(390,23*rem)));
  const preferred=width||Math.max(318,Math.min(23*rem,room.clientWidth*.38));
  const actual=Math.max(min,Math.min(max,Math.round(preferred)));
  room.style.setProperty('--room-width',actual+'px');
  roomSplit.setAttribute('aria-valuemin',min);
  roomSplit.setAttribute('aria-valuemax',max);
  roomSplit.setAttribute('aria-valuenow',actual);
  return actual;
}
roomSplit.onpointerdown=e=>{
  if(e.button!==0||!e.isPrimary)return;
  e.preventDefault();
  roomDrag={x:e.clientX,width:$('#roomSide').offsetWidth};
  roomSplit.setPointerCapture(e.pointerId);
};
roomSplit.onpointermove=e=>{
  if(roomDrag&&roomSplit.hasPointerCapture(e.pointerId))roomWidth=sizeRoom(roomDrag.width+e.clientX-roomDrag.x);
};
roomSplit.onlostpointercapture=()=>{roomDrag=null;};
roomSplit.ondblclick=()=>{roomWidth=0;sizeRoom();};
roomSplit.onkeydown=e=>{
  const current=$('#roomSide').offsetWidth;
  const widths={ArrowLeft:current-12,ArrowRight:current+12,Home:1,End:room.clientWidth};
  if(!Object.hasOwn(widths,e.key))return;
  e.preventDefault();
  roomWidth=sizeRoom(widths[e.key]);
};
window.addEventListener('resize',()=>sizeRoom());

function roomTitle(key){
  return byId.has(key)?titleOf(byId.get(key)):key;
}
function roomThemes(reveal=false){
  const words=$('#roomQuery').value.split(/\s+/).map(normalize).filter(Boolean);
  const scope=$('#roomGroup').value;
  const group=data.groups.find(g=>'g:'+g.id===scope);
  const themes=data.items.filter(t=>t.installed!==false&&
    (scope!=='fav'||fav(t))&&(!group||group.members.includes(t.id))&&
    libraryState.matchesWords(t.id,words));
  // 清风可能在本次试打期间新安装并切换了主题。退出后刷新完整主题库。
  const current=roomState.values.theme;
  if(scope==='all'&&(!byId.has(current)||byId.get(current).installed===false)&&
      words.every(word=>normalize(current).includes(word)))themes.unshift({id:current,title:current});
  if(group)themes.sort(themeOrder(group,group.sort));
  const scroll=roomList.scrollTop;
  roomList.innerHTML=themes.map(t=>'<button data-theme="'+esc(t.id)+'" aria-pressed="'+(t.id===roomState.values.theme)+
    '" title="'+esc(t.id)+'"><span class="truncate">'+esc(titleOf(t))+'</span>'+
    (t.id===roomState.original.theme?'<small>原主题</small>':'')+
    (t.id===roomState.values.theme?icon('check'):'')+'</button>').join('')||'<p>没有符合条件的已安装主题</p>';
  roomList.scrollTop=scroll;
  if(reveal)roomList.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'center'});
}
function roomNumbers(el,start,end,value){
  const options=Array.from({length:end-start+1},(_,i)=>start+i);
  if(start===10)options.unshift(0);
  if(!options.includes(value))options.unshift(value);
  el.replaceChildren(...options.map(n=>new Option(n?String(n):'随主题',String(n),false,n===value)));
}
function paintRoom(state,reveal=false,sync=false){
  const previous=roomState;
  roomState=state;
  const {values,original,paused}=state;
  roomMessage.hidden=true;
  $('#roomName').textContent=roomTitle(values.theme);
  $('#roomReturn').textContent='退出后恢复「'+roomTitle(original.theme)+'」及日用设置';
  $('#roomReturn').title=$('#roomReturn').textContent;
  $('#roomStatus').textContent=paused?'已暂停 · 已恢复日用设置':'日用清风 · 切出窗口自动暂停';
  if(!sync){
    roomText.readOnly=paused;
    $('.roomSide').inert=paused;
  }
  room.classList.toggle('paused',paused);
  for(const button of $$('#roomControls [data-value]')){
    button.setAttribute('aria-pressed',String(values[button.parentElement.dataset.roomField]===button.dataset.value));
  }
  if(!sync||previous.values.count!==values.count)roomNumbers($('#roomCount'),2,10,values.count);
  if(!sync||previous.values.size!==values.size)roomNumbers($('#roomSize'),10,72,values.size);
  if(!sync||previous.values.theme!==values.theme||previous.original.theme!==original.theme)roomThemes(reveal);
}
export function roomError(message){
  roomResumeTheme=null;
  clearInterval(roomSyncTimer);
  $('#roomReason').textContent=message;
  roomMessage.hidden=false;
  $('#roomStatus').textContent='已暂停 · 继续时将重新核对清风设置';
  $('#roomReturn').textContent='';
  $('#roomReturn').title='';
  $('.roomSide').inert=true;
  roomText.readOnly=true;
}
// 只在前台试打时核对设置，不读取稿纸内容，也不打断正在进行的输入法组合。
async function syncRoom(){
  const before=roomState;
  const current=()=>before&&before===roomState&&!before.paused&&!room.hidden&&!roomClosing&&!roomPending&&roomMessage.hidden&&document.hasFocus();
  if(roomSyncing||!current())return;
  roomSyncing=true;
  try{
    const state=await send('roomSync');
    if(state&&current())paintRoom(state,state.values.theme!==before.values.theme,!state.paused);
  }catch(error){
    if(current())roomError(error.message);
  }finally{roomSyncing=false;}
}
function startRoomSync(){
  clearInterval(roomSyncTimer);
  roomSyncTimer=setInterval(syncRoom,1200);
}
roomRetry.onclick=async()=>{
  if(roomPending||roomClosing||room.hidden||roomMessage.hidden)return;
  roomPending=true;
  roomRetry.disabled=true;
  roomRetry.textContent='正在核对……';
  try{
    const state=await send('roomRetry');
    if(roomClosing||room.hidden)return;
    paintRoom(state);
    startRoomSync();
    if(!state.paused)roomText.focus({preventScroll:true});
  }catch(error){
    if(!roomClosing)roomError(error.message);
  }finally{
    roomPending=false;
    roomRetry.disabled=false;
    roomRetry.textContent='继续试打';
  }
};
export async function openRoom(){
  if(busy||roomPending||roomClosing||!room.hidden||!data.current)return;
  const target=libraryState.trialTarget;
  roomPending=true;
  resumePreviews=themePreview.pauseForTrial();
  try{
    let state=await send('roomOpen');
    roomMessage.hidden=true;
    $('#roomQuery').value=roomText.value='';
    $('#roomGroup').replaceChildren(new Option('全部主题','all'),new Option('我的收藏','fav'),
      ...data.groups.map(g=>new Option(groupPath(g),'g:'+g.id)));
    // 浅色界面共用一项稿纸偏好。深色界面每次进入用深色稿纸，手动切换只在本次生效。
    setPaperTone(darkUi()||data.settings.lightUiDarkPaper===true);
    document.body.classList.add('inRoom');
    room.hidden=false;
    startRoomSync();
    sizeRoom();
    rulePaper();
    if(target&&target.installed!==false&&target.id!==state.values.theme&&!state.paused){
      roomText.readOnly=true;
      $('.roomSide').inert=true;
      $('#roomName').textContent=roomTitle(target.id);
      $('#roomStatus').textContent='正在启用试打主题……';
      $('#roomReturn').textContent='';
      state=await send('roomUpdate',{field:'theme',value:target.id});
      if(roomClosing||room.hidden)return;
    }
    // A focus loss can overtake the first roomUpdate. The paused core has
    // restored daily settings, so only retry an unapplied selection on focus.
    if(state.paused&&target&&target.installed!==false&&target.id!==state.values.theme)roomResumeTheme=target.id;
    paintRoom(state,true);
    if(!state.paused)roomText.focus();
  }catch(error){
    if(room.hidden){resumePreviews?.();resumePreviews=null;toast(error.message,true);}
    else roomError(error.message);
  }finally{roomPending=false;}
}
async function changeRoom(field,value){
  if(roomPending||roomClosing||roomText.readOnly||room.hidden)return;
  roomPending=true;
  $('.roomSide').inert=true;
  roomText.readOnly=true;
  try{
    const state=await send(field?'roomUpdate':'roomReset',{field,value});
    if(roomClosing||room.hidden)return;
    paintRoom(state,!field);
    if(!state.paused)roomText.focus();
  }catch(error){if(!roomClosing&&!room.hidden)roomError(error.message);}
  finally{roomPending=false;}
}
export function leaveRoom(){return closeRoom(false);}
async function closeRoom(restored){
  if(roomClosing||room.hidden)return;
  roomClosing=true;
  clearInterval(roomSyncTimer);
  $('.roomSide').inert=true;
  roomText.readOnly=true;
  $('#roomExit').disabled=true;
  $('#roomStatus').textContent='正在核对清风设置……';
  try{
    const stopped=!roomMessage.hidden;
    const notice=restored?'':await send('roomExit');
    roomText.value=$('#roomQuery').value='';
    roomState=null;
    roomResumeTheme=null;
    roomList.replaceChildren();
    room.hidden=true;
    document.body.classList.remove('inRoom');
    await refresh();
    if(notice)toast(notice,true);
    else if(data.current)toast(stopped?'已结束试打':'已恢复日用设置');
    $('#openRoom')?.focus({preventScroll:true});
  }catch(error){
    roomError('日用设置尚未确认恢复。'+error.message);
  }finally{
    if(room.hidden){resumePreviews?.();resumePreviews=null;}
    roomClosing=false;$('#roomExit').disabled=false;
  }
}
export function onRoomMessage(reply){
  if(reply.roomEnded){closeRoom(true);return;}
  if(reply.id!==-2||room.hidden||roomClosing||roomPending||!roomMessage.hidden)return;
  if(reply.error)return roomError(reply.error);
  if(!reply.data)return;
  paintRoom(reply.data);
  if(reply.data.paused)return;
  const target=roomResumeTheme;
  roomResumeTheme=null;
  if(target&&target!==reply.data.values.theme)changeRoom('theme',target);
  else roomText.focus();
}
roomList.onclick=e=>{
  const item=e.target.closest('[data-theme]');
  if(item)changeRoom('theme',item.dataset.theme);
};
$('#roomControls').onclick=e=>{
  const button=e.target.closest('[data-value]');
  if(button)changeRoom(button.parentElement.dataset.roomField,button.dataset.value);
};
$('#roomControls').onchange=e=>{
  if(e.target.matches('select'))changeRoom(e.target.dataset.roomField,Number(e.target.value));
};
$('#roomGroup').onchange=$('#roomQuery').oninput=()=>roomThemes(true);
$('#roomReset').onclick=()=>changeRoom();
$('#roomClear').onclick=()=>{roomText.value='';roomText.scrollTop=0;rulePaper();roomText.focus();};
$('#roomExit').onclick=leaveRoom;

export { roomClosing, roomPending };
