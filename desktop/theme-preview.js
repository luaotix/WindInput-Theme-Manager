import { $, $$, paint, toast } from './dom.js';
import { send } from './host.js';
import {
  byId, countOptions, creator, data, layout, pane, quantity, selected, style, view
} from './library-state.js';
import { themeConfig } from './reader.js';

// The detail image and encoding comparison replace each other. Auxiliary windows
// can capture at the same time, so each channel owns its timer and cancellation.
function previewChannel(cancelArgs){
  let current=null;
  function stop(){
    if(!current)return;
    const previous=current;
    current=null;
    clearTimeout(previous.timer);
    if(previous.capturing)send('cancelExamples',cancelArgs).catch(()=>{});
  }
  function begin(key,force){
    if(!force&&current?.key===key)return null;
    stop();
    const request={
      key,
      get active(){return current===request;},
      schedule(delay,capture,draw){
        request.timer=setTimeout(async()=>{
          if(!request.active)return;
          request.capturing=capture;
          try{await draw();}
          finally{request.capturing=false;}
        },delay);
      }
    };
    current=request;
    return request;
  }
  // Clearing storage invalidates reuse but doesn't tear down a visible preview.
  function forget(){if(current)current.key=null;}
  return {begin,stop,forget,get capturing(){return !!current?.capturing;}};
}

let themePreview;
export function initThemePreview({stageNativeImage,stageAuxImage,savedScene}){
  const main=previewChannel(),auxiliary=previewChannel({windows:true});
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

  // 窗口内保留最近 24 组，未命中时由宿主读取磁盘缓存或采集。
  const sceneCache=new Map();
  function cacheScene(id,value){
    sceneCache.delete(id);
    sceneCache.set(id,value);
    if(sceneCache.size>24)sceneCache.delete(sceneCache.keys().next().value);
  }

  function clearFrames(){
    main.stop();
    auxiliary.stop();
    $('#nativeImage img').removeAttribute('src');
    $$('#examples img').forEach(el=>el.removeAttribute('src'));
  }
  function forgetScenes(themeId){
    for(const key of sceneCache.keys())if(JSON.parse(key)[1]===themeId)sceneCache.delete(key);
  }
  function afterReinstall(themeId){
    for(const cache of [images,loading]){
      for(const key of cache.keys())if(JSON.parse(key)[0]===themeId)cache.delete(key);
    }
    forgetScenes(themeId);
    if(selected===themeId)clearFrames();
  }
  function clearCache(){
    images.clear();
    loading.clear();
    sceneCache.clear();
    main.forget();
    auxiliary.forget();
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
    if(!creator)contrast=false;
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
    if(previewedTheme!==t.id||!data.current||!data.settings.tools){previewedTheme=t.id;contrast=false;}
    const windows=data.settings.windows;
    $('#currentPreview').hidden=t.installed===false&&!windows;
    $('#projectConfig').hidden=!$('#currentPreview').hidden||!themeConfig.available(t);
    if($('#currentPreview').hidden){clearFrames();return;}
    $('[data-layout=expanded]').hidden=!windows;
    if(layout==='expanded'||t.installed===false)contrast=false;
    auxWindows.hidden=!windows;
    drawAux(t,force);
    $('#contrast').setAttribute('aria-pressed',String(contrast));
    $('#contrast').textContent=contrast?'返回预览':'编码对照';
    $('#contrast').title=contrast?'返回清风原生预览':layout==='expanded'?'横排和竖排支持编码对照':'对照三种编码显示方式，固定为 5 个候选';
    $('#previewTitle').textContent=contrast?'编码对照':t.installed===false?'工程预览':data.current?'清风预览':'离线缩略图';
    $('#fixedCount').hidden=!contrast;
    for(const b of $$('.detailBar button'))b.setAttribute('aria-pressed',b.classList.contains('selected'));
    $('#contrast').hidden=!creator||!data.settings.tools||t.installed===false;
    $('#contrast').disabled=!data.current||layout==='expanded';
    $('#quantity').disabled=contrast||(!data.current&&t.installed!==false&&layout!=='expanded');
    $('#quantity').hidden=contrast;
    $('#examples').hidden=!contrast;$('#nativeImage').hidden=contrast;
    if(contrast)return drawComparison(force);
    drawNative(t,force);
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
    forgetScenes(t.id);
    images.delete(thumbKey);loading.delete(thumbKey);
    if(request!==redrawRequest||selected!==t.id||byId.get(t.id)!==t)return;
    clearFrames();
    const card=$$('#gallery article').find(el=>el.dataset.key===t.id)?.querySelector('.preview');
    if(card)thumbnail(t,true).then(url=>{if(card.isConnected)paint(card,url);});
    if(view==='names')drawNative(t,true);
    else render(true);
  }
  $('#redraw').onclick=redrawTheme;

  function drawNative(t,force=false){
    const sample=layout==='expanded'||t.installed===false;
    const count=Number(quantity.value), id=JSON.stringify(['native',t.id,previewVersion(t),layout,style,count,!!data.current,creator,t.installed,data.settings.font]);
    const request=main.begin(id,force);
    if(!request)return;
    const box=$('#nativeImage'), status=$('#sampleStatus');
    $$('#examples img').forEach(img=>img.removeAttribute('src'));
    box.style.setProperty('--tint',t.bg);
    box.className='preview waiting '+layout+' '+style;
    box.querySelector('img').removeAttribute('src');
    status.hidden=true;$('#retry').hidden=true;
    if(sample&&force)sceneCache.delete(id);
    if(sample&&sceneCache.has(id)){paint(box,sceneCache.get(id));return;}
    if(sample){
      status.hidden=false;
      $('#sampleStatus span').textContent=layout==='expanded'?'正在采集横排展开……':'正在预览工程主题……';
    }
    request.schedule(90,sample,async()=>{
      try {
        let url;
        if(sample){
          const expanded=layout==='expanded';
          const ok=await send('sampleWindows',{key:t.id,revision:t.revision,layout:expanded?'horizontal':layout,
            style,count,force,scene:expanded?'expanded':'candidate'},(_,src)=>{url=src;});
          if(!request.active)return;
          if(!ok||!url)throw new Error('未取得完整预览，请重试。');
          cacheScene(id,url);
          status.hidden=true;
        }else url=data.current?await send('native',{key:t.id,layout,style,count,force}):await thumbnail(t);
        if(!request.active)return;
        if(!url)throw new Error('清风未连接，当前无缩略图。');
        paint(box,url);
        stageNativeImage(url);
        if(!sample&&!data.current){status.hidden=false;$('#sampleStatus span').textContent='离线 · 上次的画廊缩略图';}
      }catch(err){
        if(!request.active)return;
        const saved=sample&&savedScene(t,layout==='expanded'?['展开','横排展开','展开实窗']:[layout==='vertical'?'竖排':'横排']);
        const url=saved?.url;
        paint(box,url);
        stageNativeImage(url);
        status.hidden=false;$('#retry').hidden=false;
        $('#sampleStatus span').textContent=url?'使用同版本工程留存图，不随预览设置变化。':err.message;
      }
    });
  }

  function drawComparison(force){
    const t=byId.get(selected);
    if(!t||pane.hidden)return;
    const key=JSON.stringify(['examples',t.id,previewVersion(t),layout,style]);
    const request=main.begin(key,force);
    if(!request)return;
    const examples=$('#examples'), status=$('#sampleStatus');
    const cells=$$('#examples .detail');
    examples.classList.toggle('vertical',layout==='vertical');
    status.hidden=false;
    $('#retry').hidden=true;
    $('#sampleStatus span').textContent='正在渲染三种编码位置……';
    for(const el of cells){
      el.style.setProperty('--tint',t.bg);
      el.classList.toggle('vertical',layout==='vertical');
      el.classList.toggle('dark',style==='dark');
      el.classList.add('waiting');el.classList.remove('missing');el.querySelector('img').removeAttribute('src');
    }
    if(force)sceneCache.delete(key);
    const cached=sceneCache.get(key);
    if(cached){cached.forEach((src,i)=>paint(cells[i],src));status.hidden=true;return;}
    const frames=[],args={key:t.id, revision:t.revision, layout, style, force};
    request.schedule(125,true,async()=>{
      try {
        const complete=await send('examples',args,(index,frame)=>{
          if(request.active){frames[index]=frame;paint(cells[index],frame);}
        });
        if(!request.active)return;
        if(!complete||cells.some(el=>el.classList.contains('waiting')))throw new Error('未取得完整预览');
        const valid=(await Promise.all(cells.map(checkCapture))).every(Boolean);
        if(!request.active)return;
        if(!valid){
          contrast=false;redrawTheme();
          toast('隔离窗口疑似采集异常，已返回清风原生预览。',true);
          return;
        }
        cacheScene(key,frames);
        status.hidden=true;
      }catch(err){
        if(!request.active)return;
        cells.filter(el=>el.classList.contains('waiting')).forEach(el=>paint(el,null));
        $('#sampleStatus span').textContent=err.message||'预览暂不可用。';
        $('#retry').hidden=false;
      }
    });
  }
  function checkCapture(box){
    const img=box.querySelector('img');
    return img.decode().then(()=>{
      const c=document.createElement('canvas');c.width=96;c.height=48;
      const ctx=c.getContext('2d');ctx.drawImage(img,0,0,96,48);
      const pixels=ctx.getImageData(8,15,80,29).data;
      let black=0, solid=0;
      for(let i=0;i<pixels.length;i+=4)if(pixels[i+3]>210){
        solid++;if(pixels[i]+pixels[i+1]+pixels[i+2]<8)black++;
      }
      return solid>250&&black<solid*.87;
    }).catch(()=>false);
  }

  const auxWindows=$('#auxWindows'),auxGrid=$('#auxGrid'),auxStatus=$('#auxStatus');
  const windowNames=['菜单','状态提示','候选提示','通知','工具栏','模式徽标'];
  auxGrid.innerHTML=windowNames.map((name,i)=>'<button data-window="'+i+'" title="放大查看'+name+'"><span>'+name+'</span><div class="preview"><img alt="'+name+'"></div></button>').join('');
  $('#stageWindows').innerHTML=windowNames.map((name,i)=>'<button data-window="'+i+'">'+name+'</button>').join('');
  const auxCells=$$('#auxGrid .preview');
  // 缩略图最多按实际物理像素显示，避免高 DPI 屏幕二次放大。
  function sizeAuxImage(img){
    if(img.naturalWidth)img.style.maxWidth=img.naturalWidth/devicePixelRatio+'px';
  }
  for(const cell of auxCells)cell.querySelector('img').addEventListener('load',e=>sizeAuxImage(e.target));
  window.addEventListener('resize',()=>{for(const cell of auxCells)sizeAuxImage(cell.querySelector('img'));});
  function auxiliaryWindow(index){
    const cell=auxCells[index];
    if(!cell)return null;
    return {name:windowNames[index],src:cell.querySelector('img').getAttribute('src'),missing:cell.classList.contains('missing')};
  }
  function drawAux(t,force=false){
    if(!auxWindows.open||auxWindows.hidden||!t||pane.hidden)return;
    const id=JSON.stringify(['windows',t.id,previewVersion(t),style,t.installed,!!data.current,data.settings.font]);
    const request=auxiliary.begin(id,force);
    if(!request)return;
    const frames=[],args={key:t.id,revision:t.revision,layout:'horizontal',style,force,scene:'windows',toolbar:!data.current||t.installed===false};
    const put=(index,src)=>{
      if(!request.active||!src)return;
      frames[index]=src;
      paint(auxCells[index],src);
      auxCells[index].parentElement.disabled=false;
      stageAuxImage(index);
    };
    auxGrid.classList.toggle('dark',style==='dark');
    for(const el of auxCells){
      el.className='preview waiting';
      el.parentElement.disabled=true;
      el.querySelector('img').removeAttribute('src');
    }
    stageAuxImage();
    auxStatus.hidden=true;
    if(force)sceneCache.delete(id);
    if(sceneCache.has(id)){sceneCache.get(id).forEach((src,i)=>put(i,src));return;}
    $('#auxRetry').hidden=true;
    $('#auxStatus span').textContent='正在采集辅助窗口……';
    auxStatus.hidden=false;
    request.schedule(180,true,async()=>{
      const requests=[
        send('sampleWindows',args,put),
        send('sampleWindows',{...args,scene:'mode_label'},(_,src)=>put(5,src))
      ];
      if(!args.toolbar)requests.push(send('native',{...args,kind:'toolbar',count:5}).then(src=>put(4,src)));
      const results=await Promise.allSettled(requests);
      if(!request.active)return;
      if(auxCells.every((el,i)=>frames[i])){cacheScene(id,frames);auxStatus.hidden=true;return;}
      const saved=[];
      windowNames.forEach((name,i)=>{
        if(frames[i])return;
        const image=savedScene(t,[name]);
        if(image){put(i,image.url);saved.push(name);}
      });
      const missing=auxCells.filter((el,i)=>!frames[i]);
      for(const el of missing)paint(el,null);
      stageAuxImage();
      $('#auxStatus span').textContent=(saved.length?saved.join('、')+'使用工程留存图，不随明暗切换。':'')+
        (missing.length?(results.find(r=>r.status==='rejected')?.reason.message||'部分窗口未取得，请重试。'):'');
      $('#auxRetry').hidden=false;
    });
  }
  auxWindows.ontoggle=()=>auxWindows.open?drawAux(byId.get(selected)):auxiliary.stop();
  $('#auxRetry').onclick=()=>drawAux(byId.get(selected),true);

  themePreview={
    thumbnail,cachedThumbnail,expireThumbnails,retainInstalledThumbnails,
    clearFrames,clearCache,resetForRefresh,afterBatch,afterReinstall,resetForSettings,syncDefaults,
    render,drawNative,redrawTheme,leaveComparison,auxiliaryWindow,
    get capturing(){return main.capturing||auxiliary.capturing;},
    get thumbnailCount(){return images.size;}
  };
}

export { themePreview };
