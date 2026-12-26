import { esc } from './dom.js';
import { byId } from './library-state.js';
import { titleOf } from './theme-info.js';

// A plan stores selection rules. Only the C# backend chooses and applies a theme.
// Plan editing uses the snapshot loaded with its rules, until the library is refreshed.
let planCatalog=null;
export function setPlanCatalog(items){
  planCatalog=items?new Map(items.map(t=>[t.id,t])):null;
}
export function planThemes(fallback){
  return planCatalog?.values()??fallback??byId.values();
}
export function planTitle(key){
  const item=planCatalog?.get(key)||byId.get(key);
  return item?.title?titleOf(item):key;
}

// 既有来源可以原样保留或换掉。不能让 select 在当前模式下悄悄选中第一个可用项。
export function retainedSource(key,label){
  return `<option disabled hidden selected value="${esc(key)}">${esc(label)}（已保留）</option>`;
}
export function sourceLabel(scopes,key){
  return scopes[key]??(key==='mine'?'按制作者署名':'原有来源');
}
export const selectionNames={time:'按时间选择',cycle:'目标轮换',random:'目标随机',round:'目标单轮随机'};
export const isCombo=p=>p.mode==='conditional'||p.mode==='combine';
