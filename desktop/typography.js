// Portable UI type scale. No host, network or persistence dependencies.
export const UiType=(()=>{
  const stack='"Segoe UI","Microsoft YaHei UI","Microsoft YaHei",sans-serif';
  const roles={body:400,link:450,control:500,emphasis:550,selected:600,name:620,heading:650,strong:700};
  const clamp=(n,min,max)=>Math.max(min,Math.min(n,max));
  function resolve(font,available,renderName){
    const axes=available||[], settings=font.axes||{};
    const names=font.ui&&available!==null?new Set([renderName,font.ui].filter(Boolean)):[];
    const face=Array.from(names,name=>'"'+CSS.escape(name)+'",').join('')+stack;
    const weight=axes.find(a=>a.tag==='wght');
    const lower=weight?Math.max(1,weight.min):1,upper=weight?Math.min(1000,weight.max):1000;
    const base=clamp(weight&&Number.isFinite(settings.wght)?settings.wght:400,lower,upper);
    // Preserve each role up to the heaviest available face. Compress the gaps
    // together at the top of a narrow range instead of clipping all headings.
    const scale=Math.min(1,(upper-base)/300);
    const weights={};
    for(const [role,level] of Object.entries(roles))weights[role]=base+(level-400)*scale;
    const extra=[];
    for(const a of axes){
      const value=settings[a.tag];
      if(a.tag!=='wght'&&Number.isFinite(value)&&/^[a-zA-Z0-9 ]{4}$/.test(a.tag))
        extra.push('"'+a.tag+'" '+clamp(value,a.min,a.max));
    }
    const optical=axes.some(a=>a.tag==='opsz')&&Number.isFinite(settings.opsz)?'none':'auto';
    const local=[];
    if(axes.length){
      // Windows exposes optical families such as Segoe UI Variable and Sitka
      // through a named Text instance. Keep the ordinary family as a fallback.
      for(const name of names){
        local.push(name);
        if(axes.some(a=>a.tag==='opsz'))local.push(name+' Text');
      }
    }
    return {face,size:font.size,weights,optical,axes:extra.join(',')||'normal',
      source:local.map(name=>'local("'+CSS.escape(name)+'")').join(','),
      range:weight?lower+' '+upper:'400'};
  }
  const bindings=new WeakMap();
  let serial=0;
  function release(node){
    const prior=bindings.get(node);
    if(prior?.face)document.fonts.delete(prior.face);
    bindings.delete(node);
  }
  // A plain system family may expose only named instances. Declare the
  // continuous range on a local face. Keep the readable stack while it loads.
  function bind(node,type){
    const variationSettings=node===document.documentElement?type.axes:'normal';
    const key=JSON.stringify([type.source,type.range,variationSettings]);
    let entry=bindings.get(node);
    if(entry?.key===key)return entry;
    release(node);
    entry={key};
    bindings.set(node,entry);
    if(type.source&&typeof FontFace!=='undefined'){
      try{
        const face=new FontFace('LocalUI'+(++serial),type.source,
          {weight:type.range,variationSettings,display:'swap'});
        document.fonts.add(face);
        entry.face=face;
        entry.ready=face.load().catch(()=>document.fonts.delete(face));
      }catch{/* Older renderers keep the installed family and fallback stack. */}
    }
    return entry;
  }
  function apply(node,type){
    const {face,ready}=bind(node,type);
    const family=face?face.family+','+type.face:type.face;
    const style=node.style;
    style.setProperty('--face',family);
    style.setProperty('--axes',type.axes);
    style.setProperty('--optical',type.optical);
    for(const [role,value] of Object.entries(type.weights))style.setProperty('--weight-'+role,value);
    style.fontSize=type.size+'px';
    return {...type,face:family,ready};
  }
  // Keep typed values independent of the slider step and pointer snapping.
  function slider(row,{name,tag,min,max,value,optional=false},change){
    row.classList.add('typeSlider');
    row.innerHTML='<span></span><div class="typeTrack"><input type="range"><span class="typeTicks" aria-hidden="true"></span></div><input type="number">';
    row.firstChild.textContent=name;
    const [range,field]=row.querySelectorAll('input'),ticks=row.querySelector('.typeTicks');
    const weight=tag==='wght',span=max-min;
    range.setAttribute('aria-label',name);
    field.setAttribute('aria-label',name+'数值');
    range.min=field.min=min;range.max=field.max=max;
    range.step=weight?1:span<5?0.01:0.1;
    field.step=optional?1:'any';
    field.required=!optional;
    field.title=min+' 至 '+max;
    if(optional)field.placeholder='默认';
    field.value=value??'';
    range.value=value??400;
    const marks=new Map();
    if(weight&&span>0){
      for(let n=Math.ceil(Math.max(min,1)/50)*50;n<=Math.min(max,1000);n+=50){
        const tick=document.createElement('i');
        tick.style.left=(n-min)/span*100+'%';
        if(n%100)tick.className='minor';
        ticks.append(tick);marks.set(n,tick);
      }
    }
    let dragging=false,active,hint;
    if(marks.size){
      range.onpointermove=e=>{
        const rect=ticks.getBoundingClientRect();
        const n=min+(e.clientX-rect.left)*span/rect.width;
        const next=marks.get(Math.round(n/50)*50);
        if(hint===next)return;
        hint?.classList.remove('near');
        hint=next;
        hint?.classList.add('near');
      };
      range.onpointerleave=()=>{hint?.classList.remove('near');hint=null;};
    }
    function paint(){
      const n=+range.value;
      range.style.setProperty('--progress',(span>0?(n-min)/span*100:0)+'%');
      active?.classList.remove('current');
      active=marks.get(field.valueAsNumber);
      active?.classList.add('current');
    }
    range.onpointerdown=()=>{dragging=true;};
    range.onpointerup=range.onpointercancel=range.onlostpointercapture=range.onblur=range.onkeydown=()=>{dragging=false;};
    range.oninput=()=>{
      const n=+range.value,near=Math.round(n/50)*50;
      if(dragging&&marks.has(near)&&n>min&&n<max){
        const distance=Math.abs(n-near);
        if(distance<=9&&distance*ticks.clientWidth<=7*span)range.value=near;
      }
      field.value=range.value;
      paint();change(+range.value);
    };
    field.onfocus=()=>field.select();
    field.oninput=()=>{
      if(!field.validity.valid)return;
      const n=field.value===''?null:field.valueAsNumber;
      range.value=n??400;
      paint();change(n);
    };
    field.onkeydown=e=>{
      if(e.isComposing)return;
      if(e.key==='Enter'){
        e.preventDefault();
        if(field.reportValidity())field.blur();
      }
    };
    paint();
    return {range,field};
  }
  return {resolve,apply,release,slider};
})();
