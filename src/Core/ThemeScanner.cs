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
        PinyinIndex pinyin, string engine, bool planOnly, LibraryScanCache? cache = null)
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
            var item = DescribeItem(row, root, pinyin, engine, planOnly: planOnly, cache: cache);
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

    private sealed record ProjectSource(string Name, ProjectInfo Info);

    internal static Dictionary<string, ProjectInfo> ReadProjects(Workspace layout, LibraryScanCache? cache = null)
    {
        var projects = new Dictionary<string, ProjectInfo>(StringComparer.Ordinal);
        foreach (var role in new[] { "archive", "projects" })
        {
            foreach (var (folder, files, children) in layout.Walk(role))
            {
                if (!files.Any(f => string.Equals(f, "theme.toml", StringComparison.OrdinalIgnoreCase))) continue;
                var tomlPath = Path.Combine(folder, "theme.toml");
                try
                {
                    if (!PathUtil.IsDirectPath(tomlPath)) continue;
                    var relative = layout.Relative(folder);
                    var source = cache?.Identify(tomlPath, (role, relative));
                    if (cache?.Previous<ProjectSource>(source) is { } known)
                    {
                        projects[known.Name] = known.Info;
                        cache.Keep(source, known);
                        children.Clear();
                        continue;
                    }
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
                    projects[key!] = new ProjectInfo(relative, version)
                    {
                        Editable = role == "projects",
                        TomlCreated = CreatedMs(tomlPath),
                        TomlModified = PathUtil.MtimeMs(tomlPath),
                        Shelved = role == "archive",
                        Description = Field("description"),
                        Terms = readable ? ProjectMeta.Terms(meta!) : null,
                        Tags = Field("tags")
                    };
                    cache?.Keep(source, new ProjectSource(key!, projects[key!]));
                    children.Clear();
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

    private static byte[]? AppendSource(IncrementalHash sha, string place, bool package, out long modifiedMs)
    {
        if (package)
        {
            modifiedMs = PathUtil.MtimeMs(place);
            // Copying a package can preserve its timestamp and byte count.
            sha.AppendData(PathUtil.Sha256File(place));
            return null;
        }

        var toml = Path.Combine(place, "theme.toml");
        var raw = File.ReadAllBytes(toml);
        modifiedMs = PathUtil.MtimeMs(toml);
        sha.AppendData(raw);
        return raw;
    }

    private readonly record struct Asset(string Relative, long Size, DateTime Written);
    private sealed record CachedTheme(ThemeItem Item, Asset[] Assets);

    private static IEnumerable<Asset> Assets(string place)
    {
        var assetsDir = Path.Combine(place, "assets");
        if (!Directory.Exists(assetsDir)) yield break;
        var folders = new Stack<DirectoryInfo>();
        folders.Push(new DirectoryInfo(assetsDir));
        while (folders.Count > 0)
        {
            var folder = folders.Pop();
            if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            foreach (var info in folder.EnumerateFileSystemInfos().OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (info is DirectoryInfo sub)
                {
                    // The parent listing can still carry the old timestamp after a child was added.
                    sub.Refresh();
                    folders.Push(sub);
                }
                var relative = info.FullName.Substring(assetsDir.Length);
                var size = info is FileInfo file ? file.Length : 0;
                yield return new Asset(relative, size, info.LastWriteTimeUtc);
            }
        }
    }

    private static void AppendAssets(IncrementalHash sha, IEnumerable<Asset> assets, ref long modifiedMs)
    {
        foreach (var asset in assets)
        {
            sha.AppendData(Encoding.UTF8.GetBytes($"{asset.Relative}:{asset.Size}:{asset.Written.Ticks}"));
            modifiedMs = Math.Max(modifiedMs, new DateTimeOffset(asset.Written).ToUnixTimeMilliseconds());
        }
    }

    // The renderer can run long after the library was scanned. Only commit
    // frames if the indexed source still has the revision used for the key.
    internal sealed record ProjectPreview(string Path, string Key, string Version, string Engine, string Revision)
    {
        internal void Verify()
        {
            bool package = File.Exists(Path);
            if (!PathUtil.IsDirectPath(package ? Path : System.IO.Path.Combine(Path, "theme.toml")))
                throw new InvalidDataException("主题路径已变化，请刷新主题库。");
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes(Engine + Key + Version));
            if (AppendSource(sha, Path, package, out var modifiedMs) != null) AppendAssets(sha, Assets(Path), ref modifiedMs);
            if (PathUtil.ToHex(sha.GetHashAndReset()).Substring(0, 24) != Revision)
                throw new InvalidOperationException("主题文件已变化，请刷新主题库后重试。");
        }
    }

    internal static ThemeItem DescribeItem(
        Row row,
        string root,
        PinyinIndex pinyin,
        string engine,
        string? folder = null,
        Row? metadata = null, bool planOnly = false, LibraryScanCache? cache = null)
    {
        var key = row["name"]?.ToString() ?? "";
        var label = row.TryGetValue("display_name", out var dn) && dn is string dns && dns.Length > 0 ? dns : key;
        var builtin = row.TryGetValue("builtin", out var bi) && bi is true;
        var rowVersion = row.TryGetValue("version", out var rv) ? rv?.ToString() ?? "" : "";
        var rowAuthor = row.TryGetValue("author", out var ra) ? ra?.ToString() : null;
        long sizeBytes = !planOnly && row.TryGetValue("size_bytes", out var sb) && sb != null ? Convert.ToInt64(sb) : 0L;
        LibraryScanCache.Source? source = null;
        Asset[]? assets = null;

        Row config = new(StringComparer.Ordinal);
        long modifiedMs = 0, created = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes(engine + key + rowVersion));
        try
        {
            var place = folder ?? InstalledPath(root, key);
            bool package = folder != null && File.Exists(place);
            if (cache != null && !planOnly)
            {
                source = cache.Identify(package ? place : Path.Combine(place, "theme.toml"),
                    (engine, key, rowVersion, label, builtin, rowAuthor, sizeBytes, folder == null));
                if (cache.Previous<CachedTheme>(source) is { } known)
                {
                    try { assets = package ? [] : Assets(place).ToArray(); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { source = null; }
                    if (assets != null && known.Assets.SequenceEqual(assets))
                    {
                        cache.Keep(source, known);
                        return known.Item;
                    }
                }
            }
            var raw = AppendSource(sha, place, package, out modifiedMs);
            if (raw != null)
            {
                if (!planOnly) created = CreatedMs(Path.Combine(place, "theme.toml"));
                config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(raw));
                if (source != null) assets ??= Assets(place).ToArray();
                if (!planOnly) AppendAssets(sha, assets ?? Assets(place), ref modifiedMs);
            }
        }
        catch { source = null; }

        var sourceMeta = TomlMini.GetTable(config, "meta") ?? metadata;
        var meta = sourceMeta ?? new Row(StringComparer.Ordinal);
        var author = rowAuthor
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

        var description = meta.TryGetValue("description", out var md) && md != null ? md.ToString() ?? "" : "";
        var revision = PathUtil.ToHex(sha.GetHashAndReset()).Substring(0, 24);

        var result = item with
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
        if (source != null) cache!.Keep(source, new CachedTheme(result, assets ?? []));
        return result;
    }
}
