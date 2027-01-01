import { $, $$, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { run, savePreference } from './tasks.js';
import { byId, creator, data, selected } from './library-state.js';
import { licenseFields, titleOf, when } from './theme-info.js';
import { createConfigFonts, patchConfigFields, quoteConfigValue } from './config-fields.js';
import { createConfigSource } from './config-source.js';
import { createLatestAsync } from './latest-async.js';
import { draftKey, metaDrafts, termsPayload, transferMetadataDraft } from './project-drafts.js';

/* One draft per project. Only an explicit save sends it to the writer. The
   textarea owns selection, undo and IME. Its mirror contains no editable HTML. */
export function createThemeConfig(reading,{scan,showMetadata}){
  const page=$('#configPane'),input=$('#cfgInput'),form=$('#cfgForm'),notice=$('#cfgNotice'),
    confirm=$('#cfgConfirm'),save=$('#cfgSave'),reset=$('#cfgReset'),status=$('#cfgState');
  const drafts=new Map();
  let current=null,epoch=0;
  const validation=createLatestAsync(page,240);
  const sourceView=createConfigSource(input,{copy:reading.copy,getDraft:()=>current,track,updateTabs,switchTab});
  const fonts=createConfigFonts(form,{
    onChange(d){overlayStack.hide(confirm);track(d);},
    async openLine(row){if(await switchTab('source'))sourceView.goTo(row);}
  });
  const canEdit=t=>!!(creator&&t?.project?.editable&&!t.project.shelved&&!t.project.packageOnly);
  const available=t=>!!t&&(canEdit(t)||t.installed!==false);
  const idOf=t=>draftKey(t.id);
  const hasDraft=t=>canEdit(t)&&drafts.has(idOf(t));
  $('#openConfig').onclick=$('#projectConfig').onclick=()=>reading.open('theme.toml');

  function details(t){
    const editable=canEdit(t),dirty=hasDraft(t);
    const source=editable?'工程':t.builtin?'内置':'已安装';
    $('#openConfig').hidden=!available(t);
    for(const button of [$('#openConfig'),$('#projectConfig')]){
      button.classList.toggle('configDirty',dirty);
      button.title=dirty?'继续编辑未保存的工程配置':editable?'查看或编辑工程 theme.toml':'查看'+source+'配置（只读）';
      button.setAttribute('aria-label',button.title);
    }
  }

  function message(value='',error=false){
    notice.hidden=!value;
    notice.textContent=value;
    notice.classList.toggle('error',error);
    notice.removeAttribute('title');
    notice.onclick=null;
  }
  const dirty=d=>d.editable&&d.text!==d.original;
  function track(d){
    if(dirty(d))drafts.set(d.id,d);
    else if(drafts.get(d.id)===d)drafts.delete(d.id);
    if(d===current)controls();
  }
  function controls(){
    const d=current;
    if(!d)return;
    const changed=dirty(d);
    status.textContent=changed?'未保存 · 仅写入工程':(d.editable?'工程版 · ':'只读 · ')+'修改于 '+when(d.modified);
    status.title='创建于 '+when(d.created)+'　修改于 '+when(d.modified);
    status.classList.toggle('pending',changed);
    reset.hidden=save.hidden=!d.editable;
    reset.disabled=!changed||!!d.saving;
    const warning=d.editable&&d.parsed===d.text&&d.analysis.descriptionWarning;
    save.disabled=!changed||!!d.saving||!!d.problem||!!warning||!!(d.parsed===d.text&&d.analysis.error);
    if(d.problem)message(d.problem,true);
    else if(warning)message(warning,true);
    else if(d.analysis.error&&d.parsed===d.text){
      const a=d.analysis;
      message((a.row?'第 '+a.row+' 行，第 '+a.column+' 列　':'')+a.error,true);
      if(a.row&&d.tab==='source'){
        notice.title='定位到错误行';
        notice.onclick=()=>sourceView.goToError(a.row,a.column);
      }
    }else if(d.saveError&&(d.saveError.text===d.text||d.saveError.code==='projectConflict'))message(d.saveError.message,true);
    else message();
  }
  function position(){
    if(!current)return {};
    return {tab:current.tab,...sourceView.position(),formTop:form.scrollTop};
  }
  function unmount(){
    ++epoch;validation.cancel();
    if(current){
      if(dirty(current))current.position=position();
      const t=byId.get(current.key);
      if(t&&t.id===selected)details(t);
    }
    current=null;
    page.hidden=true;overlayStack.hide(confirm);
    form.replaceChildren();sourceView.clear();
  }
  async function mount(next){
    const ticket=++epoch,t=byId.get(next.key),id=idOf(t);
    const meta=canEdit(t)&&metaDrafts.get(id);
    const origin=canEdit(t)?'工程':t.builtin?'内置':'已安装';
    $('#readKind').textContent=titleOf(t)+' · '+origin+' TOML';
    $('#readKind').title=(canEdit(t)?t.project.path+'/':'')+'theme.toml';
    page.hidden=false;form.hidden=true;$('#cfgSource').hidden=true;$('#cfgTabs').hidden=true;
    save.hidden=reset.hidden=true;status.textContent='';$('#cfgMode').textContent='';
    $('#cfgCopy').disabled=$('#cfgWrap').disabled=true;
    message('正在读取……');
    try{
      const cached=canEdit(t)&&drafts.get(id);
      const source=cached||await send('readThemeConfig',{key:t.id,...(meta?{
        revision:meta.revision,description:meta.description,tags:meta.tags,...termsPayload(meta)}:{})});
      if(ticket!==epoch||!byId.has(next.key))return;
      if(source.editable!==canEdit(t))throw Error('工程状态已变化，请刷新主题库。');
      if(meta){
        transferMetadataDraft(id,meta,()=>{
          if(cached)cached.text=withMetadata(cached,meta);
        });
        showMetadata(t);
      }
      const d=current=cached||{...source,key:t.id,id,parsed:source.text};
      const pos={...d.position,...next};
      // Invalid form values and newly merged metadata need the source view first.
      const resumeFonts=d.editable&&(next.tab??data.settings.configTab)==='fonts'&&!d.problem&&!meta;
      d.tab='source';d.problem='';
      $('#cfgMode').textContent=d.editable?'':'只读';
      $('#cfgTabs').hidden=!d.editable;
      $('#cfgCopy').disabled=$('#cfgWrap').disabled=false;
      sourceView.restore(d,pos);
      if(resumeFonts)await switchTab('fonts');
      else if(d.parsed!==d.text)later(d);
      if(current===d){
        form.scrollTop=pos.formTop||0;
        if(next.focus!==false)$('#readBack').focus({preventScroll:true});
      }
    }catch(err){
      if(ticket===epoch){message(err.message,true);$('#readBack').focus({preventScroll:true});}
    }
  }
  function updateTabs(){
    for(const b of $$('#cfgTabs button')){
      const on=current?.tab===b.dataset.cfgTab;
      b.classList.toggle('selected',on);b.setAttribute('aria-pressed',String(on));
    }
    $('#cfgWrap').hidden=current?.tab!=='source';
  }
  async function inspect(d,valid=validation.begin()){
    if(d.parsed===d.text)return !d.analysis.error;
    const text=d.text;
    let result;
    try{result=await send('inspectThemeConfig',{text});}
    catch(err){if(d===current&&valid())message(err.message,true);return false;}
    if(d!==current||!valid()||text!==d.text)return false;
    d.parsed=text;d.analysis=result;
    controls();sourceView.updateAnalysis();
    return !result.error;
  }
  function later(d){
    validation.schedule(valid=>inspect(d,valid));
  }
  input.oninput=()=>{
    const d=current;
    if(!d?.editable||d.saving)return;
    d.text=input.value;d.problem='';overlayStack.hide(confirm);
    track(d);sourceView.refreshMatches();later(d);
  };

  // Keep the TOML snapshot intact until the user saves or returns to the editor.
  async function readMetadata(t){
    const d=drafts.get(idOf(t));
    if(!d)return send('projectMeta',{key:t.id});
    const text=d.text;
    const analysis=d.parsed===text?d.analysis:await send('inspectThemeConfig',{text});
    if(d.problem||analysis.error)throw Error('请先在 TOML 中修正草稿错误。');
    const group=analysis.tables.find(g=>g.name==='meta'&&!g.array);
    if(!group||analysis.metadataNeedsSource||['description','tags',...licenseFields].some(k=>group.fields[k]&&group.fields[k].kind!=='String'))
      throw Error('请先在 TOML 中检查 [meta] 段的描述、标签和协议。');
    const packageTarget=await send('packageTarget',{key:t.id});
    const terms=Object.fromEntries(licenseFields.filter(k=>group.fields[k]).map(k=>[k,group.fields[k].value]));
    return {config:d,base:text,group,packageTarget,terms,description:group.fields.description?.value??'',tags:group.fields.tags?.value??''};
  }
  function withMetadata(d,meta){
    if(d!==meta.config||d.text!==meta.base)throw Error('TOML 草稿已变化，请取消后重新编辑。');
    const changes=[];
    if(meta.description!==meta.originalDescription)
      changes.push({group:meta.group,k:'description',literal:quoteConfigValue(meta.description)});
    if(meta.tags!==meta.originalTags){
      const tags=meta.tags.split(/[,，、]/).map(v=>v.trim()).filter(Boolean);
      if(tags.length>5||tags.length!==new Set(tags).size)throw Error('最多 5 个标签，不能重复。');
      changes.push({group:meta.group,k:'tags',literal:quoteConfigValue(tags.join(','))});
    }
    if(termsPayload(meta).terms){
      for(const k of licenseFields){
        const value=meta.terms[k];
        if(value?value!==meta.originalTerms[k]:meta.group.fields[k])
          changes.push({group:meta.group,k,literal:value?quoteConfigValue(value):null});
      }
    }
    return patchConfigFields(d.text,changes);
  }
  async function saveMetadata(key,meta){
    const d=meta.config,packageStamp=meta.sync?meta.packageTarget.stamp:undefined;
    if(!d)return send('saveProjectMeta',{key,revision:meta.revision,description:meta.description,tags:meta.tags,...termsPayload(meta),packageStamp});
    const text=withMetadata(drafts.get(d.id),meta);
    const result=await send('saveThemeConfig',{key,source:d.source,revision:d.revision,text,packageStamp});
    drafts.delete(d.id);
    return result;
  }

  async function switchTab(tab){
    const d=current;
    if(!d||d.saving)return false;
    if(tab===d.tab)return true;
    if(tab!=='source'){
      if(!d.editable||d.problem||!await inspect(d)||d!==current)return false;
      d.tab=tab;form.hidden=false;$('#cfgSource').hidden=true;
      fonts.show(d);
    }else{
      d.tab='source';d.problem='';
      form.replaceChildren();form.hidden=true;$('#cfgSource').hidden=false;
      if(input.value!==d.text)input.value=d.text;
      sourceView.refreshMatches();
      if(d.parsed!==d.text)await inspect(d);
    }
    updateTabs();return current===d;
  }
  // Only explicit tab choices change the preference, not search or line navigation.
  for(const button of $$('#cfgTabs button'))button.onclick=async()=>{
    const tab=button.dataset.cfgTab;
    if(!await switchTab(tab)||data.settings.configTab===tab)return;
    data.settings.configTab=tab;
    savePreference('configTab',{value:tab}).catch(e=>toast('未能保存 TOML 页签。'+e.message,true));
  };

  function reload(resetOnly=false){
    const d=current;
    if(d?.saving)return;
    const perform=()=>{
      const state=reading.snapshot();
      if(!state?.config)return;
      if(d)drafts.delete(d.id);
      if(d&&resetOnly){
        d.text=d.original;d.problem='';d.saveError=null;
        d.position=null;
        if(d.parsed!==d.text){d.parsed=null;d.analysis={};}
        input.value=d.text;d.tab='source';
        form.hidden=true;$('#cfgSource').hidden=false;form.replaceChildren();
        track(d);sourceView.refreshMatches();inspect(d);input.focus();
      }else reading.display(state);
    };
    if(!d||!dirty(d))return perform();
    confirm.hidden=false;
    overlayStack.confirm(confirm,confirm.querySelector('#cfgKeep'),resetOnly?reset:$('#cfgReload'));
    confirm.querySelector('span').textContent=resetOnly?'放弃本次修改？':'放弃修改并重新读取？';
    $('#cfgDiscard').onclick=()=>{overlayStack.hide(confirm);perform();};
    $('#cfgKeep').focus();
  }
  $('#cfgKeep').onclick=()=>{overlayStack.hide(confirm,true);};
  $('#cfgReload').onclick=()=>reload();
  reset.onclick=()=>reload(true);
  save.onclick=()=>run(async()=>{
    const d=current;
    if(!d||!dirty(d)||d.saving||d.problem)return;
    let previous=document.activeElement;
    overlayStack.hide(confirm);d.saving=true;
    const unlock=overlayStack.lock(page,$('.readBar'));
    try{
      controls();
      if(!await inspect(d)||current!==d||d.analysis.descriptionWarning)return;
      const result=await send('saveThemeConfig',{key:d.key,source:d.source,revision:d.revision,text:d.text});
      drafts.delete(d.id);
      d.original=d.text;d.saveError=null;
      if(current===d&&d.tab==='fonts')previous=fonts.restoreAfterSave(d,previous);
      if(result.changed){
        d.revision=result.revision;d.modified=result.modified;d.created=result.created;
        controls();
        try{await scan(false,d.key);}
        catch(err){toast('已保存，刷新失败。'+err.message,true);return;}
        toast(result.cacheWarning?'工程已保存，预览缓存清理失败，请手动刷新。':'工程已保存并备份，安装版和成品包未变。',!!result.cacheWarning);
      }else toast('工程内容没有变化。');
    }catch(err){
      if(current===d){
        d.saveError={message:err.message,code:err.code,text:d.text};
        message(err.message,true);
      }
      else toast(err.message,true);
    }finally{
      unlock();d.saving=false;
      if(current===d){
        controls();
        if(page.contains(previous)&&!previous.disabled&&document.activeElement===document.body)
          previous.focus({preventScroll:true});
      }
    }
  });
  function key(e){
    const d=current;
    if(d?.saving){e.preventDefault();return true;}
    if(e.key==='Escape')return sourceView.clearSearch(e);
    if(e.key==='F5'){e.preventDefault();if(!e.repeat)reload();return true;}
    if(!d)return page.contains(e.target);
    if(e.ctrlKey&&!e.altKey&&e.key.toLowerCase()==='s'){
      e.preventDefault();if(!e.repeat&&d.editable)save.click();return true;
    }
    if(sourceView.key(e,d))return true;
    return page.contains(e.target)||e.key==='ArrowLeft'||e.key==='ArrowRight';
  }
  return {available,hasDraft,readMetadata,saveMetadata,details,mount,unmount,position,key,resize:sourceView.resize,
    get saving(){return !!current?.saving;},get draftCount(){return drafts.size;},get draftKeys(){return drafts.keys();},discardDraft:id=>drafts.delete(id)};
}
