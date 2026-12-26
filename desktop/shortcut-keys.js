import { data } from './library-state.js';

export const shortcutLabels={
  search:'搜索主题',refresh:'刷新主题库',useTheme:'使用主题',favorite:'收藏或取消收藏',
  group:'管理主题所属分组',preview:'放大预览',random:'随机查看一款',room:'打开试打室',allPhotos:'打开图片库',
  togglePane:'展开或收起详情栏',toggleTags:'展开或收起标签栏',clearTags:'清除标签筛选',rename:'重命名当前分组',settings:'打开或关闭设置'
};
export function shortcutCombo(e){
  if(e.metaKey||e.getModifierState?.('AltGraph'))return '';
  let key=e.key.toUpperCase();
  if(/^Digit[0-9]$/.test(e.code))key=e.code.slice(-1);
  if(e.code==='Comma')key=',';
  if(e.code==='Period')key='.';
  if(!/^(?:[A-Z0-9,.]|F(?:[1-9]|1[0-2]))$/.test(key))return '';
  return (e.ctrlKey?'Ctrl+':'')+(e.altKey?'Alt+':'')+(e.shiftKey?'Shift+':'')+key;
}
export function shortcutAction(e){
  const keys=data.settings?.shortcuts,combo=shortcutCombo(e);
  if(!keys||!combo)return;
  // 输入单个字符或用 Shift 输入大写时，不截走搜索框里的文字。
  if(!e.ctrlKey&&!e.altKey&&e.key.length===1&&
     (e.target.matches?.('input,textarea,select')||e.target.isContentEditable))return;
  return Object.keys(shortcutLabels).find(id=>keys[id]===combo);
}
