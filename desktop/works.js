let caseId='', contrast=false, collection=null, albumToken=0, activePhoto=null, photoFilter='全部', filteredPhotos=[];
let overview=null;
symbols.photos='M3 3h18v18H3zM3 16l5-5 4 4 3-3 6 6M16 7a1.5 1.5 0 1 0 0 3a1.5 1.5 0 1 0 0-3';
const quantity=$('#quantity'), wall=$('#photoWall'), viewer=$('#viewer'), albumView=$('#album');
const categories=['预览','原稿','过程','图片'];
quantity.innerHTML=Array.from({length:9},(_,i)=>'<option value="'+(i+2)+'">'+(i+2)+' 个候选</option>').join('');
quantity.value='5';
quantity.onchange=()=>drawPane(true);
$('#contrast').onclick=()=>{contrast=!contrast;drawPane(true);};
function drawNative(t,force){
  const count=Number(quantity.value), id=JSON.stringify(['native',t.id,t.revision,layout,style,count,!!data.current,creator,data.settings.font]);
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
function caption(x){return (x.owner?titleOf(byId.get(x.owner))+' · ':'')+(x.saved?'工程 · ':'')+x.category+(x.version?' · v'+x.version:'');}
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
  const pr=t.project;
  const state=!data.current?'未连接':t.installed===false?'未安装':versionOf(t);
  const values=[['安装版',state],['工程版',pr?versionOf(pr):'—']];
  $('#versions').innerHTML=values.map(([name,v])=>'<div><small>'+name+'</small><b>'+esc(v)+'</b></div>').join('');
  const links=$('#links');links.replaceChildren();
  function add(name,handler,title=''){
    const b=document.createElement('button');b.textContent=name;b.title=title;b.onclick=handler;links.append(b);
  }
  if(t.installed!==false&&pr&&!pr.shelved&&!pr.packageOnly&&!t.builtin&&data.current){
    add('核对差异',()=>run(async()=>{
      const changes=await send('compare',{key:t.id});
      show('安装版与工程版 · '+titleOf(t),'<p>逐文件核对 theme.toml 和 assets 目录。'+
        (changes.length?'有 '+changes.length+' 处内容或文件路径不同。':'文件内容一致。')+'</p>'+
        (changes.length?'<pre class="record">'+esc(changes.join('\n'))+'</pre>':''),false);
    }),'只读核对配置和运行素材');
  }
  const timeline=album.timeline||[];
  for(const name of album.docs){
    if(name==='CHANGELOG.md'&&timeline.length)continue;
    add(name==='README.md'?'作品说明':'版本记录',()=>showRecord(t.id,name));
  }
  for(const name of album.folders)add(name+' ↗',()=>openFolder(name),'在 '+data.settings.fileManager+' 中打开');
  const tlBox=$('#timelineBox');
  if(tlBox){
    tlBox.hidden=!timeline.length;
    if(timeline.length){
      const hasLog=album.docs?.includes('CHANGELOG.md');
      tlBox.innerHTML='<div class="sectionHead"><strong>版本演进</strong>'+(hasLog?'<button id="fullLog">完整记录 ›</button>':'')+'</div>'+
        '<div class="tlList">'+timeline.slice(0,4).map(item=>'<div class="tlItem"><div class="tlHead">'+(item.version?'<span class="tlVer">v'+esc(item.version)+'</span>':'')+
          (item.title?'<strong>'+esc(item.title)+'</strong>':'')+(item.date?'<time>'+esc(item.date)+'</time>':'')+'</div>'+
          (item.summary?'<p>'+esc(item.summary)+'</p>':'')+'</div>').join('')+'</div>';
      if(hasLog)$('#fullLog').onclick=()=>showRecord(t.id,'CHANGELOG.md');
    }else tlBox.replaceChildren();
  }
}
async function loadAlbum(t,force=false){
  if(!force&&collection?.item===t)return;
  const ticket=++albumToken;
  collection={item:t};
  $('#browsePhotos').disabled=true;
  $('#strip').replaceChildren();$('#assetCount').textContent='读取中…';
  $('#links').replaceChildren();$('#versions').replaceChildren();
  if($('#timelineBox')){$('#timelineBox').hidden=true;$('#timelineBox').replaceChildren();}
  try{
    const album=await send('album',{key:t.id});
    if(ticket!==albumToken)return;
    collection={item:t,...album};$('#browsePhotos').disabled=false;
    $('#assetCount').textContent=album.images.length+' 张';
    $('#browsePhotos').textContent='查看全部 ›';
    $('#strip').hidden=!album.images.length;
    const expanded=album.images.find(x=>x.name.includes('展开'));
    const shortlist=album.images.slice(0,3);
    if(expanded&&!shortlist.includes(expanded))shortlist[1]=expanded;
    $('#strip').innerHTML=shortlist.map(thumb).join('');
    paintInfo(t,album);
  }catch(err){
    if(ticket!==albumToken)return;
    collection=null;$('#assetCount').textContent='图片读取失败';toast(err.message,true);
  }
}

// 主题详情和全库共用同一棵目录树。只挂载可视范围附近的缩略图资源。
const treeBox=$('#sourceTree'), photoQuery=$('#photoQuery'), photoFilters=$('#photoFilters');
let folderNames=Object.create(null);
let imageTree=new Map(), folderPath='', expandedDirs=new Set(), albumOwner=null;
const thumbLoader=new IntersectionObserver(entries=>{
  for(const {target,isIntersecting} of entries){
    if(!wall.contains(target))continue;
    if(isIntersecting){
      const image=filteredPhotos[+target.dataset.index];
      if(image)target.querySelector('img').src=image.url;
    }else target.querySelector('img').removeAttribute('src');
  }
},{root:wall,rootMargin:'320px 0px'});
const photoFavorites='@favorites';
let canManagePhotos=false;
function indexFolders(images){
  folderNames=Object.assign(Object.create(null),data.settings.folderLabels);
  imageTree=new Map([['',{name:'全部图片',count:0,children:[]}]]);
  for(const image of images){
    let path='';
    imageTree.get('').count++;
    const folders=image.path.split(' / ')[0].split('/').slice(0,-1);
    for(const name of folders){
      const next=path?path+'/'+name:name;
      if(!imageTree.has(next)){
        imageTree.set(next,{name:path?name:folderNames[name]||name,parent:path,count:0,children:[]});
        imageTree.get(path).children.push(next);
      }
      imageTree.get(next).count++;path=next;
    }
    image.directory=path;
  }
  const collator=new Intl.Collator('zh-CN',{numeric:true});
  for(const [dir,node] of imageTree)node.children.sort((a,b)=>dir?collator.compare(a,b):
    Object.keys(folderNames).indexOf(a)-Object.keys(folderNames).indexOf(b));
}
function drawFolders(){
  if(canManagePhotos)imageTree.set(photoFavorites,{name:'收藏夹',count:overview.filter(x=>x.favorite).length,children:[]});
  const old=treeBox.scrollTop;
  function item(path,depth){
    const node=imageTree.get(path),open=!path||expandedDirs.has(path);
    const alias=folderNames[path]?'<span class="dirAlias"> · '+esc(path)+'</span>':'';
    return '<div class="srcRow" style="--level:'+Math.max(0,depth)+'" data-dir="'+esc(path)+'" aria-current="'+(folderPath===path)+'">'+
      (path&&node.children.length?'<button class="srcExpand" aria-expanded="'+open+'" aria-label="'+(open?'折叠':'展开')+'">'+icon('right')+'</button>':'<i></i>')+
      '<button class="srcName" title="'+esc(path===photoFavorites?node.name:path||node.name)+'">'+icon(path===photoFavorites?'star':path?'folder':'photos')+'<span class="truncate">'+
      esc(node.name)+alias+'</span><small>'+node.count+'</small></button></div>'+
      (!path&&canManagePhotos?item(photoFavorites,0):'')+
      (open?node.children.map(child=>item(child,depth+1)).join(''):'');
  }
  treeBox.innerHTML=item('',-1);treeBox.scrollTop=old;
}
function selectFolder(path,photo=null){
  folderPath=imageTree.has(path)||(canManagePhotos&&path===photoFavorites)?path:'';
  for(let p=folderPath;p&&p!==photoFavorites;p=imageTree.get(p).parent)expandedDirs.add(p);
  drawFolders();renderWall(photo);
  const row=treeBox.querySelector('[aria-current=true]');
  if(row){
    row.scrollIntoView({block:'nearest'});
    if(path&&imageTree.get(folderPath).children.length&&row.getBoundingClientRect().bottom>treeBox.getBoundingClientRect().bottom-90)
      row.scrollIntoView({block:'start'});
  }
}
treeBox.onclick=e=>{
  const row=e.target.closest('[data-dir]');
  if(!row)return;
  const path=row.dataset.dir;
  if(e.target.closest('.srcExpand')){
    if(!expandedDirs.delete(path))expandedDirs.add(path);
    drawFolders();return;
  }
  if(path!==folderPath||photoQuery.value||photoFilter!=='全部')remember();
  photoQuery.value='';photoFilter='全部';selectFolder(path);
};
$('#foldTree').onclick=()=>{
  expandedDirs.clear();
  if(folderPath){remember();selectFolder('');}else drawFolders();
};
// 只复用本窗口的全库目录请求，图片内容仍按可见范围读取。
let photoIndexCache=null,libraryTicket=0;
async function readLibrary(key,reload=false,ticket=libraryTicket){
  if(reload)photoIndexCache=null;
  const request=key?send('photoIndex',{key,reload}):(photoIndexCache??=send('photoIndex',{key,reload}));
  let result;
  try{result=await request;}
  finally{if(request===photoIndexCache&&(!result||result.skipped.length))photoIndexCache=null;}
  if(ticket!==libraryTicket)return;
  canManagePhotos=!!result.managePhotos;
  overview=result.images.map(x=>x.id==='cover'?{...x,id:'cover-'+encodeURIComponent(x.owner)}:x);
  if(!key)overview.sort((a,b)=>categories.indexOf(a.category)-categories.indexOf(b.category)||
    (a.owner&&b.owner?order.updated(byId.get(a.owner),byId.get(b.owner)):Number(!!b.owner)-Number(!!a.owner)));
  indexFolders(overview);
  if(result.skipped.length)toast('部分图片暂时无法读取，请刷新重试。',true);
}
function showAlbum(id=null){if(collection?.images)return openLibrary(collection.item.id,id);}
function globalAlbum(){return openLibrary(null);}
function markPhotoNav(){
  for(const item of nav.querySelectorAll('[data-scope],#allPhotos'))
    item.classList.toggle('selected',albumView.hidden?item.dataset.scope===scope:item.id==='allPhotos');
}
nav.addEventListener('click',e=>{
  if(albumView.hidden||!e.target.closest('[data-scope],#openRoom,#allPhotos,#newGroup,[data-new]'))return;
  if(busy||travelling){e.stopImmediatePropagation();return;}
  if(e.target.closest('#openRoom,#newGroup,[data-new]'))leaveAlbum();
},true);
async function openLibrary(key,id=null,reload=false){
  if(!reload&&(busy||(!albumView.hidden&&albumOwner===key)))return;
  const ticket=++libraryTicket;
  if(!reload){
    remember();
    if(!albumView.hidden)withoutTravel(()=>leaveAlbum(false));
    expandedDirs.clear();photoQuery.value='';photoFilter='全部';folderPath='';
    albumOwner=key;
    clearPaneFrames();document.body.classList.add('showPhotos');albumView.hidden=false;
    markPhotoNav();
    $('#albumTitle').textContent=key?titleOf(byId.get(key))+' · 图片库':'图片库';
    $('#addPhotos').hidden=$('#openSaved').hidden=imageBody.hidden=true;
    $('#photoLoading').hidden=false;
    photoQuery.disabled=$('#reloadPhotos').disabled=true;
  }
  try{
    await readLibrary(key,reload,ticket);
    if(ticket!==libraryTicket)return;
    if(!reload&&key)for(const dir of imageTree.get('').children)expandedDirs.add(dir);
    if(reload&&key)await loadAlbum(byId.get(key),true);
    $('#addPhotos').hidden=!key||!collection?.canSave;
    $('#openSaved').hidden=!key||!collection?.folders?.includes('预览目录');
    $('#photoLoading').hidden=true;imageBody.hidden=false;
    selectFolder(folderPath,id==='cover'?'cover-'+encodeURIComponent(key):id);
    fitColumns();
  }catch(err){
    if(ticket!==libraryTicket)return;
    if(!reload)withoutTravel(leaveAlbum);
    if(travelling)throw err;
    toast(err.message,true);
  }finally{
    if(ticket===libraryTicket)photoQuery.disabled=$('#reloadPhotos').disabled=false;
  }
}
function leaveAlbum(invalidate=true){
  if(busy&&!travelling)return;
  photoView.immersive(false);photoView.reset(null);
  if(invalidate)libraryTicket++;
  remember();thumbLoader.disconnect();imageTree.clear();treeBox.replaceChildren();
  albumOwner=null;overview=null;filteredPhotos=[];activePhoto=null;
  albumView.hidden=true;document.body.classList.remove('showPhotos');markPhotoNav();
  wall.replaceChildren();$('#canvas img').removeAttribute('src');showPane();
}
function renderWall(prefer=null){
  const rows=overview.filter(x=>folderPath===photoFavorites?x.favorite:!folderPath||x.directory===folderPath||x.directory.startsWith(folderPath+'/'));
  const words=photoQuery.value.trim().split(/\s+/).map(normalize).filter(Boolean);
  const keep=(x,name)=>name==='全部'||(name==='工程留存'?x.saved:x.category===name);
  const options=['全部',...categories,'工程留存'].filter(name=>name==='全部'||rows.some(x=>keep(x,name)));
  if(!options.includes(photoFilter))photoFilter='全部';
  photoFilters.innerHTML=options.map(name=>'<option>'+name+'</option>').join('');
  photoFilters.value=photoFilter;
  filteredPhotos=rows.filter(x=>keep(x,photoFilter)&&words.every(w=>normalize([x.name,x.owner,x.path,x.version].join(' ')).includes(w)));
  $('#folderTitle').textContent=imageTree.get(folderPath).name;$('#folderTitle').title=folderPath;
  $('#photoCount').textContent=filteredPhotos.length+' 张';
  thumbLoader.disconnect();
  wall.innerHTML=filteredPhotos.map((x,i)=>'<button class="photo" data-picture="'+esc(x.id)+'" data-index="'+i+'" title="'+esc(x.path)+
    '"><img decoding="async" draggable="false" alt="">'+(x.favorite?icon('star'):'')+'<span>'+esc(x.name)+'</span><small>'+
    esc(x.owner?titleOf(byId.get(x.owner)):x.directory)+'</small></button>').join('')||
    '<div class="emptyPhotos">'+(folderPath===photoFavorites&&!rows.length?'暂无收藏，选中图片后点击收藏':overview.length?'没有匹配的图片':'暂无图片')+'</div>';
  wall.scrollTop=0;
  for(const item of wall.querySelectorAll('.photo'))thumbLoader.observe(item);
  activePhoto=null;
  displayPhoto(Math.max(0,filteredPhotos.findIndex(x=>x.id===prefer)));
}
function formatBytes(n){
  if(n<1024)return n+' B';
  return n<1048576?(n/1024).toFixed(1)+' KB':(n/1048576).toFixed(2)+' MB';
}
function displayPhoto(index){
  wall.querySelector('[aria-current=true]')?.removeAttribute('aria-current');
  activePhoto=filteredPhotos[index]||null;
  const x=activePhoto,canvas=$('#canvas'),notice=$('#imageNotice');
  const img=document.createElement('img');
  img.alt='';img.draggable=false;canvas.querySelector('img').replaceWith(img);
  photoView.reset(null);
  if(!x)photoView.immersive(false);
  $('#zoom').textContent='实际尺寸';$('#zoom').disabled=true;
  $('#prevPhoto').disabled=index<=0;$('#nextPhoto').disabled=index+1>=filteredPhotos.length;
  $('#photoTitle').textContent=x?.name||'图片预览';$('#photoTitle').title=x?.path||'';
  $('#counter').textContent=(x?index+1:0)+' / '+filteredPhotos.length;
  $('#imageInfo').hidden=!x;
  notice.hidden=false;notice.textContent=x?'加载中…':'暂无可预览的图片';
  if(!x)return;
  const card=wall.children[index];
  card.setAttribute('aria-current','true');card.scrollIntoView({block:'nearest'});
  $('#imageKind').textContent=(x.saved?'工程留存 · ':'')+x.category+(x.version?' · v'+x.version:'');
  updatePhotoStar(x);
  $('#recyclePhoto').hidden=!canManagePhotos||x.id.startsWith('cover-');
  $('#goWork').hidden=!x.owner;$('#goWork').title=x.owner||'';
  $('#keepPhoto').hidden=!albumOwner||!collection?.canSave||x.saved||x.category!=='过程';
  $('#imagePath').textContent=x.path;$('#imagePath').title=x.path;
  $('#imageBytes').textContent=formatBytes(x.bytes);$('#imageBytes').title=x.bytes.toLocaleString()+' 字节';
  $('#imageTime').textContent=when(x.modified);$('#timeLabel').textContent=x.id.startsWith('cover-')?'包修改时间':'修改时间';
  $('#imageSize').textContent='—';
  img.onload=()=>{
    if(!img.isConnected||activePhoto!==x)return;
    notice.hidden=true;photoView.reset(img);
    $('#imageSize').textContent=img.naturalWidth+' × '+img.naturalHeight+' px';
  };
  img.onerror=()=>{if(img.isConnected)notice.textContent='无法读取此图，请按 F5 刷新';};
  img.src=x.url;
}
function updatePhotoStar(x){
  $('#favoritePhoto').hidden=!canManagePhotos;
  $('#favoritePhoto').setAttribute('aria-pressed',String(!!x.favorite));
  $('#favoritePhoto').lastElementChild.textContent=x.favorite?'已收藏':'收藏';
  $('#favoritePhoto').title=x.favorite?'取消收藏':'收藏图片';
}
function managePhoto(remove){
  const x=activePhoto;
  if(!canManagePhotos||!x||travelling||busy||(remove&&x.id.startsWith('cover-')))return;
  return run(async()=>{
    const favorite=await send(remove?'recyclePhoto':'favoritePhoto',{
      id:x.id.startsWith('cover-')?'cover':x.id,path:x.path,owner:x.owner,favorite:!x.favorite
    });
    const index=filteredPhotos.indexOf(x);
    const next=activePhoto!==x?activePhoto?.id:
      remove||(!favorite&&folderPath===photoFavorites)?(filteredPhotos[index+1]||filteredPhotos[index-1])?.id:x.id;
    if(remove){
      photoIndexCache=null;
      overview=overview.filter(photo=>photo.path!==x.path);
      indexFolders(overview);
      collection=null;
      if(albumOwner)await loadAlbum(byId.get(albumOwner),true);
      toast('已移入回收站 · '+x.name);
    }else{
      x.favorite=favorite;
      if(photoIndexCache){
        const cached=(await photoIndexCache).images.find(photo=>photo.path===x.path);
        if(cached)cached.favorite=favorite;
      }
      if(folderPath!==photoFavorites){
        drawFolders();
        if(activePhoto===x)updatePhotoStar(x);
        const card=wall.children[filteredPhotos.indexOf(x)];
        if(card){
          card.querySelector('svg')?.remove();
          if(favorite)card.insertAdjacentHTML('beforeend',icon('star'));
        }
        return;
      }
    }
    let path=folderPath;
    while(path&&path!==photoFavorites&&!imageTree.has(path))path=path.split('/').slice(0,-1).join('/');
    selectFolder(path,next);
  });
}
$('#favoritePhoto').onclick=()=>managePhoto(false);
$('#recyclePhoto').onclick=()=>managePhoto(true);
function viewPhoto(id){
  const index=filteredPhotos.findIndex(x=>x.id===id);
  if(index<0||activePhoto?.id===id)return;
  remember();displayPhoto(index);
}
function shiftPhoto(delta){
  const i=filteredPhotos.indexOf(activePhoto);
  if(i>=0&&filteredPhotos[i+delta]){
    remember();displayPhoto(i+delta);
    if(wall.contains(document.activeElement))wall.children[i+delta].focus({preventScroll:true});
  }
}
async function saveImages(op,args){
  const t=collection.item;
  const res=await send(op,{key:t.id,...args});
  if(res.failed.length)toast(res.failed[0],true);
  if(!res.saved.length)return;
  photoIndexCache=null;
  await loadAlbum(t,true);
  if(!collection?.images||albumView.hidden)return;
  await readLibrary(t.id);
  photoFilter='工程留存';photoQuery.value='';selectFolder('');
  $('#openSaved').hidden=!collection.folders.includes('预览目录');
  if(!res.failed.length)toast('图片已保存至工程预览目录，原件保留');
}
function pickImages(){
  const t=collection.item,version=t.project?.version||t.version;
  if(!collection.canSave)return;
  show('保存至主题工程','<p>'+esc(t.project.path)+'/'+esc(data.settings.directories?.previewName||'')+'/</p><p>复制选中的图片，保留原件。旧图请填当时的版号，不确定可留空。</p>'+
    '<div class="row"><label for="saveVersion">版本号</label><input id="saveVersion" maxlength="64" placeholder="未标版号" style="flex:1;border:1px solid var(--control-line);padding:8px;border-radius:8px">'+
    '<select id="saveAs" aria-label="分类">'+['预览','过程'].map(x=>'<option>'+x+'</option>').join('')+'</select></div>'+
    '<div class="actions"><button class="primary" id="selectFiles">选择图片…</button></div>');
  $('#saveVersion').value=version||'';
  $('#selectFiles').onclick=()=>run(async()=>{
    const category=$('#saveAs').value,version=$('#saveVersion').value.trim().replace(/^v(?=\d)/i,'');
    if(version&&!/^\d+\.\d+\.\d+$/.test(version))return toast('请检查版本号，可填写 1.0.0 或留空。',true);
    modal.close();await saveImages('addImages',{category,version});
  });
}
$('#browsePhotos').onclick=()=>showAlbum();
$('#strip').onclick=e=>{const el=e.target.closest('[data-picture]');if(el)showAlbum(el.dataset.picture);};
wall.onclick=e=>{const el=e.target.closest('[data-picture]');if(el)viewPhoto(el.dataset.picture);};
photoFilters.onchange=()=>{remember();photoFilter=photoFilters.value;renderWall();};
photoQuery.oninput=()=>renderWall();
$('#leaveAlbum').onclick=leaveAlbum;
$('#goWork').onclick=()=>{
  if(busy||!activePhoto?.owner)return;
  const key=activePhoto.owner;
  remember();
  withoutTravel(()=>{leaveAlbum();choose('all');details(byId.get(key));});
  $$('#gallery article').find(a=>a.dataset.key===key)?.scrollIntoView({block:'nearest'});
};
$('#openSaved').onclick=()=>openFolder('预览目录');

const imageBody=$('#albumBody'),separators=$$('.imageSplit');
let columnRatios=[.205,.52],dragColumn=null;
function fitColumns(which=-1,wanted=0){
  const width=imageBody.clientWidth-separators.reduce((n,el)=>n+el.offsetWidth,0);
  if(width<=0)return;
  const clamp=(v,min,max)=>Math.max(min,Math.min(max,v));
  const minA=Math.min(146,width*.21),minB=Math.min(184,width*.27),minC=Math.min(280,width*.38);
  let x=clamp(width*columnRatios[0],minA,width-minB-minC);
  let y=clamp(width*columnRatios[1],x+minB,width-minC);
  if(which===0)x=clamp(wanted,minA,y-minB);
  if(which===1)y=clamp(wanted,x+minB,width-minC);
  if(which>=0)columnRatios=[x/width,y/width];
  imageBody.style.setProperty('--treeW',x+'px');
  imageBody.style.setProperty('--wallW',(y-x)+'px');
  separators.forEach((split,i)=>{
    for(const [name,value] of Object.entries({min:i?x+minB:minA,max:i?width-minC:y-minB,now:i?y:x}))
      split.setAttribute('aria-value'+name,Math.round(value));
  });
}
new ResizeObserver(()=>fitColumns()).observe(imageBody);
separators.forEach((split,i)=>{
  split.onpointerdown=e=>{
    if(e.button!==0||dragColumn)return;
    e.preventDefault();split.setPointerCapture(e.pointerId);
    dragColumn={id:e.pointerId,origin:e.clientX,start:+split.getAttribute('aria-valuenow')};
    imageBody.classList.add('dragging');
  };
  split.onpointermove=e=>{
    if(dragColumn?.id===e.pointerId)fitColumns(i,dragColumn.start+e.clientX-dragColumn.origin);
  };
  split.onlostpointercapture=()=>{dragColumn=null;imageBody.classList.remove('dragging');};
  split.ondblclick=()=>{columnRatios=[.205,.52];fitColumns();};
  split.onkeydown=e=>{
    const delta={ArrowLeft:-12,ArrowRight:12,Home:-Infinity,End:Infinity}[e.key];
    if(!delta)return;
    e.preventDefault();e.stopPropagation();fitColumns(i,+split.getAttribute('aria-valuenow')+delta);
  };
});
function reloadLibrary(){if(overview)return run(()=>openLibrary(albumOwner,activePhoto?.id,true));}
$('#reloadPhotos').onclick=reloadLibrary;
// 缩放以原图像素为单位，x、y 是图像左上角在预览区中的位置。
const photoView=(()=>{
  const box=$('#canvas'),dialog=$('#photoFocus'),zoom=$('#zoom'),expand=$('#expandPhoto');
  let img=null,pose=null,press=null,click=null,hideTimer,previous=null;
  function fit(){
    const scale=Math.min(box.clientWidth/img.naturalWidth,box.clientHeight/img.naturalHeight);
    return {scale,x:(box.clientWidth-img.naturalWidth*scale)/2,y:(box.clientHeight-img.naturalHeight*scale)/2};
  }
  function paint(value=null){
    if(!img||!box.clientWidth||!box.clientHeight)return;
    const {x,y,scale}=value||fit();
    // 大图不能拖出空白，小图保留在视口内。
    const bound=(v,d)=>Math.max(Math.min(d,0),Math.min(Math.max(d,0),v));
    const left=bound(x,box.clientWidth-img.naturalWidth*scale);
    const top=bound(y,box.clientHeight-img.naturalHeight*scale);
    pose=value?{x:left,y:top,scale}:null;
    img.style.transform='translate('+left+'px,'+top+'px) scale('+scale+')';
    box.classList.toggle('zoom',!!pose);
    zoom.textContent=pose?'适应窗口':'实际尺寸';
    $('#photoScale').textContent=Math.round(scale*100)+'%';
  }
  function anchored(base,scale,x,y){
    const ratio=scale/base.scale;
    paint({scale,x:x-(x-base.x)*ratio,y:y-(y-base.y)*ratio});
  }
  function point(e){
    const r=box.getBoundingClientRect();
    return {x:e.clientX-r.left,y:e.clientY-r.top};
  }
  function stop(){
    clearTimeout(click?.timer);click=null;
    const p=press;press=null;
    if(!p)return;
    clearTimeout(p.timer);
    if(p.peek)paint(p.saved);
    box.classList.remove('dragging','peeking');
    if(box.hasPointerCapture(p.id))box.releasePointerCapture(p.id);
  }
  function reset(image){
    stop();img=image;pose=null;
    box.classList.remove('zoom');
    $('#photoScale').textContent='';
    expand.disabled=!img&&!dialog.open;
    zoom.disabled=!img;
    if(img){img.width=img.naturalWidth;img.height=img.naturalHeight;paint();}
  }
  function wake(){
    if(!dialog.open)return;
    dialog.classList.remove('quiet');
    clearTimeout(hideTimer);
    hideTimer=setTimeout(()=>dialog.classList.add('quiet'),1900);
  }
  function immersive(on){
    if(on===dialog.open)return;
    stop();
    if(on){
      if(!img)return;
      previous={id:activePhoto.id,pose};
      dialog.append(viewer);dialog.showModal();
      box.focus({preventScroll:true});
      expand.title='退出沉浸浏览（Esc）';expand.innerHTML=icon('close');
      wake();paint();
    }else{
      clearTimeout(hideTimer);dialog.close();imageBody.append(viewer);
      if($('#toast').parentElement===dialog)document.body.append($('#toast'));
      expand.title='沉浸浏览（双击图片）';expand.innerHTML=icon('expand');
      paint(previous?.id===activePhoto?.id?previous.pose:null);previous=null;
    }
    expand.setAttribute('aria-label',expand.title);
  }
  expand.onclick=()=>immersive(!dialog.open);
  dialog.oncancel=e=>{e.preventDefault();immersive(false);};
  dialog.onpointermove=dialog.onkeydown=dialog.onfocusin=wake;
  zoom.onclick=()=>{stop();if(img)paint(pose?null:{scale:1,x:(box.clientWidth-img.naturalWidth)/2,y:(box.clientHeight-img.naturalHeight)/2});};
  box.addEventListener('wheel',e=>{
    e.preventDefault();wake();
    if(!img||press||!e.deltaY)return;
    stop();
    const {x,y}=point(e),base=pose||fit(),full=fit().scale;
    const delta=e.deltaY*(e.deltaMode===1?16:e.deltaMode===2?box.clientHeight:1);
    const scale=Math.min(Math.max(16,full*4),base.scale*Math.exp(-Math.max(-300,Math.min(300,delta))*.002));
    if((base.scale>full&&scale<=full)||(base.scale<full&&scale>=full))paint();
    else anchored(base,Math.max(Math.min(full,1),scale),x,y);
  },{passive:false});
  box.onpointerdown=e=>{
    if(e.button!==0||!img||press)return;
    e.preventDefault();box.focus({preventScroll:true});
    const {x,y}=point(e);
    const twice=click&&Math.hypot(x-click.x,y-click.y)<8;
    stop();
    const p=press={id:e.pointerId,x,y,twice,saved:pose,base:pose||fit()};
    box.setPointerCapture(p.id);
    p.timer=setTimeout(()=>{
      p.peek=true;box.classList.add('peeking');
      anchored(p.base,p.base.scale*2.5,x,y);
    },350);
  };
  box.onpointermove=e=>{
    const p=press;
    if(!p||p.id!==e.pointerId)return;
    const {x,y}=point(e),dx=x-p.x,dy=y-p.y;
    if(p.peek){anchored(p.base,p.base.scale*2.5,x,y);return;}
    if(!p.drag&&Math.hypot(dx,dy)<4)return;
    clearTimeout(p.timer);p.drag=true;
    if(!pose)return;
    box.classList.add('dragging');
    paint({scale:p.base.scale,x:p.base.x+dx,y:p.base.y+dy});
  };
  box.onpointerup=e=>{
    const p=press;
    if(!p||p.id!==e.pointerId||e.button!==0)return;
    stop();
    if(p.peek||p.drag)return;
    if(p.twice){immersive(!dialog.open);return;}
    click={x:p.x,y:p.y,timer:setTimeout(()=>{
      click=null;
      if(pose)paint();else anchored(p.base,1,p.x,p.y);
    },300)};
  };
  box.onlostpointercapture=box.onpointercancel=e=>{if(press?.id===e.pointerId)stop();};
  window.addEventListener('blur',stop);
  new ResizeObserver(()=>{if(img)paint(pose);}).observe(box);
  return {reset,immersive,get open(){return dialog.open;}};
})();
$('#prevPhoto').onclick=()=>shiftPhoto(-1);
$('#nextPhoto').onclick=()=>shiftPhoto(1);
$('#addPhotos').onclick=pickImages;
$('#keepPhoto').onclick=()=>run(()=>saveImages('keepImage',{id:activePhoto.id}));
function albumKey(e){
  if(photoView.open&&e.key==='Escape'){e.preventDefault();if(!e.repeat)photoView.immersive(false);return;}
  if(photoView.open&&e.ctrlKey&&e.key.toLowerCase()==='f')photoView.immersive(false);
  if(e.key==='F5'){e.preventDefault();reloadLibrary();return;}
  if(e.ctrlKey&&e.key.toLowerCase()==='f'){e.preventDefault();photoQuery.select();return;}
  if(e.key==='Escape'){
    if(document.activeElement===photoQuery&&photoQuery.value)return;
    leaveAlbum();return;
  }
  if(!activePhoto||[photoQuery,photoFilters].includes(document.activeElement))return;
  if(e.key==='Delete'){
    const focus=document.activeElement;
    if(e.ctrlKey||e.altKey||e.shiftKey||e.metaKey||focus.isContentEditable||
       focus.matches('input,textarea,select')||$('#recyclePhoto').hidden)return;
    e.preventDefault();
    if(!e.repeat)$('#recyclePhoto').click();
    return;
  }
  if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();shiftPhoto(e.key==='ArrowLeft'?-1:1);}
}

// 描述与标签沿用当前工程，只在窗口内按工程保留未保存草稿。
const metaDrafts=new Map(), metaEditor=$('#metaEditor'), descriptionField=$('#metaDescription'), tagsField=$('#metaTags');
const draftKey=key=>JSON.stringify([data.settings.directories?.projects,key]);
function showMetadata(t){
  const editable=creator&&t.project?.editable;
  const draft=editable&&metaDrafts.get(draftKey(t.id));
  $('#copyHeading').hidden=!editable;
  $('#metaRead').hidden=!!draft;
  $('#metaEdit').hidden=!!draft;
  metaEditor.hidden=!draft;
  if(draft){
    descriptionField.value=draft.description;tagsField.value=draft.tags;
    validateMeta(draft);
  }else if(editable&&!t.description&&!t.tags.length)$('#description').textContent='暂无描述和标签';
}
function validateMeta(draft){
  const tags=draft.tags.split(/[,，、]/).map(v=>v.trim()).filter(Boolean);
  $('#tagCount').textContent=tags.length+' / 5';
  const warning=draft.error||(tags.length>5?'最多 5 个标签':new Set(tags).size!==tags.length?'请移除重复标签':'');
  $('#metaWarning').hidden=!warning;$('#metaWarning').textContent=warning;
  $('#metaSave').disabled=!!warning||!!draft.saving;
}
$('#metaEdit').onclick=async()=>{
  const t=byId.get(selected),key=draftKey(t.id);
  try{
    $('#metaEdit').disabled=true;
    const meta=await send('projectMeta',{key:t.id});
    if(selected!==t.id||draftKey(t.id)!==key||!creator)return;
    metaDrafts.set(key,meta);showMetadata(t);descriptionField.focus();
  }catch(err){toast(err.message,true);}
  finally{$('#metaEdit').disabled=false;}
};
descriptionField.oninput=tagsField.oninput=()=>{
  const draft=metaDrafts.get(draftKey(selected));
  draft.description=descriptionField.value;draft.tags=tagsField.value;validateMeta(draft);
};
$('#metaCancel').onclick=()=>{
  metaDrafts.delete(draftKey(selected));showMetadata(byId.get(selected));
};
$('#metaSave').onclick=()=>run(async()=>{
  const key=selected,id=draftKey(key),draft=metaDrafts.get(id);
  if(!draft||draft.saving)return;
  draft.saving=true;metaEditor.inert=true;validateMeta(draft);
  try{
    const saved=await send('saveProjectMeta',{key,revision:draft.revision,description:draft.description,tags:draft.tags});
    metaDrafts.delete(id);
    if(saved.changed)await scan();
    else if(key===selected)showMetadata(byId.get(key));
    toast(saved.changed?'已保存到工程，原配置已备份':'工程内容没有变化');
  }catch(error){
    if(metaDrafts.has(id)&&/已变化|已在外部更改/.test(error.message))draft.error='文件已变化。请保留要用的文字，取消后重新编辑。';
    toast(error.message,true);
  }finally{
    metaEditor.inert=false;draft.saving=false;
    if(selected===key&&metaDrafts.has(id))validateMeta(draft);
  }
});

// 导航历史仅记本窗口的浏览位置，恢复时不调用使用、安装或试打命令。
const past=[],future=[];
let travelling=false,skipTravel=false;
function withoutTravel(fn){
  const old=skipTravel;skipTravel=true;
  try{return fn();}finally{skipTravel=old;}
}
function place(){
  const kind=albumView.hidden?(big.open?'stage':'library'):albumOwner?'album':'global';
  const s={kind,selected,scope,paneOpen,query:q.value,tags:[...tags],stage:stage.value,
    sort:sort.value,install:installFilter.value};
  if(!albumView.hidden)Object.assign(s,{folder:folderPath,category:photoFilter,
    search:photoQuery.value,photo:activePhoto?.id||null});
  return {...s,identity:JSON.stringify(s),layout,style,count:quantity.value,scroll:$('#scroll').scrollTop,
    side:nav.scrollTop,right:$('#paneBody').scrollTop,wall:wall.scrollTop,tree:$('#sourceTree').scrollTop};
}
function travelButtons(){
  for(const b of $$('[data-travel]'))b.disabled=travelling||!(b.dataset.travel==='1'?future:past).length;
}
function resetTravel(){past.length=future.length=0;travelButtons();}
function remember(){
  if(skipTravel||travelling||!initialized||data.trial||!room.hidden)return;
  const state=place();
  if(state.identity!==past.at(-1)?.identity)past.push(state);
  if(past.length>100)past.shift();
  future.length=0;travelButtons();
}
async function restorePlace(s){
  const sameAlbum=overview&&!albumView.hidden&&s.kind===place().kind&&s.selected===selected;
  if(!sameAlbum&&!albumView.hidden)leaveAlbum();
  if(!sameAlbum){
    if(big.open&&s.kind!=='stage')big.close();
    scope=s.scope;q.value=s.query;stage.value=s.stage;sort.value=s.sort;tags=new Set(s.tags);
    if(scope.startsWith('g:')&&!activeGroup())scope='all';
    if(view==='names'&&s.kind==='album')changeView('compact');
    installFilter.value=view==='names'?s.install:'all';
    selected=byId.has(s.selected)?s.selected:data.current||data.items[0]?.id;
    paneOpen=s.paneOpen;layout=s.layout;style=s.style;quantity.value=s.count;
    $$('.tabs button').forEach(b=>b.classList.toggle('selected',b.dataset.layout===layout||b.dataset.style===style));
    renderNav();render();showPane();
    $('#scroll').scrollTop=s.scroll;nav.scrollTop=s.side;$('#paneBody').scrollTop=s.right;
    if(s.kind==='stage'){
      if(big.open)renderStage();else openStage();
    }
    if(s.kind==='global')await globalAlbum();
    if(s.kind==='album'){
      await loadAlbum(byId.get(selected),true);await showAlbum();
    }
  }
  if(!albumView.hidden){
    photoQuery.value=s.search;photoFilter=s.category;
    selectFolder(s.folder,s.photo);
    wall.scrollTop=s.wall;treeBox.scrollTop=s.tree;
  }
}
async function travel(delta){
  if(photoView.open){photoView.immersive(false);return;}
  if(!initialized||travelling||busy||(!albumView.hidden&&!overview)||modal.open||data.trial||roomPending||!room.hidden||navDrag||groupDrag||$('#groupDraft'))return;
  if(!settingsPane.hidden){if(delta<0)$('#exitSettings').click();return;}
  const from=delta<0?past:future,to=delta<0?future:past,here=place();
  while(from.at(-1)?.identity===here.identity)from.pop();
  if(!from.length)return travelButtons();
  travelling=true;travelButtons();
  try{
    await restorePlace(from.at(-1));
    from.pop();to.push(here);
  }catch(error){toast(error.message,true);}
  finally{travelling=false;travelButtons();}
}
for(const button of $$('[data-travel]'))button.onclick=()=>travel(+button.dataset.travel);
for(const type of ['mousedown','mouseup','auxclick'])window.addEventListener(type,e=>{
  if(e.button!==3&&e.button!==4)return;
  e.preventDefault();e.stopPropagation();
  if(type==='mouseup')travel(e.button===3?-1:1);
},true);
window.addEventListener('keydown',e=>{
  if(e.isComposing||e.ctrlKey||e.shiftKey||e.metaKey||!settingsPane.hidden&&e.target.closest?.('#keyPrefs'))return;
  const direction=({'BrowserBack':-1,'BrowserForward':1})[e.key]||
    (e.altKey&&({'ArrowLeft':-1,'ArrowRight':1})[e.key]);
  if(direction){
    e.preventDefault();e.stopImmediatePropagation();
    if(!e.repeat)travel(direction);
  }
},true);
