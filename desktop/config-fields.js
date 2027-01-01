import { $, esc } from './dom.js';
import { send } from './host.js';

// TOML values are patched using offsets from one immutable source snapshot.
// Metadata and the font form both use these edits, so untouched comments stay intact.
export function quoteConfigValue(value){
  return JSON.stringify(value).replace(/\u007f/g,'\\u007F');
}
export function patchConfigFields(base,changes){
  const replace=[],add=new Map();
  for(const {group,k,literal} of changes){
    const info=group.fields[k];
    if(info&&literal===null){
      let from=info.keyStart,to=info.start+info.length;
      const lineEnd=base.indexOf('\n',to),tail=lineEnd<0?base.length:lineEnd+1;
      if(!base.slice(to,tail).trim()){from=base.lastIndexOf('\n',from)+1;to=tail;}
      replace.push([from,to-from,'']);
    }else if(info)replace.push([info.start,info.length,literal]);
    else{
      if(!add.has(group))add.set(group,[]);
      add.get(group).push(k+' = '+literal);
    }
  }
  let tail='';
  for(const [g,values] of add){
    if(g.add!==undefined)replace.push([g.add,0,'\n'+values.join('\n')]);
    else tail+='\n['+g.name+']\n'+values.join('\n')+'\n';
  }
  let text=base;
  for(const [at,len,value] of replace.sort((a,b)=>b[0]-a[0]))text=text.slice(0,at)+value+text.slice(at+len);
  return text+tail;
}

export function createConfigFonts(form,{onChange,openLine}){
  let fontNames=null,renderNames={};
  const roles={text:'候选正文',preedit_bar:'编码',index:'序号',comment:'注释',footer_bar:'页码',mode_label:'模式标签'};
  const roleWords={...roles,vertical:'竖排',horizontal:'横排',selected:'选中',hover:'悬停',disabled:'禁用',comment_above:'上方注释',item:'候选项'};
  const roleName=name=>name.split('.').map(k=>Object.hasOwn(roleWords,k)?roleWords[k]:k).join(' · ');
  const fieldLabel={font_family:'字体',font_weight:'字重',font_size:'字号'};
  const numeric=k=>k==='font_size'||k==='font_weight';
  function show(d){
    const tables=d.analysis.tables;
    const simple=name=>tables.find(t=>t.name===name&&!t.array)||{name,fields:{}};
    const groups=[simple('behavior'),...Object.keys(roles).map(simple),
      ...tables.filter(t=>!(Object.hasOwn(roles,t.name)||t.name==='behavior')&&
        Object.keys(t.fields).some(k=>k.startsWith('font_')))];
    // 独立部件不沿用候选正文。只识别有明确父项的排列、状态变体和上方注释。
    const parts=new Set(groups.slice(1).filter(g=>!g.array).map(g=>g.name));
    function fontParent(name){
      if(name==='comment_above')return 'comment';
      const parent=name.match(/^(.+)\.(?:vertical|horizontal|selected|hover|disabled)$/)?.[1];
      if(parent==='item'||parts.has(parent))return parent;
    }
    const controls=[];
    function field(group,k,caption){
      const info=group.fields[k],num=numeric(k),title=caption+fieldLabel[k];
      const parent=fontParent(group.name),placeholder=parent?'继承':'默认';
      const value=String(info?.value??'');
      const disabled=info&&(num?info.kind!=='Integer':info.kind!=='String');
      const hint=parent?'未指定时继承「'+roleName(parent)+'」的'+fieldLabel[k]:'';
      const id='cfgField'+controls.length;
      controls.push({group,k,id,value});
      const attr=' id="'+id+'" aria-label="'+esc(title)+'" data-field="'+k+'" placeholder="'+esc(placeholder)+'"'+
        (disabled?' disabled title="特殊写法，请在原文中编辑"':hint?' title="'+esc(hint)+'"':'');
      return '<input type="text" autocomplete="off" '+(num?'inputmode="numeric" ':'list="cfgFamilies" ')+attr+' value="'+esc(value)+'">';
    }
    let html='<div class="cfgCommon"><label>基础字号'+field(groups[0],'font_size','基础')+'</label>'+
      '<div><label for="cfgFamily">统一字体</label><div><input id="cfgFamily" list="cfgFamilies" autocomplete="off" placeholder="选择或输入字族"><button id="cfgAll" class="secondary" disabled>应用到各部件</button></div></div></div>'+
      '<p>统一字体只改变字族，保留各部件的字重和字号。字号填相对基础字号的偏移量，例如 −4 表示小 4 号。</p>'+
      '<datalist id="cfgFamilies"></datalist><div class="cfgRoles"><div class="cfgHead"><span>部件</span><span>字体</span><span>字重</span><span>字号</span></div>';
    for(const g of groups.slice(1)){
      const label=roleName(g.name);
      html+='<div class="cfgRole" data-role="'+esc(g.name)+'"><button id="cfgRole'+controls.length+'" '+(g.row?'data-line="'+g.row+'" title="'+esc(g.name)+' · 查看第 '+g.row+' 行"':'disabled')+'>'+esc(label)+'</button>'+
        field(g,'font_family',label)+field(g,'font_weight',label)+field(g,'font_size',label)+'</div>';
    }
    html+='</div><div id="cfgSample">春风又绿江南岸　Aa 123</div><small id="cfgSampleName"></small>';
    form.innerHTML=html;form.scrollTop=0;
    const base=d.text;
    function patch(){
      const changes=[];
      let problem='';
      for(const {group,k,id,value} of controls){
        const el=$('#'+id),num=numeric(k);
        if(el.disabled)continue;
        let next=el.value;
        if(next===value)continue;
        if(num){
          next=next.trim();
          if(!/^[+-]?(?:0|[1-9]\d*)$/.test(next)||(k==='font_weight'&&(+next<1||+next>1000))||
             (group.name==='behavior'&&+next<=0)){
            problem=k==='font_weight'?'字重请填写 1 至 1000 的整数。':group.name==='behavior'?'基础字号请填写正整数。':'部件字号请填写整数，可使用负值。';
          }
        }
        if(k==='font_family'&&!next.trim())problem='请填写字族名称，或在原文中删除该项。';
        changes.push({group,k,literal:num?next:quoteConfigValue(next)});
      }
      d.text=patchConfigFields(base,changes);d.problem=problem;
      onChange(d);sample();
    }
    const rows=new Map([...form.querySelectorAll('.cfgRole')].map(row=>[row.dataset.role,row]));
    // 逐项读取当前草稿中的父值，只用于字样，不填入表单或写回 TOML。
    function sampleValue(row,key){
      for(let part=row;part;part=rows.get(fontParent(part.dataset.role))){
        const value=part.querySelector('[data-field='+key+']').value.trim();
        if(value)return value;
      }
      return '';
    }
    function sample(el=document.activeElement){
      const row=el?.closest('.cfgRole')||form.querySelector('.cfgRole');
      const unified=el?.id==='cfgFamily',family=row.querySelector('[data-field=font_family]');
      const name=unified?el.value.trim():sampleValue(row,'font_family'),sample=$('#cfgSample');
      const weight=+sampleValue(row,'font_weight')||400;
      const size=(+$('#cfgField0').value||27)+Number(sampleValue(row,'font_size'));
      const renderName=Object.hasOwn(renderNames,name)?renderNames[name]:name;
      sample.style.fontFamily=renderName?CSS.escape(renderName):'';
      sample.style.fontWeight=String(Math.min(Math.max(1,weight),1000));
      sample.style.fontSize=Math.min(72,Math.max(8,Number.isFinite(size)?size:27))+'px';
      const label=unified?'统一字体':row.querySelector('button').textContent;
      const parent=!unified&&!family.value.trim()&&fontParent(row.dataset.role);
      const source=parent?'继承自「'+roleName(parent)+'」 · ':'';
      $('#cfgSampleName').textContent=label+'示例 · '+source+(name||(unified?'未指定字族':'默认字体'))+
        (name&&fontNames&&!Object.hasOwn(renderNames,name)&&!fontNames.includes(name)?'（本机未识别，可能显示替代字体）':'');
    }
    for(const c of controls){
      const el=$('#'+c.id);
      el.value=c.value;
      el.oninput=patch;
      el.onfocus=()=>sample(el);
    }
    sample();
    for(const b of form.querySelectorAll('[data-line]'))b.onclick=()=>openLine(+b.dataset.line);
    const all=$('#cfgFamily'),apply=$('#cfgAll');
    all.oninput=()=>{apply.disabled=!all.value.trim();sample(all);};
    all.onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing&&e.keyCode!==229){e.preventDefault();apply.click();}};
    apply.onclick=()=>{
      for(const el of form.querySelectorAll('[data-field=font_family]:enabled'))el.value=all.value.trim();
      patch();
    };
    const list=$('#cfgFamilies');
    async function populate(){
      try{
        if(!fontNames){
          const inventory=await send('fonts',{includeSaved:true});
          fontNames=Object.keys(inventory.families).sort((a,b)=>a.localeCompare(b,'zh-CN'));
          renderNames=inventory.renderNames||{};
        }
        if(list.isConnected){
          for(const name of fontNames)list.append(new Option(name,name));
          sample();
        }
      }catch{if(list.isConnected)all.placeholder='手动输入字族名称';}
    }
    populate();
  }

  function restoreAfterSave(d,previous){
    // Rebase field spans and section links on the saved text, including newly inserted rows.
    const top=form.scrollTop,family=$('#cfgFamily').value;
    const field=form.contains(previous)&&previous.id;
    const selection=field&&previous instanceof HTMLInputElement?
      [previous.selectionStart,previous.selectionEnd,previous.selectionDirection]:null;
    show(d);
    $('#cfgFamily').value=family;$('#cfgAll').disabled=!family.trim();
    if(field){
      previous=document.getElementById(field);
      if(selection)previous?.setSelectionRange(...selection);
    }
    form.scrollTop=top;
    return previous;
  }
  return {show,restoreAfterSave};
}
