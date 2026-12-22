// 仅链接进隔离的首页截图构建。复用窗口测试的只读清风连接和临时资料库。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Wtm.Core;

partial class MainWindow
{
    private static string GalleryOption(string name) =>
        Environment.GetEnvironmentVariable("WTM_GALLERY_" + name)
        ?? throw new InvalidOperationException("请通过 packaging/export-gallery.ps1 启动截图。");

    private static (List<Dictionary<string,object?>> Items, string Current) GallerySamples(
        List<Dictionary<string,object?>> items)
    {
        var names = new HashSet<string>(File.ReadAllLines(GalleryOption("SAMPLES")), StringComparer.Ordinal);
        var current = GalleryOption("CURRENT");
        items.RemoveAll(row => row["builtin"] is not true && !names.Contains((string)row["id"]!));
        foreach (var id in new[]{current, GalleryOption("DETAIL")})
            if (!items.Any(t => Equals(t["id"], id)))
                throw new InvalidOperationException($"找不到截图主题「{id}」，请检查清风安装列表和样本目录。");
        return (items, current);
    }

    // WebView2 只含工作区。让同一个 WinForms 窗口绘制原生标题栏和齿轮，
    // 作为页面最上面的一行参与配色切换，无需读取屏幕或让窗口获得焦点。
    private string GalleryTitle(string palette)
    {
        _windowTheme = palette;
        using var surface = new Bitmap(ClientSize.Width, Padding.Top);
        using var g = Graphics.FromImage(surface);
        OnPaint(new PaintEventArgs(g, new Rectangle(Point.Empty, surface.Size)));
        g.TranslateTransform(_settingsButton.Left, _settingsButton.Top);
        g.SetClip(_settingsButton.ClientRectangle);
        PaintSettingsButton(null, new PaintEventArgs(g, _settingsButton.ClientRectangle));
        using var buf = new MemoryStream();
        surface.Save(buf, System.Drawing.Imaging.ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(buf.ToArray());
    }

    private async Task CaptureReadmeGallery()
    {
        const int width = 1400, height = 883, scale = 2;
        const string full = "return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1}";
        ClientSize = new Size(width * scale, height * scale);
        await Wait("data.current && !busy && !rendering && gallery.children.length && captionType");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
            Json.Serialize(new {width, height, deviceScaleFactor = scale, mobile = false}));
        _frameDpi = 96 * scale;
        Padding = new Padding(0, Dip(34), 0, 0);
        PlaceSettingsButton();
        if (!_customFrame || ClientSize.Width != width * scale)
            throw new InvalidOperationException("需要 WTM 自绘标题栏及完整窗口宽度，请检查系统高对比度和显示设置。");

        var options = Json.Serialize(new {
            detail = GalleryOption("DETAIL"), top = GalleryOption("TOP"),
            bottom = GalleryOption("BOTTOM"), line = GalleryOption("LINE")
        });
        await Script("window.cover=" + options + @";
            document.documentElement.dataset.uiTheme='nord';
            document.activeElement.blur();
            nav.scrollTop=0;
            details(byId.get(cover.detail));
            if($('#toggleTags')?.getAttribute('aria-expanded')==='true') $('#toggleTags').click();
            document.body.style.height='calc(100vh - 34px)';
            document.body.style.marginTop='34px';
            document.documentElement.style.background='var(--paper)';
            captionDpi=192; syncCaption(captionType);");
        await Wait(@"!busy && !rendering && selected===cover.detail && $('#nativeImage img')?.naturalWidth>0 &&
            document.fonts.status==='loaded' && $('#toast').hidden &&
            $$('#gallery article').filter(a=>a.getBoundingClientRect().top<innerHeight)
                .every(a=>a.querySelector('img')?.naturalWidth>0)");
        for (int i=0; i<50 && _captionMask?.Height != Padding.Top; ++i) await Task.Delay(50);
        if (_captionMask?.Height != Padding.Top) throw new InvalidOperationException("标题栏文字未就绪。");
        await Script("cover.urls=" + Json.Serialize(new[]{GalleryTitle("nord"),GalleryTitle("nord-dark")}) + @";
            cover.bar=document.createElement('div');
            cover.bar.style.cssText='position:fixed;top:0;left:0;width:100%;height:34px;background-size:100% 100%';
            document.body.append(cover.bar);
            cover.show=i=>{
                document.documentElement.dataset.uiTheme=i?'nord-dark':'nord';
                cover.bar.style.backgroundImage='url('+cover.urls[i]+')';
            };
            Promise.all(cover.urls.map(src=>{const img=new Image();img.src=src;return img.decode()}))
                .then(()=>{cover.show(0);cover.ready=true});");
        await Wait("cover.ready");
        await Script(@"const bounds=document.body.getBoundingClientRect();
            if(Math.abs(bounds.top-34)>1 || Math.abs(bounds.bottom-innerHeight)>1)
                throw Error('窗口内容与标题栏未对齐 '+JSON.stringify(bounds))");
        await CaptureRegion("light", full);

        // 保持同一布局和预览，冻结切换的两帧，沿同一直线裁出左右两侧。
        await Script(@"const {top,bottom,line}=cover;
            const style=document.createElement('style');
            style.textContent=`
              ::view-transition-group(root),::view-transition-old(root),::view-transition-new(root){
                animation:none!important;mix-blend-mode:normal!important}
              ::view-transition-image-pair(root){background:#f9fcff}
              ::view-transition-old(root){opacity:1;clip-path:polygon(0 0,calc(${top}% - ${line}px) 0,calc(${bottom}% - ${line}px) 100%,0 100%)}
              ::view-transition-new(root){opacity:1;clip-path:polygon(${top}% 0,100% 0,100% 100%,${bottom}% 100%)}
              ::view-transition-group(root){animation:galleryHold 60s linear both!important}
              @keyframes galleryHold {from {opacity:1} to {opacity:1}}`;
            document.head.append(style);
            cover.change=document.startViewTransition(()=>cover.show(1));
            cover.change.ready.then(()=>cover.split=true);
            cover.change.finished.then(()=>cover.finished=true);");
        await Wait("cover.split && !cover.finished");
        await CaptureRegion("gallery", full);
        await Script("if(cover.finished)throw Error('截图时配色切换已结束'); cover.change.skipTransition()");
        await Wait("cover.finished && document.documentElement.dataset.uiTheme==='nord-dark'");
        await CaptureRegion("dark", full);
    }
}
