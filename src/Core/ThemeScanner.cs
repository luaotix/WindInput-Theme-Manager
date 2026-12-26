using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using PinyinIndex = Wtm.Core.WindClient.PinyinIndex;

namespace Wtm.Core;

// Scanning returns the detected directory with the results. A plan or a failed
// refresh must not silently change the paths used by the open library.
internal static class ThemeScanner
{
    private static readonly Regex ListRowRegex = new(@"^\s*(\*?)\s*(.+?)\s+(内置|用户)(?:\s+(.+?))?\s*$", RegexOptions.Compiled);
    private static readonly Regex HexColorRegex = new(@"^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
    private static readonly Regex TagSplitRegex = new(@"[,，、]", RegexOptions.Compiled);

    internal static ThemeScan Scan(IEnumerable<Row> rows, string current, string dataDir, string userThemesDir,
        PinyinIndex pinyin, string engine, bool planOnly)
    {
        var items = new List<ThemeItem>();
        foreach (var row in rows)
        {
            var builtin = row.TryGetValue("builtin", out var b) && b is true;
            var key = row["name"]?.ToString() ?? "";
            var root = builtin ? Path.Combine(dataDir, "themes") : userThemesDir;
            if (row.TryGetValue("dir", out var dirObj) && dirObj is string dirStr && dirStr.Length > 0
                && string.Equals(PathUtil.FileName(dirStr), key, StringComparison.Ordinal))
            {
                root = Path.GetDirectoryName(PathUtil.TrimEndSep(dirStr)) ?? root;
                if (!builtin) userThemesDir = root;
            }
            var item = DescribeItem(row, root, pinyin, engine, planOnly: planOnly);
            items.Add(item with { Installed = true });
        }
        return new(items, current, UserThemesDir: userThemesDir);
    }

    internal static (Dictionary<string, Row> Items, string Selected) ParseList(string output)
    {
        var items = new Dictionary<string, Row>(StringComparer.Ordinal);
        var selected = new List<string>();
        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.IsNullOrWhiteSpace(rawLine)) continue;
            var match = ListRowRegex.Match(rawLine);
            if (!match.Success)
                throw new InvalidDataException("清风的主题列表格式已变化，请检查客户端版本。");
            var star = match.Groups[1].Value;
            var key = match.Groups[2].Value;
            var source = match.Groups[3].Value;
            var label = match.Groups[4].Value;
            if (items.ContainsKey(key))
                throw new InvalidDataException("清风返回了重复的主题 ID。");
            items[key] = new Row(StringComparer.Ordinal)
            {
                ["name"] = key,
                ["display_name"] = label,
                ["builtin"] = source == "内置"
            };
            if (star.Length > 0) selected.Add(key);
        }
        if (selected.Count != 1)
            throw new InvalidDataException("未能从清风在线列表确认当前主题。");
        return (items, selected[0]);
    }

    internal static string InstalledPath(string root, string key)
    {
        if (string.IsNullOrEmpty(key) || Path.GetFileName(key) != key || key is "." or ".." || key.Contains(':'))
            throw new ArgumentException("主题 ID 不能解析为单个目录名");
        var rootFull = PathUtil.TrimEndSep(root);
        var place = PathUtil.TrimEndSep(Path.Combine(rootFull, key));
        var parent = Path.GetDirectoryName(place) ?? "";
        if (!string.Equals(PathUtil.TrimEndSep(parent), rootFull, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("主题路径超出了安装目录");
        return place;
    }

    internal static (string Series, string Title) ThemeName(string label, string author)
    {
        var parts = label.Split('·').Select(p => p.Trim()).ToArray();
        if (parts.Length < 2 || parts.Any(string.IsNullOrEmpty))
            return ("", label);
        var byAuthor = string.Equals(parts[0], author.Trim(), StringComparison.OrdinalIgnoreCase);
        if (parts.Length == 2)
            return (byAuthor ? "" : parts[0], parts[1]);
        if (byAuthor)
        {
            var split3 = label.Split(['·'], 3);
            return (parts[1], split3[2].Trim());
        }
        return ("", label);
    }

    internal static Dictionary<string, ProjectInfo> ReadProjects(Workspace layout)
    {
        var projects = new Dictionary<string, ProjectInfo>(StringComparer.Ordinal);
        foreach (var role in new[] { "archive", "projects" })
        {
            var skipPrefixes = new List<string>();
            foreach (var (folder, files, _) in layout.Walk(role))
            {
                if (skipPrefixes.Any(p => PathUtil.IsRelativeTo(folder, p))) continue;
                if (!files.Any(f => string.Equals(f, "theme.toml", StringComparison.OrdinalIgnoreCase))) continue;
                var tomlPath = Path.Combine(folder, "theme.toml");
                try
                {
                    if (!PathUtil.IsDirectPath(tomlPath)) continue;
                    var raw = File.ReadAllBytes(tomlPath);
                    string text;
                    bool readable = true;
                    try { text = PathUtil.DecodeUtf8Strict(raw); }
                    catch (DecoderFallbackException)
                    {
                        // Tomlyn 拒绝 U+FFFD。仅供索引识别未损坏的名称，不将代替字符写回工程。
                        readable = false;
                        text = Encoding.UTF8.GetString(raw).Replace('\uFFFD', '\uFFFC');
                    }
                    var config = TomlMini.Parse(text);
                    var meta = TomlMini.GetTable(config, "meta");
                    var key = TomlMini.GetString(meta, "name");
                    if (string.IsNullOrWhiteSpace(key) || (!readable && key!.Contains('\uFFFC'))) continue;
                    string Field(string name)
                    {
                        var value = TomlMini.GetString(meta, name) ?? "";
                        return !readable && value.Contains('\uFFFC') ? "" : value;
                    }
                    var version = readable && meta != null && meta.TryGetValue("version", out var v)
                        ? v?.ToString() ?? "" : Field("version");
                    projects[key!] = new ProjectInfo(layout.Relative(folder), version)
                    {
                        Editable = role == "projects",
                        TomlCreated = CreatedMs(tomlPath),
                        TomlModified = PathUtil.MtimeMs(tomlPath),
                        Shelved = role == "archive",
                        Description = Field("description"),
                        Terms = readable ? ProjectMeta.Terms(meta!) : null,
                        Tags = Field("tags")
                    };
                    skipPrefixes.Add(folder);
                }
                catch { }
            }
        }
        return projects;
    }

    internal static long CreatedMs(string path)
    {
        var stamp = File.GetCreationTimeUtc(path);
        return stamp.Year > 1601 ? new DateTimeOffset(stamp).ToUnixTimeMilliseconds() : 0;
    }

    internal static ThemeItem DescribeItem(
        Row row,
        string root,
        PinyinIndex pinyin,
        string engine,
        string? folder = null,
        Row? metadata = null, bool planOnly = false)
    {
        var key = row["name"]?.ToString() ?? "";
        var label = row.TryGetValue("display_name", out var dn) && dn is string dns && dns.Length > 0 ? dns : key;
        var builtin = row.TryGetValue("builtin", out var bi) && bi is true;
        var rowVersion = row.TryGetValue("version", out var rv) ? rv?.ToString() ?? "" : "";

        Row config = new(StringComparer.Ordinal);
        long modifiedMs = 0, created = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes(engine + key + rowVersion));
        try
        {
            var place = folder ?? InstalledPath(root, key);
            if (folder != null && File.Exists(place))
            {
                modifiedMs = PathUtil.MtimeMs(place);
                sha.AppendData(Encoding.UTF8.GetBytes(PathUtil.MtimeTicks(place).ToString()));
            }
            else
            {
                var toml = Path.Combine(place, "theme.toml");
                var raw = File.ReadAllBytes(toml);
                modifiedMs = PathUtil.MtimeMs(toml);
                if (!planOnly) created = CreatedMs(toml);
                sha.AppendData(raw);
                config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(raw));
                var assetsDir = Path.Combine(place, "assets");
                if (!planOnly && Directory.Exists(assetsDir))
                {
                    foreach (var asset in Directory.EnumerateFileSystemEntries(assetsDir, "*", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var info = new FileInfo(asset);
                        long size = info.Exists ? info.Length : 0;
                        var ticks = info.LastWriteTimeUtc.Ticks;
                        sha.AppendData(Encoding.UTF8.GetBytes($"{info.Name}:{size}:{ticks}"));
                        var ms = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                        if (ms > modifiedMs) modifiedMs = ms;
                    }
                }
            }
        }
        catch { }

        var sourceMeta = TomlMini.GetTable(config, "meta") ?? metadata;
        var meta = sourceMeta ?? new Row(StringComparer.Ordinal);
        var author = (row.TryGetValue("author", out var ra) ? ra?.ToString() : null)
                     ?? (meta.TryGetValue("author", out var ma) ? ma?.ToString() : null)
                     ?? "";
        var (series, title) = ThemeName(label, author);

        var tagsList = new List<string>();
        if (meta.TryGetValue("tags", out var rawTags) && rawTags != null)
        {
            if (rawTags is string ts)
                tagsList.AddRange(TagSplitRegex.Split(ts).Select(t => t.Trim()).Where(t => t.Length > 0));
            else if (rawTags is IEnumerable<object?> seq)
                tagsList.AddRange(seq.OfType<string>().Select(t => t.Trim()).Where(t => t.Length > 0));
        }

        var item = new ThemeItem(key)
        {
            Title = title, Builtin = builtin, Author = author, Series = series, Tags = tagsList.AsReadOnly()
        };
        if (planOnly) return item;
        string color = "#ccd9e6";
        var colors = TomlMini.GetTable(config, "colors");
        if (colors != null && colors.TryGetValue("bg", out var bgVal))
        {
            var strBg = bgVal is string s ? s
                : bgVal is Row d ? TomlMini.GetString(d, "light") : null;
            if (strBg != null && HexColorRegex.IsMatch(strBg)) color = strBg;
        }

        var version = !string.IsNullOrEmpty(rowVersion)
            ? rowVersion
            : (meta.TryGetValue("version", out var mv) ? mv?.ToString() ?? "" : "");

        long sizeBytes = row.TryGetValue("size_bytes", out var sb) && sb != null ? Convert.ToInt64(sb) : 0L;
        var description = meta.TryGetValue("description", out var md) && md != null ? md.ToString() ?? "" : "";
        var revision = PathUtil.ToHex(sha.GetHashAndReset()).Substring(0, 24);

        return item with
        {
            Label = label,
            MarketName = TomlMini.GetString(meta, "name") ?? label,
            Version = version,
            Stage = builtin ? "builtin" : "other",
            Bytes = sizeBytes,
            Description = description,
            Terms = sourceMeta != null ? ProjectMeta.Terms(sourceMeta) : null,
            Background = color,
            Updated = modifiedMs,
            TomlCreated = created,
            Spelling = pinyin.Spell(label).AsReadOnly(),
            Revision = revision
        };
    }
}
