using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Wtm.Core;

/// <summary>
/// Port of works.py. Discovers local theme projects and packages, builds albums,
/// compares source vs installed files, preserves preview images, and walks assets.
/// </summary>
public static class Works
{
    public const string LocalOrigin = "wtm-local://app";
    public const string MediaUrl = LocalOrigin + "/photos/";

    public static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".webp", ".jpg", ".jpeg", ".gif", ".avif" };

    public static readonly HashSet<string> AssetExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".webp", ".jpg", ".jpeg", ".gif", ".avif", ".svg", ".bmp", ".ico" };

    public static readonly string[] Categories = ["预览", "过程"];

    private static readonly Regex LogDate = new(@"(?<!\d)\d{4}(?:\s*年\s*\d{1,2}\s*月\s*\d{1,2}\s*日|-\d{1,2}-\d{1,2}(?!\d))", RegexOptions.Compiled);
    private static readonly Regex LogVersion = new(@"(?<![\d.])[vV]?(\d+\.\d+(?:\.\d+)?)(?![\d.])", RegexOptions.Compiled);
    private static readonly Regex LogChecksum = new(@"SHA[- ]?\d+|MD5|[a-f\d]{32,}|校验值", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LogSkipPrefix = new(@"^(?:正式包|候选包|预览图|工作配置|下载链接|逐文件核对)", RegexOptions.Compiled);
    private static readonly Regex HeadingSplit = new(@"^##[ \t]+(.+)$", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex MdLink = new(@"!?\[([^\]]*)\]\([^)]+\)", RegexOptions.Compiled);
    private static readonly Regex MdLinkPairs = new(@"\[([^\]\n]*)\]\(([^)\n]+)\)", RegexOptions.Compiled);
    private static readonly Regex ListPrefix = new(@"^(?:[-+*]|\d+[.)])\s+", RegexOptions.Compiled);
    private static readonly Regex SentenceSplit = new(@"(?<=[。！？])", RegexOptions.Compiled);
    private static readonly Regex VersionPrefix = new(@"^[vV]?(\d+\.\d+\.\d+)(?:[-_ ]|$)", RegexOptions.Compiled);
    private static readonly Regex VersionSearch = new(@"(?<!\d)\d+\.\d+\.\d+", RegexOptions.Compiled);
    private static readonly Regex Digits = new(@"\d+", RegexOptions.Compiled);
    private static readonly Regex TagSplit = new(@"[,，、]", RegexOptions.Compiled);
    private static readonly Regex SepCollapse = new(@"[·—-]\s*[·—-]", RegexOptions.Compiled);
    private static readonly Regex StrictVersion = new(@"^\d+\.\d+\.\d+$", RegexOptions.Compiled);

    public static int[] VersionNumber(string version) =>
        Digits.Matches(version).Cast<Match>().Take(4).Select(m => int.Parse(m.Value)).ToArray();

    public static int CompareVersionNumbers(int[] a, int[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            int cmp = a[i].CompareTo(b[i]);
            if (cmp != 0) return cmp;
        }
        return a.Length.CompareTo(b.Length);
    }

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
                if (s.Length > 90)
                {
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
                return s;
            }
        }
        return "";
    }

    public static List<Dictionary<string, object?>> ParseChangelog(string path, int limit = 4)
        => ParseChangelog(path, limit, out _);

    internal static List<Dictionary<string, object?>> ParseChangelog(string path, int limit, out string firstDraft)
    {
        firstDraft = "";
        var text = PathUtil.ReadUtf8Lenient(path);
        var parts = HeadingSplit.Split(text);
        var entries = new List<Dictionary<string, object?>>();
        for (int i = 1; i + 1 < parts.Length; i += 2)
        {
            var title = parts[i].Trim();
            var body = parts[i + 1];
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
            var date = dateMatch.Success ? Regex.Replace(dateMatch.Value, @"\s+", "") : "";
            var vMatch = LogVersion.Match(title);
            var version = vMatch.Success ? vMatch.Groups[1].Value : "";
            if (version == "0.0.1" && vMatch.Index == 0 && date.Length > 0 &&
                DateTime.TryParseExact(date, ["yyyy-M-d", "yyyy年M月d日"], System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var day))
            {
                var candidate = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                if (firstDraft.Length == 0 || string.CompareOrdinal(candidate, firstDraft) < 0) firstDraft = candidate;
            }
            if (entries.Count >= limit) continue;
            if (vMatch.Success) title = title.Remove(vMatch.Index, vMatch.Length);
            title = SepCollapse.Replace(title, "·").Trim(' ', '\t', '·', '—', '-', ':', '：');
            entries.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["version"] = version,
                ["title"] = title,
                ["date"] = date,
                ["summary"] = ChangeSummary(body)
            });
        }
        return entries;
    }

    public static Dictionary<string, object?> ReadPackageMeta(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        if (!ThemeActions.UniqueEntries(zip).TryGetValue("theme.toml",out var entry))
            throw new InvalidDataException("缺少 theme.toml");
        if (entry.Length > 4L * 1024 * 1024) throw new InvalidDataException("主题配置过大");
        using var s = entry.Open();
        var config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(PathUtil.ReadContent(s,entry.Length)));
        return TomlMini.GetTable(config, "meta") ?? throw new InvalidDataException("缺少 [meta]");
    }

    public static Dictionary<string, Dictionary<string, object?>> Discover(Workspace layout)
    {
        var projects = WindClient.ProjectIndex(layout);
        var packages = new List<(string Path, bool Shelf)>();
        foreach (var role in new[] { "packages", "archive" })
        {
            foreach (var (folder, files, _) in layout.Walk(role))
            {
                foreach (var name in files)
                {
                    if (name.EndsWith(".wtheme", StringComparison.OrdinalIgnoreCase))
                        packages.Add((Path.Combine(folder, name), role == "archive"));
                }
            }
        }
        packages.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.Ordinal));

        foreach (var (path, shelf) in packages)
        {
            try
            {
                if (!PathUtil.IsDirectPath(path) || !File.Exists(path)) continue;
                var meta = ReadPackageMeta(path);
                var key = TomlMini.GetString(meta, "name");
                var version = meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(key)) continue;

                if (!shelf)
                {
                    if (!projects.TryGetValue(key!, out var entry))
                    {
                        entry = new Dictionary<string, object?>(StringComparer.Ordinal) { ["packageOnly"] = true };
                        projects[key!] = entry;
                    }
                    if (entry.TryGetValue("packageOnly", out var po) && po is true)
                    {
                        if (!entry.TryGetValue("version", out var ev)
                            || CompareVersionNumbers(VersionNumber(version), VersionNumber(ev?.ToString() ?? "")) > 0)
                        {
                            entry["path"] = layout.Relative(path);
                            entry["version"] = version;
                            entry["meta"] = meta;
                        }
                    }
                }
                if (shelf && !projects.ContainsKey(key!))
                {
                    projects[key!] = new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["path"] = layout.Relative(Path.GetDirectoryName(path) ?? path),
                        ["version"] = version,
                        ["shelved"] = true,
                        ["meta"] = meta
                    };
                }
                if (projects.TryGetValue(key!, out var pr))
                {
                    bool prShelved = pr.TryGetValue("shelved", out var sh) && sh is true;
                    if (prShelved == shelf)
                    {
                        if (!pr.TryGetValue("packages", out var pkObj) || pkObj is not List<Dictionary<string, object?>> list)
                        {
                            list = new List<Dictionary<string, object?>>();
                            pr["packages"] = list;
                        }
                        list.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                        {
                            ["version"] = version,
                            ["path"] = layout.Relative(path)
                        });
                    }
                }
            }
            catch { }
        }

        foreach (var pr in projects.Values)
        {
            if (!pr.TryGetValue("packages", out var pkObj) || pkObj is not List<Dictionary<string, object?>> list)
            {
                list = new List<Dictionary<string, object?>>();
                pr["packages"] = list;
            }
            var targetVer = pr.TryGetValue("version", out var tv) ? tv?.ToString() ?? "" : "";
            list.Sort((a, b) =>
            {
                bool aMatch = string.Equals(a["version"]?.ToString(), targetVer, StringComparison.Ordinal);
                bool bMatch = string.Equals(b["version"]?.ToString(), targetVer, StringComparison.Ordinal);
                if (aMatch != bMatch) return aMatch ? -1 : 1;
                return CompareVersionNumbers(
                    VersionNumber(b["version"]?.ToString() ?? ""),
                    VersionNumber(a["version"]?.ToString() ?? ""));
            });
        }
        return projects;
    }

    public static List<Dictionary<string, object?>> Merge(
        List<Dictionary<string, object?>> items,
        WindClient wind,
        string author,
        Workspace layout)
    {
        var projects = Discover(layout);
        var result = new List<Dictionary<string, object?>>();
        foreach (var item in items)
        {
            var id = item["id"]?.ToString() ?? "";
            projects.TryGetValue(id, out var pr);
            if (pr != null) projects.Remove(id);
            var merged = new Dictionary<string, object?>(item, StringComparer.Ordinal)
            {
                ["installed"] = true,
                ["project"] = pr
            };
            if (pr != null && pr.TryGetValue("editable", out var ed) && ed is true)
            {
                if (pr.TryGetValue("description", out var desc) && desc is string ds)
                    merged["description"] = ds;
                if (pr.TryGetValue("tags", out var tags) && tags is string ts)
                    merged["tags"] = TagSplit.Split(ts).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            }
            result.Add(merged);
        }

        foreach (var kv in projects)
        {
            var key = kv.Key;
            var pr = kv.Value;
            var folder = layout.Resolve(pr["path"]!.ToString()!);
            var meta = pr.TryGetValue("meta", out var mo) ? mo as Dictionary<string, object?> : null;
            meta ??= new(StringComparer.Ordinal);
            var row = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = key,
                ["version"] = pr["version"],
                ["builtin"] = false,
                ["author"] = meta.TryGetValue("author", out var au) ? au?.ToString() ?? "" : ""
            };
            var work = WindClient.Describe(row, Path.GetDirectoryName(folder) ?? folder, wind.Pinyin, wind.EngineStamp, folder, meta);
            if (pr.TryGetValue("shelved", out var sh) && sh is true
                && pr.TryGetValue("packages", out var pkObj) && pkObj is List<Dictionary<string, object?>> list && list.Count > 0)
            {
                var pkgPath = layout.Resolve(list[0]["path"]!.ToString()!, "archive");
                work["updated"] = PathUtil.MtimeMs(pkgPath);
            }
            work["installed"] = false;
            work["project"] = pr;
            result.Add(work);
        }

        Identify(result, author);
        return result;
    }

    internal static bool IsMine(Dictionary<string, object?> work, string author)
    {
        var wanted = author.Trim();
        if (wanted.Length == 0 || Json.GetBool(work, "builtin") == true) return false;
        var actual = Json.GetString(work, "author")?.Trim() ?? "";
        var id = Json.GetString(work, "id") ?? "";
        int split = id.IndexOf('·');
        if (actual.Length == 0 && split > 0) actual = id.Substring(0, split).Trim();
        return string.Equals(actual, wanted, StringComparison.OrdinalIgnoreCase);
    }

    public static void Identify(List<Dictionary<string, object?>> items, string author)
    {
        foreach (var work in items)
        {
            bool builtin = Json.GetBool(work, "builtin") == true;
            bool mine = IsMine(work, author);
            work["mine"] = mine;
            work["stage"] = WindClient.StageOf(mine, work.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "", builtin);
        }
    }

    internal static bool IsProjectAsset(Workspace layout, string file) =>
        layout.Roots.TryGetValue("projects", out var root) && PathUtil.IsRelativeTo(file, root)
        && PathUtil.RelativePath(root, file).Split('/').Contains("assets", StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<string> Photos(string folder, bool recursive, Workspace layout, bool projectAssets = false)
    {
        if (!Directory.Exists(folder) || !PathUtil.IsDirectPath(folder) || !layout.Contains(folder))
            yield break;

        var stack = new Stack<string>();
        stack.Push(folder);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            List<string> files;
            List<string> dirs;
            try
            {
                files = !projectAssets || IsProjectAsset(layout, current)
                    ? Directory.GetFiles(current).OrderBy(Path.GetFileName, StringComparer.Ordinal).ToList()
                    : new List<string>();
                dirs = recursive
                    ? Directory.GetDirectories(current)
                        .Where(d =>
                        {
                            var name = Path.GetFileName(d);
                            return name is not ("node_modules" or "tools")
                                   && (projectAssets || !name.Equals("assets", StringComparison.OrdinalIgnoreCase))
                                   && (!projectAssets || !layout.Roots.Values.Contains(d, StringComparer.OrdinalIgnoreCase))
                                   && !name.StartsWith(".", StringComparison.Ordinal)
                                   && !layout.Ignored(d)
                                   && PathUtil.IsDirectPath(d);
                        })
                        .OrderBy(Path.GetFileName, StringComparer.Ordinal)
                        .ToList()
                    : new List<string>();
            }
            catch { continue; }

            foreach (var f in files)
            {
                var name = Path.GetFileName(f);
                if (!name.StartsWith(".", StringComparison.Ordinal) && (projectAssets ? AssetExtensions : ImageExtensions).Contains(Path.GetExtension(f)))
                    yield return f;
            }
            for (int i = dirs.Count - 1; i >= 0; i--)
                stack.Push(dirs[i]);
        }
    }

    public static (string Category, string Version, string Label) PreviewInfo(string relativePath)
    {
        var parts = relativePath.Replace('\\', '/').Split('/');
        var fileName = parts[parts.Length - 1];
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var match = VersionPrefix.Match(stem);
        var title = match.Success ? stem.Substring(match.Length) : stem;
        var version = match.Success ? match.Groups[1].Value : "";
        if (version.Length == 0)
        {
            for (int i = 0; i < parts.Length - 1; i++)
            {
                var pm = VersionPrefix.Match(parts[i]);
                if (pm.Success) { version = pm.Groups[1].Value; break; }
            }
        }
        bool process = title.StartsWith("过程-", StringComparison.Ordinal);
        var label = process ? title.Substring(3) : title;
        if (label.Length == 0) label = stem;
        return (process ? "过程" : "预览", version, label);
    }

    public static string ProjectFolder(string key, Dictionary<string, object?>? project, Workspace layout)
    {
        if (project == null
            || (project.TryGetValue("shelved", out var sh) && sh is true)
            || (project.TryGetValue("packageOnly", out var po) && po is true))
            throw new ArgumentException("请先选择有本地工程的主题。");
        var folder = layout.Resolve(project["path"]!.ToString()!, "projects");
        var configPath = Path.Combine(folder, "theme.toml");
        if (!PathUtil.IsDirectPath(configPath) || !File.Exists(configPath))
            throw new ArgumentException("主题工程已变化或目录被重定向，请刷新后重试。");
        var config = TomlMini.Parse(PathUtil.ReadUtf8Lenient(configPath));
        if (TomlMini.GetString(TomlMini.GetTable(config, "meta"), "name") != key)
            throw new ArgumentException("主题工程已变化或目录被重定向，请刷新后重试。");
        return folder;
    }

    public static string PreviewFolder(string key, Dictionary<string, object?>? project, Workspace layout)
    {
        var name = layout.PreviewName;
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("未启用预览图留存目录。");
        var target = Path.Combine(ProjectFolder(key, project, layout), name);
        if (!PathUtil.IsDirectPath(target) || layout.Ignored(target))
            throw new ArgumentException("预览目录不可用。");
        return target;
    }

    public static string Preserve(
        string key,
        string version,
        string category,
        string sourcePath,
        Dictionary<string, object?>? project,
        Workspace layout)
    {
        var ext = Path.GetExtension(sourcePath);
        if (!Categories.Contains(category, StringComparer.Ordinal)
            || !ImageExtensions.Contains(ext)
            || !File.Exists(sourcePath))
            throw new ArgumentException("请选择 PNG、WebP、JPEG、GIF 或 AVIF 预览图或过程图。");
        if (!string.IsNullOrEmpty(version) && !StrictVersion.IsMatch(version))
            throw new ArgumentException("版本号请填写三段数字或留空。");

        project ??= Discover(layout).TryGetValue(key, out var found) ? found : null;
        var folder = PreviewFolder(key, project, layout);
        var title = PreviewInfo(Path.GetFileName(sourcePath)).Label;
        var prefix = (string.IsNullOrEmpty(version) ? "" : version + "-") + (category == "过程" ? "过程-" : "");
        var name = PathUtil.SafePart(prefix + title + ext);

        byte[] digest;
        using (var fs = File.Open(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var header = new byte[16];
            int n = fs.Read(header, 0, 16);
            if (!IsSupportedImageMagic(header, n))
                throw new ArgumentException("无法识别图片格式");
            fs.Position = 0;
            digest = PathUtil.Sha256Stream(fs);
        }

        long srcSize = PathUtil.FileSize(sourcePath);
        Directory.CreateDirectory(folder);
        foreach (var other in Photos(folder, true, layout))
        {
            if (PathUtil.IsSafeFile(other, folder) && PathUtil.FileSize(other) == srcSize
                && PathUtil.BytesEqual(PathUtil.Sha256File(other), digest))
            {
                return other;
            }
        }

        var dest = Path.Combine(folder, name);
        if (File.Exists(dest))
            dest = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(dest)}-{PathUtil.ToHex(digest).Substring(0, 10)}{Path.GetExtension(dest)}");

        var temp = Path.Combine(folder, $".wtm-{Guid.NewGuid():N}.part");
        try
        {
            File.Copy(sourcePath, temp, overwrite: false);
            if (!PathUtil.BytesEqual(PathUtil.Sha256File(temp), digest))
                throw new InvalidOperationException("源图片正在变化，请重试。");
            if (File.Exists(dest))
                throw new IOException("同名版本已存在，原件保持不变。");
            File.Move(temp, dest);
            return dest;
        }
        finally
        {
            if (File.Exists(temp)) try { File.Delete(temp); } catch { }
        }
    }

    private static bool IsSupportedImageMagic(byte[] d, int n)
    {
        if (n >= 8 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47
            && d[4] == 0x0D && d[5] == 0x0A && d[6] == 0x1A && d[7] == 0x0A) return true;
        if (n >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return true;
        if (n >= 6 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F' && d[3] == '8' && (d[4] == '7' || d[4] == '9') && d[5] == 'a') return true;
        if (n >= 12 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P') return true;
        if (n >= 12 && d[4] == 'f' && d[5] == 't' && d[6] == 'y' && d[7] == 'p'
            && d[8] == 'a' && d[9] == 'v' && d[10] == 'i' && (d[11] == 'f' || d[11] == 's')) return true;
        return false;
    }

    public static Dictionary<string, string> Sources(
        Dictionary<string, object?> pr,
        Workspace layout,
        Dictionary<string, object?> localConfig,
        Dictionary<string, string> aliases)
    {
        var folder = layout.Resolve(pr["path"]!.ToString()!, "projects", "archive");
        if (pr.TryGetValue("shelved", out var sh) && sh is true)
        {
            var sub = layout.ArchiveSource;
            return string.IsNullOrEmpty(sub)
                ? new(StringComparer.Ordinal)
                : new(StringComparer.Ordinal) { ["原稿"] = Path.Combine(folder, sub) };
        }

        var relative = PathUtil.RelativePath(layout.Roots["projects"], folder);
        var localProject = Json.GetString(localConfig, "project");
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (role, title) in new[] { ("originals", "原稿"), ("drafts", "试作") })
        {
            if (!layout.Roots.TryGetValue(role, out var root)) continue;
            var part = relative;
            if (role == "originals"
                && (string.IsNullOrEmpty(localProject)
                    || string.Equals(PathUtil.TrimEndSep(Path.GetDirectoryName(layout.Roots["projects"]) ?? ""),
                        PathUtil.TrimEndSep(localProject!), StringComparison.OrdinalIgnoreCase)))
            {
                if (aliases.TryGetValue(relative, out var mapped)) part = mapped;
            }
            var candidate = PathUtil.TrimEndSep(Path.Combine(root, part.Replace('/', '\\')));
            if (PathUtil.IsRelativeTo(candidate, root) && PathUtil.IsDirectPath(candidate) && !layout.Ignored(candidate))
                paths[title] = candidate;
        }
        return paths;
    }

    public sealed record AlbumResult(
        Dictionary<string, object?> Payload,
        Dictionary<string, string> Files,
        Dictionary<string, string> Roots,
        Dictionary<string, string> Docs);

    public static AlbumResult BuildAlbum(
        Dictionary<string, object?> item,
        Workspace layout,
        Dictionary<string, object?> localConfig,
        Dictionary<string, string> aliases)
    {
        var key = item["id"]!.ToString()!;
        var pr = item.TryGetValue("project", out var po) ? po as Dictionary<string, object?> : null;
        var roots = new Dictionary<string, string>(StringComparer.Ordinal);
        var docs = new Dictionary<string, string>(StringComparer.Ordinal);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var entries = new List<Dictionary<string, object?>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var unique = new List<Dictionary<string, object?>>();
        void Add(string path, string category, string root, string label = "", string version = "", bool saved = false)
        {
            bool asset = category == "工程素材";
            if (layout.Ignored(path) || !(asset ? AssetExtensions : ImageExtensions).Contains(Path.GetExtension(path)) || !PathUtil.IsSafeFile(path, root))
                return;
            var full = PathUtil.TrimEndSep(path);
            if (!seen.Add(full)) return;
            var rel = layout.Relative(full);
            var info = new FileInfo(full);
            var size = info.Length;
            var ticks = info.LastWriteTimeUtc.Ticks;
            var modMs = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
            var token = PathUtil.Sha256Hex($"{key}:{rel}:{ticks}:{size}");
            files[token] = full;
            // 工程素材按路径保留，同一张图可能分别用于浅色、深色或不同状态。
            (asset ? unique : entries).Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["id"] = token,
                ["url"] = MediaUrl + token,
                ["path"] = rel,
                ["name"] = string.IsNullOrEmpty(label) ? Path.GetFileNameWithoutExtension(full) : label,
                ["category"] = category,
                ["saved"] = saved,
                ["version"] = version,
                ["bytes"] = size,
                ["modified"] = modMs
            });
        }

        string? folder = null;
        if (pr != null && !(pr.TryGetValue("packageOnly", out var pkgOnly) && pkgOnly is true))
        {
            folder = layout.Resolve(pr["path"]!.ToString()!, "projects", "archive");
            if (!Directory.Exists(folder)) throw new ArgumentException("作品目录已变化，请刷新。");
            foreach (var name in new[] { "README.md", "CHANGELOG.md" })
            {
                var p = Path.Combine(folder, name);
                if (!layout.Ignored(p) && PathUtil.IsSafeFile(p, folder)) docs[name] = p;
            }
            var srcPaths = Sources(pr, layout, localConfig, aliases);
            foreach (var kv in srcPaths)
            {
                if (!layout.Ignored(kv.Value) && Directory.Exists(kv.Value) && PathUtil.IsDirectPath(kv.Value))
                    roots[kv.Key] = kv.Value;
            }
            if (!string.IsNullOrEmpty(layout.PreviewName))
            {
                var previews = Path.Combine(folder, layout.PreviewName);
                if (Directory.Exists(previews) && PathUtil.IsDirectPath(previews) && !layout.Ignored(previews))
                {
                    roots["预览目录"] = previews;
                    foreach (var file in Photos(previews, true, layout))
                    {
                        var (cat, ver, lbl) = PreviewInfo(PathUtil.RelativePath(previews, file));
                        Add(file, cat, previews, lbl, ver, saved: true);
                    }
                }
            }
            foreach (var file in Photos(folder, false, layout))
                Add(file, "预览", folder, Path.GetFileName(file) == "preview.png" ? "市场封面" : "");

            if (docs.TryGetValue("README.md", out var readme))
            {
                var text = PathUtil.ReadUtf8Lenient(readme);
                foreach (Match m in MdLinkPairs.Matches(text))
                {
                    var label = m.Groups[1].Value;
                    var href = Uri.UnescapeDataString(m.Groups[2].Value.Split('#')[0]);
                    if (string.IsNullOrEmpty(href) || href.Contains(':') || href.Contains('\\') || href.StartsWith("/", StringComparison.Ordinal))
                        continue;
                    string candidate;
                    try { candidate = PathUtil.TrimEndSep(Path.Combine(folder, href.Replace('/', '\\'))); }
                    catch { continue; }
                    if (!ImageExtensions.Contains(Path.GetExtension(candidate))) continue;
                    foreach (var kv in srcPaths)
                    {
                        if (PathUtil.IsRelativeTo(candidate, kv.Value) && PathUtil.IsDirectPath(kv.Value))
                        {
                            var vm = VersionSearch.Match(PathUtil.RelativePath(kv.Value, candidate));
                            var cleanLabel = label.StartsWith("![", StringComparison.Ordinal) ? label.Substring(2) : label;
                            Add(candidate, kv.Key == "试作" ? "过程" : kv.Key, kv.Value, cleanLabel, vm.Success ? vm.Value : "");
                        }
                    }
                }
            }
            if (roots.TryGetValue("原稿", out var origRoot))
            {
                foreach (var file in Photos(origRoot, true, layout))
                    Add(file, "原稿", origRoot);
            }
        }

        // Deduplicate by content when sizes match.
        var bySize = entries.GroupBy(e => (long)e["bytes"]!);
        var keepOrder = new HashSet<string>(StringComparer.Ordinal);
        foreach (var grp in bySize)
        {
            var list = grp.ToList();
            if (list.Count == 1)
            {
                keepOrder.Add(list[0]["id"]!.ToString()!);
                continue;
            }
            var hashes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in list)
            {
                var id = entry["id"]!.ToString()!;
                var hex = PathUtil.ToHex(PathUtil.Sha256File(files[id]));
                if (hashes.Add(hex)) keepOrder.Add(id);
            }
        }
        unique.AddRange(entries.Where(e => keepOrder.Contains(e["id"]!.ToString()!)));

        static int CatRank(string c) => c == "预览" ? 0 : c == "过程" ? 1 : 2;
        static int NameRank(string n) => n.Contains("横排预览") ? 0 : n.Contains("市场封面") ? 1 : 2;
        unique.Sort((a, b) =>
        {
            int c = CatRank(a["category"]!.ToString()!).CompareTo(CatRank(b["category"]!.ToString()!));
            if (c != 0) return c;
            bool sa = a["saved"] is true, sb = b["saved"] is true;
            if (sa != sb) return sa ? -1 : 1;
            return NameRank(a["name"]!.ToString()!).CompareTo(NameRank(b["name"]!.ToString()!));
        });

        if (pr != null
            && pr.TryGetValue("packages", out var pkObj) && pkObj is List<Dictionary<string, object?>> pkgs && pkgs.Count > 0
            && ((pr.TryGetValue("packageOnly", out var pOnly) && pOnly is true)
                || folder == null || !File.Exists(Path.Combine(folder, "preview.png"))))
        {
            var pkg = pkgs[0];
            try
            {
                var pkgPath = layout.Resolve(pkg["path"]!.ToString()!, "packages", "archive");
                if (File.Exists(pkgPath))
                {
                    using var zip = ZipFile.OpenRead(pkgPath);
                    if (ThemeActions.UniqueEntries(zip).TryGetValue("preview.png",out var cov) && cov.Length <= 4L * 1024 * 1024)
                    {
                        using var s = cov.Open();
                        var picture = PathUtil.ReadContent(s,cov.Length);
                        if (picture.Length >= 8 && picture[0] == 0x89 && picture[1] == 0x50 && picture[2] == 0x4E && picture[3] == 0x47
                            && !unique.Any(x => (long)x["bytes"]! == picture.Length
                                                && PathUtil.BytesEqual(PathUtil.ReadDirectBytes(files[x["id"]!.ToString()!]), picture)))
                        {
                            int insertAt = unique.Count(x => x["category"]!.ToString() == "预览");
                            unique.Insert(insertAt, new Dictionary<string, object?>(StringComparer.Ordinal)
                            {
                                ["id"] = "cover",
                                ["category"] = "预览",
                                ["version"] = pkg["version"],
                                ["name"] = "包内封面",
                                ["path"] = pkg["path"] + " / preview.png",
                                ["url"] = "data:image/png;base64," + Convert.ToBase64String(picture),
                                ["bytes"] = (long)picture.Length,
                                ["saved"] = false,
                                ["modified"] = PathUtil.MtimeMs(pkgPath)
                            });
                        }
                    }
                }
            }
            catch { }
        }

        if (folder != null && layout.Role(pr!["path"]!.ToString()!) == "projects")
        {
            var assets = Path.Combine(folder, "assets");
            if (layout.Contains(assets) && Directory.Exists(assets) && PathUtil.IsDirectPath(assets))
                roots["工程素材"] = assets;
            foreach (var file in Photos(folder, true, layout, projectAssets: true))
                Add(file, "工程素材", folder, Path.GetFileName(file));
        }
        if (folder != null && pr!.TryGetValue("packages", out var packages)
            && packages is List<Dictionary<string, object?>> packed)
        {
            foreach (var package in packed)
            {
                var relative = Json.GetString(package, "path");
                if (relative == null || layout.Role(relative) != "packages") continue;
                string file;
                try { file = layout.Resolve(relative, "packages"); }
                catch (ArgumentException) { continue; } // Another copy may still be available.
                if (!File.Exists(file)) continue;
                roots["成品包"] = Path.GetDirectoryName(file)!;
                break;
            }
        }

        bool writable = pr != null && pr.TryGetValue("editable", out var ed) && ed is true && !string.IsNullOrEmpty(layout.PreviewName);
        var timeline = new List<Dictionary<string, object?>>();
        var firstDraft = "";
        if (docs.TryGetValue("CHANGELOG.md", out var changelog))
        {
            try { timeline = ParseChangelog(changelog, 4, out firstDraft); }
            catch { timeline = new(); }
        }

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["images"] = unique,
            ["folders"] = roots.Keys.ToList(),
            ["docs"] = docs.Keys.ToList(),
            ["canSave"] = writable,
            ["timeline"] = timeline,
            ["firstDraft"] = firstDraft
        };
        return new AlbumResult(payload, files, roots, docs);
    }

    public static List<string>? Compare(Dictionary<string, object?> item, string userRoot, Workspace layout)
    {
        var pr = item.TryGetValue("project", out var po) ? po as Dictionary<string, object?> : null;
        if (pr == null
            || (pr.TryGetValue("shelved", out var sh) && sh is true)
            || (pr.TryGetValue("packageOnly", out var pOnly) && pOnly is true)
            || !(item.TryGetValue("installed", out var ins) && ins is true)
            || (item.TryGetValue("builtin", out var bi) && bi is true))
            return null;

        var leftRoot = layout.Resolve(pr["path"]!.ToString()!, "projects");
        var rightRoot = WindClient.InstalledPath(userRoot, item["id"]!.ToString()!);

        Dictionary<string, byte[]> Snapshot(string root, bool project)
        {
            void CheckPath(string path)
            {
                if (project && layout.Ignored(path))
                    throw new InvalidDataException("工作区已排除部分配置或运行素材，无法完整核对。");
                if (!PathUtil.IsDirectPath(path))
                    throw new InvalidDataException("配置或素材路径已重定向，无法完整核对。");
            }
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var toml = Path.Combine(root, "theme.toml");
            CheckPath(toml);
            if (!PathUtil.IsSafeFile(toml, root))
                throw new InvalidDataException("主题文件缺失或路径异常");
            result["theme.toml"] = PathUtil.Sha256File(toml);
            var assets = Path.Combine(root, "assets");
            void WalkAssets(string folder)
            {
                CheckPath(folder);
                foreach (var p in Directory.EnumerateFiles(folder))
                {
                    if (!PathUtil.IsSafeFile(p, root))
                        throw new InvalidDataException("主题文件缺失或路径异常");
                    result[PathUtil.RelativePath(root, p)] = PathUtil.Sha256File(p);
                }
                foreach (var child in Directory.EnumerateDirectories(folder))
                    WalkAssets(child);
            }
            if (Directory.Exists(assets)) WalkAssets(assets);
            return result;
        }

        var left = Snapshot(leftRoot, true);
        var right = Snapshot(rightRoot, false);
        var allKeys = left.Keys.Union(right.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);
        var changes = new List<string>();
        foreach (var k in allKeys)
        {
            bool hasL = left.TryGetValue(k, out var lb);
            bool hasR = right.TryGetValue(k, out var rb);
            if (hasL && hasR && PathUtil.BytesEqual(lb!, rb!)) continue;

            var kind = !hasL ? "仅安装版" : !hasR ? "仅工程" : "内容不同";
            if (k == "theme.toml" && hasL && hasR)
            {
                try
                {
                    var cfgA = TomlMini.Parse(PathUtil.ReadUtf8Lenient(Path.Combine(leftRoot, k)));
                    var cfgB = TomlMini.Parse(PathUtil.ReadUtf8Lenient(Path.Combine(rightRoot, k)));
                    kind = TomlMini.DeepEquals(cfgA, cfgB) ? "文本不同，配置项一致" : "配置项不同";
                }
                catch
                {
                    kind = "配置文本不同，解析失败";
                }
            }
            changes.Add($"【{kind}】 {k}");
        }
        return changes;
    }

    public sealed record AssetWalkResult(
        List<Dictionary<string, object?>> Images,
        Dictionary<string, string> Files,
        int Skipped,
        Dictionary<string, string> Owners);

    public static AssetWalkResult WalkAssets(
        string root,
        Dictionary<string, string> owners,
        string category,
        string tokenPrefix,
        string? start = null,
        Workspace? layout = null)
    {
        var images = new List<Dictionary<string, object?>>();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        int skipped = 0;

        bool Direct(string path)
        {
            try
            {
                if (layout != null && (layout.Ignored(path) || layout.Roots.Values.Any(r => string.Equals(r, path, StringComparison.OrdinalIgnoreCase))))
                    return false;
                return !PathUtil.IsReparsePoint(path) && PathUtil.IsDirectPath(path);
            }
            catch { return false; }
        }

        var stack = new Stack<string>();
        stack.Push(start ?? root);
        while (stack.Count > 0)
        {
            var folder = stack.Pop();
            List<string> subDirs;
            List<FileInfo> names;
            try
            {
                subDirs = Directory.GetDirectories(folder)
                    .Where(d => !Path.GetFileName(d).StartsWith(".", StringComparison.Ordinal) && Direct(d))
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                names = new DirectoryInfo(folder).EnumerateFiles()
                    .Where(f => AssetExtensions.Contains(f.Extension))
                    .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch { skipped++; continue; }

            var relFolder = PathUtil.RelativePath(root, folder);
            string? owner = FindOwner(relFolder, owners);

            foreach (var info in names)
            {
                var file = info.FullName;
                long size;
                long ticks;
                long modMs;
                try
                {
                    if (!Direct(file) || !File.Exists(file)) continue;
                    size = info.Length;
                    ticks = info.LastWriteTimeUtc.Ticks;
                    modMs = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                }
                catch { skipped++; continue; }

                var rel = PathUtil.RelativePath(root, file);
                var token = PathUtil.Sha256Hex($"{tokenPrefix}:{rel}:{ticks}:{size}");
                files[token] = file;
                images.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["id"] = token,
                    ["url"] = MediaUrl + token,
                    ["path"] = rel,
                    ["name"] = Path.GetFileName(file),
                    ["category"] = category,
                    ["owner"] = owner,
                    ["folder"] = relFolder,
                    ["bytes"] = size,
                    ["modified"] = modMs
                });
            }

            for (int i = subDirs.Count - 1; i >= 0; i--)
                stack.Push(subDirs[i]);
        }

        return new AssetWalkResult(images, files, skipped, owners);
    }

    private static string? FindOwner(string relFolder, Dictionary<string, string> owners)
    {
        var cur = relFolder;
        while (true)
        {
            if (owners.TryGetValue(cur, out var owner)) return owner;
            if (cur is "." or "") break;
            int idx = cur.LastIndexOf('/');
            cur = idx < 0 ? "." : cur.Substring(0, idx);
        }
        return null;
    }

    public static AssetWalkResult SourceIndex(
        Workspace layout,
        Dictionary<string, Dictionary<string, object?>> items,
        Dictionary<string, object?> localConfig,
        Dictionary<string, string> aliases,
        string? ownerKey = null)
    {
        if (!layout.Roots.TryGetValue("originals", out var root)
            || layout.Ignored(root) || !PathUtil.IsDirectPath(root) || !Directory.Exists(root))
            throw new ArgumentException("工作区缺少可读取的原稿目录。");

        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in items)
        {
            var pr = kv.Value.TryGetValue("project", out var po) ? po as Dictionary<string, object?> : null;
            if (pr == null || layout.Role(pr.TryGetValue("path", out var p) ? p?.ToString() ?? "" : "") != "projects")
                continue;
            var srcs = Sources(pr, layout, localConfig, aliases);
            if (!srcs.TryGetValue("原稿", out var orig)) continue;
            if (PathUtil.IsRelativeTo(orig, root) && PathUtil.IsDirectPath(orig))
            {
                var rel = PathUtil.RelativePath(root, orig);
                if (!owners.ContainsKey(rel)) owners[rel] = kv.Key;
            }
        }

        var start = root;
        if (!string.IsNullOrEmpty(ownerKey))
        {
            var item = items[ownerKey!];
            var pr = item.TryGetValue("project", out var po) ? po as Dictionary<string, object?> : null;
            if (pr == null || layout.Role(pr.TryGetValue("path", out var p) ? p?.ToString() ?? "" : "") != "projects")
                return new AssetWalkResult(new(), new(), 0, new());
            var srcs = Sources(pr, layout, localConfig, aliases);
            if (!srcs.TryGetValue("原稿", out var orig)
                || !PathUtil.IsRelativeTo(orig, root) || PathUtil.IsReparsePoint(orig)
                || !PathUtil.IsDirectPath(orig) || !Directory.Exists(orig))
                return new AssetWalkResult(new(), new(), 0, new());
            start = orig;
            owners[PathUtil.RelativePath(root, orig)] = ownerKey!;
        }

        return WalkAssets(root, owners, "素材", "originals", start, layout);
    }
}
