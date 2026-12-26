import { $, $$, icon } from './dom.js';

const viewer=$('#viewer');

const imageBody=$('#albumBody'),separators=$$('.imageSplit');
let columnRatios=[.205,.52],dragColumn=null;
export function fitColumns(which=-1,wanted=0){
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

// 缩放以原图像素为单位，x、y 是图像左上角在预览区中的位置。
export function createPhotoView({currentPhoto,dragPhoto}){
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
      previous={id:currentPhoto().id,pose};
      dialog.append(viewer);dialog.showModal();
      box.focus({preventScroll:true});
      expand.title='退出沉浸浏览（Esc）';expand.innerHTML=icon('close');
      wake();paint();
    }else{
      clearTimeout(hideTimer);dialog.close();imageBody.append(viewer);
      if($('#toast').parentElement===dialog)document.body.append($('#toast'));
      expand.title='沉浸浏览（双击图片）';expand.innerHTML=icon('expand');
      paint(previous?.id===currentPhoto()?.id?previous.pose:null);previous=null;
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
    if(p.onImage&&(!pose||p.copy||e.ctrlKey)){stop();dragPhoto();return;}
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
}

export { imageBody };
