using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// The same package rules apply to project builds, library scans, backups and market imports.
internal static class ThemeArchive
{
    internal static Row ReadMetadata(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        if (!SafeZipEntry.ByArchiveName(zip).TryGetValue("theme.toml",out var entry))
            throw new InvalidDataException("缺少 theme.toml");
        if (entry.Length > 4L * 1024 * 1024) throw new InvalidDataException("主题配置过大");
        using var s = entry.Open();
        var config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(PathUtil.ReadContent(s,entry.Length)));
        return TomlMini.GetTable(config, "meta") ?? throw new InvalidDataException("缺少 [meta]");
    }

    internal static (string Name, string Version) Identity(string path)
    {
        if (!File.Exists(path) || !path.EndsWith(".wtheme", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 .wtheme 文件。");
        var meta = ReadMetadata(path);
        var name = TomlMini.GetString(meta, "name");
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("缺少主题名。");
        var version = meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
        return (name!, version);
    }

    private static IEnumerable<string> AssetPaths(object? value)
    {
        if (value is Row dict)
        {
            foreach (var v in dict.Values)
                foreach (var p in AssetPaths(v)) yield return p;
        }
        else if (value is List<object?> list)
        {
            foreach (var item in list)
                foreach (var p in AssetPaths(item)) yield return p;
        }
        else if (value is string s)
        {
            var relative = PathUtil.ToPosix(s);
            if (!relative.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)) yield break;
            yield return SafeZipEntry.FilePath(relative);
        }
    }

    internal static void BuildProject(string folder, string targetZip)
    {
        var source = Path.Combine(folder, "theme.toml");
        if (!PathUtil.IsDirectPath(source)) throw new InvalidDataException("主题配置路径无效。");
        var raw = File.ReadAllBytes(source);
        var modified = File.GetLastWriteTime(source);
        var config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(raw));
        var meta = TomlMini.GetTable(config, "meta") ?? throw new InvalidDataException("缺少 [meta]");

        var manifest = new StringBuilder("[package]\nformat_version = 1\nkind = \"theme\"\n");
        foreach (var field in new[] { "name", "author", "version" })
        {
            var val = meta.TryGetValue(field, out var v) ? v?.ToString() ?? "" : "";
            manifest.Append(field).Append(" = ").Append(TomlMini.FormatString(val)).Append('\n');
        }

        foreach (var key in ProjectMeta.LicenseKeys)
            if (TomlMini.GetString(meta, key) is { Length: > 0 } value)
                manifest.Append(key).Append(" = ").Append(TomlMini.FormatString(value)).Append('\n');

        var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in config)
        {
            if (kv.Key == "meta") continue;
            foreach (var p in AssetPaths(kv.Value)) refs.Add(p);
        }
        if (File.Exists(Path.Combine(folder, "preview.png"))) refs.Add("preview.png");

        using var zip = ZipFile.Open(targetZip, ZipArchiveMode.Create);
        WriteEntry(zip, "package.toml", new UTF8Encoding(false).GetBytes(manifest.ToString()), modified);
        WriteEntry(zip, "theme.toml", raw, modified);
        foreach (var r in refs.OrderBy(x => x, StringComparer.Ordinal))
        {
            var file = Path.Combine(folder, r.Replace('/', '\\'));
            if (!File.Exists(file) || !PathUtil.IsDirectPath(file) || !PathUtil.IsRelativeTo(file, folder))
                throw new InvalidDataException($"素材缺失或路径无效：{r}");
            zip.CreateEntryFromFile(file, r, CompressionLevel.Optimal);
        }
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] data, DateTime modified)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        // 核对和执行重装会分别制包，越界时不能让 ZIP 默认使用本次制包的时间。
        entry.LastWriteTime = modified.Year is >= 1980 and <= 2107 ? modified : new DateTime(1980, 1, 1);
        using var s = entry.Open();
        s.Write(data, 0, data.Length);
    }

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++)
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            table[i] = c;
        }
        return table;
    }

    private static List<(string Name, uint Crc32)> ReadCentralDirectoryCrcs(FileStream fs, int maxEntries)
    {
        using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
        byte[] ReadBlock(int size)
        {
            var bytes = br.ReadBytes(size);
            if (bytes.Length != size) throw new InvalidDataException("主题包校验失败：ZIP 目录不完整。");
            return bytes;
        }
        long len = fs.Length;
        if (len < 22) throw new InvalidDataException("主题包校验失败：不是有效的 ZIP 文件。");

        int searchLen = (int)Math.Min(len, 65557);
        fs.Position = len - searchLen;
        var tail = ReadBlock(searchLen);
        int eocdIdx = -1;
        for (int i = searchLen - 22; i >= 0; i--)
        {
            if (tail[i] == 0x50 && tail[i + 1] == 0x4B && tail[i + 2] == 0x05 && tail[i + 3] == 0x06
                && i + 22 + BitConverter.ToUInt16(tail, i + 20) == searchLen)
            {
                eocdIdx = i;
                break;
            }
        }
        if (eocdIdx < 0) throw new InvalidDataException("主题包校验失败：缺少 ZIP 目录结尾。");

        ulong totalEntries = BitConverter.ToUInt16(tail, eocdIdx + 10);
        ulong cdSize = BitConverter.ToUInt32(tail, eocdIdx + 12);
        ulong cdOffset = BitConverter.ToUInt32(tail, eocdIdx + 16);
        long eocdFilePos = len - searchLen + eocdIdx;
        ulong limit = (ulong)eocdFilePos;

        if (totalEntries == ushort.MaxValue || cdOffset == uint.MaxValue || cdSize == uint.MaxValue)
        {
            if (eocdFilePos < 20) throw new InvalidDataException("主题包校验失败：ZIP64 定位器无效。");
            fs.Position = eocdFilePos - 20;
            var loc = ReadBlock(20);
            if (BitConverter.ToUInt32(loc, 0) != 0x07064b50u)
                throw new InvalidDataException("主题包校验失败：缺少 ZIP64 定位器。");
            ulong z64Pos = BitConverter.ToUInt64(loc, 8);
            if (limit < 76 || z64Pos > limit - 76)
                throw new InvalidDataException("主题包校验失败：ZIP64 目录越界。");
            fs.Position = (long)z64Pos;
            var z64 = ReadBlock(56);
            var recordSize = BitConverter.ToUInt64(z64, 4);
            if (BitConverter.ToUInt32(z64, 0) != 0x06064b50u || recordSize < 44 || recordSize > limit - 32 - z64Pos)
                throw new InvalidDataException("主题包校验失败：ZIP64 目录无效。");
            limit = z64Pos;
            totalEntries = BitConverter.ToUInt64(z64, 32);
            cdSize = BitConverter.ToUInt64(z64, 40);
            cdOffset = BitConverter.ToUInt64(z64, 48);
        }

        if (cdOffset > limit || cdSize > limit - cdOffset || totalEntries > cdSize / 46 || totalEntries > int.MaxValue)
            throw new InvalidDataException("主题包校验失败：ZIP 目录越界。");
        if (totalEntries > (ulong)maxEntries)
            throw new InvalidDataException("主题包超出清风支持的文件数量。");
        long end = (long)(cdOffset + cdSize);
        fs.Position = (long)cdOffset;
        var result = new List<(string Name, uint Crc32)>((int)Math.Min(totalEntries, 100000UL));
        for (ulong i = 0; i < totalEntries; i++)
        {
            if (end - fs.Position < 46) throw new InvalidDataException("主题包校验失败：ZIP 目录项不完整。");
            var header = ReadBlock(46);
            if (BitConverter.ToUInt32(header, 0) != 0x02014b50u) throw new InvalidDataException("主题包校验失败：ZIP 目录项无效。");
            ushort flags = BitConverter.ToUInt16(header, 8);
            uint crc = BitConverter.ToUInt32(header, 16);
            ushort nameLen = BitConverter.ToUInt16(header, 28);
            ushort extraLen = BitConverter.ToUInt16(header, 30);
            ushort commentLen = BitConverter.ToUInt16(header, 32);
            if (nameLen + extraLen + commentLen > end - fs.Position)
                throw new InvalidDataException("主题包校验失败：ZIP 目录项越界。");
            var nameBytes = ReadBlock(nameLen);
            var enc = (flags & 0x0800) != 0 ? Encoding.UTF8 : Encoding.Default;
            var name = enc.GetString(nameBytes);
            fs.Position += extraLen + commentLen;
            result.Add((name, crc));
        }
        if (fs.Position != end) throw new InvalidDataException("主题包校验失败：ZIP 目录大小不符。");
        return result;
    }

    internal static void VerifyZipIntegrity(string zipPath)
    {
        using var fs = File.Open(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        VerifyZipIntegrity(fs, int.MaxValue, long.MaxValue);
    }

    internal static void VerifyZipIntegrity(FileStream fs, int maxEntries, long remainingBytes)
    {
        var expected = ReadCentralDirectoryCrcs(fs, maxEntries);
        fs.Position = 0;
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
        SafeZipEntry.ByArchiveName(zip);
        if (zip.Entries.Count != expected.Count)
            throw new InvalidDataException("主题包校验失败：ZIP 目录项数量不一致。");
        var buf = new byte[65536];
        for (int i = 0; i < zip.Entries.Count; i++)
        {
            var entry = zip.Entries[i];
            if (entry.Length < 0 || entry.Length > remainingBytes)
                throw new InvalidDataException("主题包超出清风支持的大小。");
            var (cdName, expectedCrc) = expected[i];
            if (entry.FullName != cdName)
                throw new InvalidDataException($"主题包校验失败：ZIP 目录项不匹配 ({entry.FullName})。");
            uint crc = 0xFFFFFFFFu;
            using var s = entry.Open();
            int n;
            long actualSize = 0;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                if (n > entry.Length - actualSize) throw new InvalidDataException("主题包校验失败：文件超出声明大小。");
                actualSize += n;
                for (int b = 0; b < n; b++)
                    crc = Crc32Table[(crc ^ buf[b]) & 0xFF] ^ (crc >> 8);
            }
            uint actualCrc = ~crc;
            if (actualCrc != expectedCrc || actualSize != entry.Length)
                throw new InvalidDataException($"主题包校验失败：文件已损坏 ({entry.FullName})。");
            remainingBytes -= actualSize;
        }
    }
}
