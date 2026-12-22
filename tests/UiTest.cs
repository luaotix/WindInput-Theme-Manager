using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Com = System.Runtime.InteropServices.ComTypes;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

// 窗口测试用临时偏好，禁止在日用清风执行切换。
partial class MainWindow {
    string output;
    int photoDrops;
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern uint DragQueryFile(IntPtr drop,uint index,System.Text.StringBuilder path,uint length);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref Com.STGMEDIUM medium);
    void CheckPhotoDrop(DataObject offer) {
        var paths=offer.GetFileDropList();
        if(paths.Count!=1||!File.Exists(paths[0])||!offer.GetDataPresent(DataFormats.FileDrop,false))
            throw new Exception("无效的文件拖放数据");
        // 按 Windows 接收端的 CF_HDROP 读取实际 Unicode 路径。
        var format=new Com.FORMATETC {cfFormat=15,dwAspect=Com.DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=Com.TYMED.TYMED_HGLOBAL};
        Com.STGMEDIUM medium;
        ((Com.IDataObject)offer).GetData(ref format,out medium);
        try {
            var path=new System.Text.StringBuilder(32768);
            DragQueryFile(medium.unionmember,0,path,(uint)path.Capacity);
            if(path.ToString()!=paths[0])throw new Exception("Windows 文件路径不一致");
        } finally {ReleaseStgMedium(ref medium);}
        if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"&&
            !System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(paths[0]),File.ReadAllBytes(Path.Combine(root,"desktop","brand.png"))))
            throw new Exception("原始图像内容有差异");
        photoDrops++;
    }
    async Task TestPhotoDrag(string target,int modifiers=0) {
        int prior=photoDrops;
        await NavMouse("mousePressed",target,1,"left",modifiers);
        string offset="({getBoundingClientRect:()=>{const r=("+target+").getBoundingClientRect();return {left:r.left+18,top:r.top,width:r.width,height:r.height}}})";
        await NavMouse("mouseMoved",offset,1,"left",modifiers);
        await NavMouse("mouseReleased",offset,1,"left",modifiers);
        await Wait("!requests.size");
        if(photoDrops!=prior+1)throw new Exception("图片未送入文件拖放 "+target);
    }
    async Task CheckScopedTags(){
        await Script(@"window.checkTagRows=()=>{
            const box=$('#filters'), buttons=$$('#filters button').filter(b=>b.offsetHeight);
            const rows=[...new Set(buttons.map(b=>Math.round(b.getBoundingClientRect().top)))];
            const height=buttons[0].getBoundingClientRect().height;
            if(rows.length<=4||Math.abs(rows[3]+height-box.getBoundingClientRect().bottom)>1||
               box.scrollHeight<=box.clientHeight||box.scrollWidth>box.clientWidth)throw Error('标签区高度 '+rows);
            box.scrollTop=box.scrollHeight;
            if(buttons.at(-1).getBoundingClientRect().bottom>box.getBoundingClientRect().bottom+1)throw Error('末行不可见');
            box.scrollTop=0;
        };
        window.tagFixture=data;
        const items=data.items.slice(0,4).map((t,i)=>({...t,author:i<2?'甲':'乙',series:i===0||i===2?'春':'秋',
            tags:[['浅色','浅色','动态'],['浅色','花'],['深色'],[]][i]}));
        const [a,b,c,d]=items.map(t=>t.id);
        window.fixtureGroup=(id,members,parent=null)=>({id,name:'分组'+id,parent,ancestors:parent?[parent]:[],members,sort:'updated'});
        const lastUse=new Date(2025,4,18,15,32).getTime();
        setState({...data,items,favorites:[c],recent:{[a]:[lastUse-86400000,3],[b]:[lastUse,1]},groups:[fixtureGroup(1,[]),fixtureGroup(2,[a,b],1),fixtureGroup(3,[d])]});
        window.checkTags=(key,counts)=>{
          choose(key);
          const actual=Object.fromEntries($$('#filters [data-tag]').map(b=>[b.dataset.tag,+b.querySelector('small').textContent]));
          if($('#filters').hidden!==!counts||Object.keys(actual).length!==Object.keys(counts||{}).length||
            Object.entries(counts||{}).some(([name,n])=>actual[name]!==n))throw Error(key+JSON.stringify(actual));
        };
        checkTags('g:1',null);checkTags('g:3',null);checkTags('fav',{'':1,深色:1});
        if($('#toggleTags'))throw Error('少量标签无需展开');
        checkTags('all',{'':4,浅色:2,花:1,深色:1,动态:1});
        if($('#mainNav [data-scope=recent]')||data.settings.mainOrder.includes('recent'))throw Error('最近使用入口残留');
        const changeSort=value=>{sort.value=value;sort.dispatchEvent(new Event('change'))};
        changeSort('recent');
        const rows=$$('#gallery article');
        if(rows.length!==4||rows[0].dataset.key!==b||rows[1].dataset.key!==a||
           rows[0].querySelector('time').textContent!=='2025-05-18'||
           !rows[0].querySelector('.labels').title.includes('最近使用 2025-05-18 15:32')||
           rows.slice(2).some(el=>el.querySelector('time').textContent!=='暂无记录')||
           $('.filter[data-tag=浅色] small').textContent!=='2')throw Error('最近使用排序、日期或范围错误');
        choose('g:2');choose('all');
        if(sort.value!=='recent')throw Error('离开分组后丢失排序');
        changeSort('used');
        if($('#gallery article time').textContent!=='3 次')throw Error('使用次数显示错误');
        changeSort('updated');
        if($('#gallery article time').textContent!==when(matching()[0].updated,true))throw Error('更新日期未恢复');
        checkTags('s:春',{'':2,浅色:1,深色:1,动态:1});
        checkTags('a:甲',{'':2,浅色:2,动态:1,花:1});checkTags('g:2',{'':2,浅色:2,动态:1,花:1});
        q.value='__no_results__';render();
        if(matching().length||$('#filters').hidden||$('.filter[data-tag=浅色] small').textContent!=='2')throw Error('搜索改变了范围统计');
        q.value='';render();
        $('.filter[data-tag=动态]').click();
        if(matching().length!==1||$('.filter[data-tag=浅色] small').textContent!=='2')throw Error('标签计数漂移');
        setState({...data,groups:[fixtureGroup(2,[b])]});
        if(tags.size||$('.filter[data-tag=动态]')||matching().length!==1)throw Error('分组残留标签');
        choose('fav');setState({...data,favorites:[]});
        if(!$('#filters').hidden||$('#filters').children.length)throw Error('空收藏');
        choose('all');
        setState({...tagFixture,items:tagFixture.items.map((t,i)=>({...t,tags:[...t.tags,'测试标签'+i]}))});
        const root=document.documentElement,old=root.style.fontSize;
        for(const size of [12,14,18]){
            root.style.fontSize=size+'px';
            for(const width of [320,580,900]){
                $('#filters').style.width=width+'px';checkTagRows();
            }
        }
        $('#filters').style.width='';root.style.fontSize=old;
        $('#extraTags [data-tag]').click();
        $('#toggleTags').click();
        if(!$('#extraTags').hidden||tags.size!==1||!$('#toggleTags').textContent.includes('已选 1'))
            throw Error('收起后没有保留标签筛选');
        setState({...data,favorites:[],settings:{...data.settings,creator:!creator}});
        choose('fav');choose('all');
        if(!$('#extraTags').hidden)throw Error('切换模式或经过空范围后标签自动展开');
        setState(tagFixture);resetTravel()");
        await Wait("!rendering&&scope==='all'&&!tags.size");
#if NATIVE_PHRASES
        await Script("refresh(true)");
        await Wait("!busy&&data.settings.tagFiltersExpanded===false&&$('#filters').classList.contains('folded')");
        await Script("window.beforeTagReload=true");
        RefreshUI(await web.CoreWebView2.ExecuteScriptAsync("previewState()"));
        await Wait("!window.beforeTagReload&&initialized&&!busy&&data.settings.tagFiltersExpanded===false");
        await Script(@"setState({...data,items:data.items.map(t=>({...t,tags:['一','二','三','四','五','六']}))});
            const toggle=$('#toggleTags');
            if(!$('#extraTags').hidden||toggle.getAttribute('aria-expanded')!=='false')throw Error('重载后标签自动展开');
            toggle.click();toggle.click();toggle.click();
            if($('#extraTags').hidden||toggle.getAttribute('aria-expanded')!=='true')throw Error('标签未展开');
            refresh(true)");
        await Wait("!busy&&!rendering&&data.settings.tagFiltersExpanded===true&&!$('#filters').classList.contains('folded')");
#endif
        await CaptureGroupPanel("scoped-tags","#filters");
    }
    async Task CheckPhotoFiles(){
        await Script("window.dragStartPhoto=activePhoto;window.dragCenter=()=>{const r=$('#canvas img').getBoundingClientRect();return {left:r.left+r.width/2,top:r.top+r.height/2,width:0,height:0}}");
        await TestPhotoDrag("wall.querySelector('button')");
        await TestPhotoDrag("wall.querySelector('button:last-child')");
        await TestPhotoDrag("({getBoundingClientRect:dragCenter})");
        await Wait("activePhoto===dragStartPhoto&&!$('#canvas').classList.contains('zoom')&&$('#photoFolder').title.includes(data.settings.fileManager)");
        await CaptureGroupPanel("photo-files","#imageInfo");
        await Script("$('#zoom').click()");
        await TestPhotoDrag("({getBoundingClientRect:dragCenter})",2);
        await Wait("$('#canvas').classList.contains('zoom')");
        await Script("$('#zoom').click()");
        await Script("$('#expandPhoto').click()");
        await Wait("photoView.open");
        await TestPhotoDrag("({getBoundingClientRect:dragCenter})");
        await Script("$('#expandPhoto').click()");
        await Wait("!photoView.open&&activePhoto===dragStartPhoto");
    }
    void ConfigureTest(ref string command, ref string browser) {
        Environment.ExitCode = 1;
        output = Path.Combine(root, "checks");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output,"ui-result.txt"),"RUNNING");
        browser = Path.Combine(output,"browser");
        command = "-B -X utf8 -u tests/gui_backend.py";
        ShowInTaskbar=false;
        Location = new Point(-10000,-10000);
    }

    void TestSuccess() {
        File.WriteAllText(Path.Combine(output,"ui-result.txt"),"PASS");
        Environment.ExitCode = 0;
        Close();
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
    async Task CaptureRegion(string name,string bounds) {
        await Task.Delay(250);
        var clip=await web.CoreWebView2.ExecuteScriptAsync("(()=>{"+bounds+"})()");
        var shot=await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.captureScreenshot","{\"clip\":"+clip+"}");
        var png=serializer.Deserialize<System.Collections.Generic.Dictionary<string,string>>(shot)["data"];
        File.WriteAllBytes(Path.Combine(output,name+".png"),Convert.FromBase64String(png));
    }
    Task CaptureFolders(string name) {
        return CaptureRegion(name,@"const {x,y,width}=$('#folderColumn').getBoundingClientRect();
            return {x,y,width,height:treeBox.lastElementChild.getBoundingClientRect().bottom-y+8,scale:1}");
    }
    async Task CaptureSettings(string name) {
        await Wait("$('#prefScroll').scrollWidth<=$('#prefScroll').clientWidth&&$('.prefHeading').scrollWidth<=$('.prefHeading').clientWidth");
        await CaptureRegion("prefs-"+name,@"const {x,width,height}=settingsPane.getBoundingClientRect();
            return {x,y:0,width,height,scale:1/devicePixelRatio}");
    }
    async Task CheckSettings() {
        await Script("$('#settings').click()");
        await Wait("$('#workspaceTab').disabled&&$('#generalTab').classList.contains('selected')&&$('#prefScroll').scrollHeight<=$('#prefScroll').clientHeight");
        await CaptureSettings("general");
        await Script("$('#creator').click();$('#workspaceTab').click()");
        await Wait("!$('#workspacePrefs').hidden&&$('#workspacePath').offsetWidth>0");
        await CaptureSettings("workspace");
        await Script("$('#themeTab').click()");
        await Wait("!$('#fontsReady').hidden&&$('#themeChoices').offsetWidth>0");
        await CaptureSettings("appearance");
        await Script("$('#themeChoices [value=green]').click();$('#keyTab').click()");
        await CaptureSettings("shortcuts");
        await Script("$('#aboutTab').click()");
        await Wait("$('#currentRelease').textContent.endsWith('-preview')&&$$('#aboutPrefs [data-site]').length===6&&$('#updateStatus').hidden&&$('#saveOptions').offsetWidth>0");
        await CaptureSettings("about");
        await NavMouse("mousePressed","$('#checkUpdate')");
        await NavMouse("mouseReleased","$('#checkUpdate')");
        await Wait("!$('#checkUpdate').disabled&&$('#updateDetails').hidden&&$('#updateStatus').innerText.includes('暂时无法获取')");
        await NavMouse("mousePressed","$('#checkUpdate')");
        await NavMouse("mouseReleased","$('#checkUpdate')");
        await Wait("!$('#checkUpdate').disabled&&!$('#updateDetails').hidden&&!$('[data-site=latest]').hidden&&$('#updateStatus').innerText.includes('0.7.0')&&!$('#releaseNotes strong')");
        await Script("$('#generalTab').click()");
        await CaptureSettings("green");
        await Script("$('#discard').click()");
        await Wait("settingsPane.hidden&&!creator&&document.documentElement.dataset.uiTheme==='nord'");
    }
    async Task CheckPlanPaths(double scale){
        await Wait("$('#themePlans small')?.textContent==='1'&&$('#themePhrases small')?.textContent==='4'&&$('#themePlans.pathNotice')&&$('#themePlans').title.includes('3 条')");
        await Script("resizeSide(88);renderNav()");
        await Wait("aside.offsetWidth===88&&$('#themePlans.pathNotice')&&['#themePlans','#themePhrases'].every(s=>$(s).scrollWidth<=$(s).clientWidth&&$(s+' small').offsetWidth&&$(s+' span').getBoundingClientRect().right<=$(s+' small').getBoundingClientRect().left)");
        await Script("$('#collapseNav').click()");
        await Wait("aside.offsetWidth===60&&getComputedStyle($('#themePlans'),'::after').width==='7px'&&!$('#themePlans small').offsetWidth");
        await Script("$('#collapseNav').click()");
        await Wait("aside.offsetWidth===88&&$('#themePlans small').textContent==='1'");
        await Script("resizeSide(180);$('#themePlans').click()");
        await Wait("!busy&&$('#pathApply')?.textContent==='备份并修复 2 条'&&$$('.planLinkRow').length===3&&!modal.open");
        await CaptureRegion("plan-repair","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#pathDetails').click()");
        await Wait("!$('#pathGroups').hidden&&$$('.pathGroup').length===2&&$$('.pathGroup input:checked').length===1&&$('#pathGroups').innerText.includes('wtmold')");
        await CaptureRegion("plan-paths","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Script("applyUiTheme('green');document.documentElement.style.fontSize='18px';$$('.pathGroup input')[1].click()");
        await Wait("innerWidth<940&&$('#pathApply').textContent==='备份并更新 3 条'&&['#phrasePage','#pathGroups','.pathBar'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureRegion("plan-paths-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await PressKey("Escape",27);
        await Wait("$('#pathGroups').hidden&&!$('.pmLayout').hidden&&$('#pathApply').textContent==='备份并修复 2 条'");
        await Script("$('#planLinks [data-edit]').click()");
        await Wait("$('#planPaths').inert&&$('#planLinkCancel')");
        await Script("$('#planLinkCancel').click();$('#planName').value='草稿';$('#planName').dispatchEvent(new Event('input'));$('#pathApply').click()");
        await Wait("!busy&&$('#pathResult').innerText.includes('更新 2 条')&&$('#themePlans.pathNotice small').textContent==='1'&&$('#pathApply').hidden&&$('#planName').value==='草稿'");
        await Script("$('#pathDetails').click();$('.pathGroup input').click();$('#pathApply').click()");
        await Wait("!busy&&!$('#themePlans.pathNotice')&&$('#themePlans small').textContent==='1'&&$('#pathResult').innerText.includes('更新 1 条')&&!/原文件仍在|未找到原程序/.test($('#planLinks').innerText)&&!modal.open");
        await Script("$('#pmRefresh').click()");
        await Wait("!busy&&$('#planPaths').hidden&&$$('.planLinkRow').length===3");
        Close();
        await Wait("$('#pmGuard')&&$('#pmUnsaved').textContent.includes('退出前')&&$('#planName').value==='草稿'");
        await PressKey("Escape",27);
        await Wait("!$('#pmGuard')&&$('#planName').value==='草稿'&&!$('.pmLayout').inert");
        await Script("$('#planCancel').click()");
    }
    async Task CheckPhraseHeading(){
        await Wait(@"!$('.pmHeading details')&&$('#pmRows').clientHeight>100&&
            ($('#planNew') ? $('#pmAi svg')&&$('#pmAi code')?.innerText==='--ai'&&!$('.pmIdentity button')&&
                $('#pmAi').getBoundingClientRect().top>=$('.pmExample').getBoundingClientRect().bottom : !$('#pmAi'))&&
            ['.pmHeading','.pmIdentity h1','.pmLead','.pmExample','.pmTools',...($('#planNew')?['#pmAi']:[])].every(s=>{
                const el=$(s),rect=el.getBoundingClientRect();
                return rect.height>0&&rect.top>=0&&rect.bottom<=$('.pmLayout').getBoundingClientRect().top+1&&
                    el.scrollWidth<=el.clientWidth+1&&el.scrollHeight<=el.clientHeight+1;
            })");
    }
    async Task CheckMinPhraseWidth(string page){
        await Script("$('#pmSplit').dispatchEvent(new KeyboardEvent('keydown',{key:'Home'}))");
        await Wait("!requests.size&&data.settings.phraseWidth===144&&$('.pmIndex').offsetWidth===144&&$('#pmSplit').getAttribute('aria-valuemin')==='144'");
        await CheckPhraseHeading();
        await CaptureRegion(page+"-min","const {x,y,width}=$('.pmIndex').getBoundingClientRect();return {x,y,width,height:Math.min(350,innerHeight-y),scale:1}");
        await Script(@"const search=$('#pmSearch'),hint=getComputedStyle(search,'::placeholder'),ctx=document.createElement('canvas').getContext('2d');
            ctx.font=hint.fontSize+' '+hint.fontFamily;
            const needed=ctx.measureText(search.placeholder).width;
            if(needed>search.clientWidth || parseFloat(hint.fontSize)<11 || ['.phTools','#pmRows'].some(s=>$(s).scrollWidth>$(s).clientWidth+1))
                throw Error([search.placeholder,hint.fontSize,needed,search.clientWidth]);");
    }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int message,IntPtr wParam,IntPtr lParam);
    async Task CheckPlanCommand(string id,int expected,bool notice){
        var start=new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath,"--run-plan "+id){
            WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden,UseShellExecute=false,CreateNoWindow=true
        };
        start.EnvironmentVariables["WTM_TEST_COMMAND"]=Path.GetFileName(_testTempDir).Substring("wtm-uitest-".Length);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        using var child=System.Diagnostics.Process.Start(start);
        if(!await Task.Run(()=>child.WaitForExit(12000)))throw new Exception("Hidden command did not exit");
        if(child.ExitCode!=expected || (watch.ElapsedMilliseconds>=3300)!=notice)
            throw new Exception($"Hidden command returned {child.ExitCode} after {watch.ElapsedMilliseconds}ms");
    }
    async Task CheckRecheck(double scale){
        using(var current=System.Diagnostics.Process.GetCurrentProcess()){
            var exe=ProcessImage(current.Id);
            if(!string.Equals(exe,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))
                throw new Exception("Limited process query did not resolve the test executable");
            string name="wtm-detect-"+Guid.NewGuid().ToString("N");
            using var server=new System.IO.Pipes.NamedPipeServerStream(name,System.IO.Pipes.PipeDirection.InOut);
            if(PipeServerId(name)!=current.Id)throw new Exception("Wrong pipe owner");
        }
        await Script("$('#settings').click();$('#themeTab').click()");
        await Wait("!$('#fontsReady').hidden&&fontList&&Object.keys(fontList).length>0");
        await Wait(@"[['#uiFamily','ui'],['#candidateFont','candidate']].every(([selector,key])=>{
            const name=data.settings.font[key],el=$(selector);
            const alias=name&&!Object.hasOwn(fontList,name);
            return el.value===name&&el.options.length===1+Object.keys(fontList).length+(alias?1:0)&&
                (!alias||el.selectedOptions[0].parentElement===el);
        })");
        await Script(@"if(data.settings.font.ui==='Microsoft YaHei'){
            for(const family of ['Microsoft YaHei','SimSun','Microsoft YaHei UI Light','思源黑体 Medium'])
                if(Object.hasOwn(fontList,family))throw Error('Duplicate family '+family);
            if($('#uiFamily').selectedOptions[0].textContent!=='Microsoft YaHei'||$('#candidateFont').selectedOptions[0].textContent!=='SimSun')
                throw Error('Lost saved alias');
        }");
        await Wait("!settingsPane.hasDraft()&&otherWindowDrafts().length===0");
        await CaptureSettings("saved-fonts");
        await Script(@"$('#generalTab').click();window.noticeBefore=$('#planNotices').value;
            $('#planNotices').value=noticeBefore==='on'?'off':'on';$('#themeTab').click()");
        await Wait("settingsPane.hasDraft()&&!busy");
        Close();
        await Wait("$('#exitPending').innerText.includes('设置')&&settingsPane.inert&&document.activeElement===$('#exitStay')");
        await PressKey("Escape",27);
        await Wait("!$('#exitGuard')&&!settingsPane.inert&&$('#planNotices').value!==noticeBefore");
        await Script("$('#planNotices').value=noticeBefore");
        await Wait("!settingsPane.hasDraft()&&otherWindowDrafts().length===0");
        await Script("window.savedTypeface=JSON.stringify(data.settings.font);$('#saveOptions').click()");
        await Wait("!busy&&settingsPane.hidden&&JSON.stringify(data.settings.font)===savedTypeface");
        await Script(@"window.testReady=false;(async()=>{
            const base=await send('savePlan',{name:'普通目标',mode:'round',scope:'all'});
            const link=await send('savePlan',{name:'已执行的每日条件',mode:'conditional',rules:[{
                target:base.id,allDay:true,period:{unit:'day'}}]});
            await send('executePlan',{id:link.id});
            await send('deletePlan',{id:base.id,revision:base.revision,confirmed:[link.id+':'+link.revision]});
            window.testReady=true;
        })().catch(e=>window.testIssue=e.message)");
        await Wait("testReady||window.testIssue");
        await Script("if(window.testIssue)throw Error(testIssue);$('#themePlans').click()");
        await Wait("!busy&&$('.planBroken')&&!$('#coverMap').hidden&&$('#planRun').disabled&&$('#ruleResult').textContent.includes('删除')");
        await Script("$('#coverMap summary').click();$('#coverMap').scrollIntoView({block:'center'})");
        await Wait("$('#coverMap').open&&$('.coverPlot')");
        await CaptureRegion("held-repair","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("window.chooseTarget=v=>{const e=$('.ruleTarget');e.value=v;e.dispatchEvent(new Event('input',{bubbles:true}))};chooseTarget('group')");
        await Wait("$('.directValue').value===''&&$('#coverMap').open&&!$('#coverMap').hidden&&$('#planSave').disabled&&$('#phStatus').innerText.includes('请选择分组')");
        await Script("chooseTarget('all')");
        await Wait("!$('#planSave').disabled&&$('#coverMap').open&&$('#planRun').disabled");
        await Script("$('#planSave').click()");
        await Wait("!busy&&!$('.planBroken')&&!$('#planRun').disabled&&!hasPhraseDraft()");
        var counts=await web.CoreWebView2.ExecuteScriptAsync("JSON.stringify([Object.keys(fontList).length,data.settings.font.ui,data.settings.font.candidate])");
        File.WriteAllText(Path.Combine(output,"picker-check.txt"),serializer.Deserialize<string>(counts));

        await Script("$('#planName').value+='草稿';$('#planName').dispatchEvent(new Event('input'));$('#settings').click()");
        await Wait("$('#pmGuard')&&!$('#pmSaveDraft').disabled&&settingsPane.hidden");
        Close();
        await Wait("$('#pmUnsaved').innerText.includes('退出前')");
        await Script("$('#pmContinue').click();$('#planCancel').click();$('#settings').click()");
        await Wait("!settingsPane.hidden&&!settingsPane.hasDraft()");
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Script("$('#planNotices').value=noticeBefore==='on'?'off':'on';document.documentElement.style.fontSize='18px'");
        Close();
        await Wait("$('#exitPending').innerText.includes('设置')&&$('#exitGuard').scrollWidth<=$('#exitGuard').clientWidth&&$('#exitStay').getBoundingClientRect().right<=innerWidth");
        await CaptureRegion("exit-drafts","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        ExpectNormalExit();
        await Script("setTimeout(()=>$('#exitDiscard').click(),0)");
    }

    // Delay the real UI operation at its bridge boundary. Only mock writers are involved.
    async Task CheckBusyClose(bool write){
        await Script(@"window.holdRequest=method=>{
            const original=send;
            send=(op,...args)=>{
                if(method!==op)return original(op,...args);
                send=original;
                return new Promise((resolve,reject)=>{
                    window.releaseRequest=ok=>{
                        delete window.releaseRequest;
                        if(ok)resolve(original(op,...args));else reject(new Error('模拟写入失败'));
                    };
                });
            };
        }");
        if(write){
            await Script("$('#themePhrases').click()");
            await Wait("!busy&&$$('.pmRow').length===4");
            await Script(@"$$('.pmRow').find(r=>r.textContent.includes('常用浅色')).click();
                window.renameDraft=name=>{const e=$('#phName');e.value=name;e.dispatchEvent(new Event('input',{bubbles:true}))};
                renameDraft('第一次修改')");
            await Wait("!$('#pmConfirm').disabled&&hasPhraseDraft()");
            await Script("holdRequest('savePhraseEdit');$('#pmConfirm').click()");
            await Wait("busy&&!busyReadOnly&&!!window.releaseRequest");
            Close();
            await Wait("!!afterBusy&&$('#toast').textContent.includes('继续退出')&&!$('#pmGuard')");
            await Script("releaseRequest(false)");
            await Wait("!busy&&!afterBusy&&$('#pmGuard')&&$('#pmUnsaved').textContent.includes('尚未保存')&&$('#phName').value==='第一次修改'");
            await Script("$('#pmContinue').click();renameDraft('第二次修改')");
            await Wait("!$('#pmConfirm').disabled&&!$('#pmGuard')");
            await Script("holdRequest('savePhraseEdit');$('#pmConfirm').click()");
            await Wait("busy&&!!window.releaseRequest");
            Close();
            await Wait("!!afterBusy");
        }else{
            await Script("$('#themePlans').click()");
            await Wait("!busy&&$('#planForm')&&!hasPhraseDraft()");
            await Script("holdRequest('planLinks');$('#pmRefresh').click()");
            await Wait("busy&&busyReadOnly&&!!window.releaseRequest&&!hasPhraseDraft()");
        }
        // Do not send a second Close. Either the initial click or the completed
        // write must reach the normal shutdown path, even for an unfinished read.
        ExpectNormalExit();
        if(write)await Script("releaseRequest(true)");
        else Close();
    }

    void ExpectNormalExit(){
        var watchdog=new Timer{Interval=9000};
        bool timedOut=false;
        watchdog.Tick+=(_,_)=>{timedOut=true;watchdog.Stop();TestFailure("Close request was lost");};
        FormClosed+=(_,_)=>{
            watchdog.Dispose();
            if(timedOut||_shutdown?.Task.Status!=TaskStatus.RanToCompletion||_shutdown.Task.Result!=null)return;
            File.WriteAllText(Path.Combine(output,"ui-result.txt"),"PASS");
            Environment.ExitCode=0;
        };
        watchdog.Start();
    }

    async Task CheckPlanEdges(){
        using(var notice=new PlanNotice("未能确认切换结果，请查看 WTM 中的执行记录。")){
            var screen=Screen.FromPoint(Cursor.Position).WorkingArea;
            if(!screen.Contains(notice.Bounds)||notice.ShowInTaskbar)throw new Exception("Notice layout or taskbar");
            HideTestNotice(notice);
            notice.ShowNotice();
            await Task.Delay(160);
            if(!IsWindowVisible(notice.Handle))throw new Exception($"Notice not visible, disposed={notice.IsDisposed}");
            if(GetForegroundWindow()==notice.Handle)throw new Exception($"Notice took focus, handle={notice.Handle}");
            using(var bmp=new Bitmap(notice.Width,notice.Height)){
                notice.DrawToBitmap(bmp,notice.ClientRectangle);
                bmp.Save(Path.Combine(output,"notice.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            if(SendMessage(notice.Handle,0x21,IntPtr.Zero,IntPtr.Zero)!=(IntPtr)3)throw new Exception("Notice mouse activation");
            SendMessage(notice.Handle,0x201,IntPtr.Zero,IntPtr.Zero);
            if(!notice.IsDisposed)throw new Exception("Notice did not dismiss");
        }
        await CheckPlanCommand("invalid",2,false);
        await CheckPlanCommand("eeeeeeee",1,true);
        await CheckPlanCommand("eeeeeeee",1,false);
        await Script("$('#themePlans').click()");
        await Wait("!busy&&$('#planName').value==='系列条件'&&!$('#planRun').disabled&&!$('#planAddLink').disabled");
        await Wait("!$('.isBroken')&&!$('.directValue.invalid')&&$('.directValue').value==='重装系列'&&$('#ruleResult').textContent.includes('保持当前主题')");
        await Script("window.initialKey=data.current;$('#planRun').click()");
        await Wait("!busy&&data.current===initialKey&&$('#planActivity summary').textContent.includes('跳过')&&!$('#phStatus').classList.contains('error')");
        await Script("$('#ruleResult').scrollIntoView({block:'center'})");
        await CaptureRegion("empty-source","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('.directDraw .drawAdd').click();window.weightField=$('.directDraw .drawRows select')");
        await Wait("weightField&&!Array.from(weightField.options).some(o=>o.value==='test-reinstall')");
        _restorePlanSource=true;
        await Script("$('#pmRefresh').click()");
        await Wait("!busy&&Array.from(weightField.options).some(o=>o.value==='test-reinstall')");
        await Script("weightField.value='test-reinstall';weightField.dispatchEvent(new Event('input',{bubbles:true}))");
        await Wait("hasPhraseDraft()&&!$('#planSave').disabled");
        _restorePlanSource=false;
        await Script("$('#pmRefresh').click()");
        await Wait("!busy&&weightField.value==='test-reinstall'&&weightField.selectedOptions[0].textContent.includes('未安装')");
        _restorePlanSource=true;
        await Script("$('#pmRefresh').click()");
        await Wait("!busy&&weightField.value==='test-reinstall'&&!weightField.selectedOptions[0].textContent.includes('未安装')&&$('.directDraw .drawRows input').value==='2'");
        await Script("$('.directDraw .drawRows button').click()");
        await Wait("!busy&&$('#ruleResult').textContent.includes('1 款')&&!$('.directValue').selectedOptions[0].textContent.includes('暂无')&&!hasPhraseDraft()");
        await Script("window.pickPlan=name=>$$('.pmRow').find(row=>row.innerText.includes(name)).click();pickPlan('作者范围')");
        await Wait("$('#planValue').value==='重装作者'&&$('#planKeys').children.length===1");
        _restorePlanSource=false;
        await Script("$('#pmRefresh').click()");
        await Wait("!busy&&$('#planHint').innerText.includes('保持当前主题')&&$('#planValue').value==='重装作者'&&$('#planValue').selectedOptions[0].textContent.includes('暂无')&&!hasPhraseDraft()");
        await Script("$('#planName').value='作者筛选';$('#planName').dispatchEvent(new Event('input'));pickPlan('两款轮换')");
        await Wait("$('#pmGuard')&&!$('#pmSaveDraft').disabled&&$('#pmActions').offsetHeight===0");
        await Script("$('#pmSaveDraft').click()");
        await Wait("!busy&&$('#planName').value==='两款轮换'&&$('#pmRows').textContent.includes('作者筛选')&&!$('#planRun').disabled");
        await Script("$('#planRun').click()");
        await Wait("!busy&&$('#planProgress').value===1&&!$('#planRun').disabled");
        await Script("$('#planRun').click()");
        await Wait("!busy&&$('#planTotal').innerText.includes('本轮已用 2 款')&&$('#planHint').innerText.includes('新一轮')&&$('#planProgress').value===2");
        await Script("$('#drawToggle').click();$('#drawProbe').scrollIntoView({block:'center'})");
        await Wait("!$('#drawBody').hidden&&$('.probeNote').textContent.includes('新一轮')&&$$('.probeScroll .eligible').length===1&&$('#toast').hidden");
        await CaptureRegion("round-complete","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#planRun').click()");
        await Wait("!busy&&$('#planProgress').value===1&&!$('.probeNote').textContent.includes('新一轮')");
        await Script("$('#planAddLink').click();$('#planCode').value='binding';$('#planCode').dispatchEvent(new Event('input'));pickPlan('作者筛选')");
        await Wait("$('#pmGuard')&&!$('#pmSaveDraft').disabled&&$('#pmSaveDraft').textContent==='确认新增'");
        await Script("$('#pmSaveDraft').click()");
        await Wait("!busy&&$('#planName').value==='作者筛选'&&!$('#pmGuard')");
        await Script("pickPlan('两款轮换')");
        await Wait("$('#planLinks').innerText.includes('binding')&&!hasPhraseDraft()");
        var id=await web.CoreWebView2.ExecuteScriptAsync("$('.pmRow[aria-pressed=true]').dataset.id");
        using (Wtm.Core.SwitchGate.StartTrial()) await CheckPlanCommand(id.Trim('"'),1,false);
        await CheckPlanCommand(id.Trim('"'),0,false);
    }
    async Task CheckPlanSources(){
        await Script("$('#settings').click();$('#creator').click();$('#authorName').value='Me';$('#saveOptions').click()");
        await Wait("!busy&&creator&&!rendering&&data.settings.author==='Me'&&$('[data-scope=mine]')");
        await Script("$('#themePlans').click()");
        await Wait("!busy&&$('#planScope option[value=mine]')");
        await Script(@"window.inputSource=(e,v)=>{e.value=v;e.dispatchEvent(new Event('input',{bubbles:true}))};
            $('#planScope').value='mine';$('#planScope').dispatchEvent(new Event('change'));inputSource($('#planName'),'署名轮换')");
        await Wait("!$('#planSave').disabled");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$('.pmRow')&&!$('#planNew').disabled");
        await Script(@"window.sourceId=$('.pmRow').dataset.id;$('#planNew').click();$('#planConditional').click();
            inputSource($('#planName'),'时段署名');inputSource($('.ruleTarget'),'mine');inputSource($('#planFallback'),sourceId)");
        await Wait("!$('#planSave').disabled&&$('#planFallback option[value=mine]')&&$('.directMode')&&$('#ruleResult').textContent.includes('我的作品')");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$$('.pmRow').length===2&&!hasPhraseDraft()");
        await Script("$('#settings').click();$('#reader').click();$('#saveOptions').click()");
        await Wait("!busy&&!creator&&!rendering&&!$('[data-scope=mine]')&&data.settings.author==='Me'");
        await Script("$('#themePlans').click()");
        await Wait(@"!busy&&$('.ruleTarget').value==='mine'&&$('.ruleTarget').selectedOptions[0].disabled&&$('.directMode')&&
            $('#planFallback').value===sourceId&&$('#planFallback').selectedOptions[0].disabled&&!hasPhraseDraft()&&
            $('#ruleResult').textContent.includes('按制作者署名')&&!$('#planForm').innerText.includes('我的作品')");
        await Script("inputSource($('#planName'),'改名保留')");
        await Wait("!$('#planSave').disabled");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$('.pmRow').innerText.includes('改名保留')&&$('.ruleTarget').value==='mine'&&$('#planFallback').value===sourceId");
        await Script("$('.pmRow[data-id=\"'+sourceId+'\"]').click()");
        await Wait("$('#planScope').value==='mine'&&$('#planScope').selectedOptions[0].disabled&&!hasPhraseDraft()");
        await Script("$('#planNew').click();$('#planConditional').click();$('#ruleAdd').click()");
        await Wait(@"$$('.ruleTarget').length===2&&$$('#planScope,.ruleTarget,#planFallback').every(el=>
            ![...el.options].some(o=>o.value==='mine'||o.value===sourceId||o.text.includes('我的作品'))&&
            ['all','fav','author','series','group'].every(k=>[...el.options].some(o=>o.value===k)))");
        await Script("$('.pmRow').click();$('#pmDiscard').click()");
        await Wait("!busy&&!hasPhraseDraft()&&$('.ruleTarget').value==='mine'");
    }
    async Task CheckCombinedPlans(double scale){
        await Script("resizeSide(180);$('#themePlans').click()");
        await Wait("!busy&&$('#planForm')&&!modal.open&&$('#planName')");
        await Script(@"window.setRule=(el,v)=>{el.value=v;el.dispatchEvent(new Event('input',{bubbles:true}))};
            $('#planConditional').click();setRule($('#planName'),'万象时轮');setRule($('.ruleTarget'),'all')");
        await Wait("!$('#planSave').disabled&&$$('.planTrail span').length===2");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$('.pmRow')&&!$('#planRun').disabled");
        await Script(@"window.innerPlan=$('.pmRow').dataset.id;$('#planNew').click();$('#planConditional').click();
            setRule($('#planName'),'两套方案轮换');$('#planPick').value='cycle';$('#planPick').dispatchEvent(new Event('change'))");
        await Wait("$$('.ruleTarget').length===2&&!$('.ruleSpan').offsetWidth&&!$('#ruleAt').offsetWidth");
        await Script("setRule($('.ruleTarget'),innerPlan);setRule($$('.ruleTarget')[1],'all')");
        await Wait("!$('#planSave').disabled&&$$('.planTrail span').length===3&&$('#ruleAt').offsetWidth");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$$('.pmRow').length===2&&!$('#planRun').disabled&&$('#planPick').value==='cycle'&&$$('.planTrail span').length===3&&$('#toast').hidden");
        await CheckPhraseHeading();
        await CaptureRegion("ai-hint","const {x,y,width,height}=$('.pmHeading').getBoundingClientRect();return {x,y,width,height,scale:1/devicePixelRatio}");
        await CaptureRegion("composition","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#drawToggle').click()");
        await Wait("$('#drawBody tbody tr')&&!$('[data-samples]').disabled");
        await Script("$('[data-samples]').click()");
        await Wait("$$('.probeOrder span').length===10&&$$('.probeOrder span').every((e,i)=>e.textContent.includes('万象时轮')===(i%2===0))");
        await Script("$('#drawToggle').click();$('.pmForm').scrollTop=0");
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Wait("innerWidth<940&&['#planForm','#pmDetail','#phrasePage','.ruleDestination','.planTrail','.ruleOrder'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CheckPhraseHeading();
        await CaptureRegion("composition-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Wait("!$('#planRun').disabled");
        await Script("$('#planRun').click()");
        await Wait("!busy&&!$('#planRun').disabled&&$$('.planTrail span').length===2");
        await Script("$('#planActivity summary').click()");
        await Wait("$('#planActivity .logRow.switched')?.innerText.includes('第 3 层')");
        await Script("$('#planRefs button').click()");
        await Wait("$('#planName').value==='万象时轮'&&$('#pickNote').textContent.includes('已被引用')&&!$('.ruleTarget optgroup[label=引用组合方案]')");
        await Script("$('#themePhrases').click()");
        await Wait("!busy&&$('#pmNew')&&$('#pmLaunch')");
        await CheckPhraseHeading();
    }
    async Task CheckThemePlans(double scale){
        await Script("resizeSide(180);$('#themePlans').click()");
        await Wait("!busy&&$('#planForm')&&!modal.open&&$('#planName')&&$('#themePlans').classList.contains('selected')");
        await Wait("!creator&&!$('#planScope option[value=mine]')");
        await Script("window.oldPlanTheme=data.current;$('#planName').value='日常轮换';$('#planName').dispatchEvent(new Event('input'))");
        await Wait("!$('#planSave').disabled&&$('#planKeys').children.length>1");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$('#planRun')&&!$('#planRun').hidden&&!$('#planRun').disabled");
        await Script("$('#planActivity summary').click();$('#drawToggle').click()");
        await Wait("!$('#planRun').disabled&&!$('#drawBody').hidden");
        await Script("$('#planRun').click()");
        await Wait("!busy&&data.current!==oldPlanTheme&&$('#planProgress').value===1&&$('#planActivity').open&&!$('#drawBody').hidden");
        await Wait("$('#planActivity .logRow.switched')");
        await Script("$('#planActivity summary').click()");
        await Wait("$('#planActivity summary').innerText.includes('已切换')");
        await Script(@"$('#planName').value='未保存的修改';$('#planName').dispatchEvent(new Event('input'));
            window.dispatchEvent(new Event('focus'))");
        await Wait("!$('#planSave').disabled&&$('#planName').value==='未保存的修改'&&$('#planProgress').value===1");
        await PressKey("Escape",27);
        await Script("$('.pmRow').click()");
        _settingsButton.PerformClick();
        await Wait("settingsPane.hidden&&$('#pmGuard')&&$('#planName').value==='未保存的修改'&&previewState()===null&&document.activeElement===$('#pmContinue')");
        await CaptureRegion("plan-draft","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await PressKey("Escape",27);
        await Wait("!$('#pmGuard')&&$('#planName').value==='未保存的修改'");
        await Script("$('#planNew').click()");
        await Wait("$('#pmGuard')&&!$('#pmSaveDraft').disabled&&$('#planName').value==='未保存的修改'");
        await Script("$('#pmContinue').click()");
        await Script("$('#planCancel').click()");
        await Wait("!$('#planRun').disabled");
        await CheckPhraseHeading();
        await Wait("$('.pmLead').innerText.includes('按规则')&&$('.pmExample').innerText.includes('单轮随机')&&!$('.pmHeading').innerText.includes('主题短语')&&$('.planPreview + .planBinding')&&$('#planLinkNote').innerText.includes('WTM')");
        await Script("$('#planAddLink').click();$('#planLinkName').value='我的作品全随机';$('#planCode').value='wtmss';$('#planCode').dispatchEvent(new Event('input'));$('#planLink').click()");
        await Wait("!busy&&$('#planLinks').innerText.includes('wtmss')");
        await Script("$('#planLinks [data-edit]').click()");
        await Wait("$('#planLinkName').value==='我的作品全随机'&&$('#phText').value.includes('--run-plan')");
        await Wait("!$('.phExplain').hidden&&$('.phExplain').textContent.includes('proc.run')&&$('#pmActions').hidden&&$('.pmFooter #planLink').getBoundingClientRect().bottom<=innerHeight");
        await Script("window.planTail=$('#phText').value.slice($('#phText').value.indexOf('proc.run'));$('#planLinkName').value='〔我的作品全随机〕';$('#planCode').value='wtmnew';$('#planCode').dispatchEvent(new Event('input'))");
        await Wait("!$('#planLink').disabled&&$('#phText').value.includes('〔我的作品全随机〕')&&$('#phText').value.endsWith(planTail)");
        await PressKey("Escape",27);
        await Wait("$('#pmGuard')&&$('#pmUnsaved').textContent.includes('关联短语')&&$('#planDraw').inert");
        await Script("$('#pmContinue').click();$('#themePhrases').click()");
        await Wait("$('#pmGuard')&&$('#pmSaveDraft').textContent==='备份并保存'&&$('#planCode').value==='wtmnew'");
        await Script("$('#pmContinue').click()");
        await Wait("$('#toast').hidden");
        await CaptureRegion("plan-edit","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#planLink').click()");
        await Wait("!busy&&!$('#pmActions').hidden&&!$('#planLinkCancel')&&$('#planLinks').innerText.includes('〔我的作品全随机〕')&&$('#planLinks').innerText.includes('wtmnew')&&!$('#planLinks').innerText.includes('wtmss')&&$('#planProgress').value===1");
        await Script("$('#planAddLink').click();$('#planCode').value='second';$('#planCode').dispatchEvent(new Event('input'));$('#planLink').click()");
        await Wait("!busy&&$$('.planLinkRow').length===2&&$('#themePlans small').textContent==='1'&&$('#themePhrases small').textContent==='4'");
        await Script("$$('.planLinkRow').find(r=>r.innerText.includes('second')).querySelector('[data-delete]').click();$('#planLinkCancel').click()");
        await Wait("!modal.open&&$$('.planLinkRow').length===2");
        await Script("$$('.planLinkRow').find(r=>r.innerText.includes('second')).querySelector('[data-delete]').click();$('#planLink').click()");
        await Wait("!busy&&$$('.planLinkRow').length===1&&$('#planLinks').innerText.includes('wtmnew')&&$('#planName').value==='日常轮换'&&$('#planProgress').value===1");
        await Script("$('#planNew').click();$('#planName').value='作者精选';$('#planScope').value='author';$('#planScope').dispatchEvent(new Event('change'))");
        await Wait("!$('#planSave').disabled&&$('#planKeys').children.length>0");
        await Script("$('#planName').value='日常轮换';$('#planName').dispatchEvent(new Event('input'));$('.pmRow').click()");
        await Wait("$('#pmGuard')&&!$('#pmSaveDraft').disabled");
        await Script("$('#pmSaveDraft').click()");
        await Wait("!busy&&!$('#pmGuard')&&$('#phStatus').textContent.includes('同名')&&$('#planRun').hidden&&$('#planScope').value==='author'");
        await Script("$('#planName').value='作者精选';$('#planName').dispatchEvent(new Event('input'))");
        await Wait("!$('#planSave').disabled");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$$('.pmRow').length===2");
        await Script("$$('.pmRow').find(e=>e.textContent.includes('日常轮换')).click()");
        await Wait("$('#planProgress').value===1&&$('#planLinks').innerText.includes('wtmnew')");
        await Wait("$('#toast').hidden");
        await CaptureRegion("plan-main","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script(@"window.setDraw=(el,v)=>{el.value=v;el.dispatchEvent(new Event('input',{bubbles:true}))};
            $('.drawBox summary').click();setDraw($('.drawCooling'),'fixed');setDraw($('.drawCool'),'999')");
        await Wait("!$('#basicAdvice').hidden&&$('#basicAdvice').innerText.includes('固定轮换')");
        await Script("$('.drawBox').scrollIntoView({block:'center'})");
        await CaptureRegion("cool-warning","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("setDraw($('.drawCooling'),'auto');$('#drawToggle').click()");
        await Wait("!$('#drawBody').hidden&&$('#planKeys').hidden&&$('#drawBody strong').textContent.includes('冷却上限')&&$$('#drawBody tbody tr').length>1");
        await Script("window.beforeDraw=data.current;$$('[data-samples]')[1].click()");
        await Wait("$$('.probeOrder span').length===100&&$('#planProgress').value===1&&data.current===beforeDraw&&!$('#planSave').disabled");
        await Script("$('#drawProbe').scrollIntoView({block:'center'})");
        await CaptureRegion("draw-simulation","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("setDraw($('.probeTools input'),'zzzzz-no-results')");
        await Wait("!$('.probeEmpty').hidden");
        await Script("setDraw($('.probeTools input'),'');$('.probeSeq').click()");
        await Wait("!$('.probeOrder').hidden&&$('.probeOrder').children.length===100");
        await Script(@"$('#drawToggle').click();
            $$('.drawTabs button')[1].click();setDraw($('.drawPrefer'),'stale');$('.drawAvoid').click();$('.drawBalance').click();
            $('.drawBox').scrollIntoView({block:'center'})");
        await Wait("!$('#planSave').disabled&&!$('.drawPeriod')&&!$('.rulePeriod')&&$('.drawBox summary').innerText.includes('系列均衡')");
        await CaptureRegion("draw-preference","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$$('.drawTabs button')[2].click();setDraw($('.drawFavorite'),'2');setDraw($('.drawFresh'),'3');$('.drawAdd').click()");
        await Wait("$('#planSave').disabled&&$('#planHint').innerText.includes('请选择主题')");
        await Script("setDraw($('.drawRows select'),$('.drawRows select').options[1].value);setDraw($('.drawRows input'),'0.5');$('.drawBox').scrollIntoView({block:'center'})");
        await Wait("!$('#planSave').disabled&&$('.drawBox summary').innerText.includes('单独加权 1 款')");
        await Script("$('.drawAdd').click()");
        await Wait("$$('.drawRows select').length===2&&$$('.drawRows select')[1].options[1].disabled&&$('.drawAdd').disabled&&$('.drawBox summary').innerText.includes('单独加权 1 款')");
        await Script("setDraw($$('.drawRows select')[1],$$('.drawRows select')[1].options[2].value)");
        await Wait("!$('#planSave').disabled&&$('.drawBox summary').innerText.includes('单独加权 2 款')&&$('.drawRows select').options[2].disabled");
        await Script("setDraw($$('.drawRows select')[1],$$('.drawRows select')[1].options[3].value)");
        await Wait("!$('.drawRows select').options[2].disabled&&$('.drawRows select').options[3].disabled");
        await Script("$$('.drawRows button')[1].click()");
        await Wait("!$('#planSave').disabled&&!$('.drawRows select').options[3].disabled&&$('.drawBox summary').innerText.includes('单独加权 1 款')");
        await CaptureRegion("draw-weights","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#planSave').click()");
        await Wait("!busy&&!$('.drawBox').open&&$('.drawCooling').value==='auto'&&$('.drawRows input').value==='0.5'&&$('#planProgress').value===1&&!$('#planRun').disabled");
        await Script("$('.drawBox summary').click();$$('.drawTabs button')[2].click();$('.drawRows button').click()");
        await Wait("!$('#planSave').disabled&&!$('.drawRows input')");
        await Script("$('#planCancel').click()");
        await Wait("$('.drawRows input').value==='0.5'&&!$('#planRun').disabled");
        await Script("$('#planRun').click()");
        await Wait("!busy&&$('#planProgress').value===2&&!$('#planRun').disabled");
        await Script("window.heldDraw=data.current;$('#planRun').click()");
        await Wait("!busy&&$('#planProgress').value===3&&data.current!==heldDraw&&$('#toast').hidden");
        await CaptureRegion("draw-summary","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Script("applyUiTheme('green');document.documentElement.style.fontSize='18px';$('.planBinding').scrollIntoView({block:'center'})");
        await Wait("innerWidth<940&&['#planForm','#pmDetail','#phrasePage','.pmHeading','.planLinkRow'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureRegion("plan-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await CheckMinPhraseWidth("plan");
        await Script("$('#pmDelete').click();$('#planDelete').click()");
        await Wait("!busy&&$('#phStatus').innerText.includes('关联短语')&&$$('.pmRow').length===2");
        await Script("$('#themePhrases').click()");
        await Wait("$$('.pmRow').length===4&&!$('#pmRows').innerText.includes('wtmnew')&&!$('#pmFilter').textContent.includes('WTM 方案')&&$('#themePhrases small').textContent==='4'&&$('#themePlans small').textContent==='2'");
        await Wait("$('.pmIndex').offsetWidth===144");
        await CheckMinPhraseWidth("phrase-large");
        await Script("$('#themePlans').click()");
        await Wait("!busy&&$$('.pmRow').length===2");
        await Script("$$('.pmRow').find(e=>e.textContent.includes('日常轮换')).click();$('#planLinks [data-edit]').click()");
        await Wait("$('#planLinkName').value==='〔我的作品全随机〕'&&$('#phText').value.endsWith(planTail)");
        await Wait("$('#pmActions').hidden&&$('.pmFooter #planLink').getBoundingClientRect().bottom<=innerHeight");
        await CaptureRegion("plan-link-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#planLinkName').value='第二次改名';$('#planWeight').value=350;$('#planPosition').value=2;$('#planEnabled').click()");
        await Wait("!$('#planLink').disabled&&$('#phText').value.includes('第二次改名')&&$('#phText').value.endsWith(planTail)");
        await Script("$('#planLink').click()");
        await Wait("!busy&&$('#planLinks').innerText.includes('第二次改名')&&$('#planLinks').innerText.includes('已停用')");
        await Script("$('#planLinks [data-edit]').click()");
        await Wait("$('#planWeight').value==='350'&&$('#planPosition').value==='2'&&!$('#planEnabled').checked");
        await Script("$('#planLinkCancel').click();$('#planLinks [data-delete]').click();$('#planLink').click()");
        await Wait("!busy&&!$('.planLinkRow')&&$('#themePlans small').textContent==='2'");
        await Script(@"window.dayPlan=$$('.pmRow').find(r=>r.textContent.includes('日常轮换')).dataset.id;
            window.altPlan=$$('.pmRow').find(r=>r.textContent.includes('作者精选')).dataset.id;
            window.setRule=(el,v)=>{el.value=v;el.dispatchEvent(new Event('input',{bubbles:true}))};
            $('#planNew').click();$('#planConditional').click();setRule($('#planName'),'早晚换主题')");
        await Wait("!$('#planConditions').hidden&&$('#planSave').disabled&&$('#ruleResult').textContent.includes('普通方案')");
        await Wait("$('.ruleDay').checked&&$('.ruleStart').hidden&&$('.ruleFallback .periodPick').hidden&&$('.fallbackNote').hidden");
        await Wait("!$('.ruleTarget option[value=mine],#planFallback option[value=mine]')");
        await Script("setRule($('.ruleTarget'),dayPlan);setRule($('.rulePeriod'),'month')");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('每月一款')");
        await Script("$('.planRule').scrollIntoView({block:'start'})");
        await CaptureRegion("period-default","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script(@"$('.ruleDay').click();setRule($('.rulePeriod'),'day');setRule($('.ruleStart'),'22:00');setRule($('.ruleEnd'),'06:00');
            $('.planRule summary').click();setRule($('.ruleDates'),'range');setRule($('.ruleFrom'),'2026-12-01');setRule($('.ruleTo'),'2026-12-18');
            $('.ruleWeek input[value=""6""]').click();$('.ruleWeek input[value=""7""]').click();
            setRule($('#planFallback'),altPlan);setRule($('.ruleFallback .rulePeriod'),'month');setRule($('#ruleAt'),'2026-12-19T04:00')");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('日常轮换')&&$('.ruleOver').offsetHeight>0&&['.planRule','#planConditions','.pmForm','#phrasePage'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await Script("$('.planRule').scrollIntoView({block:'start'})");
        await CaptureRegion("conditional-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("setRule($('#ruleAt'),'2026-12-19T06:00')");
        await Wait("$('#ruleResult').textContent.includes('备用目标')&&$('#ruleResult').textContent.includes('作者精选')&&$('#ruleResult').textContent.includes('每月一款')");
        await Wait("!$('.fallbackNote').hidden&&$('.fallbackNote').innerText.includes('触发当天')&&$('.fallbackNote').innerText.includes('跨午夜')");
        await Script("$('.fallbackNote').scrollIntoView({block:'center'})");
        await CaptureRegion("fallback-night","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#ruleAdd').click();setRule($$('.ruleTarget')[1],altPlan);$$('.ruleDay')[1].click();setRule($('#ruleAt'),'2026-12-19T04:00')");
        await Wait("$('.coverPlot .stacked')&&$('#ruleResult').textContent.includes('按 2026-12-18')&&$$('.coverDay').length===7");
        await Script("$('#coverMap summary').click();$('#coverMap').scrollIntoView({block:'center'})");
        await Wait("['#coverMap','.coverBody','.pmForm','#planConditions'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureRegion("cover-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#coverMap [data-week=\"1\"]').click()");
        await Wait("$('#ruleAt').value==='2026-12-26T04:00'&&!$('.coverPlot .stacked')&&$('#ruleResult').textContent.includes('作者精选')");
        await Script("$('#coverMap [data-week=\"-1\"]').click()");
        await Wait("$('.coverPlot .stacked')");
        await Script("$('.coverPlot .stacked').click()");
        await Wait("$('#ruleAt').value==='2026-12-14T00:00'||$('#ruleAt').value==='2026-12-14T22:00'");
        await Script("$('#coverMap summary').click();setRule($('#ruleAt'),'2026-12-19T04:00')");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('日常轮换')");
        await Script("$$('.ruleOrder')[1].querySelector('[title=上移]').click()");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('作者精选')");
        await Script("$('.ruleOrder [title=下移]').click();$('#planSave').focus()");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('日常轮换')");
        await Script(@"setRule($$('.ruleTarget')[1],'author');setRule($('.directValue'),$('.directValue option:nth-child(2)').value);
            setRule($('#planFallback'),'fav');setRule($('#ruleAt'),'2026-12-19T08:00')");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('作者 ·')&&$$('.directMode').length===2");
        await Script("setRule($$('.ruleTarget')[1],'series');setRule($('.directValue'),'Palette');setRule($('.directMode'),'random')");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('系列 ·')&&$('#ruleResult').textContent.includes('普通随机')");
        await Script(@"$('.planRule .drawBox summary').click();setRule($$('.planRule .rulePeriod')[1],'week');
            setRule($('.planRule .drawCooling'),'fixed');setRule($('.planRule .drawCool'),'3');setRule($('.ruleFallback .drawPrefer'),'rare');setRule($('.ruleFallback .drawCooling'),'auto');
            $('.planRule .drawBox').scrollIntoView({block:'center'})");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('每周一款')&&['.planRule .drawBox','.planRule .drawTabs','.pmForm'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureRegion("draw-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#drawToggle').click()");
        await Wait("!$('#drawBody').hidden&&$('#drawBody tbody tr')&&!$('#drawBody').hasAttribute('aria-busy')");
        await Script("$$('[data-samples]')[0].click()");
        await Wait("$$('.probeOrder span').length===10&&$('.probeBar').innerText.includes('10 周')&&['.probeScroll','#drawBody','#planConditions','.pmForm'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await Script("$('#drawProbe').scrollIntoView({block:'center'})");
        await CaptureRegion("draw-simulation-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#drawToggle').click()");
        await Script("setRule($('.directMode'),'cycle')");
        await Wait("$('.planRule .drawBox').hidden&&!$('#planSave').disabled&&$('#ruleResult').textContent.includes('每周一款')&&$('#ruleResult').textContent.includes('下次轮换')");
        await Script("setRule($$('.planRule .rulePeriod')[1],'custom');setRule($$('.periodDays')[1],'0')");
        await Wait("$('#planSave').disabled&&$('#ruleResult').textContent.includes('3650')");
        await Script("setRule($$('.periodDays')[1],'3');setRule($$('.periodAnchor')[1],'2026-12-01');$$('.planRule')[1].scrollIntoView({block:'center'})");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('每 3 天一款')&&$('#ruleResult').textContent.includes('2026-12-19 至 2026-12-21')&&['#planConditions','.pmForm'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureRegion("period-custom","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("setRule($$('.planRule .rulePeriod')[1],'week');setRule($('.directMode'),'random')");
        await Wait("!$('.planRule .drawBox').hidden&&!$('#planSave').disabled&&$('#ruleResult').textContent.includes('每周一款')");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$('#themePlans small').textContent==='3'&&$('#planConditional').checked&&$$('.planRule').length===2&&$('#ruleResult').textContent.includes('当前')");
        await Wait("$('.ruleFallback .drawPrefer').value==='rare'&&$('.ruleFallback .rulePeriod').value==='month'&&$('.rulePeriod').value==='day'&&$$('.planRule .rulePeriod')[1].value==='week'&&$('.planRule .drawCool').value==='3'");
        await Wait("$$('.planGroup').length===2&&$('.conditionalList .pmRow')&&$('#planRefs').innerText.includes('日常轮换')&&$('#planFallback').value==='fav'&&$('.directMode').value==='random'&&['#pmRows','.planGroup','.ruleDestination','#planConditions'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await Script("$('#planAddLink').click();setRule($('#planCode'),'wtmwhen');$('#planCode').oninput();$('#planLink').click()");
        await Wait("!busy&&$('#planLinks').innerText.includes('wtmwhen')");
        ClientSize=new Size((int)(1340*scale),(int)(835*scale));
        await Script("applyUiTheme('nord');styleText(document.documentElement,data.settings.font);$('#pmSplit').ondblclick();setRule($('#ruleAt'),'2026-12-19T04:00');$('.pmForm').scrollTop=0");
        await Wait("innerWidth>1100&&$('#ruleResult').textContent.includes('日常轮换')&&!$('#planRun').disabled&&$('#planSave').disabled");
        await Wait("$('#toast').hidden&&$$('.ruleOrder').every(e=>e.scrollWidth<=e.clientWidth+1)");
        await CaptureRegion("conditional-main","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('.rulePreview').scrollIntoView({block:'center'})");
        await CaptureRegion("conditional-preview","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('.ruleDay').click();setRule($('.ruleDates'),'day');setRule($('.ruleFrom'),'2026-12-18');setRule($('#ruleAt'),'2026-12-18T10:30')");
        await Wait("!$('#planSave').disabled&&$('#ruleResult').textContent.includes('日常轮换')");
        await Script("$('#planSave').click()");
        await Wait("!busy&&$('.ruleDay').checked&&$('.ruleDates').value==='day'&&$('#planLinks').innerText.includes('wtmwhen')");
        await Script("$('#ruleNow').click()");
        await Wait("!$('#planRun').disabled&&!$('#ruleAt').value");
        await Script("$('#planRefs button').click()");
        await Wait("$('#planName').value==='日常轮换'&&$('#planRefs').innerText.includes('早晚换主题')&&$('#toast').hidden");
        await Script("$('#pmDelete').click()");
        await Wait("!$('#planRemove').hidden&&$('#planRemove').innerText.includes('早晚换主题')&&$('#planRemove').innerText.includes('失效')&&!modal.open");
        await CaptureRegion("reference-confirm","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#planKeep').click();$('#planRefs button').click()");
        await Wait("$('#planName').value==='早晚换主题'&&!$('#planRun').disabled");
        await Script("$('#planRefs button').click();$('#pmDelete').click();$('#planDelete').click()");
        await Wait("!busy&&$$('.pmRow').length===2&&$('.pmRow.isBroken strong').textContent.includes('已失效')&&$('.planBroken').innerText.includes('日常轮换')&&$('#planRun').disabled&&$('#planAddLink').disabled&&$('#planSave').disabled");
        await Wait("!$('#coverMap').hidden&&$('.coverPlot .coverAxis')&&$('#ruleResult').textContent.includes('当前')");
        await CaptureRegion("condition-invalid","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("setRule($('.ruleTarget'),'group')");
        await Wait("$('.directValue')&&$('.ruleDestination input[type=checkbox]')&&$('#planSave').disabled&&!$('#coverMap').hidden&&!$('.coverKey').textContent.includes('请选择')");
        await Script("setRule($('.ruleTarget'),'fav')");
        await Wait("!$('#planSave').disabled&&$('#planRun').disabled");
        await Script("$('#planSave').click()");
        await Wait("!busy&&!$('.pmRow.isBroken')&&!$('.planBroken')&&!$('#planRun').disabled&&!$('#planAddLink').disabled&&$('#planLinks').innerText.includes('wtmwhen')");
        await Script("$('#planLinks [data-delete]').click();$('#planLink').click()");
        await Wait("!busy&&!$('.planLinkRow')");
        await Script("$('#pmDelete').click();$('#planDelete').click()");
        await Wait("!busy&&$$('.pmRow').length===1&&$('#planName').value==='作者精选'&&$('#themePlans small').textContent==='1'");
        await Script(@"window.recordDone=false;(async()=>{
            const fixture=await send('savePlan',{name:'午后轮换',mode:'conditional',rules:[{allDay:true,target:{scope:'all',mode:'cycle'}}]});
            await send('executePlan',{id:fixture.id});
            try{await send('executePlan',{id:dayPlan});}catch{}
            await send('executePlan',{id:fixture.id});
            await send('deletePlan',{id:fixture.id,revision:fixture.revision});
            window.recordDone=true;
        })()");
        await Wait("recordDone");
        await Script("$('#planActivity summary').click();$('#planActivity [data-filter=all]').click();$('.pmForm').scrollTop=0");
        await Wait("$('.logRow.failed')&&$$('.logRow.switched').length>=3");
        await CaptureRegion("activity","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Wait("!$('.logPager').hidden&&$('.logTools small').textContent.includes('永久')&&$$('.logRow').length===100");
        await Script("$('.logPager [data-next]').click()");
        await Wait("$('.logPager span').textContent.includes('2')&&$('.logPager [data-next]').disabled&&$('.logRow').innerText.includes('隔离测试')");
        await Script("$('.logPager [data-prev]').click()");
        await Wait("$('.logPager [data-prev]').disabled&&$$('.logRow').length===100");
        await Script("$('#planActivity [data-filter=failed]').click()");
        await Wait("$('.logRow.failed')&&!$('.logRow.switched')&&$('#planActivity summary').innerText.includes('执行失败')");
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Script("$('#planActivity [data-filter=all]').click();styleText(document.documentElement,{...data.settings.font,size:18});applyUiTheme('green')");
        await Wait("innerWidth<940&&['#planActivity','.logList','.logTools','.pmForm'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureRegion("activity-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        ClientSize=new Size((int)(1340*scale),(int)(835*scale));
        await Script("applyUiTheme('nord');styleText(document.documentElement,data.settings.font)");
        await Script(@"$('#planNew').click();$('#planConditional').click();
            setRule($('#planName'),'工作与休息');setRule($('.ruleTarget'),'fav');$('.ruleDay').click();
            setRule($('.ruleStart'),'22:30');setRule($('.ruleEnd'),'07:00');
            $('#ruleAdd').click();setRule($$('.ruleTarget')[1],altPlan);
            setRule($$('.ruleStart')[1],'06:00');setRule($$('.ruleEnd')[1],'18:00');
            $$('.planRule')[1].querySelectorAll('.ruleWeek input').forEach(el=>{if(+el.value>=6)el.click()});
            setRule($('#planFallback'),'all');setRule($('#ruleAt'),'2027-02-03T15:30')");
        await Wait("!$('#planSave').disabled&&$('.coverPlot .stacked')&&$('.coverNotes').textContent.includes('优先执行')");
        await Script("$('#coverMap summary').click();$('#coverMap').scrollIntoView({block:'center'})");
        await CaptureRegion("coverage","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#planCancel').click()");
        await Wait("$$('.pmTools button').length===2&&$('#pmAi')&&$('#pmRefresh')&&$('#planNew')");
        await PressKey("Escape",27);
        await Wait("!$('#phrasePage').hidden&&!$('#pmGuard')");
        await Script("$('#nav [data-scope=all]').click()");
        await Wait("$('#phrasePage').hidden&&!$('main').hidden");
    }
    async Task CheckThemePhrases(double scale) {
        await Script("resizeSide(192);$('#themePhrases').click()");
        await Wait("!modal.open&&!$('#phrasePage').hidden&&$('main').hidden&&$$('.pmRow').length===4&&$('#pmRows').innerText.includes('随机切换')&&$('#pmRows').innerText.includes('候选组')");
        await CheckPhraseHeading();
        await Wait("$('.pmLead').innerText.includes('清风直接切换')&&$('.pmLead').innerText.includes('关闭 WTM')");
        await Script("$$('.pmRow').find(r=>r.textContent.includes('常用浅色')).click()");
        await Wait("$('#pmRule').innerText.includes('下一款')");
        await CaptureRegion("phrase-main","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("window.phIndexWidth=$('.pmIndex').offsetWidth; window.phDrag={getBoundingClientRect:()=>({left:192+phIndexWidth-60,top:200,width:2,height:2})}");
        await NavMouse("mousePressed","$('#pmSplit')");
        await NavMouse("mouseMoved","phDrag");
        await NavMouse("mouseReleased","phDrag");
        await Wait("!requests.size&&data.settings.phraseWidth>0&&$('.pmIndex').offsetWidth<phIndexWidth-40");
        await CheckMinPhraseWidth("phrase");
        await Script("$('#pmSplit').dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight'}));$('.phraseDetails summary').click()");
        await Wait("data.settings.phraseExpanded&&!requests.size");
        await Script("$$('.pmRow').find(r=>r.textContent.includes('【主题集】')).click()");
        await Wait("$('#phName').value==='【主题集】'&&$('#phText').value.includes('【主题集】')");
        await Wait("$('.phraseDetails').open&&$('.phSS')&&$$('.phCC').length===2&&$('.phPretty').textContent===$('#phText').value");
        await Script("$('.phPretty .phCC').nextElementSibling.click()");
        await Wait("$$('.phMatch').length===2&&$$('.phMatch').map(e=>e.textContent).join('')==='()'");
        await CaptureRegion("phrase-choices","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('.phRaw').click()");
        await Wait("!$('#phText').hidden&&$('.phPretty').hidden&&$('#phText').value.startsWith('$SS(')");
        await Wait("$$('.pmAlias').map(el=>el.value).join(',')==='蓝,绿'");
        await Script("window.pmType=(el,value)=>{el.value=value;el.dispatchEvent(new Event('input',{bubbles:true}))};pmType($('.pmAlias'),'  ')");
        await Wait("$('#pmConfirm').disabled&&$('#phStatus').textContent.includes('候选名称')");
        await Script("pmType($('#pmSearch'),'上一款');$('#pmFilter').value='自定义';$('#pmFilter').dispatchEvent(new Event('change'))");
        await Wait("$('.pmAlias').value==='  '&&$$('.pmRow').length===1&&$('#phName').value==='【主题集】'");
        await PressKey("F5",116);
        await Wait("$('#pmGuard')&&$('#pmSaveDraft').disabled&&$('.pmAlias').value==='  '");
        await Script("$('#pmContinue').click();$('#pmFilter').value='';pmType($('#pmSearch'),'')");
        await Script("pmType($('.pmAlias'),'海蓝');$('#pmKeys [data-move=\"1\"]').click()");
        await Wait("!$('#pmConfirm').disabled&&$$('.pmAlias')[1].value==='海蓝'&&$('#phText').value.includes('$CC(\"海蓝\", ime.theme(\"default\"))')");
        await Script("$('#pmConfirm').click()");
        await Wait("!busy&&$('#pmConfirm').disabled&&$$('.pmAlias').map(el=>el.value).join(',')==='绿,海蓝'");
        await Script("$$('.pmRow').find(r=>r.textContent.includes('上一款')).click();pmType($('#phName'),'换回上一款')");
        await Wait("!$('#phName').readOnly&&!$('#pmConfirm').disabled&&$('#phText').value==='$CC(\"换回上一款\", ime.theme_cycle(\"prev\"))'");
        await Script("$('#pmConfirm').click()");
        await Wait("!busy&&$('#pmRows').innerText.includes('换回上一款')&&$('#pmConfirm').disabled");
        await Script("$$('.pmRow').find(r=>r.textContent.includes('深色')).click()");
        await Wait("$('#phRandom').checked&&$('#phName').value==='深色随机'&&$('#phText').value.includes('uuid()')");
        await Wait("$('.phraseDetails').open&&!$('.phExplain').hidden&&$('.phPretty').textContent===$('#phText').value");
        await Script("$('.phPretty .phString').click();$('.pmForm').scrollTop=10000");
        await CaptureRegion("phrase-manager","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Wait("innerWidth<940&&['#pmRows','#pmDetail','.pmForm','#phrasePage'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureRegion("phrase-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        ClientSize=new Size((int)(1340*scale),(int)(835*scale));
        await Script("$('#pmSearch').value='深色';$('#pmSearch').dispatchEvent(new Event('input'))");
        await Wait("$('#phRandom').checked&&$('#pmConfirm').disabled&&$('#phText').value.includes('uuid()')");
        await Script("$('#phCycle').click();$('#pmEnabled').click();$('#phCode').value='demoedit';$('#phCode').dispatchEvent(new Event('input'));$('#pmKeys [data-move=\"1\"]').click()");
        await Wait("!$('#pmConfirm').disabled&&$('#phText').value.includes('|amber|violet|')");
        await CaptureUI("phrase-edit");
        await Script("pmType($('#pmSearch'),'');$$('.pmRow').find(x=>x.textContent.includes('上一款')).click()");
        await Wait("$('#pmGuard')&&!$('#pmSaveDraft').disabled&&$('#pmSaveDraft').textContent==='备份并保存'");
        await Script("$('#pmSaveDraft').click()");
        await Wait("!busy&&$$('.pmRow').length===4&&$('#pmRows').innerText.includes('demoedit')&&$('#pmRows').innerText.includes('已停用')&&$('#phName').value==='换回上一款'");
        await Script("$$('.pmRow').find(x=>x.textContent.includes('demoedit')).click()");
        await Script("$('#pmDelete').click()");
        await Wait("!modal.open&&!$('#pmDeleteConfirm').hidden&&$('#pmDeleteConfirm').textContent.includes('demoedit')");
        await Script("$('#pmCancelDelete').click()");
        await Wait("$$('.pmRow').length===4&&$('#pmDeleteConfirm').hidden");
        await Script("$('#pmDelete').click();$('#pmRemove').click()");
        await Wait("!busy&&$$('.pmRow').length===3&&$('#themePhrases small').textContent==='3'&&!$('#pmRows').innerText.includes('demoedit')");
        await Script("$('#pmNew').click();$('#phName').value='自选(夏日)';$('#phRandom').click();$('#pmOptions input').click();$$('#pmOptions input')[1].click()");
        await Wait("!$('#pmConfirm').disabled&&$('#pmKeys').children.length===2&&$('#phText').value.includes('uuid()')&&!modal.open");
        await CaptureRegion("phrase-new","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Script("applyUiTheme('green');document.documentElement.style.fontSize='18px';$('#pmAll').click();$('#pmPicker').scrollIntoView({block:'nearest'})");
        await Wait("innerWidth<940&&!$('#pmConfirm').disabled&&$('#pmKeys').children.length>3&&$('#pmKeys').scrollHeight>$('#pmKeys').clientHeight&&['#pmOptions','#pmDetail','.pmForm','#phrasePage','.phPretty'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)&&$('.phPretty').textContent===$('#phText').value");
        await CheckPhraseHeading();
        await CaptureRegion("phrase-narrow","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Wait("$('#phStatus').textContent.includes(new TextEncoder().encode($('#phText').value).length+' 字节（UTF-8）')&&$('#pmRule').textContent.includes('两份名单')");
        await Script("$('#nav [data-scope=all]').click()");
        await Wait("$('#pmGuard')&&!$('#pmSaveDraft').disabled&&$('#pmSaveDraft').innerText==='确认新增'&&['#pmGuard','#phrasePage','.pmLayout'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureRegion("phrase-draft-small","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await PressKey("Escape",27);
        await PressKey("Escape",27);
        await Wait("!$('#pmGuard')&&$('#pmPicker').hidden&&$('#phName').value==='自选(夏日)'");
        await Script("$('#pmAdd').click()");
        await Script("$('#phChoices').click();pmType($('.pmAlias'),'首选');$('#phRandom').click();$('#phChoices').click()");
        await Wait("$('.pmAlias').value==='首选'&&$('#phText').value.includes('$CC(\"首选\",')&&$('#pmKeys').scrollWidth<=$('#pmKeys').clientWidth+1");
        await Script("$('#pmNone').click();$('#pmOptions input').click();$$('#pmOptions input')[1].click();applyUiTheme('nord');styleText(document.documentElement,data.settings.font)");
        ClientSize=new Size((int)(1340*scale),(int)(835*scale));
        await Script("$('#pmFind').value=$$('#pmOptions input')[2].value;$('#pmFind').dispatchEvent(new Event('input'));$('#pmAll').click()");
        await Wait("$('#pmKeys').children.length>=3");
        await Script("$('#pmNone').click();$('#pmAdd').click();$('#phChoices').click()");
        await Wait("!$('#pmConfirm').disabled&&$('#phText').value.startsWith('$SS(')&&$('.phExplain').hidden&&$('.phPretty').textContent===$('#phText').value");
        await Script("pmType($('.pmAlias'),'自定候选')");
        await Wait("!$('#pmConfirm').disabled&&$('#phText').value.includes('$CC(\"自定候选\",')");
        await Script("window.pmExpected=$('#phText').value;$('#pmConfirm').click()");
        await Wait("!busy&&$$('.pmRow').length===4&&$('#themePhrases small').textContent==='4'&&$('#phName').value==='自选(夏日)'&&$('#phText').value===pmExpected&&$('.phraseDetails').open");
        await Script("$('#pmNew').click();$('#pmReset').click()");
        await Wait("$('#phName').value==='自选(夏日)'&&$('#phText').value===pmExpected");
        await Script("$('#settings').click()");
        await Wait("!settingsPane.hidden&&$('#phrasePage').hidden");
        await Script("$('#themePhrases').click()");
        await Wait("settingsPane.hidden&&!$('#phrasePage').hidden&&$$('.pmRow').length===4&&$('.phraseDetails').open&&$('.pmIndex').offsetWidth===data.settings.phraseWidth");
        await Script("$('#pmSplit').ondblclick();$('.phraseDetails summary').click()");
        await Wait("!data.settings.phraseExpanded&&!data.settings.phraseWidth&&$('.pmIndex').offsetWidth===phIndexWidth");
        await PressKey("Escape",27);
        await Wait("!$('#phrasePage').hidden&&!$('#pmGuard')");
        await Script("$('#nav [data-scope=all]').click()");
        await Wait("$('#phrasePage').hidden&&!$('main').hidden&&scope==='all'");
    }

    async Task CheckSearch(string id,string scope,string term) {
        await Script(@"window.searchField=$('#"+id+@"');
            window.historyButton=searchField.parentElement.querySelector('.searchHistoryButton')");
        await Wait("historyButton.offsetWidth>0");
        await NavMouse("mousePressed","historyButton");
        await NavMouse("mouseReleased","historyButton");
        await Wait("!$('#recentSearches').hidden&&!$('#searchEmpty').hidden&&$('#clearSearches').hidden&&document.activeElement===searchField");
        if(id=="query")await CaptureRegion("history-empty",@"const {x,y,width}=$('.search').getBoundingClientRect();
            return {x:x-5,y:y-5,width:width+10,height:$('#recentSearches').getBoundingClientRect().bottom-y+12,scale:1}");
        await Script(@"
            searchField.dispatchEvent(new CompositionEvent('compositionstart'));
            searchField.value='pinyin';searchField.dispatchEvent(new InputEvent('input',{isComposing:true}));
            searchField.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',isComposing:true,bubbles:true}));
            searchField.value='"+term+@"';searchField.dispatchEvent(new InputEvent('input',{isComposing:true}));
            searchField.dispatchEvent(new CompositionEvent('compositionend',{data:searchField.value}))");
        if(id=="roomQuery")await PressKey("Enter",13);
        await Wait("data.settings.searchHistory."+scope+"?.join(',')==='"+term+"'");
        await Script("searchField.value='';searchField.dispatchEvent(new Event('input'));searchField.blur();searchField.focus()");
        await Wait("document.activeElement===searchField&&$('#recentSearches').hidden&&searchField.getAttribute('aria-expanded')==='false'");
        await PressKey("ArrowDown",40);
        await Wait("!$('#recentSearches').hidden&&$('#recentTerm0')?.getAttribute('aria-selected')==='true'");
        await PressKey("Escape",27);
        await Wait("$('#recentSearches').hidden&&document.activeElement===searchField");
        await Script("searchField.click()");
        await Wait("!$('#recentSearches').hidden&&$('#searchOptions span').textContent==='"+term+"'");
        // Deliver the save response between mouse-down and mouse-up on the delete button.
        await Script(@"window.releaseSearchSave=null;
            window.originalSend=send;
            send=function(op,...args){
                const response=originalSend(op,...args);
                if(op!=='searchHistory')return response;
                send=originalSend;
                return response.then(history=>new Promise(resolve=>{
                    window.releaseSearchSave=()=>resolve(history);
                }));
            }");
        await PressKey("ArrowDown",40);
        await PressKey("Enter",13);
        await Wait("releaseSearchSave&&searchField.value==='"+term+"'&&$('#recentSearches').hidden");
        await Script("searchField.dispatchEvent(new Event('input'));searchField.click()");
        await Wait("!!$('#recentTerm0 .removeTerm')");
        await NavMouse("mousePressed","$('#recentTerm0 .removeTerm')");
        await Script("releaseSearchSave()");
        await NavMouse("mouseReleased","$('#recentTerm0 .removeTerm')");
        await Wait("!data.settings.searchHistory."+scope+"&&!$('#recentSearches').hidden&&!$('#searchEmpty').hidden&&document.activeElement===searchField&&searchField.value==='"+term+"'");
        await Script("searchField.blur();searchField.focus();searchField.click()");
        await Wait("!requests.size&&!$('#searchEmpty').hidden&&!$('#recentTerm0')");
        await Script("searchField.dispatchEvent(new Event('input'))");
        await PressKey("Enter",13);
        await Wait("data.settings.searchHistory."+scope+"?.[0]==='"+term+"'");
        await Script("searchField.click()");
        await PressKey("Escape",27);
        await Wait("$('#recentSearches').hidden&&searchField.value==='"+term+"'");
        await Script("searchField.value='';searchField.dispatchEvent(new Event('input'));searchField.blur()");
    }
    async Task CheckFolderTree() {
        // 用乱序的自定义目录名模拟全部来源，不向测试工作区写额外图片。
        await NavMouse("mouseMoved","$('#folderColumn .imageHead')");
        await Script(@"const labels=data.settings.folderLabels,items=data.items,dirs=data.settings.directories;
            data.settings.directories={...dirs,previewName:'预览留存'};
            data.items=['几何原本','算筹'].map(name=>({series:'格物',project:{path:'work/格物/'+name}}));
            data.settings.folderLabels={old:'已停做',work:'主题工程',sketch:'试作图片',refs:'原稿素材',
                dist:'成品包',摄影:'图片目录'};
            indexFolders(['old/旧作','sketch/初稿','dist/定稿','摄影/风景',
                'work/格物/几何原本/assets/light','work/格物/几何原本/previews','work/格物/算筹/assets',
                'work/格物/算筹/预览留存','work/单款/ASSETS','work/单款/previews',
                ...['Palette/Gruvbox','Palette/Rosé Pine','格物/几何原本','面面/彩窗绘卷',
                    '游戏/鹅执笔','流浪地球/太空电梯','自然/山林'].map(s=>'refs/'+s)]
                .map(s=>({path:s+'/样例.png'})));
            data.settings.folderLabels=labels;data.settings.directories=dirs;data.items=items;
            applyUiTheme('nord');drawFolders()");
        await Wait(@"$$('.srcRow[data-source]').map(r=>r.dataset.source).join(',')==='art,draft,project,package,extra,archive'&&
            new Set($$('[data-source] .srcName').map(el=>getComputedStyle(el).color)).size===6&&
            new Set($$('[data-source] .srcName svg path:last-child').map(el=>el.getAttribute('d'))).size===6");
        await Script(@"imageTree.get('').children=imageTree.get('').children.filter(p=>!['dist','摄影'].includes(p));
            imageTree.get('').count-=2;drawFolders()");
        await CaptureFolders("folders-sources");
        await Script(@"$('[data-source=art] .srcExpand').click();$('[data-color] .srcExpand').click();applyUiTheme('green')");
        // Full-window tests select a variable body weight before opening the album.
        await Wait(@"folderPath===''&&$$('[data-color]').filter(r=>imageTree.get(r.dataset.dir).parent==='refs').length===6&&
            $$('[data-color] .truncate').every(el=>getComputedStyle(el).fontWeight===getComputedStyle(document.body).fontWeight)&&
            new Set($$('[data-color] .srcName svg').map(el=>getComputedStyle(el).color)).size===5");
        await CaptureFolders("folders-expanded");
        await Script(@"expandedDirs=new Set(['work','work/格物','work/格物/几何原本','work/格物/算筹','work/单款']);
            applyUiTheme('nord');drawFolders();
            const badge=dir=>treeBox.querySelector('[data-dir=""work/'+dir+'""] .srcName svg');
            const color=dir=>getComputedStyle(badge(dir)).color;
            if(!['格物/几何原本','格物/算筹'].every(dir=>color(dir)===color('格物')&&badge(dir).outerHTML===badge('格物').outerHTML))
                throw Error('主题文件夹未继承系列图标');
            if($$('[data-folder=assets].srcRow').length!==3||$$('[data-folder=previews].srcRow').length!==3||
                color('格物/几何原本/assets')===color('格物/几何原本/previews')||
                badge('格物/几何原本/assets').outerHTML===badge('格物/几何原本/previews').outerHTML)
                throw Error('素材和预览图目录缺少专属图标')");
        await CaptureFolders("folders-series");
        await Script(@"expandedDirs.clear();indexFolders(overview);applyUiTheme(data.settings.uiTheme);drawFolders()");
    }
    async Task NavMouse(string type, string target, int clicks=1, string button="left",int modifiers=0) {
        string args=await web.CoreWebView2.ExecuteScriptAsync(
            "(()=>{const r=("+target+").getBoundingClientRect();return {type:'"+type+
            "',x:r.left+r.width/2,y:r.top+r.height*.75,button:'"+button+"',buttons:"+
            (type=="mouseReleased"?"0":button=="right"?"2":"1")+",modifiers:"+modifiers+",clickCount:"+clicks+"}})()");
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
    Task CaptureGroupPanel(string name,string selector) {
        return CaptureRegion(name,@"const {x,y,width,height}=$('"+selector+@"').getBoundingClientRect();
            return {x:Math.max(0,x-12),y:Math.max(0,y-12),width:width+24,height:height+24,scale:1/devicePixelRatio}");
    }
    async Task CheckGroupFolders() {
        async Task BeginFolderDrag(string id) {
            // A closed dialog or a replaced sidebar can still have the previous
            // frame's hit targets. Check the actual press before moving the mouse.
            await Script("window.ftPainted=false;requestAnimationFrame(()=>requestAnimationFrame(()=>window.ftPainted=true))");
            var row="groupButton("+id+")";
            await Wait(@"ftPainted&&!modal.open&&!busy&&!navDrag&&((button)=>{
                const r=button.getBoundingClientRect();
                return button.contains(document.elementFromPoint(r.left+r.width/2,r.top+r.height*.75));
            })("+row+")");
            await NavMouse("mousePressed",row);
            await Wait("navDrag?.folder&&navDrag.row==="+row);
        }
        await Script(@"resizeSide(192);
            window.ftMenu=id=>{
                let btn=groupButton(id);btn.scrollIntoView({block:'nearest'});
                const r=btn.getBoundingClientRect();
                btn.querySelector('span').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,clientX:r.right-30,clientY:r.top+10}));
            };
            window.ftAction=key=>groupMenu.querySelector('[data-folder-action='+key+']').click();
            window.ftCreate=name=>{const box=$('#groupDraft input');box.value=name;$('#groupDraft button').click()};
            window.ftKeys=data.items.slice(0,4).map(t=>t.id);
            $('#newGroup').click();ftCreate('日常')");
        await Wait("!busy&&activeGroup()?.name==='日常'");
        await Script("window.ftRoot=activeGroup().id;ftMenu(ftRoot);ftAction('create');ftCreate('夜间')");
        await Wait("!busy&&activeGroup()?.name==='夜间'&&activeGroup().parent===ftRoot");
        await Script("window.ftChild=activeGroup().id;ftMenu(ftChild);ftAction('create');ftCreate('星空')");
        await Wait("!busy&&activeGroup()?.name==='星空'&&activeGroup().ancestors.join()===[ftRoot,ftChild].join()");
        await Script("window.ftLeaf=activeGroup().id;ftMenu(ftLeaf)");
        await Wait("groupMenu.matches(':popover-open')&&$('[data-folder-action=create]').disabled&&groupMenu.getBoundingClientRect().right<=innerWidth");
        await Script("ftAction('rename')");
        await Wait("$('#groupDraft input').value==='星空'&&document.activeElement===$('#groupDraft input')");
        await Script("ftCreate('星夜')");
        await Wait("!busy&&activeGroup().name==='星夜'");
        await PressKey("F2",113);
        await Wait("$('#groupDraft input').value==='星夜'");
        await PressKey("Escape",27);
        await Wait("!$('#groupDraft')");
        await Script("ftMenu(ftRoot);ftAction('icon');$('.folderPalette [value=breeze]').click();$('#applyChildren').click()");
        await Wait("modal.open&&$$('.folderPalette label').length===18&&$('#applyChildren').checked");
        await CaptureGroupPanel("group-icons","#modal");
        await Script("$('#save').click()");
        await Wait("!busy&&!modal.open&&groupBranch(groupById(ftRoot)).every(g=>g.icon==='breeze')&&activeGroup().id===ftLeaf");
        await Script("ftMenu(ftChild);ftAction('icon');$('.folderPalette [value=moon]').click();$('#save').click()");
        await Wait("!busy&&groupById(ftChild).icon==='moon'&&groupById(ftLeaf).icon==='breeze'");
        await Script(@"run(async()=>{
            let state;
            for(const [gid,keys] of [[ftChild,[ftKeys[0],ftKeys[1]]],[ftLeaf,[ftKeys[1],ftKeys[2]]]])
                state=(await send('addMembers',{gid,keys})).state;
            state=await send('create',{name:'工作',key:ftKeys[3]});
            setState(state);window.ftOther=data.groups.find(g=>g.name==='工作').id;
            choose('g:'+ftRoot);
        })");
        await Wait("!busy&&activeGroup().id===ftRoot&&matching().length===0&&!$('#phrase').disabled&&$('.childLinks button')");
        await Script("groupButton(ftChild).scrollIntoView({block:'center'})");
        await BeginFolderDrag("ftRoot");
        await NavMouse("mouseMoved","groupButton(ftOther)");
        await Wait("groupButton(ftOther).parentElement.classList.contains('dropBelow')");
        await CaptureGroupPanel("group-drag","aside");
        await NavMouse("mouseReleased","groupButton(ftOther)");
        await Wait("!busy&&data.groups.map(g=>g.id).join()===[ftOther,ftRoot,ftChild,ftLeaf].join()&&activeGroup().id===ftRoot");
        await Script(@"window.ftTop=id=>({getBoundingClientRect:()=>{const r=groupButton(id).getBoundingClientRect();return {left:r.left,width:r.width,top:r.top,height:r.height/4}}})");
        await BeginFolderDrag("ftRoot");
        await NavMouse("mouseMoved","ftTop(ftOther)");
        await Wait("groupButton(ftOther).parentElement.classList.contains('dropAbove')");
        await NavMouse("mouseReleased","ftTop(ftOther)");
        await Wait("!busy&&data.groups[0].id===ftRoot&&activeGroup().id===ftRoot&&!$('.dropAbove')");
        await Script("$('#phrase').click()");
        await Wait("$('#phNested').checked&&!$('#phAccept').disabled&&$('#phList').children.length===3&&$('#phNote').innerText.includes('重复')");
        await Script("$('#phOwn').click()");
        await Wait("$('#phAccept').disabled&&!$('#phText').value&&!$('#phList').children.length");
        await Script("$('#phCancel').click();choose('g:'+ftChild);$('#phrase').click()");
        await Wait("$('#phOwn').checked&&$('#phList').children.length===2&&!$('#phAccept').disabled");
        await Script("$('#phNested').click();$('#phSort').value='custom';$('#phSort').oninput()");
        await Wait("!$('#phAccept').disabled&&$('#phList').children.length===3&&$('#phText').value.includes('|'+ftKeys.slice(0,3).join('|')+'|')");
        await Wait("!modal.open&&!pane.hidden&&!$('#groupPhrasePane').hidden&&!$('#paneBody').offsetWidth&&gallery.offsetWidth>0");
        await CaptureUI("group-phrase");
#if NATIVE_PHRASES
        await Script("$('#phRandom').click()");
        await Wait("!$('#phAccept').disabled&&$('#phSort').parentElement.hidden&&$('#phText').value.includes('uuid()')&&$('#phName').value.endsWith('·随机')");
        await CaptureRegion("group-random","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Wait("$('.phChoice').textContent.includes('固定名单')&&$('#phStatus').textContent.includes(phraseSize($('#phText').value))");
        await Script("window.beforeGroupPlans=$('#themePlans small').textContent;window.beforeGroupPhrases=$('#themePhrases small').textContent;$('#phDynamic').click()");
        await Wait("!busy&&$('#planScope').value==='group'&&+$('#planValue').value===ftChild&&$('#planChildren').checked&&$('#planMode').value==='random'&&!$('#planSave').disabled&&$('#planKeys').children.length===3");
        await Wait("$('#themePlans small').textContent===beforeGroupPlans&&$('#themePhrases small').textContent===beforeGroupPhrases&&$('#planRun').hidden&&$('#planCancel').offsetWidth>0");
        await CaptureRegion("group-dynamic","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("groupButton(ftChild).click()");
        await Wait("$('#pmGuard')&&!$('#pmSaveDraft').disabled");
        await Script("$('#pmDiscard').click();$('#phrase').click()");
        await Wait("$('#phOwn').checked&&!$('#phAccept').disabled");
        await Script("$('#phNested').click();$('#phRandom').click()");
        await Wait("!$('#phAccept').disabled&&$('#phList').children.length===3&&$('#phText').value.includes('uuid()')");
        await Script("$('.phraseDetails summary').click()");
        await Wait("data.settings.phraseExpanded&&!$('.phExplain').hidden&&$('.phPretty').textContent===$('#phText').value");
        await Script("$('#phName').value='自选·随机';$('#phName').dispatchEvent(new Event('input'));$('#phCycle').click();$('#phRandom').click()");
        await Wait("!$('#phAccept').disabled&&$('#phName').value==='自选·随机'&&$('#phText').value.startsWith('$CC(\"自选·随机\",')");
        await Script("$('#phAccept').click()");
        await Wait("!modal.open&&!busy&&$('#groupPhrasePane').hidden&&$('#themePhrases small').textContent==='5'");
        await Script("$('#themePhrases').click()");
        await Wait("$$('.pmRow').length===5&&$('#themePhrases small').textContent==='5'&&$('#pmRows').innerText.includes('·随机')");
        await Wait("$('.phraseDetails').open");
        await Script("$('#pmNew').click();$('#pmSource').value=String(ftRoot);$('#pmSource').dispatchEvent(new Event('change'));if(!$('#pmSub').checked)$('#pmSub').click();$('#pmAll').click();$('#pmAll').click()");
        await Wait("$('#pmKeys').children.length===3&&$('#phName').value===groupById(ftRoot).name&&!$('#pmConfirm').disabled");
        await CaptureRegion("group-add","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Wait("$$('.pmTools button').length===2&&$('#pmRefresh')&&$('#pmNew')&&$('#pmLaunch')");
        await Script("window.dispatchEvent(new MouseEvent('mouseup',{button:3}))");
        await Wait("$('#pmGuard')&&$('#pmKeys').children.length===3");
        await Script("$('#pmDiscard').click()");
        await Wait("$('#phrasePage').hidden&&!$('main').hidden");
        await Script("groupButton(ftRoot).scrollIntoView({block:'nearest'})");
#else
        await Script("$('#phCancel').click();groupButton(ftRoot).scrollIntoView({block:'nearest'})");
#endif
        await NavMouse("mousePressed","groupButton(ftRoot).querySelector('span')",1,"right");
        await NavMouse("mouseReleased","groupButton(ftRoot).querySelector('span')",1,"right");
        await Wait("groupMenu.matches(':popover-open')&&$('[data-folder-action=rename] small').textContent==='F2'");
        await Script(@"const move=$('[data-folder-action=move]'),backup=$('[data-batch=backup]');
            if(move.textContent.trim()!=='移动到……'||backup.textContent.trim()!=='备份到……'||move.scrollWidth>move.clientWidth)
                throw Error('中文省略号或菜单宽度异常')");
        await CaptureRegion("group-menu",@"const r=groupMenu.getBoundingClientRect();
            return {x:0,y:Math.max(0,r.top-80),width:r.right+30,height:r.height+140,scale:1/devicePixelRatio}");
        await Wait("$('[data-folder-action=move]').disabled");
        await Script("closeGroupMenu();ftMenu(ftLeaf);ftAction('move')");
        await Wait("$('#destination')&&!Array.from($('#destination').options).some(o=>+o.value===ftLeaf)");
        await Script("$('#destination').value=ftOther;$('#destination').onchange();$('#save').click()");
        await Wait("!busy&&groupById(ftLeaf).parent===ftOther&&groupById(ftLeaf).members.length===2");
        await Script("ftMenu(ftLeaf);ftAction('move');$('#destination').value=ftChild;$('#destination').onchange();$('#save').click()");
        await Wait("!busy&&groupById(ftLeaf).parent===ftChild");
        await Script("nav.querySelector('[data-branch]').click()");
        await Wait("!groupButton(ftChild)&&!groupButton(ftLeaf)&&groupButton(ftOther)");
        await BeginFolderDrag("ftOther");
        await NavMouse("mouseMoved","ftTop(ftRoot)");
        await Wait("!!$('.dropAbove')");
        await PressKey("Escape",27);
        await NavMouse("mouseReleased","ftTop(ftRoot)");
        await Wait("!navDrag&&!$('.dropAbove')&&data.groups[0].id===ftRoot&&!groupButton(ftChild)");
        await BeginFolderDrag("ftOther");
        await NavMouse("mouseMoved","ftTop(ftRoot)");
        await NavMouse("mouseReleased","ftTop(ftRoot)");
        await Wait("!busy&&data.groups[0].id===ftOther&&!groupButton(ftChild)&&!groupButton(ftLeaf)");
        await Script("nav.querySelector('[data-branch]').click();choose('g:'+ftLeaf);groupButton(ftLeaf).scrollIntoView({block:'center'})");
        await Wait("groupButton(ftLeaf)?.classList.contains('selected')");
        await CaptureGroupPanel("group-tree","aside");
        await Script(@"applyUiTheme('green');
            window.ftOriginal=data.groups;
            const ids=[ftRoot,ftChild,ftLeaf];
            data.groups=data.groups.map(g=>{
              const i=ids.indexOf(g.id);
              return i<0?g:{...g,icon:'hills',name:['浅色常用','浅色更常用','浅色更更常用'][i],members:i?[]:ftKeys.slice(0,3)};
            });
            renderNav();
            window.ftRows=ids.map(groupButton);
            window.ftMeasure=()=>ftRows.map(row=>{
              const text=row.querySelector('span'),s=getComputedStyle(text);
              return [parseFloat(s.fontSize),text.clientWidth,Math.round(text.offsetHeight/parseFloat(s.lineHeight))];
            });
            for(let width=minSide;width<=Math.min(220,sideLimit());width++){
              resizeSide(width);
              const sizes=ftMeasure(), counts=ftRows.map(r=>r.querySelector('small').getBoundingClientRect().right);
              if(sizes.some(([size,w,lines],i)=>size<9||lines!==1||i&&size>=sizes[i-1][0])||
                 Math.max(...counts)-Math.min(...counts)>1||nav.scrollWidth>nav.clientWidth)
                throw Error(width+'px '+JSON.stringify({sizes,counts}));
            }");
        foreach(int width in new[]{192,154,128,110,96,88}){
            await Script("resizeSide("+width+");groupButton(ftChild).scrollIntoView({block:'center'})");
            await CaptureRegion("folder-fit-"+width,@"const r=ftRows[0].getBoundingClientRect();
                return {x:0,y:r.top-4,width:aside.offsetWidth,height:ftRows[2].getBoundingClientRect().bottom-r.top+8,scale:1}");
            File.AppendAllText(Path.Combine(output,"folder-widths.txt"),width+" "+await web.CoreWebView2.ExecuteScriptAsync("ftMeasure()")+Environment.NewLine);
        }
        await Script(@"const leaf=ftRows[2], text=leaf.querySelector('span'),count=leaf.querySelector('small');
            text.textContent='清晨和傍晚的浅色常用主题';count.textContent='120';
            if(ftMeasure()[2][2]<2||leaf.scrollWidth>leaf.clientWidth||text.getBoundingClientRect().right>count.getBoundingClientRect().left)
              throw Error('长分组名称或多位数量溢出');
            data.groups=ftOriginal;applyUiTheme('nord');renderNav()");
        await Wait(@"aside.offsetWidth===88&&nav.scrollWidth<=nav.clientWidth&&$$('.groupNode .navItem').every(row=>
            row.scrollWidth<=row.clientWidth+1&&row.querySelector('span').clientWidth>=11&&row.querySelector('small').clientWidth)");
        await CaptureGroupPanel("group-narrow","aside");
        await Script("$('#collapseNav').click()");
        await Wait("aside.offsetWidth===60&&nav.scrollWidth<=nav.clientWidth&&groupButton(ftLeaf).querySelector('svg').clientWidth>0");
        await CaptureGroupPanel("group-rail","aside");
        await Script(@"$('#collapseNav').click();resizeSide(156);applyUiTheme('green');document.documentElement.style.fontSize='20px';
            ftMenu(ftChild);ftAction('icon');$('.folderPalette [value=palette]').click()");
        await Wait(@"modal.open&&$('.folderPalette').scrollWidth<=$('.folderPalette').clientWidth&&$('#modal').scrollWidth<=$('#modal').clientWidth");
        await CaptureGroupPanel("group-green-icons","#modal");
        await Script("$('#cancel').click();applyUiTheme('nord');styleText(document.documentElement,data.settings.font);resizeSide(192);groups(byId.get(ftKeys[0]));$('#addGroup').click()");
        await Wait("$('#pickerParent')&&!Array.from($('#pickerParent').options).some(o=>+o.value===ftLeaf)");
        await Script("$('#pickerParent').value=ftRoot;$('#pickerDraft input').value='轻盈';$('#pickerDraft button').click()");
        await Wait("!busy&&data.groups.some(g=>g.parent===ftRoot&&g.name==='轻盈'&&g.members.includes(ftKeys[0]))");
        await Script("$('#done').click();choose('g:'+ftRoot);window.ftSibling=data.groups.find(g=>g.name==='轻盈').id;groupButton(ftChild).scrollIntoView({block:'center'})");
        await Wait("!modal.open&&!busy&&!rendering&&activeGroup()?.id===ftRoot&&groupButton(ftSibling)?.offsetWidth&&$('.childLinks button')");
        await BeginFolderDrag("ftChild");
        await NavMouse("mouseMoved","groupButton(ftSibling)");
        await Wait("groupButton(ftSibling).parentElement.classList.contains('dropBelow')");
        await NavMouse("mouseReleased","groupButton(ftSibling)");
        await Wait("!busy&&activeGroup().id===ftRoot&&+$('.childLinks button').dataset.child===ftSibling&&groupById(ftLeaf).parent===ftChild");
        await Script("choose('all');changeView('names');$('.nameRow input').click();$('#batchGroup').click()");
        await Wait("$('#batchTarget').textContent.includes('日常 / 夜间 / 星夜')");
        await Script("$('#batchTarget').value='new';$('#batchTarget').onchange();$('#batchParent').value=ftChild;$('#batchName').value='霓虹';$('#batchName').oninput();$('#joinGroup').click()");
        await Wait("!busy&&data.groups.some(g=>g.name==='霓虹'&&g.parent===ftChild&&g.members.length===1)");
        await Script("window.ftNew=data.groups.find(g=>g.name==='霓虹').id;groupButton(ftLeaf).scrollIntoView({block:'center'})");
        await BeginFolderDrag("ftLeaf");
        await NavMouse("mouseMoved","groupButton(ftNew)");
        await NavMouse("mouseReleased","groupButton(ftNew)");
        await Wait("!busy&&data.groups.filter(g=>g.parent===ftChild).map(g=>g.id).join()===[ftNew,ftLeaf].join()&&scope==='all'");
        await Script(@"(async()=>{
            const main=await send('savePlan',{name:'夜间轮换',mode:'cycle',scope:'group',value:String(ftChild)});
            await send('savePlan',{name:'工作时间',mode:'conditional',rules:[{allDay:true,target:main.id}]});
            ftMenu(ftChild);ftAction('delete');
        })()");
        await Wait("$('#groupRemoval')?.innerText.includes('上移一级')&&$('#groupRemoval').innerText.includes('工作时间')&&!modal.open");
        await Script("$('#keepGroup').click()");
        await Wait("!$('#groupRemoval')&&groupById(ftChild)");
        await Script("ftMenu(ftChild);ftAction('delete')");
        await Wait("$('#confirmGroup')&&!$('#confirmGroup').disabled&&$('.groupImpact').innerText.includes('经「夜间轮换」')");
        await Script("$('#confirmGroup').click()");
        await Wait("!busy&&!groupById(ftChild)&&groupById(ftLeaf).parent===ftRoot&&groupById(ftLeaf).members.length===2");
    }

#if UITEST && NATIVE_PHRASES
    async Task CheckCaptionSettings() {
        using(var signal=new System.Threading.AutoResetEvent(false)){
            int activations=0;
            var listener=Program.WatchActivation(signal,this,()=>{if(!InvokeRequired)activations++;});
            try{
                for(int i=1;i<=2;i++){
                    signal.Set();
                    for(int n=0;n<100&&activations<i;n++)await Task.Delay(20);
                    if(activations!=i)throw new Exception("Window activation was missed or repeated");
                }
            }finally{listener.Unregister(null);}
        }
        const string fits=@"$('.connection').scrollWidth<=$('.connection').clientWidth&&
            $('.connection').offsetHeight<=39&&$('.connection i').offsetWidth&&$('#collapseNav').offsetWidth>=26&&
            !$('.connection #settings')&&$('#settings').hidden&&$('.connection').title==='清风已连接'&&$('.connection').getAttribute('aria-label')==='清风已连接'";
        if(!_settingsButton.Visible||!_settingsButton.Enabled||!_settingsTip.GetToolTip(_settingsButton).Contains("Ctrl+,"))
            throw new Exception("Missing title settings shortcut");
        await Script("applyUiTheme('green');styleText(document.documentElement,{ui:'',size:18,axes:{}})");
        foreach(var width in new[]{88,89,92,94,100,105,113,114,128,149,150,192,320}){
            await Script("resizeSide("+width+")");
            await Wait(fits+"&&$('#status').offsetWidth&&$('#status').innerText==='清风已连接'&&$('#status').scrollWidth<=$('#status').clientWidth");
            if(width==88||width==94||width==105||width==128||width==192)await CaptureRegion("footer-"+width,"return {x:0,y:innerHeight-48,width:aside.offsetWidth,height:48,scale:1}");
        }
        await Script("$('#collapseNav').click()");
        await Wait(fits+"&&aside.offsetWidth===60&&!$('#status').offsetWidth&&!requests.size");
        await CaptureRegion("footer-rail","return {x:0,y:innerHeight-48,width:aside.offsetWidth,height:48,scale:1}");
        // 屏外窗口先取得模拟焦点，等自动刷新结束后再验证焦点还原。
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
        await Wait("document.hasFocus()&&!refreshing&&!busy&&!$('#refresh').disabled");
        await Script("$('#refresh').focus()");
        await Wait("document.activeElement===$('#refresh')");
        _settingsButton.PerformClick();
        await Wait("!settingsPane.hidden&&$('#settings').hidden&&$('#generalTab')");
        await PressKey(",",188,2);
        await Wait("settingsPane.hidden&&document.activeElement===$('#refresh')");
        await Script("$('#collapseNav').click();$('#themePlans').click()");
        await Wait("!busy&&$('#planName')");
        await Script("$('#planName').value='保留草稿';$('#planName').dispatchEvent(new Event('input'))");
        await PressKey(",",188,2);
        await Wait("settingsPane.hidden&&$('#pmGuard')&&$('#planName').value==='保留草稿'");
        await Script("$('#pmContinue').click()");
        _settingsButton.PerformClick();
        await Wait("settingsPane.hidden&&$('#pmGuard')&&$('#planName').value==='保留草稿'");
        await Script("$('#pmDiscard').click()");
        await Wait("!settingsPane.hidden&&$('#phrasePage').hidden");
        await Script("$('#exitSettings').click();modal.showModal()");
        await Wait("settingsPane.hidden&&$('#settings').disabled");
        await Script("modal.close()");
        await Wait("!$('#settings').disabled");
    }
    async Task CheckBrand(double scale) {
        const string strip="return {x:0,y:0,width:Math.min(innerWidth,750),height:205,scale:1/devicePixelRatio}";
        const string fits=@"!busy&&$('.brand').scrollWidth<=$('.brand').clientWidth+1&&
            $('#brandMode').scrollWidth<=$('#brandMode').clientWidth&&
            $('#brandMode').scrollHeight<=$('#brandMode').clientHeight&&
            $('.brand .workspaceMark').getBoundingClientRect().width>=23&&
            Math.abs($('.brand').offsetHeight-$('header').offsetHeight)<2&&
            !/浏览模式|制作模式/.test($('.brand').innerText)&&
            $('.brand').dataset.studio===String(creator)&&
            $('.brand').getAttribute('aria-label').includes('工作台')===creator";
        foreach(var studio in new[]{false,true}){
            var name=studio?"studio":"gallery";
            await Script("applyUiTheme('"+(studio?"green":"nord")+"');window.brandBefore=$('.brand svg').innerHTML");
            foreach(var width in new[]{88,106,144,162,176,177,178,192,246,280,300,301,320,360}){
                await Script("resizeSide("+width+")");
                await Wait(fits+"&&$('#brandMode').offsetWidth&&!!$('.studioName').offsetWidth===creator");
                if(width==88||width==192||width==246||width==320)await CaptureRegion("identity-"+name+"-"+width,strip);
            }
            await Script("styleText(document.documentElement,{ui:'',size:18,axes:{}});resizeSide(320)");
            await Wait(fits+"&&aside.offsetWidth===320&&$('.brand small').offsetWidth");
            await Script("styleText(document.documentElement,data.settings.font,data.settings.uiAxes,data.settings.uiRenderName);document.activeElement.blur();applyUiTheme('green');resizeSide(320)");
            await CaptureRegion("identity-"+name+"-wide","return {x:0,y:0,width:320,height:108,scale:1}");
            await Script("resizeSide(88)");
            await CaptureRegion("identity-"+name+"-green","return {x:0,y:0,width:322,height:107,scale:1}");
            await Script("$('#collapseNav').click()");
            await Wait(fits+"&&aside.offsetWidth===60&&!$('#brandMode').offsetWidth");
            await CaptureRegion("identity-"+name+"-rail",strip);
            await Script("$('#collapseNav').click();resizeSide(192);$('#settings').click();$('#aboutTab').click()");
            await Wait("$('.wtmTitle img')?.naturalWidth>0&&$('.wtmTitle img').src.startsWith('data:image/png')");
            await Script("$('#generalTab').click();$('"+(studio?"#reader":"#creator")+"').click()");
            await Wait("$$('.modeChoice svg').length===2&&$('.brand svg').innerHTML===brandBefore");
            await Script("$('#discard').click()");
            await Wait(fits+"&&$('.brand svg').innerHTML===brandBefore");
            if(!studio){
                await Script("$('#settings').click();$('#creator').click();$('#saveOptions').click()");
                await Wait("!busy&&creator&&!rendering&&$('#allPhotos')&&$('.brand svg').innerHTML!==brandBefore&&$('#toast').hidden");
            }
        }
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Script("styleText(document.documentElement,{ui:'',size:18,axes:{}});resizeSide(88)");
        await Wait(fits+"&&innerWidth<900");
        foreach(var width in new[]{176,178,192,240}){
            await Script("resizeSide("+width+")");
            await Wait(fits);
        }
        await Script("resizeSide(180);$('#settings').click()");
        await Wait("$('#pickApp').getBoundingClientRect().bottom<=$('#prefScroll').getBoundingClientRect().bottom&&$$('.modeChoice button').every(b=>b.scrollWidth<=b.clientWidth+1)");
        await CaptureSettings("identity");
        await Script("$('#reader').click();$('#saveOptions').click()");
        await Wait("!busy&&!creator&&!$('#allPhotos')&&$('.brand svg').innerHTML!==brandBefore&&"+fits);
    }
    async Task CheckLaunch(double scale) {
        const string whole="return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}";
        const string ready="!busy&&!settingsPane.hidden&&!$('#generalPrefs').hidden&&$('#launchForm').offsetWidth&&!$('#launchRefresh').disabled&&!modal.open";
        const string fits="['#prefScroll','#launchSetting','#launchEditor','#launchForm','.launchLine'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)";
        var wind=(ReadOnlyWind)_manager!.Wind;
        var rows=wind.TestPhrases.Rows;
        var before=serializer.Serialize(rows);
        await Script("resizeSide(192);$('#settings').click()");
        await Wait("$('#launchHint').textContent.includes('wtm')&&$('#launchEditor').hidden&&!settingsPane.hasDraft()&&"+fits);
        await CaptureRegion("launch-general",whole);
        await Script("$('#launchToggle').click()");
        await Wait(ready+"&&"+fits+"&&$('#launchCode').value==='wtm'&&document.activeElement===$('#launchCode')");
        await CaptureRegion("launch-add",whole);
        await Script("window.codeInput=v=>{const field=$('#launchCode');field.value=v;field.dispatchEvent(new Event('input'))};codeInput('abc!')");
        await Wait("$('#launchApply').disabled&&$('#launchStatus').textContent.includes('英文字母')&&settingsPane.hasDraft()");
        await Script("$('#launchToggle').click();$('#aboutTab').click();$('#saveOptions').click()");
        await Wait("!busy&&$('#launchCode').offsetHeight&&$('#launchCode').value==='abc!'&&$('#launchStatus').textContent.includes('尚未写入')");
        await Script("$('#launchUndo').click();$('#discard').click();$('#themePhrases').click()");
        await Wait("!phrasePage.hidden&&$$('.pmRow').length===4&&$('#pmLaunch')&&$('#phName')");
        if(serializer.Serialize(rows)!=before)throw new Exception("Changed phrases before confirmation");
        await CheckPhraseHeading();
        await CaptureRegion("launch-link",whole);
        await Script("$('#pmSearch').value='深色';$('#pmSearch').dispatchEvent(new Event('input'))");
        await Wait("$$('.pmRow').length===1&&$('#phName').value==='深色随机'");
        await Script("$('#phName').value='草稿';$('#phName').dispatchEvent(new Event('input'));$('#pmLaunch').click()");
        await Wait("$('#pmGuard')&&settingsPane.hidden");
        await Script("$('#pmContinue').click();$('#pmLaunch').click();$('#pmDiscard').click()");
        await Wait(ready+"&&$('#launchCode').value==='wtm'&&phrasePage.hidden&&$('#exitSettings').title.includes('主题短语')");
        await Script("$('#launchApply').click()");
        await Wait(ready+"&&themeCounts.launch?.enabled&&$('#launchApply').disabled&&$('#launchStatus').textContent.includes('已写入')");
        if(rows.Count!=5||!Equals(rows.Last()["code"],"wtm")||
            !Equals(rows.Last()["text"],"$CC(\"打开 WTM\", proc.run("+Wtm.Core.GroupPhrase.Quote(Application.ExecutablePath)+", \"--open-wtm\"))"))
            throw new Exception("Unexpected shortcut");
        await Script("$('#exitSettings').click()");
        await Wait("!phrasePage.hidden&&$('#pmSearch').value==='深色'&&$('#phName').value==='深色随机'&&$('#themePhrases small').textContent==='4'");
        await Script("$('#pmLaunch').click()");
        await Wait(ready+"&&$('#launchApply').disabled");
        await Script("codeInput('qfwtm');$('#themeTab').click();$('#generalTab').click();$('#launchCode').focus()");
        await Wait("$('#launchCode').value==='qfwtm'&&!$('#launchApply').disabled&&settingsPane.hasDraft()");
        await PressKey("Enter",13);
        await Wait(ready+"&&themeCounts.launch?.code==='qfwtm'&&!settingsPane.hasDraft()&&$('#launchHint b').textContent==='qfwtm'");
        if(rows.Count!=5||!Equals(rows.Last()["code"],"qfwtm"))throw new Exception("Duplicate after move");
        await Script("applyUiTheme('green');$('#launchRemove').click()");
        await Wait("!$('#launchConfirm').hidden&&!modal.open");
        await PressKey("Escape",27);
        await Wait(ready+"&&$('#launchConfirm').hidden");
        await CaptureRegion("launch-edit",whole);
        rows.Last()["enabled"]=false;
        await Script("codeInput('external');$('#launchApply').click()");
        await Wait("!busy&&$('#launchStatus').textContent.includes('已变化')&&$('#launchCode').value==='external'");
        await Script("$('#launchUndo').click();$('#launchRefresh').click()");
        await Wait(ready+"&&$('#launchApply').textContent==='启用短语'");
        await Script("$('#launchApply').click()");
        await Wait(ready+"&&themeCounts.launch?.enabled&&$('#launchApply').disabled");
        var current=Wtm.Core.GroupPhrase.Quote(Application.ExecutablePath);
        var old=Wtm.Core.GroupPhrase.Quote(@"D:\原来的位置\主题管理器\清风输入法主题管理器 Preview.exe");
        rows.Last()["text"]=((string)rows.Last()["text"]!).Replace(current,old);
        ClientSize=new Size((int)(890*scale),(int)(640*scale)+Padding.Top);
        await Script("styleText(document.documentElement,{ui:'',size:18,axes:{}});$('#launchRefresh').click()");
        await Wait(ready+"&&"+fits+"&&!$('#launchOld').hidden&&$('#launchTarget').options.length===2&&$('#launchApply').textContent.includes('改用')");
        await Script("$('#launchSetting').scrollIntoView({block:'center'})");
        await CaptureRegion("launch-move",whole);
        await Script("$('#launchApply').click()");
        await Wait(ready+"&&$('#launchOld').hidden&&themeCounts.launch?.current&&$('#launchTarget').hidden");
        await Script("$('#launchRemove').click();$('#launchDelete').click()");
        await Wait(ready+"&&$('#launchStatus').textContent.includes('已从清风移除')&&$('#launchCode').value==='wtm'");
        if(serializer.Serialize(rows)!=before)throw new Exception("Changed unrelated phrases");
        wind.PhraseOffline=true;
        await Script("$('#launchRefresh').click()");
        await Wait("!$('#launchRefresh').disabled&&$('#launchForm').hidden&&$('#launchStatus').textContent.includes('未能读取')&&!modal.open");
        wind.PhraseOffline=false;
        await Script("$('#launchRefresh').click()");
        await Wait(ready+"&&"+fits+"&&$('#launchCode').value==='wtm'");
        await Script("$('#saveOptions').click()");
        await Wait("settingsPane.hidden&&!busy&&!phrasePage.hidden&&$('#pmSearch').value==='深色'&&$('#phName').value==='深色随机'");
        if(serializer.Serialize(rows)!=before)throw new Exception("Saved a launcher with general settings");
    }
    async Task CheckGalleryRequests() {
        await Wait("!rendering&&!busy&&byId.has('示例·春山')");
        await Script("""
            window.galleryProbe='';
            (async()=>{
              const t=byId.get('示例·春山'),key=imageKey(t,'horizontal','light');
              const get=()=>send('preview',{key:t.id,layout:'horizontal',style:'light'});
              const first=await get();
              if(!first.startsWith('wtm-local://app/previews/'))throw Error('expected binary URL');
              cacheThumbnail(key,first);
              for(let i=0;i<130;i++)await get();
              if(images.has(key))throw Error('expired image still cached');
              const stale=new Image();
              stale.src=first;
              if(await stale.decode().then(()=>true,()=>false))throw Error('expired URL still usable');
              const img=new Image();
              img.src=await imageFor(t,'horizontal','light');
              await img.decode();
              if(!img.naturalWidth||img.src===first)throw Error('missing replacement image');
              window.galleryProbe='ok';
            })().catch(e=>window.galleryProbe=e.message);
            """);
        await Wait("window.galleryProbe");
        await Script("if(galleryProbe!=='ok')throw Error(galleryProbe)");
        if(_thumbnails.Count!=128 || _thumbnailBytes>24*Wtm.Core.PreviewCache.MB)throw new Exception("Unbounded gallery images");
        await Script("""
            window.responseOrder='';
            (async()=>{
              const original=send,saved=data.settings.searchHistory,groupsBefore=data.groups;
              const history=[];
              let memberWrites=0,failMember;
              try{
                send=(op,...args)=>{
                  if(op==='searchHistory')return new Promise(resolve=>history.push(resolve));
                  if(op==='member'){
                    memberWrites++;
                    return new Promise((_,reject)=>failMember=()=>reject(Error('测试写入失败')));
                  }
                  return original(op,...args);
                };
                for(const word of ['春','春山']){
                  q.value=word;
                  q.dispatchEvent(new Event('input',{bubbles:true}));
                  q.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}));
                }
                if(history.length!==2)throw Error('search submissions');
                history[1]({themes:['春山']});await Promise.resolve();
                history[0]({themes:['春']});await Promise.resolve();
                if(data.settings.searchHistory.themes[0]!=='春山')throw Error('stale history');
                q.value='';q.dispatchEvent(new Event('input',{bubbles:true}));
                data.groups=[1,2].map(id=>({id,name:'分组'+id,icon:'default',ancestors:[],members:[]}));
                groups(byId.get('示例·春山'));
                const [one,two]=$$('.groupRow input');
                one.click();two.click();
                if(!busy||!one.disabled||!two.disabled||!$('#addGroup').disabled||memberWrites!==1)
                    throw Error('concurrent group edits');
                failMember();
                await new Promise(resolve=>setTimeout(resolve,0));
                if(busy||one.checked||two.checked||one.disabled||two.disabled||$('#addGroup').disabled)
                    throw Error('group write rollback');
                window.responseOrder='ok';
              }finally{
                send=original;data.groups=groupsBefore;data.settings.searchHistory=saved;
                if(modal.open)modal.close();
                $('#toast').hidden=true;
              }
            })().catch(e=>window.responseOrder=e.message);
            """);
        await Wait("window.responseOrder");
        await Script("if(responseOrder!=='ok')throw Error(responseOrder)");
    }
    async Task CheckConfigEditor(double scale) {
        const string bounds="const {x,y,width,height}=pane.getBoundingClientRect();return {x,y,width,height,scale:1/devicePixelRatio}";
        const string ready="reading.active&&!$('#configPane').hidden&&$('#readingPane').getAttribute('aria-busy')==='false'&&$('#cfgInput').value";
        const string fits="$$('#configPane,.cfgBar,.cfgFind,#cfgForm,#cfgFooter,.cfgRole,.cfgCommon').every(x=>x.scrollWidth<=x.clientWidth+1)";
        var project=Path.Combine(_testTempDir,"themes","sample","theme.toml");
        var installed=Path.Combine(_testTempDir,"installed","示例·春山","theme.toml");
        var initial=File.ReadAllBytes(project);
        var active=File.ReadAllBytes(installed);
        await Script("""
            window.enterConfig=(el,value)=>{el.value=value;el.dispatchEvent(new Event('input',{bubbles:true}));};
            window.cfgKey=(el,key,ctrlKey=false,shiftKey=false)=>el.dispatchEvent(new KeyboardEvent('keydown',{key,ctrlKey,shiftKey,bubbles:true,cancelable:true}));
            window.switchConfig=tab=>document.querySelector('[data-cfg-tab='+tab+']').click();
            details(byId.get('示例·春山'));$('#openConfig').click()
            """);
        await Wait(ready+"&&$('#cfgInput').readOnly&&$('#cfgSave').hidden&&$('#cfgInput').value.includes('1.9')");
        await Script("$('#readBack').click();$('#settings').click();$('#generalTab').click();$('#creator').click();$('#saveOptions').click()");
        await Wait("creator&&settingsPane.hidden&&!busy&&byId.get('示例·春山')?.project?.editable");
        await Script("resizePane(402);enterConfig(q,'春山');details(byId.get('示例·春山'));$('#factsBox').open=true");
        await Wait("$('#facts').textContent.includes('2026-12-01')&&$('#facts').textContent.includes('TOML 创建时间')&&!$('#toast').offsetHeight");
        await CaptureRegion("config-entry",bounds);
        await Script("$('#openConfig').click()");
        await Wait(ready+"&&!$('#cfgInput').readOnly&&$('#cfgInput').value.includes('2.0.0')&&$$('.cfgSwatch').length===3&&$$('#cfgOutline button.cfgArray').length===2");
        await Script("""
            if(window.badConfig||$('#cfgMirror img')||!$('#cfgMirror .tok-comment')||!$('#cfgMirror .cfgRef'))throw Error('invalid tokens');
            const code=$('#cfgInput'),mirror=$('#cfgMirror');
            if(Math.abs(code.scrollHeight-mirror.scrollHeight)>3)throw Error('unaligned '+code.scrollHeight+'/'+mirror.scrollHeight);
            window.firstConfigLine=mirror.firstElementChild;
            code.focus()
            """);
        await PressKey("f",70,2);
        await Wait("document.activeElement===$('#cfgQuery')&&"+fits);
        await Script("enterConfig($('#cfgQuery'),'FONT_FAMILY');cfgKey($('#cfgQuery'),'Enter')");
        await Wait("$('#cfgHits').textContent==='2/3'&&!!$('#cfgMirror .cfgHit.active')&&q.value==='春山'");
        await CaptureRegion("config-search",bounds);
        await Script("""
            $('#cfgCase').click();if($('#cfgHits').textContent!=='0/0')throw Error('wrong case');
            $('#cfgCase').click();enterConfig($('#cfgQuery'),'font_size = -5');
            if($('#cfgHits').textContent!=='1/1'||$$('.cfgHit.active').length<2)throw Error('cross-token find');
            """);
        await PressKey("Escape",27);
        await Wait("document.activeElement===$('#cfgInput')&&$('#cfgInput').value.slice($('#cfgInput').selectionStart,$('#cfgInput').selectionEnd)==='font_size = -5'");
        await PressKey("f",70,2);
        await Wait("document.activeElement===$('#cfgQuery')&&$('#cfgQuery').value==='font_size = -5'");
        await PressKey("Escape",27);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",serializer.Serialize(new {text="font_size = -6"}));
        await Wait("$('#cfgInput').value.includes('font_size = -6')&&themeConfig.draftCount===1");
        await Script("""
            if($('#cfgMirror').firstElementChild!==firstConfigLine)throw Error('unchanged lines rebuilt');
            if($$('#cfgMirror>div').map(line=>line.textContent).join('\n')!==$('#cfgInput').value)throw Error('mirror mismatch');
            $('#cfgOutline button.cfgArray').click();
            const el=$('#cfgInput');if(!el.value.slice(el.selectionStart).startsWith('[[skin.horizontal.decor]]'))throw Error('wrong row');
            el.scrollTop=0;$('#readWidth').click();applyUiTheme('nord-dark')
            """);
        await Wait("$('#cfgOutline').offsetWidth>0&&"+fits);
        await CaptureRegion("config-wide",bounds);
        await Script("$('#readWidth').click();applyUiTheme('nord');switchConfig('fonts')");
        await Wait("$('#cfgFamilies option')&&$('#cfgField0').value==='27'&&"+fits);
        await Script("enterConfig($('#cfgFamily'),'微软雅黑');$('#cfgAll').click();enterConfig($('#cfgField0'),'31')");
        await CaptureRegion("config-fonts",bounds);
        await Script("resizePane(321);switchConfig('intro')");
        await Wait("$('#cfgTagCount')&&"+fits);
        await Script("enterConfig($('#cfgForm textarea'),'窗外松影，水上微风。');enterConfig($('[data-field=tags]'),'风景、风景')");
        await Wait("!$('#cfgNotice').hidden&&$('#cfgSave').disabled");
        await Script("enterConfig($('[data-field=tags]'),'风景、浅色');switchConfig('source')");
        await Wait(ready+"&&$('#cfgInput').value.includes('窗外松影')&&!$('#cfgSave').disabled&&$('#cfgNotice').hidden&&"+fits);
        await Script("$('#readBack').click();if(!guardWindowClose())throw Error('lost draft');$('#exitStay').click();enterConfig(q,'');details(byId.get('示例·夏雨'));$('#openConfig').click()");
        await Wait(ready+"&&$('#cfgInput').readOnly&&!$('#cfgInput').value.includes('微软雅黑')&&themeConfig.draftCount===1");
        await Script("$('#readBack').click();details(byId.get('示例·春山'));$('#openConfig').click()");
        await Wait(ready+"&&$('#cfgInput').value.includes('微软雅黑')");
        await Script("""
            const el=$('#cfgInput');window.goodDraft=el.value;
            if((el.value.match(/微软雅黑/g)||[]).length!==6||!el.value.includes('font_weight = 600')||!el.value.includes('# 保留正文注释'))throw Error('bad form patch');
            enterConfig(el,el.value+'\n[broken')
            """);
        await Wait("$('#cfgNotice').textContent.includes('行')&&$('#cfgSave').disabled");
        await Script("$('#cfgReload').click();$('#cfgKeep').click();if(!$('#cfgInput').value.endsWith('[broken'))throw Error('lost syntax draft')");
        if(!initial.SequenceEqual(File.ReadAllBytes(project)))throw new Exception("Premature save");
        await Script("enterConfig($('#cfgInput'),goodDraft.replace('font_weight = 600','font_weight = 550'));$('#cfgInput').focus()");
        await PressKey("s",83,2);
        await Wait(ready+"&&!busy&&!themeConfig.draftCount&&byId.get(selected).description.includes('窗外松影')&&$('#cfgSave').disabled&&document.activeElement===$('#cfgInput')");
        var written=File.ReadAllText(project);
        if(!written.Contains("font_size = 31")||!written.Contains("font_size = -6")||!written.Contains("font_weight = 550")||!written.Contains("风景,浅色")||
           !File.ReadAllBytes(Directory.GetFiles(Path.Combine(_testTempDir,"Backups","ThemeMetadata"),"*.toml",SearchOption.AllDirectories).Single()).SequenceEqual(initial))
            throw new Exception("Wrong saved config or backup");
        await Script("$('#readBack').click();$('#metaEdit').click()");
        await Wait("!metaEditor.hidden");
        await Script("enterConfig(descriptionField,'保留未保存文案');$('#openConfig').click()");
        await Wait(ready+"&&$('#cfgInput').value.includes('保留未保存文案')");
        File.AppendAllText(project,"\n# 新的外部内容");
        await Script("$('#cfgSave').click()");
        await Wait("!busy&&$('#cfgNotice').textContent.includes('未覆盖')&&themeConfig.draftCount===1");
        await Script("$('#cfgReload').click();$('#cfgDiscard').click()");
        await Wait(ready+"&&$('#cfgInput').value.includes('新的外部内容')&&!themeConfig.draftCount");
        await Script("""
            resizePane(264);
            const code=$('#cfgInput');
            const extra='\n[preedit_bar.vertical]\nfont_family = "仿宋"\nfont_size = -7\n';
            const repeated=Array.from({length:115},(_,i)=>'\n[demo.section'+i+']\n# 多行内容 🌿\nbg = {light = "#5381a7", dark = "#77caaa"}\ndescription = "第 '+i+' 段长说明，检查自动换行时文字的位置。"\n').join('');
            enterConfig(code,code.value+extra+repeated);
            """);
        await Wait("$$('#cfgOutline button').length>120&&"+fits);
        await Script("""
            const code=$('#cfgInput'),mirror=$('#cfgMirror');
            if(Math.abs(code.scrollHeight-mirror.scrollHeight)>4)throw Error('long text misaligned '+code.scrollHeight+'/'+mirror.scrollHeight);
            enterConfig($('#cfgQuery'),'demo.section114');
            """);
        await Wait("$('#cfgInput').scrollTop>10000&&$('#cfgHits').textContent==='1/1'&&"+fits);
        await CaptureRegion("config-narrow",bounds);
        await Script("$('#cfgWrap').click();$('#cfgInput').scrollLeft=18");
        await Task.Delay(220);
        await Script("""
            const input=$('#cfgInput'),mirror=$('#cfgMirror');
            if(!input.scrollLeft||Math.abs(mirror.scrollLeft-input.scrollLeft)>1||Math.abs(mirror.scrollHeight-input.scrollHeight)>4)
                throw Error('scroll '+[input.scrollLeft,mirror.scrollLeft,input.scrollHeight,mirror.scrollHeight,input.scrollWidth,mirror.scrollWidth,devicePixelRatio])
            """);
        await Script("$('#cfgInput').scrollLeft=1e6");
        await Task.Delay(120);
        await Script("if(Math.abs($('#cfgInput').scrollLeft-$('#cfgMirror').scrollLeft)>1)throw Error('right edge '+[$('#cfgInput').scrollLeft,$('#cfgMirror').scrollLeft])");
        await Script("$('#cfgWrap').click();switchConfig('fonts')");
        await Wait("$$('.cfgRole').length===7&&"+fits);
        await CaptureRegion("config-font-narrow",bounds);
        await Script("resizePane(295);styleText(document.documentElement,{ui:'',size:18,axes:{}});applyUiTheme('green')");
        await Wait(fits);
        await CaptureRegion("config-font-large",bounds);
        await Script("$('#cfgReset').click();$('#cfgDiscard').click()");
        await Wait("!themeConfig.draftCount&&$('#cfgSave').disabled&&!$('#cfgInput').value.includes('demo.section')");
        await Wait(fits);
        await Script("styleText(document.documentElement,{ui:'',size:14,axes:{}});applyUiTheme('nord');resizePane(360)");
        var single=File.ReadAllText(project);
        var changed=single.Replace("font_family = \"微软雅黑\" # 保留正文注释","font_family = \"黑体\" # 保留正文注释");
        if(changed==single)throw new Exception("Missing text font fixture");
        await Script("switchConfig('fonts')");
        await Wait("$('#cfgField1')?.value==='微软雅黑'&&$('#cfgField1').getAttribute('aria-label')==='候选正文字体'");
        await Script("enterConfig($('#cfgField1'),'黑体');$('#cfgSave').click()");
        await Wait("!busy&&!themeConfig.draftCount&&!$('#cfgForm').hidden&&$('#cfgField1').value==='黑体'");
        if(File.ReadAllText(project)!=changed)throw new Exception("A single font edit changed other fields");
        await Script("$('#cfgField1').focus();enterConfig($('#cfgField1'),'微软雅黑')");
        await PressKey("s",83,2);
        await Wait("!busy&&!themeConfig.draftCount&&document.activeElement===$('#cfgField1')");
        if(File.ReadAllText(project)!=single)throw new Exception("A second edit on the same form was not saved");
        await Script("$('#readBack').click();$('#paneBody').scrollTop=$('#paneBody').scrollHeight");
        await CaptureRegion("config-facts",bounds);
        if(!active.SequenceEqual(File.ReadAllBytes(installed))||!File.ReadAllText(project).EndsWith("新的外部内容"))
            throw new Exception("Changed installation or overwrote external change");
        await Script("""
            if(document.scripts.length!==1||document.scripts[0].src!=='wtm-local://app/desktop/app.js'||
               !document.querySelector('meta[http-equiv]').content.includes("script-src 'self'"))throw Error('script policy');
            $('#metaEdit').click()
            """);
        await Wait("!metaEditor.hidden");
        await Script("""
            enterConfig(descriptionField,'等待切换工作区的草稿');
            $('#settings').click();$('#generalTab').click();$('#reader').click();$('#saveOptions').click()
            """);
        await Wait("$('#exitGuard')&&$('#exitPending').textContent.includes('描述或标签')&&creator&&metaDrafts.size===1");
        await Script("$('#exitStay').click()");
        await Wait("!busy&&!settingsPane.inert&&!settingsPane.hidden&&metaDrafts.size===1");
        await Script("$('#discard').click();$('#openConfig').click()");
        await Wait(ready+"&&$('#cfgInput').value.includes('等待切换工作区的草稿')&&themeConfig.draftCount===1");
        await Script("""
            $('#readBack').click();$('#settings').click();$('#workspaceTab').click();
            $('#workspacePath').value='relative-path';$('#saveOptions').click()
            """);
        await Wait("$('#exitPending')?.textContent.includes('TOML')");
        await Script("$('#exitDiscard').click()");
        await Wait("!busy&&!settingsPane.hidden&&!settingsPane.inert&&themeConfig.draftCount===1");
        await Script("""
            const dirs=data.settings.directories,root=dirs.projects;
            const sub=JSON.parse([...themeConfig.draftKeys][0])[1];
            if(leavingProjects(true,{...dirs,projects:root.toUpperCase()+'/'}).labels.length)throw Error('same project root');
            if(!leavingProjects(true,{...dirs,exclude:[root+'/'+sub]}).labels.length)throw Error('excluded project');
            if(leavingProjects(true,{...dirs,exclude:[root+'/'+sub+'2']}).labels.length)throw Error('unrelated project');
            $('#workspacePath').value=data.settings.directories.projects;
            $('#saveOptions').click()
            """);
        await Wait("!busy&&settingsPane.hidden&&themeConfig.draftCount===1");
        await Script("$('#settings').click();$('#generalTab').click();$('#reader').click();$('#saveOptions').click()");
        await Wait("$('#exitPending')?.textContent.includes('TOML')");
        await Script("$('#exitDiscard').click()");
        await Wait("!creator&&!busy&&settingsPane.hidden&&!metaDrafts.size&&!themeConfig.draftCount&&previewState()&&!guardWindowClose()");
        if(File.ReadAllText(project)!=single||!active.SequenceEqual(File.ReadAllBytes(installed)))
            throw new Exception("Workspace switch saved discarded text");
    }
    async Task CheckDetail(double scale) {
        var example = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WTM_TEST_DETAIL_ROOT"));
        const string region = "const {x,y,width,height}=pane.getBoundingClientRect();return {x,y,width,height,scale:1/devicePixelRatio}";
        const string loaded = "reading.active&&$('#readingPane').getAttribute('aria-busy')==='false'&&$('#readPaper h1')&&!modal.open";
        ClientSize = new Size((int)(1340*scale),(int)(900*scale)+Padding.Top);
        await Script("$('#settings').click();$('#generalTab').click();$('#creator').click();" +
            (example?"$('#authorName').value='fillyitm';":"")+"$('#saveOptions').click()");
        await Wait("settingsPane.hidden&&!busy&&creator&&!rendering&&$('#toast').hidden");
        await Script("window.workItem=data.items.find(t=>t.project?.editable);if(!workItem)throw Error('missing fixture '+JSON.stringify([data.settings.directories,data.items.filter(t=>t.project).length,data.error]));resizePane(440);applyUiTheme('green');details(workItem)");
        await Wait("collection?.item===workItem&&collection.images&&!$('#readIntro').hidden&&$('#nativeImage img')?.naturalWidth>0&&!$('#engineering').hidden&&!$('#timelineBox').hidden");
        await Wait("$('#engineering').contains($('#project'))&&!$('#workFolders').open&&!$('#factsBox').open&&!$('#workFolders').hidden&&$$('.tlItem').length===2");
        if(Environment.GetEnvironmentVariable("WTM_TEST_DOCK")=="1"){
            await CheckDock(scale);
            return;
        }
        if(example){
            await Wait("workItem.id.includes('海湾晴日')&&$$('#strip .photo').length===3&&$$('#strip .photo small').every(el=>el.textContent.includes('1.1.0'))");
            await CaptureRegion("detail-top",region);
            await Script("$('#workFolders').open=true;$('#paneBody').scrollTop=$('#paneBody').scrollHeight");
            await CaptureRegion("detail-bottom",region);
        }
        await Script("$('#readIntro').scrollIntoView({block:'center'});window.returnTop=$('#paneBody').scrollTop");
        await NavMouse("mousePressed","$('#readIntro')");
        await NavMouse("mouseReleased","$('#readIntro')");
        await Wait(loaded+"&&$('#readPaper img')?.naturalWidth>0&&!$('#paneActions').offsetHeight");
        await Script(@"window.readLink=text=>$$('#readPaper a').find(el=>el.textContent===text);
            if($('#readPaper a[href],#readPaper script,#readPaper [src]:not([src^=""wtm-local://app/photos/""])')||window.badDocument)throw Error('raw URL or script')");
        if(example){
            await CaptureRegion("detail-reader",region);
            await PressKey("PageDown",34);
            await Wait("$('#readScroll').scrollTop>100");
            await PressKey("Home",36);
            await Wait("$('#readScroll').scrollTop===0");
            await Script("$('#readWidth').click()");
            await Wait("$('main').classList.contains('wideReading')&&$('#readContents').offsetWidth&&$$('#readContents button').length>5&&aside.offsetWidth");
            await CaptureRegion("detail-wide",region);
            await Script("readLink('竖排八景').click()");
            await Wait("$('#readScroll').scrollTop>50&&$('#readContents [aria-current]')?.textContent==='竖排八景'");
            await Script("window.docY=$('#readScroll').scrollTop;readLink('沙滩散步').click()");
            await Wait("!albumView.hidden&&activePhoto?.name.includes('沙滩散步')&&$('#canvas img').naturalWidth>0");
            await Script("$('#leaveAlbum').click()");
            await Wait(loaded+"&&albumView.hidden&&Math.abs(docY-$('#readScroll').scrollTop)<3");
            await Script("travel(-1)");
            await Wait("!travelling&&!albumView.hidden&&activePhoto?.name.includes('沙滩散步')");
            await Script("travel(1)");
            await Wait(loaded+"&&!travelling&&albumView.hidden&&Math.abs(docY-$('#readScroll').scrollTop)<3");
            await Script("readLink('版本记录').click()");
            await Wait(loaded+"&&reading.snapshot().name==='CHANGELOG.md'&&$('#readBack').textContent.includes('返回上页')");
            await Script("$('#readBack').click()");
            await Wait(loaded+"&&reading.snapshot().name==='README.md'&&Math.abs(docY-$('#readScroll').scrollTop)<3");
            await PressKey("Escape",27);
            await Wait(loaded+"&&!reading.snapshot().wide&&$('#readScroll').scrollTop>50");
            await Script("window.docY=$('#readScroll').scrollTop;window.beforeScan=lastScan");
            await PressKey("F5",116);
            await Wait(loaded+"&&!busy&&lastScan>beforeScan&&Math.abs(docY-$('#readScroll').scrollTop)<3");
        }else{
            await Wait("$('#readPaper table')&&$('#readPaper ol li')&&$('#readPaper blockquote')&&$('.readCode button')&&$$('#readPaper img').length===1");
            await Wait("readLink('失效').classList.contains('unavailable')&&readLink('外部').title.startsWith('复制网址')&&readLink('配置').title.startsWith('打开所在目录')&&readLink('图').getAttribute('role')==='link'");
            await Script(@"Object.defineProperty(navigator,'clipboard',{configurable:true,value:{writeText:async text=>window.copied=text}});
                $('.readCode button').click()");
            await Wait("window.copied?.includes('[meta]')");
            await Script("readLink('外部').click()");
            await Wait("window.copied==='https://example.invalid/'");
            await Script("readLink('配图').click()");
            await Wait("$('#readPaper .readOriginal')?.naturalWidth>0&&albumView.hidden&&!modal.open");
            await Script("window.beforeScan=lastScan");
            await PressKey("F5",116);
            await Wait("!busy&&lastScan>beforeScan&&$('#readPaper .readOriginal')?.naturalWidth>0");
            await Script("$('#readBack').click()");
            await Wait(loaded);
            await Script("$('#readSections').selectedIndex=1;$('#readSections').onchange()");
            await Wait("$('#readScroll').scrollTop>0");
        }
        await Script("$('#readBack').click()");
        await Wait("!reading.active&&$('#paneActions').offsetHeight&&Math.abs($('#paneBody').scrollTop-returnTop)<3");
        await Script("$('#fullLog').click()");
        await Wait(loaded+"&&reading.snapshot().name==='CHANGELOG.md'&&$('#readSections').options.length>=2");
        if(example)await CaptureRegion("detail-log",region);
        await PressKey("Escape",27);
        await Wait("!reading.active&&!$('#compareWork').hidden");
        await Script("$('#compareWork').click()");
        await Wait("$('#workDiff .diffHead button')&&!modal.open");
        await Script("$('#engineering').scrollIntoView({block:'start'})");
        await CaptureRegion(example?"detail-checked":"detail-differences",region);
        if(!example)await Wait("$$('#workDiff strong').length===2&&$('#workDiff').textContent.includes('theme.toml')&&$('#workDiff').textContent.includes('工程图.png')");
        await Script("$('#workDiff button').click()");
        await Wait("$('#workDiff .diffHead button')&&$('#compareWork').getAttribute('aria-expanded')==='true'");
        await Script("$('#compareWork').click();$('#metaEdit').click()");
        await Wait("$('#workDiff').hidden&&!metaEditor.hidden");
        await Script("descriptionField.value='草稿保留';descriptionField.oninput();$('#readIntro').click()");
        await Wait(loaded);
        await Script("$('#readBack').click()");
        await Wait("!metaEditor.hidden&&descriptionField.value==='草稿保留'");
        await Script(@"$('#metaCancel').click();applyUiTheme('nord');resizePane(295);styleText(document.documentElement,{ui:'',size:18,axes:{}});
            window.testTheme=byId.get(selected);
            showWorkSummary({...testTheme,version:'1.0.0',project:{...testTheme.project,version:'1.2.0'}});
            $('#versionJump').click()");
        await Wait("!$('#versionJump').hidden&&$('#versionHint').textContent==='工程版较新'&&document.activeElement===$('#compareWork')");
        await Wait("$('#paneBody').scrollWidth<=$('#paneBody').clientWidth+1&&$('#paneActions').scrollWidth<=$('#paneActions').clientWidth+1");
        await Script(@"showWorkSummary({...testTheme,project:{...testTheme.project,packageOnly:true}});
            if(!$('#compareWork').hidden||$('#projectLabel').textContent!=='打开成品目录')throw Error('package only');
            showWorkSummary({...testTheme,installed:false});
            if(!$('#compareWork').hidden||!$('#versions').textContent.includes('未安装'))throw Error('local');
            const current=data.current;data.current=null;showWorkSummary({...testTheme});data.current=current;
            if(!$('#compareWork').hidden||!$('#versions').textContent.includes('未连接'))throw Error('disconnected');
            showWorkSummary(testTheme);paintInfo(testTheme,collection);$('#readIntro').click()");
        await Wait(loaded+"&&$('#readScroll').scrollWidth<=$('#readScroll').clientWidth+1");
        await Script("$('#readBack').click();window.originalSend=send;send=(op,...args)=>op==='compare'?new Promise(resolve=>window.releaseResult=resolve):originalSend(op,...args);$('#compareWork').click()");
        await Wait("!$('#workDiff').hidden&&window.releaseResult");
        await Script("details(data.items.find(t=>!t.project));send=originalSend;releaseResult(['【内容不同】 assets/stale.png'])");
        await Wait("!reading.active&&$('#engineering').hidden&&$('#readIntro').hidden&&$('#workDiff').hidden&&$('#versionJump').hidden&&!$('#workDiff').textContent.includes('stale.png')");
    }
    async Task CheckDock(double scale) {
        const string whole = "return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}";
        const string flush = "Math.abs(pane.getBoundingClientRect().right-innerWidth)<1&&Math.abs(pane.getBoundingClientRect().bottom-innerHeight)<1&&getComputedStyle(pane).borderRadius==='0px'&&getComputedStyle(pane).boxShadow==='none'";
        const string fits = "[$('#paneBody'),$('#paneActions'),$('.paneMeta'),$('.detailBar'),$('.toolbar'),$('#versions')].every(n=>n.scrollWidth<=n.clientWidth+1)";
        await Script("data.recent[workItem.id]=[Date.now()-86400000,36];showPane()");
        await Wait("!rendering&&$('#nativeImage img').naturalWidth>0&&$$('#strip img').every(x=>x.naturalWidth>0)&&$('#toast').hidden");
        await Wait(flush+"&&"+fits+"&&$('#paneUsage b').textContent==='36'&&$('#paneUsage').title.endsWith(when(seen(workItem)))&&!$('#paneSize').hidden&&!$('#facts').textContent.includes('安装体积')");
        await CaptureRegion("dock-green",whole);
        await Script("applyUiTheme('nord');changeView('grid')");
        await Wait("!rendering&&gallery.classList.contains('grid')&&$('#nativeImage img').naturalWidth>0");
        await CaptureRegion("dock-nord",whole);
        await Script("$('#workFolders summary').click();$('#factsBox summary').click()");
        await Wait("$('#workFolders').open&&$('#factsBox').open&&!requests.size");
        await Script("details(data.items.find(x=>!x.project))");
        await Wait("$('#workFolders').hidden&&$('#factsBox').open&&$('#paneUsage b').textContent===String(used(byId.get(selected)))");
        await Script("details(workItem)");
        await Wait("!$('#workFolders').hidden&&$('#workFolders').open&&$('#factsBox').open&&$('#nativeImage img').naturalWidth>0");
        await Script("$('#paneBody').scrollTop=$('#paneBody').scrollHeight");
        await CaptureRegion("dock-folders",whole);
        await Script("$('#factsBox summary').click()");
        await Task.Delay(100);
        await Script("refresh(true)");
        await Wait("!busy&&data.settings.paneFilesExpanded&&!data.settings.paneFactsExpanded&&$('#workFolders').open&&!$('#factsBox').open&&!$('#workFolders').hidden");
        await Script("$('#readIntro').click()");
        await Wait("$('#readingPane').getAttribute('aria-busy')==='false'&&$('#readPaper h1')&&"+flush);
        await Script("$('#readWidth').click()");
        await Wait("reading.snapshot()?.wide&&"+flush+"&&Math.abs(pane.getBoundingClientRect().left-aside.offsetWidth)<1");
        await Script("$('#readBack').click();resizePane(264);styleText(document.documentElement,{ui:'',size:18,axes:{}});$('#paneBody').scrollTop=0");
        ClientSize=new Size((int)(890*scale),(int)(640*scale)+Padding.Top);
        await Wait("innerWidth<900&&pane.offsetWidth===264&&"+fits+"&&"+flush);
        await Script("const t=byId.get(selected);data.recent[t.id]=[Date.now(),123456];showPane();showWorkSummary({...t,project:{...t.project,version:'2.0.0'}})");
        await Wait("!$('#versionJump').hidden&&$('#toast').hidden&&"+fits);
        await CaptureRegion("dock-small",whole);
        await Script("$('#togglePane').click()");
        await Wait("pane.hidden&&Math.abs($('.library').getBoundingClientRect().right-innerWidth)<1");
        await Script("$('#togglePane').click()");
        await Wait("!pane.hidden&&"+flush);
    }
    async Task CheckTypography(double scale) {
        var core=web.CoreWebView2;
        await core.CallDevToolsProtocolMethodAsync("DOM.enable","{}");
        await core.CallDevToolsProtocolMethodAsync("CSS.enable","{}");
        async Task<string> Fonts(string selector) {
            await Task.Delay(100);
            var doc=Wtm.Core.Json.AsDict(Wtm.Core.Json.Deserialize(await core.CallDevToolsProtocolMethodAsync("DOM.getDocument","{}")))!;
            var rootId=Wtm.Core.Json.AsDict(doc["root"])!["nodeId"];
            var match=await core.CallDevToolsProtocolMethodAsync("DOM.querySelector",serializer.Serialize(new {nodeId=rootId,selector}));
            var actual=await core.CallDevToolsProtocolMethodAsync("CSS.getPlatformFontsForNode",match);
            var spec=await core.ExecuteScriptAsync("getComputedStyle($('"+selector+"')).fontFamily");
            File.AppendAllText(Path.Combine(output,"fonts.txt"),selector+" "+spec+" "+actual+Environment.NewLine);
            return actual;
        }
        File.WriteAllText(Path.Combine(output,"fonts.txt"),"");
        async Task OpenFonts() {
            await Script("$('#settings').click();$('#themeTab').click()");
            await Wait("!$('#fontsReady').hidden&&!requests.size");
        }
        async Task Caption(string name) {
            await Task.Delay(240);
            if (!_customFrame) return;
            if (_captionMask==null || _captionMask.Height!=Padding.Top)throw new Exception("Missing title text "+name+
                " native="+_frameDpi+" mask="+_captionMask?.Size+" padding="+Padding.Top+
                " page="+await web.CoreWebView2.ExecuteScriptAsync("[devicePixelRatio,captionKey]"));
            using var shot=new Bitmap(Dip(490),Padding.Top);
            using var graphics=Graphics.FromImage(shot);
            OnPaint(new PaintEventArgs(graphics,new Rectangle(0,0,shot.Width,shot.Height)));
            shot.Save(Path.Combine(output,"type-title-"+name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        await Caption("default");
        await OpenFonts();
        await Script(@"window.chooseType=name=>{
                const select=$('#uiFamily');select.value=name;
                if(select.value!==name)throw Error('Missing '+name);
                select.onchange();
            };
            window.uiTestWeight=value=>{
                const range=$('#axisList input[type=range]');range.value=value;range.oninput();
            };
            window.uiTestSample=()=>getComputedStyle($('#sampleText'));
            const staticFamily=['微软雅黑','Microsoft YaHei','宋体','SimSun'].find(n=>fontList[n]?.length===0);
            chooseType(staticFamily||'');
            if($('#axisList').children.length||uiTestSample().fontWeight!=='400'||uiTestSample().fontVariationSettings!=='normal')
                throw Error('Static fallback');
            window.staticType=staticFamily||''");
        const string panel=@"const r=$('#fontsReady').getBoundingClientRect();
            return {x:r.x-16,y:r.y-10,width:r.width+32,height:$('#sampleText').getBoundingClientRect().bottom-r.y+20,scale:1/devicePixelRatio}";
        await Script("$('#sampleText').scrollIntoView({block:'center'})");
        await CaptureRegion("type-panel-static",panel);
        await CaptureSettings("type-static");
        await Fonts("#sampleText strong");
        await Script("$('#saveOptions').click()");
        await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.font.ui===staticType");
        await Caption("static");
        await OpenFonts();
        await Script(@"const test=UiType.resolve({ui:'Gone',size:14,axes:{wght:850,opsz:11}},null);
            if(test.face.includes('Gone')||test.weights.body!==400||test.axes!=='normal')throw Error('Missing family fallback');
            window.variableType=['文渊黑体 VF','Noto Sans SC','Segoe UI Variable'].find(n=>fontList[n]?.[0]?.tag==='wght');
            if(!variableType)throw Error('Install a variable test family');
            chooseType(variableType);uiTestWeight(450);
            if(uiTestSample().fontWeight!=='450'||getComputedStyle($('#sampleText strong')).fontWeight!=='700'||
               uiTestSample().fontVariationSettings.includes('wght'))throw Error('Weight levels');
            $('#sampleText').scrollIntoView({block:'center'})");
        await Wait("$('#toast').hidden");
        await Script(@"window.wRange=$('#axisList input[type=range]');window.wField=$('#axisList input[type=number]');
            window.wPoint=n=>({getBoundingClientRect:()=>{
                const r=$('#axisList .typeTicks').getBoundingClientRect();
                return {left:r.left+r.width*(n-wRange.min)/(wRange.max-wRange.min),top:r.top-9,width:0,height:0};
            }});
            const marks=$$('#axisList .typeTicks i');
            if(!marks.length||!marks.some(t=>t.classList.contains('minor')))throw Error('Missing weight ticks');
            $('#weightValue').value='487';$('#weightValue').oninput();
            if($('#weight').value!=='487')throw Error('Candidate weight');
            $('#weightValue').value='';$('#weightValue').oninput();
            if($('#weight').value!=='400')throw Error('Default weight');
            const italic=$$('#axisList input[type=number]').find(el=>el.getAttribute('aria-label')==='斜体数值');
            if(italic){
                italic.value='0.23';italic.oninput();
                if(!uiTestSample().fontVariationSettings.includes('0.23'))throw Error('Italic input');
                italic.value='0';italic.oninput();
            }");
        await NavMouse("mousePressed","wPoint(450)");
        await NavMouse("mouseMoved","wPoint(495)");
        await NavMouse("mouseReleased","wPoint(495)");
        await Wait("wField.value==='500'&&uiTestSample().fontWeight==='500'");
        await CaptureRegion("axis-panel",panel);
        await NavMouse("mousePressed","wPoint(500)");
        await NavMouse("mouseMoved","wPoint(533)");
        await Wait("$$('#axisList .minor.near').length===1&&+wField.value>525&&+wField.value<541");
        await NavMouse("mouseMoved","wPoint(546)");
        await NavMouse("mouseReleased","wPoint(546)");
        await Wait("wField.value==='550'&&wRange.value==='550'&&!!$('#axisList .minor.current')");
        await PressKey("ArrowRight",39);
        await Wait("wField.value==='551'");
        await NavMouse("mousePressed","wField");
        await NavMouse("mouseReleased","wField");
        await core.CallDevToolsProtocolMethodAsync("Input.insertText",serializer.Serialize(new {text="497"}));
        await Wait("wField.value==='497'&&uiTestSample().fontWeight==='497'");
        await PressKey("Enter",13);
        await Script("$('#saveOptions').click()");
        await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.font.axes.wght===497&&data.settings.font.weight===0");
        await OpenFonts();
        await Wait("!settingsPane.hasDraft()&&$('#axisList input[type=number]').value==='497'");
        await Script(@"const field=$('#axisList input[type=number]');
            field.value='9999';field.oninput();
            if(field.validity.valid||uiTestSample().fontWeight!=='497')throw Error('Invalid weight');
            $('#saveOptions').click()");
        await Wait("!settingsPane.hidden&&!busy&&document.activeElement===$('#axisList input[type=number]')");
        await Script("uiTestWeight(450);$('#sampleText').scrollIntoView({block:'center'})");
        await Wait("$('#toast').hidden");
        await CaptureRegion("type-panel-variable",panel);
        await CaptureSettings("type-variable");
        await Fonts("#sampleText strong");
        await Fonts(".sampleMeta");
        await Script("$('#saveOptions').click()");
        await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.font.axes.wght===450");
        await Wait("getComputedStyle(document.body).fontWeight==='450'&&getComputedStyle($('#refresh')).fontWeight==='550'&&getComputedStyle($('#heading')).fontWeight==='700'");
        await Caption("variable");
        var headingFont=await Fonts("#heading");
        var wenYuan=await core.ExecuteScriptAsync("variableType==='文渊黑体 VF'")=="true";
        if(wenYuan&&!headingFont.Contains("WenYuan"))
            throw new Exception("Variable Chinese font silently fell back to "+headingFont);
        long Ink(){
            long sum=0;
            if(_captionMask!=null)for(int y=0;y<_captionMask.Height;y++)for(int x=0;x<_captionMask.Width;x++)
                sum+=_captionMask.GetPixel(x,y).A;
            return sum;
        }
        await Script(@"window.originalType=captionType;syncCaption({...captionType,weights:{body:420}})");
        await Caption("420");
        var ink=Ink();
        await Script(@"syncCaption({...originalType,weights:{body:430}})");
        await Caption("430");
        if(_customFrame&&wenYuan&&ink==Ink())throw new Exception("Title weights collapsed");
        await Script("syncCaption(originalType)");
        await Wait("$('#toast').hidden");
        await CaptureRegion("type-main","return {x:0,y:0,width:innerWidth,height:340,scale:1/devicePixelRatio}");
        await OpenFonts();
        await Wait("!settingsPane.hasDraft()&&uiTestSample().fontWeight==='450'");
        await Script(@"const optical=['Segoe UI Variable',...Object.keys(fontList)].find(n=>fontList[n]?.some(a=>a.tag==='opsz'));
            if(!optical)throw Error('Install an optical test family');
            chooseType(optical);
            const toggle=$('.opticalAuto input');
            if(!toggle.checked||uiTestSample().fontOpticalSizing!=='auto')throw Error('Auto opsz');
            toggle.click();
            if(!uiTestSample().fontVariationSettings.includes('opsz')||uiTestSample().fontOpticalSizing!=='none')throw Error('Manual opsz');
            toggle.click();
            if(uiTestSample().fontVariationSettings.includes('opsz'))throw Error('Stale opsz');
            $('#sampleText').scrollIntoView({block:'center'})");
        await CaptureSettings("type-optical");
        var opticalFont=await Fonts(".sampleMeta");
        var segoe=await core.ExecuteScriptAsync("$('#uiFamily').value==='Segoe UI Variable'")=="true";
        if(segoe&&!opticalFont.Contains("Segoe UI Variable"))
            throw new Exception("Optical face fell back to "+opticalFont);
        await CaptureRegion("type-panel-auto",panel);
        const string glyphs=@"const {x,y,width,height}=$('#sampleText').getBoundingClientRect();return {x,y,width,height,scale:1}";
        await CaptureRegion("type-auto",glyphs);
        await Script(@"$('.opticalAuto input').click();const slider=$('.opticalRow input[type=range]');
            slider.value=slider.max;slider.oninput()");
        await CaptureRegion("type-manual",glyphs);
        if(segoe&&System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(Path.Combine(output,"type-auto.png")),File.ReadAllBytes(Path.Combine(output,"type-manual.png"))))
            throw new Exception("Optical sizes rendered identically");
        await Script("window.manualSize=+$('.opticalRow input[type=range]').value;$('#saveOptions').click()");
        await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.font.axes.opsz===manualSize");
        await OpenFonts();
        await Wait("!settingsPane.hasDraft()&&!$('.opticalAuto input').checked&&uiTestSample().fontOpticalSizing==='none'");
        await Script("$('.opticalAuto input').click();$('#discard').click();$('#settings').click();$('#aboutTab').click()");
        await Wait("!$('#aboutPrefs').hidden&&!settingsPane.hasDraft()&&getComputedStyle(document.body).fontOpticalSizing==='none'");
        await Wait("$('#toast').hidden");
        await CaptureSettings("type-about");
        await Script("$('#generalTab').click();$('#themeTab').click()");
        await Wait("!$('#fontsReady').hidden");
        await Script("chooseType(staticType);$('#uiSize').value=18;$('#uiSize').oninput({target:$('#uiSize')});$('#saveOptions').click()");
        await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.font.size===18&&getComputedStyle(document.body).fontWeight==='400'");
        await Caption("large");
        ClientSize=new Size((int)(830*scale),(int)(520*scale));
        await Wait("innerWidth<860");
        await OpenFonts();
        await Script("$('#sampleText').scrollIntoView({block:'center'})");
        await Wait("$('#toast').hidden");
        await CaptureSettings("type-small");
        await Script(@"$('#themeChoices [value=green]').click();chooseType(variableType);uiTestWeight(450);
            $('#axisList').scrollIntoView({block:'center'})");
        await CaptureSettings("axis-small-green");
        await Script("$('#themeChoices [value=nord]').click();chooseType(staticType)");
        await Script("$('#aboutTab').click()");
        await CaptureSettings("type-small-about");
        await Script("$('#exitSettings').click()");
    }
    async Task CheckAbout(double scale) {
        async Task Page(string tab, string name) {
            await Script("$('#"+tab+"Tab').click()");
            await Wait("!$('#"+tab+"Prefs').hidden&&!requests.size");
            if(tab=="storage")await Wait("$$('.backupRow').length===5");
            if(tab=="about")await Wait(@"$('#wtmInfo img').naturalWidth>0&&!document.body.innerText.includes('{{WTM_')&&
                $('[data-site=license]').getBoundingClientRect().bottom<=$('#prefScroll').getBoundingClientRect().bottom&&
                $$('.aboutLinks button').every(b=>b.scrollWidth<=b.clientWidth)");
            await CaptureSettings(name);
        }
        async Task Click(string selector) {
            var target="$('"+selector+"')";
            await Script(target+".scrollIntoView({block:'nearest'})");
            await NavMouse("mousePressed",target);
            await NavMouse("mouseReleased",target);
            await Wait("!requests.size");
        }
        await Script("resizeSide(196);$('#settings').click()");
        await Page("about","about-nord");
        await Wait(@"!$('#aboutPrefs #dataDir')&&!$('#saveOptions').offsetWidth&&!settingsPane.hasDraft()&&
            $('#wtmInfo p').innerText.startsWith('为清风输入法打造')&&$$('.aboutLinks [data-site]').length===4");
        await CaptureRegion("about-window","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("saveMainOrder([...data.settings.mainOrder].reverse())");
        await Wait("settingsPane.hasDraft()&&$('#saveOptions').offsetWidth>0");
        await Script("saveMainOrder(data.settings.mainOrder.slice())");
        await Wait("!settingsPane.hasDraft()&&!$('#saveOptions').offsetWidth");
        await Page("storage","storage-nord");
        await Wait(@"$('#storagePrefs').firstElementChild.id==='personalData'&&$('#openDataDir').offsetWidth>0&&
            $('#dataDir').textContent===data.settings.dataDir&&$('#storageRoot').textContent===data.settings.dataDir+'\\Backups'&&
            $('#saveOptions').offsetWidth>0&&!settingsPane.hasDraft()");
        // Select the path as a user would. Do not touch the system clipboard or file manager.
        await Script(@"const r=document.createRange();r.selectNodeContents($('#dataDir'));
            window.pathHit={getBoundingClientRect:()=>r.getClientRects()[0]};
            const real=send;window.folderClicks=0;
            send=(op,args,...rest)=>op==='aboutLink'&&args?.key==='data'
                ? (++folderClicks===1?Promise.reject(Error('目录测试')):Promise.resolve(true))
                : real(op,args,...rest);
            $('#openDataDir').click();if(folderClicks)throw Error('untrusted folder click')");
        await NavMouse("mousePressed","window.pathHit");
        await NavMouse("mouseReleased","window.pathHit");
        await Wait("getSelection().toString()===data.settings.dataDir");
        await Script("getSelection().removeAllRanges();$('#aboutTab').focus()");
        await PressKey("Tab",9);
        await Wait("document.activeElement===$('#dataDir')&&getSelection().toString()===data.settings.dataDir");
        await Click("#openDataDir");
        await Wait("folderClicks===1&&!$('#dataDirError').hidden&&$('#dataDirError').innerText==='目录测试'");
        await Click("#openDataDir");
        await Wait("folderClicks===2&&$('#dataDirError').hidden&&!settingsPane.hasDraft()");
        await NavMouse("mouseMoved","$('.prefHeading h2')");
        await Script("applyUiTheme('green')");
        await Page("about","about-green");
        ClientSize = new Size((int)(1640*scale),(int)(980*scale));
        await Wait("innerWidth>1400");
        await Page("about","about-wide");
        ClientSize = new Size((int)(880*scale),(int)(610*scale));
        await Script("document.documentElement.style.fontSize='18px'");
        await Wait("innerWidth<940");
        await Page("about","about-small");
        await Page("storage","storage-small");
        await Script("$('#activityLimit').value='150';$('#activityLimit').oninput()");
        await Page("about","about-draft");
        await Wait("settingsPane.hasDraft()&&$('#saveOptions').offsetWidth>0");
        ClientSize = new Size((int)(830*scale),(int)(516*scale));
        await Wait("innerWidth<860");
        await CaptureSettings("about-min");
        await Wait("$('[data-site=license]').getBoundingClientRect().bottom<=$('#prefScroll').getBoundingClientRect().bottom");
        await Script("$('#storageTab').click()");
        await Wait("!requests.size&&$('#activityLimit').value==='150'");
        await CaptureSettings("storage-min");
        await Script("$('#discard').click()");
        await Wait("settingsPane.hidden&&document.documentElement.dataset.uiTheme==='nord'");
        ClientSize = new Size((int)(880*scale),(int)(610*scale));
        await Wait("innerWidth>860");
        await Script("$('#settings').click();$('#aboutTab').click();$('#checkUpdate').click();$('[data-site=github]').click()");
        await Wait("!requests.size&&$('#updateStatus').hidden&&!settingsPane.hasDraft()");
        if(_mockReleaseOnline||_testLinks.Count!=0)throw new Exception("进入关于或非用户点击触发了网站请求");
        foreach(var key in new[]{"guide","releases","issues","github","license"})await Click("[data-site="+key+"]");
        await Click("#checkUpdate");
        await Wait("$('#updateDetails').hidden&&$('#updateStatus').innerText.includes('暂时无法获取')");
        await Click("#checkUpdate");
        await Wait(@"!$('#updateDetails').hidden&&!$('[data-site=latest]').hidden&&$('#updateStatus').innerText.includes('0.7.0')&&
            !$('#releaseNotes strong')&&$('#releaseNotes').textContent.includes('<strong>')");
        await Click("#updateDetails summary");
        await CaptureSettings("about-update");
        await Click("[data-site=latest]");
        if(!System.Linq.Enumerable.SequenceEqual(_testLinks,new[]{"guide","releases","issues","github","license","latest"}))
            throw new Exception("关于页链接不符");
        await Script(@"const real=send;
            const replies=[{state:'stable',version:'0.7.1',notes:''},{state:'current',version:'0.7.0',notes:'说明'.repeat(210)},
                           {state:'current',version:'0.7.0',notes:''}];
            send=(op,...args)=>op==='checkUpdate'?Promise.resolve(replies.shift()):real(op,...args)");
        await Click("#checkUpdate");
        await Wait("!$('[data-site=latest]').hidden&&$('#updateDetails details').hidden&&$('#updateStatus').innerText.includes('0.7.1')");
        await Click("#checkUpdate");
        await Wait("$('[data-site=latest]').hidden&&!$('#updateDetails details').hidden&&!$('#updateDetails details').open");
        await Click("#updateDetails summary");
        await Wait("$('#releaseNotes').offsetHeight>0&&$('#prefScroll').scrollWidth<=$('#prefScroll').clientWidth");
        await Click("#checkUpdate");
        await Wait("$('#updateDetails').hidden&&!$('#checkUpdate').disabled&&!settingsPane.hasDraft()");
        await Script("$('#exitSettings').click()");
        await Wait("settingsPane.hidden&&!$('main').hidden");
    }
    async Task CheckTopActions(double scale) {
        const string crop=@"const r=$('.topActions').getBoundingClientRect();
            return {x:r.x-12,y:r.y-12,width:r.width+24,height:r.height+24,scale:1}";
        const string fits=@"!busy&&$('header').scrollWidth<=$('header').clientWidth+1&&q.clientWidth>=90&&
            $$('#refresh,.topActions button').every(b=>{
                const box=b.getBoundingClientRect(),search=$('.search').getBoundingClientRect();
                return box.top===search.top&&box.bottom===search.bottom&&box.height>=40&&
                    getComputedStyle(b).borderRadius===getComputedStyle($('.search')).borderRadius;
            })&&
            $$('.topActions button').length===3&&$$('.topActions button').every(b=>{
                const style=getComputedStyle(b),ref=getComputedStyle($('#editor'));
                return b.scrollWidth<=b.clientWidth+1&&style.borderTopStyle==='solid'&&
                    style.borderTopColor===ref.borderTopColor&&style.backgroundColor===ref.backgroundColor&&
                    style.fontWeight===ref.fontWeight&&style.fontSize===ref.fontSize&&style.backgroundColor!==style.color;
            })";
        foreach(var theme in new[]{"nord","green"}){
            await Script("applyUiTheme('"+theme+"');resizeSide(88);q.blur()");
            await Wait(fits+"&&$$('.topActions svg').every(svg=>svg.clientWidth>0)");
            await CaptureRegion("tools-"+theme,crop);
            await CaptureRegion("bar-"+theme,@"const left=$('header').getBoundingClientRect().left;
                return {x:left-6,y:0,width:innerWidth-left,height:$('header').offsetHeight,scale:1}");
        }
        await NavMouse("mouseMoved","$('#market')",0,"none");
        await Wait("$('#market').matches(':hover')&&getComputedStyle($('#market')).borderTopColor!==getComputedStyle($('#editor')).borderTopColor");
        await CaptureRegion("tools-hover",crop);
        foreach(string id in new[]{"market","editor"}){
            await NavMouse("mousePressed","$('#"+id+"')");
            await NavMouse("mouseReleased","$('#"+id+"')");
            await Wait("!busy&&!requests.size");
        }
        if(!System.Linq.Enumerable.SequenceEqual(_testLinks,new[]{"market","editor"}))throw new Exception("Unexpected toolbar link");
        await NavMouse("mouseMoved","$('.brand')",0,"none");
        await Script("styleText(document.documentElement,{ui:'',size:18,axes:{}})");
        foreach(int width in new[]{1140,990,880,830}){
            ClientSize=new Size((int)(width*scale),(int)(630*scale)+Padding.Top);
            await Wait("Math.abs(innerWidth-"+width+")<2");
            await Script("resizeSide(360)");
            await Wait(fits);
        }
        await Wait("$$('.topActions [data-icon]').every(i=>!i.offsetWidth)");
        await CaptureRegion("tools-narrow","return {x:0,y:0,width:innerWidth,height:$('header').offsetHeight,scale:1/devicePixelRatio}");
    }
    async Task CheckMarket(double scale) {
        async Task Click(string id) {
            await NavMouse("mousePressed","$('#"+id+"')");
            await NavMouse("mouseReleased","$('#"+id+"')");
        }
        await Click("marketToggle");
        await Script("$('#marketCheck').click()");
        await Wait("!$('#marketPanel').hidden&&!requests.size&&!data.market.checkedAt");
        if(_marketRequests!=0)throw new Exception("未主动检查就查询了市场");
        await Click("marketCheck");
        await Wait("!$('#marketCheck').disabled&&data.market.checkedAt&&$('#marketToggle small').textContent==='2'");
        await Click("marketFilter");
        await Wait("scope==='updates'&&gallery.children.length===2&&$('#gallery .hasUpgrade')&&!$('#marketDetail').hidden");
        await Script("$('#marketDetail').open=true;window.marketStamp=data.market.checkedAt");
        await Wait("$('#marketDetail').textContent.includes('1.10')&&!$('#marketDetail b')&&$('#marketDetail p').textContent.includes('<b>')");
        await CaptureUI("market");
        await Click("marketCheck");
        await Wait("!$('#marketError').hidden&&data.market.checkedAt===marketStamp&&gallery.children.length===2");
        ClientSize=new Size((int)(850*scale),(int)(650*scale));
        await Wait("innerWidth<900&&['.now','#marketPanel','#paneBody'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
        await CaptureUI("market-small");
        var wind=(ReadOnlyWind)_manager.Wind;
        await Click("marketUpdateAll");
        await Wait("modal.open&&!busy&&$$('[data-replace]:checked').length===2");
        await Script("$('#content [data-replace]').click()");
        await Wait("$('#acceptJob').textContent.includes('1 款')");
        await Click("cancelJob");
        await Wait("!modal.open&&!requests.size");
        if(wind.Imports!=0)throw new Exception("取消更新仍执行导入");
        await Click("marketUpdateAll");
        await Wait("modal.open&&!busy&&$$('[data-replace]:checked').length===2");
        await CaptureUI("market-confirm");
        await Click("acceptJob");
        await Wait("!busy&&$('#jobDone')&&$('#content').textContent.includes('SHA-256')&&gallery.children.length===1");
        if(wind.Imports!=1)throw new Exception("校验失败后批量更新没有逐款处理");
        await Click("jobDone");
        await Wait("!modal.open&&!$('#marketUpdate').hidden");
        await Click("marketUpdate");
        await Wait("modal.open&&!busy&&$$('[data-replace]:checked').length===1");
        // Simulate a queued close event from the batch result after the next dialog opened.
        await Script("modal.dispatchEvent(new Event('close'))");
        await Wait("modal.open&&!requests.size");
        await Click("acceptJob");
        await Wait("!busy&&$('#jobDone')&&$('#content').textContent.includes('已更新至 v1.10')");
        if(wind.Imports!=2 || Directory.GetFiles(Path.Combine(_manager.Profile,"Backups","Overwritten"),"*.wtheme",SearchOption.AllDirectories).Length!=2)
            throw new Exception("更新和备份数量不符");
        await Click("jobDone");
        await Wait("!busy&&!gallery.children.length&&$('#marketToggle small').hidden&&data.market.checkedAt===marketStamp");
        await Click("marketFilter");
        await Wait("scope==='all'&&gallery.children.length===2&&!$('#gallery .hasUpgrade')");
        if(_marketRequests!=2)throw new Exception("刷新主题库触发了额外的市场请求");
    }
    async Task CheckOffline() {
        async Task Click(string selector) {
            string element = "$('"+selector+"')";
            await Script(element+".scrollIntoView({block:'nearest'})");
            await NavMouse("mousePressed",element);
            await NavMouse("mouseReleased",element);
            await Wait("!busy&&!requests.size");
        }
        await Wait("location.protocol==='wtm-local:'&&gallery.children.length>1");
        await Task.Delay(15000);
        await Script(@"window.blockedByPolicy=false;
            document.addEventListener('securitypolicyviolation',e=>{
                if(e.effectiveDirective==='connect-src')window.blockedByPolicy=true;
            });
            fetch('https://offline-check.invalid/').catch(()=>{});
            $('#market').click();$('#editor').click();
            gallery.children[1].click()");
        await Wait("blockedByPolicy&&!busy&&!rendering&&$('#nativeImage img').naturalWidth>0&&!requests.size");
        if(_testLinks.Count!=0||_mockReleaseOnline)throw new Exception("未点击就打开了网站或检查更新");
        await Click("#market");
        await Click("#editor");
        await Script("$('#settings').click();$('#aboutTab').click();$('#checkUpdate').click();$('[data-site=github]').click()");
        await Wait("!requests.size&&!$('#aboutPrefs').hidden");
        if(_mockReleaseOnline||!System.Linq.Enumerable.SequenceEqual(_testLinks,new[]{ "market","editor" }))
            throw new Exception("网站入口未区分点击来源 "+string.Join(",",_testLinks)+" / "+_mockReleaseOnline);
        await Click("[data-site=github]");
        await Click("#checkUpdate");
        await Wait("$('#updateStatus').innerText.includes('暂时无法获取')");
        await Click("#checkUpdate");
        await Wait("!$('#updateDetails').hidden&&$('#updateStatus').innerText.includes('0.7.0')");
        if(_testLinks.Count!=3||_testLinks[2]!="github")throw new Exception("项目链接未打开");
        await Script("$('#generalTab').click();$('#creator').click();$('#saveOptions').click()");
        await Wait("creator&&!busy&&$('#allPhotos')");
        await Script("$('#allPhotos').click()");
        await Wait("!busy&&activePhoto&&$('#canvas img').naturalWidth>0&&$('#canvas img').src.startsWith('wtm-local://app/photos/')");
        await Script("leaveAlbum()");
        await Wait("albumView.hidden&&!busy&&!rendering");
        await CheckRoomRecovery();
        await Task.Delay(12000);
    }
    async Task CheckPreviewControls() {
        await Script("applyUiTheme('green');resizePane(376);$('#paneBody').scrollTop=0");
        const string paneClip=@"const {x,y,width}=pane.getBoundingClientRect();return {x,y,width,height:Math.min($('#auxWindows').getBoundingClientRect().bottom-y+8,innerHeight-y),scale:1}";
        await CaptureRegion("preview-default",paneClip);
        await Script("quantity.value=10;quantity.dispatchEvent(new Event('change'));resizePane(264);styleText(document.documentElement,{ui:'',size:18,axes:{}})");
        await Wait("$('#nativeImage img').naturalWidth>0");
        await CaptureRegion("preview-narrow",paneClip);
        await Script("resizePane(520);applyUiTheme('nord-dark');styleText(document.documentElement,data.settings.font)");
        await CaptureRegion("preview-wide",paneClip);
        await Script("$('[data-layout=vertical]').click();$('[data-style=dark]').click()");
        await Wait("$('#nativeImage.vertical.dark img')?.naturalWidth>0");
        await Script("$('#nativeImage').click()");
        await Wait("big.open&&$('#stageQuantity').value==='10'&&$('#large img').naturalWidth>0");
        await Script("big.close();$('[data-layout=horizontal]').click();$('[data-style=light]').click()");
        await Wait("!big.open&&$('#nativeImage.horizontal.light img')?.naturalWidth>0");
        await Script(@"let overflow=[];
            for(const size of [12,14,16,18]){
                styleText(document.documentElement,{ui:'',size,axes:{}});
                for(let i=264;i<=576;i+=4){
                    resizePane(i);
                    for(const row of $$('.previewHead,.detailBar,.previewCount,.detailBar button')){
                        if(row.scrollWidth>row.clientWidth+1)overflow.push([i,size,row.className,row.scrollWidth-row.clientWidth]);
                    }
                }
            }
            resizePane(376);applyUiTheme('green');styleText(document.documentElement,data.settings.font);
            const r=el=>$(el).getBoundingClientRect();
            if(r('#redraw').bottom>r('#quantity').top||r('#quantity').bottom>r('#nativeImage').top)throw Error('预览工具顺序异常');
            if(overflow.length)throw Error(JSON.stringify(overflow.slice(0,12))+' total '+overflow.length)");
    }
    async Task CheckWindowPreviews(double scale) {
        await Wait("data.settings.windows&&!$('[data-layout=expanded]').hidden");
        var key=Environment.GetEnvironmentVariable("WTM_TEST_THEME")??"default";
        await Script("details(byId.get("+serializer.Serialize(key)+"));$('[data-layout=expanded]').click();$('#auxWindows summary').click()");
        const string loaded=@"$('#nativeImage.expanded img')?.naturalHeight>150&&auxCells.length===6&&auxCells.every(el=>el.querySelector('img').naturalWidth>0)
            &&auxStatus.hidden&&$('#sampleStatus').hidden&&!auxBusy";
        await Wait(loaded);
        await Script("if($('#paneBody').scrollWidth>$('#paneBody').clientWidth+1)throw Error('详情横向溢出');$('#currentPreview').scrollIntoView({block:'start'})");
        await CaptureRegion("scene-pane",@"const {x,y,width,height}=pane.getBoundingClientRect();return {x,y,width,height,scale:1/devicePixelRatio}");
        await Script("auxWindows.scrollIntoView({block:'center'})");
        await Script(@"const img=auxCells[1].querySelector('img'), rect=img.getBoundingClientRect();
            if(rect.width*devicePixelRatio>img.naturalWidth+1)throw Error('状态提示超出原图宽度');
            if(auxCells[4].querySelector('img').naturalWidth<300)throw Error('工具栏未使用高清预览')");
        if(key=="fillyitm·月过屋脊")await Script(@"for(const cell of auxCells){
            const img=cell.querySelector('img'), canvas=document.createElement('canvas');
            canvas.width=img.naturalWidth;canvas.height=img.naturalHeight;
            const ctx=canvas.getContext('2d');ctx.drawImage(img,0,0);
            const pixels=ctx.getImageData(0,0,canvas.width,canvas.height).data;
            if(!pixels.some((v,i)=>i%4===3&&v>0&&v<255))throw Error(img.alt+' 缺少半透明边缘');
        }");
        await CaptureRegion("scene-windows",@"const {x,y,width,height}=auxWindows.getBoundingClientRect();return {x,y,width,height,scale:1}");
        await Script("auxCells[5].parentElement.click()");
        const string badge="big.open&&stageWindow===5&&stageImage.src===auxCells[5].querySelector('img').src&&stageImage.naturalWidth>0&&$('#stageByline').textContent.includes('模式徽标')";
        await Wait(badge);
        await Script("$('#stageWindows [data-window=\"0\"]').click()");
        await Wait("big.open&&stageImage.naturalHeight>stageImage.naturalWidth&&stageWindow===0");
        await Script("$('#stageWindows [data-window=\"2\"]').click();$('[data-stage-style=dark]').click()");
        await Wait(loaded+"&&stageWindow===2&&stageImage.src===auxCells[2].querySelector('img').src&&stageImage.naturalWidth>0");
        await CaptureRegion("scene-stage","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#stageWindows [data-window=\"5\"]').click()");
        await Wait(badge);
        var originalSize=ClientSize;
        ClientSize=new Size((int)(880*scale),(int)(610*scale));
        await Wait("innerWidth<940&&$('.stageControls').scrollWidth<=$('.stageControls').clientWidth+1&&$('#stageReload').getBoundingClientRect().right<=innerWidth");
        await Script("window.badgeBefore=stageImage.src;sceneCache.clear();stopAux();drawAux(byId.get(selected))");
        await Wait(loaded+"&&"+badge+"&&stageImage.src===badgeBefore");
        await Script("$('#stageReload').click()");
        await Wait(loaded+"&&"+badge);
        await CaptureRegion("scene-badge","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        ClientSize=originalSize;
        await Script("big.close()");
        await Wait("!big.open&&stageWindow<0");
        await Script("$('#nativeImage').click()");
        await Wait("big.open&&stageImage.naturalHeight>150&&!$('#stageQuantity').hidden");
        await Script("$('#stageNext').click();$('#stagePrev').click()");
        await Wait(loaded+"&&stageImage.src===$('#nativeImage img').src");
        await Script("big.close();$('#auxWindows summary').click();$('[data-layout=horizontal]').click()");
        await Wait("!auxWindows.open&&!big.open&&$('#nativeImage.horizontal img')?.naturalWidth>0");
        if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
            await Script("$('#settings').click();$('#generalTab').click();$('#creator').click();$('#saveOptions').click()");
            await Wait("!busy&&settingsPane.hidden&&creator&&byId.get('WTM·窗口样例')?.installed===false");
            await Script("details(byId.get('WTM·窗口样例'));$('[data-layout=expanded]').click();$('#auxWindows summary').click()");
            await Wait(loaded);
            await Script("$('#auxWindows summary').click();$('[data-layout=vertical]').click()");
            await Wait("$('#nativeImage.vertical img')?.naturalHeight>0&&$('#sampleStatus').hidden");
        }
    }
    async Task CheckRoomSelection() {
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
        await Script(@"const card=$$('#gallery article').find(a=>a.dataset.key!==data.current&&byId.get(a.dataset.key).installed!==false);
            window.roomPick=card.dataset.key;card.click()");
        await Wait("!pane.hidden&&selected===roomPick");
        await Script("$('#openRoom').click()");
        await Wait("!room.hidden&&!roomPending&&roomState.values.theme===roomPick&&roomState.original.theme===data.current&&roomList.querySelector('[aria-pressed=true]').dataset.theme===roomPick&&document.activeElement===roomText");
        RoomFocus(false);
        await Wait("roomState.paused&&roomText.readOnly");
        RoomFocus(true);
        await Wait("!roomState.paused&&roomState.values.theme===roomPick");
        await Script("$('#roomReset').click()");
        await Wait("!roomPending&&roomState.values.theme===data.current");
        await Script("$('#roomExit').click()");
        await Wait("room.hidden&&!roomClosing&&!busy&&selected===roomPick");
        await Script("$('#openRoom').click()");
        await Wait("!room.hidden&&!roomPending&&roomState.values.theme===roomPick");
        await Script("$('#roomExit').click()");
        await Wait("room.hidden&&!roomClosing&&!busy");
        await Script("$('#hidePane').click();$('#openRoom').click()");
        await Wait("!room.hidden&&!roomPending&&roomState.original.theme===data.current&&roomState.values.theme===data.current");
        await Script("$('#roomExit').click()");
        await Wait("room.hidden&&!roomClosing&&!busy");
        // 搜索只剩一款时右栏自动跟随，尚未主动打开详情。
        await Script("details(byId.get(data.current));q.value=roomPick;q.dispatchEvent(new Event('input'))");
        await Wait("!pane.hidden&&selected===roomPick");
        await Script("$('#openRoom').click()");
        await Wait("!room.hidden&&!roomPending&&roomState.values.theme===data.current");
        await Script("$('#roomExit').click()");
        await Wait("room.hidden&&!roomClosing&&!busy");
        // 仅在测试页面中模拟工程尚未安装，退出刷新时恢复真实列表。
        await Script("byId.get(roomPick).installed=false;details(byId.get(roomPick));$('#openRoom').click()");
        await Wait("!room.hidden&&!roomPending&&roomState.values.theme===data.current&&!Array.from(roomList.children).some(el=>el.dataset.theme===roomPick)");
        await Script("$('#roomExit').click()");
        await Wait("room.hidden&&!roomClosing&&!busy&&byId.get(roomPick).installed!==false");
        await Script("$('#clear').click();details(byId.get(data.current))");
    }
    async Task CheckRoomPaper() {
        async Task Enter(string theme, string tone) {
            await Script("applyUiTheme('"+theme+"');$('#openRoom').click()");
            await Wait("!room.hidden&&!roomPending&&document.activeElement===roomText");
            await Script(@"const tone='"+tone+@"';
                if(roomText.placeholder!=='在这里试打……'||paper.classList.contains('dark')!==(tone==='dark')||
                    $$('#paperTone [aria-pressed=true]').length!==1||$('#paperTone [aria-pressed=true]').dataset.tone!==tone)
                    throw Error('稿纸背景、按钮或试打提示不符 '+tone)");
        }
        async Task Exit(bool remembered) {
            await Script("$('#roomExit').click()");
            await Wait("room.hidden&&!roomClosing&&!busy&&!rendering&&data.settings.lightUiDarkPaper==="+(remembered?"true":"false"));
        }
        await Enter("nord","light");
        await Script("$('#paperTone [data-tone=dark]').click()");
        await Exit(true);
        await Enter("green","dark");
        await Exit(true);
        await Enter("nord-dark","dark");
        await Wait("$('#toast').hidden");
        await CaptureRegion("room-paper-dark","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
        await Script("$('#paperTone [data-tone=light]').click()");
        await Wait("!paper.classList.contains('dark')&&document.activeElement===roomText");
        RoomFocus(false);
        await Wait("roomState.paused");
        RoomFocus(true);
        await Wait("!roomState.paused&&!paper.classList.contains('dark')");
        await Exit(true);
        await Enter("nord-dark","dark");
        await Exit(true);
        await Enter("nord","dark");
        await Script("$('#paperTone [data-tone=light]').click()");
        await Exit(false);
        await Enter("nord-dark","dark");
        await Exit(false);
        await Enter("green","light");
        await Exit(false);
    }
    async Task CheckRoomRecovery() {
        // 隔离窗口在屏幕外运行，测试期间模拟前台焦点，不抢占桌面应用。
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
        var wind=(ReadOnlyWind)_manager!.Wind;
        await Script("$('#openRoom').click()");
        await Wait("!room.hidden&&!roomPending&&document.activeElement===roomText");
        await Script("$('#roomList button[aria-pressed=false]').click()");
        await Wait("!roomPending&&roomState.values.theme!==data.current");
        await Script("$('#roomControls [data-value=vertical]').click()");
        await Wait("!roomPending&&roomState.values.layout==='vertical'");
        await Script(@"window.temporaryTheme=roomState.values.theme;
            $('#roomQuery').value='测试';$('#roomQuery').dispatchEvent(new Event('input'));
            $('#paperTone [data-tone=dark]').click();
            roomText.value='试打时切换编码';roomText.setSelectionRange(2,4)");
        wind.ExternalPreedit="candidate_inline";
        await Wait("roomState.values.preedit==='candidate_inline'&&$('#roomControls [data-value=candidate_inline]').getAttribute('aria-pressed')==='true'");
        const string preserved="roomText.value==='试打时切换编码'&&roomText.selectionStart===2&&roomText.selectionEnd===4&&paper.classList.contains('dark')&&$('#roomQuery').value==='测试'";
        await Wait("roomState.values.theme===temporaryTheme&&roomState.values.layout==='vertical'&&!roomText.readOnly&&document.activeElement===roomText&&"+preserved);
        await Wait("!roomSyncing");
        await Script("""
            const original=send,old=structuredClone(roomState);
            send=(op,...args)=>op==='roomSync'?new Promise(resolve=>window.lateSync=()=>resolve(old)):original(op,...args);
            syncRoom();send=original;
            if(!window.lateSync)throw Error('sync not running')
            """);
        RoomFocus(false);
        await Wait("roomState.paused&&roomText.readOnly");
        await Script("lateSync()");
        await Wait("!roomSyncing&&roomState.paused&&roomText.readOnly&&room.classList.contains('paused')");
        wind.ExternalPreedit="candidate_top";
        RoomFocus(true);
        await Wait("!roomState.paused&&roomState.values.preedit==='candidate_top'&&roomState.values.theme===temporaryTheme&&"+preserved);
        wind.RoomOffline=true;
        await Wait("!roomMessage.hidden&&roomText.readOnly&&roomRetry.offsetWidth>0&&"+preserved);
        await CaptureUI("room-retry");
        await Script("roomRetry.click()");
        await Wait("!roomPending&&!roomMessage.hidden&&roomText.readOnly&&!roomRetry.disabled");
        wind.RoomOffline=false;
        await NavMouse("mousePressed","roomRetry");
        await NavMouse("mouseReleased","roomRetry");
        await Wait("!roomPending&&roomMessage.hidden&&!roomText.readOnly&&!$('.roomSide').inert&&document.activeElement===roomText&&"+preserved);
        await Wait("roomState.values.theme===data.current&&roomState.values.preedit==='candidate_top'&&roomState.values.layout==='horizontal'");
        await Script("$('#roomControls [data-value=vertical]').click()");
        await Wait("!roomPending&&roomState.values.layout==='vertical'");
        wind.RoomOffline=true;
        await Script("$('#roomExit').click()");
        await Wait("!roomClosing&&!room.hidden&&!roomMessage.hidden&&!roomRetry.disabled&&"+preserved);
        wind.RoomOffline=false;
        await Script("roomRetry.click()");
        await Wait("!roomPending&&roomMessage.hidden&&!roomText.readOnly&&"+preserved);
        wind.ExternalPreedit="candidate_inline";
        await Wait("roomState.values.preedit==='candidate_inline'&&"+preserved);
        wind.ExternalPreedit="candidate_top";
        await Wait("roomState.values.preedit==='candidate_top'&&"+preserved);
        RoomFocus(false);
        await Wait("roomState.paused&&roomText.readOnly");
        RoomFocus(true);
        await Wait("!roomState.paused&&!roomText.readOnly&&"+preserved);
        await Script("$('#roomExit').click()");
        await Wait("room.hidden&&!roomClosing&&!busy");
        await Script("$('#openRoom').click()");
        await Wait("!room.hidden&&!roomPending&&roomState.values.layout==='horizontal'&&roomState.values.preedit==='candidate_top'");
        await Script("$('#roomExit').click()");
        await Wait("room.hidden&&!roomClosing&&!busy");
    }
#endif
    async void RunTest(double scale) {
        try {
#if WTM_GALLERY
            await CaptureReadmeGallery();
#else
            const string siteButtons = "['editor','market'].every(id=>$('#'+id).closest('header') && $('#'+id).offsetWidth && $('#'+id).onclick) && !/官方编辑器|主题市场/.test($('#links').textContent) && $('header').scrollWidth<=$('header').clientWidth";
            ClientSize = new Size((int)(1340*scale),(int)(835*scale));
            await Wait("data.current && !busy && gallery.children.length && !rendering && $('#nativeImage img').naturalWidth>0");
#if UITEST && NATIVE_PHRASES
            if(ConfigTest){
                await CheckGalleryRequests();
                await CheckConfigEditor(scale);
                TestSuccess();
                return;
            }
            if(MarketTest){
                await CheckMarket(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_BRAND")=="1"){
                await CheckBrand(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_LAUNCH")=="1"){
                await CheckLaunch(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_DETAIL")=="1"){
                await CheckDetail(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_TYPE")=="1"){
                await CheckTypography(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_CAPTION")=="1"){
                await CheckCaptionSettings();
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_FRAME")=="1"){
                await CheckTitleFrame(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_ABOUT")=="1"){
                await CheckAbout(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_TOOLS")=="1"){
                await CheckTopActions(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_OFFLINE")=="1"){
                await CheckOffline();
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_PREVIEW_CACHE")=="1"){
                var theme=Environment.GetEnvironmentVariable("WTM_TEST_THEME")??"default";
                await Script("details(byId.get("+serializer.Serialize(theme)+"))");
                await Wait("creator&&data.settings.tools&&!$('#contrast').hidden&&$('#nativeImage img').naturalWidth>0");
                await CheckPreviewControls();
                await Script("$('#contrast').click()");
                const string ready="contrast&&quantity.hidden&&!$('#fixedCount').hidden&&$('#sampleStatus').hidden&&$$('#examples img').every(i=>i.naturalWidth>0)&&!liveDraw";
                await Wait(ready);
                await Script("$('#currentPreview').scrollIntoView({block:'start'})");
                await Task.Delay(300);
                await CaptureRegion("comparison",@"const {x,y,width,height}=document.querySelector('#currentPreview').getBoundingClientRect();return {x,y,width,height,scale:1}");
                await Script(@"window.frameBefore=$$('#examples img')[1].src;sceneCache.clear();$('#contrast').click()");
                await Wait("!contrast&&!quantity.hidden&&quantity.value==='10'&&$('#fixedCount').hidden&&$('#nativeImage img').naturalWidth>0");
                await Script("$('#contrast').click()");
                await Wait(ready+"&&$$('#examples img')[1].src===frameBefore");
                await Script("$('#redraw').click()");
                await Wait(ready);
                await Script("$('#settings').click();$('#storageTab').click()");
                await Wait("!$('#clearPreviews').disabled&&$('#cacheUsage').textContent.includes('组')&&!busy");
                await Script("$('#clearPreviews').click();$('#cancelPreviewClear').click();$('#clearPreviews').click()");
                await Wait("!$('#previewConfirm').hidden");
                await CaptureSettings("preview-cache");
                await Script("$('#confirmPreviewClear').click()");
                await Wait("!busy&&$('#cacheUsage').textContent.startsWith('0 组')&&$('#clearPreviews').disabled");
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_WINDOWS")=="1"){
                await CheckWindowPreviews(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_ROOM")=="1"){
                await CheckRoomSelection();
                await CheckRoomPaper();
                await CheckRoomRecovery();
                TestSuccess();
                return;
            }
#endif
            if(Environment.GetEnvironmentVariable("WTM_TEST_RECHECK")=="1"){
                await CheckRecheck(scale);
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_WRITECLOSE")=="1"||Environment.GetEnvironmentVariable("WTM_TEST_READCLOSE")=="1"){
                await CheckBusyClose(Environment.GetEnvironmentVariable("WTM_TEST_WRITECLOSE")=="1");
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_STORAGE")=="1"){
                await Script("resizeSide(180);$('#settings').click();$('#searchLimit').value='3'");
                await Wait("$('#planNotices').value==='on'&&data.settings.planNotices===true");
                await Script("$('#planNotices').value='off';$('#storageTab').click()");
                await Wait("$$('.backupRow').length===5&&$('#storageTotal').textContent.includes('102 个')&&$('[data-kind=Phrases]').innerText.includes('100 个')&&!$('[data-kind=Other] [data-clear]')&&!modal.open");
                await Wait("$('#activityUsage').textContent.includes('100 条')&&$('#activityLimit').value==='100'");
                await Wait("$('#cacheLimit').value==='500'&&$('#cacheConsent').hidden");
                await Script("$('#cacheLimit').value='0';$('#cacheLimit').oninput();$('#saveOptions').click()");
                await Wait("!busy&&!settingsPane.hidden&&$('#cacheHelp').classList.contains('error')&&document.activeElement===$('#cacheLimit')");
                await Script("$('#cacheLimit').value='768';$('#cacheLimit').oninput()");
                await Script("$('#activityMode').value='size';$('#activityMode').onchange()");
                await Wait("$('#activityUnit').innerText==='MB'&&$('#activityLimit').value==='10'");
                await CaptureSettings("storage");
                await Script("$('#activityMode').value='forever';$('#activityMode').onchange()");
                await Wait("$('#activityLimit').hidden&&$('#activityConsent').hidden");
                await Script("$('[data-kind=Phrases] [data-clear]').click()");
                await Wait("$('#confirmClearBackups')&&!modal.open");
                await PressKey("Escape",27);
                await Wait("!$('#confirmClearBackups')&&!settingsPane.hidden&&$('#storageTotal').textContent.includes('102 个')");
                ClientSize=new Size((int)(880*scale),(int)(610*scale));
                await Script("applyUiTheme('green');document.documentElement.style.fontSize='18px';$('[data-kind=Phrases] [data-clear]').click()");
                await Wait("innerWidth<940&&$('.backupConfirm').scrollWidth<=$('.backupConfirm').clientWidth");
                await CaptureSettings("storage-small");
                await Script("$('#confirmClearBackups').click()");
                await Wait("!busy&&$('#storageStatus').textContent.includes('已清理 100')&&$('#storageTotal').textContent.startsWith('2 个')&&$('[data-kind=Phrases] [data-clear]').disabled");
                await Script("$('#generalTab').click()");
                await Wait("$('#searchLimit').value==='3'&&$('#pickApp').getBoundingClientRect().bottom<=$('#prefScroll').getBoundingClientRect().bottom");
                await CaptureSettings("notice-compact");
                await Script("$('#storageTab').click()");
                await Wait("$('#storageTotal').textContent.startsWith('2 个')");
                await Wait("$('#activityMode').value==='forever'&&$('#activityLimit').hidden&&$('#cacheLimit').value==='768'");
                await Script("$('#cachePrefs').scrollIntoView({block:'center'})");
                await Wait("$('#cachePrefs').scrollWidth<=$('#cachePrefs').clientWidth");
                await CaptureSettings("cache-limit-small");
                await Script("$('#discard').click()");
                await Wait("settingsPane.hidden");
                await Script("$('#settings').click();$('#storageTab').click()");
                await Wait("$('#activityMode').value==='count'&&$('#activityUsage').textContent.includes('100 条')&&$('#planNotices').value==='on'");
                await Wait("$('#cacheLimit').value==='500'");
                await Script("$('#cacheLimit').value='1';$('#cacheLimit').oninput();$('#saveOptions').click()");
                await Wait("!busy&&!settingsPane.hidden&&!$('#cacheConsent').hidden&&data.settings.previewLimitMB===500");
                await CaptureSettings("cache-limit-confirm");
                await Script("$('#confirmCacheTrim').click();$('#planNotices').value='off'");
                await Script("$('#activityLimit').value='8';$('#activityLimit').oninput();$('#saveOptions').click()");
                await Wait("!busy&&!settingsPane.hidden&&!$('#activityConsent').hidden&&$('#activityConsent').innerText.includes('92 条')&&!modal.open");
                await CaptureSettings("activity-limit");
                await Script("$('#activityConfirm').click();$('#saveOptions').click()");
                await Wait("!busy&&settingsPane.hidden&&data.settings.activityPolicy.limit===8&&data.settings.planNotices===false&&data.settings.previewLimitMB===1");
                await Script("$('#settings').click();$('#storageTab').click()");
                await Wait("$('#activityLimit').value==='8'&&$('#activityUsage').textContent.startsWith('8 条')&&$('#planNotices').value==='off'");
                await Wait("$('#cacheLimit').value==='1'&&$('#cacheConsent').hidden");
                await Script("$('#cacheLimit').value='1024';$('#cacheLimit').oninput();$('#activityMode').value='forever';$('#activityMode').onchange();$('#saveOptions').click()");
                await Wait("!busy&&settingsPane.hidden&&data.settings.activityPolicy.mode==='forever'&&data.settings.previewLimitMB===1024");
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_EDGES")=="1"){
                await CheckPlanEdges();
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_REPAIR")=="1"){
                await CheckPlanPaths(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_SOURCES")=="1"){
                await CheckPlanSources();
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_PLANS")=="1"){
                if(Environment.GetEnvironmentVariable("WTM_TEST_COMBINE")=="1")await CheckCombinedPlans(scale);
                else await CheckThemePlans(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_PHRASES")=="1"){
                await CheckThemePhrases(scale);
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_HISTORY")=="1"){
                await CheckSearch("query","themes","海风");
                await Script("q.focus();q.click()");
                await PressKey("Tab",9);
                await Wait("document.activeElement===$('#clearSearches')");
                await NavMouse("mousePressed","$('#recentTerm0 .removeTerm')");
                await NavMouse("mouseReleased","$('#recentTerm0 .removeTerm')");
                await Wait("document.activeElement===q&&!$('#searchEmpty').hidden&&!data.settings.searchHistory.themes");
                TestSuccess();
                return;
            }
#if NATIVE_PHRASES
            if(Environment.GetEnvironmentVariable("WTM_TEST_KEYS")=="1"){
                await Script(@"window.originalTheme=data.current;
                    details(data.items.find(t=>t.installed!==false&&t.id!==data.current));
                    window.keyUses=0;
                    $('#paneActions').addEventListener('click',e=>{
                        if(e.target.id==='useTheme'){e.stopImmediatePropagation();window.keyUses++;}
                    },true);
                    $('#refresh').focus()");
                await PressKey("r",82,2);
                await Wait("keyUses===1&&data.current===originalTheme");
                await PressKey("p",80,2);
                await Wait("big.open");
                await PressKey("r",82,2);
                await Script("big.close()");
                await PressKey("g",71,2);
                await Wait("modal.open&&$('#done')&&keyUses===1");
                await Script("$('#done').click();window.beforeRandom=selected");
                await PressKey("j",74,2);
                await Wait("selected!==beforeRandom&&originalTheme===data.current");
                await PressKey("b",66,2);
                await Wait("pane.hidden");
                await PressKey("r",82,2);
                await PressKey("b",66,2);
                await Wait("!pane.hidden&&keyUses===1");
                await PressKey("l",76,2);
                await Wait("$('#extraTags').hidden&&!requests.size");
                await PressKey("d",68,2);
                await Wait("!busy&&data.favorites.includes(selected)&&$('#extraTags').hidden");
                await Script("$('#settings').click();$('#keyTab').click()");
                await Wait("$$('#keyList [data-action]').length===13&&$$('#keyList [data-reset-key]:disabled').length===13");
                await Script("$('[data-action=useTheme]').click()");
                await PressKey("d",68,2);
                await Wait("$('#keyHint').classList.contains('conflict')&&$('#keyHint').textContent.includes('收藏')");
                await PressKey("Delete",46);
                await Wait("$('[data-action=useTheme]').textContent==='未设置'");
                await Script("$('[data-action=useTheme]').click()");
                await PressKey("u",85,2);
                await Script("$('[data-action=allPhotos]').click()");
                await PressKey("r",82,2);
                await Script("$('[data-reset-key=useTheme]').click()");
                await Wait("$('#keyHint').textContent.includes('打开图片库')&&$('[data-action=useTheme]').textContent==='CtrlU'&&$('[data-action=allPhotos]').textContent==='CtrlR'");
                await Script("$('[data-reset-key=allPhotos]').click()");
                await Wait("$('[data-action=allPhotos]').textContent==='CtrlI'&&$('[data-reset-key=allPhotos]').disabled&&$('[data-action=useTheme]').textContent==='CtrlU'");
                await Script("$('#saveOptions').click()");
                await Wait("!busy&&settingsPane.hidden&&data.settings.shortcuts.useTheme==='Ctrl+U'");
                await Script("details(byId.get(beforeRandom))");
                await PressKey("r",82,2);
                await PressKey("u",85,2);
                await Wait("keyUses===2&&data.current===originalTheme");
                await Script("$('#settings').click();$('#generalTab').click();$('#creator').click();$('#saveOptions').click()");
                await Wait("!busy&&creator&&$('#allPhotos').title.includes('Ctrl+I')");
                await PressKey("i",73,2);
                await Wait("!albumView.hidden&&!albumOwner&&$('#allPhotos').classList.contains('selected')");
                TestSuccess();
                return;
            }
#endif
            if(Environment.GetEnvironmentVariable("WTM_TEST_TAGS")=="1"){
                await CheckScopedTags();
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_PHOTOS")=="1"){
                await Script("$('#settings').click()");
                await Wait("!settingsPane.hidden&&$('#generalTab')");
                await Script("$('#generalTab').click();$('#creator').click();$('#saveOptions').click()");
                await Wait("creator&&!busy&&$('#allPhotos')");
                await Script("$('#allPhotos').click()");
                await Wait("!busy&&activePhoto&&$('#canvas img').naturalWidth>0&&!$('#zoom').disabled");
                await CheckPhotoFiles();
#if UITEST && NATIVE_PHRASES
                if (Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1" && _testTempDir!=null) {
                    await CheckFolderTree();
                    await Script("photoFilters.value='工程素材';photoFilters.onchange()");
                    await Wait("filteredPhotos.length===1&&activePhoto?.path==='themes/sample/assets/light/背景.png'&&$('#canvas img').naturalWidth>0&&$('#recyclePhoto').hidden");
                    await Script("selectFolder('themes/sample/assets');$('#favoritePhoto').click()");
                    await Wait("!busy&&activePhoto?.favorite&&folderPath==='themes/sample/assets'&&!$('#favoritePhoto').hidden");
                    await TestPhotoDrag("wall.querySelector('button')");
                    await Script("openLibrary(activePhoto.owner,activePhoto.id)");
                    await Wait("albumOwner&&activePhoto?.category==='工程素材'&&activePhoto.favorite&&!$('#photoLoading').offsetWidth&&$('#canvas img').naturalWidth>0");
                    await CaptureRegion("project-assets","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
                    var folder=Path.GetFullPath(Path.Combine(_testTempDir,"fixture","themes","sample"));
                    var renamed=folder+"-moved";
                    if(!folder.StartsWith(Path.GetFullPath(_testTempDir)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
                        || !File.Exists(Path.Combine(folder,"preview.png"))) throw new Exception("Missing isolated photo fixture");
                    Directory.Move(folder,renamed);
                    Directory.Move(renamed,folder);
                }
#endif
                TestSuccess();
                return;
            }
            if(Environment.GetEnvironmentVariable("WTM_TEST_FOLDERS")=="1"){
                await CheckGroupFolders();
                TestSuccess();
                return;
            }
#if NATIVE_PHRASES
            if(Environment.GetEnvironmentVariable("WTM_TEST_GROUP_FOLDS")=="1"){
                await Script(@"run(async()=>{
                    const create=async(name,parent)=>{
                        setState(await send('create',{name,parent}));
                        return data.groups.find(g=>g.name===name).id;
                    };
                    const a=await create('外层'),b=await create('中层',a),c=await create('内层',b);
                    choose('g:'+c);
                    groupButton(b).focus();
                })");
                await Wait("!busy&&activeGroup()?.name==='内层'");
                await PressKey("ArrowLeft",37);
                await Wait("!groupButton(activeGroup().id)&&foldedGroups.size===1");
                await Script("$('.branchToggle').click();refresh(true)");
                await Wait("!busy&&data.settings.foldedGroups.length===2&&$$('.groupNode').length===1&&$('.groupNode.activeBelow')");
                await Script("window.oldGroupPage=true");
                RefreshUI(await web.CoreWebView2.ExecuteScriptAsync("previewState()"));
                await Wait("!window.oldGroupPage&&!busy&&activeGroup()?.name==='内层'&&foldedGroups.size===2&&$$('.groupNode').length===1");
                await PressKey("F2",113);
                await Wait("$('#groupDraft input')?.value==='内层'");
                await PressKey("Escape",27);
                await Wait("!$('#groupDraft')&&$$('.groupNode').length===1");
                await Script("startGroup(null,null,data.groups[0]);$('#groupDraft button:last-child').click()");
                await Wait("!$('#groupDraft')&&$$('.groupNode').length===1");
                await Script("$('.branchToggle').click();choose('all');choose('g:'+data.groups[2].id)");
                await Wait("$$('.groupNode').length===2&&!groupButton(activeGroup().id)");
                await Script("groupButton(data.groups[1].id).focus()");
                await PressKey("ArrowRight",39);
                await Script("refresh(true)");
                await Wait("!busy&&!data.settings.foldedGroups.length&&groupButton(activeGroup().id).classList.contains('selected')");
                TestSuccess();
                return;
            }
#endif
            await Wait("!$('#try')&&!$('#back')&&!creator&&!$('#allPhotos')&&$('#worksPanel').hidden&&stage.hidden&&data.items.every(t=>t.installed&&!t.project)");
            await Wait(siteButtons);
            const string themeSurfaces = @"[$('#gallery article'),pane,$('.search')].every(el=>
                getComputedStyle(el).backgroundColor!=='rgb(255, 255, 255)')";
            await Wait(themeSurfaces);
            await Wait("data.items.every(t=>t.tags.every(tag=>$$('#filters [data-tag]').some(b=>b.dataset.tag===tag))) && $$('#filters small').every(n=>Number(n.textContent)===data.items.filter(t=>!n.parentElement.dataset.tag||t.tags.includes(n.parentElement.dataset.tag)).length)");
            await CaptureUI("expanded-tags");
            await Script("document.querySelector('#toggleTags')?.click()");
            const string visibleCards = @"$$('#gallery article').filter(el=>el.getBoundingClientRect().bottom<=$('#scroll').getBoundingClientRect().bottom+1).length";
            await Wait("!rendering&&gallery.children.length");
            var layout=await web.CoreWebView2.ExecuteScriptAsync(@"(()=>{
                const rect=n=>n.getBoundingClientRect(),cards=$$('#gallery article');
                return {view,width:innerWidth,height:innerHeight,library:$('.library').clientWidth,
                    grid:getComputedStyle(gallery).gridTemplateColumns,first:rect(cards[0]).top,
                    heightPerCard:rect(cards[0]).height,preview:rect(cards[0].querySelector('.preview')).height,
                    last:rect(cards[Math.min(19,cards.length-1)]).bottom,bottom:rect($('#scroll')).bottom,
                    visible:"+visibleCards+@"};
            })()");
            File.WriteAllText(Path.Combine(output,"gallery-layout.json"),layout);
            await CaptureRegion("gallery-compact","return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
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
            await CheckSettings();
            await CheckSearch("query","themes","海风");
            await Script(@"for(const term of ['暖色','水墨','Nord','青绿']){
                q.focus();q.value=term;q.dispatchEvent(new Event('input'));q.blur();
            }");
            await Wait("data.settings.searchHistory.themes.length===5");
            await Script("q.value='';q.dispatchEvent(new Event('input'));q.focus()");
            await Wait("document.activeElement===q&&$('#recentSearches').hidden");
            await Script("q.click()");
            await Wait("!$('#recentSearches').hidden&&$('#searchOptions').children.length===5");
            await CaptureRegion("history",@"const {x,y,width}=$('.search').getBoundingClientRect();
                return {x:x-5,y:y-5,width:width+10,height:$('#recentSearches').getBoundingClientRect().bottom-y+12,scale:1}");
            await NavMouse("mousePressed","$('#recentTerm2 .removeTerm svg')");
            await NavMouse("mouseReleased","$('#recentTerm2 .removeTerm svg')");
            await Wait("data.settings.searchHistory.themes.join(',')==='青绿,Nord,暖色,海风'&&!q.value&&document.activeElement===q");
            await PressKey("ArrowDown",40);
            await Script("q.dispatchEvent(new KeyboardEvent('keydown',{key:'Delete',shiftKey:true,bubbles:true,cancelable:true}))");
            await Wait("data.settings.searchHistory.themes.join(',')==='Nord,暖色,海风'&&$('#recentTerm0').getAttribute('aria-selected')==='true'&&!q.value");
            await NavMouse("mousePressed","$('#recentTerm0')");
            await NavMouse("mouseReleased","$('#recentTerm0')");
            await Wait("q.value==='Nord'&&data.settings.searchHistory.themes[0]==='Nord'");
            await Script("q.click()");
            await PressKey("Tab",9);
            await Wait("document.activeElement===$('#clearSearches')");
            await PressKey("Escape",27);
            await Wait("document.activeElement===q&&$('#recentSearches').hidden&&q.value==='Nord'");
            await Script("q.click();$('#clearSearches').click();q.value='';q.dispatchEvent(new Event('input'));q.blur()");
            await Wait("!data.settings.searchHistory.themes&&!rendering");
            await Script(@"window.nordBackdrop=getComputedStyle(document.body).backgroundImage;
                window.nordPaper=getComputedStyle(document.body).backgroundColor;
                window.originalTheme=data.current;
                $('#settings').click();$('#themeTab').click()");
            await Wait("!$('#themePrefs').hidden&&$('#themeChoices :checked').value==='nord'&&getComputedStyle(document.body).backgroundImage.includes('radial-gradient')");
            await CaptureUI("theme-nord");
            await Script("$('#themeChoices [value=green]').click()");
            await Wait("getComputedStyle(document.body).backgroundImage!==nordBackdrop&&data.settings.uiTheme==='nord'");
            await PressKey("Escape",27);
            await Wait("settingsPane.hidden&&getComputedStyle(document.body).backgroundImage===nordBackdrop");
            await Script("$('#settings').click();$('#themeTab').click();$('#themeChoices [value=green]').click();$('#generalTab').click();$('#searchLimit').value='3';$('#saveOptions').click()");
            await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.uiTheme==='green'&&data.current===originalTheme&&getComputedStyle(document.body).backgroundColor!==nordPaper");
            await Wait("$('#nativeImage img').naturalWidth>0");
            await Wait("data.settings.searchLimit===3");
            await Wait(themeSurfaces+"&&getComputedStyle(pane).backgroundColor===getComputedStyle($('#gallery article')).backgroundColor");
            await Wait("$('#toast').hidden&&!rendering");
            await CaptureUI("browser-green");
            await Script("$('#settings').click();$('#themeTab').click();$('#themeChoices [value=nord]').click();nav.querySelector('[data-scope=all]').click()");
            await Wait("settingsPane.hidden&&!busy&&document.documentElement.dataset.uiTheme==='green'");
            await Script("$('#settings').click();$('#themeTab').click();$('#themeChoices [value=nord]').click();$('#saveOptions').click()");
            await Wait("settingsPane.hidden&&!busy&&!rendering&&data.settings.uiTheme==='nord'&&data.current===originalTheme&&getComputedStyle(document.body).backgroundImage===nordBackdrop");
            await Wait("$('.search').nextElementSibling===$('#refresh')&&$('#searchKey').textContent==='Ctrl+F'&&$('#refresh').title.includes('F5')&&!$('#rename')&&$('#openRoom').title.includes('Ctrl+T')");
            await Script("q.value='WTM';$('#refresh').focus()");
            await PressKey("f",70,2);
            await Wait("document.activeElement===q&&q.selectionStart===0&&q.selectionEnd===3");
            await Script("q.value='';window.scanBefore=lastScan");
            await PressKey("F5",116);
            await Wait("!busy&&!rendering&&lastScan>scanBefore");
            await PressKey(",",188,2);
            await Wait("!settingsPane.hidden");
            await Script("$('#keyTab').click()");
            await Wait("!$('#keyPrefs').hidden&&$$('#keyList [data-action]').length===Object.keys(data.settings.shortcutDefaults).length");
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
            // 从非搜索控件开始，才能区分旧快捷键失效和关闭设置时恢复搜索焦点。
            await Script("$('#refresh').focus()");
            await Wait("document.activeElement===$('#refresh')");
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
            await CheckSearch("roomQuery","room","霜");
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
            await Wait("$('header').firstElementChild===$('header .travel')&&$('.search').nextElementSibling===$('#refresh')&&$('#import').offsetHeight===$('#refresh').offsetHeight");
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
            await Wait("$('[data-section=authors]')&&data.settings.navigation.authors.sort==='most'&&!creator");
            await Wait(@"$$('[data-section=series] .navItem').length===new Set(data.items.map(t=>t.series).filter(Boolean)).size
                &&$$('[data-section=series] .navItem').every(b=>Number(b.querySelector('small').textContent)===data.items.filter(t=>'s:'+t.series===b.dataset.scope).length)");
            if(await web.CoreWebView2.ExecuteScriptAsync("Boolean($('[data-section=series] .navItem'))")=="true"){
                await Script("const row=$('[data-section=series] .navItem');window.testSeries=row.dataset.scope;row.click();$('[data-section=series]').scrollIntoView({block:'end'})");
                await Wait("scope===testSeries&&matching().length>0&&matching().length===data.items.filter(t=>'s:'+t.series===scope).length&&matching().every(t=>'s:'+t.series===scope)&&!creator&&!rendering");
                await CaptureGroupPanel("browse-series","aside");
                await Script("setState(data)");
                await Wait("scope===testSeries&&$('[data-section=series] .selected').dataset.scope===scope");
                await Script("choose('all');travel(-1)");
                await Wait("!travelling&&scope===testSeries&&$('[data-section=series] .selected').dataset.scope===scope");
                await Script("travel(1)");
                await Wait("!travelling&&scope==='all'");
                await Script("restorePlace({...place(),scope:'s:已移除的测试系列'})");
                await Wait("scope==='all'&&!rendering");
            }
            await Script("const a=$('[data-section=authors] .navItem');a.scrollIntoView({block:'center'});window.firstAuthor=a.dataset.scope");
            await NavMouse("mousePressed","$('.categoryRows button')");
            await NavMouse("mouseReleased","$('.categoryRows button')");
            await Wait("scope===firstAuthor&&matching().length>0&&matching().every(t=>authorKey(t)===scope)");
            await Script("choose('all');$('[data-sort-category=authors]').click()");
            await Wait("$('#sort-authors').matches(':popover-open')&&document.activeElement.dataset.navOrder==='most'");
            await CaptureUI("author-sort");
            await NavMouse("mousePressed","$('#sort-authors [data-nav-order=least]')");
            await NavMouse("mouseReleased","$('#sort-authors [data-nav-order=least]')");
            await Wait("data.settings.navigation.authors.sort==='least'&&+$('[data-section=authors] .categoryRows small').innerText===Math.min(...$$('[data-section=authors] .categoryRows small').map(x=>+x.innerText))");
            await Script("const sample=[{author:' A',updated:1},{author:'a',updated:7},{author:'B',updated:4},{}]; for(const [sort,want] of [['recent','a:a'],['oldest','a:b'],['most','a:a']]){const out=categoryItems('authors',sample,{sort,order:[]});if(out.length!==3||out[0].key!==want)throw Error(sort)}");
            if(await web.CoreWebView2.ExecuteScriptAsync("$$('[data-section=authors] .categoryRows button').length>1")=="true"){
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
            await Script("$('.groupNode .selected').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true}));$('[data-folder-action=rename]').click();const n=$('#groupDraft input');n.value='日常主题';n.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true}))");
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
            await Wait("!modal.open&&!$('#groupPhrasePane').hidden&&!$('#phAccept').disabled&&$('#phName').value==='收藏夹'&&$('#phText').value.includes('|'+beforeMove[1]+'|'+beforeMove[0]+'|')&&$('#phList').children.length===4");
            await Script("$('#phName').value='常用深色主题';$('#phWeight').value=1800;$('#phPosition').value=3;$('#phCode').value='abc';$('#phCode').dispatchEvent(new Event('input'));$('.phraseDetails').open=true");
            await Wait("!$('#phAccept').disabled&&$('#phText').value.startsWith('$CC(\\\"常用深色主题\\\"')");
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
                await Wait("!rendering && $('#gallery img')?.naturalWidth>0");
                var previousUrls=_thumbnails.Keys.ToArray();
                if(previousUrls.Length==0)throw new Exception("重载前缺少画廊缩略图");
                File.AppendAllText(css,"\n:root{--reload-check:yes}");
                await Wait("window.firstRender===1 && getComputedStyle(document.body).getPropertyValue('--reload-check')==='yes'");
                if(!previousUrls.Any(_thumbnails.ContainsKey))throw new Exception("样式刷新清空了画廊缩略图");
                File.AppendAllText(code,"\nwindow.nextRender=1;");
                await Wait("window.nextRender===1 && !window.firstRender && q.value && quantity.value==='7' && !busy");
                if(previousUrls.Any(_thumbnails.ContainsKey))throw new Exception("整页重载后仍保留旧缩略图");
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
            await Script("big.close()");
            await Wait("!big.open&&!$('#settings').disabled");
            _settingsButton.PerformClick();
            await Wait("!modal.open&&!settingsPane.hidden&&!aside.hidden&&$('main').hidden&&$('#sourcePanel').hidden&&settingsPane.getBoundingClientRect().left===aside.getBoundingClientRect().right&&settingsPane.getBoundingClientRect().right===innerWidth");
            await Script("$('#aboutTab').click()");
            await Wait("$('#wtmInfo p').innerText.startsWith('为清风输入法打造的主题画廊与管理工具。')&&$('#settings').getAttribute('aria-expanded')==='true'&&!canDrop()");
            await Wait("$('#wtmInfo').innerText.includes('清风输入法主题管理器') && $('#wtmInfo').innerText.includes('WindInput Theme Manager') && $('#wtmInfo').innerText.includes('WTM') && $('#wtmInfo img').naturalWidth>0 && $('.wtmLandscape svg').getBoundingClientRect().width>0 && !document.body.innerText.includes('{{WTM_')");
            await Wait("!$('#aboutPrefs #dataDir') && $('#storagePrefs #dataDir').textContent===data.settings.dataDir && !$('#dataDir').isContentEditable");
            await CaptureUI("settings");
            await Script("$('#generalTab').click();$('#creator').click();$('#workspaceTab').click()");
            await Wait("!$('#sourcePanel').hidden");
            await CaptureUI("enable");
            if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                await Wait("$('#workspacePath').value.endsWith('themes')&&$$('#workspaceRows .workspaceRow').length===5");
                await Script("$('#workspaceRows [data-role=projects] input[type=checkbox]').click()");
                await Wait("$('#workspacePath').disabled");
                await Script("$('#workspaceRows [data-role=projects] input[type=checkbox]').click()");
            }
            await Script("$('#themeTab').click()");
            await Wait("!$('#fontsReady').hidden && fontList");
            await Script("const k=Object.keys(fontList).find(k=>fontList[k].length>1);if(k){$('#uiFamily').value=k;$('#uiFamily').onchange();$('#axisList input').value='550';$('#axisList input').dispatchEvent(new Event('input'))} $('#candidateFont').value=Object.keys(fontList).find(k=>k.includes('Noto Sans SC'))||'';$('#candidateFont').onchange();$('#weight').value=560;$('#weight').dispatchEvent(new Event('input'));$('#points').value=32;$('#points').dispatchEvent(new Event('input'))");
            await CaptureUI("fonts");
            await Script("$('#generalTab').click()");
            if(await web.CoreWebView2.ExecuteScriptAsync("Boolean($('#workspacePath').value)")=="true") {
                await Script("$('#saveOptions').click()");
                await Wait("settingsPane.hidden&&!aside.hidden&&aside.offsetWidth===222&&creator&&$('#allPhotos')&&!busy&&!rendering&&collection?.images");
                await Wait("$('#toast').hidden");
                await Wait("data.settings.font.points===32 && data.settings.font.weight===560 && data.settings.sidebar.width===222");
                await Wait("byId.get(selected)?.project ? $$('#versions small')[0].textContent==='安装版' && !/留存包|查看包版本/.test($('#links').textContent) : $('#engineering').hidden");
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
                await Script("window.prevMenuOrder=data.settings.mainOrder.join();window.prevScan=lastScan;refresh()");
                await Wait("!busy&&!rendering&&lastScan>prevScan");
                await Script(@"if(menuKeys()!==menuChanged||data.settings.mainOrder.filter(k=>k!=='shelf'||hasShelf(data.items)).join()!==menuChanged)
                    throw Error(JSON.stringify([menuChanged,prevMenuOrder,menuKeys(),data.settings.mainOrder,draftMainOrder,$('#toast').textContent]))");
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
                await Script("choose(authorKey(pair[0]));if(future.length)throw Error('Old forward branch');choose('all')");
                await Script("window.editable=data.items.find(t=>t.project?.editable);if(editable)details(editable)");
                if(await web.CoreWebView2.ExecuteScriptAsync("Boolean(editable)")=="true"){
                    await Wait("!$('#copyHeading').hidden&&collection?.images");
                    if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                        await Script("$('#strip .photo').scrollIntoView({block:'center'})");
                        await TestPhotoDrag("$('#strip .photo')");
                        await Wait("albumView.hidden");
                    }
                    await Script("$('#metaEdit').click()");
                    await Wait("!metaEditor.hidden&&descriptionField.value===editable.description");
                    await Wait("otherWindowDrafts().length===0");
                    await CaptureUI("metadata");
                    await Script("descriptionField.value='窗口草稿';descriptionField.oninput();details(pair.find(t=>t.id!==editable.id))");
                    await Wait("otherWindowDrafts().length===1&&selected!==editable.id");
                    Close();
                    await Wait("$('#exitPending').textContent.includes('1 款作品')&&$('main').inert&&document.activeElement===$('#exitStay')");
                    await Script("$('#exitStay').click();sideButton(3)");
                    await Wait("selected===editable.id&&!metaEditor.hidden&&descriptionField.value==='窗口草稿'");
                    if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1"){
                        await Wait("$$('.tlItem').length===2&&$('.tlHead time').textContent==='2026-12-12'&&$('.tlItem p').textContent==='选中项改用浅青色。'&&$('#fullLog')&&!$('#links').textContent.includes('版本记录')");
                        await Script("$('#timelineBox').scrollIntoView({block:'nearest'})");
                        await CaptureUI("timeline");
                        await Wait("editable.description==='临时工程描述'&&editable.project.path==='themes/sample'&&data.settings.workspace.endsWith('fixture')");
                        await Script("tagsField.value='测试、已修改';tagsField.oninput();$('#metaSave').click()");
                        await Wait("!busy&&metaEditor.hidden&&byId.get(editable.id).description==='窗口草稿'&&$('#paneTags').textContent.includes('已修改')&&otherWindowDrafts().length===0");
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
                if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1")await CheckPhotoFiles();
                await CheckSearch("photoQuery","photos","示意");
                await Wait("$('#canvas img').naturalWidth>0&&data.settings.searchHistory.room[0]==='霜'");
                if(Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1")await CheckFolderTree();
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
                        await Script(@"applyUiTheme('green');
                            window.sourceButton=()=>treeBox.querySelector('[data-dir=source] .srcName');
                            window.beforeToggle=$('#canvas img');window.historyDepth=past.length;
                            sourceButton().focus();sourceButton().click()");
                        await Wait(@"sourceButton().getAttribute('aria-expanded')==='false'&&!$('[data-color]')&&
                            folderPath==='source'&&document.activeElement===sourceButton()&&$('#canvas img')===beforeToggle");
                        // 原生按钮的回车激活需要字符事件，单独 rawKeyDown 仅触发按键监听。
                        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                            serializer.Serialize(new {type="keyDown",key="Enter",windowsVirtualKeyCode=13,text="\r"}));
                        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                            serializer.Serialize(new {type="keyUp",key="Enter",windowsVirtualKeyCode=13}));
                        await Wait(@"sourceButton().getAttribute('aria-expanded')==='true'&&$('[data-color]')&&past.length===historyDepth");
                        await Script("$('[data-color] .srcExpand').click()");
                        await Wait(@"['themes','source/sample','source/sample/图稿'].map(path=>
                          getComputedStyle(treeBox.querySelector('[data-dir=""'+path+'""] .srcName .truncate')))
                          .every((style,i,all)=>!i || (parseFloat(style.fontSize)<parseFloat(all[i-1].fontSize)
                            && style.color!==all[i-1].color))");
                        await Wait(@"treeBox.querySelector('[data-dir=source] .srcExpand').offsetWidth>0&&
                          treeBox.querySelector('[data-dir=source] .srcName svg').getBoundingClientRect().left <
                          treeBox.querySelector('[data-dir*=sample] .srcName svg').getBoundingClientRect().left");
                        await CaptureUI("folders-min");
                        await Script(@"withoutTravel(()=>{
                            const child=()=>treeBox.querySelector('[data-color] .srcName');
                            child().click();
                            if(folderPath!=='source/sample'||expandedDirs.has(folderPath)||getComputedStyle(child()).fontWeight!==getComputedStyle(document.body).fontWeight)
                                throw Error('点击已展开的子目录应选中并收起，名称保持常规字重');
                            photoQuery.value='示意';photoQuery.oninput();
                            const img=$('#canvas img');
                            child().click();child().click();
                            if($('#canvas img')!==img||photoQuery.value!=='示意'||expandedDirs.has(folderPath))
                                throw Error('收放目录打断了看图');
                            sourceButton().click();
                            if(folderPath!=='source'||expandedDirs.has('source'))throw Error('未收起上级目录');
                            sourceButton().click();
                        })");
                        await Wait("activePhoto?.id===imageId&&$('#canvas img').naturalWidth>0");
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
            await CaptureSettings("small");
            await Wait("$('#prefScroll').scrollHeight<=$('#prefScroll').clientHeight");
            await Script("$('#exitSettings').click();styleText(document.documentElement,{ui:'',size:18,axes:{}});resizeSide(156);$('#settings').click();$('#creator').click()");
            await Wait("!settingsPane.hidden&&!modal.open&&$('#prefScroll').scrollWidth<=$('#prefScroll').clientWidth&&$('main').hidden&&settingsPane.offsetWidth+aside.offsetWidth===innerWidth");
            await CaptureUI("large-settings");
            await Wait("$('#pickApp').getBoundingClientRect().bottom<=$('#prefScroll').getBoundingClientRect().bottom");
            await Wait("$('#planNotices').offsetWidth>0&&['.noticeSetting','.commonPrefs','#generalPrefs'].every(s=>$(s).scrollWidth<=$(s).clientWidth+1)");
            foreach(string page in new[]{"general","workspace","about"}){
                await Script("$('#"+page+"Tab').click()");
                await CaptureSettings("large-"+page);
            }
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
            await Script("document.querySelector('#filters.folded #toggleTags')?.click()");
            await Script("$('#compact').click();$('#filters button').click();$('.filter[data-tag=浅色] svg').dispatchEvent(new MouseEvent('click',{bubbles:true}));$('.filter[data-tag=图片]').focus();$('.filter[data-tag=图片]').click()");
            await Wait("tags.size===2&&$$('.filter[aria-pressed=true]').length===2&&document.activeElement.dataset.tag==='图片'&&matching().every(t=>t.tags.includes('浅色')&&t.tags.includes('图片'))&&!rendering");
            await CaptureUI("filters");
            await Script("$('#filters button').click()");
            await Wait("!tags.size&&$('#filters button').getAttribute('aria-pressed')==='true'");
            await Script("choose('all');$('.filter[data-tag=动态]').click();$('#names').click();$('#allNames').click();window.dynamicKeys=matching().map(t=>t.id);$('#batchGroup').click()");
            await Wait("dynamicKeys.length>0&&modal.open&&picks.size===dynamicKeys.length&&dynamicKeys.every(k=>byId.get(k).tags.includes('动态'))");
            await Script("$('#batchTarget').value='new';$('#batchTarget').onchange();$('#batchName').value='动态精选';$('#batchName').oninput()");
            await CaptureUI("dynamic-group");
            await Script("$('#joinGroup').click()");
            await Wait("!busy&&!modal.open&&!picks.size&&JSON.stringify(data.groups.at(-1).members)===JSON.stringify(dynamicKeys)");
            await Script("$('#allNames').click();$('#batchGroup').click();$('#batchTarget').value=data.groups.at(-1).id;$('#batchTarget').onchange()");
            await Wait("$('#joinGroup').disabled&&$('#groupSummary').textContent.includes('跳过')");
            await Script("$('#cancel').click()");
            await Script("$('#filters button').click();window.otherKey=matching().find(t=>!t.tags.includes('动态')).id;$$('.nameRow input').find(el=>el.dataset.key===otherKey).click();$('.filter[data-tag=动态]').click();$('#batchGroup').click()");
            await Wait("!$('#includeOutside').checked&&$('#groupSummary').textContent.includes(dynamicKeys.length+' 款')");
            await Script("$('#batchTarget').value=data.groups[0].id;$('#batchTarget').onchange();$('#joinGroup').click()");
            await Wait("!busy&&!modal.open&&picks.size===1&&picks.has(otherKey)&&dynamicKeys.every(key=>data.groups[0].members.includes(key))");
#endif
            TestSuccess();
        } catch(Exception err) {TestFailure(err.ToString());}
    }
}
