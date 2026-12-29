import { $$, esc, icon } from './dom.js';
import { send } from './host.js';
import { planTitle } from './plan-catalog.js';

// Inline condition map and execution history. All decisions come from the core.
export function coverageMap(host,probe,preview){
  host.innerHTML=`<summary>${icon('time')}<strong>条件覆盖图</strong><span></span>${icon('down')}</summary>
    <div class="coverBody">
      <div class="coverHead"><b></b><button class="icon" data-week="-1" aria-label="上一周">${icon('left')}</button>
        <button class="icon" data-week="1" aria-label="下一周">${icon('right')}</button></div>
      <div class="coverPlot"></div><div class="coverKey"></div>
      <div class="coverReadout" role="status"></div><div class="coverNotes"></div>
    </div>`;
  const get=s=>host.querySelector(s),plot=get('.coverPlot'),key=get('.coverKey'),info=get('.coverReadout');
  const colors=['blue','teal','purple','orange','cyan','rose'];
  const tone=n=>n?'var(--mark-'+colors[(n-1)%colors.length]+')':'var(--fallback)';
  const clock=m=>String(Math.floor(m/60)).padStart(2,'0')+':'+String(m%60).padStart(2,'0');
  const span=m=>[Math.floor(m/60)?Math.floor(m/60)+' 小时':'',m%60?m%60+' 分钟':''].filter(Boolean).join(' ');
  let checked='',rest='';
  for(const button of host.querySelectorAll('[data-week]'))button.onclick=()=>{
    const date=new Date(checked.slice(0,10)+'T00:00:00Z');
    date.setUTCDate(date.getUTCDate()+7*Number(button.dataset.week));
    if(date.getUTCFullYear()<1||date.getUTCFullYear()>9999)return;
    probe.value=date.toISOString().slice(0,10)+checked.slice(10);preview({refreshSnapshot:true});
  };
  plot.onmouseover=plot.onfocusin=e=>{if(e.target.dataset.hint) info.textContent=e.target.dataset.hint;};
  plot.onmouseleave=plot.onfocusout=()=>{info.textContent=rest;};
  plot.onclick=e=>{
    const block=e.target.closest('[data-at]');
    if(!block)return;
    probe.value=block.dataset.at;preview({refreshSnapshot:true});
  };
  function paint({coverage,checkedAt}){
    host.hidden=!coverage;
    const rows=$$('#planRules .planRule');
    for(const row of rows) row.querySelector('.coverAlert')?.remove();
    if(!coverage)return;
    checked=checkedAt;
    const {week,notices,free,backup,overlap}=coverage;
    key.classList.toggle('noBackup',!backup);
    const fallback=backup?'备用目标':'保持当前主题';
    const summary=get('summary span');
    summary.textContent=[free?(backup?'备用 ':'空档 ')+span(free):'全时段覆盖',overlap?'重叠 '+span(overlap):'',notices.length?notices.length+' 条提示':''].filter(Boolean).join(' · ');
    summary.classList.toggle('warn',!!notices.length);
    const short=s=>s.slice(5).replace('-','/');
    get('.coverHead b').textContent=week[0].date.slice(0,4)+' 年  '+short(week[0].date)+' – '+short(week.at(-1).date);
    const names=rows.map(row=>{
      const el=row.querySelector('.ruleTarget'),source=row.querySelector('.directValue');
      return source?.value?source.selectedOptions[0].textContent:el.value?el.selectedOptions[0].textContent:'未选目标';
    });
    const label=n=>n?'条件 '+n+' · '+names[n-1]:fallback;
    const min=Number(checked.slice(11,13))*60+Number(checked.slice(14));
    rest='选择色块，按该时段的开始时间试算';
    const used=new Set();
    plot.innerHTML=`<div class="coverAxis"><span>00</span><span>06</span><span>12</span><span>18</span><span>24</span></div>`+
      week.map(({date,parts},i)=>{
        const active=date===checked.slice(0,10);
        const blocks=parts.map(({start,end,matches})=>{
          const n=matches[0]||0,stacked=matches.length>1;
          used.add(n);
          const hint=short(date)+'  '+clock(start)+' – '+clock(end)+'  ·  '+label(n)+(stacked?'（优先于条件 '+matches.slice(1).join('、')+'）':'');
          const selected=active&&min>=start&&min<end;
          if(selected)rest=hint;
          return `<button style="--tone:${tone(n)};width:${(end-start)/14.4}%" class="${stacked?'stacked':''} ${n?'':'vacant'}"
            aria-pressed="${selected}" aria-label="${esc(hint)}" data-hint="${esc(hint)}" data-at="${date}T${clock(start)}">${n&&end-start>=120?n:''}</button>`;
        }).join('');
        return `<span class="coverDay ${active?'active':''}" title="${date}">周${'一二三四五六日'[i]}</span><div class="coverTrack">${blocks}${active?`<i style="left:${min/14.4}%"></i>`:''}</div>`;
      }).join('');
    key.innerHTML=[...used].sort((a,b)=>(a||Infinity)-(b||Infinity)).map(n=>`<span><i style="--tone:${tone(n)}"></i>${esc(label(n))}</span>`).join('')+
      (overlap?'<span><i class="stacked"></i>重叠时前者优先</span>':'');
    info.textContent=rest;
    get('.coverNotes').innerHTML=notices.map(({number,message})=>{
      if(number)rows[number-1].insertAdjacentHTML('beforeend',`<div class="coverAlert">${esc(message)}</div>`);
      return `<div>${number?'条件 '+number+' · ':''}${esc(message)}</div>`;
    }).join('');
  }
  return paint;
}
export function activityView(host,id){
  let filter=id?'local':'all',request=0,pages=[null],next=null;
  host.innerHTML=`<summary>${icon('history')}<strong>执行记录</strong><span></span>${icon('down')}</summary>
    <div class="logTools"><div>${id?'<button data-filter="local">当前方案</button>':''}<button data-filter="all">全部</button><button data-filter="failed">失败</button></div>
    <small></small></div><div class="logList" tabindex="0"></div>
    <div class="logPager" hidden><button data-prev>${icon('left')}上一页</button><span></span><button data-next>下一页${icon('right')}</button></div>`;
  const get=s=>host.querySelector(s),summary=get('summary span'),list=get('.logList');
  const sources={Phrase:'关联短语',Page:'手动执行',Extension:'扩展'};
  const states={kept:'沿用',switched:'已切换',failed:'失败',skipped:'跳过'};
  const message=r=>r.reason||(r.held&&r.before!==r.after?'回到本期主题 · ':'')+(r.before===r.after?planTitle(r.after):planTitle(r.before)+' → '+planTitle(r.after));
  function render({items,policy,next:cursor}){
    next=cursor;
    const latest=items[0];
    summary.classList.toggle('failed',!host.open&&latest?.status==='failed');
    if(!host.open){
      summary.textContent=latest?[latest.at.slice(5,16),latest.id!==id?latest.name||latest.id:sources[latest.source],states[latest.status],message(latest)].join(' · '):id?'本方案暂无记录':'暂无记录';
      summary.title=summary.textContent;
      return;
    }
    const paged=pages.length>1||next!=null;
    summary.title='';
    summary.textContent=({local:'当前方案',all:'全部方案',failed:'执行失败'})[filter]+(paged?'':' · '+items.length+' 条');
    get('.logTools small').textContent=policy.mode==='forever'?'所有方案永久保留':policy.mode==='size'?'所有方案合计上限 '+policy.limit+' MiB':'所有方案共保留最近 '+policy.limit+' 条';
    get('.logPager').hidden=!paged;
    get('.logPager span').textContent='第 '+pages.length+' 页';
    get('[data-prev]').disabled=pages.length===1;
    get('[data-next]').disabled=next==null;
    for(const button of host.querySelectorAll('[data-filter]'))button.setAttribute('aria-pressed',String(button.dataset.filter===filter));
    list.innerHTML=items.map(r=>{
      const route=r.path?.length?r.path.map((name,i)=>r.levels?.[i]?'第 '+(i+1)+' 层 · '+r.levels[i]+'「'+name+'」':name).join(' → '):Number.isInteger(r.number)?(r.number?'条件 '+r.number:'备用目标')+' · '+r.target:'';
      const meta=[sources[r.source],r.id!==id||filter!=='local'?r.name||r.id:'',route].filter(Boolean).join(' · ');
      return `<div class="logRow ${esc(r.status)}"><time title="${esc(r.at)}">${esc(r.at.slice(5))}</time><b>${states[r.status]}</b>
        <div><strong>${esc(message(r))}</strong><small>${esc(meta)}</small></div></div>`;
    }).join('')||`<p>${filter==='failed'?'最近没有执行失败的记录':'暂无执行记录'}</p>`;
  }
  async function refresh(path=[null]){
    const i=++request,brief=!host.open;
    get('.logPager').inert=true;
    try{
      const result=await send('planActivity',{id,brief,filter:brief?(id?'local':'all'):filter,before:path.at(-1)});
      if(i!==request||!host.isConnected||brief===host.open)return;
      pages=path;render(result);list.scrollTop=0;
    }catch(e){if(i===request)summary.textContent=e.message;}
    finally{if(i===request)get('.logPager').inert=false;}
  }
  host.onclick=e=>{if(e.target.dataset.filter){filter=e.target.dataset.filter;refresh();}};
  get('[data-prev]').onclick=()=>refresh(pages.slice(0,-1));
  get('[data-next]').onclick=()=>refresh([...pages,next]);
  host.ontoggle=()=>refresh();
  refresh();
  return refresh;
}
