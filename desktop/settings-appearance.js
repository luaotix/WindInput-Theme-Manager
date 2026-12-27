import { $, $$, esc } from './dom.js';
import { bridge, send } from './host.js';
import { data } from './library-state.js';
import { UiType } from './typography.js';
import { syncCaption } from './window-caption.js';

export function styleText(node,f,available=data?.settings?.uiAxes,renderName=null){
  const type=UiType.apply(node,UiType.resolve(f,available,renderName));
  if(node===document.documentElement)syncCaption(type);
}

let fontList;
const scene=$('#observatoryScene');
const night=scene.querySelector('.nightSky'),aurora=scene.querySelector('.aurora');
const skyMotion=matchMedia('(prefers-reduced-motion:no-preference) and (forced-colors:none)');
let panorama='';
function loadNight(){
  if(!night.hasAttribute('src'))night.src=scene.dataset.panorama;
  else if(night.complete&&night.naturalWidth)showNight();
}
night.onerror=()=>night.removeAttribute('src');
night.onload=showNight;
function showNight(){
  // 设置页会重建。首次打开外观页时从原图取一张小图，避免每张新卡片都请求整幅夜景。
  const card=$('#themePrefs:not([hidden]) [data-ui-theme=observatory] image');
  if(card&&!panorama){
    const thumb=document.createElement('canvas');
    thumb.width=480;thumb.height=270;
    const ctx=thumb.getContext('2d');
    if(ctx){
      ctx.imageSmoothingQuality='high';
      ctx.drawImage(night,0,0,thumb.width,thumb.height);
      panorama=thumb.toDataURL('image/webp',.9);
      card.setAttribute('href',panorama);
    }
  }
  if(document.documentElement.dataset.uiTheme==='observatory'&&!$('#pane').style.getPropertyValue('--soft-panorama'))
    prepareNightGlass();
}
function prepareNightGlass(){
  // 复制四周的边色，给模糊滤镜留出取样范围。先扩左右、再扩上下，四角也有底色。
  const w=288,h=162,blur=3,pad=4*blur;
  const source=document.createElement('canvas'),glass=document.createElement('canvas');
  source.width=w+2*pad;source.height=h+2*pad;
  glass.width=w;glass.height=h;
  const src=source.getContext('2d'),ctx=glass.getContext('2d');
  if(!src||!ctx)return;
  src.drawImage(night,pad,pad,w,h);
  src.imageSmoothingEnabled=false;
  src.drawImage(source,pad,pad,1,h,0,pad,pad,h);
  src.drawImage(source,pad+w-1,pad,1,h,pad+w,pad,pad,h);
  src.drawImage(source,0,pad,source.width,1,0,0,source.width,pad);
  src.drawImage(source,0,pad+h-1,source.width,1,0,pad+h,source.width,pad);
  ctx.filter=`blur(${blur}px)`;
  ctx.drawImage(source,-pad,-pad);
  $('#pane').style.setProperty('--soft-panorama',`url("${glass.toDataURL()}")`);
}
let skyEnabled=false;
aurora.onerror=()=>aurora.removeAttribute('src');
function syncSky(){
  const show=skyEnabled&&skyMotion.matches&&!document.hidden&&document.hasFocus()&&
    !document.body.matches('.dictionaryOpen,.inRoom')&&!$('dialog[open]');
  // 第一次真正播放时才加载。临时失焦或弹窗只隐藏光幕，保留同一个图像请求。
  if(show&&!aurora.hasAttribute('src'))aurora.src=scene.dataset.aurora;
  scene.classList.toggle('animated',show);
}
function setSkyMotion(enabled){
  skyEnabled=enabled;
  syncSky();
}
window.addEventListener('focus',syncSky);
window.addEventListener('blur',syncSky);
document.addEventListener('visibilitychange',syncSky);
skyMotion.addEventListener('change',syncSky);
const skyState=new MutationObserver(syncSky);
skyState.observe(document.body,{attributeFilter:['class']});
for(const dialog of $$('dialog'))skyState.observe(dialog,{attributeFilter:['open']});

export function applyUiTheme(theme,motion=data.settings?.observatoryMotion){
  document.documentElement.dataset.uiTheme=theme||'nord';
  if(theme==='observatory')loadNight();
  setSkyMotion(theme==='observatory'&&motion!==false);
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
      ${id==='observatory'?`<g>
        <image ${panorama?`href="${panorama}"`:''} width="320" height="180"/>
        <linearGradient id="observatoryDusk" x2="0" y2="1">
          <stop stop-color="#07112e" stop-opacity=".55"/>
          <stop offset=".5" stop-color="#0d1435" stop-opacity=".24"/>
          <stop offset="1" stop-color="#080f21" stop-opacity=".06"/>
        </linearGradient>
        <rect width="320" height="154" fill="url(#observatoryDusk)"/>
        <path d="M0 0h65v154H0Z" fill="#081735" opacity=".65"/>
        <rect x="7" y="35" width="51" height="16" rx="8" fill="#abece5"/>
        <g stroke="#e5ebff" stroke-width="4" stroke-linecap="round">
          <path d="M13 19h23M13 65h36M13 83h28M13 101h31" opacity=".76"/>
          <path d="M15 43h29" stroke="#142244"/>
        </g>
        <g fill="#121f41" fill-opacity=".6" stroke="#c8d8ff66">
          <rect x="77" y="11" width="93" height="15" rx="7.5"/>
          <rect x="76" y="56" width="73" height="85" rx="8" stroke="#aff8ed" stroke-width="2"/>
          <rect x="155" y="56" width="73" height="85" rx="8"/>
          <rect x="238" y="35" width="88" height="65" rx="8"/>
        </g>
        <path d="M85 68h23m56 0h23m62-20h34M86 126h43m36 0h43" fill="none" stroke="#e7edff" stroke-width="4" stroke-linecap="round"/>
        <path d="M91 96h42m37 0h42m41-27h50" stroke="#a6cced" stroke-width="10" stroke-linecap="round"/>
        <path d="M188 12l12 12 16-9 13 8 9-15" fill="none" stroke="white"/>
        <g fill="#f9fbff"><circle cx="188" cy="12" r="2"/><circle cx="200" cy="24" r="2"/><circle cx="216" cy="15" r="2"/><circle cx="229" cy="23" r="2"/><circle cx="238" cy="8" r="2"/></g>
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
        ${themeChoice('observatory','星图观测站')}
      </div>
      <label id="skyPreference" hidden>
        <span id="skyLabel">动态背景</span>
        <small id="skyHint"><span>顶部极光缓缓流动，切到其他窗口时暂停。</span><span>当前系统设置下使用静态背景。</span></small>
        <input type="checkbox" role="switch" id="observatoryMotion" aria-labelledby="skyLabel" aria-describedby="skyHint">
      </label>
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
  const motion=$('#observatoryMotion'),sky=$('#skyPreference');
  motion.checked=s.observatoryMotion!==false;
  sky.hidden=s.uiTheme!=='observatory';
  motion.onchange=()=>setSkyMotion(motion.checked);
  for(const radio of choices.querySelectorAll('input')){
    radio.checked=radio.value===(s.uiTheme||'nord');
    radio.onchange=()=>{
      sky.hidden=radio.value!=='observatory';
      applyUiTheme(radio.value,motion.checked);
    };
  }
  let loadingFonts=false;
  async function load(){
    if(!panorama)loadNight();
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
  const draft=()=>({uiTheme:choices.querySelector(':checked')?.value,observatoryMotion:motion.checked,font:prefs,invalid:!!invalidFontField()});
  async function readForSave(tab){
    const field=invalidFontField();
    if(field){
      await tab('theme');field.focus();field.reportValidity();return;
    }
    const uiTheme=choices.querySelector(':checked').value;
    if(!s.uiTheme&&uiTheme!=='nord')throw new Error('请重新打开 WTM，载入新版后台后再保存主题。');
    return {uiTheme,observatoryMotion:motion.checked,font:prefs};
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
