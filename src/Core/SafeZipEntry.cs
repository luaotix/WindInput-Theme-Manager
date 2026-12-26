using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Wtm.Core;

// Reject Windows aliases before any lookup, even when just reading a cover or the manifest.
internal static class SafeZipEntry
{
    internal static string FilePath(string name)
    {
        var path = PathUtil.ToPosix(name);
        foreach (var part in path.Split('/')) PathUtil.SafePart(part);
        return path;
    }

    internal static Dictionary<string, ZipArchiveEntry> ByArchiveName(ZipArchive zip) => Index(zip, false);
    internal static Dictionary<string, ZipArchiveEntry> ByDiskPath(ZipArchive zip) => Index(zip, true);

    private static Dictionary<string, ZipArchiveEntry> Index(ZipArchive zip, bool diskPaths)
    {
        // Keep archive spelling for config/manifest editing. Disk verification uses
        // the same Windows paths regardless of ZIP separator or filename casing.
        var entries = new Dictionary<string, ZipArchiveEntry>(diskPaths ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            string path = PathUtil.ToPosix(entry.FullName);
            bool directory = path.EndsWith("/", StringComparison.Ordinal);
            string name = directory ? path.Substring(0, path.Length - 1) : path;
            if (directory && entry.Length != 0)
                throw new InvalidDataException("主题包内的目录含有文件内容。");
            try
            {
                FilePath(name);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException($"主题包内的文件路径无效：{entry.FullName}。", ex);
            }
            if (!names.Add(name)) throw new InvalidDataException($"主题包内有重复文件名：{entry.FullName}。");
            if (!directory) files.Add(name);
            entries.Add(diskPaths ? path : entry.FullName, entry);
        }
        foreach (var name in names)
        {
            for (int end = name.IndexOf('/'); end >= 0; end = name.IndexOf('/', end + 1))
                if (files.Contains(name.Substring(0, end)))
                    throw new InvalidDataException("主题包内的文件与目录同名。");
        }
        return entries;
    }
}
