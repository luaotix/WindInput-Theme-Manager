import { $, esc, icon, toast } from './dom.js';
import { send } from './host.js';
import { runRead } from './tasks.js';
import { byId, creator, pane, paneOpen, selected, view } from './library-state.js';
import { titleOf } from './theme-info.js';
import { createThemeConfig } from './config.js';
import { markdownit } from './markdown.js';
import { navigationHistory } from './navigation-history.js';
import { shortcutAction } from './shortcut-keys.js';

// Markdown is content, never a navigation target. Only the local host resolves
// workspace references. No original href or src goes into the live document.
let reading,themeConfig;
export function initReader({refresh,scan,showMetadata,hasAlbumPhoto,showAlbum}){
  const page=$('#readingPane'),paper=$('#readPaper'),scroll=$('#readScroll');
  const back=$('#readBack'),width=$('#readWidth'),sections=$('#readSections'),contents=$('#readContents');
  const main=$('main'),library=$('#scroll'),body=$('#paneBody');
  let state=null,sequence=0,parser,headings=[],lastHeading=-1,scrollFrame=0;
  themeConfig=createThemeConfig({open,snapshot,display,copy},{scan,showMetadata});
  function decode(value){try{return decodeURIComponent(value);}catch{return value;}}
  function slug(value){
    return value.trim().toLowerCase().replace(/[^\p{L}\p{N}\p{M}\s_-]/gu,'').replace(/\s/g,'-');
  }
  function markdown(){
    if(parser)return parser;
    const md=markdownit({html:false,linkify:false,typographer:false});
    function mark(env,href){
      env.links.push(href||'');
      return ' data-ref="'+(env.links.length-1)+'"';
    }
    md.renderer.rules.link_open=(tokens,i,opts,env)=>'<a'+mark(env,tokens[i].attrGet('href'))+'>';
    md.renderer.rules.link_close=()=>'</a>';
    md.renderer.rules.image=(tokens,i,opts,env)=>{
      const token=tokens[i];
      return '<span class="readImage"'+mark(env,token.attrGet('src'))+'>'+esc(token.content||'图片')+'</span>';
    };
    parser=md;
    return md;
  }
  function position(){
    const top=scroll.getBoundingClientRect().top;
    const blocks=Array.from(paper.children);
    const index=blocks.findIndex(b=>b.getBoundingClientRect().bottom>top);
    const r=blocks[index]?.getBoundingClientRect();
    return {index,offset:r&&r.height?(top-r.top)/r.height:0,y:scroll.scrollTop};
  }
  function restore(pos){
    const block=paper.children[pos?.index];
    if(!block||!pos.y){scroll.scrollTop=pos?.y||0;return;}
    const r=block.getBoundingClientRect();
    scroll.scrollTop+=r.top-scroll.getBoundingClientRect().top+r.height*pos.offset;
  }
  function snapshot(){
    if(!state)return null;
    if(state.config)return {...state,...themeConfig.position()};
    return {...state,position:page.offsetHeight?position():state.position};
  }
  function wide(enabled){
    main.classList.toggle('wideReading',enabled);
    width.title=enabled?'恢复侧栏阅读':'展宽阅读';
    width.setAttribute('aria-label',width.title);width.setAttribute('aria-pressed',String(enabled));
    width.innerHTML=icon(enabled?'collapse':'expand');
    if(!enabled)library.scrollTop=state.listTop;
  }
  function toggle(){
    const pos=position();
    if(!state.wide)state.listTop=library.scrollTop;
    state.wide=!state.wide;
    wide(state.wide);
    if(state.config)themeConfig.resize();
    else{restore(pos);track();}
  }
  function leave(){
    if(!state)return;
    sequence++;
    if(state.wide)wide(false);
    if(state.config)themeConfig.unmount();
    page.hidden=true;pane.classList.remove('reading');
    body.scrollTop=state.detailTop;
    paper.replaceChildren();contents.replaceChildren();sections.replaceChildren();
    state=null;headings=[];
  }
  function previous(){
    if(!state||state.config&&themeConfig.saving)return;
    const parent=state.parent;
    if(parent){display({...parent,wide:state.wide});return;}
    const entry=state.config?($('#openConfig').hidden?$('#projectConfig'):$('#openConfig')):
      state.name==='CHANGELOG.md'?$('#fullLog'):$('#readIntro');
    if(state.config&&themeConfig.hasDraft(byId.get(state.key)))toast('TOML 修改已保留在本窗口，尚未写入工程。');
    leave();entry?.focus({preventScroll:true});
  }
  width.onclick=toggle;back.onclick=previous;
  function available(doc){
    const t=byId.get(doc.key);
    return doc.config?themeConfig.available(t):creator&&!!t?.project;
  }
  function sync(){
    if(state&&(!available(state)||!paneOpen||view==='names'||
       selected!==state.key||!$('#groupPhrasePane').hidden))leave();
  }
  function track(){
    if(scrollFrame)return;
    scrollFrame=requestAnimationFrame(()=>{
      scrollFrame=0;
      if(!state||!headings.length||!page.offsetHeight)return;
      const top=scroll.getBoundingClientRect().top+30;
      let i=0;
      while(i+1<headings.length&&headings[i+1].getBoundingClientRect().top<=top)i++;
      if(i===lastHeading)return;
      lastHeading=i;sections.selectedIndex=i;
      contents.querySelector('[aria-current]')?.removeAttribute('aria-current');
      const button=contents.children[i];
      button?.setAttribute('aria-current','location');
      if(button&&contents.offsetWidth){
        const r=button.getBoundingClientRect(),box=contents.getBoundingClientRect();
        if(r.top<box.top||r.bottom>box.bottom)contents.scrollTop+=r.top-box.top-box.height/3;
      }
    });
  }
  scroll.addEventListener('scroll',track,{passive:true});
  function jump(i){
    const target=headings[i];
    if(!target)return;
    scroll.scrollTop=i===0?0:scroll.scrollTop+target.getBoundingClientRect().top-scroll.getBoundingClientRect().top-14;
    scroll.focus({preventScroll:true});
    track();
  }
  function fragment(text){
    if(!text){jump(0);return;}
    const anchor=decode(text).toLowerCase();
    const i=headings.findIndex(h=>h.dataset.anchor===anchor||h.textContent.trim().toLowerCase()===anchor);
    if(i<0)toast('文档中没有找到这个章节。',true);
    else jump(i);
  }
  function outline(){
    headings=Array.from(paper.querySelectorAll('h1,h2,h3,h4,h5,h6'));
    const seen=new Set();
    lastHeading=-1;sections.replaceChildren();contents.replaceChildren();
    headings.forEach((h,i)=>{
      const base=slug(h.textContent);let id=base,dup=0;
      while(seen.has(id))id=base+'-'+(++dup);
      seen.add(id);h.dataset.anchor=id;
      const label=h.textContent.trim();
      const first=i===0&&h===paper.firstElementChild&&h.tagName==='H1';
      sections.add(new Option(first?(state.name==='CHANGELOG.md'?'版本目录':'章节目录'):label,i));
      const button=document.createElement('button');
      button.textContent=first?'回到开头':label;
      button.title=label;button.dataset.level=h.tagName;button.onclick=()=>jump(i);
      contents.append(button);
    });
    sections.hidden=contents.hidden=headings.length<2;
    sections.setAttribute('aria-label',state.name==='CHANGELOG.md'?'版本目录':'章节目录');
    sections.onchange=()=>jump(sections.selectedIndex);
  }
  async function copy(text,button){
    try{
      if(navigator.clipboard?.writeText)await navigator.clipboard.writeText(text);
      else{
        const field=document.createElement('textarea');
        field.value=text;field.style.position='fixed';field.style.left='-10000px';
        page.append(field);
        try{field.select();if(!document.execCommand('copy'))throw Error();}
        finally{field.remove();button.focus({preventScroll:true});}
      }
      toast('已复制');
    }catch{toast('无法访问剪贴板，请选中文字复制。',true);}
  }
  function enhance(){
    for(const table of paper.querySelectorAll('table')){
      const box=document.createElement('div');
      box.className='readTable';box.tabIndex=0;
      table.replaceWith(box);box.append(table);
    }
    for(const pre of paper.querySelectorAll('pre')){
      const wrap=document.createElement('div'),line=document.createElement('div');
      const code=pre.querySelector('code'),button=document.createElement('button');
      wrap.className='readCode';line.textContent=code?.className.replace(/^language-/,'')||'代码';
      button.textContent='复制';button.onclick=()=>copy(pre.textContent,button);
      pre.replaceWith(wrap);line.append(button);wrap.append(line,pre);
    }
  }
  function bindLink(node,href,ref,wait){
    const image=node.classList.contains('readImage');
    const hash=href.indexOf('#'),suffix=hash<0?'':href.slice(hash+1);
    let click;
    if(image&&ref?.kind==='image'){
      const img=document.createElement('img');img.alt=node.textContent;
      img.src=ref.url;node.replaceChildren(img);
      wait.push(img.decode().catch(()=>{node.textContent=img.alt+'（图片不可用）';}));
    }
    if(href.startsWith('#')){
      click=()=>fragment(suffix);
    }else if(ref?.kind==='document'){
      node.title='阅读 '+ref.name;
      click=()=>ref.name===state.name?fragment(suffix):open(ref.name,suffix);
    }else if(ref?.kind==='image'){
      node.title='查看图片 · '+ref.path;
      click=()=>{
        if(hasAlbumPhoto(state.key,ref.id)){
          state.position=position();showAlbum(ref.id);
        }else open(ref.path,'',{...ref,source:href.split(/[?#]/,1)[0]});
      };
    }else if(ref?.kind==='file'||ref?.kind==='folder'){
      node.title=ref.file?'打开所在目录 · '+ref.file:'打开目录 · '+ref.path;
      node.classList.add('localPath');
      click=()=>runRead(()=>send('recordFolder',{key:state.key,path:ref.path}));
    }else if(!image&&/^https?:\/\//i.test(href)){
      node.title='复制网址 · '+href;
      click=()=>copy(href,node);
    }
    if(!click){
      node.title='引用不可用或不在启用的工作区内';
      node.classList.add('unavailable');
      return;
    }
    node.tabIndex=0;node.setAttribute('role','link');
    node.onclick=e=>{e.stopPropagation();if(!getSelection().isCollapsed)return;click();};
    node.onkeydown=e=>{
      if(e.key==='Enter'||e.key===' '){e.preventDefault();e.stopPropagation();click();}
    };
  }
  async function display(next){
    const ticket=++sequence;
    if(state?.config)themeConfig.unmount();
    paper.classList.remove('originalSize');
    state=next;
    pane.classList.add('reading');page.hidden=false;
    wide(state.wide);
    back.lastElementChild.textContent=state.parent?'返回上页':'作品详情';
    const {name,key,photo}=next;
    $('#readArea').hidden=!!state.config;
    $('#configPane').hidden=!state.config;
    if(state.config){
      sections.hidden=contents.hidden=true;
      headings=[];paper.replaceChildren();
      page.setAttribute('aria-label','主题配置');
      page.setAttribute('aria-busy','true');
      try{await themeConfig.mount(next);}
      finally{if(sequence===ticket)page.setAttribute('aria-busy','false');}
      return;
    }
    const kind=name==='README.md'?'作品说明':name==='CHANGELOG.md'?'版本记录':name.split('/').at(-1);
    const title=titleOf(byId.get(key));
    page.setAttribute('aria-label',title+' · '+kind);
    $('#readKind').textContent=title+' · '+kind;
    $('#readKind').title=$('#readKind').textContent;
    paper.textContent='正在读取……';headings=[];scroll.scrollTop=0;
    sections.hidden=contents.hidden=true;
    page.setAttribute('aria-busy','true');
    try{
      if(photo){
        const [current]=await send('recordLinks',{key,name:next.parent.name,links:[photo.source]});
        if(sequence!==ticket)return;
        if(current?.kind!=='image')throw Error('图片已移动。');
        const img=document.createElement('img');
        img.className='readOriginal';img.src=current.url;img.alt=kind;
        img.onclick=()=>paper.classList.toggle('originalSize');
        paper.replaceChildren(img);await img.decode();
      }else{
        const text=await send('record',{key,name});
        if(sequence!==ticket)return;
        const env={links:[]};
        const html=markdown().render(text,env);
        const relative=href=>href.split(/[?#]/,1)[0];
        const links=[...new Set(env.links.map(relative).filter(x=>x&&!x.startsWith('/')&&!x.includes(':')))];
        const refs=links.length?await send('recordLinks',{key,name,links}).catch(()=>[]):[];
        if(sequence!==ticket)return;
        const lookup=new Map(links.map((x,i)=>[x,refs[i]]));
        paper.innerHTML=html||'<p>文档暂无内容。</p>';
        if(!paper.querySelector('h1')){
          const title=document.createElement('h1');title.textContent=kind;paper.prepend(title);
        }
        enhance();
        const wait=[];
        for(const el of paper.querySelectorAll('[data-ref]')){
          const href=env.links[+el.dataset.ref];
          bindLink(el,href,lookup.get(relative(href)),wait);
        }
        outline();
        await Promise.all(wait);
      }
      if(sequence!==ticket)return;
      if(next.position)restore(next.position);
      else if(next.anchor)fragment(next.anchor);
      track();
    }catch(err){
      if(sequence!==ticket)return;
      paper.textContent=photo?'这张图片已不可用，请刷新工程。':err.message;
      const retry=document.createElement('button');retry.textContent='重新读取';
      retry.onclick=()=>display(next);paper.append(retry);
    }finally{
      if(sequence===ticket)page.setAttribute('aria-busy','false');
    }
  }
  function open(name,anchor='',photo=null){
    if(name==='theme.toml'){
      if(!themeConfig.available(byId.get(selected)))return;
      navigationHistory.remember();
      return display({key:selected,name,config:true,...(anchor?{tab:anchor}:{}),wide:false,
        detailTop:body.scrollTop,listTop:library.scrollTop});
    }
    if(!creator||!byId.get(selected)?.project)return;
    navigationHistory.remember();
    const parent=snapshot();
    const task=display({key:selected,name,anchor,photo,parent,wide:!!state?.wide,
      detailTop:state?.detailTop??body.scrollTop,listTop:state?.wide?state.listTop:library.scrollTop});
    back.focus({preventScroll:true});return task;
  }
  function key(e){
    if(!state)return false;
    if(state.config){
      if(themeConfig.key(e))return true;
      if(e.key!=='Escape')return false;
    }
    if(e.key==='Escape'){
      e.preventDefault();
      if(!e.repeat){if(state.wide)toggle();else previous();}
      return true;
    }
    if(e.key==='F5'){e.preventDefault();if(!e.repeat)refresh(true);return true;}
    if(state.wide&&shortcutAction(e)==='search')toggle();
    if(e.target!==sections&&page.contains(e.target)&&!e.altKey&&!e.ctrlKey&&!e.metaKey){
      const step=Math.max(1,scroll.clientHeight-44);
      const action={PageUp:-step,PageDown:step,Home:-scroll.scrollHeight,End:scroll.scrollHeight};
      if(Object.hasOwn(action,e.key)){
        e.preventDefault();
        scroll.scrollTop+=action[e.key];return true;
      }
    }
    return !e.altKey&&(e.key==='ArrowLeft'||e.key==='ArrowRight');
  }
  reading={open,sync,leave,key,snapshot,display,available,copy,get active(){return !!state;}};
}

export { reading, themeConfig };
