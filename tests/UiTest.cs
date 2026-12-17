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
        throw new Exception("Timeout "+condition+" / "+await web.CoreWebView2.ExecuteScriptAsync("[innerWidth,innerHeight,document.visibilityState,rendering,images.size,requests.size,visible.size,document.querySelectorAll('.missing').length,aside.offsetWidth,pane.offsetWidth,!!drag,$$('nav,.navItem span,.navTitle,.connection,.brand>div,#paneBody,#paneActions,.detailBar,.toolbar,#stepper').filter(el=>el.scrollWidth>el.clientWidth||el.matches('.navItem span,.navTitle,.connection,.brand>div')&&el.scrollHeight>el.clientHeight).map(el=>[el.id||el.className,el.clientWidth,el.scrollWidth,el.clientHeight,el.scrollHeight]),document.body.innerText.slice(0,180)]"));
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
    async Task SideMouse(string button) {
        foreach(var type in new[]{"mousePressed","mouseReleased"}) {
            var args=serializer.Serialize(new {type=type,button=button,buttons=type=="mouseReleased"?0:button=="back"?8:16,x=450,y=250,clickCount=1});
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",args);
        }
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
            const string themeSurfaces = @"[$('#gallery article'),pane,$('.search')].every(el=>
                getComputedStyle(el).backgroundColor!=='rgb(255, 255, 255)')";
            await Wait(themeSurfaces);
            const string visibleCards = @"$$('#gallery article').filter(el=>el.getBoundingClientRect().bottom<=$('#scroll').getBoundingClientRect().bottom+1).length";
            await Wait(visibleCards+">=Math.min(20,gallery.children.length)");
            await Script("q.focus()");
            const string quietFocus = @"document.activeElement===q&&getComputedStyle($('.search')).boxShadow==='none'&&
                getComputedStyle($('.navItem.selected')).boxShadow==='none'&&
                $$('[role=separator]').every(el=>getComputedStyle(el,'::before').content==='none'&&getComputedStyle(el,'::after').content==='none')";
            await Wait(quietFocus);
            await CaptureUI("browser");
            await Script(@"window.scrollBox=$('#scroll');window.scrollW=scrollBox.clientWidth;
                window.thumbVisible=el=>getComputedStyle(el,'::-webkit-scrollbar-thumb').backgroundColor!=='rgba(0, 0, 0, 0)';
                if(scrollBox.scrollHeight>scrollBox.clientHeight)scrollBox.scrollTop=40");
            if(await web.CoreWebView2.ExecuteScriptAsync("scrollBox.scrollTop>0")=="true"){
                await Wait("thumbVisible(scrollBox)&&!thumbVisible($('#paneBody'))&&parseFloat(getComputedStyle(scrollBox,'::-webkit-scrollbar').width)<=5");
                await CaptureUI("scroll-active");
                await Wait("!thumbVisible(scrollBox)&&scrollBox.clientWidth===scrollW");
                await Script("scrollBox.scrollTop=0");
            }
            const string sidebarFits = @"nav.scrollWidth<=nav.clientWidth && !sidebar.collapsed &&
                $$('.navItem span,.navTitle,.connection,.brand>div').filter(el=>el.getClientRects().length)
                  .every(el=>el.scrollWidth<=el.clientWidth && el.scrollHeight<=el.clientHeight) &&
                $$('.navItem').filter(row=>row.getClientRects().length).every(row=>{
                  const label=row.querySelector('span'),count=row.querySelector('small');
                  const m=row.firstElementChild.getBoundingClientRect(),r=label.getBoundingClientRect();
                  return m.width>0 && r.width>0 && m.right<=r.left && parseFloat(getComputedStyle(label).fontSize)>=11 &&
                    (!count||count.offsetWidth>0&&r.right<=count.getBoundingClientRect().left) && row.scrollWidth<=row.clientWidth+1;
                }) &&
                $('#status').offsetWidth && $('#brandMode').offsetWidth && $('.navItem span').offsetWidth";
            await NavMouse("mousePressed","split");
            await NavMouse("mouseMoved","({getBoundingClientRect:()=>({left:39,top:200,width:2,height:4})})");
            await NavMouse("mouseReleased","split");
            await Wait("aside.offsetWidth===88&&!drag&&!requests.size&&"+sidebarFits);
            await Script("split.focus()");
            await PressKey("ArrowLeft",37);
            await Wait("aside.offsetWidth===88&&!sidebar.collapsed");
            await PressKey("ArrowRight",39);
            await Wait("aside.offsetWidth===100");
            await PressKey("Home",36);
            await Wait("aside.offsetWidth===88");
            await PressKey("Enter",13);
            await Wait(@"aside.offsetWidth===60&&getComputedStyle($('#newGroup').parentElement).fontSize==='0px'&&
                $$('.navItem').filter(row=>row.getClientRects().length).every(row=>row.firstElementChild.getBoundingClientRect().width>0&&!row.querySelector('span').offsetWidth)");
            await PressKey("Enter",13);
            await Wait("aside.offsetWidth===88&&!requests.size");
            await Script("q.focus();refresh()");
            await Wait("!busy&&!rendering&&data.settings.sidebar.width===88&&"+sidebarFits);
            await CaptureUI("sidebar-min");
            await Script(@"const all=nav.querySelector('[data-scope=all] small'),fav=nav.querySelector('[data-scope=fav] small');
                all.textContent='128';fav.textContent='3'");
            const string alignedCounts=@"$$('#mainNav > .navItem span,nav > .navItem span').every(el=>el.offsetHeight<=parseFloat(getComputedStyle(el).lineHeight)+1) &&
                new Set($$('.navItem small').filter(el=>el.offsetWidth).map(el=>Math.round(el.getBoundingClientRect().right))).size===1 &&
                new Set($$('.navItem span').filter(el=>el.offsetWidth).map(el=>Math.round(el.getBoundingClientRect().left))).size===1";
            await Wait(alignedCounts+"&&"+sidebarFits);
            await CaptureUI("sidebar-counts");
            await Script("renderNav()");
            const string paneFits = @"!pane.hidden && $('.library').clientWidth>=375 &&
                [$('#paneBody'),$('#paneActions'),$('.detailBar'),$('.toolbar'),$('#stepper')].every(el=>el.scrollWidth<=el.clientWidth+1)";
            await Script(@"window.autoPane=pane.offsetWidth;window.activeBeforeResize=selected;
                window.detailTarget={getBoundingClientRect:()=>{const r=paneSplit.getBoundingClientRect();
                return {left:r.left-108,top:r.top,width:r.width,height:r.height}}}");
            await NavMouse("mousePressed","paneSplit");
            await NavMouse("mouseMoved","detailTarget");
            await NavMouse("mouseReleased","paneSplit");
            await Wait("!drag&&!requests.size&&pane.offsetWidth===autoPane+108&&selected===activeBeforeResize&&"+paneFits);
            await Script("window.wider=pane.offsetWidth;refresh()");
            await Wait("!busy&&!rendering&&data.settings.paneWidth===wider&&data.settings.sidebar.width===88");
            await CaptureUI("details-wide");
            await Script("$('#hidePane').click()");
            await Wait("pane.hidden&&!paneSplit.offsetWidth");
            await Script("$('#togglePane').click();paneSplit.focus()");
            await Wait("pane.offsetWidth===wider");
            await PressKey("ArrowRight",39);
            await Wait("pane.offsetWidth===wider-12&&selected===activeBeforeResize");
            await PressKey("ArrowLeft",37);
            await Wait("pane.offsetWidth===wider&&selected===activeBeforeResize");
            ClientSize=new Size((int)(850*scale),(int)(590*scale));
            await Wait("innerWidth<900&&pane.offsetWidth<wider&&paneWidth===wider&&"+paneFits);
            ClientSize=new Size((int)(1340*scale),(int)(835*scale));
            await Wait("innerWidth>1300&&pane.offsetWidth===wider");
            await Script("paneSplit.focus()");
            await PressKey("End",35);
            await Wait("pane.offsetWidth===760&&"+paneFits);
            await PressKey("Home",36);
            await Wait("pane.offsetWidth===264&&!rendering&&"+paneFits);
            await CaptureUI("details-narrow");
            await Script("paneSplit.dispatchEvent(new MouseEvent('dblclick'));q.focus()");
            await Wait("pane.offsetWidth===autoPane&&paneWidth===0&&!requests.size");
            await Script("$('#grid').click()");
            await Wait("!rendering&&view==='grid'");
            await CaptureUI("columns-grid");
            await Script("resizeSide(128)");
            await Wait(sidebarFits);
            await Wait("getComputedStyle(gallery).gridTemplateColumns.split(' ').length>=3");
            await Wait(visibleCards+">=Math.min(6,gallery.children.length)");
            await CaptureUI("sidebar-medium");
            await Script("resizeSide(88)");
            await Script("$('#compact').click()");
            await Script(@"const label=$('.categoryRows .navItem span');
                label.textContent='超长作者名称和VeryLongUnbrokenName';$('#newGroup').click()");
            await Wait("$('#groupDraft input').clientWidth>=66&&"+sidebarFits);
            await Script("$('#groupDraft button:last-child').click();renderNav();split.dispatchEvent(new MouseEvent('dblclick'))");
            await Wait("sidebar.width===0&&!requests.size&&!rendering");
            await Wait("data.settings.uiTheme==='nord'&&document.documentElement.dataset.uiTheme==='nord'");
            await Script(@"window.nordPanel=getComputedStyle(aside).backgroundColor;
                window.nordPaper=getComputedStyle(document.body).backgroundColor;
                window.originalTheme=data.current;
                $('#settings').click();$('#themeTab').click()");
            await Wait("!$('#themePrefs').hidden&&$('#themeChoices :checked').value==='nord'&&nordPanel==='rgb(238, 241, 245)'&&nordPaper==='rgb(233, 237, 242)'");
            await CaptureUI("theme-nord");
            await Script("$('#themeChoices [value=green]').click()");
            await Wait("getComputedStyle(aside).backgroundColor!==nordPanel&&data.settings.uiTheme==='nord'");
            await PressKey("Escape",27);
            await Wait("settingsPane.hidden&&getComputedStyle(aside).backgroundColor===nordPanel");
            await Script("$('#settings').click();$('#themeTab').click();$('#themeChoices [value=green]').click();$('#generalTab').click();$('#saveOptions').click()");
            await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.uiTheme==='green'&&data.current===originalTheme&&getComputedStyle(document.body).backgroundColor!==nordPaper");
            await Wait("$('#nativeImage img').naturalWidth>0");
            await Wait(themeSurfaces+"&&getComputedStyle(pane).backgroundColor==='rgb(244, 247, 245)'");
            await Wait("$('#toast').hidden&&!rendering");
            await CaptureUI("browser-green");
            await Script("$('#settings').click();$('#themeTab').click();$('#themeChoices [value=nord]').click();nav.querySelector('[data-scope=all]').click()");
            await Wait("settingsPane.hidden&&!busy&&document.documentElement.dataset.uiTheme==='green'");
            await Script("$('#settings').click();$('#themeTab').click();$('#themeChoices [value=nord]').click();$('#saveOptions').click()");
            await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.uiTheme==='nord'&&data.current===originalTheme&&getComputedStyle(aside).backgroundColor===nordPanel");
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
            await Wait("roomText.classList.contains('scrolling')");
            await CaptureUI("scrolled");
            await Wait("!roomText.classList.contains('scrolling')");
            await CaptureUI("scroll-idle");
            // 深色文本框的伪元素计算值与绘制结果可能不同，直接比对滑块所在的区域。
            var edge = serializer.Deserialize<double[]>(await web.CoreWebView2.ExecuteScriptAsync(
                "(()=>{const r=roomText.getBoundingClientRect();return [r.right/innerWidth,r.top/innerHeight,r.bottom/innerHeight]})()"));
            using(var moving=new Bitmap(Path.Combine(output,"scrolled.png")))
            using(var idle=new Bitmap(Path.Combine(output,"scroll-idle.png"))) {
                int right=(int)(edge[0]*idle.Width), changes=0;
                for(int y=(int)(edge[1]*idle.Height);y<edge[2]*idle.Height;y++)
                    for(int x=right-(int)Math.Ceiling(5*scale);x<right;x++)
                        if(moving.GetPixel(x,y).G>idle.GetPixel(x,y).G+20)changes++;
                if(changes<10)throw new Exception("深色稿纸的滚动条未按滚动状态显隐");
            }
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
            await Wait("$('header').firstElementChild===$('header .travel')&&$('.search').nextElementSibling===$('#refresh')&&$('#import').offsetHeight<=$('#refresh').offsetHeight");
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
            if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                await Wait("$('#workspacePath').value.endsWith('themes')&&$$('#workspaceRows .workspaceRow').length===5");
                await Script("$('#workspaceRows [data-role=projects] input[type=checkbox]').click()");
                await Wait("$('#workspacePath').disabled");
                await Script("$('#workspaceRows [data-role=projects] input[type=checkbox]').click()");
            }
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
                await Script(@"nav.scrollTop=0;window.menuKeys=()=>[...$('#mainNav').children].map(navKey).join();
                    window.menuDefault=data.settings.mainDefaults.join();window.startScope=scope");
                await Wait("menuKeys()===data.settings.mainDefaults.filter(k=>k!=='shelf'||hasShelf(data.items)).join()");
                await Script("window.menuDefault=menuKeys()");
                if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1")
                    await Wait("!nav.querySelector('[data-scope=shelf]')");
                await NavMouse("mousePressed","$('#openRoom')");
                await NavMouse("mouseMoved","$('#allPhotos')");
                await NavMouse("mouseReleased","$('#allPhotos')");
                await Wait("!navDrag&&menuKeys().startsWith('all,allPhotos,openRoom,')&&room.hidden&&albumView.hidden&&scope===startScope");
                await Script("window.menuChanged=menuKeys();$('#allPhotos').focus()");
                await PressKey("ArrowUp",38,1);
                await Wait("menuKeys()===menuChanged");
                await PressKey("ArrowDown",40,1);
                await Wait("menuKeys()===menuChanged");
                await Script("refresh()");
                await Wait("!busy&&!rendering&&menuKeys()===menuChanged&&data.settings.mainOrder.filter(k=>k!=='shelf'||hasShelf(data.items)).join()===menuChanged");
                await Script("$('#settings').click();$('#resetMainNav').click()");
                await Wait("menuKeys()===menuDefault");
                await Script("$('#discard').click()");
                await Wait("menuKeys()===menuChanged");
                await Script("$('#settings').click();$('#resetMainNav').click();$('#saveOptions').click()");
                await Wait("settingsPane.hidden&&!busy&&!rendering&&menuKeys()===menuDefault&&data.settings.mainOrder.join()===data.settings.mainDefaults.join()&&aside.offsetWidth===222");
                await Wait("$('#toast').hidden");
                await Script("applyUiTheme('green');resizeSide(112);resizePane(366);nav.scrollTop=0;q.focus()");
                await Wait(quietFocus+"&&!rendering&&!$('.scrolling')&&"+paneFits);
                await CaptureUI("creator-green");
                await Script("applyUiTheme(data.settings.uiTheme)");
                await Script("resizeSide(88);resizePane(264);nav.scrollTop=0");
                await Wait("!rendering&&"+paneFits+"&&"+sidebarFits);
                await CaptureUI("sidebar-creator");
                await Script("paneSplit.ondblclick();resizeSide(222)");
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
                await Script(@"choose('all');q.value='';tags.clear();stage.value='all';render(true);
                    window.pair=matching().slice(0,2);details(pair[0]);details(pair[1]);
                    window.sideButton=button=>window.dispatchEvent(new MouseEvent('mouseup',{button,bubbles:true,cancelable:true}));
                    ");
                await SideMouse("back");
                await Wait("!travelling&&selected===pair[0].id");
                await SideMouse("forward");
                await Wait("!travelling&&selected===pair[1].id");
                await Script("choose('fav');window.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft',altKey:true,bubbles:true,cancelable:true}))");
                await Wait("!travelling&&scope==='all'&&selected===pair[1].id");
                await Script("choose('recent');if(future.length)throw Error('Old forward branch');choose('all')");
                await Script("window.editable=data.items.find(t=>t.project?.editable);if(editable)details(editable)");
                if(await web.CoreWebView2.ExecuteScriptAsync("Boolean(editable)")=="true"){
                    await Wait("!$('#copyHeading').hidden&&collection?.images");
                    await Script("$('#metaEdit').click()");
                    await Wait("!metaEditor.hidden&&descriptionField.value===editable.description");
                    await CaptureUI("metadata");
                    await Script("descriptionField.value='窗口草稿';descriptionField.oninput();details(pair.find(t=>t.id!==editable.id));sideButton(3)");
                    await Wait("selected===editable.id&&!metaEditor.hidden&&descriptionField.value==='窗口草稿'");
                    if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                        await Wait("$$('.tlItem').length===2&&$('.tlHead time').textContent==='2026-12-12'&&$('.tlItem p').textContent==='选中项改用浅青色。'&&$('#fullLog')&&!$('#links').textContent.includes('版本记录')");
                        await Script("$('#timelineBox').scrollIntoView({block:'nearest'})");
                        await CaptureUI("timeline");
                        await Wait("editable.description==='临时工程描述'&&editable.project.path==='themes/sample'&&data.settings.workspace.endsWith('fixture')");
                        await Script("tagsField.value='测试、已修改';tagsField.oninput();$('#metaSave').click()");
                        await Wait("!busy&&metaEditor.hidden&&byId.get(editable.id).description==='窗口草稿'&&$('#paneTags').textContent.includes('已修改')");
                        await Script("q.value='窗口草稿';if(!matching().some(t=>t.id===editable.id))throw Error('Search draft');q.value='已修改';if(!matching().some(t=>t.id===editable.id))throw Error('Search tags');q.value='';$('#browsePhotos').click()");
                        await Wait("!busy&&albumOwner===editable.id&&imageTree.has('source/sample')&&imageTree.has('themes/sample')");
                        await Script("leaveAlbum()");
                    }else await Script("$('#metaCancel').click()");
                }
                await Script("$('#allPhotos').click()");
                await Wait("!albumView.hidden&&!busy&&overview?.length&&wall.querySelector('img')?.naturalWidth>0&&$('#canvas img').naturalWidth>0");
                await Wait("!$('#allSources')&&!$('#pageBar')&&wall.children.length===overview.length&&$('#imageSize').textContent.includes('px')&&$('#imageTime').textContent.includes('-')&&$('#imageBytes').textContent.includes('B')");
                await Wait("treeBox.clientWidth>0&&wall.clientWidth>0&&viewer.clientWidth>0&&imageBody.scrollWidth<=imageBody.clientWidth");
                await Wait("$('#toast').hidden&&$$('.imageColumn').every(el=>getComputedStyle(el).backgroundColor!=='rgb(255, 255, 255)')");
                await CaptureUI("collection");
                await Script(@"window.picBox=$('#canvas');window.picRect=()=>$('#canvas img').getBoundingClientRect();
                  window.picPoint=(dx,dy)=>({getBoundingClientRect:()=>{const r=picBox.getBoundingClientRect();return {left:r.left+r.width/2+dx,top:r.top+r.height/2+dy,width:0,height:0}}});
                  window.picWheel=dy=>{const {left,top}=picPoint(20,16).getBoundingClientRect();
                    picBox.dispatchEvent(new WheelEvent('wheel',{clientX:left,clientY:top,deltaY:dy,cancelable:true,bubbles:true}))};
                  window.picAnchor=()=>{const r=picRect(),p=picPoint(20,16).getBoundingClientRect();return [(p.left-r.left)/r.width,(p.top-r.top)/r.height]};
                  window.anchor0=picAnchor();window.fitWidth=picRect().width;picWheel(-230)");
                await Wait("picRect().width>fitWidth*1.4&&picAnchor().every((n,i)=>Math.abs(n-anchor0[i])<.005)");
                await Script("if(picRect().height<picBox.clientHeight+60)picWheel(-300);window.dragY=picRect().top");
                await NavMouse("mousePressed","picPoint(0,0)");
                await NavMouse("mouseMoved","picPoint(0,16)");
                await NavMouse("mouseReleased","picPoint(0,16)");
                await Wait("Math.abs(picRect().top-dragY-16)<2");
                await NavMouse("mousePressed","picPoint(0,0)");
                await Wait("picBox.classList.contains('peeking')&&picRect().width>3*fitWidth");
                await NavMouse("mouseMoved","picPoint(0,-15)");
                await NavMouse("mouseReleased","picPoint(0,-15)");
                await Wait("!picBox.classList.contains('peeking')&&Math.abs(picRect().top-dragY-16)<2");
                for(int click=1;click<=2;click++){
                    await NavMouse("mousePressed","picPoint(0,0)",click);
                    await NavMouse("mouseReleased","picPoint(0,0)",click);
                }
                await Wait("photoView.open&&picBox.clientWidth===innerWidth&&picBox.clientHeight===innerHeight&&!picBox.classList.contains('zoom')");
                await CaptureUI("photo-focus");
                if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                    await Script("window.focusWidth=picRect().width;picWheel(120);$('#favoritePhoto').click()");
                    await Wait("!busy&&activePhoto.favorite&&picRect().width<focusWidth&&photoView.open");
                    await Script("$('#favoritePhoto').click()");
                    await Wait("!busy&&!activePhoto.favorite&&picRect().width<focusWidth");
                    await Script("$('#nextPhoto').click()");
                    await Wait("photoView.open&&activePhoto===filteredPhotos[1]&&!picBox.classList.contains('zoom')&&picRect().width>0");
                    await Script("$('#prevPhoto').click()");
                    await Wait("activePhoto===filteredPhotos[0]&&Math.abs(picRect().width-focusWidth)<1");
                }
                await Script("picWheel(-120);window.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
                await Wait("!photoView.open&&!albumView.hidden&&Math.abs(picRect().top-dragY-16)<2");
                await Script("$('#zoom').click()");
                await Wait("Math.abs(picRect().width-fitWidth)<1");
                await NavMouse("mousePressed","picPoint(0,0)");
                await NavMouse("mouseReleased","picPoint(0,0)");
                await Wait("Math.abs(picRect().width-$('#canvas img').naturalWidth)<1");
                await Script("$('#zoom').click()");
                await Script(@"window.startTree=treeBox.clientWidth;
                    window.dragEnd={getBoundingClientRect:()=>{const r=separators[0].getBoundingClientRect();return {left:r.left+25,top:r.top,width:r.width,height:r.height}}}");
                await NavMouse("mousePressed","separators[0]");
                await NavMouse("mouseMoved","dragEnd");
                await NavMouse("mouseReleased","dragEnd");
                await Wait("!dragColumn&&treeBox.clientWidth>startTree+15");
                await Script("separators[0].ondblclick()");
                await Script("window.oldTree=treeBox.clientWidth;window.oldViewer=viewer.clientWidth;separators.forEach(el=>el.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight'})))");
                await Wait("treeBox.clientWidth>oldTree&&viewer.clientWidth<oldViewer");
                await Script("separators[1].ondblclick();if(imageTree.has('source'))treeBox.querySelector('[data-dir=source] .srcName').click()");
                if(await web.CoreWebView2.ExecuteScriptAsync("imageTree.has('source')")=="true"){
                    await Wait("folderPath==='source'&&filteredPhotos.every(x=>x.path.startsWith('source/'))&&$('#canvas img').naturalWidth>0");
                    await Script("const x=filteredPhotos[1]||filteredPhotos[0];window.originalId=activePhoto.id;window.imageId=x.id;wall.children[filteredPhotos.indexOf(x)].click()");
                    await Wait("activePhoto.id===imageId&&$('#canvas img').naturalWidth>0");
                    await CaptureUI("sources");
                    await Script("separators[0].dispatchEvent(new KeyboardEvent('keydown',{key:'Home'}));treeBox.scrollTop=0");
                    await Wait(@"treeBox.clientWidth<=146&&treeBox.scrollWidth<=treeBox.clientWidth&&
                        $$('.srcName svg').every(el=>el.getBoundingClientRect().width>=14)&&
                        separators.every(el=>el.offsetWidth===1)&&imageBody.clientWidth===albumView.clientWidth&&
                        $$('.imageColumn').every(el=>getComputedStyle(el).borderRadius==='0px'&&getComputedStyle(el).boxShadow==='none')");
                    if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                        await Script("applyUiTheme('green');expandedDirs.add('source/sample');drawFolders()");
                        await Wait(@"treeBox.querySelector('[data-dir=source] .srcExpand').offsetWidth>0&&
                          treeBox.querySelector('[data-dir=source] .srcName svg').getBoundingClientRect().left <
                          treeBox.querySelector('[data-dir*=sample] .srcName svg').getBoundingClientRect().left");
                        await CaptureUI("folders-min");
                        await Script("applyUiTheme(data.settings.uiTheme)");
                    }
                    await Script("separators[0].ondblclick()");
                    await Script("$('#zoom').click();if(!$('#canvas').classList.contains('zoom'))throw Error('zoom');$('#zoom').click()");
                    await Script("if(imageId!==originalId)sideButton(3)");
                    await Wait("!travelling&&activePhoto.id===originalId");
                    await Script("if(imageId!==originalId)sideButton(4)");
                    await Wait("!travelling&&activePhoto.id===imageId");
                    await Script("leaveAlbum();sideButton(3)");
                    await Wait("!travelling&&folderPath==='source'&&activePhoto?.id===imageId");
                    await Script("photoQuery.value='not-a-match-337839';photoQuery.oninput()");
                    await Wait("!activePhoto&&$('#imageInfo').hidden");
                    await Script("treeBox.querySelector('[data-dir] .srcName').click()");
                }
                if(await web.CoreWebView2.ExecuteScriptAsync("overview.length>40")=="true"){
                    await Script("wall.scrollTop=wall.scrollHeight");
                    await Wait("wall.lastElementChild.querySelector('img').naturalWidth>0&&wall.scrollTop>0");
                    await Script("wall.lastElementChild.click()");
                    await Wait("activePhoto===filteredPhotos.at(-1)&&$('#canvas img').naturalWidth>0");
                }
                MinimumSize = Size.Empty;ClientSize=new Size((int)(850*scale),(int)(590*scale));
                await Wait("innerWidth<900&&imageBody.scrollWidth<=imageBody.clientWidth&&viewer.scrollWidth<=viewer.clientWidth&&$('#canvas').offsetHeight>105");
                await CaptureUI("images-small");
                ClientSize=new Size((int)(1340*scale),(int)(835*scale));
                if(await web.CoreWebView2.ExecuteScriptAsync("overview.some(x=>x.saved && x.category==='过程' && x.version)")=="true") {
                    await Script("photoFilters.value='工程留存';photoFilters.onchange();const x=filteredPhotos.find(x=>x.category==='过程'&&x.version);viewPhoto(x.id);$('#goWork').click()");
                    await Wait("!busy && collection?.canSave && collection.images?.some(x=>x.saved && x.category==='过程')");
                    await Script("$('#browsePhotos').click()");
                    await Wait("!busy&&!$('#openSaved').hidden && $('#addPhotos').offsetWidth>0");
                    await Script("$('#addPhotos').click()");
                    await Wait("modal.open && modal.innerText.includes('/previews/') && $('#saveAs').options.length===2");
                    await Script("modal.close()");
                }
                if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                    await Script("selectFolder('source');$('#favoritePhoto').click()");
                    await Wait("!busy&&activePhoto?.favorite&&imageTree.get(photoFavorites).count===1");
                    await Script("treeBox.querySelector('[data-dir=' + CSS.escape(photoFavorites) + '] .srcName').click()");
                    await Wait("folderPath===photoFavorites&&filteredPhotos.length===1&&$('#canvas img').naturalWidth>0");
                    await CaptureUI("photo-favorites");
                    await Script("$('#favoritePhoto').click()");
                    await Wait("!busy&&!activePhoto&&imageTree.get(photoFavorites).count===0");
                    await Script("selectFolder('source');$('#favoritePhoto').click()");
                    await Wait("!busy&&activePhoto?.favorite");
                }
                await Script("nav.querySelector('[data-scope=fav]').click()");
                await Wait("albumView.hidden&&scope==='fav'&&aside.offsetWidth>0");
                await Script("$('#allPhotos').click()");
                await Wait("!albumView.hidden&&overview?.length&&$('#allPhotos').classList.contains('selected')&&aside.offsetWidth>0");
                if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                    await Wait("imageTree.get(photoFavorites)?.count===1");
                    await Script("selectFolder(photoFavorites)");
                    await Wait("data.settings.workspace.endsWith('fixture')&&activePhoto.path==='source/sample/图稿/示意.png'&&!$('#recyclePhoto').hidden");
                    await Script(@"window.deleteCount=0;
                        window.watchDelete=e=>{e.stopImmediatePropagation();window.deleteCount++};
                        $('#recyclePhoto').addEventListener('click',watchDelete,true);
                        photoQuery.focus()");
                    await PressKey("Delete",46);
                    await Script("picBox.focus();picBox.dispatchEvent(new KeyboardEvent('keydown',{key:'Delete',repeat:true,bubbles:true}))");
                    await PressKey("Delete",46,8);
                    await Wait("deleteCount===0&&activePhoto?.favorite");
                    await PressKey("Delete",46);
                    await Wait("deleteCount===1&&!$('#expandPhoto').disabled");
                    await Script("$('#recyclePhoto').removeEventListener('click',watchDelete,true);$('#expandPhoto').click()");
                    await Wait("photoView.open&&activePhoto.path==='source/sample/图稿/示意.png'");
                    await PressKey("Delete",46);
                    await Wait("!busy&&!photoView.open&&!activePhoto&&imageTree.get(photoFavorites).count===0&&overview.length===1");
                    await Script("reloadLibrary()");
                    await Wait("!busy&&overview.length===1&&folderPath===photoFavorites");
                }
                if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                    await Script("$('#settings').click();$('#workspaceRows [data-role=projects] input[type=checkbox]').click();$('#saveOptions').click()");
                    await Wait("settingsPane.hidden&&!busy&&creator&&$('#allPhotos')&&!nav.querySelector('[data-scope=local]')&&$('#worksPanel').hidden");
                    await Script("$('#settings').click();$('#workspaceRows [data-role=originals] input[type=checkbox]').click();$('#saveOptions').click()");
                    await Wait("settingsPane.hidden&&!busy&&creator&&!$('#allPhotos')&&!nav.querySelector('[data-scope=shelf]')&&!data.settings.workspace");
                    await Script("$('#settings').click();$('#workspaceRows [data-role=projects] input[type=checkbox]').click();$('#workspaceRows [data-role=originals] input[type=checkbox]').click();$('#saveOptions').click()");
                    await Wait("settingsPane.hidden&&!busy&&creator&&$('#allPhotos')&&nav.querySelector('[data-scope=local]')");
                }
                await Script("$('#settings').click();$('#reader').click();$('#saveOptions').click()");
                await Wait("!creator&&!busy&&!modal.open&&!collection&&stage.hidden&&!$('#allPhotos') && $('#nativeImage img').naturalWidth>0");
            } else await Script("$('#discard').click()");
            MinimumSize = Size.Empty;
            ClientSize = new Size((int)(850*scale),(int)(590*scale));
            await Wait("!rendering&&$('#nativeImage img').naturalWidth>0");
            await Wait("$('#toast').hidden");
            await Script("window.realActive=$('#active').textContent;$('#active').textContent='Palette · Everforest·雾溪'");
            await Wait("$('#active').scrollWidth<=$('#active').clientWidth");
            await Script("$('#active').textContent=realActive");
            await CaptureUI("small");
            await Script("$('#settings').click();$('#creator').click()");
            await CaptureUI("small-settings");
            await Script("$('#exitSettings').click();styleText(document.documentElement,{ui:'',size:18,axes:{}});resizeSide(156);$('#settings').click();$('#creator').click()");
            await Wait("!settingsPane.hidden&&!modal.open&&$('#prefScroll').scrollWidth<=$('#prefScroll').clientWidth&&$('main').hidden&&settingsPane.offsetWidth+aside.offsetWidth===innerWidth");
            await CaptureUI("large-settings");
            await Script("$('#themeTab').click()");
            await Wait("$('.prefHeading').scrollWidth<=$('.prefHeading').clientWidth&&$('#prefScroll').scrollWidth<=$('#prefScroll').clientWidth");
            await CaptureUI("large-themes");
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
            await Script("nav.querySelector('[data-scope=all] small').textContent='128';nav.querySelector('[data-scope=fav] small').textContent='3'");
            foreach(int width in new[]{88,89,94,100,106,107,108,112,124,135,136,152,161,162,176}){
                await Script("resizeSide("+width+")");
                await Wait("aside.offsetWidth==="+width+"&&"+sidebarFits+"&&"+alignedCounts);
                if(width==88){
                    await Script("resizePane(264)");
                    await Wait(paneFits);
                    await CaptureUI("sidebar-large-type");
                    await Script("resizePane(760)");
                    await Wait(paneFits);
                    await Script("paneSplit.ondblclick()");
                }
            }
            await Script("renderNav();resizeSide(156)");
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
            await Script("$('#compact').click();$('#filters button').click();$('.filter[data-tag=浅色] svg').dispatchEvent(new MouseEvent('click',{bubbles:true}));$('.filter[data-tag=图片]').focus();$('.filter[data-tag=图片]').click()");
            await Wait("tags.size===2&&$$('.filter[aria-pressed=true]').length===2&&document.activeElement.dataset.tag==='图片'&&matching().every(t=>t.tags.includes('浅色')&&t.tags.includes('图片'))&&!rendering");
            await CaptureUI("filters");
            await Script("$('#filters button').click()");
            await Wait("!tags.size&&$('#filters button').getAttribute('aria-pressed')==='true'");
            File.WriteAllText(Path.Combine(output,"ui-result.txt"),"PASS");
            Close();
        } catch(Exception err) {TestFailure(err.ToString());}
    }
}
