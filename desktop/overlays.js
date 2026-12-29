import { $ } from './dom.js';
import { hideDrop } from './drop-hint.js';

// 只有当前可见的最上层响应 Esc。按钮本身仍负责取消、清理令牌等业务动作。
export const overlayStack=(()=>{
  const layers=[],locks=new Map();
  function lockBehind(element){
    const owner=locks.get(element);
    if(owner){owner.count++;return;}
    locks.set(element,{count:1,inert:element.inert});
    element.inert=true;
  }
  function unlockBehind(element){
    const owner=locks.get(element);
    if(--owner.count)return;
    element.inert=owner.inert;
    locks.delete(element);
  }
  function remove(layer,restoreFocus=false){
    const index=layers.indexOf(layer);
    if(index<0)return;
    const covered=layers.slice(index+1).some(visible);
    layers.splice(index,1);
    layer.locksBehind.forEach(unlockBehind);
    if(restoreFocus&&!covered){
      const field=typeof layer.returnFocus==='function'?layer.returnFocus():layer.returnFocus;
      if(field?.isConnected&&!field.closest('[inert],[hidden]'))field.focus({preventScroll:true});
    }
  }
  function visible({element,saving}){
    return saving||element.isConnected&&!element.closest('[inert],[hidden]')&&element.getClientRects().length>0;
  }
  function prune(){
    // A list redraw can remove a confirmation without clicking its buttons.
    for(const layer of [...layers])if(!layer.saving&&!layer.element.isConnected)remove(layer);
  }
  function top(){
    if(!layers.length)return null;
    prune();
    const dialog=$('dialog[open]');
    return layers.findLast(layer=>visible(layer)&&(!dialog||dialog.contains(layer.element)));
  }
  function push({element,onEscape,returnFocus=document.activeElement,locksBehind=[],blocking=false,saving=false}){
    prune();
    if(!saving)close(element);
    const layer={element,onEscape,returnFocus,locksBehind,blocking,saving};
    layers.push(layer);
    locksBehind.forEach(lockBehind);
    hideDrop();
    return (restoreFocus=false)=>remove(layer,restoreFocus);
  }
  function close(element,restoreFocus=false){
    const layer=layers.find(item=>!item.saving&&item.element===element);
    if(layer)remove(layer,restoreFocus);
  }
  function hide(element,restoreFocus=false){
    element.hidden=true;
    close(element,restoreFocus);
  }
  function confirm(element,cancel,returnFocus,locksBehind=[]){
    return push({element,onEscape:()=>cancel.click(),returnFocus,locksBehind});
  }
  // A save lock always ends in finally, even if the editor was replaced.
  function lock(element,...also){
    return push({element,locksBehind:[element,...also],blocking:true,saving:true});
  }
  window.addEventListener('keydown',e=>{
    // 可定制的下拉菜单在页面内接收按键。让浏览器处理选项导航和取消，保留后面的页面。
    if(e.target.closest?.(':is(select:open)')){e.stopImmediatePropagation();return;}
    if(e.key!=='Escape'||e.defaultPrevented||e.isComposing||e.keyCode===229)return;
    const layer=top();
    if(!layer||!layer.blocking&&$(':popover-open'))return;
    e.preventDefault();
    e.stopImmediatePropagation();
    if(!e.repeat)layer.onEscape?.();
  },true);
  return {
    push,confirm,close,hide,lock,prune,
    get active(){return !!top();},
    get blocking(){
      if(!layers.length)return false;
      prune();
      return layers.some(layer=>layer.blocking&&visible(layer));
    }
  };
})();
