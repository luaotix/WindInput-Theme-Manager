using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public static partial class Works
{
    private static readonly Regex LogDate = new(@"(?<!\d)\d{4}(?:\s*年\s*\d{1,2}\s*月\s*\d{1,2}\s*日|-\d{1,2}-\d{1,2}(?!\d))", RegexOptions.Compiled);
    private static readonly Regex LogVersion = new(@"(?<![\d.])[vV]?(\d+\.\d+(?:\.\d+)?)(?![\d.])", RegexOptions.Compiled);
    private static readonly Regex LogChecksum = new(@"SHA[- ]?\d+|MD5|[a-f\d]{32,}|校验值", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LogSkipPrefix = new(@"^(?:正式包|候选包|预览图|工作配置|下载链接|逐文件核对)", RegexOptions.Compiled);
    private static readonly Regex HeadingSplit = new(@"^##[ \t]+(.+)$", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex MdLink = new(@"!?\[([^\]]*)\]\([^)]+\)", RegexOptions.Compiled);
    private static readonly Regex ListPrefix = new(@"^(?:[-+*]|\d+[.)])\s+", RegexOptions.Compiled);
    private static readonly Regex SentenceSplit = new(@"(?<=[。！？])", RegexOptions.Compiled);
    private static readonly Regex SepCollapse = new(@"[·—-]\s*[·—-]", RegexOptions.Compiled);

    public static string ChangeSummary(string body)
    {
        foreach (var raw in body.Split(['\r', '\n']))
        {
            var line = raw.Trim();
            if (line.Contains("原路径缺件") || line.Contains("原件缺失")) continue;
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)
                || line.StartsWith("|", StringComparison.Ordinal)
                || line.StartsWith("```", StringComparison.Ordinal)
                || line.StartsWith("![", StringComparison.Ordinal))
                continue;
            line = MdLink.Replace(line, "$1");
            line = ListPrefix.Replace(line, "").Replace("`", "").Replace("**", "");
            foreach (var part in SentenceSplit.Split(line))
            {
                var s = part.Trim(' ', '\t', '·', ':', '：', '，', ',');
                if (s.Length == 0 || LogChecksum.IsMatch(s) || LogSkipPrefix.IsMatch(s)) continue;
                return ShortSummary(s);
            }
        }
        return "";
    }

    private static string ShortSummary(string s)
    {
        if (s.Length <= 90) return s;
        int limit = 90 - "……".Length;
        int cut = -1;
        foreach (var mark in new[] { '，', '；', '、', ' ' })
        {
            int idx = s.LastIndexOf(mark, limit, limit - 45 + 1);
            if (idx > cut) cut = idx;
        }
        if (cut < 0) cut = limit;
        if (char.IsHighSurrogate(s[cut - 1])) cut--;
        return s.Substring(0, cut).TrimEnd().TrimEnd('…') + "……";
    }

    public static List<Row> ParseChangelog(string path, int limit = 4)
        => ParseChangelog(path, limit, out _);

    internal static List<Row> ParseChangelog(string path, int limit, out string firstDraft)
    {
        firstDraft = "";
        var text = PathUtil.ReadUtf8Lenient(path);
        var parts = HeadingSplit.Split(text);
        var entries = new List<Row>();
        for (int i = 1; i + 1 < parts.Length; i += 2)
        {
            var title = parts[i].Trim();
            var body = parts[i + 1];
            var date = TakeLogDate(ref title, ref body);
            var vMatch = LogVersion.Match(title);
            var version = vMatch.Success ? vMatch.Groups[1].Value : "";
            if (version == "0.0.1" && vMatch.Index == 0 && date.Length > 0 &&
                DateTime.TryParseExact(date, ["yyyy-M-d", "yyyy年M月d日"], System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var day))
            {
                var candidate = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                if (firstDraft.Length == 0 || string.CompareOrdinal(candidate, firstDraft) < 0) firstDraft = candidate;
            }
            // The first draft date may appear after all visible entries.
            if (entries.Count >= limit) continue;
            if (vMatch.Success) title = title.Remove(vMatch.Index, vMatch.Length);
            title = SepCollapse.Replace(title, "·").Trim(' ', '\t', '·', '—', '-', ':', '：');
            entries.Add(new Row(StringComparer.Ordinal)
            {
                ["version"] = version,
                ["title"] = title,
                ["date"] = date,
                ["summary"] = ChangeSummary(body)
            });
        }
        return entries;
    }

    private static string TakeLogDate(ref string title, ref string body)
    {
        var dateMatch = LogDate.Match(title);
        if (dateMatch.Success)
        {
            title = title.Remove(dateMatch.Index, dateMatch.Length);
        }
        else
        {
            var first = body.TrimStart(' ', '\t', '\r', '\n', '-', '*');
            dateMatch = LogDate.Match(first);
            if (dateMatch.Success && dateMatch.Index == 0)
                body = first.Substring(dateMatch.Length).TrimStart(' ', '。', '·', '-', ':', '：', '，', ',');
            else
                dateMatch = Match.Empty;
        }
        return dateMatch.Success ? Regex.Replace(dateMatch.Value, @"\s+", "") : "";
    }
}
