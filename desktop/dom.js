const $ = q => document.querySelector(q), $$ = q => [...document.querySelectorAll(q)];
export const esc = s => String(s ?? '').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));

const symbols = {
  sparkles:'M9.5 4.5Q10.5 12 17 13Q10.5 14 9.5 21.5Q8.5 14 2 13Q8.5 12 9.5 4.5ZM18 2v6M15 5h6M19.5 16.5v4M17.5 18.5h4',
  cc:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M10.5 9.8a2.85 2.85 0 1 0 0 4.4M18 9.8a2.85 2.85 0 1 0 0 4.4',
  document:'M5 3h9l5 5v13H5zM14 3v6h5M9 13h6M9 17h4',
  emptyCircle:'M20 12a8 8 0 1 1-16 0 8 8 0 1 1 16 0',
  external:'M7 17 18 6M7 6h11v11',
  code:'M7 7l-5 5 5 5M17 7l5 5-5 5M14 4l-4 16',
  book:'M12 6Q7 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14',
  history:'M3 4v5h5M3.5 9a9 9 0 1 1 .7 8M12 7v5l3.5 2',
  rowView:'M3 6h18v12H3zM9 6v12M15 6v12',
  colView:'M6 3h12v18H6zM6 9h12M6 15h12',
  sun:'M16 12a4 4 0 1 1-8 0 4 4 0 0 1 8 0M12 2v2M12 20v2M2 12h2M20 12h2M5 5l1.5 1.5M17.5 17.5 19 19M5 19l1.5-1.5M17.5 6.5 19 5',
  moon:'M20.5 14A9 9 0 0 1 10 3.5 9 9 0 1 0 20.5 14Z',
  collapse:'M9 3v6H3M15 3v6h6M3 15h6v6M21 15h-6v6',
  phrase:'M4 4h16v13H9l-5 4zM8 9h8M8 13h4',
  up:'M6 15l6-6 6 6',down:'M6 9l6 6 6-6',
  checks:'M3 6l2 2 4-5 M12 6h9 M3 15l2 2 4-5 M12 15h9',
  left:'M15 5l-7 7 7 7',right:'M9 5l7 7-7 7',
  market:'M3 10h18L19 4H5z M4 10v10h16V10M9 20v-6h6v6M8 4l-1 6m9-6 1 6',
  settings:'M10 2h4l.7 2.7 2.1 1.2 2.7-.7 2 3.5-2 2v2.6l2 2-2 3.5-2.7-.7-2.1 1.2L14 22h-4l-.7-2.7-2.1-1.2-2.7.7-2-3.5 2-2v-2.6l-2-2 2-3.5 2.7.7 2.1-1.2z M15.4 12a3.4 3.4 0 1 1-6.8 0 3.4 3.4 0 1 1 6.8 0',
  expand:'M3 9V3h6M15 3h6v6M21 15v6h-6M9 21H3v-6',
  compact:'M3 3h4v4H3zM10 3h4v4h-4zM17 3h4v4h-4zM3 10h4v4H3zM10 10h4v4h-4zM17 10h4v4h-4zM3 17h4v4H3zM10 17h4v4h-4zM17 17h4v4h-4z',
  panel:'M3 4h18v16H3zM14 5v14',
  keyboard:'M2 5h20v14H2zM5 9h1m3 0h1m3 0h1m3 0h1M5 12h1m3 0h1m3 0h1m3 0h1M8 15h8',
  shuffle:'M3 6h3c5 0 7 12 12 12h3m-3-3 3 3-3 3M3 18h3q2 0 4-3M14 9q2-3 4-3h3m-3-3 3 3-3 3',
  grid:'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
  list:'M3 5h2M9 5h12M3 12h2M9 12h12M3 19h2M9 19h12',
  search:'M18 10.5a7.5 7.5 0 1 1-15 0 7.5 7.5 0 1 1 15 0M16 16l5 5',
  tick:'M4 12l5 5L20 6',
  check:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M8 12l3 3 5-6',
  undo:'M9 4l-6 6 6 6M3 10h11q7 0 7 6v3',
  time:'M21 12a9 9 0 1 1-18 0 9 9 0 1 1 18 0M12 7v5l4 2',
  star:'M12 2.5l3 6.2 6.8 1-4.9 4.8 1.2 6.7-6.1-3.1-6.1 3.1 1.2-6.7-4.9-4.8 6.8-1z',
  work:'M3 21l1-5L17 3q1.5-1.5 3 0l1 1q1.5 1.5 0 3L8 20zM14 6l4 4M4 16l4 4M13 21h8',
  lock:'M5 10h14v11H5zM8 10V7a4 4 0 0 1 8 0v3M12 14v3',
  refresh:'M20 10A8.4 8.4 0 0 0 5 7L3 10m0-6v6h6M4 14a8.4 8.4 0 0 0 15 3l2-3m0 6v-6h-6',
  upload:'M12 15V3m-5 5 5-5 5 5M4 14v5q0 2 2 2h12q2 0 2-2v-5',
  folder:'M3 7q0-2 2-2h5l2 2h7q2 0 2 2v9q0 2-2 2H5q-2 0-2-2z',
  group:'M3 7q0-2 2-2h5l2 2h7q2 0 2 2v9q0 2-2 2H5q-2 0-2-2zM9 13h6m-3-3v6',
  add:'M12 4v16M4 12h16', close:'M5 5l14 14M19 5 5 19',
  trash:'M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4-7v7',
  edit:'M4 20l1-5L17 3l4 4L9 19zM14 6l4 4',
  navSort:'M3 5h11M3 11h8M3 17h5M18 4v16m-4-4 4 4 4-4',
  sortUp:'M3 5h5M3 11h8M3 17h11M18 20V4m-4 4 4-4 4 4',
  sortRecent:'M13 4a8 8 0 1 0 0 16M10 7v5l3 2M19 5v14m-3-3 3 3 3-3',
  sortOldest:'M13 4a8 8 0 1 0 0 16M10 7v5l3 2M19 19V5m-3 3 3-3 3 3',
  sortManual:'M7 4h1v1H7zM15 4h1v1h-1zM7 11h1v1H7zM15 11h1v1h-1zM7 18h1v1H7zM15 18h1v1h-1z',
  sortTick:'M5 12l4.5 4.5L19 7',
  photos:'M3 3h18v18H3zM3 16l5-5 4 4 3-3 6 6M16 7a1.5 1.5 0 1 0 0 3a1.5 1.5 0 1 0 0-3'
};
export const icon = name => `<svg aria-hidden="true" viewBox="0 0 24 24" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" fill="none"><path d="${symbols[name]}"/></svg>`;

const modal=$('#modal'), gallery=$('#gallery'), nav=$('#nav');

// 原生选择框的匿名文字无法单独省略。用浏览器同步的 selectedcontent 分开文字与箭头。
if('HTMLSelectedContentElement' in window){
  function prepareSelect(select){
    if(select.multiple||select.size>1||select.firstElementChild?.tagName==='BUTTON')return;
    const button=document.createElement('button');
    button.type='button';
    button.append(document.createElement('selectedcontent'));
    select.prepend(button);
  }
  for(const select of document.querySelectorAll('select'))prepareSelect(select);
  // 设置页和编辑器按需创建控件，部分菜单在刷新时替换全部选项。
  new MutationObserver(changes=>{
    for(const {target,addedNodes} of changes){
      if(!addedNodes.length||target===gallery)continue;
      if(target instanceof HTMLSelectElement){prepareSelect(target);continue;}
      for(const node of addedNodes){
        if(!(node instanceof Element))continue;
        if(node instanceof HTMLSelectElement)prepareSelect(node);
        else if(node.childElementCount)node.querySelectorAll('select').forEach(prepareSelect);
      }
    }
  }).observe(document.body,{childList:true,subtree:true});
}

let timer;
export function toast(text,error=false){
  clearTimeout(timer);
  const el=$('#toast');
  (modal.open ? modal : $('#photoFocus').open ? $('#photoFocus') : $('#stageView').open ? $('#stageView') : document.body).appendChild(el);
  el.textContent=text; el.classList.toggle('error',error); el.hidden=false;
  timer=setTimeout(()=>el.hidden=true,error?4900:2200);
}

export function paint(el,url){
  el.classList.remove('waiting');
  el.classList.toggle('missing',!url);
  const img=el.querySelector('img');
  if(url)img.src=url;
  else img.removeAttribute('src');
}

export function show(title,html,narrow=true){
  modal.className=narrow?'narrow':'';
  $('#content').innerHTML=`<div class="row"><h2>${esc(title)}</h2><button class="icon" id="close" title="关闭">${icon('close')}</button></div>`+html;
  $('#close').onclick=()=>modal.close();
  if(!modal.open)modal.showModal();
}

// scroll 不冒泡。捕获实际滚动的容器，让嵌套列表、弹窗和试打稿纸独立计时。
const scrollTimers=new WeakMap();
document.addEventListener('scroll',event=>{
  const area=event.target;
  if(!(area instanceof Element))return;
  area.classList.add('scrolling');
  clearTimeout(scrollTimers.get(area));
  scrollTimers.set(area,setTimeout(()=>{
    area.classList.remove('scrolling');
    scrollTimers.delete(area);
  },800));
},{capture:true,passive:true});

const aside=$('aside'),room=$('#room'),albumView=$('#album');

export const settingsPane=$('#settingsPane');
export const phrasePage=$('#phrasePage');
export const big=$('#stageView');
export function darkUi(){
  return getComputedStyle(document.documentElement).getPropertyValue('--scheme').trim()==='dark';
}

// 同一缕风，工作台用笔尖起笔。侧栏与设置里的模式选择共用图形。
export function workspaceMark(studio){
  const wind='<path d="M1 16C9 4 23 21 27 11C28.4 6.8 23.1 5.7 22.6 9.8C20.2 5.2 27.1 2.2 29.5 6.8C32.7 13.1 26 19.1 17.8 16.6C10.1 14.1 7.6 12.4 1 16Z"/>'+
    '<path d="M1 22.4C7.8 10.6 20 25.4 27.7 18C22 30.9 9 16.3 1 22.4Z"/>'+
    '<path class="windTail" d="M2.5 28C8.2 18.1 16 30 22 25.4C17.8 34 8.9 23.4 2.5 28Z"/>';
  const nib='<path fill-rule="evenodd" d="M4 21.8L8.1 9.1 16 7.1 24.9 16 22.9 23.9 10.4 27 6.1 24.1 13.6 16.6A2.7 2.7 0 1 0 12 15L4 22.9Z"/>'+
    '<path class="windTail" d="M17.5 5.8L21 2.3Q22.3 1 23.6 2.3L29.7 8.4Q31 9.7 29.7 11L26.2 14.5Z"/>'+
    '<path d="M1 30C8.5 23.5 21 34.6 31 24.2C24.7 36.6 9.9 27.2 1 30Z"/>';
  return '<svg class="workspaceMark" aria-hidden="true" viewBox="0 0 32 32" fill="currentColor">'+(studio?nib:wind)+'</svg>';
}

export { $, $$, albumView, aside, gallery, modal, nav, room };
