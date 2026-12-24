/* One draft per project. Only an explicit save sends it to the writer. The
   textarea owns selection, undo and IME. Its mirror contains no editable HTML. */
function createThemeConfig(){
  const page=$('#configPane'),input=$('#cfgInput'),mirror=$('#cfgMirror'),form=$('#cfgForm'),
    query=$('#cfgQuery'),sections=$('#cfgSections'),outline=$('#cfgOutline'),notice=$('#cfgNotice'),
    confirm=$('#cfgConfirm'),save=$('#cfgSave'),reset=$('#cfgReset'),status=$('#cfgState');
  const drafts=new Map();
  let current=null,epoch=0,pending,serial=0,fontNames=null,renderNames={};
  let matches=[],index=-1,foldCase=true,wrap=true;
  let painted=[],paintedAnalysis=null;
  const canEdit=t=>!!(creator&&t?.project?.editable&&!t.project.shelved&&!t.project.packageOnly);
  const available=t=>!!t&&(canEdit(t)||t.installed!==false);
  const idOf=t=>draftKey(t.id);
  const hasDraft=t=>canEdit(t)&&drafts.has(idOf(t));
  $('#openConfig').onclick=$('#projectConfig').onclick=()=>reading.open('theme.toml');

  function details(t){
    const editable=canEdit(t),dirty=hasDraft(t);
    const source=editable?'工程':t.builtin?'内置':'已安装';
    $('#openConfig').hidden=!available(t);
    for(const button of [$('#openConfig'),$('#projectConfig')]){
      button.classList.toggle('configDirty',dirty);
      button.title=dirty?'继续编辑未保存的工程配置':editable?'查看或编辑工程 theme.toml':'查看'+source+'配置（只读）';
      button.setAttribute('aria-label',button.title);
    }
  }

  function message(value='',error=false){
    notice.hidden=!value;
    notice.textContent=value;
    notice.classList.toggle('error',error);
    notice.removeAttribute('title');
    notice.onclick=null;
  }
  const dirty=d=>d.editable&&d.text!==d.original;
  function track(d){
    if(dirty(d))drafts.set(d.id,d);
    else if(drafts.get(d.id)===d)drafts.delete(d.id);
    if(d===current)controls();
  }
  function controls(){
    const d=current;
    if(!d)return;
    const changed=dirty(d);
    status.textContent=changed?'未保存 · 仅写入工程':(d.editable?'工程版 · ':'只读 · ')+'修改于 '+when(d.modified);
    status.title='创建于 '+when(d.created)+'　修改于 '+when(d.modified);
    status.classList.toggle('pending',changed);
    reset.hidden=save.hidden=!d.editable;
    reset.disabled=!changed||!!d.saving;
    const warning=d.editable&&d.parsed===d.text&&d.analysis.descriptionWarning;
    save.disabled=!changed||!!d.saving||!!d.problem||!!warning||!!(d.parsed===d.text&&d.analysis.error);
    if(d.problem)message(d.problem,true);
    else if(warning)message(warning,true);
    else if(d.analysis.error&&d.parsed===d.text){
      const a=d.analysis;
      message((a.row?'第 '+a.row+' 行，第 '+a.column+' 列　':'')+a.error,true);
      if(a.row&&d.tab==='source'){
        notice.title='定位到错误行';
        notice.onclick=()=>goTo(Math.min(a.row,mirror.children.length),a.column);
      }
    }else if(d.conflict&&(d.failedText===d.text||d.conflict.includes('未覆盖')))message(d.conflict,true);
    else message();
  }
  function position(){
    if(!current)return {};
    return {tab:current.tab,query:query.value,hit:index,foldCase,top:input.scrollTop,left:input.scrollLeft,
      cursor:input.selectionStart,end:input.selectionEnd,formTop:form.scrollTop};
  }
  function unmount(){
    ++epoch;++serial;clearTimeout(pending);
    if(current){
      if(dirty(current))current.position=position();
      const t=byId.get(current.key);
      if(t&&t.id===selected)details(t);
    }
    current=null;matches=[];index=-1;painted=[];paintedAnalysis=null;
    page.hidden=true;confirm.hidden=true;
    form.replaceChildren();mirror.replaceChildren();outline.replaceChildren();
    input.classList.remove('composing');
    input.value=query.value='';
  }
  async function mount(next){
    const ticket=++epoch,t=byId.get(next.key),id=idOf(t);
    const meta=canEdit(t)&&metaDrafts.get(id);
    const origin=canEdit(t)?'工程':t.builtin?'内置':'已安装';
    $('#readKind').textContent=titleOf(t)+' · '+origin+' TOML';
    $('#readKind').title=(canEdit(t)?t.project.path+'/':'')+'theme.toml';
    page.hidden=false;form.hidden=true;$('#cfgSource').hidden=true;$('#cfgTabs').hidden=true;
    save.hidden=reset.hidden=true;status.textContent='';$('#cfgMode').textContent='';
    $('#cfgCopy').disabled=$('#cfgWrap').disabled=true;
    message('正在读取……');
    try{
      const cached=canEdit(t)&&drafts.get(id);
      const source=cached||await send('readThemeConfig',{key:t.id,...(meta?{
        revision:meta.revision,description:meta.description,tags:meta.tags,...termsPayload(meta)}:{})});
      if(ticket!==epoch||!byId.has(next.key))return;
      if(source.editable!==canEdit(t))throw Error('工程状态已变化，请刷新主题库。');
      if(meta){
        if(metaDrafts.get(id)!==meta||meta.saving)throw Error('文案已变化，请重新打开。');
        if(cached)cached.text=withMetadata(cached,meta);
        metaDrafts.delete(id);showMetadata(t);
      }
      const d=current=cached||{...source,key:t.id,id,parsed:source.text};
      const pos={...d.position,...next};
      // Invalid form values and newly merged metadata need the source view first.
      const resumeFonts=d.editable&&pos.tab==='fonts'&&!d.problem&&!meta;
      d.tab='source';d.problem='';
      $('#cfgMode').textContent=d.editable?'':'只读';
      $('#cfgTabs').hidden=!d.editable;
      $('#cfgCopy').disabled=$('#cfgWrap').disabled=false;
      input.readOnly=!d.editable;
      input.value=d.text;query.value=pos.query||'';
      foldCase=pos.foldCase!==false;
      $('#cfgCase').setAttribute('aria-pressed',String(!foldCase));
      $('#cfgSource').hidden=false;
      input.setSelectionRange(pos.cursor||0,pos.end||0);
      track(d);renderOutline();find(false,pos.hit);resize();
      input.scrollTop=pos.top||0;input.scrollLeft=pos.left||0;syncScroll();
      if(resumeFonts)await switchTab('fonts');
      else if(d.parsed!==d.text)later(d);
      if(current===d){
        form.scrollTop=pos.formTop||0;
        if(next.focus!==false)$('#readBack').focus({preventScroll:true});
      }
    }catch(err){
      if(ticket===epoch){message(err.message,true);$('#readBack').focus({preventScroll:true});}
    }
  }
  function updateTabs(){
    for(const b of $$('#cfgTabs button')){
      const on=current?.tab===b.dataset.cfgTab;
      b.classList.toggle('selected',on);b.setAttribute('aria-pressed',String(on));
    }
    $('#cfgWrap').hidden=current?.tab!=='source';
  }
  async function inspect(d){
    clearTimeout(pending);
    if(d.parsed===d.text)return !d.analysis.error;
    const seq=++serial,text=d.text;
    let result;
    try{result=await send('inspectThemeConfig',{text});}
    catch(err){if(d===current&&seq===serial)message(err.message,true);return false;}
    if(d!==current||seq!==serial||text!==d.text)return false;
    d.parsed=text;d.analysis=result;
    controls();renderOutline();
    if(d.tab==='source')paint();
    return !result.error;
  }
  function later(d){
    clearTimeout(pending);++serial;
    pending=setTimeout(()=>inspect(d),240);
  }
  function syncScroll(){
    mirror.scrollTop=input.scrollTop;
    mirror.scrollLeft=input.scrollLeft;
    if(!current||!outline.offsetWidth||outlineFrame)return;
    outlineFrame=requestAnimationFrame(()=>{
      outlineFrame=0;
      if(!current||!outline.offsetWidth)return;
      let lo=0,hi=outline.children.length;
      while(lo<hi){
        const i=(lo+hi)>>1,line=mirror.children[+outline.children[i].dataset.row-1];
        if(line&&line.offsetTop<=input.scrollTop+24)lo=i+1;
        else hi=i;
      }
      const button=outline.children[lo-1],prior=outline.querySelector('.current');
      if(button===prior)return;
      prior?.classList.remove('current');
      button?.classList.add('current');
      if(button)button.scrollIntoView({block:'nearest'});
    });
  }
  let outlineFrame=0;
  function resize(){
    if(!current||!input.clientWidth)return;
    mirror.style.width=input.clientWidth+'px';
    mirror.style.height=input.clientHeight+'px';
    syncScroll();
  }
  new ResizeObserver(resize).observe(input);
  input.onscroll=syncScroll;
  input.oninput=()=>{
    const d=current;
    if(!d?.editable||d.saving)return;
    d.text=input.value;d.problem='';confirm.hidden=true;
    track(d);find(false,index);later(d);
  };
  input.addEventListener('compositionstart',()=>input.classList.add('composing'));
  input.addEventListener('compositionend',()=>input.classList.remove('composing'));
  $('#cfgWrap').onclick=()=>{
    wrap=!wrap;
    input.wrap=wrap?'soft':'off';
    $('#cfgCode').classList.toggle('nowrap',!wrap);
    $('#cfgWrap').setAttribute('aria-pressed',String(wrap));
    resize();
  };
  $('#cfgCopy').onclick=e=>{if(current)reading.copy(current.text,e.currentTarget);};

  function renderOutline(){
    const d=current;
    const tables=d.analysis.tables||[];
    sections.replaceChildren(new Option('跳转到段',''));
    outline.replaceChildren();
    sections.disabled=!tables.length;outline.hidden=!tables.length;
    const counts=new Map(),seen=new Map();
    for(const t of tables)counts.set(t.name,(counts.get(t.name)||0)+1);
    for(const t of tables){
      const n=(seen.get(t.name)||0)+1;
      seen.set(t.name,n);
      const label=t.name+(counts.get(t.name)>1?' · '+n:'');
      sections.add(new Option(label,t.row));
      const jump=document.createElement('button');
      jump.textContent=label;jump.title='第 '+t.row+' 行 · '+label;
      jump.dataset.row=t.row;
      if(t.array)jump.className='cfgArray';
      jump.onclick=()=>goTo(t.row);
      outline.append(jump);
    }
  }
  sections.onchange=()=>{if(sections.value)goTo(+sections.value);};
  function goTo(row,column=1){
    const line=mirror.children[row-1];
    if(!line)return;
    const start=+line.dataset.start+Math.min(line.textContent.length,Math.max(0,column-1));
    input.focus({preventScroll:true});input.setSelectionRange(start,start);
    input.scrollTop=Math.max(0,line.offsetTop-20);input.scrollLeft=0;
    sections.value=String(row);
    if(sections.selectedIndex<0)sections.selectedIndex=0;
    syncScroll();
  }

  // All search coordinates address the raw text, including quotes and punctuation.
  // Segment both sets of intervals so a hit can span several TOML tokens.
  function find(reveal=true,at=0){
    matches=[];index=-1;
    if(!current)return;
    const term=query.value;
    if(term){
      const literal=term.replace(/[.*+?^$(){}|[\]\\]/g,'\\$&');
      const regex=new RegExp(literal,foldCase?'giu':'gu');
      for(const hit of current.text.matchAll(regex))matches.push(hit.index);
      if(matches.length)index=Math.max(0,Math.min(at??0,matches.length-1));
    }
    paint();if(reveal)showHit();
  }
  function showHit(){
    const el=mirror.querySelector('.cfgHit.active');
    if(!el)return;
    const r=el.getBoundingClientRect(),box=input.getBoundingClientRect();
    input.scrollTop+=r.top-box.top-(input.clientHeight-r.height)/2;
    if(!wrap)input.scrollLeft+=r.left-box.left-input.clientWidth/3;
    syncScroll();
  }
  function step(by){
    if(!matches.length)return;
    index=(index+by+matches.length)%matches.length;
    paint();showHit();
  }
  function paint(){
    const d=current,text=d.text;
    updateTabs();
    $('#cfgHits').textContent=query.value?(index+1)+'/'+matches.length:'';
    $('#cfgNext').disabled=$('#cfgPrev').disabled=!matches.length;
    $('#cfgClear').hidden=!query.value;
    const marks=d.analysis.ranges??=(d.analysis.marks||[]).map(([start,len,kind])=>[start,start+len,kind]).sort((a,b)=>a[0]-b[0]);
    const length=query.value.length;
    const lines=text.split('\n');
    const next=[],reuse=!length&&paintedAnalysis===d.analysis;
    let mi=0,hi=0,offset=0;
    for(let row=0;row<lines.length;row++){
      const start=offset,end=start+lines[row].length,previous=painted[row];
      const invalid=d.parsed===text&&d.analysis.row===row+1;
      // Keep unchanged lines while waiting for the next parser result.
      // Search or a fresh parse recalculates the spans but preserves equal DOM.
      let html='';
      if(reuse&&previous?.text===lines[row]){
        html=previous.html;
        offset=end;
      }else if(offset===end)html='<br>';
      while(offset<end){
        while(mi<marks.length&&marks[mi][1]<=offset)mi++;
        while(hi<matches.length&&matches[hi]+length<=offset)hi++;
        const mark=marks[mi],inside=mark&&mark[0]<=offset,hit=hi<matches.length&&matches[hi]<=offset;
        const stop=Math.min(end,mark?(inside?mark[1]:mark[0]):end,hi<matches.length?matches[hi]+(hit?length:0):end);
        let style='',cls=inside?'tok-'+mark[2]:'';
        if(inside&&mark[2]==='string'){
          const value=text.slice(mark[0]+1,mark[1]-1);
          if(/^#[\da-f]{6}([\da-f]{2})?$/i.test(value)||value==='transparent'){
            style=' style="--swatch:'+value+'"';cls+=' cfgSwatch';
          }else if(/^[$][{][^}]+[}]$/.test(value))cls+=' cfgRef';
        }
        if(hit)cls+=' cfgHit'+(hi===index?' active':'');
        const content=esc(text.slice(offset,stop));
        html+=cls?'<span class="'+cls+'"'+style+'>'+content+'</span>':content;
        offset=stop;
      }
      next.push({text:lines[row],start,invalid,html});
      offset++;
    }
    const markup=(line,row)=>'<div data-line="'+(row+1)+'" data-start="'+line.start+'"'+
      (line.invalid?' class="badLine"':'')+'>'+line.html+'</div>';
    const shared=Math.min(painted.length,next.length);
    for(let row=0;row<shared;row++){
      const last=painted[row],line=next[row];
      if(last.html===line.html&&last.start===line.start&&last.invalid===line.invalid)continue;
      const el=mirror.children[row];
      if(last.html!==line.html)el.innerHTML=line.html;
      if(last.start!==line.start)el.dataset.start=line.start;
      if(last.invalid!==line.invalid)el.classList.toggle('badLine',line.invalid);
    }
    while(mirror.childElementCount>next.length)mirror.lastElementChild.remove();
    if(shared<next.length)mirror.insertAdjacentHTML('beforeend',next.slice(shared).map((line,i)=>markup(line,shared+i)).join(''));
    painted=next;
    paintedAnalysis=length?null:d.analysis;
    resize();
  }
  query.oninput=()=>find();
  $('#cfgPrev').onclick=()=>step(-1);
  $('#cfgNext').onclick=()=>step(1);
  $('#cfgClear').onclick=()=>{query.value='';find();query.focus();};
  $('#cfgCase').onclick=e=>{
    foldCase=!foldCase;
    e.currentTarget.setAttribute('aria-pressed',String(!foldCase));find();
  };

  // Form inputs describe local changes to the original value spans. Rebuild
  // from the same snapshot on every keystroke, so edits never shift later spans.
  const roles={text:'候选正文',preedit_bar:'编码',index:'序号',comment:'注释',footer_bar:'页码',mode_label:'模式标签'};
  const roleWords={...roles,vertical:'竖排',horizontal:'横排',selected:'选中',hover:'悬停',comment_above:'上方注释',item:'候选项'};
  const roleName=name=>name.split('.').map(k=>Object.hasOwn(roleWords,k)?roleWords[k]:k).join(' · ');
  const fieldLabel={font_family:'字体',font_weight:'字重',font_size:'字号'};
  const numeric=k=>k==='font_size'||k==='font_weight';
  function quoted(value){
    return JSON.stringify(value).replace(/\u007f/g,'\\u007F');
  }
  function patchFields(base,changes){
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

  // Keep the TOML snapshot intact until the user saves or returns to the editor.
  async function readMetadata(t){
    const d=drafts.get(idOf(t));
    if(!d)return send('projectMeta',{key:t.id});
    const text=d.text;
    const analysis=d.parsed===text?d.analysis:await send('inspectThemeConfig',{text});
    if(d.problem||analysis.error)throw Error('请先在 TOML 中修正草稿错误。');
    const group=analysis.tables.find(g=>g.name==='meta'&&!g.array);
    if(!group||analysis.metadataNeedsSource||['description','tags',...licenseFields].some(k=>group.fields[k]&&group.fields[k].kind!=='String'))
      throw Error('请先在 TOML 中检查 [meta] 段的描述、标签和协议。');
    const packageTarget=await send('packageTarget',{key:t.id});
    const terms=Object.fromEntries(licenseFields.filter(k=>group.fields[k]).map(k=>[k,group.fields[k].value]));
    return {config:d,base:text,group,packageTarget,terms,description:group.fields.description?.value??'',tags:group.fields.tags?.value??''};
  }
  function withMetadata(d,meta){
    if(d!==meta.config||d.text!==meta.base)throw Error('TOML 草稿已变化，请取消后重新编辑。');
    const changes=[];
    if(meta.description!==meta.originalDescription)
      changes.push({group:meta.group,k:'description',literal:quoted(meta.description)});
    if(meta.tags!==meta.originalTags){
      const tags=meta.tags.split(/[,，、]/).map(v=>v.trim()).filter(Boolean);
      if(tags.length>5||tags.length!==new Set(tags).size)throw Error('最多 5 个标签，不能重复。');
      changes.push({group:meta.group,k:'tags',literal:quoted(tags.join(','))});
    }
    if(termsPayload(meta).terms){
      for(const k of licenseFields){
        const value=meta.terms[k];
        if(value?value!==meta.originalTerms[k]:meta.group.fields[k])
          changes.push({group:meta.group,k,literal:value?quoted(value):null});
      }
    }
    return patchFields(d.text,changes);
  }
  async function saveMetadata(key,meta){
    const d=meta.config,packageStamp=meta.sync?meta.packageTarget.stamp:undefined;
    if(!d)return send('saveProjectMeta',{key,revision:meta.revision,description:meta.description,tags:meta.tags,...termsPayload(meta),packageStamp});
    const text=withMetadata(drafts.get(d.id),meta);
    const result=await send('saveThemeConfig',{key,source:d.source,revision:d.revision,text,packageStamp});
    drafts.delete(d.id);
    return result;
  }

  function setForm(d){
    const tables=d.analysis.tables;
    const simple=name=>tables.find(t=>t.name===name&&!t.array)||{name,fields:{}};
    const groups=[simple('behavior'),...Object.keys(roles).map(simple),
      ...tables.filter(t=>!(Object.hasOwn(roles,t.name)||t.name==='behavior')&&
        Object.keys(t.fields).some(k=>k.startsWith('font_')))];
    const controls=[];
    function field(group,k,caption,placeholder='继承'){
      const info=group.fields[k],num=numeric(k),title=caption+fieldLabel[k];
      const value=String(info?.value??'');
      const disabled=info&&(num?info.kind!=='Integer':info.kind!=='String');
      const id='cfgField'+controls.length;
      controls.push({group,k,id,value});
      const attr=' id="'+id+'" aria-label="'+esc(title)+'" data-field="'+k+'" placeholder="'+esc(placeholder)+'"'+
        (disabled?' disabled title="特殊写法，请在原文中编辑"':'');
      return '<input type="text" autocomplete="off" '+(num?'inputmode="numeric" ':'list="cfgFamilies" ')+attr+' value="'+esc(value)+'">';
    }
    let html='<div class="cfgCommon"><label>基础字号'+field(groups[0],'font_size','基础','默认')+'</label>'+
      '<div><label for="cfgFamily">统一字体</label><div><input id="cfgFamily" list="cfgFamilies" autocomplete="off" placeholder="选择或输入字族"><button id="cfgAll" class="secondary" disabled>应用到各部件</button></div></div></div>'+
      '<p>统一字体只改变字族，保留各部件的字重和字号。字号填相对基础字号的偏移量，例如 −4 表示小 4 号。</p>'+
      '<datalist id="cfgFamilies"></datalist><div class="cfgRoles"><div class="cfgHead"><span>部件</span><span>字体</span><span>字重</span><span>字号</span></div>';
    for(const g of groups.slice(1)){
      const label=roleName(g.name);
      html+='<div class="cfgRole"><button id="cfgRole'+controls.length+'" '+(g.row?'data-line="'+g.row+'" title="'+esc(g.name)+' · 查看第 '+g.row+' 行"':'disabled')+'>'+esc(label)+'</button>'+
        field(g,'font_family',label)+field(g,'font_weight',label)+field(g,'font_size',label)+'</div>';
    }
    html+='</div><div id="cfgSample">春风又绿江南岸　Aa 123</div><small id="cfgSampleName"></small>';
    form.innerHTML=html;form.scrollTop=0;
    const base=d.text;
    function patch(){
      confirm.hidden=true;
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
        changes.push({group,k,literal:num?next:quoted(next)});
      }
      d.text=patchFields(base,changes);d.problem=problem;
      track(d);sample();
    }
    function sample(el=document.activeElement){
      const row=el?.closest('.cfgRole')||form.querySelector('.cfgRole');
      const family=el?.id==='cfgFamily'?el:row.querySelector('[data-field=font_family]');
      const name=family.value.trim(),sample=$('#cfgSample');
      const weight=+row.querySelector('[data-field=font_weight]').value||400;
      const size=(+$('#cfgField0').value||27)+Number(row.querySelector('[data-field=font_size]').value||0);
      const renderName=Object.hasOwn(renderNames,name)?renderNames[name]:name;
      sample.style.fontFamily=renderName?CSS.escape(renderName):'';
      sample.style.fontWeight=String(Math.min(Math.max(1,weight),1000));
      sample.style.fontSize=Math.min(72,Math.max(8,Number.isFinite(size)?size:27))+'px';
      const label=family===el&&el.id==='cfgFamily'?'统一字体':row.querySelector('button').textContent;
      $('#cfgSampleName').textContent=label+'示例 · '+(name||'未指定字族')+
        (name&&fontNames&&!Object.hasOwn(renderNames,name)&&!fontNames.includes(name)?'（本机未识别，可能显示替代字体）':'');
    }
    for(const c of controls){
      const el=$('#'+c.id);
      el.value=c.value;
      el.oninput=patch;
      el.onfocus=()=>sample(el);
    }
    sample();
    for(const b of form.querySelectorAll('[data-line]'))b.onclick=async()=>{
      if(await switchTab('source'))goTo(+b.dataset.line);
    };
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

  async function switchTab(tab){
    const d=current;
    if(!d||d.saving)return false;
    if(tab===d.tab)return true;
    if(tab!=='source'){
      if(!d.editable||d.problem||!await inspect(d)||d!==current)return false;
      d.tab=tab;form.hidden=false;$('#cfgSource').hidden=true;
      setForm(d);
    }else{
      d.tab='source';d.problem='';
      form.replaceChildren();form.hidden=true;$('#cfgSource').hidden=false;
      if(input.value!==d.text)input.value=d.text;
      find(false,index);
      if(d.parsed!==d.text)await inspect(d);
    }
    updateTabs();return current===d;
  }
  for(const button of $$('#cfgTabs button'))button.onclick=()=>switchTab(button.dataset.cfgTab);

  function reload(resetOnly=false){
    const d=current;
    if(d?.saving)return;
    const perform=()=>{
      const state=reading.snapshot();
      if(!state?.config)return;
      if(d)drafts.delete(d.id);
      if(d&&resetOnly){
        d.text=d.original;d.problem='';d.conflict='';
        d.position=null;
        if(d.parsed!==d.text){d.parsed=null;d.analysis={};}
        input.value=d.text;d.tab='source';
        form.hidden=true;$('#cfgSource').hidden=false;form.replaceChildren();
        track(d);find(false,index);inspect(d);input.focus();
      }else reading.display(state);
    };
    if(!d||!dirty(d))return perform();
    confirm.hidden=false;
    confirm.querySelector('span').textContent=resetOnly?'放弃本次修改？':'放弃修改并重新读取？';
    $('#cfgDiscard').onclick=()=>{confirm.hidden=true;perform();};
    $('#cfgKeep').focus();
  }
  $('#cfgKeep').onclick=()=>{confirm.hidden=true;};
  $('#cfgReload').onclick=()=>reload();
  reset.onclick=()=>reload(true);
  save.onclick=()=>run(async()=>{
    const d=current;
    if(!d||!dirty(d)||d.saving||d.problem)return;
    let previous=document.activeElement;
    confirm.hidden=true;d.saving=true;page.inert=true;controls();
    try{
      if(!await inspect(d)||current!==d||d.analysis.descriptionWarning)return;
      const result=await send('saveThemeConfig',{key:d.key,source:d.source,revision:d.revision,text:d.text});
      drafts.delete(d.id);
      d.original=d.text;d.conflict='';d.failedText=null;
      if(current===d&&d.tab==='fonts'){
        // Rebase field spans and section links on the saved text, including newly inserted rows.
        const top=form.scrollTop,family=$('#cfgFamily').value;
        const field=form.contains(previous)&&previous.id;
        const selection=field&&previous instanceof HTMLInputElement?
          [previous.selectionStart,previous.selectionEnd,previous.selectionDirection]:null;
        setForm(d);
        $('#cfgFamily').value=family;$('#cfgAll').disabled=!family.trim();
        if(field){
          previous=document.getElementById(field);
          if(selection)previous?.setSelectionRange(...selection);
        }
        form.scrollTop=top;
      }
      if(result.changed){
        d.revision=result.revision;d.modified=result.modified;d.created=result.created;
        controls();
        try{await scan(false,d.key);}
        catch(err){toast('已保存，刷新失败。'+err.message,true);return;}
        toast(result.cacheWarning?'工程已保存，预览缓存清理失败，请手动刷新。':'工程已保存并备份，安装版和成品包未变。',!!result.cacheWarning);
      }else toast('工程内容没有变化。');
    }catch(err){
      if(current===d){d.conflict=err.message;d.failedText=d.text;message(err.message,true);}
      else toast(err.message,true);
    }finally{
      page.inert=false;d.saving=false;
      if(current===d){
        controls();
        if(page.contains(previous)&&!previous.disabled&&document.activeElement===document.body)
          previous.focus({preventScroll:true});
      }
    }
  });
  function key(e){
    const d=current;
    if(e.key==='Escape'){
      if(!confirm.hidden){e.preventDefault();$('#cfgKeep').click();return true;}
      if(query.value&&!$('#cfgSource').hidden){
        e.preventDefault();
        const start=matches[index],len=query.value.length;
        query.value='';find(false);
        if(e.target!==input){
          input.focus({preventScroll:true});
          if(start!==undefined)input.setSelectionRange(start,start+len);
        }
        return true;
      }
      return false;
    }
    if(e.key==='F5'){e.preventDefault();if(!e.repeat)reload();return true;}
    if(!d)return page.contains(e.target);
    if(e.ctrlKey&&!e.altKey&&e.key.toLowerCase()==='s'){
      e.preventDefault();if(!e.repeat&&d.editable)save.click();return true;
    }
    if(shortcutAction(e)==='search'||(e.ctrlKey&&!e.altKey&&e.key.toLowerCase()==='f')){
      e.preventDefault();
      const selected=e.target===input?input.value.slice(input.selectionStart,input.selectionEnd):'';
      if(!e.repeat)switchTab('source').then(ok=>{
        if(!ok||current!==d)return;
        if(selected&&!selected.includes('\n')){query.value=selected;find();}
        query.focus();query.select();
      });
      return true;
    }
    if(d.tab==='source'&&(e.key==='F3'||(e.target===query&&e.key==='Enter'))){
      e.preventDefault();if(!query.value)query.focus();else step(e.shiftKey?-1:1);return true;
    }
    return page.contains(e.target)||e.key==='ArrowLeft'||e.key==='ArrowRight';
  }
  return {available,hasDraft,readMetadata,saveMetadata,details,mount,unmount,position,key,resize,
    get draftCount(){return drafts.size;},get draftKeys(){return drafts.keys();},discardDraft:id=>drafts.delete(id)};
}
