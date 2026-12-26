import { $, esc, icon, toast } from './dom.js';
import { savePreference } from './tasks.js';
import { data, q } from './library-state.js';

// 三个搜索框共用浮层，筛选仍由各自的 input 处理。只提交完成的输入。
export const showSearchHistory=(()=>{
  const menu=$('#recentSearches'),list=$('#searchOptions'),clear=$('#clearSearches');
  const fields=new Map([[q,'themes'],[$('#photoQuery'),'photos'],[$('#roomQuery'),'room']]);
  const pending=new Map();
  let current=null,index=-1,historyRequest=0;
  function close(){
    if(!current)return;
    current.setAttribute('aria-expanded','false');
    current.removeAttribute('aria-activedescendant');
    current=null;index=-1;menu.hidden=true;list.replaceChildren();
  }
  function show(field,explicit=false){
    close();
    const items=data.settings?.searchHistory?.[fields.get(field)]||[];
    if(!data.settings?.searchLimit||(!items.length&&!explicit)||document.activeElement!==field)return;
    clear.hidden=!items.length;
    $('#searchEmpty').hidden=!!items.length;
    const rect=(field.closest('label')||field).getBoundingClientRect();
    const width=Math.min(innerWidth-16,Math.max(rect.width,210));
    Object.assign(menu.style,{width:width+'px',left:Math.min(rect.left,innerWidth-width-8)+'px',top:rect.bottom+4+'px'});
    list.innerHTML=items.map((term,i)=>`<div id="recentTerm${i}" role="option" aria-selected="false">
      ${icon('time')}<span class="truncate" title="${esc(term)}">${esc(term)}</span>
      <button type="button" tabindex="-1" class="removeTerm" title="删除这条记录（Shift+Delete）" aria-label="删除搜索记录：${esc(term)}">${icon('close')}</button></div>`).join('');
    current=field;menu.hidden=false;list.scrollTop=0;
    field.setAttribute('aria-expanded','true');
  }
  async function save(field,term){
    if(!data.settings?.searchLimit||term.length>512)return;
    const request=++historyRequest;
    try{
      const history=await savePreference('searchHistory',{scope:fields.get(field),term});
      if(request!==historyRequest||!data.settings?.searchLimit)return;
      data.settings.searchHistory=history;
      if(current!==field||document.activeElement!==field||index>=0)return;
      // 重选已有词条后，保存回执可能在删除按钮按下和松开之间到达。
      // 列表没变时保留原节点，否则浏览器会丢掉这次点击。
      const items=history[fields.get(field)]||[];
      if(items.length!==list.children.length||
         items.some((term,i)=>list.children[i].querySelector('span').textContent!==term))show(field);
    }catch(err){toast(err.message,true);}
  }
  function cancel(field){
    clearTimeout(pending.get(field));
    pending.delete(field);
  }
  function commit(field){
    if(!pending.has(field))return;
    cancel(field);
    const term=field.value.trim();
    if(term)save(field,term);
  }
  function schedule(field){
    cancel(field);
    if(data.settings?.searchLimit&&field.value.trim())
      pending.set(field,setTimeout(()=>commit(field),1200));
  }
  function choose(option){
    const field=current;
    field.value=option.querySelector('span').textContent;
    field.dispatchEvent(new Event('input',{bubbles:true}));
    field.select();
    commit(field);
  }
  function highlight(i){
    list.children[index]?.setAttribute('aria-selected','false');
    index=i;
    const option=list.children[i];
    option.setAttribute('aria-selected','true');
    current.setAttribute('aria-activedescendant',option.id);
    option.scrollIntoView({block:'nearest'});
  }
  async function removeTerm(option,keyboard=false){
    const field=current,term=option.querySelector('span').textContent;
    if(document.activeElement===clear)field.focus({preventScroll:true});
    if(field.value.trim().toLowerCase()===term.toLowerCase())cancel(field);
    const request=++historyRequest;
    try{
      const history=await savePreference('removeSearchTerm',{scope:fields.get(field),term});
      if(request!==historyRequest||!data.settings?.searchLimit)return;
      data.settings.searchHistory=history;
      if(current!==field||document.activeElement!==field)return;
      const top=list.scrollTop,previous=index;
      show(field,true);
      list.scrollTop=top;
      if(keyboard&&previous>=0&&list.children.length)highlight(Math.min(previous,list.children.length-1));
    }catch(err){toast(err.message,true);}
  }
  // 按下鼠标时保留输入焦点，让点击和滚动先完成。
  menu.onmousedown=e=>e.preventDefault();
  list.onclick=e=>{
    const option=e.target.closest('[role=option]');
    if(!option)return;
    if(e.target.closest('.removeTerm'))removeTerm(option);
    else choose(option);
  };
  clear.onclick=()=>{
    const field=current;
    cancel(field);save(field,'');
    field.focus();close();
  };
  clear.onblur=e=>{if(current&&e.relatedTarget!==current){commit(current);close();}};
  clear.onkeydown=e=>{
    if(e.key!=='Escape'&&!(e.key==='Tab'&&e.shiftKey))return;
    e.preventDefault();e.stopPropagation();
    current.focus();if(e.key==='Escape')close();
  };
  window.addEventListener('resize',close);
  for(const field of fields.keys()){
    const button=document.createElement('button');
    button.type='button';button.className='searchHistoryButton';button.hidden=true;
    button.title='搜索历史';button.setAttribute('aria-label',button.title);
    button.setAttribute('aria-controls',menu.id);
    button.innerHTML=icon('history');
    button.onmousedown=e=>e.preventDefault();
    button.onclick=e=>{
      e.preventDefault();
      if(field.disabled)return;
      if(current===field){close();return;}
      commit(field);field.focus();show(field,true);
    };
    const label=field.closest('label');
    if(label)label.append(button);else field.after(button);
    field.setAttribute('role','combobox');
    field.setAttribute('aria-controls',list.id);
    field.setAttribute('aria-expanded','false');
    field.onclick=()=>show(field,true);
    field.addEventListener('compositionstart',()=>{cancel(field);close();});
    field.addEventListener('compositionend',e=>{if(e.data)schedule(field);});
    field.addEventListener('input',e=>{
      if(e.isComposing)cancel(field);else schedule(field);
      close();
    });
    field.addEventListener('blur',e=>{
      if(e.relatedTarget===clear)return;
      commit(field);close();
    });
    field.addEventListener('keydown',e=>{
      if(e.isComposing||e.keyCode===229||e.altKey||e.ctrlKey||e.metaKey)return;
      if(e.key==='Tab'&&current&&!clear.hidden&&!e.shiftKey)clear.focus();
      else if(e.key==='Delete'&&e.shiftKey&&index>=0){
        if(!e.repeat)removeTerm(list.children[index],true);
      }else if(e.key==='Enter'){
        if(index>=0)choose(list.children[index]);
        else{commit(field);close();}
      }else if(e.key==='Escape'&&current)close();
      else if(e.key==='ArrowDown'||e.key==='ArrowUp'){
        if(!current)show(field);
        if(!current||!list.children.length)return;
        highlight(e.key==='ArrowDown'?(index+1)%list.children.length:index<=0?list.children.length-1:index-1);
      }else return;
      e.preventDefault();e.stopPropagation();
    });
  }
  return show;
})();
