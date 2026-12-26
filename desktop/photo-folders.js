import { data } from './library-state.js';

// 工作区角色决定图标与排序，目录名和显示标签可独立变化。
export const sourceKinds=new Map([
  ['originals','art'],['drafts','draft'],['projects','project'],
  ['packages','package'],['extra','extra'],['archive','archive']
]);
const sourceMarks={
  art:'M3 17l5-5 4 4 3-3 6 6M16.5 10.5h.1',
  draft:'M7 17l.8-3 6-6 2.2 2.2-6 6zM12 10l2.2 2.2',
  project:'M3 10h18M9 10v10',
  package:'M8 12l4 4 4-4M12 9v7',
  extra:'M9 13h6m-3-3v6',
  archive:'M9 10l6 6m0-6-6 6',
  assets:'M5.5 12 12 9l6.5 3-6.5 3zM5.5 15.5l6.5 3 6.5-3',
  previews:'M4.5 17.5l5.5-6 4 4 2-2 3.5 4M16 10.5a.85.85 0 1 0 0 .01'
};
export function sourceIcon(kind){
  return `<svg aria-hidden="true" viewBox="0 0 24 24" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round">
    <path fill="currentColor" fill-opacity=".13" d="M2 6q0-2 2-2h6l2 2h8q2 0 2 2v10q0 2-2 2H4q-2 0-2-2z"/>
    <path fill="none" d="${sourceMarks[kind]}"/></svg>`;
}

export const imageTree=new Map();
export const photoFavorites='@favorites';

export function clearFolders(){imageTree.clear();}
export function updateFavoriteFolder(images){
  imageTree.set(photoFavorites,{name:'收藏夹',count:images.filter(x=>x.favorite).length,children:[]});
}

export function indexFolders(images){
  const labels=new Map(Object.entries(data.settings.folderLabels||{}));
  const roles=new Map(Object.entries(data.settings.folderRoles||{}));
  const previewName=(data.settings.directories?.previewName??'previews').toLowerCase();
  const series=new Set(data.items.map(t=>t.series).filter(Boolean));
  const projects=new Set();
  for(const t of data.items){
    const dir=t.project?.path;
    if(!dir||t.project.packageOnly)continue;
    projects.add(dir);
    const parts=dir.split('/');
    if(parts.length>2&&roles.get(parts[0])==='projects')series.add(parts[1]);
  }
  // 同一系列在不同来源、全库和单款图片库中都使用相同颜色。
  const colors=new Map();
  for(const name of series){
    let hash=0;
    for(const c of name)hash=(31*hash+c.codePointAt(0))>>>0;
    colors.set(name,hash%5);
  }
  clearFolders();
  imageTree.set('',{name:'全部图片',count:0,children:[]});
  for(const image of images){
    let path='';
    imageTree.get('').count++;
    const folders=image.path.split(' / ')[0].split('/').slice(0,-1);
    for(const name of folders){
      const next=path?path+'/'+name:name;
      if(!imageTree.has(next)){
        const kind=path?null:sourceKinds.get(roles.get(name))||'extra';
        const title=kind&&kind!=='extra'?labels.get(name):name;
        const parent=imageTree.get(path);
        const projectTree=kind==='project'||parent.projectTree;
        const lower=name.toLowerCase();
        let special=null;
        if(projectTree&&path){
          if(lower==='assets')special='assets';
          else if(lower===previewName||lower==='previews')special='previews';
        }
        const theme=projects.has(next);
        const seriesColor=parent.kind&&!theme?colors.get(name):undefined;
        const color=special?undefined:seriesColor??parent.childColor;
        const childColor=projectTree&&!theme?color:seriesColor;
        imageTree.set(next,{name:title,kind,parent:path,count:0,children:[],projectTree,special,color,childColor});
        parent.children.push(next);
      }
      imageTree.get(next).count++;path=next;
    }
    image.directory=path;
  }
  const collator=new Intl.Collator('zh-CN',{numeric:true});
  const order=[...sourceKinds.values()];
  const rank=path=>order.indexOf(imageTree.get(path).kind);
  for(const [dir,node] of imageTree)node.children.sort((a,b)=>dir?collator.compare(a,b):
    rank(a)-rank(b)||collator.compare(a,b));
}
