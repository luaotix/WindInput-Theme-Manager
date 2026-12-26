import { esc, toast } from './dom.js';
import { savePreference } from './tasks.js';
import { byId, data } from './library-state.js';
import { titleOf } from './theme-info.js';

// Theme phrases live in WindInput. Keep only the current view's snapshots in memory.
export function phraseModeFields(mode,allowChoices=false){
  return `<div class="phraseScope"><strong>切换方式</strong><div>
    <label><input name="phMode" type="radio" id="phCycle" ${mode!=='random'?'checked':''}>顺序轮换</label>
    <label><input name="phMode" type="radio" id="phRandom" ${mode==='random'?'checked':''}>随机切换</label>
    ${allowChoices?'<label><input name="phMode" type="radio" id="phChoices">候选组</label>':''}
  </div></div>`;
}

// The formatted view is never used to build or submit a command.
export function phraseExpressionHtml(plan=false){
  return '<details class="phraseDetails"><summary>查看短语表达式</summary>'+
    '<div class="phCodeHead"><span>点击表达式可查看配对括号</span><button type="button" class="phRaw">查看原文</button></div>'+
    '<pre class="phPretty" tabindex="0" aria-label="排版预览"></pre>'+
    '<textarea readonly hidden id="phText" aria-label="短语表达式原文"></textarea>'+
    (plan?'<p class="phExplain" hidden>清风通过 <code>proc.run</code> 启动 WTM，用 <code>--run-plan</code> 指定方案 ID。短语只负责启动，筛选规则和轮换进度保存在 WTM 中。</p>':
      '<p class="phExplain" hidden>清风先排除当前主题，再将 <code>uuid()</code> 的前 8 位按十六进制转成整数，除以剩余主题数，取余数加 1 作为序号。列表出现两次，分别用于取出主题和计算数量。每次独立抽取，之前用过的主题仍可能再次抽中。</p>')+'</details>';
}
function formatPhrase(code,text,mode){
  const tokens=text.match(/"(?:\\[\s\S]|[^"\\])*"|'(?:\\[\s\S]|[^'\\])*'|\$[A-Za-z]+\d*|[\w.]+|\s+|[^\s]/g)||[];
  const stack=[],parts=[],paired=new Set();
  let id=0;
  function line(depth){
    parts.push('<br><span style="padding-left:'+Math.min(6,depth)*1.45+'ch"></span>');
  }
  for(const [i,t] of tokens.entries()){
    let group=stack.at(-1),cls='',body=esc(t);
    if(t==='('){
      group={id:++id,breakArgs:!stack.length||mode==='random'&&['split','replace','calc'].includes(tokens[i-1])};
      stack.push(group);cls='phParen phDepth'+(stack.length%3);
    }else if(t===')'&&group){
      cls='phParen phDepth'+(stack.length%3);
      if(group.breakArgs&&group.newline)line(stack.length-1);
      paired.add(group.id);stack.pop();
    }else if(t==='$SS')cls='phSS';
    else if(t==='$CC'||t==='$CC1')cls='phCC';
    else if(t.startsWith('"')||t.startsWith("'")){
      cls='phString';
      if((mode==='cycle'||mode==='random')&&t.startsWith('"|')&&t.endsWith('|"')&&t.length>3&&stack.length>1){
        const indent='<br><span style="padding-left:'+Math.min(7,stack.length+1)*1.45+'ch"></span>';
        body='&quot;|'+t.slice(2,-2).split('|').map(key=>indent+esc(key)+'|').join('')+'&quot;';
      }
    }else if(tokens[i+1]==='(')cls='phFunction';
    parts.push('<span class="'+cls+'"'+(group?' data-pair="'+group.id+'"':'')+'>'+body+'</span>');
    if(t===','&&group?.breakArgs){line(stack.length);group.newline=true;}
  }
  code.innerHTML=parts.join('');
  code.onclick=event=>{
    for(const el of code.querySelectorAll('.phMatch'))el.classList.remove('phMatch');
    const pair=Number(event.target.closest('[data-pair]')?.dataset.pair);
    if(paired.has(pair))for(const el of code.querySelectorAll('.phParen[data-pair="'+pair+'"]'))el.classList.add('phMatch');
  };
}
export function phraseSize(text){
  return new TextEncoder().encode(text).length+' 字节（UTF-8）';
}
export function initPhraseExpression(parent){
  const box=parent.querySelector('.phraseDetails'),text=box.querySelector('#phText'),code=box.querySelector('.phPretty');
  const raw=box.querySelector('.phRaw'),hint=box.querySelector('.phCodeHead span');
  let mode,dirty=false;
  function draw(){
    if(!box.open||!dirty||code.hidden)return;
    formatPhrase(code,text.value,mode);dirty=false;
  }
  box.open=!!data.settings.phraseExpanded;
  box.ontoggle=()=>{
    if(!box.isConnected)return;
    draw();
    if(box.open===data.settings.phraseExpanded)return;
    data.settings.phraseExpanded=box.open;
    savePreference('phraseExpanded',{open:box.open}).catch(e=>toast(e.message,true));
  };
  raw.onclick=()=>{
    text.hidden=!text.hidden;code.hidden=!text.hidden;
    raw.textContent=text.hidden?'查看原文':'查看排版';
    hint.textContent=text.hidden?'点击表达式可查看配对括号':'清风实际使用的原文';
    if(text.hidden)draw();else text.select();
  };
  return (value='',kind='')=>{
    text.value=value;mode=kind;dirty=true;
    box.querySelector('summary').textContent='查看短语表达式'+(value?' · '+phraseSize(value):'');
    box.querySelector('.phExplain').hidden=!value||!['random','plan'].includes(kind);
    draw();
  };
}

export function isPhraseThemeInstalled(key){
  return byId.has(key)&&byId.get(key).installed!==false;
}
export function phraseThemeLabel(key){
  return byId.has(key)?titleOf(byId.get(key)):key;
}
