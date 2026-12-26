import { $, $$, albumView, esc, icon, modal, nav, show, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { busy, run, runRead } from './tasks.js';
import { byId, data, layout, normalize, scope, selected, themeComparators } from './library-state.js';
import { titleOf, when } from './theme-info.js';
import { navigationHistory } from './navigation-history.js';
import { clearFolders, imageTree, indexFolders, photoFavorites, sourceIcon, updateFavoriteFolder } from './photo-folders.js';
import { createPhotoView, fitColumns, imageBody } from './photo-view.js';
import { showSearchHistory } from './search-history.js';
import { themePreview } from './theme-preview.js';
import { inspected, openFolder, paintInfo } from './works.js';

let collection=null, albumToken=0, activePhoto=null, photoFilter='全部', filteredPhotos=[];
export let overview=null;
export const wall=$('#photoWall');
export const photoView=createPhotoView({
  currentPhoto:()=>activePhoto,
  dragPhoto:()=>photoFile('dragPhoto',activePhoto)
});
const categories=['预览','原稿','过程','工程素材','图片'];
export function savedScene(t,names){
  // 只用当前工程同版本、同场景的成图，避免拿过程图或其它主题的预览代替。
  if(t.installed!==false||collection?.item!==t||!t.version)return;
  return collection.images?.find(x=>x.category==='预览'&&x.version===t.version&&names.includes(x.name));
}
function caption(x){return (x.owner?titleOf(byId.get(x.owner))+' · ':'')+(x.saved?'工程 · ':'')+x.category+(x.version?' · v'+x.version:'');}
function thumb(x){
  return '<button class="photo" data-picture="'+esc(x.id)+'" title="'+esc(x.name+'　'+x.path)+'"><img loading="lazy" decoding="async" src="'+esc(x.url)+'" alt="'+esc(x.name)+'"><span>'+esc(x.name)+'</span><small>'+esc(caption(x))+'</small></button>';
}
// Rank the three shortcuts only. Preserve the complete album and its original order.
function detailPictures(t,images){
  const current=t.project?.version||t.version;
  const kind=x=>{
    const n=x.name;
    if(/八景|多景|合集|一览|全览|四窗|对照|动效|动画|状态|工具栏|换景/.test(n))return 'feature';
    if(/展开|网格/.test(n))return 'expanded';
    if(/竖排|纵排|竖版/.test(n))return 'vertical';
    if(/横排|市场封面|包内封面/.test(n))return 'horizontal';
    return 'other';
  };
  const results=[],used=new Set();
  const buckets=[[],[],[],[]];
  for(const x of images){
    const group=x.category!=='预览'?3:current&&x.version===current?0:!x.version?1:2;
    buckets[group].push(x);
  }
  for(const bucket of buckets){
    if(!bucket.length||results.length>=3)continue;
    const ranked=bucket.map(x=>({x,k:kind(x)}));
    const pick=score=>{
      let best=-Infinity,winner;
      for(const {x,k} of ranked){
        if(results.includes(x))continue;
        const points=score(k)+(x.saved?2:0)+Number(/五候选|单页|实窗|预览|八景|四窗/.test(x.name));
        if(points>best){best=points;winner=x;}
      }
      if(!winner)return false;
      results.push(winner);used.add(kind(winner));return true;
    };
    const rank=k=>{
      if(!results.length)return k==='horizontal'?40:k==='vertical'?30:k==='expanded'?20:k==='feature'?10:0;
      if(used.has(k))return -10;
      if(k==='feature')return results.length===2?60:20;
      if(k==='other')return 0;
      return k!==layout?40:25;
    };
    while(results.length<3){
      if(!pick(rank))break;
    }
  }
  return results;
}
export function hasAlbumPhoto(key,id){
  return collection?.item.id===key&&collection.images?.some(x=>x.id===id);
}
export function drawStrip(){
  if(collection?.item.id!==selected||!collection.images)return;
  const rows=detailPictures(collection.item,collection.images);
  const strip=$('#strip'),key=JSON.stringify(rows.map(x=>[x.id,x.name]));
  if(strip.dataset.shortlist===key)return;
  strip.dataset.shortlist=key;
  strip.innerHTML=rows.map(thumb).join('');
}
export async function loadAlbum(t,force=false){
  if(!force&&collection?.item===t)return;
  const ticket=++albumToken;
  collection={item:t};
  $('#browsePhotos').disabled=true;
  $('#strip').replaceChildren();delete $('#strip').dataset.shortlist;
  $('#links').replaceChildren();$('#timelineBox').replaceChildren();
  try{
    const album=await send('album',{key:t.id});
    if(ticket!==albumToken||inspected!==t)return;
    collection={item:t,...album};$('#browsePhotos').disabled=false;
    $('#assetCount').textContent=album.images.length+' 张';
    $('#pictureBlock').hidden=!album.images.length&&!album.canSave;
    $('#strip').hidden=!album.images.length;
    drawStrip();
    paintInfo(t,album);
  }catch(err){
    if(ticket!==albumToken||inspected!==t)return;
    collection=null;
    $('#workNotice').hidden=false;$('#workNotice').textContent='工程资料加载失败。'+err.message;
  }
}
// 主题详情和全库共用同一棵目录树。只挂载可视范围附近的缩略图资源。
const treeBox=$('#sourceTree'), photoQuery=$('#photoQuery'), photoFilters=$('#photoFilters');
let folderPath='', expandedDirs=new Set(), albumOwner=null;
const thumbLoader=new IntersectionObserver(entries=>{
  for(const {target,isIntersecting} of entries){
    if(!wall.contains(target))continue;
    if(isIntersecting){
      const image=filteredPhotos[+target.dataset.index];
      if(image)target.querySelector('img').src=image.url;
    }else target.querySelector('img').removeAttribute('src');
  }
},{root:wall,rootMargin:'320px 0px'});
let canManagePhotos=false;
function drawFolders(){
  if(canManagePhotos)updateFavoriteFolder(overview);
  const old=treeBox.scrollTop;
  function item(path,depth,index=0){
    const node=imageTree.get(path),open=!path||expandedDirs.has(path);
    const branch=path&&node.children.length,expanded=branch?' aria-expanded="'+open+'"':'';
    const color=node.color??(depth===1?index%5:null);
    const badge=node.kind||node.special?sourceIcon(node.kind||node.special):icon(path===photoFavorites?'star':path?'folder':'photos');
    const type=node.kind?' data-source="'+node.kind+'"':node.special?' data-folder="'+node.special+'"':
      color!==null?' data-color="'+color+'"':'';
    return '<div class="srcRow" style="--level:'+Math.max(0,depth)+'"'+type+' data-dir="'+esc(path)+'" aria-current="'+(folderPath===path)+'">'+
      (branch?'<button class="srcExpand"'+expanded+' aria-label="'+(open?'收起':'展开')+esc(node.name)+'">'+icon('right')+'</button>':'<i></i>')+
      '<button class="srcName"'+expanded+' title="'+esc(path===photoFavorites?node.name:path||node.name)+'">'+badge+'<span class="truncate">'+
      esc(node.name)+'</span><small>'+node.count+'</small></button></div>'+
      (!path&&canManagePhotos?item(photoFavorites,0):'')+
      (open?node.children.map((child,i)=>item(child,depth+1,i)).join(''):'');
  }
  const focus=document.activeElement,dir=focus?.closest('#sourceTree [data-dir]')?.dataset.dir;
  treeBox.innerHTML=item('',-1);treeBox.scrollTop=old;
  if(dir!==undefined){
    const button=focus.matches('.srcExpand')?'.srcExpand':'.srcName';
    treeBox.querySelector('[data-dir="'+CSS.escape(dir)+'"] '+button)?.focus({preventScroll:true});
  }
}
export function restoreAlbumPosition(position){
  if(albumView.hidden)return;
  photoQuery.value=position.search;
  photoFilter=position.category;
  selectFolder(position.folder,position.photo);
  wall.scrollTop=position.wall;
  treeBox.scrollTop=position.tree;
}
function selectFolder(path,photo=null){
  folderPath=imageTree.has(path)||(canManagePhotos&&path===photoFavorites)?path:'';
  // 显示选中项只需要展开祖先，当前分支由用户控制。
  for(let p=imageTree.get(folderPath)?.parent;p;p=imageTree.get(p).parent)expandedDirs.add(p);
  drawFolders();renderWall(photo);
  const row=treeBox.querySelector('[aria-current=true]');
  if(row){
    row.scrollIntoView({block:'nearest'});
    if(expandedDirs.has(folderPath)&&row.getBoundingClientRect().bottom>treeBox.getBoundingClientRect().bottom-90)
      row.scrollIntoView({block:'start'});
  }
}
treeBox.onclick=e=>{
  const row=e.target.closest('[data-dir]');
  if(!row)return;
  const path=row.dataset.dir;
  if(row.querySelector('.srcExpand')){
    if(!expandedDirs.delete(path))expandedDirs.add(path);
    // 单独收放分支时保留当前图片、缩放、筛选和浏览历史。
    if(path===folderPath||e.target.closest('.srcExpand')){
      drawFolders();return;
    }
  }
  if(path!==folderPath||photoQuery.value||photoFilter!=='全部')navigationHistory.remember();
  photoQuery.value='';photoFilter='全部';selectFolder(path);
};
$('#foldTree').onclick=()=>{
  expandedDirs.clear();
  if(folderPath){navigationHistory.remember();selectFolder('');}else drawFolders();
};
// 只复用本窗口的全库目录请求，图片内容仍按可见范围读取。
let photoIndexCache=null,libraryTicket=0;
export function invalidatePhotoIndex(){photoIndexCache=null;}
export function resetWorkspacePhotos(){
  invalidatePhotoIndex();
  albumToken++;
  collection=null;overview=null;filteredPhotos=[];
  $('#links').replaceChildren();$('#strip').replaceChildren();$('#versions').replaceChildren();
}
async function readLibrary(key,reload=false,ticket=libraryTicket){
  if(reload)invalidatePhotoIndex();
  const request=key?send('photoIndex',{key,reload}):(photoIndexCache??=send('photoIndex',{key,reload}));
  let result;
  try{result=await request;}
  finally{if(request===photoIndexCache&&(!result||result.skipped.length))photoIndexCache=null;}
  if(ticket!==libraryTicket)return;
  canManagePhotos=!!result.managePhotos;
  overview=result.images.map(x=>x.id==='cover'?{...x,id:'cover-'+encodeURIComponent(x.owner)}:x);
  if(!key)overview.sort((a,b)=>categories.indexOf(a.category)-categories.indexOf(b.category)||
    (a.owner&&b.owner?themeComparators.updated(byId.get(a.owner),byId.get(b.owner)):Number(!!b.owner)-Number(!!a.owner)));
  indexFolders(overview);
  if(result.skipped.length)toast('部分图片暂时无法读取，请刷新重试。',true);
}
export function showAlbum(id=null){if(collection?.images)return openLibrary(collection.item.id,id);}
export function globalAlbum(){return openLibrary(null);}
function markPhotoNav(){
  for(const item of nav.querySelectorAll('[data-scope],#allPhotos'))
    item.classList.toggle('selected',albumView.hidden?item.dataset.scope===scope:item.id==='allPhotos');
}
async function openLibrary(key,id=null,reload=false){
  if(!reload&&((busy&&!navigationHistory.travelling)||(!albumView.hidden&&albumOwner===key)))return;
  const ticket=++libraryTicket;
  if(!reload){
    $('#groupRemoval')?.remove();
    navigationHistory.remember();
    if(!albumView.hidden)navigationHistory.withoutRecording(()=>leaveAlbum(false));
    expandedDirs.clear();photoQuery.value='';photoFilter='全部';folderPath='';
    albumOwner=key;
    themePreview.clearFrames();document.body.classList.add('showPhotos');albumView.hidden=false;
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
    $('#openSaved').hidden=!key||!collection?.folders?.includes('previews');
    $('#photoLoading').hidden=true;imageBody.hidden=false;
    selectFolder(folderPath,id==='cover'?'cover-'+encodeURIComponent(key):id);
    fitColumns();
  }catch(err){
    if(ticket!==libraryTicket)return;
    if(!reload)navigationHistory.withoutRecording(leaveAlbum);
    if(navigationHistory.travelling)throw err;
    toast(err.message,true);
  }finally{
    if(ticket===libraryTicket)photoQuery.disabled=$('#reloadPhotos').disabled=false;
  }
}
export function leaveAlbum(invalidate=true){
  if(busy&&!navigationHistory.travelling)return;
  albumView.querySelector('#groupRemoval')?.remove();
  photoView.immersive(false);photoView.reset(null);
  if(invalidate)libraryTicket++;
  navigationHistory.remember();thumbLoader.disconnect();clearFolders();treeBox.replaceChildren();
  albumOwner=null;overview=null;filteredPhotos=[];activePhoto=null;
  albumView.hidden=true;document.body.classList.remove('showPhotos');markPhotoNav();
  wall.replaceChildren();$('#canvas img').removeAttribute('src');onAlbumClosed();
}
const photoSearchTerms=new WeakMap();
function photoMatches(x,words){
  if(!words.length)return true;
  let text=photoSearchTerms.get(x);
  if(text===undefined){
    text=normalize([x.name,x.owner,x.path,x.version].join(' '));
    photoSearchTerms.set(x,text);
  }
  return words.every(w=>text.includes(w));
}
function renderWall(prefer=null){
  const rows=overview.filter(x=>folderPath===photoFavorites?x.favorite:!folderPath||x.directory===folderPath||x.directory.startsWith(folderPath+'/'));
  const words=photoQuery.value.trim().split(/\s+/).map(normalize).filter(Boolean);
  const keep=(x,name)=>name==='全部'||(name==='工程留存'?x.saved:x.category===name);
  const options=['全部',...categories,'工程留存'].filter(name=>name==='全部'||rows.some(x=>keep(x,name)));
  if(!options.includes(photoFilter))photoFilter='全部';
  photoFilters.innerHTML=options.map(name=>'<option>'+name+'</option>').join('');
  photoFilters.value=photoFilter;
  filteredPhotos=rows.filter(x=>keep(x,photoFilter)&&photoMatches(x,words));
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
  $('#photoTitle').textContent=x?.name||'图片预览';
  $('#photoTitle').title=x?x.path+'\n拖动预览图可复制文件，缩放后按住 Ctrl 拖出':'';
  $('#counter').textContent=(x?index+1:0)+' / '+filteredPhotos.length;
  $('#imageInfo').hidden=!x;
  notice.hidden=false;notice.textContent=x?'加载中……':'暂无可预览的图片';
  if(!x)return;
  $('#photoFolder').title='在 '+data.settings.fileManager+' 中打开'+(x.id.startsWith('cover-')?'主题包':'图片')+'所在文件夹';
  const card=wall.children[index];
  card.setAttribute('aria-current','true');card.scrollIntoView({block:'nearest'});
  $('#imageKind').textContent=(x.saved?'工程留存 · ':'')+x.category+(x.version?' · v'+x.version:'');
  updatePhotoStar(x);
  $('#recyclePhoto').hidden=!canManagePhotos||!x.canRecycle;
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
  if(!canManagePhotos||!x||navigationHistory.travelling||busy||(remove&&!x.canRecycle))return;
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
export let draggingPhoto=false;
async function photoFile(action,x){
  if(!x||draggingPhoto||action==='dragPhoto'&&overlayStack.active)return;
  const drag=action==='dragPhoto';
  if(drag)draggingPhoto=true;
  try{
    await send(action,{id:x.id.startsWith('cover-')?'cover':x.id,path:x.path,owner:x.owner??collection?.item.id});
  }catch(err){toast(err.message,true);}
  finally{if(drag)draggingPhoto=false;}
}
$('#photoFolder').onclick=()=>photoFile('photoFolder',activePhoto);
// 缩略图保留单击选图。越过拖动阈值才把文件交给 Windows。
for(const list of [wall,$('#strip')]){
  let press=null,dragged=false;
  list.addEventListener('pointerdown',e=>{
    dragged=false;
    const card=e.target.closest('[data-picture]');
    if(!card||e.button!==0||e.pointerType!=='mouse')return;
    const image=list===wall?filteredPhotos[+card.dataset.index]:collection?.images?.find(x=>x.id===card.dataset.picture);
    if(!image)return;
    press={id:e.pointerId,x:e.clientX,y:e.clientY,image,card};
    card.setPointerCapture(e.pointerId);
  });
  list.addEventListener('pointermove',e=>{
    if(press?.id!==e.pointerId||!(e.buttons&1)||Math.hypot(e.clientX-press.x,e.clientY-press.y)<5)return;
    const {card,image}=press;
    press=null;dragged=true;
    card.releasePointerCapture(e.pointerId);
    photoFile('dragPhoto',image);
  });
  for(const event of ['lostpointercapture','pointercancel','pointerup'])
    list.addEventListener(event,e=>{if(press?.id===e.pointerId)press=null;});
  list.addEventListener('click',e=>{
    if(dragged&&e.detail){e.stopImmediatePropagation();e.preventDefault();}
    dragged=false;
  },true);
}
$('#recyclePhoto').onclick=()=>managePhoto(true);
function viewPhoto(id){
  const index=filteredPhotos.findIndex(x=>x.id===id);
  if(index<0||activePhoto?.id===id)return;
  navigationHistory.remember();displayPhoto(index);
}
function shiftPhoto(delta){
  const i=filteredPhotos.indexOf(activePhoto);
  if(i>=0&&filteredPhotos[i+delta]){
    navigationHistory.remember();displayPhoto(i+delta);
    if(wall.contains(document.activeElement))wall.children[i+delta].focus({preventScroll:true});
  }
}
async function saveImages(op,args){
  const t=collection.item;
  const res=await send(op,{key:t.id,...args});
  if(!res)return;
  if(res.failed.length)toast(res.failed[0],true);
  if(!res.saved.length)return;
  photoIndexCache=null;
  await loadAlbum(t,true);
  if(!collection?.images||albumView.hidden)return;
  await readLibrary(t.id);
  photoFilter='工程留存';photoQuery.value='';selectFolder('');
  $('#openSaved').hidden=!collection.folders.includes('previews');
  if(!res.failed.length)toast('图片已保存至工程预览目录，原件保留');
}
function pickImages(){
  const t=collection.item,version=t.project?.version||t.version;
  if(!collection.canSave)return;
  show('保存至主题工程','<p>'+esc(t.project.path)+'/'+esc(data.settings.directories?.previewName||'')+'/</p><p>复制选中的图片，保留原件。旧图请填当时的版号，不确定可留空。</p>'+
    '<div class="row"><label for="saveVersion">版本号</label><input id="saveVersion" maxlength="64" placeholder="未标版号" style="flex:1;border:1px solid var(--control-line);padding:8px;border-radius:var(--radius-control)">'+
    '<select id="saveAs" aria-label="分类">'+['预览','过程'].map(x=>'<option>'+x+'</option>').join('')+'</select></div>'+
    '<div class="actions"><button class="primary" id="selectFiles">选择图片……</button></div>');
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
photoFilters.onchange=()=>{navigationHistory.remember();photoFilter=photoFilters.value;renderWall();};
photoQuery.oninput=()=>renderWall();
$('#leaveAlbum').onclick=leaveAlbum;
$('#openSaved').onclick=()=>openFolder('previews');

function reloadLibrary(){if(overview)return runRead(()=>openLibrary(albumOwner,activePhoto?.id,true));}
$('#reloadPhotos').onclick=reloadLibrary;
$('#prevPhoto').onclick=()=>shiftPhoto(-1);
$('#nextPhoto').onclick=()=>shiftPhoto(1);
$('#addPhotos').onclick=pickImages;
$('#keepPhoto').onclick=()=>run(()=>saveImages('keepImage',{id:activePhoto.id}));
export function albumKey(e){
  if(photoView.open&&e.key==='Escape'){e.preventDefault();if(!e.repeat)photoView.immersive(false);return;}
  if(photoView.open&&e.ctrlKey&&e.key.toLowerCase()==='f')photoView.immersive(false);
  if(e.key==='F5'){e.preventDefault();reloadLibrary();return;}
  if(e.ctrlKey&&e.key.toLowerCase()==='f'){e.preventDefault();photoQuery.select();showSearchHistory(photoQuery);return;}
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

let onAlbumClosed;
export function bindAlbum({showPane,choose,details}){
  onAlbumClosed=showPane;
  $('#goWork').onclick=()=>{
    if(busy||!activePhoto?.owner)return;
    const key=activePhoto.owner;
    navigationHistory.remember();
    navigationHistory.withoutRecording(()=>{leaveAlbum();choose('all');details(byId.get(key));});
    $$('#gallery article').find(a=>a.dataset.key===key)?.scrollIntoView({block:'nearest'});
  };
}

export { activePhoto, albumOwner, folderPath, photoFilter, photoQuery, treeBox };
