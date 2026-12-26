import { $$, room, settingsPane, toast } from './dom.js';
import { initialized } from './library-state.js';

// 导航历史仅记本窗口的浏览位置，恢复时不调用使用、安装或试打命令。
let navigationHistory;
export function initNavigationHistory({capture,applyPosition,navigate}){
  const limit=100;
  const past=[],future=[];
  let travelling=false,skipRecording=false;

  function withoutRecording(fn){
    const old=skipRecording;
    skipRecording=true;
    try{return fn();}finally{skipRecording=old;}
  }
  function updateButtons(){
    for(const button of $$('[data-travel]')){
      const stack=button.dataset.travel==='1'?future:past;
      button.disabled=travelling||!stack.length;
    }
  }
  function reset(){
    past.length=future.length=0;
    updateButtons();
  }
  function remember(){
    if(skipRecording||travelling||!initialized||!room.hidden)return;
    const position=capture();
    if(position.identity!==past.at(-1)?.identity)past.push(position);
    if(past.length>limit)past.shift();
    future.length=0;
    updateButtons();
  }

  async function restore(position){
    if(travelling)return;
    travelling=true;
    updateButtons();
    try{await applyPosition(position);}
    finally{travelling=false;updateButtons();}
  }

  function go(delta){return navigate(delta,move);}
  async function move(delta){
    const from=delta<0?past:future,to=delta<0?future:past,here=capture();
    while(from.at(-1)?.identity===here.identity)from.pop();
    if(!from.length)return updateButtons();
    try{
      await restore(from.at(-1));
      from.pop();
      to.push(here);
    }catch(error){toast(error.message,true);}
    finally{updateButtons();}
  }

  for(const button of $$('[data-travel]'))button.onclick=()=>go(+button.dataset.travel);
  for(const type of ['mousedown','mouseup','auxclick'])window.addEventListener(type,e=>{
    if(e.button!==3&&e.button!==4)return;
    e.preventDefault();e.stopPropagation();
    if(type==='mouseup')go(e.button===3?-1:1);
  },true);
  window.addEventListener('keydown',e=>{
    if(e.isComposing||e.ctrlKey||e.shiftKey||e.metaKey||!settingsPane.hidden&&e.target.closest?.('#keyPrefs'))return;
    const direction=({'BrowserBack':-1,'BrowserForward':1})[e.key]||
      (e.altKey&&({'ArrowLeft':-1,'ArrowRight':1})[e.key]);
    if(direction){
      e.preventDefault();e.stopImmediatePropagation();
      if(!e.repeat)go(direction);
    }
  },true);

  navigationHistory={
    remember,withoutRecording,reset,go,capture,restore,
    get travelling(){return travelling;},
    get backCount(){return past.length;},
    get forwardCount(){return future.length;}
  };
}

export { navigationHistory };
