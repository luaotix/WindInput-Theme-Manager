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
    async void RunTest(double scale) {
        try {
            ClientSize = new Size((int)(1340*scale),(int)(835*scale));
            await Wait("data.current && !busy && gallery.children.length && !rendering && $('#nativeImage img').naturalWidth>0");
            await Wait("preview&&!creator&&!$('#allPhotos')&&$('#worksPanel').hidden&&stage.hidden&&data.items.every(t=>t.installed&&!t.project)");
            await CaptureUI("browser");
            await Script("$('#hidePane').click();const el=$$('#gallery article').find(e=>e.dataset.key!==data.current);el.click();el.dispatchEvent(new MouseEvent('click',{bubbles:true,detail:2}))");
            await Wait("!pane.hidden && !big.open && !$('#useTheme').disabled && data.current!==selected");
            await Script("$('#collapseNav').click();$('#grid').click()");
            await Wait("aside.offsetWidth===60 && !rendering && $('.gridInfo').offsetHeight>0");
            await CaptureUI("rail");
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
            await Script("$('#magnify').click();$('#stageNext').click();$('#stageQuantity').value='8';$('#stageQuantity').dispatchEvent(new Event('change'))");
            await Wait("big.open && $('#large img').naturalWidth>0 && quantity.value==='8'");
            await Wait("$('#stageDesc').textContent===byId.get(selected).description && $('#stageTags').children.length===byId.get(selected).tags.length");
            await CaptureUI("big");
            await Script("big.close();$('#settings').click()");
            await Wait("modal.open && $('#sourcePanel').hidden");
            await Wait("$('#wtmInfo').innerText.includes('清风输入法主题管理器') && $('#wtmInfo').innerText.includes('WindInput Theme Manager') && $('#wtmInfo').innerText.includes('WTM') && $('#wtmInfo img').naturalWidth>0 && !document.body.innerText.includes('{{WTM_')");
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
                await Wait("!modal.open&&creator&&$('#allPhotos')&&!busy&&!rendering&&collection?.images");
                await Wait("$('#toast').hidden");
                await Wait("data.settings.font.points===32 && data.settings.font.weight===560 && data.settings.sidebar.width===222");
                await CaptureUI("creator");
                await Script("$('#allPhotos').click()");
                await Wait("!albumView.hidden && !busy && overview?.length && wall.querySelector('img')?.naturalWidth>0");
                await CaptureUI("collection");
                await Script("leaveAlbum();$('#settings').click();$('#reader').click();$('#saveOptions').click()");
                await Wait("!creator&&!busy&&!modal.open&&!collection&&stage.hidden&&!$('#allPhotos') && $('#nativeImage img').naturalWidth>0");
            } else await Script("modal.close()");
            MinimumSize = Size.Empty;
            ClientSize = new Size((int)(850*scale),(int)(590*scale));
            await Wait("!rendering&&$('#nativeImage img').naturalWidth>0");
            await Wait("$('#toast').hidden");
            await CaptureUI("small");
            await Script("$('#settings').click();$('#creator').click()");
            await CaptureUI("small-settings");
            await Script("modal.close();styleText(document.documentElement,{ui:'',size:18,axes:{}});resizeSide(156)");
            await Wait("$('#paneActions').scrollWidth<=$('#paneActions').clientWidth && $('.brand>div').scrollWidth<=$('.brand>div').clientWidth");
            await CaptureUI("large-ui");
            File.WriteAllText(Path.Combine(output,"ui-result.txt"),"PASS");
            Close();
        } catch(Exception err) {TestFailure(err.ToString());}
    }
}
