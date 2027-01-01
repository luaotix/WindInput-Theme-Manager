using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// A confirmation is valid only for this exact installed folder, version and file set.
internal sealed record InstalledTheme(string Folder, Dictionary<string, byte[]> Files, string Version)
{
    public bool Matches(InstalledTheme other)
    {
        if (!string.Equals(Folder, other.Folder, StringComparison.OrdinalIgnoreCase)) return false;
        if (Version != other.Version || Files.Count != other.Files.Count) return false;
        foreach (var kv in Files)
        {
            if (!other.Files.TryGetValue(kv.Key, out var ob) || !PathUtil.BytesEqual(kv.Value, ob))
                return false;
        }
        return true;
    }

    private static string InstalledFolder(Row row)
    {
        var dir = Json.GetString(row, "dir") ?? "";
        var name = Json.GetString(row, "name") ?? "";
        if (!PathUtil.IsAbsolute(dir)
            || PathUtil.FileName(dir) != name
            || !PathUtil.IsDirectPath(dir)
            || !File.Exists(Path.Combine(dir, "theme.toml")))
            throw new InvalidOperationException("清风未确认安装目录，已保留主题。");
        return PathUtil.TrimEndSep(dir);
    }

    // Uninstall targets the installed ID. A market theme's display name can differ from it.
    internal static InstalledTheme CaptureFiles(WindClient wind, string key)
    {
        var row = wind.InstalledInfo(key);
        if (row == null || Json.GetBool(row, "builtin") != false || Json.GetString(row, "name") != key)
            throw new InvalidOperationException("无法确认用户主题，已保留原版。");
        var folder = InstalledFolder(row);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in InstalledFiles(folder))
            files.Add(PathUtil.RelativePath(folder, file), PathUtil.Sha256File(file));
        return new InstalledTheme(folder, files, "");
    }

    internal static InstalledTheme Capture(WindClient wind, string key, string? expectedName = null)
    {
        var installed = CaptureFiles(wind, key);
        var config = TomlMini.Parse(PathUtil.ReadUtf8Lenient(Path.Combine(installed.Folder, "theme.toml")));
        var meta = TomlMini.GetTable(config, "meta") ?? throw new InvalidDataException("缺少 [meta]");
        if (TomlMini.GetString(meta, "name") != (expectedName ?? key))
            throw new InvalidOperationException("主题名与安装 ID 不符，保留原版。");
        var ver = meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
        return installed with { Version = ver };
    }

    private static IEnumerable<string> InstalledFiles(string folder)
    {
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.Count > 0)
        {
            foreach (var entry in new DirectoryInfo(pending.Pop()).EnumerateFileSystemInfos())
            {
                if (!PathUtil.IsDirectPath(entry.FullName))
                    throw new InvalidOperationException("安装目录含重定向，已保留主题。");
                if (entry is DirectoryInfo) pending.Push(entry.FullName);
                else yield return entry.FullName;
            }
        }
    }

    internal static void VerifyBackup(Row row, string backupZip)
    {
        var folder = InstalledFolder(row);
        using var zip = ZipFile.OpenRead(backupZip);
        var entries = SafeZipEntry.ByDiskPath(zip);
        foreach (var file in InstalledFiles(folder))
        {
            var rel = PathUtil.RelativePath(folder, file);
            if (entries.TryGetValue(rel, out var entry))
            {
                using var zs = entry.Open();
                if (PathUtil.BytesEqual(PathUtil.Sha256Stream(zs), PathUtil.Sha256File(file)))
                    continue;
            }
            throw new InvalidOperationException($"备份未完整包含 {rel}，已保留主题。");
        }
    }

    internal void VerifyImport(InstalledTheme after, string pkgPath)
    {
        using var zip = ZipFile.OpenRead(pkgPath);
        var entries = SafeZipEntry.ByDiskPath(zip);
        if (!string.Equals(after.Folder, Folder, StringComparison.OrdinalIgnoreCase) || !entries.ContainsKey("theme.toml"))
            throw new InvalidOperationException("主题文件不完整。");
        foreach (var pair in entries)
        {
            var path = pair.Key;
            if (path.EndsWith("/", StringComparison.Ordinal)) continue;
            if (!path.Equals("theme.toml", StringComparison.OrdinalIgnoreCase) &&
                !path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)) continue;
            if (!after.Files.TryGetValue(path, out var digest))
                throw new InvalidOperationException("主题文件不完整。");
            using var s = pair.Value.Open();
            if (!PathUtil.BytesEqual(PathUtil.Sha256Stream(s), digest))
                throw new InvalidOperationException("安装内容与主题包不一致。");
        }
    }
}
