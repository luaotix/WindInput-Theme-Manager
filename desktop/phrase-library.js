export const libraryName=name=>name==='主词库'?'主词库（分库）':name||'主词库';

export function fillLibraries(select,libraries,original=''){
  select.replaceChildren(...libraries.map(row=>{
    const suffix=row.broken?'（异常）':!row.enabled?'（已停用）':row.restricted?'（部分停用）':'';
    const option=new Option(libraryName(row.name)+suffix,row.name);
    option.disabled=!!row.broken;
    return option;
  }));
  select.value=original;
}

export function libraryNote(selected,original){
  const notes=[];
  if(original!=null&&original!==selected.name)
    notes.push('保存后将从「'+libraryName(original)+'」移至「'+libraryName(selected.name)+'」。');
  if(!selected.enabled)notes.push('该分库已停用，启用分库后才能使用短语。');
  else if(selected.restricted)notes.push('该分库在部分输入方案中已停用。');
  return notes.join(' ');
}

export function libraryField(id='phLibrary'){
  return '<div class="phraseLibrary"><label for="'+id+'">存放词库</label>'+
    '<select id="'+id+'" aria-describedby="'+id+'Hint" disabled></select>'+
    '<small id="'+id+'Hint" hidden></small></div>';
}

export function bindLibrary(select,libraries,original,onChange){
  const hint=select.nextElementSibling;
  fillLibraries(select,libraries,original);
  select.disabled=false;
  function describe(){
    select.title=libraryName(select.value);
    hint.textContent=libraryNote(libraries.find(l=>l.name===select.value),original);
    hint.hidden=!hint.textContent;
  }
  describe();
  select.onchange=()=>{describe();onChange();};
}
