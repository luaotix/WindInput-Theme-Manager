import { $, esc } from './dom.js';
import { shortcutAction } from './shortcut-keys.js';

// The textarea owns text input, selection and undo. The mirror and search hits
// only point into the raw text, even when a match crosses token boundaries.
export function createConfigSource(input,{copy,getDraft,track,updateTabs,switchTab}){
  const query=$('#cfgQuery'),mirror=$('#cfgMirror'),sections=$('#cfgSections'),outline=$('#cfgOutline');
  let matches=[],index=-1,foldCase=true,wrap=true;
  let painted=[],paintedAnalysis=null;

  function position(){
    return {query:query.value,hit:index,foldCase,top:input.scrollTop,left:input.scrollLeft,
      cursor:input.selectionStart,end:input.selectionEnd};
  }
  function clear(){
    matches=[];index=-1;painted=[];paintedAnalysis=null;
    mirror.replaceChildren();outline.replaceChildren();
    input.classList.remove('composing');
    input.value=query.value='';
  }
  function restore(d,pos){
    input.readOnly=!d.editable;
    input.value=d.text;query.value=pos.query||'';
    foldCase=pos.foldCase!==false;
    $('#cfgCase').setAttribute('aria-pressed',String(!foldCase));
    $('#cfgSource').hidden=false;
    input.setSelectionRange(pos.cursor||0,pos.end||0);
    track(d);renderOutline();find(false,pos.hit);resize();
    input.scrollTop=pos.top||0;input.scrollLeft=pos.left||0;syncScroll();
  }
  function updateAnalysis(){
    renderOutline();
    if(getDraft().tab==='source')paint();
  }
  function refreshMatches(){find(false,index);}

  function syncScroll(){
    mirror.scrollTop=input.scrollTop;
    mirror.scrollLeft=input.scrollLeft;
    if(!getDraft()||!outline.offsetWidth||outlineFrame)return;
    outlineFrame=requestAnimationFrame(()=>{
      outlineFrame=0;
      if(!getDraft()||!outline.offsetWidth)return;
      let lo=0,hi=outline.children.length;
      while(lo<hi){
        const i=(lo+hi)>>1,line=mirror.children[+outline.children[i].dataset.row-1];
        if(line&&line.offsetTop<=input.scrollTop+24)lo=i+1;
        else hi=i;
      }
      const button=outline.children[lo-1],prior=outline.querySelector('.current');
      if(button===prior)return;
      prior?.classList.remove('current');
      button?.classList.add('current');
      if(button)button.scrollIntoView({block:'nearest'});
    });
  }
  let outlineFrame=0;
  function resize(){
    if(!getDraft()||!input.clientWidth)return;
    mirror.style.width=input.clientWidth+'px';
    mirror.style.height=input.clientHeight+'px';
    syncScroll();
  }
  new ResizeObserver(resize).observe(input);
  input.onscroll=syncScroll;
  input.addEventListener('compositionstart',()=>input.classList.add('composing'));
  input.addEventListener('compositionend',()=>input.classList.remove('composing'));
  $('#cfgWrap').onclick=()=>{
    wrap=!wrap;
    input.wrap=wrap?'soft':'off';
    $('#cfgCode').classList.toggle('nowrap',!wrap);
    $('#cfgWrap').setAttribute('aria-pressed',String(wrap));
    resize();
  };
  $('#cfgCopy').onclick=e=>{const d=getDraft();if(d)copy(d.text,e.currentTarget);};

  function renderOutline(){
    const d=getDraft();
    const tables=d.analysis.tables||[];
    sections.replaceChildren(new Option('跳转到段',''));
    outline.replaceChildren();
    sections.disabled=!tables.length;outline.hidden=!tables.length;
    const counts=new Map(),seen=new Map();
    for(const t of tables)counts.set(t.name,(counts.get(t.name)||0)+1);
    for(const t of tables){
      const n=(seen.get(t.name)||0)+1;
      seen.set(t.name,n);
      const label=t.name+(counts.get(t.name)>1?' · '+n:'');
      sections.add(new Option(label,t.row));
      const jump=document.createElement('button');
      jump.textContent=label;jump.title='第 '+t.row+' 行 · '+label;
      jump.dataset.row=t.row;
      if(t.array)jump.className='cfgArray';
      jump.onclick=()=>goTo(t.row);
      outline.append(jump);
    }
  }
  sections.onchange=()=>{if(sections.value)goTo(+sections.value);};
  function goTo(row,column=1){
    const line=mirror.children[row-1];
    if(!line)return;
    const start=+line.dataset.start+Math.min(line.textContent.length,Math.max(0,column-1));
    input.focus({preventScroll:true});input.setSelectionRange(start,start);
    input.scrollTop=Math.max(0,line.offsetTop-20);input.scrollLeft=0;
    sections.value=String(row);
    if(sections.selectedIndex<0)sections.selectedIndex=0;
    syncScroll();
  }

  function goToError(row,column){
    goTo(Math.min(row,mirror.children.length),column);
  }
  function find(reveal=true,at=0){
    matches=[];index=-1;
    const d=getDraft();
    if(!d)return;
    const term=query.value;
    if(term){
      const literal=term.replace(/[.*+?^$(){}|[\]\\]/g,'\\$&');
      const regex=new RegExp(literal,foldCase?'giu':'gu');
      for(const hit of d.text.matchAll(regex))matches.push(hit.index);
      if(matches.length)index=Math.max(0,Math.min(at??0,matches.length-1));
    }
    paint();if(reveal)showHit();
  }
  function showHit(){
    const el=mirror.querySelector('.cfgHit.active');
    if(!el)return;
    const r=el.getBoundingClientRect(),box=input.getBoundingClientRect();
    input.scrollTop+=r.top-box.top-(input.clientHeight-r.height)/2;
    if(!wrap)input.scrollLeft+=r.left-box.left-input.clientWidth/3;
    syncScroll();
  }
  function step(by){
    if(!matches.length)return;
    index=(index+by+matches.length)%matches.length;
    paint();showHit();
  }
  function paint(){
    const d=getDraft(),text=d.text;
    updateTabs();
    $('#cfgHits').textContent=query.value?(index+1)+'/'+matches.length:'';
    $('#cfgNext').disabled=$('#cfgPrev').disabled=!matches.length;
    $('#cfgClear').hidden=!query.value;
    const marks=d.analysis.ranges??=(d.analysis.marks||[]).map(([start,len,kind])=>[start,start+len,kind]).sort((a,b)=>a[0]-b[0]);
    const length=query.value.length;
    const lines=text.split('\n');
    const next=[],reuse=!length&&paintedAnalysis===d.analysis;
    let mi=0,hi=0,offset=0;
    for(let row=0;row<lines.length;row++){
      const start=offset,end=start+lines[row].length,previous=painted[row];
      const invalid=d.parsed===text&&d.analysis.row===row+1;
      // Keep unchanged lines while waiting for the next parser result.
      // Search or a fresh parse recalculates the spans but preserves equal DOM.
      let html='';
      if(reuse&&previous?.text===lines[row]){
        html=previous.html;
        offset=end;
      }else if(offset===end)html='<br>';
      while(offset<end){
        while(mi<marks.length&&marks[mi][1]<=offset)mi++;
        while(hi<matches.length&&matches[hi]+length<=offset)hi++;
        const mark=marks[mi],inside=mark&&mark[0]<=offset,hit=hi<matches.length&&matches[hi]<=offset;
        const stop=Math.min(end,mark?(inside?mark[1]:mark[0]):end,hi<matches.length?matches[hi]+(hit?length:0):end);
        let style='',cls=inside?'tok-'+mark[2]:'';
        if(inside&&mark[2]==='string'){
          const value=text.slice(mark[0]+1,mark[1]-1);
          if(/^#[\da-f]{6}([\da-f]{2})?$/i.test(value)||value==='transparent'){
            style=' style="--swatch:'+value+'"';cls+=' cfgSwatch';
          }else if(/^[$][{][^}]+[}]$/.test(value))cls+=' cfgRef';
        }
        if(hit)cls+=' cfgHit'+(hi===index?' active':'');
        const content=esc(text.slice(offset,stop));
        html+=cls?'<span class="'+cls+'"'+style+'>'+content+'</span>':content;
        offset=stop;
      }
      next.push({text:lines[row],start,invalid,html});
      offset++;
    }
    const markup=(line,row)=>'<div data-line="'+(row+1)+'" data-start="'+line.start+'"'+
      (line.invalid?' class="badLine"':'')+'>'+line.html+'</div>';
    const shared=Math.min(painted.length,next.length);
    for(let row=0;row<shared;row++){
      const last=painted[row],line=next[row];
      if(last.html===line.html&&last.start===line.start&&last.invalid===line.invalid)continue;
      const el=mirror.children[row];
      if(last.html!==line.html)el.innerHTML=line.html;
      if(last.start!==line.start)el.dataset.start=line.start;
      if(last.invalid!==line.invalid)el.classList.toggle('badLine',line.invalid);
    }
    while(mirror.childElementCount>next.length)mirror.lastElementChild.remove();
    if(shared<next.length)mirror.insertAdjacentHTML('beforeend',next.slice(shared).map((line,i)=>markup(line,shared+i)).join(''));
    painted=next;
    paintedAnalysis=length?null:d.analysis;
    resize();
  }
  query.oninput=()=>find();
  $('#cfgPrev').onclick=()=>step(-1);
  $('#cfgNext').onclick=()=>step(1);
  $('#cfgClear').onclick=()=>{query.value='';find();query.focus();};
  $('#cfgCase').onclick=e=>{
    foldCase=!foldCase;
    e.currentTarget.setAttribute('aria-pressed',String(!foldCase));find();
  };

  function clearSearch(e){
    if(query.value&&!$('#cfgSource').hidden){
      e.preventDefault();
      const start=matches[index],len=query.value.length;
      query.value='';find(false);
      if(e.target!==input){
        input.focus({preventScroll:true});
        if(start!==undefined)input.setSelectionRange(start,start+len);
      }
      return true;
    }
    return false;
  }
  function key(e,d){
    if(shortcutAction(e)==='search'||(e.ctrlKey&&!e.altKey&&e.key.toLowerCase()==='f')){
      e.preventDefault();
      const selected=e.target===input?input.value.slice(input.selectionStart,input.selectionEnd):'';
      if(!e.repeat)switchTab('source').then(ok=>{
        if(!ok||getDraft()!==d)return;
        if(selected&&!selected.includes('\n')){query.value=selected;find();}
        query.focus();query.select();
      });
      return true;
    }
    if(d.tab==='source'&&(e.key==='F3'||(e.target===query&&e.key==='Enter'))){
      e.preventDefault();if(!query.value)query.focus();else step(e.shiftKey?-1:1);return true;
    }
    return false;
  }
  return {position,clear,restore,updateAnalysis,refreshMatches,goTo,goToError,clearSearch,key,resize};
}
