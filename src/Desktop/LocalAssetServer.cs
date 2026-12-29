using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Wtm.Core;

// All URL maps and WebView2 callbacks belong to the window thread. Only a file
// read may leave it, and the registration is rechecked when the read returns.
internal sealed class LocalAssetServer(WebView2 web)
{
    internal const string PageUrl = Works.LocalOrigin + "/index.html";
    private const string ModuleRoot = Works.LocalOrigin + "/desktop/";
    private Dictionary<string, string> _backgrounds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<byte[]>> _landscape = new(StringComparer.Ordinal);
    private byte[] _page = Array.Empty<byte>();
    private Dictionary<string, byte[]> _modules = new(StringComparer.Ordinal);
    private const string ImageHost = Works.MediaUrl;
    private const string PreviewUrlPrefix = Works.LocalOrigin + "/previews/";
    // Only immutable gallery PNGs are exposed, by per-window opaque URLs.
    // The UI thread owns both the byte budget and all WebView2 lookups.
    private readonly Dictionary<string,byte[]> _thumbnails = new(StringComparer.Ordinal);
    private readonly Queue<string> _thumbnailOrder = new();
    private long _thumbnailBytes;
    private readonly Dictionary<string, string> _photos = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _photoReads = new(3);
    private bool _closed;
    private int _pendingPhotos; // 在界面线程计数，包括仍在等待读取名额的请求。

    internal void Attach(CoreWebView2 core)
    {
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnResource;
    }

    internal void Close()
    {
        if (_closed) return;
        _closed = true;
        if (_pendingPhotos == 0) _photoReads.Dispose();
        ClearThumbnails();
        ClearPhotos();
        _page = Array.Empty<byte>();
        _modules.Clear();
        _backgrounds.Clear();
        _landscape.Clear();
    }

    internal void SetPage(byte[] html, Dictionary<string, byte[]> modules, Dictionary<string, string> backgrounds)
    {
        _page = html;
        _modules = modules;
        _backgrounds = backgrounds;
        _landscape.Clear();
    }

    internal object? RegisterThumbnail(int id, byte[] png)
    {
        const long limit = 24 * PreviewCache.MB;
        if (png.LongLength > limit) return null;
        var expired = new List<string>();
        while (_thumbnailOrder.Count > 0 && (_thumbnailOrder.Count >= 128 || _thumbnailBytes + png.Length > limit))
        {
            string old = _thumbnailOrder.Dequeue();
            _thumbnailBytes -= _thumbnails[old].Length;
            _thumbnails.Remove(old);
            expired.Add(old);
        }
        var url = PreviewUrlPrefix + Guid.NewGuid().ToString("N");
        _thumbnails.Add(url,png);
        _thumbnailOrder.Enqueue(url);
        _thumbnailBytes += png.Length;
        return new { id, data = url, expiredPreviews = expired };
    }

    internal void ClearThumbnails()
    {
        _thumbnails.Clear();
        _thumbnailOrder.Clear();
        _thumbnailBytes = 0;
    }

    internal void ClearPhotos() => _photos.Clear();

    internal void PublishPhotos(Dictionary<string, string> files)
    {
        foreach (var pair in files) _photos[ImageHost + pair.Key] = pair.Value;
    }

    private async void OnResource(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_closed) return;
        try { await ServeResource(e); }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            DenyResource(e);
        }
    }

    private void DenyResource(CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_closed || web.IsDisposed) return;
        try { e.Response = web.CoreWebView2.Environment.CreateWebResourceResponse(null, 500, "Offline", "Cache-Control: no-store"); }
        catch (Exception ex) { Trace.WriteLine(ex.Message); }
    }

    private async Task ServeResource(CoreWebView2WebResourceRequestedEventArgs e)
    {
        var env = web.CoreWebView2.Environment;
        var uri = e.Request.Uri;
        if (e.Request.Method == "GET" && e.ResourceContext == CoreWebView2WebResourceContext.Image
            && _thumbnails.TryGetValue(uri,out var thumbnail))
        {
            e.Response = env.CreateWebResourceResponse(new MemoryStream(thumbnail,writable:false),200,"OK",
                "Content-Type: image/png\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
            return;
        }
        if (e.Request.Method == "GET" && e.ResourceContext == CoreWebView2WebResourceContext.Script &&
            uri.StartsWith(ModuleRoot, StringComparison.Ordinal) && _modules.TryGetValue(uri.Substring(ModuleRoot.Length), out var module))
        {
            e.Response = env.CreateWebResourceResponse(new MemoryStream(module, writable:false), 200, "OK",
                "Content-Type: application/javascript; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
            return;
        }
        if (e.Request.Method != "GET" || (uri != PageUrl && !_backgrounds.ContainsKey(uri) && !uri.StartsWith(ImageHost, StringComparison.Ordinal)))
        {
            e.Response = env.CreateWebResourceResponse(null, 403, "Offline", "Cache-Control: no-store");
            return;
        }
        if (uri == PageUrl && e.ResourceContext == CoreWebView2WebResourceContext.Document)
        {
            e.Response = env.CreateWebResourceResponse(new MemoryStream(_page, writable:false), 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nX-DNS-Prefetch-Control: off\r\nReferrer-Policy: no-referrer");
            return;
        }
        var path = ImagePath(uri);
        if (e.ResourceContext != CoreWebView2WebResourceContext.Image || path == null)
        {
            e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store");
            return;
        }
        await ServePhoto(e, env, uri, path);
    }

    private string? ImagePath(string uri) =>
        _backgrounds.TryGetValue(uri, out var path) || _photos.TryGetValue(uri, out path) ? path : null;

    // 两张内置图只在首次使用时读取。同一页切换焦点时复用字节，不占用作品图片的读取名额。
    private async Task<byte[]?> ReadImage(string uri, string path)
    {
        if (_backgrounds.ContainsKey(uri))
        {
            if (!_landscape.TryGetValue(uri, out var load))
                // PageAssets supplies these two fixed paths. Like the scripts and brand
                // image, they can live under a junction to a portable installation.
                _landscape[uri] = load = Task.Run(() => File.ReadAllBytes(path));
            try
            {
                var bytes = await load;
                // 预览版可能已重新载入页面，旧请求只使用自己那一页的资源。
                return _landscape.TryGetValue(uri, out var active) && active == load ? bytes : null;
            }
            catch
            {
                if (_landscape.TryGetValue(uri, out var current) && current == load) _landscape.Remove(uri);
                throw;
            }
        }
        await _photoReads.WaitAsync();
        try
        {
            if (_closed || web.IsDisposed || ImagePath(uri) != path) return null;
            return await Task.Run(() => PathUtil.ReadDirectBytes(path));
        }
        finally { _photoReads.Release(); }
    }

    private async Task ServePhoto(CoreWebView2WebResourceRequestedEventArgs e,
        CoreWebView2Environment env, string uri, string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant().TrimStart('.');
        var suffix = extension switch
        {
            "jpg" => "jpeg", "svg" => "svg+xml", "ico" => "x-icon",
            "png" or "webp" or "jpeg" or "gif" or "avif" or "bmp" => extension,
            _ => null
        };
        if (suffix == null)
        {
            e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store");
            return;
        }

        // WebView2 may retain a response stream beyond the request. Give it a
        // snapshot, never an open handle to a file in the creator's workspace.
        var deferral = e.GetDeferral();
        _pendingPhotos++;
        try
        {
            byte[]? bytes = null;
            try { bytes = await ReadImage(uri, path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Trace.WriteLine(ex.Message);
            }
            if (_closed || web.IsDisposed) return;
            // Only the two versioned, bundled images are reusable. Never persist
            // personal photos, rendered themes, scripts, HTML or failed responses.
            string cache = _backgrounds.ContainsKey(uri) ? "private, max-age=86400, immutable" : "no-store";
            e.Response = bytes == null || ImagePath(uri) != path
                ? env.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store")
                : env.CreateWebResourceResponse(new MemoryStream(bytes, writable:false), 200, "OK",
                    $"Content-Type: image/{suffix}\r\nCache-Control: {cache}\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:");
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            DenyResource(e);
        }
        finally
        {
            if (--_pendingPhotos == 0 && _closed) _photoReads.Dispose();
            try { deferral.Complete(); }
            catch (Exception ex) { Trace.WriteLine(ex.Message); }
        }
    }
}
