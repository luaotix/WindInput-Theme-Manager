using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>Discover projects and packages, merge installed themes, and compare runtime files.</summary>
public static partial class Works
{
    public const string LocalOrigin = "wtm-local://app";
    public const string MediaUrl = LocalOrigin + "/photos/";

    private static readonly Regex Digits = new(@"[0-9]+", RegexOptions.Compiled);
    private static readonly Regex TagSplit = new(@"[,，、]", RegexOptions.Compiled);

    public static int[] VersionNumber(string version) =>
        VersionParts(version).Select(part => int.TryParse(part, out var n) ? n : int.MaxValue).ToArray();

    private static IEnumerable<string> VersionParts(string version) =>
        Digits.Matches(version).Cast<Match>().Take(4).Select(m => m.Value);

    // Packages may use arbitrarily long build numbers. Compare significant digits without truncating.
    private static int ComparePackageVersions(string left, string right)
    {
        var a = VersionParts(left).ToArray();
        var b = VersionParts(right).ToArray();
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var x = a[i].TrimStart('0');
            var y = b[i].TrimStart('0');
            int cmp = x.Length == y.Length ? string.CompareOrdinal(x, y) : x.Length.CompareTo(y.Length);
            if (cmp != 0) return cmp;
        }
        return a.Length.CompareTo(b.Length);
    }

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

    public static Row ReadPackageMeta(string path) => ThemeArchive.ReadMetadata(path);

    public static Dictionary<string, Row> Discover(Workspace layout) =>
        DiscoverProjects(layout).ToDictionary(p => p.Key, p => ThemeRows.Project(p.Value), StringComparer.Ordinal);

    internal static Dictionary<string, ProjectInfo> DiscoverProjects(Workspace layout, LibraryScanCache? cache = null)
    {
        var projects = ThemeScanner.ReadProjects(layout, cache);
        var packages = new Dictionary<string, List<ProjectPackage>>(StringComparer.Ordinal);
        foreach (var (path, shelf) in PackagePaths(layout))
        {
            // A damaged or unavailable package must not hide the rest of the workspace.
            try { AttachPackage(projects, packages, layout, path, shelf, cache); }
            catch { }
        }
        foreach (var pair in packages)
        {
            var project = projects[pair.Key];
            pair.Value.Sort((a, b) => PackageOrder(a, b, project.Version));
            projects[pair.Key] = project with { Packages = pair.Value.AsReadOnly() };
        }
        return projects;
    }

    private static List<(string Path, bool Shelf)> PackagePaths(Workspace layout)
    {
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
        return packages;
    }

    private static void AttachPackage(Dictionary<string, ProjectInfo> projects,
        Dictionary<string, List<ProjectPackage>> packages, Workspace layout, string path, bool shelf, LibraryScanCache? cache)
    {
        if (!PathUtil.IsDirectPath(path) || !File.Exists(path)) return;
        var stamp = cache?.Identify(path, "package");
        var meta = cache?.Previous<Row>(stamp) ?? ReadPackageMeta(path);
        cache?.Keep(stamp, meta);
        var key = TomlMini.GetString(meta, "name");
        if (string.IsNullOrWhiteSpace(key)) return;
        var version = meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
        var relative = layout.Relative(path);

        // Prefer an actual source tree. For package-only entries use the highest version in its role.
        if (projects.TryGetValue(key!, out var project) && project.Shelved != shelf) return;
        if (project == null || (!project.Editable.HasValue && ComparePackageVersions(version, project.Version) > 0))
        {
            var source = shelf ? layout.Relative(Path.GetDirectoryName(path) ?? path) : relative;
            projects[key!] = new ProjectInfo(source, version) { Shelved = shelf, PackageOnly = !shelf, PackageMeta = meta };
        }
        if (!packages.TryGetValue(key!, out var list)) packages[key!] = list = new();
        list.Add(new(version, relative));
    }

    private static int PackageOrder(ProjectPackage a, ProjectPackage b, string version)
    {
        bool aMatch = a.Version == version, bMatch = b.Version == version;
        if (aMatch != bMatch) return aMatch ? -1 : 1;
        int order = ComparePackageVersions(b.Version, a.Version);
        return order != 0 ? order : string.CompareOrdinal(a.Path, b.Path);
    }

    public static List<Row> Merge(
        List<Row> items,
        WindClient wind,
        string author,
        Workspace layout, StageRules? stages = null)
    {
        var merged = MergeProjects(items.Select(ThemeRows.Read), wind, author, layout, stages);
        return ThemeRows.Merge(items, merged);
    }

    internal static List<ThemeItem> MergeProjects(IEnumerable<ThemeItem> installed, WindClient wind,
        string author, Workspace layout, StageRules? stages, LibraryScanCache? cache = null)
    {
        var projects = DiscoverProjects(layout, cache);
        var result = new List<ThemeItem>();
        foreach (var item in installed)
        {
            if (projects.TryGetValue(item.Id, out var source)) projects.Remove(item.Id);
            var merged = item with { Installed = true, Project = source };
            if (source?.Editable == true)
                merged = merged with
                {
                    Description = source.Description,
                    Tags = TagSplit.Split(source.Tags).Select(tag => tag.Trim()).Where(tag => tag.Length > 0).ToArray()
                };
            result.Add(merged.Identify(author, stages));
        }

        foreach (var pair in projects)
        {
            var project = pair.Value;
            var folder = project.PreviewPath(layout);
            var row = new Row(StringComparer.Ordinal) { ["name"] = pair.Key, ["version"] = project.Version, ["builtin"] = false };
            var work = ThemeScanner.DescribeItem(row, Path.GetDirectoryName(folder) ?? folder,
                wind.Pinyin, wind.EngineStamp, folder, project.PackageMeta, cache: cache);
            if (project.Shelved && project.Packages.Count > 0)
            {
                var package = layout.Resolve(project.Packages[0].Path, "archive");
                work = work with { Updated = PathUtil.MtimeMs(package) };
            }
            result.Add(work.Identify(author, stages) with { Installed = false, Project = project });
        }
        return result;
    }

    public static void Identify(List<Row> items, string author, StageRules? stages = null)
    {
        foreach (var work in items)
        {
            var item = ThemeRows.Read(work).Identify(author, stages);
            work["mine"] = item.Mine;
            work["stage"] = item.Stage;
        }
    }

    public static List<string>? Compare(Row item, string userRoot, Workspace layout) =>
        Compare(ThemeRows.Read(item), userRoot, layout);

    internal static List<string>? Compare(ThemeItem item, string userRoot, Workspace layout)
    {
        if (item.Project is not { Shelved: false, PackageOnly: false } project ||
            item.Installed != true || item.Builtin) return null;
        var leftRoot = layout.Resolve(project.Path, "projects");
        var rightRoot = WindClient.InstalledPath(userRoot, item.Id);
        var left = RuntimeSnapshot(leftRoot, layout);
        var right = RuntimeSnapshot(rightRoot, null);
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

    // Exclusions apply only to project files. Both sides must reject redirected paths.
    private static Dictionary<string, byte[]> RuntimeSnapshot(string root, Workspace? project)
    {
        void CheckPath(string path)
        {
            if (project != null && project.Ignored(path))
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
}
