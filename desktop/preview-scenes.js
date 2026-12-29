import { $, $$ } from './dom.js';
import { send } from './host.js';

// Mount once, before binding either view. Layouts pair their two buttons.
// Frame keys belong to the renderer, independent of DOM order and labels.
function mount(){
  const panel=$('#toolbarPreview'),toolbar=$('#toolbarImage'),stageLayout=$('#stageLayout');
  const layouts=new Map(),comparisons=new Map();
  for(const button of $$('.previewLayout [data-layout]')){
    const key=button.dataset.layout;
    layouts.set(key,{button,switcher:stageLayout.querySelector('[data-stage-layout="'+key+'"]')});
  }
  for(const figure of $$('#examples [data-comparison]')){
    comparisons.set(figure.dataset.comparison,{
      name:figure.querySelector('figcaption').textContent,box:figure.querySelector('.detail')
    });
  }
  return {
    layouts,stageLayout,examples:$('#examples'),comparisons,
    panel,summary:panel.querySelector('summary'),status:$('#toolbarStatus'),retry:$('#toolbarRetry'),
    windows:new Map([['toolbar',{name:'工具栏',button:toolbar,box:toolbar}]])
  };
}

export const scenes={
  mount,
  available:online=>!!online,
  compare:()=>true,
  comparisonTitle:'对照编码在候选上方和同行的效果，固定为 5 个候选',
  savedNames:layout=>[layout==='vertical'?'竖排':'横排'],
  async candidate(args){return {url:await send('native',args)};},
  async comparison(args,put){
    const frames=await send('native',args);
    if(!Array.isArray(frames)||frames.length!==2||!frames.every(Boolean))throw new Error('未取得完整的编码对照。');
    const [top,inline]=frames;
    put('candidate_top',top);
    put('candidate_inline',inline);
  },
  async drawWindows(args,put){
    const url=await send('native',args);
    if(!url)throw new Error('未取得工具栏预览。');
    put('toolbar',url);
  }
};
