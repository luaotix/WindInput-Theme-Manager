using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

internal static class ReleaseCheck
{
    private static readonly Regex TagVersionRegex = new(@"^v?(\d+\.\d+\.\d+)$", RegexOptions.Compiled);
    private static readonly Regex LocalVersionRegex = new(@"^(\d+\.\d+\.\d+)(-preview)?$", RegexOptions.Compiled);

    internal static Row Fetch(string current)
    {
        var req = (HttpWebRequest)WebRequest.Create($"https://api.github.com/repos/{Manager.Repository}/releases/latest");
        req.UserAgent = "WindInput-Theme-Manager";
        req.AllowAutoRedirect = false;
        req.KeepAlive = false;
        req.Accept = "application/vnd.github+json";
        req.Timeout = 8000;
        req.ReadWriteTimeout = 8000;

        using var resp = req.GetResponse();
        if (((HttpWebResponse)resp).StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException("版本检查未返回正式发布信息。");
        using var stream = resp.GetResponseStream() ?? throw new InvalidOperationException("无效的发布信息");
        var buf = new byte[512 * 1024];
        int total = 0, read;
        while (total < buf.Length && (read = stream.Read(buf, total, buf.Length - total)) > 0)
            total += read;

        var release = Json.AsDict(Json.Deserialize(Encoding.UTF8.GetString(buf, 0, total)));
        return Describe(current, release);
    }

    internal static Row Describe(string current, Row? release)
    {
        if (release == null || Json.GetBool(release, "draft") == true || Json.GetBool(release, "prerelease") == true)
            throw new InvalidDataException("无效的发布信息");

        var tagMatch = TagVersionRegex.Match(Json.GetString(release, "tag_name") ?? "");
        var localMatch = LocalVersionRegex.Match(current);
        if (!tagMatch.Success || !localMatch.Success)
            throw new InvalidDataException("无法识别版本号");

        var remote = tagMatch.Groups[1].Value;
        var rNums = remote.Split('.').Select(int.Parse).ToArray();
        var lNums = localMatch.Groups[1].Value.Split('.').Select(int.Parse).ToArray();
        bool newer = Works.CompareVersionNumbers(rNums, lNums) > 0;
        bool isPreview = localMatch.Groups[2].Success;
        var state = newer ? "new" : (isPreview && remote == localMatch.Groups[1].Value) ? "stable" : "current";
        var body = (Json.GetString(release, "body") ?? "").Trim();
        if (body.Length > 4000) body = body.Substring(0, 4000);
        return new Row(StringComparer.Ordinal)
        {
            ["version"] = remote,
            ["state"] = state,
            ["notes"] = body
        };
    }
}
