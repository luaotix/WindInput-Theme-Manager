import { $, aside, room, settingsPane, toast } from './dom.js';
import { bridge, send } from './host.js';
import { data } from './library-state.js';
import { refreshThemeCounts } from './theme-counts.js';

// WTM 管理词库窗口的入口和占位。WDM 在自己的 WebView 中处理词库内容、草稿和保存。
export const dictionaryWorkspace=(()=>{
  const placeholder=$('#dictionaryPage');
  let page=null; // null、browse 或 settings
  let leaving=null,leaveRequest=0,mountId=0,versions=null;
  let ready=false,enabled=false,program='',preparation=null;

  function prepare(){
    if(!preparation){
      const pending=send('openDictionary');
      preparation=pending;
      pending.catch(()=>{if(preparation===pending)preparation=null;});
    }
    return preparation;
  }
  function syncAvailability(settings){
    if(!ready||!settings)return;
    const nextProgram=settings.program||settings.detected||'';
    if(enabled===!!settings.dictionaryEnabled&&program===nextProgram)return;
    program=nextProgram;
    if(enabled&&!page){
      preparation=null;
      bridge.notify({op:'releaseDictionary'});
    }
    enabled=!!settings.dictionaryEnabled;
    if(!enabled)return;
    requestIdleCallback(()=>{
      // 预加载失败时保留菜单，主动进入时再试并在页面内提示。
      if(enabled&&room.hidden)prepare().catch(()=>{});
    },{timeout:750});
  }

  function bounds(){
    return {
      left:Math.round(aside.getBoundingClientRect().right*devicePixelRatio),
      top:page==='settings'?Math.round($('#prefScroll').getBoundingClientRect().top*devicePixelRatio):0
    };
  }
  function updateLayout(){
    if(page)bridge.notify({op:'dictionaryLayout',args:bounds()});
  }
  const resize=new ResizeObserver(()=>{
    if(page==='settings')updateLayout();
  });
  function markNavigation(){
    const button=$('#openDictionary');
    if(!button)return;
    button.classList.toggle('selected',page==='browse');
    if(page==='browse')button.setAttribute('aria-current','page');
    else button.removeAttribute('aria-current');
  }
  function display(next){
    mountId++;
    const leavingSettings=page==='settings'&&!next;
    page=next;
    placeholder.hidden=page!=='browse';
    $('main').hidden=!!page||!settingsPane.hidden;
    resize.disconnect();
    if(page==='settings')resize.observe($('#prefScroll'));
    if(leavingSettings)settingsPane.selectTab?.('general');
    document.body.classList.toggle('dictionaryOpen',!!page);
    markNavigation();
  }
  function showFailure(message){
    preparation=null;
    if(page){display(null);toast(message,true);}
  }
  async function mount(){
    // 切页后不再处理旧请求。宿主在预加载后换过实例时，重新准备一次。
    const id=mountId;
    try{
      for(let attempt=0;attempt<2;attempt++){
        await prepare();
        if(id!==mountId)return;
        if(await send('showDictionary',{...bounds(),options:page==='settings',font:data.settings.font}))return;
        if(id!==mountId)return;
        preparation=null;
      }
      throw new Error('词库界面有变动，请重新进入。');
    }catch(err){
      if(id===mountId)showFailure(err.message);
    }
  }
  function open(target){
    display(target);
    mount();
  }
  async function hide(){
    try{
      if(!await send('hideDictionary'))return false;
      display(null);
      refreshThemeCounts();
      return true;
    }catch(err){toast(err.message,true);return false;}
  }
  // 侧栏切页、排序和分组菜单共用同一次草稿确认。只有最后一个入口接续操作。
  async function leave(){
    const request=++leaveRequest;
    leaving??=hide().finally(()=>{leaving=null;});
    return await leaving&&request===leaveRequest;
  }

  function onMessage(message,workspaceRouter,showDictionaryVersion){
    if(message.dictionaryVersions){
      versions=message.dictionaryVersions;
      showDictionaryVersion();
    }
    if(message.dictionaryGeneral&&page)workspaceRouter.go('settings',{tab:'general',focusProgram:true});
    if(message.dictionaryBrowse&&page==='settings')workspaceRouter.go('openDictionary');
    if(message.dictionarySettings&&page)workspaceRouter.toggleSettings();
    if(message.dictionaryFailure)showFailure(message.dictionaryFailure);
  }

  return {
    onMessage,
    start(settings){ready=true;syncAvailability(settings);},
    syncAvailability,open,leave,updateLayout,markNavigation,
    get active(){return !!page;},
    get leaving(){return !!leaving;},
    get showingSettings(){return page==='settings';},
    get versions(){return versions;}
  };
})();
