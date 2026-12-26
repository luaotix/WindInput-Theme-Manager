import { $, $$, settingsPane } from './dom.js';
import { bridge } from './host.js';

function syncCaptionSettings(){
  const button=$('#settings');
  button.disabled=!$('#room').hidden||!!$('dialog[open]')||settingsPane.inert;
  bridge.notify({op:'captionSettings',args:{open:!settingsPane.hidden,enabled:!button.disabled,tip:button.title}});
}
const settingsState=new MutationObserver(syncCaptionSettings);
for(const node of [settingsPane,$('#room'),...$$('dialog')])
  settingsState.observe(node,{attributes:true,attributeFilter:['hidden','open','inert']});
settingsState.observe($('#settings'),{attributes:true,attributeFilter:['title','aria-expanded']});
let captionType,captionKey,captionDpi=0;
export function onCaptionMessage(data){
  if(!Number.isInteger(data.captionDpi))return;
  // 使用系统标题栏时，保留侧栏顶部的无障碍入口。
  $('#settings').hidden=data.captionDpi>0;
  if(data.captionDpi===captionDpi)return;
  captionDpi=data.captionDpi;
  if(captionType)syncCaption(captionType);
}
// The title text uses the same shaping engine as the page. Rebuild on type or DPI changes.
export async function syncCaption(type){
  captionType=type;
  // WebView zoom and the native window DPI can differ even on one display.
  const dpi=captionDpi,key=JSON.stringify([dpi,devicePixelRatio,type]);
  if(key===captionKey)return;
  captionKey=key;
  const width=Math.round(448*dpi/96),height=Math.round(34*dpi/96);
  if(width>2688||height<1)return;
  const fail=()=>{if(key===captionKey)bridge.notify({op:'captionMask',args:{}});};
  try{
    await type.ready;
    if(key!==captionKey)return;
    const canvas=document.createElement('canvas');
    canvas.width=width;canvas.height=height;
    const ctx=canvas.getContext('2d'),text=document.body.dataset.name+'　·　'+document.body.dataset.version;
    const size=Math.min(height*.62,Math.max(12,type.size-1)*devicePixelRatio);
    const setFont=px=>{ctx.font=type.weights.body+' '+px+'px '+type.face;};
    setFont(size);
    const m=ctx.measureText(text);
    const fit=Math.min(1,(width-10)/m.width,(height-6)/(m.actualBoundingBoxAscent+m.actualBoundingBoxDescent));
    if(fit<1)setFont(size*fit);
    const {actualBoundingBoxAscent:up,actualBoundingBoxDescent:down}=ctx.measureText(text);
    ctx.fillText(text,Math.round(2*dpi/96),Math.round((height+up-down)/2));
    const pixels=ctx.getImageData(0,0,width,height).data;
    const alpha=new Uint8Array(width*height);
    for(let i=0;i<alpha.length;i++)alpha[i]=pixels[i*4+3];
    if(!alpha.some(Boolean))return fail();
    let bytes='';
    for(let i=0;i<alpha.length;i+=8192)bytes+=String.fromCharCode(...alpha.subarray(i,i+8192));
    bridge.notify({op:'captionMask',args:{dpi,mask:btoa(bytes)}});
  }catch{fail();}
}
window.addEventListener('resize',()=>{if(captionType)syncCaption(captionType);});
