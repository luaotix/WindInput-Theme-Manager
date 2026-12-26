import { $, esc } from './dom.js';
import { bridge, send } from './host.js';
import { data } from './library-state.js';
import { UiType } from './typography.js';
import { syncCaption } from './window-caption.js';

export function styleText(node,f,available=data?.settings?.uiAxes,renderName=null){
  const type=UiType.apply(node,UiType.resolve(f,available,renderName));
  if(node===document.documentElement)syncCaption(type);
}

let fontList;
export function applyUiTheme(theme){
  document.documentElement.dataset.uiTheme=theme||'nord';
  bridge.notify({op:'windowTheme',args:{theme:document.documentElement.dataset.uiTheme}});
}
function themeChoice(id,name){
  return `<label>
    <svg aria-hidden="true" viewBox="0 0 320 154" data-ui-theme="${id}">
      <path fill="var(--rail)" d="M0 0h78v154H0z"/>
      <path stroke="var(--line)" d="M78 0v154"/>
      <circle cx="19" cy="21" r="7" fill="var(--focus)"/>
      <rect x="8" y="39" width="62" height="18" rx="2" fill="var(--pale)"/>
      <g stroke-width="5" stroke-linecap="round" fill="none">
        <path stroke="var(--ink)" d="M34 21h24 M94 48h41"/>
        <path stroke="var(--accent)" d="M18 48h31"/>
        <path stroke="var(--muted)" opacity=".55" d="M18 69h39 M18 87h26 M18 105h34"/>
      </g>
      <rect x="91" y="13" width="148" height="17" rx="2" fill="var(--control)" stroke="var(--line)"/>
      <rect x="249" y="13" width="57" height="17" rx="2" fill="var(--accent)"/>
      <rect x="91" y="65" width="102" height="75" rx="3" fill="var(--card)" stroke="var(--focus)" stroke-width="2"/>
      <rect x="204" y="65" width="102" height="75" rx="3" fill="var(--card)" stroke="var(--line)"/>
      <rect x="97" y="71" width="90" height="43" rx="2" fill="var(--pale)"/>
      <rect x="210" y="71" width="90" height="43" rx="2" fill="var(--inset)"/>
      <path stroke="var(--edge-accent)" stroke-linecap="round" stroke-width="12" d="M120 93h44 M233 93h44"/>
      <path stroke="var(--text)" stroke-linecap="round" stroke-width="5" d="M103 126h43 M216 126h35"/>
      ${id==='cartridge'?`<g>
        <rect x="249" y="13" width="57" height="17" rx="2" fill="#ff796b"/>
        <rect x="8" y="39" width="62" height="18" rx="5" fill="var(--focus)"/>
        <path d="M19 48h31" stroke="var(--on-accent)" stroke-width="5" stroke-linecap="round"/>
        <rect x="12" y="64" width="11" height="11" rx="3" fill="#f5b52b"/>
        <rect x="12" y="82" width="11" height="11" rx="3" fill="#22b298"/>
        <rect x="12" y="100" width="11" height="11" rx="3" fill="#ff685b"/>
        <path fill="#97dacb" d="M90 72v-8l6-6h91l7 6v8z"/>
        <path fill="var(--focus)" d="M203 72v-8l6-6h91l7 6v8z"/>
        <rect x="204" y="67" width="102" height="73" rx="6" stroke="var(--focus)" stroke-width="4" fill="none"/>
      </g>`:''}
    </svg>
    <span><input type="radio" name="uiTheme" value="${id}">${name}</span>
  </label>`;
}

export function appearanceSettingsMarkup(){
  return `    <div id="themePrefs" hidden>
      <h3 id="themeLabel">界面配色</h3>
      <p>选择后即时预览，取消时恢复原配色。</p>
      <div id="themeChoices" role="radiogroup" aria-labelledby="themeLabel">
        ${themeChoice('nord','Nord 浅色')}
        ${themeChoice('nord-dark','Nord 深色')}
        ${themeChoice('green','青绿')}
        ${themeChoice('cartridge','彩色机匣')}
      </div>
      <div id="fontPrefs">
        <p id="fontLoading">正在读取已安装字体……</p>
        <section id="fontsReady" hidden>
          <h3>界面字体</h3>
          <div class="fontLine"><select id="uiFamily" aria-label="界面字体"></select><label for="uiSize">字号</label><input type="number" id="uiSize" min="12" max="18" required aria-label="界面字号" title="12 至 18"> px</div>
          <div id="axisList"></div>
          <div id="sampleText" class="uiType">
            <span class="sampleGlyph" aria-hidden="true">清 Aa</span>
            <strong>清风拂过山间</strong>
            <span>湖面泛起涟漪，远山渐入薄雾。</span>
            <span class="sampleMeta">Wind 123 · 主题预览</span>
          </div>
          <h3>候选窗字体</h3>
          <div class="fontLine"><select id="candidateFont" aria-label="候选字体"></select><label for="points">字号</label><input type="number" id="points" min="10" max="72" required aria-label="候选字号" title="字号 10 至 72"></div>
          <div class="axisRow" id="candidateWeight"></div>
          <p>只影响 WTM 内的候选窗预览，不改变清风的日用字体。</p>
          <button id="fontReset">恢复默认字体设置</button>
        </section>
      </div>
    </div>`;
}

export function setupAppearance(s){
  const prefs=structuredClone(s.font),choices=$('#themeChoices'),fontBox=$('#fontPrefs');
  for(const radio of choices.querySelectorAll('input')){
    radio.checked=radio.value===(s.uiTheme||'nord');
    radio.onchange=()=>applyUiTheme(radio.value);
  }
  let loadingFonts=false;
  async function load(){
    if(loadingFonts||!$('#fontsReady').hidden)return;
    loadingFonts=true;
    try{
      const inventory=await send('fonts',{includeSaved:true});
      if(fontBox.isConnected){
        fontList=inventory.families||inventory;
        $('#fontLoading').hidden=true;$('#fontsReady').hidden=false;
        setupFonts(prefs,inventory.saved,inventory.renderNames);
      }
    }catch(err){
      if(fontBox.isConnected)$('#fontLoading').textContent='暂时无法读取字体，重新打开外观页可重试。';
    }finally{loadingFonts=false;}
  }
  const invalidFontField=()=>!$('#fontsReady').hidden&&$('#fontPrefs input[type=number]:invalid');
  const draft=()=>({uiTheme:choices.querySelector(':checked')?.value,font:prefs,invalid:!!invalidFontField()});
  async function readForSave(tab){
    const field=invalidFontField();
    if(field){
      await tab('theme');field.focus();field.reportValidity();return;
    }
    const uiTheme=choices.querySelector(':checked').value;
    if(!s.uiTheme&&uiTheme!=='nord')throw new Error('请重新打开 WTM，载入新版后台后再保存主题。');
    return {uiTheme,font:prefs};
  }
  return {load,draft,readForSave};
}

function setupFonts(f,saved={},renderNames={}){
  const names=Object.keys(fontList).sort((a,b)=>a.localeCompare(b,'zh-CN'));
  const options=[true,false].map(variable=>'<optgroup label="'+(variable?'可变字体':'常规字体')+'">'+
    names.filter(n=>!!fontList[n].length===variable).map(n=>'<option value="'+esc(n)+'">'+esc(n)+'</option>').join('')+'</optgroup>').join('');
  const ui=$('#uiFamily'), cand=$('#candidateFont');
  function choices(select,name,empty){
    select.innerHTML='<option value="">'+empty+'</option>'+options;
    if(name&&!Object.hasOwn(fontList,name)){
      const caption=Object.hasOwn(saved,name)?name:name+'（未安装）';
      // A numeric option index would put the alias inside the first optgroup.
      select.firstElementChild.after(new Option(caption,name));
    }
    select.value=name;
  }
  const axesFor=name=>Object.hasOwn(fontList,name)?fontList[name]:Object.hasOwn(saved,name)?saved[name]:[];
  choices(ui,f.ui,'系统默认');
  choices(cand,f.candidate,'跟随清风');
  const sample=()=>{
    const missing=f.ui&&!Object.hasOwn(fontList,f.ui)&&!Object.hasOwn(saved,f.ui);
    styleText($('#sampleText'),f,missing?null:axesFor(f.ui),Object.hasOwn(renderNames,f.ui)?renderNames[f.ui]:null);
  };
  function axes(){
    $('#axisList').replaceChildren();
    for(const a of axesFor(f.ui)){
      const label=document.createElement('div');
      label.className='axisRow';
      const name=({wght:'正文字重',wdth:'字宽',opsz:'光学尺寸',slnt:'倾斜',ital:'斜体'})[a.tag]||a.name;
      const value=Math.max(a.min,Math.min(a.max,f.axes[a.tag]??(a.tag==='wght'?400:a.default)));
      const {range,field}=UiType.slider(label,{...a,name,value},n=>{f.axes[a.tag]=n;sample();});
      $('#axisList').appendChild(label);
      if(a.tag==='opsz'){
        const auto=document.createElement('label'), toggle=document.createElement('input');
        auto.className='opticalAuto';toggle.type='checkbox';
        toggle.checked=!Object.hasOwn(f.axes,'opsz');
        label.classList.add('opticalRow');
        auto.title='光学尺寸跟随字号';toggle.setAttribute('aria-label',auto.title);
        auto.append(toggle,'自动');label.firstChild.after(auto);
        field.placeholder='—';
        function refresh(){
          range.disabled=field.disabled=toggle.checked;
          field.value=toggle.checked?'':f.axes.opsz;
        }
        toggle.onchange=()=>{
          if(toggle.checked)delete f.axes.opsz;
          else f.axes.opsz=+range.value;
          refresh();sample();
        };
        refresh();
      }
    }
    sample();
  }
  function weightRange(){
    const axis=axesFor(f.candidate).find(a=>a.tag==='wght');
    const min=axis?Math.max(1,Math.ceil(axis.min)):100,max=axis?Math.min(950,Math.floor(axis.max)):900;
    const {range,field}=UiType.slider($('#candidateWeight'),{name:'字重',tag:'wght',min,max,
      value:f.weight||null,optional:true},n=>{f.weight=n??0;});
    range.id='weight';field.id='weightValue';
  }
  ui.onchange=()=>{f.ui=ui.value;f.axes={};axes();};
  cand.onchange=()=>{f.candidate=cand.value;f.weight=0;weightRange();};
  $('#uiSize').value=f.size;$('#points').value=f.points;
  $('#uiSize').oninput=e=>{if(e.target.validity.valid&&e.target.value){f.size=+e.target.value;sample();}};
  $('#points').oninput=e=>{f.points=+e.target.value;};
  $('#fontReset').onclick=()=>{Object.assign(f,{ui:'',size:14,axes:{},candidate:'',points:28,weight:0});setupFonts(f,saved,renderNames);};
  axes();weightRange();
}
