let caseId='', contrast=false, collection=null, albumToken=0, activePhoto=null, photoFilter='全部', filteredPhotos=[];
let overview=null, page=0;
const pageSize=40;
symbols.photos='M3 3h18v18H3zM3 16l5-5 4 4 3-3 6 6M16 7a1.5 1.5 0 1 0 0 3a1.5 1.5 0 1 0 0-3';
const quantity=$('#quantity'), wall=$('#photoWall'), viewer=$('#viewer'), albumView=$('#album');
const categories=['预览','原稿','参考','过程'];
quantity.innerHTML=Array.from({length:9},(_,i)=>'<option value="'+(i+2)+'">'+(i+2)+' 个候选</option>').join('');
quantity.value='5';
quantity.onchange=()=>drawPane(true);
$('#contrast').onclick=()=>{contrast=!contrast;drawPane(true);};
function drawNative(t,force){
  const count=Number(quantity.value), id=JSON.stringify(['native',t.revision,layout,style,count,!!data.current]);
  if(!force&&shownCase===id)return;
  stopDraw();shownCase=id;
  const ticket=++drawNumber, box=$('#nativeImage'), status=$('#sampleStatus');
  $$('#examples img').forEach(img=>img.removeAttribute('src'));
  box.style.setProperty('--tint',t.bg);
  box.className='preview waiting '+layout+' '+style;
  box.querySelector('img').removeAttribute('src');
  status.hidden=true;$('#retry').hidden=true;
  pendingDraw=setTimeout(async()=>{
    try {
      const url=data.current?await send('native',{key:t.id,layout,style,count}):await imageFor(t,'horizontal','light');
      if(ticket!==drawNumber)return;
      if(!url)throw new Error('清风未连接，当前无缩略图。');
      paint(box,url);
      if(big.open)paint($('#large'),url);
      if(!data.current){status.hidden=false;$('#sampleStatus span').textContent='离线 · 上次的画廊缩略图';}
    }catch(err){
      if(ticket!==drawNumber)return;
      paint(box,null);if(big.open)paint($('#large'),null);status.hidden=false;$('#retry').hidden=false;
      $('#sampleStatus span').textContent=err.message;
    }
  },90);
}
function checkCapture(box,ticket){
  const img=box.querySelector('img');
  img.decode().then(()=>{
    if(ticket!==drawNumber)return;
    const c=document.createElement('canvas');c.width=96;c.height=48;
    const ctx=c.getContext('2d');ctx.drawImage(img,0,0,96,48);
    const pixels=ctx.getImageData(8,15,80,29).data;
    let black=0, solid=0;
    for(let i=0;i<pixels.length;i+=4)if(pixels[i+3]>210){
      solid++;if(pixels[i]+pixels[i+1]+pixels[i+2]<8)black++;
    }
    if(solid>250&&black<solid*.87)return;
    contrast=false;drawPane(true);
    toast('隔离窗口疑似采集异常，已返回清风原生预览。',true);
  }).catch(()=>{});
}
function caption(x){return (x.owner?titleOf(byId.get(x.owner))+' · ':'')+(x.saved?'已收录 · ':'')+x.category+(x.version?' · v'+x.version:'');}
function thumb(x){
  return '<button class="photo" data-picture="'+x.id+'" title="'+esc(x.name+'　'+x.path)+'"><img loading="lazy" decoding="async" src="'+x.url+'" alt="'+esc(x.name)+'"><span>'+esc(x.name)+'</span><small>'+esc(caption(x))+'</small></button>';
}
function showRecord(key,name){
  run(async()=>{
    const content=await send('record',{key,name});
    show(name==='README.md'?'作品说明':'版本记录','<pre class="record">'+esc(content)+'</pre>',false);
  });
}
function openFolder(name){return run(()=>send('folder',{key:selected,name}));}
function paintInfo(t,album){
  const pr=t.project, first=pr?.packages?.[0];
  const state=t.installed===false?'未安装':data.current?'v'+(t.version||'—'):'上次 v'+t.version;
  const values=[['清风',state]];
  if(pr&&!pr.shelved)values.push(['工程','v'+pr.version]);
  if(first)values.push(['留存包'+(pr.packages.length>1?' ×'+pr.packages.length:''),'v'+first.version]);
  $('#versions').innerHTML=values.map(([name,v])=>'<div><small>'+name+'</small><b>'+esc(v)+'</b></div>').join('');
  const links=$('#links');links.replaceChildren();
  function add(name,handler,title=''){
    const b=document.createElement('button');b.textContent=name;b.title=title;b.onclick=handler;links.append(b);
  }
  if(t.installed!==false&&pr&&!pr.shelved&&data.current){
    add('核对差异',()=>run(async()=>{
      const changes=await send('compare',{key:t.id});
      show('安装版与工程 · '+titleOf(t),'<p>逐文件核对 theme.toml 和 assets 目录。'+
        (changes.length?'有 '+changes.length+' 处内容或文件路径不同。':'文件内容一致。')+'</p>'+
        (changes.length?'<pre class="record">'+esc(changes.join('\n'))+'</pre>':''),false);
    }),'只读核对配置和运行素材');
  }
  if(first)add('查看包版本',()=>show('留存包 · '+titleOf(t),pr.packages.map(p=>
    '<p><b>v'+esc(p.version)+'</b> '+(p.version===pr.version&&!pr.shelved?'与工程同版号':'')+
    '</p><p class="meta">'+esc(p.path)+'</p>').join(''),false));
  for(const name of album.docs)add(name==='README.md'?'作品说明':'版本记录',()=>showRecord(t.id,name));
  for(const name of album.folders)add(name==='包目录'?'留存包 ↗':name+' ↗',()=>openFolder(name),
    name==='包目录'?pr.packages.map(p=>p.path).join('\n'):'在 '+data.settings.fileManager+' 中打开');
  add('官方编辑器 ↗',()=>run(()=>send('editor')),'在浏览器打开清风官方编辑器，不自动推送');
  add('主题市场 ↗',()=>run(()=>send('market')));
}
async function loadAlbum(t,force=false){
  if(!force&&collection?.item===t)return;
  const ticket=++albumToken;
  collection={item:t};
  $('#browsePhotos').disabled=true;
  $('#strip').replaceChildren();$('#assetCount').textContent='读取中…';
  $('#links').replaceChildren();$('#versions').replaceChildren();
  try{
    const album=await send('album',{key:t.id});
    if(ticket!==albumToken)return;
    collection={item:t,...album};$('#browsePhotos').disabled=false;
    $('#assetCount').textContent=album.images.length+' 张';
    $('#browsePhotos').textContent=album.images.length?'查看全部 ›':'＋ 收录';
    $('#strip').hidden=!album.images.length;
    if(preview&&!album.images.length)$('#browsePhotos').textContent='查看全部 ›';
    const expanded=album.images.find(x=>x.name.includes('展开'));
    const shortlist=album.images.slice(0,3);
    if(expanded&&!shortlist.includes(expanded))shortlist[1]=expanded;
    $('#strip').innerHTML=shortlist.map(thumb).join('');
    paintInfo(t,album);
  }catch(err){
    if(ticket!==albumToken)return;
    collection=null;$('#assetCount').textContent='图集读取失败';toast(err.message,true);
  }
}
function showAlbum(id){
  if(!collection?.images)return;
  overview=null;
  $('#addPhotos').hidden=preview;
  photoFilter='全部';$('#photoQuery').value='';
  $('#albumTitle').textContent=titleOf(collection.item)+' · 制作图集';
  clearPaneFrames();
  document.body.classList.add('showPhotos');albumView.hidden=false;
  renderWall();
  if(id)viewPhoto(id);
  else if(!collection.images.length&&!preview)pickImages();
}
function globalAlbum(){
  run(async()=>{
    const btn=$('#allPhotos');
    btn.querySelector('span').textContent='正在整理图集…';
    try{
      const {images,skipped}=await send('photoIndex');
      overview=images.map((x,i)=>x.id==='cover'?{...x,id:'cover-'+i}:x)
        .sort((a,b)=>categories.indexOf(a.category)-categories.indexOf(b.category)||
          order.updated(byId.get(a.owner),byId.get(b.owner)));
      photoFilter='全部';$('#photoQuery').value='';
      $('#albumTitle').textContent='制作图集 · '+new Set(images.map(x=>x.owner)).size+' 款作品';
      $('#addPhotos').hidden=true;
      clearPaneFrames();document.body.classList.add('showPhotos');albumView.hidden=false;
      renderWall();
      if(skipped.length)toast('有 '+skipped.length+' 款资料暂时无法读取，请刷新后重试。',true);
    }finally{btn.querySelector('span').textContent='制作图集';}
  });
}
function leaveAlbum(){
  overview=null;filteredPhotos=[];
  albumView.hidden=true;document.body.classList.remove('showPhotos');
  wall.replaceChildren();viewer.hidden=true;$('#canvas img').removeAttribute('src');
  activePhoto=null;showPane();
}
function renderWall(){
  activePhoto=null;
  $('#canvas img').removeAttribute('src');
  viewer.hidden=true;wall.hidden=false;
  $('#openSaved').hidden=!!overview||!collection.folders.includes('馆藏');
  const images=overview||collection.images, query=$('#photoQuery').value.trim().split(/\s+/).map(normalize);
  const keep=(x,name)=>name==='全部'||(name==='已收录'?x.saved:x.category===name);
  const groups=['全部',...categories,'已收录'];
  $('#photoFilters').innerHTML=groups.map(name=>{
    const n=images.filter(x=>keep(x,name)).length;
    return n||name==='全部'?'<button class="filter '+(name===photoFilter?'selected':'')+'" data-category="'+name+'">'+name+' '+n+'</button>':'';
  }).join('');
  filteredPhotos=images.filter(x=>keep(x,photoFilter)&&query.every(word=>normalize([x.owner,x.name,x.path,x.version].join(' ')).includes(word)));
  drawPage(0);
}
function drawPage(n){
  page=n;
  wall.innerHTML=filteredPhotos.slice(page*pageSize,(page+1)*pageSize).map(thumb).join('')||'<p class="emptyPhotos">'+((overview||collection.images).length?'没有匹配的图片':'暂无制作图。可在主题目录的 previews 文件夹中放置展示图，然后刷新。')+'</p>';
  wall.scrollTop=0;
  $('#pageBar').hidden=filteredPhotos.length<=pageSize;
  $('#pageBar span').textContent=(page+1)+' / '+Math.ceil(filteredPhotos.length/pageSize)+' 页 · '+filteredPhotos.length+' 张';
  $('#pagePrev').disabled=page===0;
  $('#pageNext').disabled=(page+1)*pageSize>=filteredPhotos.length;
}
$('#pagePrev').onclick=()=>drawPage(page-1);
$('#pageNext').onclick=()=>drawPage(page+1);
function viewPhoto(id){
  const index=filteredPhotos.findIndex(x=>x.id===id);
  if(index<0)return;
  activePhoto=filteredPhotos[index];
  wall.hidden=true;viewer.hidden=false;$('#pageBar').hidden=true;
  $('#photoTitle').textContent=activePhoto.name;
  $('#keepPhoto').hidden=preview||!!overview||activePhoto.saved||id==='cover';
  $('#goWork').hidden=!overview;
  $('#counter').textContent=(index+1)+' / '+filteredPhotos.length;
  $('#canvas').classList.remove('zoom');$('#zoom').textContent='实际尺寸';
  $('#canvas img').src=activePhoto.url;
  $('#imagePath').textContent=caption(activePhoto)+'　'+activePhoto.path;
  $('#prevPhoto').disabled=index<=0;
  $('#nextPhoto').disabled=index===filteredPhotos.length-1;
}
function shiftPhoto(n){const x=filteredPhotos[filteredPhotos.indexOf(activePhoto)+n];if(x)viewPhoto(x.id);}
function toWall(){
  const previous=activePhoto;
  activePhoto=null;viewer.hidden=true;wall.hidden=false;$('#canvas img').removeAttribute('src');
  const wanted=Math.floor(filteredPhotos.indexOf(previous)/pageSize);
  if(wanted>=0&&wanted!==page)drawPage(wanted);
  $('#pageBar').hidden=filteredPhotos.length<=pageSize;
  if(previous)wall.querySelector('[data-picture="'+previous.id+'"]')?.scrollIntoView({block:'nearest'});
}
async function saveImages(op,args){
  const t=collection.item;
  const res=await send(op,{key:t.id,...args});
  if(res.failed.length)toast(res.failed[0],true);
  if(!res.saved.length)return;
  await loadAlbum(t,true);
  if(!collection?.images||albumView.hidden)return;
  photoFilter='已收录';$('#photoQuery').value='';renderWall();
  if(!res.failed.length)toast('已收入作品素材，保留原件');
}
function pickImages(){
  const t=collection.item,version=t.project?.version||t.version;
  show('收录制作图片','<p>'+esc(titleOf(t))+'</p><p>图片将复制到作品素材，保留原件。收录旧图时请改成当时的版号，不确定可留空。</p>'+
    '<div class="row"><label for="saveVersion">版本号</label><input id="saveVersion" maxlength="64" placeholder="未标版号" style="flex:1;border:1px solid #c8d5d0;padding:8px;border-radius:8px">'+
    '<select id="saveAs" aria-label="分类">'+categories.map(x=>'<option>'+x+'</option>').join('')+'</select></div>'+
    '<div class="actions"><button class="primary" id="selectFiles">选择图片…</button></div>');
  $('#saveVersion').value=version||'';
  $('#selectFiles').onclick=()=>run(async()=>{
    const category=$('#saveAs').value,version=$('#saveVersion').value.trim().replace(/^v(?=\d)/i,'');
    if(/[\\/:*?"<>|]|[. ]$/.test(version))return toast('请检查版本号，可填写 1.0.0 或留空。',true);
    modal.close();await saveImages('addImages',{category,version});
  });
}
$('#browsePhotos').onclick=()=>showAlbum();
$('#strip').onclick=e=>{const el=e.target.closest('[data-picture]');if(el)showAlbum(el.dataset.picture);};
wall.onclick=e=>{const el=e.target.closest('[data-picture]');if(el)viewPhoto(el.dataset.picture);};
$('#photoFilters').onclick=e=>{if(e.target.dataset.category){photoFilter=e.target.dataset.category;renderWall();}};
$('#photoQuery').oninput=renderWall;
$('#leaveAlbum').onclick=leaveAlbum;
$('#goWork').onclick=()=>{
  const key=activePhoto.owner;
  leaveAlbum();choose('all');details(byId.get(key));
  $$('#gallery article').find(a=>a.dataset.key===key)?.scrollIntoView({block:'nearest'});
};
$('#openSaved').onclick=()=>openFolder('馆藏');
$('#toWall').onclick=toWall;
$('#nextPhoto').onclick=()=>shiftPhoto(1);
$('#prevPhoto').onclick=()=>shiftPhoto(-1);
$('#zoom').onclick=()=>{$('#zoom').textContent=$('#canvas').classList.toggle('zoom')?'适应窗口':'实际尺寸';};
$('#canvas img').onclick=()=>$('#zoom').click();
$('#addPhotos').onclick=pickImages;
$('#keepPhoto').onclick=()=>run(()=>saveImages('keepImage',{id:activePhoto.id}));
function albumKey(e){
  if(e.key==='Escape'){if(document.activeElement===$('#photoQuery')&&$('#photoQuery').value)return;activePhoto?toWall():leaveAlbum();}
  if(!activePhoto||document.activeElement===$('#photoQuery'))return;
  if(e.key==='ArrowLeft')shiftPhoto(-1);
  if(e.key==='ArrowRight')shiftPhoto(1);
}
