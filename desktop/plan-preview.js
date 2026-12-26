import { esc } from './dom.js';
import { send } from './host.js';
import { createLatestAsync } from './latest-async.js';
import { isCombo, planTitle } from './plan-catalog.js';
import { roundNote } from './plan-draw.js';

export function createPlanPreview(detail,p,form,binding,snapshot){
  const query=selector=>detail.querySelector(selector);
  const {draft,changed,probe,save,execute,reset,status,syncPlanOptions}=form;
  const existing=!!p.id;
  const notes={round:'WTM 会记住本轮用过的主题，下次从还没用过的主题中随机选一款。',random:'每次都从当前主题以外的主题中抽取，之前用过的也可能再次抽中。',cycle:'按下方顺序依次切换，最后一款用完后从头开始。'};

  function checkRevision(dirty){
    if(snapshot.error)throw Error(snapshot.error);
    if(!existing)return;
    const fresh=snapshot.items.find(r=>r.id===p.id);
    if(!fresh||fresh.revision!==p.revision){
      binding.lock(true);
      throw Error('已保存的方案发生变化。草稿仍在，点「还原」载入最新方案。');
    }
    if(fresh.broken!==p.broken){
      p.broken=fresh.broken;
      const title=query('.pmTitle h2');
      title.innerHTML=(p.broken?'<em>已失效</em>':'')+esc(p.name);
      query('.planBroken')?.remove();
      if(p.broken)query('#planActivity').insertAdjacentHTML('afterend',`<p class="planBroken" role="alert">${esc(p.broken)} 当前方案和关联短语已暂停执行。请修复后保存。</p>`);
      binding.syncButton(dirty);
    }
  }
  function showBasic(d,dirty,round,result){
    const keys=result.keys,used=result.used||0;
    const progress=query('#planProgress');
    progress.hidden=!round||!keys.length;progress.max=keys.length||1;progress.value=used;
    query('#planTotal').textContent='匹配 '+keys.length+' 款'+(round&&existing&&!dirty?' · 本轮已用 '+used+' 款':'');
    query('#planHint').textContent=result.error||(!keys.length?'暂无匹配，触发时保持当前主题。范围内有已安装主题后会自动纳入。':
      roundNote(result)||(d.scope==='group'&&d.mode==='cycle'?'按分组成员顺序依次切换，最后一款用完后从头开始。':notes[d.mode]));
    query('#planKeys').innerHTML=keys.map(k=>`<span title="${esc(k)}">${esc(planTitle(k))}</span>`).join('');
    save.disabled=!dirty||!d.name||!!result.error;
    execute.disabled=dirty||!keys.length||!!result.error;
  }
  function showCombination(d,dirty,result){
    form.rules.show(result,dirty);
    const problem=result.error||result.broken;
    save.disabled=!dirty||!d.name||!!problem;
    execute.disabled=dirty||!!problem||!!p.broken;
    if(problem&&(dirty||problem!==p.broken)){status.textContent=problem;status.classList.add('error');}
    else if(p.broken&&dirty&&!problem)status.textContent='引用已修复，保存后即可恢复执行。';
  }
  const validation=createLatestAsync(save,100);
  return function preview({refreshSnapshot=false,samples=0}={}){
    const d=draft(),dirty=changed(),round=d.mode==='round';
    const drawOptions=probe.start(samples);
    save.disabled=true;execute.disabled=true;
    status.classList.remove('error');
    status.textContent=!existing?'保存后可以直接执行，也可以关联清风短语。':dirty?'保存后可执行或关联短语。':'';
    if(!isCombo(d))query('.planTags summary span').textContent=d.tags.length?' · '+d.tags.join(' + '):' · 不限';
    reset.parentElement.hidden=!existing||!round||p.mode!=='round';
    binding.lock(dirty);
    const refs=query('#planRefs');
    if(refs){
      refs.hidden=dirty;
      for(const btn of refs.querySelectorAll('button'))btn.disabled=dirty;
    }
    validation.schedule(async current=>{
      function show(result){
        if(!current())return;
        probe.show(result,isCombo(d));
        if(isCombo(d))showCombination(d,dirty,result);
        else showBasic(d,dirty,round,result);
      }
      try{
        if(refreshSnapshot||drawOptions.drawCount>0||snapshot.error){
          if(!await snapshot.sync()||!current())return;
          syncPlanOptions();
          snapshot.render();
        }
        checkRevision(dirty);
        show(await send('previewPlan',{...d,name:d.name||'预览',...drawOptions,useSnapshot:true,...(isCombo(d)?form.rules.request():{})}));
      }
      catch(e){show({error:e.message,keys:[]});}
    });
  };
}
