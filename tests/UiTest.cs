using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// 窗口测试用临时偏好，禁止在日用清风执行切换。
partial class MainWindow {
    string output;
    void ConfigureTest(ref string command, ref string browser) {
        output = Path.Combine(root, "checks");
        Directory.CreateDirectory(output);
        browser = Path.Combine(output,"browser");
        command = "-B -X utf8 -u tests/gui_backend.py";
        ShowInTaskbar=false;
        Location = new Point(-10000,-10000);
    }

    void TestFailure(string message) {
        File.WriteAllText(Path.Combine(output,"ui-result.txt"),"FAIL "+message);
        Environment.ExitCode = 1;
        allowClose = true;
        Close();
    }

    async Task Wait(string condition) {
        var end=DateTime.Now.AddSeconds(18);
        while (DateTime.Now < end) {
            var result=await web.CoreWebView2.ExecuteScriptAsync("Boolean("+condition+")");
            if(result=="true")return;
            await Task.Delay(100);
        }
        await CaptureUI("error");
        throw new Exception("Timeout "+condition+" / "+await web.CoreWebView2.ExecuteScriptAsync("[innerWidth,innerHeight,document.visibilityState,rendering,images.size,requests.size,visible.size,document.querySelectorAll('.missing').length,document.body.innerText.slice(0,180)]"));
    }
    async Task Script(string script) {
        var result=await web.CoreWebView2.ExecuteScriptAsync("(()=>{try{"+script+";return 'ok'}catch(e){return e.message}})()");
        if(result!="\"ok\"")throw new Exception(script+" : "+result);
    }
    async Task CaptureUI(string name) {
        await Task.Delay(350);
        using(var stream=File.Create(Path.Combine(output,name+".png"))) {
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        }
    }
    async Task NavMouse(string type, string target, int clicks=1) {
        string args=await web.CoreWebView2.ExecuteScriptAsync(
            "(()=>{const r=("+target+").getBoundingClientRect();return {type:'"+type+
            "',x:r.left+r.width/2,y:r.top+r.height*.75,button:'left',buttons:"+
            (type=="mouseReleased"?"0":"1")+",clickCount:"+clicks+"}})()");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",args);
    }
    async Task DragText(string selector) {
        await Script(@"getSelection().removeAllRanges();
            const item=$('"+selector+@"');
            item.scrollIntoView({block:'nearest'});
            const range=document.createRange();
            range.selectNodeContents(item);
            const r=range.getClientRects()[0];
            window.textPoint=x=>({getBoundingClientRect:()=>({left:x,top:r.top+r.height/2,width:0,height:0})});
            window.textStart=textPoint(r.left+1);
            window.textEnd=textPoint(Math.min(r.right-1,r.left+44))");
        await NavMouse("mousePressed","textStart");
        await NavMouse("mouseMoved","textEnd");
        await NavMouse("mouseReleased","textEnd");
        await Wait("getSelection().toString().trim().length>0&&$('"+selector+"').contains(getSelection().anchorNode)&&!big.open&&!groupDrag");
    }
    async Task PressKey(string key, int code, int modifiers=0) {
        foreach(string phase in new[]{"rawKeyDown","keyUp"}){
            var message=new {type=phase,key=key,windowsVirtualKeyCode=code,modifiers=modifiers};
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",serializer.Serialize(message));
        }
    }
    async void RunTest(double scale) {
        try {
            const string siteButtons = "['editor','market'].every(id=>$('#'+id).closest('header') && $('#'+id).offsetWidth && $('#'+id).onclick) && !/官方编辑器|主题市场/.test($('#links').textContent) && $('header').scrollWidth<=$('header').clientWidth";
            ClientSize = new Size((int)(1340*scale),(int)(835*scale));
            await Wait("data.current && !busy && gallery.children.length && !rendering && $('#nativeImage img').naturalWidth>0");
            await Wait("preview&&!creator&&!$('#allPhotos')&&$('#worksPanel').hidden&&stage.hidden&&data.items.every(t=>t.installed&&!t.project)");
            await Wait(siteButtons);
            await CaptureUI("browser");
            await Wait("$('.search').nextElementSibling===$('#refresh')&&$('#searchKey').textContent==='Ctrl+F'&&$('#refresh').title.includes('F5')&&$('#rename').title.includes('F2')&&$('#openRoom').title.includes('Ctrl+T')");
            await Script("q.value='WTM';$('#refresh').focus()");
            await PressKey("f",70,2);
            await Wait("document.activeElement===q&&q.selectionStart===0&&q.selectionEnd===3");
            await Script("q.value='';window.scanBefore=lastScan");
            await PressKey("F5",116);
            await Wait("!busy&&!rendering&&lastScan>scanBefore");
            await PressKey(",",188,2);
            await Wait("!settingsPane.hidden");
            await Script("$('#keyTab').click()");
            await Wait("!$('#keyPrefs').hidden&&$$('#keyList button').length===5");
            await CaptureUI("shortcuts");
            await Script("$('[data-action=search]').click()");
            await PressKey("F2",113);
            await Wait("$('#keyHint').classList.contains('conflict')&&$('#keyHint').textContent.includes('重命名')");
            await PressKey("Escape",27);
            await Wait("!settingsPane.hidden&&!$('.listening')&&!$('#keyHint').classList.contains('conflict')");
            await Script("$('[data-action=search]').click()");
            await PressKey("k",75,2);
            await Wait("$('[data-action=search]').textContent==='CtrlK'");
            await Script("$('#saveOptions').click()");
            await Wait("!busy&&settingsPane.hidden&&$('#searchKey').textContent==='Ctrl+K'");
            await PressKey("f",70,2);
            await Wait("document.activeElement!==q");
            await PressKey("k",75,2);
            await Wait("document.activeElement===q");
            await Script("$('#settings').click();$('#keyTab').click();$('#keyReset').click();$('#discard').click()");
            await Wait("settingsPane.hidden&&$('#searchKey').textContent==='Ctrl+K'");
            await Script("$('#settings').click();$('#keyTab').click();$('#keyReset').click();$('#saveOptions').click()");
            await Wait("settingsPane.hidden&&!busy&&!rendering&&$('#searchKey').textContent==='Ctrl+F'");
            await DragText("#paneTitle");
            await DragText("#paneVersion .statusTag");
            await DragText("#gallery .labels time");
            await DragText("#gallery .labels .version");
            await Script("getSelection().removeAllRanges()");
            await PressKey("t",84,2);
            await Wait("!room.hidden&&!roomPending&&document.activeElement===roomText&&roomState.values.theme===data.current");
            await PressKey("f",70,2);
            await Wait("!room.hidden&&document.activeElement===roomText");
            await Script("roomText.value='试打内容';const row=$('#roomList [aria-pressed=true]');(row.nextElementSibling||row.previousElementSibling).click()");
            await Wait("!roomPending&&roomState.values.theme!==data.current&&document.activeElement===roomText");
            await Script("$('#roomControls [data-value=vertical]').click()");
            await Wait("!roomPending&&roomState.values.layout==='vertical'");
            await Script("$('#roomCount').value='9';$('#roomCount').dispatchEvent(new Event('change',{bubbles:true}))");
            await Wait("!roomPending&&roomState.values.count===9");
            await Wait("rules.textContent.startsWith('01\\n02')&&!paper.classList.contains('dark')");
            await Script(@"window.initialSide=$('#roomSide').offsetWidth;window.initialRoomStyle=roomState.values.style;
                roomText.value='试打内容\n春风又绿江南岸，明月何时照我还。\n\nWindInput Theme Manager';
                roomText.setSelectionRange(2,2)");
            await CaptureUI("room");
            await NavMouse("mousePressed","$('#paperTone [data-tone=dark]')");
            await NavMouse("mouseReleased","$('#paperTone [data-tone=dark]')");
            await Wait("paper.classList.contains('dark')&&document.activeElement===roomText&&roomText.selectionStart===2&&roomState.values.style===initialRoomStyle");
            await CaptureUI("dark-room");
            await NavMouse("mousePressed","roomSplit");
            await NavMouse("mouseMoved","roomText");
            await NavMouse("mouseReleased","roomText");
            await Wait("$('#roomSide').offsetWidth>initialSide+50&&roomText.offsetWidth>=320");
            await Script("roomSplit.dispatchEvent(new KeyboardEvent('keydown',{key:'Home'}))");
            await Wait("$('#roomSide').scrollWidth<=$('#roomSide').clientWidth&&$('#roomSide').offsetWidth===+roomSplit.getAttribute('aria-valuemin')");
            await Script(@"roomText.value='长句换行。'.repeat(180)+'\n'+'试打\n'.repeat(65);roomText.scrollTop=roomText.scrollHeight");
            await Wait("roomText.scrollTop>0&&+rules.textContent.split('\\n')[0]>20&&Math.abs(parseFloat(getComputedStyle(roomText).paddingTop)+(+rules.textContent.split('\\n')[0]-1)*parseFloat(getComputedStyle(roomText).lineHeight)-roomText.scrollTop-new DOMMatrix(getComputedStyle(rules).transform).m42)<1");
            await CaptureUI("scrolled");
            await Script("roomSplit.dispatchEvent(new MouseEvent('dblclick'));$('#roomClear').click();$('#paperTone [data-tone=light]').click();roomText.value='试打内容'");
            await Wait("$('#roomSide').offsetWidth===initialSide&&rules.textContent.startsWith('01\\n02')&&!paper.classList.contains('dark')");
            RoomFocus(false);
            await Wait("roomState.paused&&roomText.readOnly");
            RoomFocus(true);
            await Wait("!roomState.paused&&!roomText.readOnly&&roomState.values.count===9&&roomText.value==='试打内容'");
            await Script("$('#roomReset').click()");
            await Wait("!roomPending&&roomState.values.theme===data.current&&roomState.values.count===5");
            await Script("$('#roomClear').click();window.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',isComposing:true}))");
            await Wait("!room.hidden&&!roomClosing&&!roomText.value");
            await Script("window.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
            await Wait("room.hidden&&!roomClosing&&!busy&&!rendering");
            await Wait("$('header').firstElementChild===$('.search')&&$('#import').offsetHeight<=$('#refresh').offsetHeight");
            string[] packages=Directory.GetFiles(output,"*.wtheme");
            await Script(@"const img=$('#gallery .preview img'),files=new DataTransfer();
                files.items.add(new File(['preview'],'theme.png',{type:'image/png'}));
                if(img.draggable||img.dispatchEvent(new DragEvent('dragstart',{dataTransfer:files,cancelable:true,bubbles:true})))
                    throw Error('Internal preview started a native drag')");
            await NavMouse("mousePressed","gallery.children[0].querySelector('.preview')");
            await NavMouse("mouseMoved","gallery.children[1].querySelector('.preview')");
            await Wait("dropHint.hidden&&!groupDrag&&!$('.themeLift')");
            await NavMouse("mouseReleased","gallery.children[1].querySelector('.preview')");
            foreach(string phase in new[]{"dragEnter","dragOver","drop"}){
                var message=new {type=phase,x=420,y=300,data=new {items=new object[0],files=packages,dragOperationsMask=1}};
                await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchDragEvent",serializer.Serialize(message));
                if(phase=="dragOver")await Wait("!$('#dropHint').hidden");
            }
            await Wait("modal.open&&!busy&&$('#dropHint').hidden&&$('#acceptJob')&&$('#content').innerText.includes('WTM·拖入测试')");
            if(packages.Length==2){
                await Wait("$('#content [data-replace]')&&!$('#content [data-replace]').checked&&$('#acceptJob').textContent.includes('1 款')");
                await Script("$('#content [data-replace]').click()");
                await Wait("$('#acceptJob').textContent.includes('含覆盖 1 款')");
            }
            await CaptureUI("drop-confirm");
            await Script("$('#cancelJob').click()");
            await Wait("$('[data-section=authors]')&&!$('[data-section=series]')&&data.settings.navigation.authors.sort==='most'");
            await Script("const a=$('[data-section=authors] .navItem');a.scrollIntoView({block:'center'});window.firstAuthor=a.dataset.scope");
            await NavMouse("mousePressed","$('.categoryRows button')");
            await NavMouse("mouseReleased","$('.categoryRows button')");
            await Wait("scope===firstAuthor&&matching().length>0&&matching().every(t=>authorKey(t)===scope)");
            await Script("choose('all');$('[data-sort-category=authors]').click()");
            await Wait("$('#sort-authors').matches(':popover-open')&&document.activeElement.dataset.navOrder==='most'");
            await CaptureUI("author-sort");
            await NavMouse("mousePressed","$('#sort-authors [data-nav-order=least]')");
            await NavMouse("mouseReleased","$('#sort-authors [data-nav-order=least]')");
            await Wait("data.settings.navigation.authors.sort==='least'&&+$('.categoryRows small').innerText===Math.min(...$$('.categoryRows small').map(x=>+x.innerText))");
            await Script("const sample=[{author:' A',updated:1},{author:'a',updated:7},{author:'B',updated:4},{}]; for(const [sort,want] of [['recent','a:a'],['oldest','a:b'],['most','a:a']]){const out=categoryItems('authors',sample,{sort,order:[]});if(out.length!==3||out[0].key!==want)throw Error(sort)}");
            if(await web.CoreWebView2.ExecuteScriptAsync("$$('.categoryRows button').length>1")=="true"){
                await Script("const a=$('.categoryRows button');a.scrollIntoView({block:'center'});window.moved=a.dataset.scope");
                await NavMouse("mousePressed","$('.categoryRows button')");
                await NavMouse("mouseMoved","$$('.categoryRows button')[1]");
                await NavMouse("mouseReleased","$$('.categoryRows button')[1]");
            }
            await Wait("!window.moved||data.settings.navigation.authors.sort==='manual'&&$$('.categoryRows button')[1].dataset.scope===moved&&scope==='all'");
            await Script("$('#newGroup').click()");
            await Wait("!modal.open&&document.activeElement===$('#groupDraft input')");
            await CaptureUI("inline-group");
            await Script("$('#groupDraft input').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
            await Wait("!$('#groupDraft')&&!data.groups.length");
            await Script("$('#newGroup').click();const input=$('#groupDraft input');input.value='测试分组';input.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
            await Wait("!busy&&!modal.open&&!$('#groupDraft')&&activeGroup()?.name==='测试分组'&&(!window.moved||data.settings.navigation.authors.order[1]===moved)");
            await PressKey("F2",113);
            await Wait("!modal.open&&$('#groupDraft input').value==='测试分组'&&$('#groupDraft').previousElementSibling.hidden&&document.activeElement.selectionEnd===4");
            await Script("$('#groupDraft input').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
            await Wait("!$('#groupDraft')&&activeGroup().name==='测试分组'&&!$('.navItem.selected').hidden");
            await Script("$('#rename').click();const n=$('#groupDraft input');n.value='日常主题';n.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
            await Wait("!busy&&!modal.open&&!$('#groupDraft')&&activeGroup()?.name==='日常主题'&&$('#heading').textContent==='日常主题'");
            await Script("choose('all');groups(byId.get(data.current));$('#addGroup').click();$('#pickerDraft input').value='收藏夹';$('#pickerDraft button').click()");
            await Wait("!busy&&modal.open&&!$('#pickerDraft')&&$$('.groupRow input')[1]?.checked");
            await Script("$('#done').click();nav.scrollTop=0");
            await Script("const gid=data.groups[1].id;window.testGroup='g:'+gid;run(async()=>{for(const t of data.items.filter(t=>t.id!==data.current).slice(0,3)){setState(await send('member',{gid,key:t.id,on:true}))}choose(testGroup)})");
            await Wait("!busy&&scope===testGroup&&gallery.children.length===4&&!rendering&&!$('#phrase').disabled");
            await Script("window.beforeMove=matching().map(t=>t.id);window.selectedBefore=selected");
            await DragText("#gallery article:not(.focused) .labels strong span");
            await Wait("selectedBefore===selected&&matching()[0].id===beforeMove[0]&&!picks.size");
            await Script(@"getSelection().removeAllRanges();
                window.slotPoint=(i,x=.5,y=.5)=>{
                    const r=gallery.children[i].getBoundingClientRect();
                    return {getBoundingClientRect:()=>({left:r.left+r.width*x,top:r.top+r.height*y,width:0,height:0})};
                };
                window.dest=slotPoint(2,.73,.45)");
            await NavMouse("mousePressed","gallery.children[0].querySelector('.preview')");
            await NavMouse("mouseMoved","dest");
            await Wait("groupDrag?.to===2&&$('.themeLift article')&&$('.groupSlot')&&dropHint.hidden&&!canDrop()&&matching()[0].id===beforeMove[0]");
            await Wait("reduceGroupMotion.matches||[1,2].every(i=>groupSlides.has(gallery.children[i]))");
            await CaptureUI("group-drag");
            await Script(@"const r=groupDrag.lift.getBoundingClientRect();
                if(Math.abs(r.left+groupDrag.grabX-groupDrag.x)>1||Math.abs(r.top+groupDrag.grabY-groupDrag.y)>1)
                    throw Error('Card detached from mouse');
                window.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
            await NavMouse("mouseReleased","dest");
            await Wait("!groupDrag&&!$('.themeLift')&&!$('.groupSlot')&&matching().every((t,i)=>t.id===beforeMove[i])&&selectedBefore===selected");
            await Wait("!gallery.getAnimations({subtree:true}).some(a=>a.effect.target.parentNode===gallery)");
            await Script("window.dest=slotPoint(1,.68,.48)");
            await NavMouse("mousePressed","gallery.children[0].querySelector('.preview')");
            await NavMouse("mouseMoved","dest");
            await NavMouse("mouseReleased","dest");
            await Wait("!groupDrag&&sort.value==='custom'&&matching()[1].id===beforeMove[0]&&matching()[0].id===beforeMove[1]&&selectedBefore===selected");
            await Script("choose('all');if(sort.value==='custom')throw Error('sort leaked');choose(testGroup);$('#phrase').click()");
            await Wait("modal.open&&!$('#phAccept').disabled&&$('#phName').value==='收藏夹'&&$('#phText').value.includes('|'+beforeMove[1]+'|'+beforeMove[0]+'|')&&$('#phList').children.length===4");
            await Script("$('#phName').value='常用深色主题';$('#phWeight').value=1800;$('#phPosition').value=3;$('#phCode').value='abc';$('#phCode').dispatchEvent(new Event('input'));$('.phraseDetails').open=true");
            await Wait("!$('#phAccept').disabled&&$('#phText').value.startsWith('$CC(\\\"【常用深色主题】')");
            await CaptureUI("phrase");
            await Script("$('#phCancel').click();$('#names').click()");
            await Wait("!modal.open&&gallery.children.length===4&&view==='names'");
            await DragText(".nameRow span");
            await Wait("!picks.size&&matching()[0].id===beforeMove[1]");
            await Script("getSelection().removeAllRanges();window.dest=slotPoint(1)");
            await NavMouse("mousePressed","({getBoundingClientRect:()=>{const r=gallery.children[0].getBoundingClientRect();return {left:r.right-4,width:0,top:r.top,height:r.height}}})");
            await NavMouse("mouseMoved","dest");
            await Wait("groupDrag?.to===1&&$('.themeLift .nameRow')&&dropHint.hidden");
            await NavMouse("mouseReleased","dest");
            await Wait("!busy&&!picks.size&&matching()[0].id===beforeMove[0]&&matching()[1].id===beforeMove[1]");
            await Script("window.fullKeys=matching().map(t=>t.id);window.filterTest=matching()[0].title;q.value=filterTest;render(true);$('#phrase').click()");
            await Wait("!$('#phAccept').disabled&&$('#phList').children.length===4&&(matching().length===4||$('#phNote').innerText.includes('筛选外'))");
            await Script("$('#phCancel').click();q.value='';sort.value='name';sort.onchange();sort.value='custom';sort.onchange();run(async()=>setState(await send('refresh')))");
            await Wait("!busy&&sort.value==='custom'&&JSON.stringify(matching().map(t=>t.id))===JSON.stringify(fullKeys)");
            await Script("$('#compact').click();choose('all');details(byId.get(data.current));nav.scrollTop=0");
            await Wait("!rendering&&!busy&&$('#nativeImage img').naturalWidth>0");
            await Wait("$('#import').offsetWidth>0 && $('#paneActions [data-single=backup]') && !$('#magnify') && when(1767225600000,true).length===10");
            await Script("$('#names').click();installFilter.value='removable';installFilter.onchange();$('#allNames').click()");
            await Wait("pane.hidden && !$('#batchBar').hidden && !gallery.querySelector('img') && picks.size===matching().length && [...picks].every(k=>removable(byId.get(k)))");
            if(await web.CoreWebView2.ExecuteScriptAsync("Boolean(picks.size)")=="true"){
                await Script("$('#uncheck').click();$('.nameRow input').click();$('[data-batch=remove]').click()");
                await Wait("modal.open&&!busy&&$('#acceptJob')&&$('#content').innerText.includes('自动备份')");
                await CaptureUI("remove");
                await Script("$('#cancelJob').click()");
            }
            await Script("$('#compact').click()");
            await Wait("!modal.open&&!pane.hidden&&gallery.querySelector('article')&&!picks.size&&!rendering");
            await Script("$('#hidePane').click();const el=$$('#gallery article').filter(e=>e.dataset.key!==data.current&&e.offsetTop===$('#gallery article').offsetTop).at(-1);window.cardKey=el.dataset.key;window.cardRect=el.querySelector('.preview').getBoundingClientRect()");
            const string point="({getBoundingClientRect:()=>cardRect})";
            await NavMouse("mousePressed",point);
            await NavMouse("mouseReleased",point);
            await Wait("!pane.hidden && !big.open && !$('#useTheme').disabled && data.current!==selected");
            await NavMouse("mousePressed",point,2);
            await NavMouse("mouseReleased",point,2);
            await Wait("big.open&&selected===cardKey&&$('#large img').naturalWidth>0&&$('#stageTitle').textContent===titleOf(byId.get(selected))");
            await Script("$('#stageClose').click()");
            foreach(int clicks in new[]{1,2}){
                await NavMouse("mousePressed","$('#gallery .preview')",clicks);
                await NavMouse("mouseReleased","$('#gallery .preview')",clicks);
            }
            await Wait("big.open&&$('#large img').naturalWidth>0&&selected===$('#gallery article').dataset.key");
            await Script("big.close()");
            await Script("$('#collapseNav').click();$('#grid').click()");
            await Wait("aside.offsetWidth===60 && !rendering && $('.gridInfo').offsetHeight>0");
            await CaptureUI("rail");
            await DragText("#gallery .gridInfo p span");
            await DragText("#gallery .gridInfo .tags span");
            await Script("getSelection().removeAllRanges();$('#scroll').scrollTop=0");
            await Script("$('#settings').click();$('#creator').click();$('#authorName').value='demo';$('#authorName').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
            await Wait("settingsPane.hidden&&!aside.hidden&&aside.offsetWidth===60&&!creator&&!modal.open");
            await Script("$('[data-sort-category=authors]').click()");
            await Wait("$('#sort-authors').matches(':popover-open')&&$('#sort-authors').getBoundingClientRect().left>=8&&document.activeElement.matches('[aria-checked=true]')");
            await Script("document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'Home',bubbles:true}));if(document.activeElement.dataset.navOrder!=='most')throw Error('sort keyboard');$('#sort-authors').hidePopover()");
            await Script("$('#collapseNav').click();$('#compact').click();resizeSide(222);saveSide()");
            await Wait("aside.offsetWidth===222&&!rendering && $('#paneActions').scrollWidth<=$('#paneActions').clientWidth");
            // --reload is only used inside a disposable source export.
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"--reload")>=0 && File.Exists(Path.Combine(root,"checks","disposable"))) {
                var css=Path.Combine(root,"desktop","mode.css");
                var code=Path.Combine(root,"desktop","mode.js");
                await Script("window.firstRender=1;quantity.value='7';q.value=byId.get(selected).title;render(true)");
                File.AppendAllText(css,"\n:root{--reload-check:yes}");
                await Wait("window.firstRender===1 && getComputedStyle(document.body).getPropertyValue('--reload-check')==='yes'");
                File.AppendAllText(code,"\nwindow.nextRender=1;");
                await Wait("window.nextRender===1 && !window.firstRender && q.value && quantity.value==='7' && !busy");
                await Script("q.value='';render(true)");
                File.WriteAllText(Path.Combine(output,"reload-result.txt"),"PASS");
            }
            await Script("$('#nativeImage img').click();$('#stageNext').click();$('#stageQuantity').value='8';$('#stageQuantity').dispatchEvent(new Event('change'))");
            await Wait("big.open && $('#large img').naturalWidth>0 && quantity.value==='8'");
            await Wait("$('#stageDesc').textContent===byId.get(selected).description && $('#stageTags').children.length===byId.get(selected).tags.length");
            await CaptureUI("big");
            await Script("$('[data-stage-style=dark]').click()");
            await Wait("big.classList.contains('night')&&$('#large img').naturalWidth>0");
            await CaptureUI("big-dark");
            await Script("$('#stageFocus').click();$('[data-stage-layout=vertical]').click()");
            await Wait("big.classList.contains('focusArt')&&layout==='vertical'&&$('#large img').naturalWidth>0&&!$('#stageInfo').offsetHeight");
            await CaptureUI("big-focus");
            await Script("$('#stageFocus').click();$('[data-stage-style=light]').click();$('[data-stage-layout=horizontal]').click()");
            await Wait("!big.classList.contains('night')&&$('#large img').naturalWidth>0");
            await Script(@"
                const info=$('#stageInfo'), desc=$('#stageDesc');
                const imageStyle=getComputedStyle($('#large img'));
                if(imageStyle.userSelect!=='none'||imageStyle.webkitUserDrag!=='none'||
                   getComputedStyle(desc).userSelect!=='text'||$$('.stageCenter button').some(b=>getComputedStyle(b).userSelect!=='none'))
                    throw Error('Unexpected selection or drag behavior in large preview');
                const center=el=>{const r=el.getBoundingClientRect();return r.top+r.height/2};
                const check=()=>{
                    for(const btn of [$('#stagePrev'),$('#stageNext')]){
                        const r=btn.getBoundingClientRect(), y=center(btn);
                        if(Math.abs(y-center(big))>.5||!btn.contains(document.elementFromPoint(r.left+r.width/2,y)))
                            throw Error('Arrow position '+btn.id+' '+y+' / '+center(big));
                    }
                };
                check();info.hidden=true;check();
                info.hidden=false;desc.textContent='多行描述'.repeat(100);check();
                $('#stagePrev').click();check();$('#stageNext').click();check();
            ");
            await Script("big.close();$('#settings').click()");
            await Wait("!modal.open&&!settingsPane.hidden&&!aside.hidden&&$('main').hidden&&$('#sourcePanel').hidden&&settingsPane.getBoundingClientRect().left===aside.getBoundingClientRect().right&&settingsPane.getBoundingClientRect().right===innerWidth");
            await Wait("$('#wtmInfo p').innerText.startsWith('WTM 是清风输入法的主题浏览与管理工具。')&&$('#settings').getAttribute('aria-expanded')==='true'&&!canDrop()");
            await Wait("$('#wtmInfo').innerText.includes('清风输入法主题管理器') && $('#wtmInfo').innerText.includes('WindInput Theme Manager') && $('#wtmInfo').innerText.includes('WTM') && $('#wtmInfo img').naturalWidth>0 && !document.body.innerText.includes('{{WTM_')");
            await Wait("$('#dataDir').readOnly && $('#dataDir').value && $('#dataDir').value===data.settings.dataDir");
            await CaptureUI("settings");
            await Script("$('#creator').click()");
            await Wait("!$('#sourcePanel').hidden");
            await CaptureUI("enable");
            await Script("$('#fontTab').click()");
            await Wait("!$('#fontsReady').hidden && fontList");
            await Script("const k=Object.keys(fontList).find(k=>fontList[k].length>1);if(k){$('#uiFamily').value=k;$('#uiFamily').onchange();$('#axisList input').value='550';$('#axisList input').dispatchEvent(new Event('input'))} $('#candidateFont').value=Object.keys(fontList).find(k=>k.includes('Noto Sans SC'))||'';$('#candidateFont').onchange();$('#weight').value=560;$('#weight').dispatchEvent(new Event('input'));$('#points').value=32;$('#points').dispatchEvent(new Event('input'))");
            await CaptureUI("fonts");
            await Script("$('#generalTab').click()");
            if(await web.CoreWebView2.ExecuteScriptAsync("Boolean($('#workspacePath').value)")=="true") {
                await Script("$('#saveOptions').click()");
                await Wait("settingsPane.hidden&&!aside.hidden&&aside.offsetWidth===222&&creator&&$('#allPhotos')&&!busy&&!rendering&&collection?.images");
                await Wait("$('#toast').hidden");
                await Wait("data.settings.font.points===32 && data.settings.font.weight===560 && data.settings.sidebar.width===222");
                await Wait("$$('#versions small').map(x=>x.textContent).join(',')==='安装版,工程版' && !/留存包|查看包版本/.test($('#links').textContent)");
                await Wait(siteButtons);
                await CaptureUI("creator");
                if(await web.CoreWebView2.ExecuteScriptAsync("Boolean($('[data-section=series]'))")=="true") {
                    await Wait("data.settings.navigation.series.sort==='most'&&(!window.moved||data.settings.navigation.authors.sort==='manual')");
                    await Script("$('[data-fold=authors]').click();$('[data-section=series]').scrollIntoView()");
                    await CaptureUI("series-list");
                    await Script("$('[data-sort-category=series]').click()");
                    await Wait("$('#sort-series').matches(':popover-open')&&document.activeElement.dataset.navOrder==='most'");
                    await Script("$('#sort-series [data-nav-order=recent]').click()");
                    await Wait("$('.categoryRows').hidden&&data.settings.navigation.series.sort==='recent'");
                    await CaptureUI("series");
                    await Script("$('[data-fold=authors]').click();nav.scrollTop=0");
                }
                await Script("$('#allPhotos').click()");
                await Wait("!albumView.hidden && !busy && overview?.length && wall.querySelector('img')?.naturalWidth>0");
                await CaptureUI("collection");
                if(await web.CoreWebView2.ExecuteScriptAsync("overview.some(x=>x.saved && x.category==='过程' && x.version)")=="true") {
                    await Script("$('#photoFilters [data-category=工程留存]').click();const x=filteredPhotos.find(x=>x.category==='过程'&&x.version);viewPhoto(x.id);$('#goWork').click()");
                    await Wait("!busy && collection?.canSave && collection.images?.some(x=>x.saved && x.category==='过程')");
                    await Script("$('#browsePhotos').click()");
                    await Wait("!$('#openSaved').hidden && $('#addPhotos').offsetWidth>0");
                    await Script("$('#addPhotos').click()");
                    await Wait("modal.open && modal.innerText.includes('/previews/') && $('#saveAs').options.length===2");
                    await Script("modal.close()");
                }
                await Script("leaveAlbum();$('#settings').click();$('#reader').click();$('#saveOptions').click()");
                await Wait("!creator&&!busy&&!modal.open&&!collection&&stage.hidden&&!$('#allPhotos') && $('#nativeImage img').naturalWidth>0");
            } else await Script("$('#discard').click()");
            MinimumSize = Size.Empty;
            ClientSize = new Size((int)(850*scale),(int)(590*scale));
            await Wait("!rendering&&$('#nativeImage img').naturalWidth>0");
            await Wait("$('#toast').hidden");
            await CaptureUI("small");
            await Script("$('#settings').click();$('#creator').click()");
            await CaptureUI("small-settings");
            await Script("$('#exitSettings').click();styleText(document.documentElement,{ui:'',size:18,axes:{}});resizeSide(156);$('#settings').click();$('#creator').click()");
            await Wait("!settingsPane.hidden&&!modal.open&&$('#prefScroll').scrollWidth<=$('#prefScroll').clientWidth&&$('main').hidden&&settingsPane.offsetWidth+aside.offsetWidth===innerWidth");
            await CaptureUI("large-settings");
            await Script("$('#keyTab').click()");
            await Wait("$('#prefScroll').scrollWidth<=$('#prefScroll').clientWidth&&$('.prefHeading').scrollWidth<=$('.prefHeading').clientWidth");
            await CaptureUI("large-shortcuts");
            await Script("$('#discard').click()");
            await Wait("settingsPane.hidden&&aside.offsetWidth===156&&!creator");
            await Script("$('#settings').click();$('#settings').click()");
            await Wait("settingsPane.hidden&&!$('main').hidden&&$('#settings').getAttribute('aria-expanded')==='false'");
            await Script("$('#settings').click();nav.querySelector('[data-scope=all]').click()");
            await Wait("settingsPane.hidden&&!$('main').hidden&&scope==='all'&&!busy");
            await Wait("$('#paneActions').scrollWidth<=$('#paneActions').clientWidth && $('.brand>div').scrollWidth<=$('.brand>div').clientWidth");
            await Wait(siteButtons);
            await CaptureUI("large-ui");
            await Script("$('#openRoom').click()");
            await Wait("!room.hidden&&!roomPending&&$('.roomSide').scrollWidth<=$('.roomSide').clientWidth&&roomText.offsetHeight>270");
            await CaptureUI("small-room");
            await Script("roomSplit.dispatchEvent(new KeyboardEvent('keydown',{key:'Home'}))");
            await Wait("$('#roomSide').scrollWidth<=$('#roomSide').clientWidth&&$('#roomSide').offsetWidth===+roomSplit.getAttribute('aria-valuemin')");
            await Script("roomSplit.dispatchEvent(new KeyboardEvent('keydown',{key:'End'}))");
            await Wait("$('.roomDesk').scrollWidth<=$('.roomDesk').clientWidth&&roomText.offsetHeight>270&&$('#roomSide').offsetWidth===+roomSplit.getAttribute('aria-valuemax')");
            await CaptureUI("min-paper");
            await Script("$('#roomExit').click()");
            await Wait("room.hidden&&!roomClosing&&!busy&&!rendering&&$('#nativeImage img').naturalWidth>0");
            await Script("$('#nativeImage').click()");
            await Wait("big.open&&$('#large img').naturalWidth>0&&big.scrollWidth<=big.clientWidth&&big.scrollHeight<=big.clientHeight");
            await CaptureUI("big-small");
            await Script("big.close()");
            await Script("$('[data-sort-category=authors]').click()");
            await Wait("$('#sort-authors').matches(':popover-open')&&document.activeElement.matches('[aria-checked=true]')&&$('#sort-authors').getBoundingClientRect().bottom<=innerHeight&&$('#sort-authors').scrollWidth<=$('#sort-authors').clientWidth");
            await CaptureUI("large-sort");
            await Script("$('#sort-authors').hidePopover()");
            await Script("$('#names').click();$('.nameRow input').click()");
            await Wait("picks.size===1&&!$('#batchBar').hidden&&$('#batchBar').scrollWidth<=$('#batchBar').clientWidth && !gallery.querySelector('img') && pane.hidden");
            foreach(int clicks in new[]{1,2}){
                await NavMouse("mousePressed","$('.nameRow span')",clicks);
                await NavMouse("mouseReleased","$('.nameRow span')",clicks);
            }
            await Wait("big.open&&$('#large img').naturalWidth>0&&picks.size===1&&view==='names'");
            await Script("big.close()");
            await CaptureUI("names");
            File.WriteAllText(Path.Combine(output,"ui-result.txt"),"PASS");
            Close();
        } catch(Exception err) {TestFailure(err.ToString());}
    }
}
