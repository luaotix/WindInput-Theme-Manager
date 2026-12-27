import { esc } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { editorDraft } from './editor-drafts.js';
import { createLatestAsync } from './latest-async.js';
import { initPhraseExpression, phraseExpressionHtml, phraseSize } from './phrase-expression.js';
import { readThemePage } from './theme-counts.js';
import { bindLibrary, libraryField, libraryName } from './phrase-library.js';

function groupPlanPaths(links,pathLabels){
  const candidates=links.filter(l=>l.pathState);
  const groups=new Map();
  for(const link of candidates){
    const key=link.program.toLowerCase();
    if(!groups.has(key))groups.set(key,[]);
    groups.get(key).push(link);
  }
  const sets=[...groups.values()].sort((a,b)=>Number(b[0].pathState==='missing')-Number(a[0].pathState==='missing'));
  const counts=Object.keys(pathLabels).map(s=>[s,candidates.filter(l=>l.pathState===s).length])
    .filter(([,n])=>n).map(([s,n])=>pathLabels[s]+' '+n+' 条').join('，');
  return {sets,counts};
}

// 方案页共用一次短语读取结果。路径修复后只刷新当前方案的关联，不重建表单。
export function createPlanLinks({rows,detail,create,paths,currentPlan,perform}){
  const layout=rows.closest('.pmLayout');
  const pathLabels={missing:'未找到原程序',exists:'原文件仍在',unknown:'无法确认原路径'};
  let links=[],libraries=[],linkError='',refreshLinks;

  async function readLinks(result=null){
    links=[];linkError='';
    let program='';
    try{({items:links,libraries,program}=await readThemePage('planLinks'));}catch(e){linkError='清风短语暂不可用。'+e.message;}
    if(rows.isConnected)showPaths(program,result);
  }
  function showPaths(program,result){
    const {sets,counts}=groupPlanPaths(links,pathLabels);
    const active=currentPlan();
    layout.hidden=false;create.hidden=!!active&&!active.id;
    paths.hidden=!sets.length&&!result;
    paths.replaceChildren();
    if(paths.hidden)return;
    paths.innerHTML=`<div id="pathResult" role="status" hidden></div>
      ${!sets.length?'':`<div class="pathBar"><strong>关联短语 · ${counts}</strong>
        <button id="pathDetails" aria-expanded="false" aria-controls="pathGroups">查看详情</button>
        <button class="primary" id="pathApply"></button></div>
      <div id="pathGroups" hidden>
        <div class="pathTarget"><strong>更新为当前程序</strong><div>${esc(program)}</div></div>
        <p>按原路径选择要更新的短语。只替换程序路径，保留名称、编码、方案和本轮进度。</p>
        ${sets.map(([first,...rest],i)=>`<label class="pathGroup">
          <input type="checkbox" value="${i}" ${first.pathState==='missing'?'checked':''}>
          <span><strong>${pathLabels[first.pathState]} · ${rest.length+1} 条</strong>
            <span>${esc(first.program)}</span>
            <span class="pathCodes">${[first,...rest].map(l=>`<span><b>${esc(l.code)}</b>　${esc(l.name)} · ${esc(libraryName(l.library))}${l.enabled?'':' · 已停用'}</span>`).join('')}</span>
          </span></label>`).join('')}
      </div>`}`;
    const message=paths.querySelector('#pathResult');
    if(result){
      message.hidden=false;
      const issues=[...result.errors,linkError].filter(Boolean);
      message.classList.toggle('error',!!issues.length);
      const summary=result.backupDir?'已更新 '+result.updated+' 条'+(result.errors.length?'，未确认 '+result.errors.length+' 条':'')+'。备份位置　'+result.backupDir:'';
      message.textContent=[summary,...issues].filter(Boolean).join('\n');
    }
    if(!sets.length)return;
    const toggle=paths.querySelector('#pathDetails'),panel=paths.querySelector('#pathGroups'),apply=paths.querySelector('#pathApply');
    const selection=()=>[...panel.querySelectorAll('input:checked')].flatMap(el=>sets[+el.value]);
    function update(){
      const selected=selection();
      apply.disabled=!selected.length;
      apply.hidden=panel.hidden&&!selected.length;
      apply.textContent=selected.length?'备份并'+(selected.every(l=>l.pathState==='missing')?'修复':'更新')+' '+selected.length+' 条':'请选择路径';
      apply.title='更新为 '+program;
      toggle.textContent=panel.hidden?(selected.length?'查看详情':'选择路径'):'返回方案';
    }
    toggle.onclick=()=>{
      panel.hidden=!panel.hidden;
      if(!panel.hidden)overlayStack.confirm(panel,toggle,toggle);
      else overlayStack.close(panel,true);
      layout.hidden=!panel.hidden;
      create.hidden=layout.hidden||!currentPlan()?.id;
      toggle.setAttribute('aria-expanded',String(!panel.hidden));
      if(panel.hidden)for(const input of panel.querySelectorAll('input'))input.checked=input.defaultChecked;
      update();
    };
    panel.onchange=update;update();
    apply.onclick=()=>perform(async()=>{
      const ids=selection().map(l=>l.id);
      if(!ids.length)return;
      apply.textContent='正在核对并备份……';
      let outcome;
      try{outcome=await send('repairPlanPaths',{ids});}
      catch(e){outcome={errors:[e.message]};}
      await readLinks(outcome);
      refreshLinks?.();
    });
  }

  function attach(p,{changed,status},resumeDraft){
    const editor=detail.querySelector('#planLinkEditor'),linkFooter=detail.querySelector('#planLinkFooter');
    const linkList=detail.querySelector('#planLinks'),addLink=detail.querySelector('#planAddLink');
    const linkNote=detail.querySelector('#planLinkNote'),actions=detail.querySelector('#pmActions');
    function showLinks(message=''){
      const list=links.filter(l=>l.planId===p.id);
      linkList.innerHTML=list.map((l,i)=>`<div class="planLinkRow" data-index="${i}">
        <b class="truncate" title="${esc(l.code)}">${esc(l.code)}</b>
        <div class="planLinkTitle">${esc(l.name)} · ${esc(libraryName(l.library))}${l.enabled?'':' · 已停用'}${l.outdated?' · '+(pathLabels[l.pathState]||'指向其他路径'):''}</div>
        ${l.readOnly?'<small>只读</small>':'<button data-edit>编辑</button><button data-delete>删除</button>'}
      </div>`).join('');
      linkList.onclick=e=>{
        const btn=e.target.closest('button');
        if(btn)manageLink(list[+btn.parentElement.dataset.index],btn.hasAttribute('data-delete'));
      };
      linkNote.textContent=linkError||message||(p.broken?'方案失效期间，已有短语不会执行切换。修复并保存后继续使用原短语。':list.length?'在清风中选中关联短语时，WTM 会临时启动，按方案切换主题后自动退出。':'添加短语后，输入编码就能在清风中调用这个方案，无需一直开着 WTM。');
      addLink.disabled=!!linkError||!!p.broken;
    }
    function linkMode(on){
      editor.hidden=linkFooter.hidden=!on;
      addLink.hidden=linkList.hidden=linkNote.hidden=status.hidden=actions.hidden=on;
    }
    function manageLink(row,remove=false){
      const editing=!!row;
      linkMode(true);
      editor.innerHTML=remove?`<strong>删除「${esc(libraryName(row.library))}」中的短语「${esc(row.name)}」（${esc(row.code)}）？</strong>`:
        `<div class="phraseFields">
          <label>短语名称<input id="planLinkName" maxlength="64" value="${esc(row?.name??p.name)}"></label>
          <label>编码<input id="planCode" placeholder="如 wtmss" maxlength="64" spellcheck="false" value="${esc(row?.code)}"></label>
          ${editing?`<label>权重<input type="number" id="planWeight" value="${row.weight}"></label>
          <label>顺序<input type="number" id="planPosition" value="${row.position}"></label>`:''}
        </div>${libraryField('planLibrary')}<p class="phraseHint">短语名称显示在清风候选窗里，可以和方案名称不同。</p>
        ${editing?`<label class="phRemember"><input type="checkbox" id="planEnabled" ${row.enabled?'checked':''}>在清风中启用</label>`+phraseExpressionHtml(true):''}`;
      linkFooter.innerHTML=`<p id="planLinkStatus" class="phraseHint" role="status"></p>
        <div class="actions"><button class="secondary" id="planLinkCancel">取消</button>
          <button id="planLink" class="${remove?'danger':'primary'}">${remove?'备份并删除':editing?'备份并保存':'确认新增'}</button></div>`;
      const cancel=linkFooter.querySelector('#planLinkCancel'),confirm=linkFooter.querySelector('#planLink');
      const feedback=linkFooter.querySelector('#planLinkStatus');
      const release=overlayStack.push({
        element:cancel,
        locksBehind:[paths,...detail.querySelectorAll('#planForm .planFields,#planForm>.phRemember,.planTags,.planPreview,#planConditions,#planDraw,#planRun,#planRefs')],
        onEscape:()=>editorDraft.navigate(saved=>{if(!saved)cancel.click();},'结束编辑前')
      });
      const query=selector=>editor.querySelector(selector);
      const title=query('#planLinkName'),code=query('#planCode'),expression=editing&&!remove?initPhraseExpression(editor):null;
      const library=query('#planLibrary');
      const validation=createLatestAsync(confirm,180);
      let token=null,same=false;
      function close(message){
        validation.cancel();
        release();resumeDraft();
        linkMode(false);editor.replaceChildren();linkFooter.replaceChildren();showLinks(message);
        addLink.focus({preventScroll:true});
      }
      cancel.onclick=()=>close();
      async function validate(current=validation.begin()){
        token=null;same=false;confirm.disabled=true;feedback.classList.remove('error');
        if(remove){
          feedback.textContent='只删除这条短语，方案、其他关联和本轮进度均保留。';
          confirm.disabled=false;return;
        }
        const name=title.value,trigger=code.value.trim();
        if(!name.trim()||!trigger){
          feedback.textContent=!name.trim()?'请填写短语名称。':'请输入触发编码。';
          if(expression)expression();
          return;
        }
        if(!editing){
          const valid=/^[a-zA-Z]{1,64}$/.test(trigger);
          feedback.textContent=valid?'将在清风中新增「'+name+'」，关联方案「'+p.name+'」。':'编码请填写 1 至 64 个英文字母。';
          confirm.disabled=!valid;
          return;
        }
        try{
          const result=await send('previewPhraseEdit',{id:row.id,mode:'plan',keys:[],name,code:trigger,library:library.value,
            enabled:query('#planEnabled').checked,weight:query('#planWeight').valueAsNumber,position:query('#planPosition').valueAsNumber});
          if(!current())return;
          expression(result.text,'plan');
          token=result.token;confirm.disabled=same=result.same;
          feedback.textContent=phraseSize(result.text)+' · '+(trigger!==row.code||library.value!==row.library?'先写入并核对新条目，再移除旧短语。':'修改短语不会改变方案名称或本轮进度。');
        }catch(e){
          if(!current())return;
          expression();feedback.classList.add('error');feedback.textContent=e.message;
        }
      }
      function changedLink(){
        if(!editing)return validate();
        token=null;same=false;confirm.disabled=true;
        validation.schedule(validate);
      }
      confirm.onclick=()=>perform(async()=>{
        if(remove)await send('deleteThemePhrase',{id:row.id});
        else if(editing){
          if(!token||confirm.disabled)return;
          const current=token;
          token=null;confirm.disabled=true;
          await send('savePhraseEdit',{token:current});
        }
        else await send('linkPlan',{id:p.id,revision:p.revision,name:title.value,code:code.value.trim(),library:library.value});
        await readLinks();
        close(remove?'已备份并删除短语，方案已保留。':editing?'已备份并更新短语。':'已新增关联短语。');
      });
      if(!remove){
        bindLibrary(library,libraries,row?.library,changedLink);
        for(const input of editor.querySelectorAll('input'))input.oninput=changedLink;
        const content=()=>JSON.stringify([...editor.querySelectorAll('input,select')].map(el=>el.type==='checkbox'?el.checked:el.value));
        const original=content();
        editorDraft.activate({label:'关联短语',button:confirm,focus:code,changed:()=>!same&&content()!==original});
      }
      validate();
      (remove?cancel:editing?title:code).focus({preventScroll:true});
      editor.closest('.planBinding').scrollIntoView({block:'nearest'});
    }
    addLink.onclick=()=>manageLink(null);
    function syncButton(dirty){
      addLink.disabled=!!linkError||dirty||!!p.broken;
    }
    function lock(dirty){
      syncButton(dirty);
      linkList.inert=dirty;
    }
    refreshLinks=()=>{showLinks();syncButton(changed());};
    showLinks();
    return {lock,syncButton,get editing(){return !editor.hidden;}};
  }
  return {read:readLinks,attach,refresh(){refreshLinks?.();}};
}
