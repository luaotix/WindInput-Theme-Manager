// 两个视图共用清风提供的同一份主题列表。切换模式不产生主题副本。
const big=$('#stageView');
const countOptions=quantity.innerHTML;
let lastDefault;
function syncMode(s){
  creator=s.creator;preview=s.preview;
  document.body.classList.toggle('reader',!creator);
  document.body.classList.toggle('previewBuild',preview);
  $('#settings').title='设置 · '+(creator?'制作模式':'浏览模式')+' (Ctrl+,)';
  $('.brand small').textContent=(creator?'制作模式':'浏览模式')+' · Preview';
  initSidebar(s.sidebar);
  styleText(document.documentElement,s.font);
  $('#stage').hidden=!creator;
  $('#worksPanel').hidden=!creator||!s.workspace;
  $('#settings').disabled=!!data.trial;
  if(!creator){
    if(['mine','local','shelf'].includes(scope)||scope.startsWith('s:'))scope='all';
    stage.value='all';
    contrast=false;
  }
  if(s.quantity!==lastDefault){quantity.value=lastDefault=s.quantity;}
}
/*PREFERENCES*/
$('#settings').onclick=showSettings;
$('#market').onclick=()=>run(()=>send('market'));
function updateSteps(rows=matching()){
  const pos=rows.findIndex(t=>t.id===selected);
  const text=pos<0?'':(pos+1)+' / '+rows.length;
  $('#position').textContent=$('#stageCount').textContent=text;
  $('#stepper').hidden=creator||rows.length<2;
  for(const b of [$('#prevTheme'),$('#nextTheme'),$('#stagePrev'),$('#stageNext')])b.disabled=rows.length<2;
}
function stepTheme(direction){
  const rows=matching();
  if(!rows.length||data.trial)return;
  let i=rows.findIndex(t=>t.id===selected);
  for(let n=0;n<rows.length;n++){
    i=(i+direction+rows.length)%rows.length;
    if(!big.open||rows[i].installed!==false)break;
  }
  const item=rows[i];
  if(big.open&&item.installed===false)return big.close();
  details(item);
  $$('#gallery article').find(a=>a.dataset.key===item.id)?.scrollIntoView({block:'nearest'});
  if(big.open)renderStage();
}
function renderStage(){
  const t=byId.get(selected);
  if(!t||t.installed===false)return big.close();
  $('#stageTitle').textContent=titleOf(t);
  $('#stageDesc').textContent=t.description;
  $('#stageTags').innerHTML=t.tags.map(tag=>'<span>'+esc(tag)+'</span>').join('');
  $('#stageInfo').hidden=!t.description&&!t.tags.length;$('#stageInfo').scrollTop=0;
  $('#stageLike').classList.toggle('liked',fav(t));
  $('#stageLike').title=fav(t)?'取消收藏':'收藏';
  $('#stageLayout').textContent=layout==='horizontal'?'切换竖排':'切换横排';
  $('#stageStyle').textContent=style==='light'?'切换深色':'切换浅色';
  $('#stageQuantity').value=quantity.value;
  const panel=$('#large');
  panel.style.setProperty('--tint',t.bg);
  panel.className='preview '+style;
  $('#large img').removeAttribute('src');
  const src=$('#nativeImage img').getAttribute('src');
  if(src)paint(panel,src);
  else {panel.classList.add($('#nativeImage').classList.contains('missing')?'missing':'waiting');}
}
function openStage(){
  if(data.trial||!selected||byId.get(selected)?.installed===false||big.open)return;
  if(contrast){contrast=false;drawPane(true);}
  big.showModal();renderStage();
}
$('#stageQuantity').innerHTML=countOptions;
$('#stageQuantity').onchange=e=>{quantity.value=e.target.value;drawPane(true);renderStage();};
$('#stageReload').onclick=()=>{drawPane(true);renderStage();};
$('#stageLayout').onclick=()=>{$('[data-layout='+(layout==='horizontal'?'vertical':'horizontal')+']').click();renderStage();};
$('#stageStyle').onclick=()=>{$('[data-style='+(style==='light'?'dark':'light')+']').click();renderStage();};
$('#stageLike').onclick=async()=>{await favorite(byId.get(selected));renderStage();};
$('#stageClose').onclick=()=>big.close();
$('#stagePrev').onclick=$('#prevTheme').onclick=()=>stepTheme(-1);
$('#stageNext').onclick=$('#nextTheme').onclick=()=>stepTheme(1);
$('#nativeImage').onclick=openStage;
$('#nativeImage').onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();openStage();}};
big.onkeydown=e=>{
  if(e.target.tagName==='SELECT')return;
  if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();stepTheme(e.key==='ArrowLeft'?-1:1);}
};
big.onclose=()=>{
  $('#large img').removeAttribute('src');
  if($('#toast').parentElement===big)document.body.appendChild($('#toast'));
};
big.onclick=e=>{if(e.target===big)big.close();};
function previewState(){
  if(!initialized||busy||modal.open||big.open||data.trial||!albumView.hidden)return null;
  return {selected,scope,paneOpen,layout,style,sort:sort.value,stage:stage.value,quantity:quantity.value,
          tags:[...tags],q:q.value,scroll:$('#scroll').scrollTop,right:$('#paneBody').scrollTop};
}
function restoreView(){
  const old=JSON.parse(new TextDecoder().decode(Uint8Array.from(atob(document.body.dataset.restore),v=>v.charCodeAt(0))));
  if(!old?.scope)return;
  if(byId.has(old.selected))selected=old.selected;
  scope=old.scope;paneOpen=old.paneOpen;q.value=old.q;tags=new Set(old.tags);
  sort.value=old.sort;stage.value=old.stage;quantity.value=old.quantity;
  layout=old.layout;style=old.style;
  $$('.tabs button').forEach(b=>b.classList.toggle('selected',b.dataset.layout===layout||b.dataset.style===style));
  renderNav();render();showPane();
  $('#scroll').scrollTop=old.scroll;$('#paneBody').scrollTop=old.right;
}
