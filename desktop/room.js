const room=$('#room'),roomText=$('#roomText'),roomList=$('#roomList');
let roomState=null,roomPending=false,roomClosing=false;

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
// 切换稿纸时保留正在输入的组合串和选区，不调用清风的明暗设置。
$('#paperTone').onmousedown=e=>e.preventDefault();
$('#paperTone').onclick=e=>{
  const button=e.target.closest('[data-tone]');
  if(!button)return;
  paper.classList.toggle('dark',button.dataset.tone==='dark');
  for(const item of $$('#paperTone button'))item.setAttribute('aria-pressed',String(item===button));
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
    words.every(word=>searchTerms.get(t.id).some(field=>field.includes(word))));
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
function paintRoom(state,reveal=false){
  roomState=state;
  const {values,original,paused}=state;
  $('#roomName').textContent=roomTitle(values.theme);
  $('#roomReturn').textContent='退出后恢复「'+roomTitle(original.theme)+'」及原设置';
  $('#roomReturn').title=$('#roomReturn').textContent;
  $('#roomStatus').textContent=paused?'已暂停 · 已恢复日用设置':'日用清风 · 切出窗口自动暂停';
  roomText.readOnly=paused;
  $('.roomSide').inert=paused;
  room.classList.toggle('paused',paused);
  for(const button of $$('#roomControls [data-value]')){
    button.setAttribute('aria-pressed',String(values[button.parentElement.dataset.roomField]===button.dataset.value));
  }
  roomNumbers($('#roomCount'),2,10,values.count);
  roomNumbers($('#roomSize'),10,72,values.size);
  roomThemes(reveal);
}
function roomError(message){
  $('#roomMessage').textContent=message;
  $('#roomMessage').hidden=false;
  $('#roomStatus').textContent='试打已停止';
  $('#roomReturn').textContent='';
  $('.roomSide').inert=true;
  roomText.readOnly=true;
}
async function openRoom(){
  if(busy||roomPending||!room.hidden||!data.current)return;
  roomPending=true;
  try{
    const state=await send('roomOpen');
    $('#roomMessage').hidden=true;
    $('#roomQuery').value=roomText.value='';
    $('#roomGroup').replaceChildren(new Option('全部主题','all'),new Option('我的收藏','fav'),
      ...data.groups.map(g=>new Option(g.name,'g:'+g.id)));
    document.body.classList.add('inRoom');
    room.hidden=false;
    sizeRoom();
    rulePaper();
    paintRoom(state,true);
    roomText.focus();
  }catch(error){
    if(room.hidden)toast(error.message,true);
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
    if(roomClosing)return;
    paintRoom(state,!field);
    if(!state.paused)roomText.focus();
  }catch(error){roomError(error.message);}
  finally{roomPending=false;}
}
async function leaveRoom(){
  if(roomClosing||room.hidden)return;
  roomClosing=true;
  $('.roomSide').inert=true;
  roomText.readOnly=true;
  $('#roomExit').disabled=true;
  $('#roomStatus').textContent='正在核对清风设置…';
  try{
    const stopped=!$('#roomMessage').hidden;
    const notice=await send('roomExit');
    roomText.value=$('#roomQuery').value='';
    roomState=null;
    roomList.replaceChildren();
    room.hidden=true;
    document.body.classList.remove('inRoom');
    await refresh();
    if(notice)toast(notice,true);
    else if(data.current)toast(stopped?'已结束试打':'已恢复试打前的设置');
    $('#openRoom')?.focus({preventScroll:true});
  }catch(error){
    roomError('尚未确认恢复，请连接清风后再次点击「退出试打」。'+error.message);
  }finally{roomClosing=false;$('#roomExit').disabled=false;}
}
bridge.addEventListener('message',({data:reply})=>{
  if(reply.id!==-2||room.hidden||roomClosing)return;
  if(reply.error)return roomError(reply.error);
  if(!reply.data)return;
  paintRoom(reply.data);
  if(!reply.data.paused)roomText.focus();
});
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
