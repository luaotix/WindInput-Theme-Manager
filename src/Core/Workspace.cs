using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Wtm.Core;

/// <summary>
/// Tracks user-selected independent directories and verifies
/// every read/write stays inside an enabled root without reparse redirection.
/// </summary>
public sealed class Workspace
{
    public static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["projects"] = "主题工程",
        ["originals"] = "原稿素材",
        ["packages"] = "成品包",
        ["archive"] = "已停做",
        ["drafts"] = "试作图片",
    };

    public Dictionary<string, string> Roots { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> DisplayLabels { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> FolderRoles { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, object?> Options { get; } = new(StringComparer.Ordinal);
    public List<string> Exclude { get; } = new();

    public Workspace(Dictionary<string, object?>? values, bool validate = false)
    {
        if (values == null) throw new ArgumentException("工作区设置无效。");

        var disabledList = new List<string>();
        if (values.TryGetValue("disabled", out var rawDisabled) && rawDisabled != null)
        {
            var arr = Json.AsArray(rawDisabled) ?? throw new ArgumentException("忽略选项无效。");
            foreach (var item in arr)
            {
                if (item is not string s || !Labels.ContainsKey(s))
                    throw new ArgumentException("忽略选项无效。");
                disabledList.Add(s);
            }
        }
        Options["disabled"] = disabledList;

        string DirectoryPath(object? raw)
        {
            var text = PathUtil.InputPath(raw?.ToString());
            if (!PathUtil.IsAbsolute(text) || PathUtil.HasDotDotSegment(text) || PathUtil.FileName(text) == null)
                throw new ArgumentException($"请选择具体文件夹，不能使用盘符根目录或相对路径：{text}");
            var full = PathUtil.TrimEndSep(text);
            if (validate && (!Directory.Exists(full) || !PathUtil.IsDirectPath(full)))
                throw new ArgumentException($"目录不存在或已重定向，请重新选择或忽略：{full}");
            return full;
        }

        void Register(string role, string path, string label)
        {
            if (Roots.Values.Any(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"不能重复指定同一个目录：{path}");
            var name = PathUtil.FileName(path) ?? path;
            while (FolderRoles.ContainsKey(name) || string.Equals(name, "@favorites", StringComparison.Ordinal))
                name += " · " + label;
            FolderRoles[name] = role;
            DisplayLabels[name] = label;
            Roots[role] = path;
        }

        var disabledSet = new HashSet<string>(disabledList, StringComparer.Ordinal);
        foreach (var kv in Labels)
        {
            var role = kv.Key;
            var label = kv.Value;
            values.TryGetValue(role, out var rawVal);
            var strVal = rawVal?.ToString() ?? "";
            if (disabledSet.Contains(role))
            {
                Options[role] = strVal;
            }
            else if (!string.IsNullOrEmpty(strVal))
            {
                var path = DirectoryPath(strVal);
                Register(role, path, label);
                Options[role] = path;
            }
        }

        foreach (var key in new[] { "extras", "exclude" })
        {
            var list = new List<string>();
            if (values.TryGetValue(key, out var rawList) && rawList != null)
            {
                var arr = Json.AsArray(rawList) ?? throw new ArgumentException("目录清单无效。");
                foreach (var entry in arr)
                {
                    var s = entry?.ToString() ?? "";
                    if (!string.IsNullOrEmpty(s))
                        list.Add(DirectoryPath(s));
                }
            }
            Options[key] = list;
        }

        var extras = (List<string>)Options["extras"]!;
        for (int i = 0; i < extras.Count; i++)
            Register($"extra{i}", extras[i], "图片目录");

        Exclude.AddRange((List<string>)Options["exclude"]!);
        foreach (var role in disabledList)
        {
            if (!values.TryGetValue(role, out var rawVal) || rawVal == null) continue;
            var s = PathUtil.InputPath(rawVal.ToString());
            if (!PathUtil.IsAbsolute(s)) continue;
            // Preserve unfinished input in Options. Only usable paths can exclude a nested subtree.
            string full;
            try { full = PathUtil.TrimEndSep(s); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (Roots.Values.Any(r => !string.Equals(full, r, StringComparison.OrdinalIgnoreCase) && PathUtil.IsRelativeTo(full, r)))
                Exclude.Add(full);
        }

        foreach (var key in new[] { "previewName", "archiveSource" })
        {
            var name = values.TryGetValue(key, out var raw) ? (raw?.ToString() ?? "").Trim() : "";
            if (name.Length > 0)
            {
                try { PathUtil.SafePart(name); }
                catch { throw new ArgumentException("子目录名只能填写单个有效文件夹名称。"); }
            }
            Options[key] = name;
        }
    }

    public static string LegacyRoot(string raw, bool creator)
    {
        if (!PathUtil.IsAbsolute(raw))
            throw new ArgumentException("请选择完整的工程目录。");
        var project = PathUtil.TrimEndSep(raw);
        if (string.Equals(PathUtil.FileName(project), "themes", StringComparison.OrdinalIgnoreCase)
            && !Directory.Exists(Path.Combine(project, "themes")))
        {
            project = Path.GetDirectoryName(project) ?? project;
        }
        if (creator && !Directory.Exists(Path.Combine(project, "themes")))
            throw new ArgumentException("旧版工作区无效。");
        return project;
    }

    public static Workspace Legacy(string? baseDir)
    {
        if (string.IsNullOrEmpty(baseDir))
            return new Workspace(new());
        var root = PathUtil.TrimEndSep(baseDir!);
        return new Workspace(new Dictionary<string, object?>
        {
            ["projects"] = Path.Combine(root, "themes"),
            ["originals"] = Path.Combine(root, "source"),
            ["packages"] = Path.Combine(root, "dist"),
            ["archive"] = Path.Combine(root, "shelved"),
            ["drafts"] = Path.Combine(root, "experiments"),
            ["previewName"] = "previews",
            ["archiveSource"] = "source",
        });
    }

    public static Dictionary<string, string> Detect(string raw, Workspace current)
    {
        if (!PathUtil.IsAbsolute(raw))
            throw new ArgumentException("请选择有效的工作区目录。");
        var root = PathUtil.TrimEndSep(raw);
        if (PathUtil.FileName(root) == null || !Directory.Exists(root) || !PathUtil.IsDirectPath(root))
            throw new ArgumentException("请选择有效的工作区目录。");

        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in current.Roots)
        {
            if (Labels.ContainsKey(kv.Key) && PathUtil.IsRelativeTo(kv.Value, root) && Directory.Exists(kv.Value))
                found[kv.Key] = kv.Value;
        }
        if (found.Count > 0) return found;

        var hasProjects = false;
        var packageDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var folder = stack.Pop();
            string[] files;
            string[] dirs;
            try
            {
                files = Directory.GetFiles(folder);
                dirs = Directory.GetDirectories(folder);
            }
            catch { continue; }

            if (files.Any(f => string.Equals(Path.GetFileName(f), "theme.toml", StringComparison.OrdinalIgnoreCase)))
            {
                hasProjects = true;
                dirs = [];
            }
            if (files.Any(f => f.EndsWith(".wtheme", StringComparison.OrdinalIgnoreCase)))
                packageDirs.Add(folder);

            foreach (var d in dirs)
            {
                var name = Path.GetFileName(d);
                if (!name.StartsWith(".", StringComparison.Ordinal) && !current.Ignored(d) && PathUtil.IsDirectPath(d))
                    stack.Push(d);
            }
        }

        if (hasProjects) return new() { ["projects"] = root };
        if (packageDirs.Count == 1) return new() { ["packages"] = packageDirs.First() };
        return new();
    }

    public string? Role(string relative)
    {
        var head = relative.Split('/')[0];
        return FolderRoles.TryGetValue(head, out var role) ? role : null;
    }

    public string PreviewName => Options.TryGetValue("previewName", out var v) ? v as string ?? "" : "";
    public string ArchiveSource => Options.TryGetValue("archiveSource", out var v) ? v as string ?? "" : "";

    public bool Ignored(string path) => Exclude.Any(ex => PathUtil.IsRelativeTo(path, ex));

    public bool Contains(string path) =>
        Roots.Values.Any(r => PathUtil.IsRelativeTo(path, r)) && !Ignored(path);

    public string Relative(string path)
    {
        var full = PathUtil.TrimEndSep(path);
        if (!Contains(full)) throw new ArgumentException("文件不在启用的工作区内。");
        var role = Roots
            .Where(kv => PathUtil.IsRelativeTo(full, kv.Value))
            .OrderByDescending(kv => PathUtil.SegmentCount(kv.Value))
            .First().Key;
        var displayName = DisplayLabels.Keys.First(n => FolderRoles[n] == role);
        var sub = PathUtil.RelativePath(Roots[role], full);
        return sub == "." ? displayName : $"{displayName}/{sub}";
    }

    public string Resolve(string relative, params string[] allowed)
    {
        var role = Role(relative);
        if (role == null || (allowed.Length > 0 && !allowed.Contains(role, StringComparer.Ordinal)))
            throw new ArgumentException("对应目录未启用。");
        var root = Roots[role];
        var parts = relative.Split('/').Skip(1).ToArray();
        var path = parts.Length == 0 ? root : PathUtil.TrimEndSep(Path.Combine(new[] { root }.Concat(parts).ToArray()));
        if (!PathUtil.IsRelativeTo(path, root) || Ignored(path) || !PathUtil.IsDirectPath(path))
            throw new ArgumentException("工作区路径已变化，请刷新。");
        return path;
    }

    public IEnumerable<(string Folder, List<string> Files, List<string> Dirs)> Walk(string role)
    {
        if (!Roots.TryGetValue(role, out var root)) yield break;
        if (!Directory.Exists(root) || !PathUtil.IsDirectPath(root) || Ignored(root)) yield break;

        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var folder = stack.Pop();
            List<string> files;
            List<string> subDirs;
            try
            {
                files = Directory.GetFiles(folder).Select(Path.GetFileName).Where(n => n != null).Cast<string>().OrderBy(n => n, StringComparer.Ordinal).ToList();
                subDirs = Directory.GetDirectories(folder)
                    .Where(d =>
                    {
                        var name = Path.GetFileName(d);
                        return !name.StartsWith(".", StringComparison.Ordinal)
                               && !Roots.Values.Any(r => string.Equals(r, d, StringComparison.OrdinalIgnoreCase))
                               && !Ignored(d)
                               && PathUtil.IsDirectPath(d);
                    })
                    .Select(Path.GetFileName)
                    .Where(n => n != null)
                    .Cast<string>()
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToList();
            }
            catch { continue; }

            // A caller can clear subDirs at an identified project root to skip its descendants.
            yield return (folder, files, subDirs);
            // Push in reverse so DFS pops in sorted order.
            for (int i = subDirs.Count - 1; i >= 0; i--)
                stack.Push(Path.Combine(folder, subDirs[i]));
        }
    }
}
