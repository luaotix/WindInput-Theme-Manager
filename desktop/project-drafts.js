import { byId, data } from './library-state.js';
import { licenseFields } from './theme-info.js';

export const metaDrafts=new Map();

// Workspace paths use a display label as their first component. That label
// may change if a second folder with the same name is enabled.
export function projectPath(value){
  return String(value||'').replaceAll('\\','/').replace(/\/+/g,'/').replace(/\/\.(?=\/|$)/g,'').replace(/\/$/,'').toLowerCase();
}
export function draftKey(key){
  const root=projectPath(data.settings.directories?.projects||data.settings.workspace);
  const sub=projectPath(byId.get(key)?.project?.path).split('/').slice(1).join('/');
  return JSON.stringify([root,sub,key]);
}
// Reading TOML may outlive the metadata editor. Only retire the exact draft
// that was read, and only after the merge has succeeded.
export function transferMetadataDraft(id,meta,merge){
  if(metaDrafts.get(id)!==meta||meta.saving)throw Error('文案已变化，请重新打开。');
  merge();
  metaDrafts.delete(id);
}

export function termsPayload(draft){
  return licenseFields.some(k=>(draft.terms[k]??'')!==(draft.originalTerms[k]??''))?{terms:draft.terms}:{};
}
