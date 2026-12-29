import { esc, icon, nav } from './dom.js';
import { activeGroup, byId, data, regularSort, sort, themeComparators, themeOrder } from './library-state.js';

// 所有分组入口共用后台返回的先序列表。成员仍只属于直接勾选的分组。
export const groupById=id=>data.groups.find(g=>g.id===id);
export const groupPath=g=>[...g.ancestors.map(id=>groupById(id)?.name),g.name].join(' / ');
export const groupBranch=g=>data.groups.filter(item=>item.id===g.id||item.ancestors.includes(g.id));
export const groupDepth=g=>g.ancestors.length+1;
export const groupLimit=3;
export function possibleParents(group=null){
  const branch=group?groupBranch(group):[];
  const height=group?Math.max(...branch.map(groupDepth))-groupDepth(group)+1:1;
  return data.groups.filter(g=>!branch.includes(g)&&groupDepth(g)+height<=groupLimit);
}
export function parentOptions(group=null){
  return '<option value="">我的分组（顶层）</option>'+possibleParents(group)
    .map(g=>`<option value="${g.id}">${esc(groupPath(g))}</option>`).join('');
}
export function parentSelector(id){
  return data.groups.length?`<label class="parentSelect">上级文件夹<select id="${id}">${parentOptions()}</select></label>`:'';
}
export const folderStyles={
  default:['默认'],blue:['湖蓝','#5984ba'],jade:['青玉','#248e81'],amber:['琥珀','#d39239'],
  rose:['蔷薇','#c96983'],lilac:['藤紫','#906bba'],
  breeze:['清风','#168774','<path d="M5.4 13C9 9 14 17 17.6 12C19 9.7 15 9.4 15.2 11.4M6.4 16C10 13.2 13 18.3 16.6 16"/>'],
  moon:['月白','#505c99','<path fill="currentColor" stroke="none" d="M13 9.4a4.6 4.6 0 1 0 4 6 4.7 4.7 0 0 1-4-6Z"/><path d="M16.8 9.5V12M15.55 10.75h2.5"/>'],
  dawn:['朝阳','#d57549','<path d="M5.5 16h13M8.5 15a3.5 3.5 0 0 1 7 0M12 9V8M6 11l1 .8M18 11l-1 .8"/>'],
  hills:['山岚','#427c94','<path d="M5 16.7 10 10l3.5 4 2.4-2.3 3.2 5M12 15.7l1.5-1.7"/>'],
  leaf:['新叶','#619654','<path fill="currentColor" stroke="none" d="M7.2 16C5 10 12.8 11 17.8 8.8 17.1 15 15.3 18.2 9 17l5.5-4.6Z"/><path d="m7 18 2.8-2.7"/>'],
  petals:['花信','#c96694','<path fill="currentColor" stroke="none" fill-rule="evenodd" d="M12 9.8C15 6.1 17 10 15.4 11.6 20 11.8 18.6 16.3 15 15.1 15.9 19.4 11.3 19.8 11.6 16.2 8.7 20 5.7 16.4 8.6 14.4 4.2 13.5 6.3 9.6 9.4 11.4 8.1 7.5 11.3 7.4 12 9.8M13.5 13.2a1.5 1.5 0 1 0-3 0 1.5 1.5 0 0 0 3 0"/>'],
  star:['星芒','#9b6abb','<path fill="currentColor" stroke="none" d="m11 8 1.7 4 4 1.5-4 1.5L11 19l-1.6-4-4-1.5 4-1.5ZM17.3 8l.8 1.6 1.7.7-1.7.7-.8 1.6-.7-1.6-1.7-.7 1.7-.7Z"/>'],
  heart:['心愿','#c45962','<path fill="currentColor" stroke="none" d="M12 18.5C8 15.3 6.4 14 6.4 12.1c0-3.2 3.9-4.1 5.6-1.3 1.7-2.8 5.6-1.9 5.6 1.3 0 1.9-1.6 3.2-5.6 6.4Z"/>'],
  palette:['调色','#b47b49','<path fill="currentColor" stroke="none" fill-rule="evenodd" d="M12 8.4C4.5 8.4 4 18.4 11.4 18.4c3.6 0-.8-3 2.7-3.2C20.5 14.9 18.5 8.4 12 8.4M10 13.2a1 1 0 1 0-2 0 1 1 0 0 0 2 0M12.8 10.9a1 1 0 1 0-2 0 1 1 0 0 0 2 0M16 12a1 1 0 1 0-2 0 1 1 0 0 0 2 0"/>'],
  film:['放映','#4f7394','<path fill="currentColor" stroke="none" d="M9 9v9l8-4.5Z"/>'],
  notes:['音符','#8272b0','<path d="M10 16v-5.5L16 9v6"/><g fill="currentColor"><ellipse cx="8.6" cy="16" rx="1.5" ry="1.2"/><ellipse cx="14.6" cy="15" rx="1.5" ry="1.2"/></g>'],
  game:['游戏','#436d74','<path d="M5.5 13.5h5M8 11v5M14.2 14.6h.2M17.4 12h.2" stroke-width="2.1"/>']
};
export function groupIcon(key){
  const style=folderStyles[key];
  if(!style?.[1])return icon('folder');
  return `<svg class="folderArt" viewBox="0 0 24 24" aria-hidden="true" fill="${style[1]}">
    <path d="M1.5 6a2.5 2.5 0 0 1 2.5-2.5h5L12 6h8a2.5 2.5 0 0 1 2.5 2.5V18a2.5 2.5 0 0 1-2.5 2.5H4A2.5 2.5 0 0 1 1.5 18Z"/>
    <path d="M1.5 9V6A2.5 2.5 0 0 1 4 3.5h5L12 6h8a2.5 2.5 0 0 1 2.5 2.5v.3Q22 7.6 20 7.6H4Q2 7.6 1.5 9" fill="#fff" opacity=".32"/>
    <g fill="none" color="#fff" stroke="currentColor" stroke-width="1.55" stroke-linecap="round" stroke-linejoin="round">${style[2]||''}</g>
  </svg>`;
}

export function phraseThemes(group,recursive,sequence){
  const branch=recursive?groupBranch(group):[group];
  const ids=new Set(),rows=[];
  let duplicates=0,fromChildren=0;
  for(const folder of branch){
    const mode=sequence==='current'?(folder===activeGroup()?regularSort():folder.sort||generalSort):sequence;
    for(const t of orderedMembers(folder,mode)){
      if(t.installed===false)continue;
      if(ids.has(t.id)){duplicates++;continue;}
      ids.add(t.id);
      rows.push(t);
      if(folder!==group)fromChildren++;
    }
  }
  if(sequence!=='current'&&sequence!=='custom')rows.sort(themeComparators[sequence]);
  const skipped=new Set(branch.flatMap(folder=>folder.members)).size-rows.length;
  return {rows,skipped,duplicates,fromChildren};
}
let generalSort=sort.value,currentGroupId=null;
export function updateGroupSort(group){
  if(group){
    if(!currentGroupId&&regularSort()!=='custom')generalSort=regularSort();
    if(group.id!==currentGroupId)sort.value=group.sort||generalSort;
  }else if(currentGroupId||sort.value==='custom'){
    sort.value=generalSort;
  }
  currentGroupId=group?.id||null;
}

export function orderedMembers(group,mode){
  return group.members.map(key=>byId.get(key)).filter(Boolean).sort(themeOrder(group,mode));
}

export const groupButton=gid=>nav.querySelector('[data-scope="g:'+gid+'"]');

export { generalSort };
