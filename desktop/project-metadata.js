import { $, settingsPane, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { run } from './tasks.js';
import { byId, creator, selected } from './library-state.js';
import { licenseInfo, licensePresets, licenseTitle } from './theme-info.js';
import { scan } from './library-refresh.js';
import { draftKey, metaDrafts, projectPath, termsPayload } from './project-drafts.js';
import { reading, themeConfig } from './reader.js';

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

const metaEditor=$('#metaEditor'), descriptionField=$('#metaDescription'), tagsField=$('#metaTags');
export function projectDrafts(include=()=>true){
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
export function leavingProjects(enabled,dirs){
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
export function showMetadata(t){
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
  draft.saving=true;
  const unlock=overlayStack.lock(metaEditor);
  try{
    validateMeta(draft);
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
      if(error.code==='projectConflict'||error.code==='projectChangedAfterSave')draft.error=error.message;
      toast(error.message,true);
    }
  }finally{
    unlock();draft.saving=false;
    if(selected===key&&metaDrafts.has(id))validateMeta(draft);
  }
});

export { licenseSelect, metaEditor };
