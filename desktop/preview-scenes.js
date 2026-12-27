import { $ } from './dom.js';
import { send } from './host.js';

// Describe the previews the renderer actually supports. Both the details
// pane and the large view use these same controls and frame sources.
const toolbar=$('#toolbarImage');
export const scenes={
  available:online=>!!online,
  compare:()=>true,
  comparisonTitle:'对照编码在候选上方和同行的效果，固定为 5 个候选',
  panel:$('#toolbarPreview'),status:$('#toolbarStatus'),retry:$('#toolbarRetry'),
  windows:[{name:'工具栏',button:toolbar,box:toolbar}],
  savedNames:layout=>[layout==='vertical'?'竖排':'横排'],
  candidate:args=>send('native',args),
  async comparison(args,put){
    const frames=await send('native',args);
    if(!Array.isArray(frames)||frames.length!==2||!frames.every(Boolean))throw new Error('未取得完整的编码对照。');
    frames.forEach((frame,index)=>put(index,frame));
  },
  async drawWindows(args,put){
    const url=await send('native',args);
    if(!url)throw new Error('未取得工具栏预览。');
    put(0,url);
  }
};
