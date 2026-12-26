import { $ } from './dom.js';

export const dropHint=$('#dropHint');

export let pathDropField=null;
export function highlightPath(field){
  if(field===pathDropField)return;
  pathDropField?.classList.remove('pathDrop');
  pathDropField=field;
  field?.classList.add('pathDrop');
}
export function hideDrop(){dropHint.hidden=true;highlightPath(null);}
