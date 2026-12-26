import { $, esc, icon, phrasePage, toast } from './dom.js';
import { overlayStack } from './overlays.js';
import { send } from './host.js';
import { busy, run } from './tasks.js';
import { data } from './library-state.js';
import { editorDraft } from './editor-drafts.js';
import { scan } from './library-refresh.js';
import { bindPhraseWidth, enterPhrasePage, phraseHeading } from './phrases.js';
import { isCombo, planTitle, selectionNames, setPlanCatalog, sourceLabel } from './plan-catalog.js';
import { bindPlanFields } from './plan-editor.js';
import { createPlanLinks } from './plan-links.js';
import { createPlanPreview } from './plan-preview.js';

export function openThemePlans(fromGroup=null){
  enterPhrasePage('themePlans');
  const scopes=data.settings.themeSources;
  const modes={round:'单轮随机',random:'普通随机',cycle:'顺序轮换'};
  phrasePage.innerHTML=`
    ${phraseHeading({
      plan:true,
      lead:'按规则选主题，或组合多套方案',
      example:'例如，让浅色和深色分组轮流出场，每组内单轮随机。关联短语后，关闭 WTM 也能切换。'
    })}
    <section id="planPaths" hidden aria-label="关联短语路径"></section>
    <div class="pmLayout"><section class="pmIndex" aria-label="方案列表">
      <div class="phTools"><label>${icon('search')}<input type="search" id="pmSearch" placeholder="搜索方案" aria-label="搜索方案"></label></div>
      <div id="pmRows"></div>
      <div id="pmSplit" role="separator" tabindex="0" aria-orientation="vertical" aria-label="方案列表宽度" aria-controls="pmRows pmDetail" title="拖动调整列表宽度，双击恢复自动宽度"></div>
    </section><section id="pmDetail" aria-label="主题方案详情"></section></div>`;
  bindPhraseWidth();
  const rows=$('#pmRows'),detail=$('#pmDetail'),search=$('#pmSearch'),create=$('#planNew');
  let items=[],active=null;
  let snapshotError='',snapshotRequest=0;
  setPlanCatalog(null);
  const paths=$('#planPaths');
  const links=createPlanLinks({rows,detail,create,paths,currentPlan:()=>active,perform});
  const snapshot={
    sync:syncPlans,render,
    get items(){return items;},
    get error(){return snapshotError;}
  };
  function render(){
    const term=search.value.trim().toLowerCase();
    const matches=items.filter(p=>p.name.toLowerCase().includes(term));
    $('#pmTotal').textContent=items.length+' 个';
    function section(conditional){
      const group=matches.filter(p=>isCombo(p)===conditional);
      if(!group.length)return '';
      return `<section class="planGroup ${conditional?'conditionalList':''}">
        <h2>${icon(conditional?'time':'shuffle')}${conditional?'组合方案':'普通方案'}<span>${group.length}</span></h2>
        ${group.map(p=>`<button class="pmRow ${p.broken?'isBroken':''}" aria-pressed="${p.id===active?.id}" data-id="${p.id}">
          <strong class="truncate" title="${esc(p.name)}">${p.broken?'<em>已失效</em>':''}${esc(p.name)}</strong>
          ${conditional?`<small>${p.rules.length} ${p.mode==='conditional'?'条条件':'个目标'}</small><small>${p.broken?'暂停执行，请修复':p.targetWarning?'需检查':selectionNames[p.pick||'time']+' · '+p.depth+' 层'}</small>`:
            `<small>${p.keys.length} 款</small><small>${esc(sourceLabel(scopes,p.scope))}<span class="planMode">${modes[p.mode]}</span></small>
            <small>${p.error?'需检查':p.referencedBy?.length?'被引用 '+p.referencedBy.length:''}</small>`}</button>`).join('')}
      </section>`;
    }
    rows.innerHTML=section(true)+section(false)||
      '<p class="phraseHint">'+(items.length?'没有匹配的方案。':'还没有保存的方案。')+'</p>';
  }
  async function perform(task,options){
    if(busy)return false;
    let completed=false;
    await run(async()=>{
      const unlock=overlayStack.lock(phrasePage);
      try{await task();completed=true;}
      catch(e){
        if(!rows.isConnected)return;
        const status=detail.querySelector('#planLinkStatus')||detail.querySelector('#phStatus')||detail;
        status.textContent=e.message;status.classList.add('error');
      }finally{unlock();}
    },options);
    return completed;
  }
  async function syncPlans(){
    const i=++snapshotRequest;
    try{
      const snapshot=await send('planSnapshot');
      if(i!==snapshotRequest||!rows.isConnected)return;
      setPlanCatalog(snapshot.items);
      items=snapshot.plans;snapshotError='';
    }catch(e){
      if(i!==snapshotRequest||!rows.isConnected)return;
      const fallback=await send('listThemePlans');
      if(i!==snapshotRequest||!rows.isConnected)return;
      snapshotError='试算未更新 · '+e.message;
      items=fallback;
    }
    return i;
  }
  async function load(id,seed=null){
    const request=await syncPlans();
    if(!request)return;
    await links.read();
    if(request!==snapshotRequest||!rows.isConnected)return;
    if(seed){
      const base=(seed.name.trim()||'分组方案').slice(0,64).replace(/[\uD800-\uDBFF]$/,'');
      let name=base;
      for(let i=2;items.some(item=>item.name.toLowerCase()===name.toLowerCase());i++){
        const suffix=' · '+i;
        name=base.slice(0,64-suffix.length).replace(/[\uD800-\uDBFF]$/,'')+suffix;
      }
      edit({...seed,name,id:'',scope:'group',tags:[],keys:[],fromGroup:true});
      $('#planName').focus();
    }else edit(items.find(p=>p.id===id)||items.find(isCombo)||items[0]);
  }
  function edit(plan){
    detail.classList.remove('error');
    create.hidden=false;
    active=plan||{id:'',name:'',scope:'all',value:'',tags:[],mode:'round',keys:[]};
    render();
    create.disabled=!active.id;
    const p=active,parents=p.referencedBy||[];
    const form=bindPlanFields(detail,p,()=>items,{scopes,modes},options=>preview(options));
    // Replacing the editor also ends any old removal or link confirmation.
    overlayStack.prune();
    const {name,save,execute,draft,refreshActivity,syncPlanOptions}=form;
    for(const button of detail.querySelectorAll('#planRefs button'))button.onclick=()=>{
      search.value='';edit(items.find(item=>item.id===button.dataset.ref));
      rows.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
    };
    const binding=links.attach(p,form,()=>editorDraft.activate(planDraft));
    const preview=createPlanPreview(detail,p,form,binding,snapshot);
    save.onclick=()=>perform(async()=>{
      const saved=await send('savePlan',draft());search.value='';
      await load(saved.id);toast('已保存主题方案');
    });
    execute.onclick=()=>perform(async()=>{
      let key;
      try{key=await send('executePlan',{id:p.id});}
      catch(e){await refreshActivity();throw e;}
      if(key?.skipped){
        await refreshActivity();
        preview({refreshSnapshot:true});
        toast(key.skipped);return;
      }
      await scan();
      // Refresh the saved progress without replacing the editor and its simulated time.
      const request=++snapshotRequest,updated=await send('listThemePlans');
      if(request!==snapshotRequest||!rows.isConnected||!save.isConnected)return;
      items=updated;
      setPlanCatalog(data.items);
      syncPlanOptions();
      snapshotError=data.error||'';
      render();
      await refreshActivity();
      preview();
      toast('当前主题 · '+planTitle(key));
    });
    $('#planCancel').onclick=()=>edit(items.find(item=>item.id===p.id)||items[0]);
    detail.syncPlan=async(manual=false)=>{
      await refreshActivity();
      if(!save.isConnected||binding.editing||!$('#planRemove').hidden)return;
      if(manual){
        await links.read();
        links.refresh();
      }
      preview({refreshSnapshot:true});
    };
    const removal=detail.querySelector('#planRemove'),keep=removal.querySelector('#planKeep');
    function remove(on){
      detail.querySelector('#pmActions').hidden=on;
      removal.hidden=!on;
      if(on)overlayStack.confirm(removal,keep,detail.querySelector('#pmDelete'),[paths,detail.querySelector('#planForm')]);
      else overlayStack.close(removal,true);
    }
    detail.querySelector('#pmDelete').onclick=()=>remove(true);
    keep.onclick=()=>remove(false);
    removal.querySelector('#planDelete').onclick=()=>perform(async()=>{
      remove(false);
      await send('deletePlan',{id:p.id,revision:p.revision,confirmed:parents.map(r=>r.id+':'+r.revision)});
      await load(parents[0]?.id);
    });
    form.start();
    const original=JSON.stringify(draft());
    const planDraft={label:'主题方案',button:save,focus:name,
      changed:()=>!!p.fromGroup||JSON.stringify(draft())!==original};
    editorDraft.activate(planDraft);
  }
  search.oninput=render;
  rows.onclick=e=>{
    const id=e.target.closest('.pmRow')?.dataset.id;
    if(id&&id!==active?.id)editorDraft.navigate(()=>{
      const next=items.find(p=>p.id===id);
      if(next)edit(next);
      else toast('此方案已被删除，请重新选择。',true);
    });
  };
  create.onclick=()=>editorDraft.navigate(()=>{edit();$('#planName').focus();},'新增前');
  $('#pmRefresh').onclick=()=>perform(()=>detail.syncPlan?detail.syncPlan(true):load(null,fromGroup),{readOnly:true});
  perform(()=>load(null,fromGroup),{readOnly:true});
}
