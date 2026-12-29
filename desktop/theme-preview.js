import { $, $$, big, paint, toast } from './dom.js';
import { send } from './host.js';
import {
  byId, countOptions, data, defaultPreviewLayout, layout, pane, quantity, selected, style, view
} from './library-state.js';
import { themeConfig } from './reader.js';
import { scenes } from './preview-scenes.js';

// 候选窗与对照共用一处，工具栏按需独立请求。切换主题后忽略旧回复。
function previewChannel(report){
  let current=null;
  function stop(){
    const previous=current;
    current=null;
    clearTimeout(previous?.timer);
    previous?.controller.abort();
  }
  function begin(key,force){
    if(!force&&current?.key===key)return null;
    stop();
    const controller=new AbortController();
    const request={
      key,warnings:new Map(),controller,
      get active(){return current===request;},
      // Providers can report progress and observe cancellation, but do not
      // control the request key, timers or the lifetime of a sibling request.
      context:{
        signal:controller.signal,
        get active(){return !controller.signal.aborted;},
        message(text){if(request.active)report(text);}
      },
      schedule(draw){
        request.timer=setTimeout(async()=>{
          if(!request.active)return;
          request.pending=true;
          try{await draw();}
          finally{request.pending=false;}
        },90);
      }
    };
    current=request;
    return request;
  }
  function forget(){if(current)current.key=null;}
  return {begin,stop,forget,get pending(){return !!current?.pending;}};
}

let themePreview;
export function initThemePreview({stageNativeImage,stageWindowImage,savedScene}){
  const controls=scenes.mount();
  const {panel:toolbarPreview,status:toolbarStatus,windows,examples,comparisons}=controls;
  const status=$('#sampleStatus');
  const main=previewChannel(text=>showStatus(status,text));
  const toolbar=previewChannel(text=>showStatus(toolbarStatus,text));
  let previewedTheme='',contrast=false,lastDefault,paused=null;

  function pauseForTrial(){
    main.stop();
    toolbar.stop();
    let resume;
    paused=new Promise(resolve=>{resume=resolve;});
    return ()=>{
      paused=null;
      resume();
      render();
    };
  }

  // 可见卡片依次读取原生候选窗。当前窗口内只复用相同版本的预览，离屏卡片不会触发新的渲染。
  const images=new Map(), loading=new Map();
  const previewVersion=t=>t.installed===false?[t.version,t.revision]:t.version;
  // 画廊始终按已保存的排列取图，详情中的临时切换不重绘整页。
  const imageKey=(t,settings=data.settings)=>JSON.stringify([t.id,previewVersion(t),t.installed,defaultPreviewLayout(settings),'light',settings?.font]);
  function cacheThumbnail(id,url){
    images.delete(id);
    images.set(id,url);
    if(images.size>128)images.delete(images.keys().next().value);
  }
  async function thumbnail(t,force=false){
    const id=imageKey(t);
    if(force){images.delete(id);loading.delete(id);}
    if(images.has(id)) return images.get(id);
    if(loading.has(id)) return loading.get(id);
    const pending=send('preview',{key:t.id,layout:defaultPreviewLayout(data.settings),style:'light',force}).then(url=>{
      if(loading.get(id)!==pending)return null;
      if(url)cacheThumbnail(id,url);
      return url;
    }).catch(err=>{
      console.warn('读取主题缩略图失败',err.message);
      return null;
    }).finally(()=>{if(loading.get(id)===pending)loading.delete(id);});
    loading.set(id,pending);
    return pending;
  }
  function cachedThumbnail(t){return images.get(imageKey(t));}
  function expireThumbnails(urls){
    const expired=new Set(urls);
    for(const [key,url] of images)if(expired.has(url))images.delete(key);
  }
  function retainInstalledThumbnails(state){
    // Refresh unregisters all local photos. Keep only installed thumbnails
    // with a matching version, layout and font, including for in-flight requests.
    const keep=new Set(state.items.filter(t=>t.installed!==false).map(t=>imageKey(t,state.settings)));
    for(const cache of [images,loading])for(const key of cache.keys())if(!keep.has(key))cache.delete(key);
  }

  function clearFrames(){
    main.stop();
    toolbar.stop();
    for(const {button,box} of windows.values()){
      button.disabled=true;
      box.querySelector('img').removeAttribute('src');
    }
    $('#nativeImage img').removeAttribute('src');
    clearComparison();
  }
  function clearComparison(){
    for(const {box} of comparisons.values())box.querySelector('img').removeAttribute('src');
  }
  function invalidateTheme(themeId){
    for(const cache of [images,loading]){
      for(const key of cache.keys())if(JSON.parse(key)[0]===themeId)cache.delete(key);
    }
    if(selected===themeId)clearFrames();
  }
  function clearCache(){
    // Mounted cards still await their replies when the disk cache is cleared.
    images.clear();
    main.forget();
    toolbar.forget();
  }
  function resetForRefresh(){
    clearFrames();
    loading.clear();
    clearCache();
  }
  function afterBatch(){
    // Even a same-version overwrite must retire in-flight thumbnails.
    resetForRefresh();
  }
  function resetForSettings(){
    resetForRefresh();
    contrast=false;
    lastDefault=null;
  }
  function syncDefaults(count){
    if(count!==lastDefault)quantity.value=lastDefault=count;
  }
  function leaveComparison(){
    if(contrast){contrast=false;render();}
  }

  quantity.innerHTML=countOptions;
  quantity.value='5';
  quantity.onchange=()=>render();
  $('#contrast').onclick=()=>{contrast=!contrast;render();};

  function render(force=false){
    const t=byId.get(selected);
    if(paused||!t||pane.hidden||pane.classList.contains('groupEditing'))return;
    const enabled=scenes.available(data.current),comparable=scenes.compare(layout);
    if(previewedTheme!==t.id||!enabled||!comparable){previewedTheme=t.id;contrast=false;}
    $('#currentPreview').hidden=t.installed===false&&!enabled;
    $('#projectConfig').hidden=!$('#currentPreview').hidden||!themeConfig.available(t);
    if($('#currentPreview').hidden){clearFrames();return;}
    toolbarPreview.hidden=!enabled;
    drawToolbar(t);
    $('#contrast').setAttribute('aria-pressed',String(contrast));
    $('#contrast').textContent=contrast?'返回预览':'编码对照';
    $('#contrast').disabled=!comparable;
    $('#contrast').title=contrast?'返回候选窗预览':comparable?scenes.comparisonTitle:'横排和竖排支持编码对照';
    $('#previewTitle').textContent=contrast?'编码对照':t.installed===false?'工程预览':enabled?'清风预览':'离线缩略图';
    $('#fixedCount').hidden=!contrast;
    for(const b of $$('.detailBar button'))b.setAttribute('aria-pressed',b.classList.contains('selected'));
    $('#contrast').hidden=!enabled;
    quantity.disabled=contrast||!enabled;
    quantity.hidden=contrast;
    examples.hidden=!contrast;
    $('#nativeImage').hidden=contrast;
    if(contrast)drawComparison(t,force);
    else drawNative(t,force);
  }

  $('#retry').onclick=()=>render(true);
  let redrawRequest=0;
  async function redrawTheme(){
    const t=byId.get(selected);
    if(!t)return;
    const request=++redrawRequest;
    const thumbKey=imageKey(t);
    try{
      const skipped=await send('resetPreview',{key:t.id});
      if(skipped)toast('部分旧预览无法清理，请稍后重试。',true);
    }catch(err){toast(err.message,true);return;}
    images.delete(thumbKey);loading.delete(thumbKey);
    if(request!==redrawRequest||selected!==t.id||byId.get(t.id)!==t||(view==='names'&&!big.open))return;
    clearFrames();
    const card=$$('#gallery article').find(el=>el.dataset.key===t.id)?.querySelector('.preview');
    if(card)thumbnail(t,true).then(url=>{if(card.isConnected)paint(card,url);});
    if(view==='names')drawNative(t,true);
    else render(true);
  }
  $('#redraw').onclick=redrawTheme;

  function nativeArgs(t,kind){
    return {key:t.id,revision:t.revision,kind,style,layout:kind==='toolbar'?'horizontal':layout,
      count:kind==='candidate'?Number(quantity.value):5};
  }
  function requestKey(t,args){
    return JSON.stringify([args,t.version,t.installed,!!data.current,data.settings.font]);
  }
  function prepare(box,t){
    box.style.setProperty('--tint',t.bg);
    box.classList.toggle('dark',style==='dark');
    box.classList.toggle('light',style==='light');
    box.classList.add('waiting');
    box.classList.remove('missing');
    box.querySelector('img').removeAttribute('src');
  }
  function showStatus(el,message='',retry=false,request=null){
    const warnings=request?.warnings;
    const label=el.querySelector('span');
    label.removeAttribute('title');
    if(warnings?.size){
      request.key=null;
      message+='「'+[...warnings.keys()].join('」「')+'」暂用普通截图，本组未缓存。';
      label.title=[...warnings].map(([name,reason])=>name+' · '+reason).join('\n');
      retry=true;
    }
    el.hidden=!message;
    label.textContent=message;
    el.querySelector('button').hidden=!retry;
  }
  function drawNative(t,force=false){
    const args=nativeArgs(t,'candidate'),request=main.begin(requestKey(t,args),force);
    if(!request)return;
    const box=$('#nativeImage');
    clearComparison();
    box.className='preview '+layout;
    prepare(box,t);
    stageNativeImage();
    showStatus(status);
    request.schedule(async()=>{
      try{
        const live=scenes.available(data.current);
        const result=live?await scenes.candidate({...args,force},request.context,!!data.current):{url:await thumbnail(t)};
        if(!request.active)return;
        const {url,warning}=result;
        if(!url)throw new Error('清风未连接，当前无缩略图。');
        if(warning)request.warnings.set('候选窗',warning);
        paint(box,url);
        stageNativeImage();
        showStatus(status,live?'':'离线 · 上次的画廊缩略图',false,request);
      }catch(err){
        if(!request.active)return;
        const url=savedScene(t,scenes.savedNames(args.layout))?.url;
        paint(box,url);
        stageNativeImage();
        showStatus(status,url?'使用同版本工程留存图，不随预览设置变化。':err.message,true);
      }
    });
  }

  function drawComparison(t,force){
    const args=nativeArgs(t,'comparison'),request=main.begin(requestKey(t,args),force);
    if(!request)return;
    const cells=[...comparisons.values()].map(({box})=>box);
    examples.classList.toggle('vertical',layout==='vertical');
    for(const cell of cells)prepare(cell,t);
    showStatus(status);
    request.schedule(async()=>{
      try{
        await scenes.comparison({...args,force},(key,src,warning)=>{
          if(!request.active||!src)return;
          const cell=comparisons.get(key);
          if(!cell)throw new Error('收到未知的编码位置。');
          if(warning)request.warnings.set(cell.name,warning);
          paint(cell.box,src);
        },request.context,!!data.current);
        if(!request.active)return;
        if(cells.some(cell=>cell.classList.contains('waiting')))throw new Error('未取得完整的编码对照。');
        showStatus(status,'',false,request);
      }catch(err){
        if(!request.active)return;
        for(const cell of cells)if(cell.classList.contains('waiting'))paint(cell,null);
        showStatus(status,err.message,true,request);
      }
    });
  }

  function sizeImage(img){
    if(img.naturalWidth)img.style.maxWidth=img.naturalWidth/devicePixelRatio+'px';
  }
  const bars=[...windows.values()].map(({box})=>box.querySelector('img'));
  for(const img of bars)img.addEventListener('load',()=>sizeImage(img));
  window.addEventListener('resize',()=>bars.forEach(sizeImage));
  function drawToolbar(t,force=false){
    if(paused||!toolbarPreview.open||toolbarPreview.hidden||!t||pane.hidden){toolbar.stop();return;}
    const args=nativeArgs(t,'toolbar'),request=toolbar.begin(requestKey(t,args),force);
    if(!request)return;
    for(const {box,button} of windows.values()){prepare(box,t);button.disabled=true;}
    showStatus(toolbarStatus);
    stageWindowImage();
    const put=(key,url,warning)=>{
      if(!request.active||!url)return;
      const item=windows.get(key);
      if(!item)throw new Error('收到未知的预览窗口。');
      const {box,button,name}=item;
      if(warning)request.warnings.set(name,warning);
      paint(box,url);
      button.disabled=false;
      stageWindowImage(key);
    };
    request.schedule(async()=>{
      let failure='';
      try{
        await scenes.drawWindows({...args,force},put,request.context,!!data.current);
      }catch(err){failure=err.message;}
      if(!request.active)return;
      const saved=[];
      windows.forEach(({box,button,name},key)=>{
        if(!button.disabled)return;
        const url=savedScene(t,[name])?.url;
        if(url){put(key,url);saved.push(name);}
        else paint(box,null);
      });
      const missing=[...windows.values()].some(({button})=>button.disabled);
      showStatus(toolbarStatus,(saved.length?saved.join('、')+'使用同版本工程留存图，不随明暗切换。':'')+
        (failure||(missing?'部分预览未取得，请重试。':'')),true,request);
      stageWindowImage();
    });
  }
  toolbarPreview.ontoggle=()=>drawToolbar(byId.get(selected));
  controls.retry.onclick=()=>drawToolbar(byId.get(selected),true);

  themePreview={
    controls,thumbnail,cachedThumbnail,expireThumbnails,retainInstalledThumbnails,
    clearFrames,clearCache,afterBatch,invalidateTheme,resetForSettings,syncDefaults,pauseForTrial,
    get paused(){return paused;},
    render,drawNative,redrawTheme,leaveComparison,
    get capturing(){return main.pending||toolbar.pending;},
    get thumbnailCount(){return images.size;}
  };
}

export { themePreview };
