using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public static partial class Works
{
    public static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".webp", ".jpg", ".jpeg", ".gif", ".avif" };

    public static readonly HashSet<string> AssetExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".webp", ".jpg", ".jpeg", ".gif", ".avif", ".svg", ".bmp", ".ico" };

    public static readonly string[] Categories = ["预览", "过程"];

    private static readonly Regex VersionPrefix = new(@"^[vV]?(\d+\.\d+\.\d+)(?:[-_ ]|$)", RegexOptions.Compiled);
    private static readonly Regex StrictVersion = new(@"^\d+\.\d+\.\d+$", RegexOptions.Compiled);

    internal static bool IsProjectAsset(Workspace layout, string path)
    {
        if (!layout.Roots.TryGetValue("projects", out var root) || !PathUtil.IsRelativeTo(path, root)) return false;
        // A collection or the project itself can be named assets. Only directories below a theme count.
        var parts = PathUtil.RelativePath(root, path).Split('/');
        int lastAsset = Array.FindLastIndex(parts, part => part.Equals("assets", StringComparison.OrdinalIgnoreCase));
        var folder = root;
        for (int i = 0; i <= lastAsset; i++)
        {
            if (File.Exists(Path.Combine(folder, "theme.toml"))) return true;
            folder = Path.Combine(folder, parts[i]);
        }
        return false;
    }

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
                                   && (projectAssets || !name.Equals("assets", StringComparison.OrdinalIgnoreCase) || !IsProjectAsset(layout, d))
                                   && !layout.Roots.Values.Contains(d, StringComparer.OrdinalIgnoreCase)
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

    public static string ProjectFolder(string key, Row? project, Workspace layout) =>
        ProjectFolder(key, project == null ? null : ThemeRows.ReadProject(project), layout);

    internal static string ProjectFolder(string key, ProjectInfo? project, Workspace layout)
    {
        if (project == null || project.Shelved || project.PackageOnly)
            throw new ArgumentException("请先选择有本地工程的主题。");
        var folder = layout.Resolve(project.Path, "projects");
        var configPath = Path.Combine(folder, "theme.toml");
        if (!PathUtil.IsDirectPath(configPath) || !File.Exists(configPath))
            throw new ArgumentException("主题工程已变化或目录被重定向，请刷新后重试。");
        var config = TomlMini.Parse(PathUtil.ReadUtf8Lenient(configPath));
        if (TomlMini.GetString(TomlMini.GetTable(config, "meta"), "name") != key)
            throw new ArgumentException("主题工程已变化或目录被重定向，请刷新后重试。");
        return folder;
    }

    public static string PreviewFolder(string key, Row? project, Workspace layout) =>
        PreviewFolder(key, project == null ? null : ThemeRows.ReadProject(project), layout);

    internal static string PreviewFolder(string key, ProjectInfo? project, Workspace layout)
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
        Row? project,
        Workspace layout) =>
        Preserve(key, version, category, sourcePath, project == null ? null : ThemeRows.ReadProject(project), layout);

    internal static string Preserve(
        string key,
        string version,
        string category,
        string sourcePath,
        ProjectInfo? project,
        Workspace layout)
    {
        var ext = Path.GetExtension(sourcePath);
        if (!Categories.Contains(category, StringComparer.Ordinal)
            || !ImageExtensions.Contains(ext)
            || !File.Exists(sourcePath))
            throw new ArgumentException("请选择 PNG、WebP、JPEG、GIF 或 AVIF 预览图或过程图。");
        if (!string.IsNullOrEmpty(version) && !StrictVersion.IsMatch(version))
            throw new ArgumentException("版本号请填写三段数字或留空。");

        project ??= DiscoverProjects(layout).TryGetValue(key, out var found) ? found : null;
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
}
