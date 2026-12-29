import { esc, icon } from './dom.js';

export const licenseFields=['license','license_text','license_url'];
export const licensePresets=new Map([
  ['reserved','保留权利'],
  ['CC-BY-4.0','署名'],['CC-BY-SA-4.0','署名－相同方式共享'],['CC-BY-ND-4.0','署名－禁止演绎'],
  ['CC-BY-NC-4.0','署名－非商业性使用'],['CC-BY-NC-SA-4.0','署名－非商业性使用－相同方式共享'],
  ['CC-BY-NC-ND-4.0','署名－非商业性使用－禁止演绎'],['CC0-1.0','CC0 1.0']
]);
export function licenseTitle(id){
  if(id==='reserved')return '保留权利';
  if(id==='custom')return '自定义协议';
  return licensePresets.has(id)?id.replace(/^CC-/,'CC ').replace(/-(\d\.\d)$/,' $1'):id;
}
export function licenseInfo(terms){
  if(terms===null||licenseFields.some(k=>terms?.[k]!=null&&typeof terms[k]!=='string'))
    return {key:'unknown',label:'无法读取',icon:'document'};
  const id=terms?.license?.trim(),note=terms?.license_text?.trim(),url=terms?.license_url?.trim();
  if(!id&&!note&&!url)return {key:'none',label:'未声明',icon:'emptyCircle'};
  return {key:'id:'+(id||''),label:licenseTitle(id)||'自定义协议',note,url,
    icon:id==='reserved'?'lock':licensePresets.has(id)?'cc':'document',
    summary:id!=='reserved'&&licensePresets.get(id)};
}
export function licenseMark(t,view){
  const info=t.licenseInfo;
  const minimal=view==='names';
  const label=minimal&&info.summary&&info.summary!==info.label?info.label+' · '+info.summary:info.label;
  const title=label+(info.installed?' · 与安装版不同':'')+(info.note?'\n'+info.note:'');
  if(view==='grid'||view==='compact'){
    return '<button class="icon licenseMark'+(info.key==='none'?' unset':'')+'" data-do="license" title="'+
      esc(title)+'" aria-label="查看协议 · '+esc(info.label)+'">'+icon(info.icon)+'</button>';
  }
  return '<span class="licenseMark'+(info.key==='none'?' unset':'')+'" title="'+esc(title)+'" aria-label="'+esc(label)+'"'+(minimal?' role="img"':'')+'>'+
    icon(info.icon)+(minimal?'':'<span class="truncate">'+esc(label)+'</span>')+'</span>';
}

export const stageRules=new Map();
export const unknownStageName='未归类阶段';
export const stageName=t=>stageRules.get(t.stage)?.name||
  ({builtin:'内置',other:'其他',mine:'我的作品'})[t.stage]||unknownStageName;
export const isFinal=t=>stageRules.get(t.stage)?.final===true;
export const stageColors={auto:'自动',green:'绿色',blue:'蓝色',purple:'紫色',orange:'橙色',cyan:'青色',rose:'玫红'};
export function stageClasses(t){
  const rule=stageRules.get(t.stage);
  if(!rule)return '';
  const group=rule.final?'final':'draft';
  return rule.color&&rule.color!=='auto'&&Object.hasOwn(stageColors,rule.color)
    ? group+' stageTint tint-'+rule.color : group;
}

export const versionOf=t=>t.version?'v'+t.version:'未标版本';
export function when(date,short=false){
  if(!date)return '暂无记录';
  const d=new Date(date), n=i=>String(i).padStart(2,'0');
  const day=d.getFullYear()+'-'+n(d.getMonth()+1)+'-'+n(d.getDate());
  return short?day:day+' '+n(d.getHours())+':'+n(d.getMinutes());
}
export const titleOf=t=>t.series? t.series+' · '+t.title:t.title;
export function hasLocal(s){return s.hasProjects??!!s.workspace;}
export function hasPhotos(s){return s.hasPictures??!!s.workspace;}
export function hasShelf(items){return items.some(t=>t.project?.shelved);}

export function themeTag(name,tags){
  return `<button class="themeTag" data-tag="${esc(name)}" aria-pressed="${tags.has(name)}" title="单选标签「${esc(name)}」，再次点击取消"><span>${esc(name)}</span></button>`;
}
