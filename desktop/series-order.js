export const isSeriesSort=mode=>mode==='seriesAsc'||mode==='seriesDesc';

// 只看开头的系列声明，避免把正文里提到的其他作品当成本款。
function declaration(text){
  const first=text?.trim().split(/[。！？!?\r\n]/,1)[0];
  const match=/^(.+?)系列\s*的?\s*第\s*([^款]*)款(?=\s*(?:[.,，、：:；;]|$))/.exec(first);
  if(!match)return null;
  const name=match[1].trim().replace(/^「(.+)」$/,'$1').trim();
  return {name,raw:match[2].trim()};
}

export function selectedSeries(items,scope,tags){
  if(scope.startsWith('s:')&&scope!=='s:')return scope.slice(2);
  const filters=[...tags];
  const names=filters.filter(tag=>items.some(t=>t.series===tag||
    (!t.series&&t.tags.includes(tag)&&declaration(t.description)?.name===tag)));
  // 「拟物」等词也可作风格标签。多选时优先采用筛选后仍有成员的系列。
  if(names.length>1){
    const match=names.find(name=>items.some(t=>t.series===name&&filters.every(tag=>t.tags.includes(tag))));
    if(match)return match;
  }
  return names[0]||'';
}

// 早期作品用「第一款」「第二十三款」等写法。
function ordinal(raw){
  if(/^\d+$/.test(raw))return Number(raw);
  const digits='零一二三四五六七八九';
  const parts=/^([一二三四五六七八九]?)十([一二三四五六七八九]?)$/.exec(raw);
  if(parts)return digits.indexOf(parts[1]||'一')*10+digits.indexOf(parts[2]);
  return raw.length===1?digits.indexOf(raw):NaN;
}

export function seriesOrder(items,name,mode,sortName){
  const numbers=new Map(),issues=new Map(),byNumber=new Map();
  for(const t of items){
    if(t.series!==name&&(t.series||!t.tags.includes(name)))continue;
    const entry=declaration(t.description);
    if(!entry||!entry.raw){
      issues.set(t,t.description?.trim()?'描述首句未找到款号':'没有填写描述');
      continue;
    }
    if(entry.name!==name){
      issues.set(t,'描述首句写的是「'+entry.name+'」系列');
      continue;
    }
    const n=ordinal(entry.raw);
    if(!Number.isSafeInteger(n)||n<1){
      issues.set(t,'「第'+entry.raw+'款」无效，款号应为从 1 开始的正整数');
      continue;
    }
    if(String(n)!==entry.raw)issues.set(t,'「第'+entry.raw+'款」按第 '+n+' 款排序');
    numbers.set(t,n);
    if(!byNumber.has(n))byNumber.set(n,[]);
    byNumber.get(n).push(t);
  }
  function compare(a,b){
    const x=numbers.get(a),y=numbers.get(b);
    if(x===y)return sortName(a,b);
    if(!x||!y)return x?-1:1;
    return mode==='seriesAsc'?x-y:y-x;
  }
  function notes(rows){
    if(!rows.length)return [];
    const lines=[],visible=new Set(rows);
    // 查缺号时看整个主题库，搜索或其他筛选隐藏的款不算缺号。
    let next=1;
    for(const n of [...byNumber.keys()].sort((a,b)=>a-b)){
      if(n>next)lines.push('当前主题库未找到「'+name+'」系列第 '+next+(n>next+1?' 至 '+(n-1):'')+' 款');
      const same=byNumber.get(n);
      if(same.length>1&&same.some(t=>visible.has(t)))
        lines.push('第 '+n+' 款重复 · '+same.map(t=>t.title).join('、'));
      next=n+1;
    }
    const converted=[];
    let other=0;
    for(const t of rows){
      if(issues.has(t)){
        const line=t.title+' · '+issues.get(t);
        if(numbers.has(t))converted.push(line);
        else lines.push(line+'，已排在末尾');
      }
      else if(!numbers.has(t))other++;
    }
    if(other)lines.push(other+' 款带有「'+name+'」标签的主题属于其他系列，已排在末尾');
    return lines.concat(converted);
  }
  return {compare,notes,numbers};
}
