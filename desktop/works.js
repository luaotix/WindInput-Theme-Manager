let caseId='', contrast=false, collection=null, albumToken=0, activePhoto=null, photoFilter='全部', filteredPhotos=[];
let overview=null;
symbols.photos='M3 3h18v18H3zM3 16l5-5 4 4 3-3 6 6M16 7a1.5 1.5 0 1 0 0 3a1.5 1.5 0 1 0 0-3';
const quantity=$('#quantity'), wall=$('#photoWall'), viewer=$('#viewer'), albumView=$('#album');
const categories=['预览','原稿','过程','工程素材','图片'];
quantity.innerHTML=Array.from({length:9},(_,i)=>'<option value="'+(i+2)+'">'+(i+2)+' 个候选</option>').join('');
quantity.value='5';
quantity.onchange=()=>drawPane();
$('#contrast').onclick=()=>{contrast=!contrast;drawPane();};
// 窗口内保留最近 24 组，未命中时由宿主读取磁盘缓存或采集。
const sceneCache=new Map();
function cacheScene(id,value){
  sceneCache.delete(id);
  sceneCache.set(id,value);
  if(sceneCache.size>24)sceneCache.delete(sceneCache.keys().next().value);
}
const auxWindows=$('#auxWindows'),auxGrid=$('#auxGrid'),auxStatus=$('#auxStatus');
const windowNames=['菜单','状态提示','候选提示','通知','工具栏','模式徽标'];
let auxKey='',auxTimer,auxTicket=0,auxBusy=false,stageWindow=-1;
auxGrid.innerHTML=windowNames.map((name,i)=>'<button data-window="'+i+'" title="放大查看'+name+'"><span>'+name+'</span><div class="preview"><img alt="'+name+'"></div></button>').join('');
$('#stageWindows').innerHTML=windowNames.map((name,i)=>'<button data-window="'+i+'">'+name+'</button>').join('');
const auxCells=$$('#auxGrid .preview');
// 缩略图最多按实际物理像素显示，避免高 DPI 屏幕二次放大。
function sizeAuxImage(img){
  if(img.naturalWidth)img.style.maxWidth=img.naturalWidth/devicePixelRatio+'px';
}
for(const cell of auxCells)cell.querySelector('img').addEventListener('load',e=>sizeAuxImage(e.target));
window.addEventListener('resize',()=>{for(const cell of auxCells)sizeAuxImage(cell.querySelector('img'));});
function savedScene(t,names){
  // 只用当前工程同版本、同场景的成图，避免拿过程图或其它主题的预览代替。
  if(t.installed!==false||collection?.item!==t||!t.version)return;
  return collection.images?.find(x=>x.category==='预览'&&x.version===t.version&&names.includes(x.name));
}
function stopAux(){
  clearTimeout(auxTimer);
  ++auxTicket;
  auxKey='';
  if(auxBusy)send('cancelExamples',{windows:true}).catch(()=>{});
  auxBusy=false;
}
function stageAuxImage(){
  if(!big.open||stageWindow<0)return;
  const cell=auxCells[stageWindow],src=cell.querySelector('img').getAttribute('src');
  const panel=$('#large');
  panel.classList.remove('missing','waiting');
  if(src)paint(panel,src);
  else{
    stageImage.removeAttribute('src');
    panel.classList.add(cell.classList.contains('missing')?'missing':'waiting');
  }
}
function drawAux(t,force=false){
  if(!auxWindows.open||auxWindows.hidden||!t||pane.hidden)return;
  const id=JSON.stringify(['windows',t.id,t.version,style,t.installed,!!data.current,data.settings.font]);
  if(!force&&auxKey===id)return;
  stopAux();auxKey=id;
  const ticket=auxTicket,frames=[],args={key:t.id,revision:t.revision,layout:'horizontal',style,force,scene:'windows',toolbar:!data.current||t.installed===false};
  const put=(index,src)=>{
    if(ticket!==auxTicket||!src)return;
    frames[index]=src;
    paint(auxCells[index],src);
    auxCells[index].parentElement.disabled=false;
    if(stageWindow===index)stageAuxImage();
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
  auxTimer=setTimeout(async()=>{
    auxBusy=true;
    const requests=[
      send('sampleWindows',args,put),
      send('sampleWindows',{...args,scene:'mode_label'},(_,src)=>put(5,src))
    ];
    if(!args.toolbar)requests.push(send('native',{...args,kind:'toolbar',count:5}).then(src=>put(4,src)));
    const results=await Promise.allSettled(requests);
    if(ticket!==auxTicket)return;
    auxBusy=false;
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
  },180);
}
auxWindows.ontoggle=()=>auxWindows.open?drawAux(byId.get(selected)):stopAux();
$('#auxRetry').onclick=()=>drawAux(byId.get(selected),true);
auxGrid.onclick=e=>{
  const button=e.target.closest('button[data-window]');
  if(!button||button.disabled)return;
  stageWindow=Number(button.dataset.window);
  openStage();
};
$('#stageWindows').onclick=e=>{
  const button=e.target.closest('[data-window]');
  if(button){stageWindow=Number(button.dataset.window);renderStage();}
};

function drawNative(t,force){
  const sample=layout==='expanded'||t.installed===false;
  const count=Number(quantity.value), id=JSON.stringify(['native',t.id,t.version,layout,style,count,!!data.current,creator,t.installed,data.settings.font]);
  if(!force&&shownCase===id)return;
  stopDraw();shownCase=id;
  const ticket=++drawNumber, box=$('#nativeImage'), status=$('#sampleStatus');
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
  pendingDraw=setTimeout(async()=>{
    try {
      let url;
      if(sample){
        liveDraw=ticket;
        const expanded=layout==='expanded';
        const ok=await send('sampleWindows',{key:t.id,revision:t.revision,layout:expanded?'horizontal':layout,
          style,count,force,scene:expanded?'expanded':'candidate'},(_,src)=>{url=src;});
        if(ticket!==drawNumber)return;
        if(!ok||!url)throw new Error('未取得完整预览，请重试。');
        cacheScene(id,url);
        status.hidden=true;
      }else url=data.current?await send('native',{key:t.id,layout,style,count,force}):await imageFor(t,'horizontal','light');
      if(ticket!==drawNumber)return;
      if(!url)throw new Error('清风未连接，当前无缩略图。');
      paint(box,url);
      if(big.open&&stageWindow<0)paint($('#large'),url);
      if(!sample&&!data.current){status.hidden=false;$('#sampleStatus span').textContent='离线 · 上次的画廊缩略图';}
    }catch(err){
      if(ticket!==drawNumber)return;
      const saved=sample&&savedScene(t,layout==='expanded'?['展开','横排展开','展开实窗']:[layout==='vertical'?'竖排':'横排']);
      const url=saved?.url;
      paint(box,url);if(big.open&&stageWindow<0)paint($('#large'),url);status.hidden=false;$('#retry').hidden=false;
      $('#sampleStatus span').textContent=url?'使用同版本工程留存图，不随预览设置变化。':err.message;
    }finally{if(liveDraw===ticket)liveDraw=0;}
  },90);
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
function caption(x){return (x.owner?titleOf(byId.get(x.owner))+' · ':'')+(x.saved?'工程 · ':'')+x.category+(x.version?' · v'+x.version:'');}
function thumb(x){
  return '<button class="photo" data-picture="'+esc(x.id)+'" title="'+esc(x.name+'　'+x.path)+'"><img loading="lazy" decoding="async" src="'+esc(x.url)+'" alt="'+esc(x.name)+'"><span>'+esc(x.name)+'</span><small>'+esc(caption(x))+'</small></button>';
}
function openFolder(name){return run(()=>send('folder',{key:selected,name}));}
// 两个开关属于窗口布局。只在初次载入时恢复，换款、刷新或临时隐藏目录都不改偏好。
function initDetailSections(settings){
  for(const [box,key] of [[$('#factsBox'),'paneFactsExpanded'],[$('#workFolders'),'paneFilesExpanded']]){
    let open=box.open=settings[key]===true;
    box.ontoggle=()=>{
      if(open===box.open)return;
      open=box.open;
      if(key in settings)send(key,{open}).catch(e=>toast('未能保存展开状态。'+e.message,true));
    };
  }
}
let inspected=null,compareToken=0;
function showWorkSummary(t){
  const pr=creator&&t.project,part=$('#engineering'),jump=$('#versionJump');
  if(inspected===t)return;
  inspected=t;
  ++compareToken;
  $('#readIntro').hidden=$('#pictureBlock').hidden=$('#workNotice').hidden=true;
  $('#workFolders').hidden=$('#timelineBox').hidden=true;
  $('#workDiff').hidden=true;$('#workDiff').replaceChildren();
  const compare=$('#compareWork');
  compare.disabled=false;compare.textContent='核对差异';compare.setAttribute('aria-expanded','false');
  jump.hidden=part.hidden=!pr;
  if(!pr)return;
  const kind=pr.packageOnly?'成品包':pr.shelved?'归档版':'工程版';
  $('#workHeading').textContent=pr.packageOnly?'成品与版本':pr.shelved?'归档与版本':'工程与版本';
  $('#projectLabel').textContent=pr.packageOnly?'打开成品目录':pr.shelved?'打开归档':'打开工程';
  $('#project').title='在 '+data.settings.fileManager+' 中打开 · '+pr.path;
  const installed=!!data.current&&t.installed!==false;
  const versions=[['安装版',!data.current?'未连接':installed?versionOf(t):'未安装'],[kind,versionOf(pr)]];
  $('#versions').innerHTML=versions.map(([k,v])=>'<small>'+k+'</small><b>'+esc(v)+'</b>').join('');
  compare.hidden=!installed||pr.shelved||pr.packageOnly||t.builtin;
  compare.title='逐文件核对 theme.toml 与 assets，仅读取';
  const mismatch=installed&&!!t.version&&!!pr.version&&pr.version!==t.version;
  const hint=$('#versionHint');
  jump.hidden=hint.hidden=!mismatch;
  if(mismatch){
    jump.textContent=kind+' '+versionOf(pr)+' ↓';
    jump.title='查看版本差异';
    const numeric=v=>/^\d+\.\d+\.\d+$/.test(v);
    const diff=numeric(pr.version)&&numeric(t.version)?pr.version.localeCompare(t.version,'en',{numeric:true}):0;
    hint.textContent=diff>0?kind+'较新':diff<0?'安装版较新':'两个版本的版号不同';
  }
}
$('#versionJump').onclick=()=>{
  $('#engineering').scrollIntoView({block:'start'});
  ($('#compareWork').hidden?$('#project'):$('#compareWork')).focus({preventScroll:true});
};
$('#compareWork').onclick=async()=>{
  const button=$('#compareWork'),box=$('#workDiff');
  if(!box.hidden){
    ++compareToken;box.hidden=true;button.textContent='核对差异';button.setAttribute('aria-expanded','false');return;
  }
  const key=selected,request=++compareToken;
  button.setAttribute('aria-expanded','true');button.textContent='收起';
  box.hidden=false;box.textContent='正在核对配置与运行素材……';
  try{
    const rows=await send('compare',{key});
    if(request!==compareToken||selected!==key)return;
    if(!Array.isArray(rows))throw Error('当前作品没有可核对的安装版和工程版。');
    const config=[],assets=[];
    for(const row of rows){
      const match=/^【(.+?)】 (.+)$/.exec(row);
      const path=match?.[2]||row;
      (path==='theme.toml'?config:assets).push('<li><span>'+esc(path)+'</span><small>'+esc(match?.[1]||'')+'</small></li>');
    }
    let html='<div class="diffHead">'+(rows.length?'发现 '+rows.length+' 处差异':icon('check')+'配置与运行素材一致')+'</div>';
    for(const [title,items] of [['配置',config],['运行素材',assets]]){
      if(items.length)html+='<strong>'+title+' · '+items.length+'</strong><ul>'+items.join('')+'</ul>';
    }
    box.innerHTML=html;
  }catch(error){
    if(request!==compareToken||selected!==key)return;
    box.textContent=error.message;
  }
  const retry=document.createElement('button');
  retry.textContent='重新核对';
  retry.onclick=()=>{box.hidden=true;button.click();button.focus({preventScroll:true});};
  box.querySelector('.diffHead')?.append(retry);
  if(!retry.isConnected)box.append(retry);
};
function paintInfo(t,album){
  if(t.id===selected&&t.project?.editable){
    t.project.firstDraft=album.firstDraft;
    showThemeFacts(t);
  }
  const read=$('#readIntro'),hasLog=album.docs.includes('CHANGELOG.md');
  read.hidden=!album.docs.includes('README.md');
  read.onclick=()=>reading.open('README.md');
  const links=$('#links');links.replaceChildren();
  const names={'原稿':'原稿素材','试作':'试作目录','工程素材':'工程素材','预览目录':'预览留存','成品包':'成品包'};
  for(const name of Object.keys(names)){
    if(!album.folders.includes(name))continue;
    const b=document.createElement('button');
    b.innerHTML=icon('folder')+names[name]+icon('external');
    b.title='在 '+data.settings.fileManager+' 中打开';
    b.onclick=()=>openFolder(name);links.append(b);
  }
  $('#workFolders').hidden=!links.childElementCount;
  const tlBox=$('#timelineBox');
  tlBox.hidden=!hasLog;
  if(!hasLog)return;
  const timeline=(album.timeline||[]).filter(x=>x.version||x.title||x.summary).slice(0,2);
  tlBox.innerHTML='<div class="sectionHead"><strong>版本记录</strong><button id="fullLog">'+(timeline.length?'查看全部':'阅读记录')+' ›</button></div>'+
    '<div class="tlList">'+timeline.map(item=>'<div class="tlItem"><div class="tlHead">'+
      (item.version?'<span class="tlVer">v'+esc(item.version)+'</span>':'')+
      (item.title?'<strong>'+esc(item.title)+'</strong>':'')+(item.date?'<time>'+esc(item.date)+'</time>':'')+'</div>'+
      (item.summary?'<p>'+esc(item.summary)+'</p>':'')+'</div>').join('')+'</div>';
  $('#fullLog').onclick=()=>reading.open('CHANGELOG.md');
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
function drawStrip(){
  if(collection?.item.id!==selected||!collection.images)return;
  const rows=detailPictures(collection.item,collection.images);
  const strip=$('#strip'),key=JSON.stringify(rows.map(x=>[x.id,x.name]));
  if(strip.dataset.shortlist===key)return;
  strip.dataset.shortlist=key;
  strip.innerHTML=rows.map(thumb).join('');
}
async function loadAlbum(t,force=false){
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
// 工作区提供固定的用途标签，实际路径及同名目录的后缀由用户工作区决定。
const sourceKinds=new Map([
  ['原稿素材','art'],['试作图片','draft'],['主题工程','project'],
  ['成品包','package'],['图片目录','extra'],['已停做','archive']
]);
const sourceMarks={
  art:'M3 17l5-5 4 4 3-3 6 6M16.5 10.5h.1',
  draft:'M7 17l.8-3 6-6 2.2 2.2-6 6zM12 10l2.2 2.2',
  project:'M3 10h18M9 10v10',
  package:'M8 12l4 4 4-4M12 9v7',
  extra:'M9 13h6m-3-3v6',
  archive:'M9 10l6 6m0-6-6 6',
  assets:'M5.5 12 12 9l6.5 3-6.5 3zM5.5 15.5l6.5 3 6.5-3',
  previews:'M4.5 17.5l5.5-6 4 4 2-2 3.5 4M16 10.5a.85.85 0 1 0 0 .01'
};
function sourceIcon(kind){
  return `<svg aria-hidden="true" viewBox="0 0 24 24" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round">
    <path fill="currentColor" fill-opacity=".13" d="M2 6q0-2 2-2h6l2 2h8q2 0 2 2v10q0 2-2 2H4q-2 0-2-2z"/>
    <path fill="none" d="${sourceMarks[kind]}"/></svg>`;
}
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
  const labels=new Map(Object.entries(data.settings.folderLabels||{}));
  const previewName=(data.settings.directories?.previewName??'previews').toLowerCase();
  const series=new Set(data.items.map(t=>t.series).filter(Boolean));
  const projects=new Set();
  for(const t of data.items){
    const dir=t.project?.path;
    if(!dir||t.project.packageOnly)continue;
    projects.add(dir);
    const parts=dir.split('/');
    if(parts.length>2&&labels.get(parts[0])==='主题工程')series.add(parts[1]);
  }
  // 同一系列在不同来源、全库和单款图片库中都使用相同颜色。
  const colors=new Map();
  for(const name of series){
    let hash=0;
    for(const c of name)hash=(31*hash+c.codePointAt(0))>>>0;
    colors.set(name,hash%5);
  }
  imageTree=new Map([['',{name:'全部图片',count:0,children:[]}]]);
  for(const image of images){
    let path='';
    imageTree.get('').count++;
    const folders=image.path.split(' / ')[0].split('/').slice(0,-1);
    for(const name of folders){
      const next=path?path+'/'+name:name;
      if(!imageTree.has(next)){
        const kind=path?null:sourceKinds.get(labels.get(name))||'extra';
        const title=kind&&kind!=='extra'?labels.get(name):name;
        const parent=imageTree.get(path);
        const projectTree=kind==='project'||parent.projectTree;
        const lower=name.toLowerCase();
        let special=null;
        if(projectTree&&path){
          if(lower==='assets')special='assets';
          else if(lower===previewName||lower==='previews')special='previews';
        }
        const theme=projects.has(next);
        const seriesColor=parent.kind&&!theme?colors.get(name):undefined;
        const color=special?undefined:seriesColor??parent.childColor;
        const childColor=projectTree&&!theme?color:seriesColor;
        imageTree.set(next,{name:title,kind,parent:path,count:0,children:[],projectTree,special,color,childColor});
        parent.children.push(next);
      }
      imageTree.get(next).count++;path=next;
    }
    image.directory=path;
  }
  const collator=new Intl.Collator('zh-CN',{numeric:true});
  const order=[...sourceKinds.values()];
  const rank=path=>order.indexOf(imageTree.get(path).kind);
  for(const [dir,node] of imageTree)node.children.sort((a,b)=>dir?collator.compare(a,b):
    rank(a)-rank(b)||collator.compare(a,b));
}
function drawFolders(){
  if(canManagePhotos)imageTree.set(photoFavorites,{name:'收藏夹',count:overview.filter(x=>x.favorite).length,children:[]});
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
    $('#groupRemoval')?.remove();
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
  albumView.querySelector('#groupRemoval')?.remove();
  photoView.immersive(false);photoView.reset(null);
  if(invalidate)libraryTicket++;
  remember();thumbLoader.disconnect();imageTree.clear();treeBox.replaceChildren();
  albumOwner=null;overview=null;filteredPhotos=[];activePhoto=null;
  albumView.hidden=true;document.body.classList.remove('showPhotos');markPhotoNav();
  wall.replaceChildren();$('#canvas img').removeAttribute('src');showPane();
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
  if(!canManagePhotos||!x||travelling||busy||(remove&&!x.canRecycle))return;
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
let draggingPhoto=false;
async function photoFile(action,x){
  if(!x||draggingPhoto)return;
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
  if(!res)return;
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
    const r=img.getBoundingClientRect();
    p.onImage=e.pointerType==='mouse'&&e.clientX>=r.left&&e.clientX<=r.right&&e.clientY>=r.top&&e.clientY<=r.bottom;
    p.copy=p.onImage&&e.ctrlKey;
    box.setPointerCapture(p.id);
    if(p.copy)return;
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
    if(p.onImage&&(!pose||p.copy||e.ctrlKey)){stop();photoFile('dragPhoto',activePhoto);return;}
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

// The editor and the raw TOML view share one draft per project.
const licenseSelect=$('#metaLicense'),licenseId=$('#licenseId'),licenseText=$('#licenseText'),licenseUrl=$('#licenseUrl');
licenseSelect.add(new Option('未声明',''));
for(const [id,title] of licensePresets){
  const label=licenseTitle(id);
  licenseSelect.add(new Option(label===title?label:label+' · '+title,id));
}
licenseSelect.add(new Option('自定义协议','other'));
function validLicenseLink(value){
  // Keep raw URL checks in sync with ProjectMeta.LicenseUri before URL normalizes the input.
  if(!/^https?:\/\/[^/?#@%]+(?:[/?#]|$)/i.test(value)||
     /[\s\p{Cc}\uFEFF\\"<>^|{}\x60]|%(?![0-9a-fA-F]{2})/u.test(value))return false;
  try{
    const uri=new URL(value);
    return !!uri.hostname&&!uri.username&&!uri.password;
  }catch{return false;}
}
function showLicense(t,editable){
  const info=t.licenseInfo,link=$('#licenseLink'),difference=$('#licenseDifference');
  $('#licenseName').textContent=info.label;
  $('#licenseEdit').hidden=!editable;
  link.hidden=!info.url||!validLicenseLink(info.url);
  link.title=info.url||'';
  $('#licenseNote').textContent=[info.summary!==info.label&&info.summary,info.note,link.hidden&&info.url].filter(Boolean).join('\n');
  const installed=info.installed;
  difference.hidden=!installed;
  difference.textContent=installed?'安装版 · '+installed.label+(installed.label===info.label?'（说明或链接不同）':''):'';
  difference.title=installed?[installed.note,installed.url].filter(Boolean).join('\n'):'';
}
$('#licenseLink').onclick=()=>{
  const info=byId.get(selected)?.licenseInfo;
  if(info?.url)send('openLicense',{key:selected,url:info.url}).catch(error=>toast(error.message,true));
};
function termsPayload(draft){
  return licenseFields.some(k=>(draft.terms[k]??'')!==(draft.originalTerms[k]??''))?{terms:draft.terms}:{};
}
function showLicenseFields(draft){
  const choice=draft.licenseChoice;
  licenseSelect.value=choice;
  licenseId.parentElement.hidden=choice!=='other';
  licenseText.parentElement.hidden=licenseUrl.parentElement.hidden=!choice;
  licenseId.value=draft.terms.license||'';
  licenseText.value=draft.terms.license_text||'';
  licenseUrl.value=draft.terms.license_url||'';
}
licenseSelect.onchange=()=>{
  const draft=metaDrafts.get(draftKey(selected));
  if(!draft||draft.saving)return;
  const id=licenseSelect.value;
  draft.licenseChoices.set(draft.licenseChoice,draft.terms);
  draft.licenseChoice=id;
  if(!id)draft.terms={};
  else if(draft.licenseChoices.has(id))draft.terms=draft.licenseChoices.get(id);
  else if(id==='other')draft.terms={license:'custom'};
  else if(id==='reserved')draft.terms={license:id,license_text:'保留权利，仅供个人使用。别人可以下载、自己改着用，但不能重新发布原版或修改版。'};
  else{
    const path=id==='CC0-1.0'?'publicdomain/zero/1.0':'licenses/'+id.slice(3,-4).toLowerCase()+'/4.0';
    draft.terms={license:id,license_url:'https://creativecommons.org/'+path+'/deed.zh-hans'};
  }
  showLicenseFields(draft);showPackageChoice(draft);validateMeta(draft);
};
for(const [field,key] of [[licenseId,'license'],[licenseText,'license_text'],[licenseUrl,'license_url']]){
  field.oninput=()=>{
    const draft=metaDrafts.get(draftKey(selected));
    if(!draft||draft.saving)return;
    draft.terms[key]=key==='license_text'?field.value:field.value.trim();
    validateMeta(draft);
  };
}

const metaDrafts=new Map(), metaEditor=$('#metaEditor'), descriptionField=$('#metaDescription'), tagsField=$('#metaTags');
// Workspace paths use a display label as their first component. That label
// may change if a second folder with the same name is enabled.
function projectPath(value){
  return String(value||'').replaceAll('\\','/').replace(/\/+/g,'/').replace(/\/\.(?=\/|$)/g,'').replace(/\/$/,'').toLowerCase();
}
function draftKey(key){
  const root=projectPath(data.settings.directories?.projects||data.settings.workspace);
  const sub=projectPath(byId.get(key)?.project?.path).split('/').slice(1).join('/');
  return JSON.stringify([root,sub,key]);
}
function projectDrafts(include=()=>true){
  const meta=[...metaDrafts].filter(([key])=>include(key));
  const configs=[...(themeConfig.draftKeys||[])].filter(include);
  const changed=meta.filter(([,d])=>d.description!==d.originalDescription||d.tags!==d.originalTags||termsPayload(d).terms);
  const labels=[];
  if(changed.length)labels.push(changed.length+' 款作品的描述、标签或协议');
  if(configs.length)labels.push(configs.length+' 款作品的 TOML');
  return {labels,discard(){
    for(const [key,draft] of meta)if(metaDrafts.get(key)===draft)metaDrafts.delete(key);
    for(const key of configs)themeConfig.discardDraft(key);
  }};
}
// Only an explicit workspace change can discard drafts. A temporary scan
// failure or an unavailable drive must leave the user's text recoverable.
function leavingProjects(enabled,dirs){
  const root=projectPath(dirs?.projects),disabled=dirs?.disabled||[];
  const nested=['originals','drafts','packages','archive'].map(k=>dirs?.[k]).concat(dirs?.extras||[])
    .filter(Boolean).map(projectPath).filter(path=>path.startsWith(root+'/'));
  const excluded=[...(dirs?.exclude||[]).map(projectPath),...nested];
  return projectDrafts(key=>{
    if(!enabled||!root||disabled.includes('projects'))return true;
    const [prior,sub]=JSON.parse(key);
    if(prior!==root)return true;
    const folder=sub?root+'/'+sub:root;
    return excluded.some(dir=>folder===dir||folder.startsWith(dir+'/'));
  });
}
function showMetadata(t){
  const editable=creator&&t.project?.editable;
  const draft=editable&&metaDrafts.get(draftKey(t.id));
  $('#metaRead').hidden=!!draft;
  $('#metaEdit').hidden=!editable||!!draft;
  metaEditor.hidden=!draft;
  showLicense(t,editable);
  if(draft){
    showLicenseFields(draft);
    showPackageChoice(draft);
    descriptionField.value=draft.description;tagsField.value=draft.tags;
    fitDescription();
    validateMeta(draft);
  }else if(editable&&!t.description&&!t.tags.length)$('#description').textContent='暂无描述和标签';
}
function showPackageChoice(draft){
  const target=draft.packageTarget,box=$('#metaSync'),hint=$('#metaPackageHint');
  $('#metaPackage').hidden=!target;
  box.disabled=!target?.stamp;
  box.checked=!!draft.sync;
  box.title=target?.path||target?.issue||'';
  hint.hidden=!target?.issue&&!draft.sync;
  hint.textContent=target?.issue||(draft.sync?target.path+'\n保存时备份原包，同步描述、标签和协议。'+
    (draft.licenseChoice?'':'包内协议也会清空。'):'');
  if(draft.syncError)hint.textContent+='\n'+draft.syncError;
  hint.classList.toggle('error',!!draft.syncError);
  $('#metaScope').textContent=draft.config?(draft.sync?'同时保存 TOML 草稿与成品包':'同时保存 TOML 草稿'):
    draft.sync?'工程与成品包':'仅修改工程';
}
$('#metaSync').onchange=e=>{
  const draft=metaDrafts.get(draftKey(selected));
  if(!draft?.packageTarget?.stamp||draft.saving)return;
  draft.sync=e.target.checked;
  draft.syncError='';
  showPackageChoice(draft);
  validateMeta(draft);
};
const descriptionMin=10,descriptionMax=200;
let fitDescription=()=>{};
if(!CSS.supports('field-sizing','content')){
  fitDescription=()=>{
    if(!descriptionField.clientWidth)return;
    descriptionField.style.height='auto';
    descriptionField.style.height=(descriptionField.scrollHeight+2)+'px';
  }
  descriptionField.addEventListener('input',fitDescription);
  new ResizeObserver(fitDescription).observe(descriptionField);
  descriptionField.addEventListener('focus',fitDescription);
}
function validateMeta(draft){
  const count=Array.from(draft.description.replace(/\r\n/g,'\n')).length;
  const issue=count<descriptionMin?'还差 '+(descriptionMin-count)+' 字':count>descriptionMax?'已超出 '+(count-descriptionMax)+' 字':'';
  $('#descriptionCount').textContent=count+' 字（限 '+descriptionMin+'–'+descriptionMax+' 字）'+issue;
  descriptionField.setAttribute('aria-invalid',String(!!issue));
  const tags=draft.tags.split(/[,，、]/).map(v=>v.trim()).filter(Boolean);
  $('#tagCount').textContent=tags.length+' / 5';
  const changedLicense=!!termsPayload(draft).terms;
  const licenseIssue=draft.licenseChoice==='other'&&!draft.terms.license?.trim()&&changedLicense?
    '请填写协议标识。':draft.terms.license_url&&!validLicenseLink(draft.terms.license_url)&&(changedLicense||draft.sync)?
    '协议链接请使用完整的 HTTP 或 HTTPS 网址。':'';
  const warning=draft.error||licenseIssue||(tags.length>5?'最多 5 个标签':new Set(tags).size!==tags.length?'请移除重复标签':'');
  $('#metaWarning').hidden=!warning;$('#metaWarning').textContent=warning;
  $('#metaSave').disabled=!!issue||!!warning||!!draft.saving;
}
$('#metaEdit').onclick=()=>editMetadata(false);
$('#licenseEdit').onclick=()=>editMetadata(true);
async function editMetadata(focusLicense){
  const t=byId.get(selected);
  if(!creator||!t?.project?.editable)return;
  const key=draftKey(t.id);
  try{
    $('#licenseEdit').disabled=$('#metaEdit').disabled=true;
    const meta=await themeConfig.readMetadata(t);
    if(selected!==t.id||draftKey(t.id)!==key||!creator||!settingsPane.hidden||reading.active||themeConfig.hasDraft(t)!==!!meta.config)return;
    meta.terms??={};
    if(licenseInfo(meta.terms).key==='unknown')throw Error('请先在 TOML 中检查协议字段，协议需要使用字符串。');
    meta.originalTerms={...meta.terms};
    meta.licenseChoice=licensePresets.has(meta.terms.license)?meta.terms.license:
      licenseInfo(meta.terms).key==='none'?'':'other';
    meta.licenseChoices=new Map();
    meta.originalDescription=meta.description;
    meta.originalTags=meta.tags;
    metaDrafts.set(key,meta);showMetadata(t);
    (focusLicense?licenseSelect:descriptionField).focus();
    if(focusLicense)licenseSelect.scrollIntoView({block:'center'});
  }catch(err){toast(err.message,true);}
  finally{$('#licenseEdit').disabled=$('#metaEdit').disabled=false;}
}
descriptionField.oninput=tagsField.oninput=function(){
  const draft=metaDrafts.get(draftKey(selected));
  if(!draft||draft.saving)return;
  if(this===descriptionField)draft.description=descriptionField.value;
  else draft.tags=tagsField.value;
  validateMeta(draft);
};
$('#metaCancel').onclick=()=>{
  metaDrafts.delete(draftKey(selected));
  if(byId.has(selected))showMetadata(byId.get(selected));
};
$('#metaSave').onclick=()=>run(async()=>{
  const key=selected,id=draftKey(key),draft=metaDrafts.get(id);
  if(!draft||draft.saving||$('#metaSave').disabled)return;
  draft.syncError='';showPackageChoice(draft);
  draft.saving=true;metaEditor.inert=true;validateMeta(draft);
  try{
    const saved=await themeConfig.saveMetadata(key,draft);
    metaDrafts.delete(id);
    if(saved.changed||saved.packageChanged)await scan();
    else if(key===selected){showMetadata(byId.get(key));themeConfig.details(byId.get(key));}
    const result=saved.packageWarning||(saved.packageChanged?'已同步描述、标签和协议，原包已备份。':
      draft.sync?'工程和成品包的文案已一致。':saved.changed?'已保存到工程，原配置已备份':'工程内容没有变化');
    toast(result+(saved.cacheWarning?' 预览缓存清理失败，请手动刷新。':''),!!(saved.packageWarning||saved.cacheWarning));
  }catch(error){
    if(error.code==='packageSync'&&draft.sync&&metaDrafts.get(id)===draft){
      draft.syncError=error.message;
      if(selected===key)showPackageChoice(draft);
      else toast(error.message,true);
    }else{
      if(error.code==='projectConflict')draft.error=error.message;
      toast(error.message,true);
    }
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
  const record=reading.snapshot();
  const s={kind,selected,scope,paneOpen,query:q.value,tags:[...tags],stage:stage.value,licenseScope,
    sort:sort.value,install:installFilter.value,documentName:record?.name};
  if(!albumView.hidden)Object.assign(s,{folder:folderPath,category:photoFilter,
    search:photoQuery.value,photo:activePhoto?.id||null});
  return {...s,identity:JSON.stringify(s),layout,style,record,count:quantity.value,
    scroll:record?.wide?record.listTop:$('#scroll').scrollTop,
    side:nav.scrollTop,right:record?.detailTop??$('#paneBody').scrollTop,wall:wall.scrollTop,tree:$('#sourceTree').scrollTop};
}
function travelButtons(){
  for(const b of $$('[data-travel]'))b.disabled=travelling||!(b.dataset.travel==='1'?future:past).length;
}
function resetTravel(){past.length=future.length=0;travelButtons();}
function remember(){
  if(skipTravel||travelling||!initialized||!room.hidden)return;
  const state=place();
  if(state.identity!==past.at(-1)?.identity)past.push(state);
  if(past.length>100)past.shift();
  future.length=0;travelButtons();
}
async function restorePlace(s){
  const sameAlbum=overview&&!albumView.hidden&&s.kind===place().kind&&s.selected===selected;
  if(!sameAlbum&&!albumView.hidden)leaveAlbum();
  if(!sameAlbum){
    reading.leave();
    if(big.open&&s.kind!=='stage')big.close();
    scope=s.scope;q.value=s.query;stage.value=s.stage;licenseScope=s.licenseScope||'all';sort.value=s.sort;tags=new Set(s.tags);
    validateScope();
    if(view==='names'&&s.kind==='album')changeView('compact');
    installFilter.value=view==='names'?s.install:'all';
    selected=byId.has(s.selected)?s.selected:data.current||data.items[0]?.id;
    paneOpen=s.paneOpen;layout=s.layout;style=s.style;quantity.value=s.count;
    $$('.tabs button[data-layout],.tabs button[data-style]').forEach(b=>b.classList.toggle('selected',b.dataset.layout===layout||b.dataset.style===style));
    renderNav();render();showPane();
    $('#scroll').scrollTop=s.scroll;nav.scrollTop=s.side;$('#paneBody').scrollTop=s.right;
    if(s.record&&s.record.key===selected&&reading.available(s.record)&&!pane.hidden)
      await reading.display({...s.record});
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
  if($('#exitGuard'))return;
  if(dictionaryActive){if(delta<0)await leaveDictionary(()=>{});return;}
  if(photoView.open){photoView.immersive(false);return;}
  if(!initialized||travelling||busy||(!albumView.hidden&&!overview)||modal.open||roomPending||!room.hidden||navDrag||groupDrag||$('#groupDraft'))return;
  if(!$('#phrasePage').hidden){if(delta<0)changePhrase(leaveThemePhrases,'返回前');return;}
  if(!$('#groupPhrasePane').hidden){if(delta<0)closeGroupPhrase();return;}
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
