using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Wtm.Core;

// Network locations are resolved from the confirmed catalog entry, never from page arguments.
internal sealed class MarketDownload
{
    private const int MiB = 1024 * 1024;
    internal delegate void Transfer(Uri uri, Stream destination, long limit);
    private readonly Transfer _get;
    internal MarketDownload(Transfer? get = null) => _get = get ?? Get;

    private static void Get(Uri uri, Stream destination, long limit)
    {
        var request = (HttpWebRequest)WebRequest.Create(uri);
        request.UserAgent = "WindInput-Theme-Manager";
        request.AllowAutoRedirect = false;
        request.Timeout = request.ReadWriteTimeout = 15000;
        var clock = Stopwatch.StartNew();
        using var response = (HttpWebResponse)request.GetResponse();
        if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit)
            throw new InvalidDataException("市场返回的文件或大小异常，请重新检查更新。");
        using var input = response.GetResponseStream() ?? throw new InvalidDataException("市场未返回文件。");
        var buf = new byte[65536];
        for (int n; (n=input.Read(buf,0,buf.Length)) > 0;)
        {
            if (clock.Elapsed.TotalSeconds > 120) throw new TimeoutException("主题下载超时。");
            if (destination.Position+n > limit) throw new InvalidDataException("市场文件超出预期大小。");
            destination.Write(buf,0,n);
        }
    }

    internal string Install(MarketCatalog.Entry entry, Func<string,string> install)
    {
        var temp = Path.Combine(Path.GetTempPath(), "wtm-market-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try { return Prepare(entry,temp,install); }
        catch (WebException ex)
        {
            ex.Response?.Dispose();
            throw new IOException("主题下载失败，请检查网络或重新检查更新。",ex);
        }
        finally
        {
            try
            {
                File.Delete(Path.Combine(temp,"install.wtheme"));
                File.Delete(Path.Combine(temp,"theme.toml"));
                Directory.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.WriteLine(ex.Message); }
        }
    }

    private string Prepare(MarketCatalog.Entry entry, string temp, Func<string,string> install)
    {
        if (!Regex.IsMatch(entry.Id,@"\A[A-Za-z0-9_-]{1,100}\z"))
            throw new InvalidDataException("无效的市场条目编号。");
        using var info = new MemoryStream();
        _get(new Uri("https://api.windinput.com/v1/market/items/"+entry.Id),info,2*MiB);
        var item = Json.AsDict(Json.Deserialize(new UTF8Encoding(false,true).GetString(info.ToArray())));
        if (item == null || Json.GetString(item,"id") != entry.Id || Json.GetString(item,"kind") != "theme"
            || Json.GetString(item,"title") != entry.Name || Json.GetString(item,"status") != "published"
            || !item.TryGetValue("version",out var raw) || Json.AsDict(raw) is not { } release
            || Json.GetString(release,"version") != entry.Version || !release.TryGetValue("files",out var files))
            throw new InvalidDataException("市场条目或版本已变化，请重新检查更新。");

        var main = Json.AsArray(files)?.Select(Json.AsDict).Where(x=>Json.GetString(x,"role")=="main").ToArray();
        if (main?.Length != 1) throw new InvalidDataException("无法确定市场主文件。");
        var sha = Json.GetString(main[0],"sha256") ?? "";
        var size = Json.GetLong(main[0],"size") ?? 0;
        var url = Json.GetString(main[0],"url");
        if (!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host != "res.windinput.com" || !uri.IsDefaultPort || uri.UserInfo.Length!=0 ||
            !uri.AbsolutePath.StartsWith("/theme/"+entry.Id+"/",StringComparison.Ordinal) ||
            !Regex.IsMatch(sha,@"\A[0-9a-fA-F]{64}\z"))
            throw new InvalidDataException("市场下载地址或校验值无效。");
        var single = uri.AbsolutePath.EndsWith(".toml",StringComparison.OrdinalIgnoreCase);
        if (!single && !uri.AbsolutePath.EndsWith(".wtheme",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("仅支持 .wtheme 或 .toml 主题。");
        if (size<=0 || size>(single?4:66)*MiB || (entry.Bytes>0 && entry.Bytes!=size))
            throw new InvalidDataException("主题文件大小异常或已变化，请重新检查更新。");

        var package = Path.Combine(temp,"install.wtheme");
        var file = single ? Path.Combine(temp,"theme.toml") : package;
        using (var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            _get(uri,output,size);
        using var locked = File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if (locked.Length!=size || !PathUtil.ToHex(PathUtil.Sha256Stream(locked)).Equals(sha,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("下载文件不完整或 SHA-256 校验失败，未安装。");
        if (single) ThemeActions.BuildProject(temp,package);
        // Hold the verified file open through installation, including locally wrapped TOML.
        using var generated = single ? File.OpenRead(package) : null;
        ThemeActions.VerifyZipIntegrity(generated ?? locked, 200, 64L*MiB);
        if (ThemeActions.PackageMeta(package) != (entry.Name,entry.Version))
            throw new InvalidDataException("主题包内的名称或版本与市场不符，未安装。");
        return install(package);
    }
}
