import { $ } from './dom.js';
import { send } from './host.js';

let themeCounts={},countRequest=0;
export function rememberLaunchPhrase(first){
  themeCounts.launch=first&&{code:first.code,enabled:first.enabled,current:first.current,library:first.library,libraryEnabled:first.libraryEnabled};
}
export function renderThemeCounts(counts=themeCounts){
  themeCounts=counts;
  $('#launchSetting')?.refreshSummary?.();
  for(const [id,total,label,unit] of [['themePhrases',counts.phrases,'主题短语','条'],['themePlans',counts.plans,'主题方案','个']]){
    const button=$('#'+id);
    if(!button)continue;
    const warning=id==='themePlans'&&counts.paths>0;
    button.querySelector('small').textContent=total??'—';
    button.classList.toggle('pathNotice',warning);
    button.title=label+' · '+(total==null?'暂未获取数量':total+' '+unit)+
      (warning?' · '+counts.paths+' 条关联短语指向其他程序路径':'');
    button.setAttribute('aria-label',button.title);
  }
}
export async function readThemePage(op){
  const request=++countRequest;
  try{
    const result=await send(op);
    if(request===countRequest)renderThemeCounts(op==='themeCounts'?result:result.counts);
    return result;
  }catch(err){
    // Local plans are still available when WindInput cannot return user phrases.
    let plans=themeCounts.plans;
    try{plans=(await send('listThemePlans')).length;}catch{}
    if(request===countRequest)renderThemeCounts({plans});
    throw err;
  }
}
export function refreshThemeCounts(){
  readThemePage('themeCounts').catch(()=>{}); // Details and retry live on the corresponding page.
}

export { themeCounts };
