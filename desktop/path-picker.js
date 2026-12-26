import { send } from './host.js';
import { runRead } from './tasks.js';

export function bindPathPicker(field,button,op,fallback=''){
  field.dataset.pathPicker=op;
  field.onmouseenter=()=>{field.title=field.value||fallback||'';};
  // 资源管理器的「复制文件地址」会给完整路径加上双引号。
  field.oninput=()=>{
    const match=field.value.match(/^\s*"([^"]+)"\s*$/);
    if(match)field.value=match[1];
  };
  button.onclick=()=>runRead(async()=>{
    const path=await send(op,{current:field.value.trim()||fallback});
    if(path)field.value=path;
  });
}
