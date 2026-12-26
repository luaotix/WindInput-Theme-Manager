using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public static partial class Works
{
    public static Dictionary<string, string> Sources(
        Row pr,
        Workspace layout,
        Row localConfig,
        Dictionary<string, string> aliases) =>
        Sources(ThemeRows.ReadProject(pr), layout, localConfig, aliases);

    private static Dictionary<string, string> Sources(
        ProjectInfo pr,
        Workspace layout,
        Row localConfig,
        Dictionary<string, string> aliases)
    {
        var folder = layout.Resolve(pr.Path, "projects", "archive");
        if (pr.Shelved)
        {
            var sub = layout.ArchiveSource;
            return string.IsNullOrEmpty(sub)
                ? new(StringComparer.Ordinal)
                : new(StringComparer.Ordinal) { ["originals"] = Path.Combine(folder, sub) };
        }

        var relative = PathUtil.RelativePath(layout.Roots["projects"], folder);
        var localProject = Json.GetString(localConfig, "project");
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var role in new[] { "originals", "drafts" })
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
                paths[role] = candidate;
        }
        return paths;
    }

    public sealed record AssetWalkResult(
        List<Row> Images,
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
        var images = new List<Row>();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        int skipped = 0;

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
                    .Where(d => !Path.GetFileName(d).StartsWith(".", StringComparison.Ordinal) && CanIndex(d, layout))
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
                    if (!CanIndex(file, layout) || !File.Exists(file)) continue;
                    size = info.Length;
                    ticks = info.LastWriteTimeUtc.Ticks;
                    modMs = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                }
                catch { skipped++; continue; }

                var rel = PathUtil.RelativePath(root, file);
                var token = PathUtil.Sha256Hex($"{tokenPrefix}:{rel}:{ticks}:{size}");
                files[token] = file;
                images.Add(new Row(StringComparer.Ordinal)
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

    private static bool CanIndex(string path, Workspace? layout)
    {
        try
        {
            if (layout != null && (layout.Ignored(path) || layout.Roots.Values.Any(r => string.Equals(r, path, StringComparison.OrdinalIgnoreCase))))
                return false;
            return !PathUtil.IsReparsePoint(path) && PathUtil.IsDirectPath(path);
        }
        catch { return false; }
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
        Dictionary<string, Row> items,
        Row localConfig,
        Dictionary<string, string> aliases,
        string? ownerKey = null) =>
        BuildSourceIndex(layout, new ThemeIndex(items.Select(p => ThemeRows.Read(p.Value) with { Id = p.Key })),
            localConfig, aliases, ownerKey);

    internal static AssetWalkResult BuildSourceIndex(
        Workspace layout,
        ThemeIndex items,
        Row localConfig,
        Dictionary<string, string> aliases,
        string? ownerKey = null)
    {
        if (!layout.Roots.TryGetValue("originals", out var root)
            || layout.Ignored(root) || !PathUtil.IsDirectPath(root) || !Directory.Exists(root))
            throw new ArgumentException("工作区缺少可读取的原稿目录。");

        string? OriginalFolder(ThemeItem item)
        {
            var project = item.Project;
            if (project == null || layout.Role(project.Path) != "projects")
                return null;
            var sources = Sources(project, layout, localConfig, aliases);
            return sources.TryGetValue("originals", out var path) && PathUtil.IsRelativeTo(path, root) ? path : null;
        }

        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Values)
        {
            var orig = OriginalFolder(item);
            if (orig != null && PathUtil.IsDirectPath(orig))
            {
                var rel = PathUtil.RelativePath(root, orig);
                if (!owners.ContainsKey(rel)) owners[rel] = item.Id;
            }
        }

        var start = root;
        if (!string.IsNullOrEmpty(ownerKey))
        {
            var orig = OriginalFolder(items[ownerKey!]);
            if (orig == null || PathUtil.IsReparsePoint(orig)
                || !PathUtil.IsDirectPath(orig) || !Directory.Exists(orig))
                return new AssetWalkResult(new(), new(), 0, new());
            start = orig;
            owners[PathUtil.RelativePath(root, orig)] = ownerKey!;
        }

        return WalkAssets(root, owners, "素材", "originals", start, layout);
    }
}
