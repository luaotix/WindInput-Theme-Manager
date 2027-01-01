// 仅在 WTM 的词库工作区运行。保留词库自己的草稿、校验和保存逻辑。
({options,font,colors})=>{
  if(!settingsData.font || (options && loading && !$('compatibility').open))return false;
  let palette=document.getElementById('wtmPalette');
  if(!palette){
    palette=document.createElement('style');
    palette.id='wtmPalette';
    document.head.append(palette);
  }
  palette.textContent=':root[data-ui-theme]{'+colors+'}';
  if(!window.wtmSettings){
    const style=document.createElement('style');
    style.textContent=`
      body[data-page="preferences"] #sidebar, #settings, #back, .prefHeading h1, #aboutTab,
      #generalPrefs h2:has(+ .paths), .paths, .paths + p, .settingRow:has(#applyPaths),
      #themeLabel, #themeLabel + p, #themeChoices,
      #fontsReady > .prefLabel, .fontLine:has(#uiFamily), #axisList, #sampleText, #roles,
      #changeProfile, #useProfile, #versionPick, #versionUserPick {display:none!important}
      #preferences .prefHeading {background:transparent;justify-content:flex-start}
      #preferences .settingsTabs {flex-wrap:wrap;gap:0 1rem}
      #preferences .settingsTabs button {padding:.75rem 0;font-size:var(--type-control)}
    `;
    document.head.append(style);
    $('generalTab').textContent='方案与词条';
    $('themeTab').textContent='列表与预览';
    $('storageTab').textContent='备份与缓存';
    $('orderRow').nextElementSibling.textContent='勾选与排序立即保存，仅影响本模块。全拼与双拼共用拼音词库。';
    $('keyPrefs').querySelector('p:last-of-type').textContent='快捷键仅在词库管理中生效。删除和恢复仍需点击确认。';
    $('profileSize').parentNode.firstChild.nodeValue='词库数据及界面运行数据 ';
    $('cacheLimit').closest('.storageRow').nextElementSibling.textContent='词库界面与 WTM 共用浏览器进程。刷新或保存词库后会检查并清理超限缓存，调低上限时可确认立即清理。清理仅影响词库界面。';
    for(const p of document.querySelectorAll('#storagePrefs p,dialog p')){
      for(const node of p.childNodes)if(node.nodeType===Node.TEXT_NODE)
        node.nodeValue=node.nodeValue.replaceAll('WDM 窗口','WTM 窗口').replaceAll('WDM 设置','词库设置');
    }
    // 词库内的设置快捷键和空方案提示也进入宿主的同一个页签。
    const embedded={show:settings,options:false};
    window.wtmSettings=embedded;
    // 同一份清风路径只在 WTM 常规设置中修改。版本检查仍可对原路径重试。
    $('versionInstall').readOnly=$('versionUser').readOnly=true;
    $('versionReason').nextElementSibling.textContent='请升级清风后重新检测。要更换清风程序，请在 WTM 的「设置 → 常规」中修改并保存。';
    const general=document.createElement('button');
    general.className='wt-btn control';
    general.id='versionGeneral';
    general.textContent='打开常规设置';
    general.onclick=()=>post('wtmGeneralSettings');
    $('versionRetry').before(general);
    settings=open=>{
      if(open===embedded.options)return embedded.show(open);
      if(open===$('preferences').hidden)post('wtmDictionarySettings');
    };
    // 查词快捷键和鼠标历史也能离开设置，避免将词库列表留在设置页签下。
    const gate=$('compatibility');
    const navigation=new MutationObserver(changes=>{
      if(!embedded.options||gate.open||!$('preferences').hidden)return;
      // 检测成功会在同一条回执里关闭提示并恢复列表，此时仍应留在宿主选中的设置页。
      if(changes.some(change=>change.target===gate))embedded.show(true);
      else post('wtmDictionaryBrowse');
    });
    navigation.observe(gate,{attributes:true,attributeFilter:['open']});
    navigation.observe($('preferences'),{attributes:true,attributeFilter:['hidden']});
  }
  const f=settingsData.font;
  if(font && (font.ui!==f.ui || font.size!==f.size || JSON.stringify(font.axes)!==JSON.stringify(f.axes))){
    settingsData.font=readFont({...f,ui:font.ui,size:font.size,axes:font.axes},14);
    applyFonts();
    if(font.ui)requestFonts();
  }
  window.wtmSettings.options=options;
  if($('compatibility').open)return true;
  if(options===$('preferences').hidden)window.wtmSettings.show(options);
  return options!==$('preferences').hidden;
}
