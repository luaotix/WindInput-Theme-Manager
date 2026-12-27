import { $, $$, paint, toast } from './dom.js';
import { send } from './host.js';
import {
  byId, countOptions, data, layout, pane, quantity, selected, style, view
} from './library-state.js';
import { themeConfig } from './reader.js';
import { scenes } from './preview-scenes.js';

// 候选窗与对照共用一处，工具栏按需独立请求。切换主题后忽略旧回复。
function previewChannel(){
  let current=null;
  function stop(){
    clearTimeout(current?.timer);
    current?.cancel?.();
    current=null;
  }
  function begin(key,force){
    if(!force&&current?.key===key)return null;
    stop();
    const request={
      key,
      get active(){return current===request;},
      schedule(draw){
        request.timer=setTimeout(()=>{if(request.active)draw();},90);
      }
    };
    current=request;
    return request;
  }
  function forget(){if(current)current.key=null;}
  return {begin,stop,forget,get pending(){return !!current?.cancel;}};
}

let themePreview;
export function initThemePreview({stageNativeImage,stageToolbarImage,savedScene}){
  const main=previewChannel(),toolbar=previewChannel();
  const {panel:toolbarPreview,status:toolbarStatus,windows}=scenes;
  const status=$('#sampleStatus');
  let previewedTheme='',contrast=false,lastDefault;

  // 可见卡片依次读取原生候选窗。当前窗口内只复用相同版本的预览，离屏卡片不会触发新的渲染。
  const images=new Map(), loading=new Map();
  const previewVersion=t=>t.installed===false?[t.version,t.revision]:t.version;
  const imageKey=(t,font=data.settings?.font)=>JSON.stringify([t.id,previewVersion(t),t.installed,'horizontal','light',font]);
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
    const pending=send('preview',{key:t.id,layout:'horizontal',style:'light',force}).then(url=>{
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
    // with a matching version and font, including for in-flight requests.
    const keep=new Set(state.items.filter(t=>t.installed!==false).map(t=>imageKey(t,state.settings.font)));
    for(const cache of [images,loading])for(const key of cache.keys())if(!keep.has(key))cache.delete(key);
  }

  function clearFrames(){
    main.stop();
    toolbar.stop();
    for(const {button,box} of windows){
      button.disabled=true;
      box.querySelector('img').removeAttribute('src');
    }
    $$('#nativeImage img,#examples img').forEach(el=>el.removeAttribute('src'));
  }
  function afterReinstall(themeId){
    for(const cache of [images,loading]){
      for(const key of cache.keys())if(JSON.parse(key)[0]===themeId)cache.delete(key);
    }
    if(selected===themeId)clearFrames();
  }
  function clearCache(){
    images.clear();
    loading.clear();
    main.forget();
    toolbar.forget();
  }
  function resetForRefresh(){
    clearFrames();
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
    if(!t||pane.hidden)return;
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
    $('#examples').hidden=!contrast;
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
    if(request!==redrawRequest||selected!==t.id||byId.get(t.id)!==t)return;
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
  function showStatus(el,message='',retry=false){
    el.hidden=!message;
    el.querySelector('span').textContent=message;
    el.querySelector('button').hidden=!retry;
  }
  function drawNative(t,force=false){
    const args=nativeArgs(t,'candidate'),request=main.begin(requestKey(t,args),force);
    if(!request)return;
    const box=$('#nativeImage');
    $$('#examples img').forEach(img=>img.removeAttribute('src'));
    box.className='preview '+layout;
    prepare(box,t);
    showStatus(status);
    request.schedule(async()=>{
      try{
        const live=scenes.available(data.current);
        const url=live?await scenes.candidate({...args,force},request,!!data.current):await thumbnail(t);
        if(!request.active)return;
        if(!url)throw new Error('清风未连接，当前无缩略图。');
        paint(box,url);
        stageNativeImage(url);
        if(!live)showStatus(status,'离线 · 上次的画廊缩略图');
      }catch(err){
        if(!request.active)return;
        const url=savedScene(t,scenes.savedNames(args.layout))?.url;
        paint(box,url);
        stageNativeImage(url);
        showStatus(status,url?'使用同版本工程留存图，不随预览设置变化。':err.message,true);
      }
    });
  }

  function drawComparison(t,force){
    const args=nativeArgs(t,'comparison'),request=main.begin(requestKey(t,args),force);
    if(!request)return;
    const cells=$$('#examples .detail');
    $('#examples').classList.toggle('vertical',layout==='vertical');
    for(const cell of cells)prepare(cell,t);
    showStatus(status);
    request.schedule(async()=>{
      try{
        await scenes.comparison({...args,force},(index,src)=>{
          if(request.active&&src)paint(cells[index],src);
        },request,!!data.current);
        if(!request.active)return;
        if(cells.some(cell=>cell.classList.contains('waiting')))throw new Error('未取得完整的编码对照。');
      }catch(err){
        if(!request.active)return;
        for(const cell of cells)if(cell.classList.contains('waiting'))paint(cell,null);
        showStatus(status,err.message,true);
      }
    });
  }

  function sizeImage(img){
    if(img.naturalWidth)img.style.maxWidth=img.naturalWidth/devicePixelRatio+'px';
  }
  const bars=windows.map(({box})=>box.querySelector('img'));
  for(const img of bars)img.addEventListener('load',()=>sizeImage(img));
  window.addEventListener('resize',()=>bars.forEach(sizeImage));
  function drawToolbar(t,force=false){
    if(!toolbarPreview.open||toolbarPreview.hidden||!t||pane.hidden){toolbar.stop();return;}
    const args=nativeArgs(t,'toolbar'),request=toolbar.begin(requestKey(t,args),force);
    if(!request)return;
    for(const {box,button} of windows){prepare(box,t);button.disabled=true;}
    showStatus(toolbarStatus);
    stageToolbarImage();
    const put=(index,url)=>{
      if(!request.active||!url)return;
      const {box,button}=windows[index];
      paint(box,url);
      button.disabled=false;
      stageToolbarImage(index);
    };
    request.schedule(async()=>{
      let failure='';
      try{
        await scenes.drawWindows({...args,force},put,request,!!data.current);
      }catch(err){failure=err.message;}
      if(!request.active)return;
      const saved=[];
      windows.forEach(({box,button,name},i)=>{
        if(!button.disabled)return;
        const url=savedScene(t,[name])?.url;
        if(url){put(i,url);saved.push(name);}
        else paint(box,null);
      });
      const missing=windows.some(({button})=>button.disabled);
      showStatus(toolbarStatus,(saved.length?saved.join('、')+'使用同版本工程留存图，不随明暗切换。':'')+
        (missing?failure||'部分预览未取得，请重试。':''),true);
      stageToolbarImage();
    });
  }
  toolbarPreview.ontoggle=()=>drawToolbar(byId.get(selected));
  scenes.retry.onclick=()=>drawToolbar(byId.get(selected),true);

  themePreview={
    thumbnail,cachedThumbnail,expireThumbnails,retainInstalledThumbnails,
    clearFrames,clearCache,resetForRefresh,afterBatch,afterReinstall,resetForSettings,syncDefaults,
    render,drawNative,redrawTheme,leaveComparison,
    get capturing(){return main.pending||toolbar.pending;},
    get thumbnailCount(){return images.size;}
  };
}

export { themePreview };
