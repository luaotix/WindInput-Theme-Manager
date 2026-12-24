using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Wtm.Core;

/// <summary>
/// Port of theme_actions.py. Builds confirmation plans and executes install, overwrite,
/// backup, and uninstall operations with SHA-256 verification before destructive steps.
/// </summary>
public sealed class ThemeActions
{
    private static readonly Regex SafeVerRegex = new(@"[^0-9a-zA-Z.+_-]", RegexOptions.Compiled);

    private sealed record ReplacementState(string Folder, Dictionary<string, byte[]> Files, string Version)
    {
        public bool Matches(ReplacementState other)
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
    }

    private sealed record Job(string Key, string? Source, byte[]? Stamp, ReplacementState? Previous, MarketCatalog.Entry? Market);
    internal MarketDownload Downloader { get; set; } = new();

    private readonly Manager _lib;
    private readonly Dictionary<string, Job> _jobs = new(StringComparer.Ordinal);
    private string _action = "";
    private WindClient? _wind;
    private string? _folder;

    public ThemeActions(Manager lib) => _lib = lib;

    public void Clear(IEnumerable<string>? tokens=null)
    {
        if (tokens == null) _jobs.Clear();
        else foreach (var token in tokens) _jobs.Remove(token);
    }

    private void Guard()
    {
        if (_lib.Room.Original != null || _lib.GetPref("trial") != null)
            throw new InvalidOperationException("请先退出临时试打。");
    }

    public static (string Name, string Version) PackageMeta(string path)
    {
        if (!File.Exists(path) || !path.EndsWith(".wtheme", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 .wtheme 文件。");
        var meta = Works.ReadPackageMeta(path);
        var name = TomlMini.GetString(meta, "name");
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("缺少主题名。");
        var version = meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
        return (name!, version);
    }

    private static IEnumerable<string> AssetPaths(object? value)
    {
        if (value is Dictionary<string, object?> dict)
        {
            foreach (var v in dict.Values)
                foreach (var p in AssetPaths(v)) yield return p;
        }
        else if (value is List<object?> list)
        {
            foreach (var item in list)
                foreach (var p in AssetPaths(item)) yield return p;
        }
        else if (value is string s && s.StartsWith("assets/", StringComparison.Ordinal))
        {
            foreach (var part in s.Split('/')) PathUtil.SafePart(part);
            yield return s;
        }
    }

    public static void BuildProject(string folder, string targetZip)
    {
        var source = Path.Combine(folder, "theme.toml");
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

        var refs = new HashSet<string>(StringComparer.Ordinal);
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

    private string ProjectSource(Dictionary<string, object?> item)
    {
        var pr = item.TryGetValue("project", out var po) ? po as Dictionary<string, object?> : null;
        if (!_lib.Creator || string.IsNullOrEmpty(_lib.WorkspacePath()) || pr == null)
            throw new InvalidOperationException("没有可用的主题工程，请从文件导入。");
        var targetVer = pr.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
        if (pr.TryGetValue("packages", out var pkObj) && pkObj is List<Dictionary<string, object?>> list)
        {
            var pkg = list.FirstOrDefault(p => p["version"]?.ToString() == targetVer);
            if (pkg != null)
            {
                bool shelved = pr.TryGetValue("shelved", out var sh) && sh is true;
                var path = _lib.Layout.Resolve(pkg["path"]!.ToString()!, shelved ? "archive" : "packages");
                if (PackageMeta(path) != (item["id"]!.ToString()!, targetVer))
                    throw new InvalidOperationException("留存包与主题或版号不符，请刷新。");
                return path;
            }
        }
        return Works.ProjectFolder(item["id"]!.ToString()!, pr, _lib.Layout);
    }

    internal static string ExportStem(string key,string version) =>
        key + (version.Length > 0 ? "-v" + SafeVerRegex.Replace(version, "_") : "");

    internal static bool MatchesExportName(string path,string key,string version)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var stem = ExportStem(key,version);
        return name == stem || (name.StartsWith(stem,StringComparison.Ordinal) &&
            Regex.IsMatch(name.Substring(stem.Length),@"\A \([0-9]+\)\z"));
    }

    private static string ExportOne(WindClient wind, string key, string folder, bool removal = false, bool market = false)
    {
        PathUtil.SafePart(key);
        var tempDir = Path.Combine(folder, $".wtm-exp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "export.wtheme");
            if (market)
            {
                var result = Json.AsDict(wind.Exchange("theme.exportPackage",new() { ["slug"]=key,["path"]=path }));
                if (Json.GetBool(result,"ok") != true) throw new InvalidOperationException("清风未确认备份，已保留原版。");
            }
            else wind.Cli("theme", "export", key, path);
            var (_, version) = PackageMeta(path);
            VerifyZipIntegrity(path);
            if (removal && !market) wind.Cli("theme", "preview", path);
            var stem = ExportStem(key,version);
            var dest = Path.Combine(folder, stem + ".wtheme");
            int i = 1;
            while (File.Exists(dest))
            {
                i++;
                dest = Path.Combine(folder, $"{stem} ({i}).wtheme");
            }
            File.Move(path, dest);
            return dest;
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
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

    internal static Dictionary<string, ZipArchiveEntry> UniqueEntries(ZipArchive zip)
    {
        // Reject collisions on Windows, but keep exact spelling for backup verification.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            if (!names.Add(entry.FullName.Replace('\\', '/')))
                throw new InvalidDataException($"主题包内有重复文件名：{entry.FullName}。");
            entries.Add(entry.FullName, entry);
        }
        return entries;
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

    public static void VerifyZipIntegrity(string zipPath)
    {
        using var fs = File.Open(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        VerifyZipIntegrity(fs, int.MaxValue, long.MaxValue);
    }

    internal static void VerifyZipIntegrity(FileStream fs, int maxEntries, long remainingBytes)
    {
        var expected = ReadCentralDirectoryCrcs(fs, maxEntries);
        fs.Position = 0;
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
        UniqueEntries(zip);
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

    private static string InstalledFolder(Dictionary<string, object?> row)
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

    private static ReplacementState GetReplacementState(WindClient wind, string key, string? expectedName = null)
    {
        var row = wind.InstalledInfo(key);
        if (row == null || Json.GetBool(row, "builtin") != false || Json.GetString(row, "name") != key)
            throw new InvalidOperationException("无法确认用户主题，不能覆盖。");
        var folder = InstalledFolder(row);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            if (!PathUtil.IsDirectPath(file))
                throw new InvalidOperationException("安装目录含重定向，不能覆盖。");
            files[PathUtil.RelativePath(folder, file)] = PathUtil.Sha256File(file);
        }
        var config = TomlMini.Parse(PathUtil.ReadUtf8Lenient(Path.Combine(folder, "theme.toml")));
        var meta = TomlMini.GetTable(config, "meta") ?? throw new InvalidDataException("缺少 [meta]");
        if (TomlMini.GetString(meta, "name") != (expectedName ?? key))
            throw new InvalidOperationException("主题名与安装 ID 不符，保留原版。");
        var ver = meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
        return new ReplacementState(folder, files, ver);
    }

    private static void VerifyInstalled(Dictionary<string, object?> row, string backupZip)
    {
        var folder = InstalledFolder(row);
        using var zip = ZipFile.OpenRead(backupZip);
        var entries = UniqueEntries(zip);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var rel = PathUtil.RelativePath(folder, file);
            if (!PathUtil.IsDirectPath(file))
                throw new InvalidOperationException("安装目录含重定向，已保留主题。");
            if (entries.TryGetValue(rel, out var entry))
            {
                using var zs = entry.Open();
                if (PathUtil.BytesEqual(PathUtil.Sha256Stream(zs), PathUtil.Sha256File(file)))
                    continue;
            }
            throw new InvalidOperationException($"备份未完整包含 {rel}，已保留主题。");
        }
    }

    private static void Check(string action, string key, Dictionary<string, Dictionary<string, object?>> rows, string current)
    {
        if (action == "install")
        {
            if (rows.Keys.Any(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("已安装，不覆盖。");
            return;
        }
        if (!rows.TryGetValue(key, out var row))
            throw new InvalidOperationException("未安装。");
        if (action is "remove" or "reinstall")
        {
            if (row["builtin"] is true) throw new InvalidOperationException("内置主题不能卸载。");
            if (current == key) throw new InvalidOperationException("正在使用，请先换用其他主题。");
        }
    }

    public Dictionary<string, object?> Plan(string action, List<string>? keys = null, List<string>? files = null, string? folder = null)
    {
        _jobs.Clear();
        Guard();
        bool hasFiles = files is { Count: > 0 };
        bool hasKeys = keys is { Count: > 0 };
        if (action == "reinstall")
        {
            if (keys?.Count != 1 || files is { Count: > 1 }) throw new ArgumentException("一次只能重装一款主题。");
            SwitchGate.Check(_lib);
            // A selected file supplies the package, never the target ID.
            hasFiles = false;
        }
        else if (action is not ("install" or "remove" or "backup" or "update") || (hasFiles && (hasKeys || action != "install")))
            throw new ArgumentException("无效的主题操作。");
        if (action == "update") SwitchGate.Check(_lib);

        _action = action;
        _wind = _lib.Wind;
        _folder = null;
        if (action == "backup")
        {
            if (!PathUtil.IsAbsolute(folder) || !Directory.Exists(folder!))
                throw new ArgumentException("请选择备份目录。");
            _folder = PathUtil.TrimEndSep(folder!);
        }
        else if (action is "remove" or "reinstall")
        {
            _folder = Path.Combine(_lib.Profile, "Backups", "Uninstalled", DateTime.Now.ToString("yyyyMMdd-HHmmss-ffffff"));
        }

        var (rows, current) = action == "update" ? (_lib.Items,_lib.Current ?? "") : _wind.Listing();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<Dictionary<string, object?>>();
        var skipped = new List<Dictionary<string, object?>>();

        var requestedList = (hasFiles ? files! : (keys ?? new())).Distinct(StringComparer.Ordinal);
        foreach (var requested in requestedList)
        {
            var label = hasFiles ? Path.GetFileName(requested) : requested;
            try
            {
                string? source = null;
                string key, version;
                Dictionary<string, object?>? item = null;
                if (hasFiles)
                {
                    source = requested;
                    (key, version) = PackageMeta(source);
                }
                else
                {
                    if (!_lib.Items.TryGetValue(requested, out item))
                        throw new InvalidOperationException("主题列表已变化，请刷新。");
                    key = item["id"]!.ToString()!;
                    version = item.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
                    bool isInst = item.TryGetValue("installed", out var ins) && ins is true;
                    if (action == "install" && isInst) throw new InvalidOperationException("已安装，不覆盖。");
                    if (action != "install" && !isInst) throw new InvalidOperationException("未安装。");
                }
                if (!seen.Add(key)) throw new InvalidOperationException("已选择同名主题。");

                ReplacementState? previous = null;
                MarketCatalog.Entry? market = null;
                if (action == "update")
                {
                    market = _lib.Market.Find(item!) ?? throw new InvalidOperationException("没有匹配的市场主题。");
                    previous = GetReplacementState(_wind,key,market.Name);
                    if (previous.Version != version || !MarketCatalog.Newer(market.Version,previous.Version))
                        throw new InvalidOperationException("本地版本已变化或无需更新，请刷新主题库。");
                    version = market.Version;
                }
                else if (hasFiles && rows.TryGetValue(key, out var existingRow))
                {
                    if (existingRow["builtin"] is true) throw new InvalidOperationException("内置主题不能覆盖。");
                    previous = GetReplacementState(_wind, key);
                }
                else
                {
                    Check(action, key, rows, current);
                }
                if (action == "install" && !hasFiles)
                    source = ProjectSource(item!);

                var token = GroupPhrase.RandomHex16();
                byte[]? stamp = null;
                if (action == "reinstall")
                {
                    previous = GetReplacementState(_wind, key);
                    var fromProject = _lib.Creator && ProjectMeta.IsSource(item!);
                    source = fromProject ? Path.GetDirectoryName(ThemeConfig.Source(_lib.Layout, _wind, item!))! :
                        files?.SingleOrDefault() ?? throw new InvalidOperationException("请选择同名主题包。");
                    if (fromProject && files?.Count > 0 || !fromProject && !File.Exists(source))
                        throw new InvalidOperationException("重装来源已变化，请重新确认。");
                    (version, stamp) = WithPackage(source, pkg =>
                    {
                        var target = PackageMeta(pkg);
                        if (target.Name != key) throw new InvalidOperationException("主题名称与安装 ID 不一致，不能重装。");
                        return (target.Version, PathUtil.Sha256File(pkg));
                    });
                }
                else if (source != null)
                    stamp = PathUtil.Sha256File(File.Exists(source) ? source : Path.Combine(source, "theme.toml"));
                _jobs[token] = new Job(key, source, stamp, previous, market);

                var origin = source != null ? (Directory.Exists(source) ? "工程临时制包" : Path.GetFileName(source)) : "";
                var entry = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["token"] = token,
                    ["key"] = key,
                    ["version"] = version,
                    ["origin"] = origin
                };
                if (market != null)
                {
                    entry["market"]=true;
                    entry["bytes"]=market.Bytes;
                    entry["origin"]=market.Name == key ? "" : market.Name;
                }
                if (previous != null)
                {
                    _folder ??= Path.Combine(_lib.Profile, "Backups", "Overwritten", DateTime.Now.ToString("yyyyMMdd-HHmmss-ffffff"));
                    entry["replace"] = true;
                    entry["previous"] = previous.Version;
                    entry["active"] = current == key;
                }
                entries.Add(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                           or InvalidDataException or InvalidOperationException or TimeoutException)
            {
                skipped.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["key"] = label,
                    ["error"] = ex.Message
                });
            }
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["entries"] = entries,
            ["skipped"] = skipped,
            ["folder"] = _folder ?? ""
        };
    }

    public string Execute(string token, bool overwrite = false)
    {
        if (!_jobs.TryGetValue(token, out var job) || !ReferenceEquals(_wind, _lib.Wind))
            throw new InvalidOperationException("请重新确认主题清单。");
        _jobs.Remove(token);
        Guard();
        if (_action == "reinstall")
        {
            if (!overwrite || job.Previous == null) throw new InvalidOperationException("请确认重装。");
            return WithPackage(job.Source!, pkg =>
            {
                if (!PathUtil.BytesEqual(PathUtil.Sha256File(pkg), job.Stamp!) || PackageMeta(pkg).Name != job.Key)
                    throw new InvalidOperationException("待安装的配置或素材已变化，请重新确认。");
                VerifyZipIntegrity(pkg);
                _wind!.Cli("theme", "preview", pkg);
                return SwitchGate.Enter(() => Reinstall(job, pkg));
            });
        }
        if (job.Market is { } market)
        {
            if (!overwrite || job.Previous == null) throw new InvalidOperationException("未确认更新，已保留原版。");
            SwitchGate.Check(_lib);
            if (!_lib.Items.TryGetValue(job.Key,out var item) || _lib.Market.Find(item) != market ||
                !GetReplacementState(_wind!,job.Key,market.Name).Matches(job.Previous))
                throw new InvalidOperationException("主题或市场目录已变化，请重新确认。");
            return Downloader.Install(market,pkg =>
            {
                var preview = Json.AsDict(_wind!.Exchange("theme.previewPackage",new() { ["path"]=pkg }));
                if (Json.GetString(preview,"display_name") != market.Name || Json.GetString(preview,"version") != market.Version)
                    throw new InvalidOperationException("清风未确认目标主题和版本，未安装。");
                return SwitchGate.Enter(() =>
                {
                    SwitchGate.Check(_lib);
                    return Replace(job.Key,pkg,job.Previous,market);
                });
            });
        }
        var (rows, current) = _wind!.Listing();
        if (job.Previous != null)
        {
            if (!overwrite) throw new InvalidOperationException("未确认覆盖，已保留原版。");
            if (!rows.TryGetValue(job.Key, out var r) || r["builtin"] is true || !GetReplacementState(_wind, job.Key).Matches(job.Previous))
                throw new InvalidOperationException("已安装的主题有变化，请重新确认。");
        }
        else
        {
            Check(_action, job.Key, rows, current);
        }

        if (_action == "install")
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"wtm-inst-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmp);
            try
            {
                var pkg = Path.Combine(tmp, "install.wtheme");
                byte[] actual;
                if (Directory.Exists(job.Source!))
                {
                    if (!PathUtil.IsDirectPath(job.Source!) || !PathUtil.IsDirectPath(Path.Combine(job.Source!, "theme.toml")))
                        throw new InvalidOperationException("工程路径已变化。");
                    BuildProject(job.Source!, pkg);
                    using var zip = ZipFile.OpenRead(pkg);
                    using var s = zip.GetEntry("theme.toml")!.Open();
                    actual = PathUtil.Sha256Stream(s);
                }
                else
                {
                    File.Copy(job.Source!, pkg, overwrite: true);
                    actual = PathUtil.Sha256File(pkg);
                }
                if (job.Stamp == null || !PathUtil.BytesEqual(actual, job.Stamp) || PackageMeta(pkg).Name != job.Key)
                    throw new InvalidOperationException("待安装内容已变化，请重新确认。");
                _wind.Cli("theme", "preview", pkg);
                if (job.Previous != null)
                    return Replace(job.Key, pkg, job.Previous);
                _wind.Cli("theme", "import", pkg);
            }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch { }
            }
            var (after, _) = _wind.Listing();
            if (!after.Any(kv => !rows.ContainsKey(kv.Key) && (kv.Key == job.Key || kv.Value["display_name"]?.ToString() == job.Key)))
                throw new InvalidOperationException("清风未确认安装结果，请刷新。");
            return "";
        }

        if (_action == "backup")
            return ExportOne(_wind, job.Key, _folder!);

        Directory.CreateDirectory(_folder!);
        var backup = ExportOne(_wind, job.Key, _folder!, removal: true);
        var info = _wind.InstalledInfo(job.Key);
        if (info == null || Json.GetBool(info, "builtin") != false)
            throw new InvalidOperationException("未能确认用户主题。");
        VerifyInstalled(info, backup);
        Guard();
        var (r2, cur2) = _wind.Listing();
        Check("remove", job.Key, r2, cur2);
        _wind.RemoveTheme(job.Key);
        if (_wind.Listing().Items.ContainsKey(job.Key))
            throw new InvalidOperationException("清风列表中仍存在该主题，请刷新核对。");
        return backup;
    }

    // Build twice so changes to referenced assets also invalidate the confirmation.
    private static T WithPackage<T>(string source, Func<string, T> use)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"wtm-reinstall-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var pkg = Path.Combine(dir, "install.wtheme");
            if (!PathUtil.IsDirectPath(source)) throw new InvalidOperationException("重装来源已变化。");
            if (Directory.Exists(source))
            {
                if (!PathUtil.IsDirectPath(Path.Combine(source, "theme.toml")))
                    throw new InvalidOperationException("工程配置已重定向。");
                BuildProject(source, pkg);
            }
            else
            {
                if (!source.EndsWith(".wtheme", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请选择 .wtheme 文件。");
                File.Copy(source, pkg);
            }
            return use(pkg);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private string Reinstall(Job job, string pkg)
    {
        var key = job.Key;
        var previous = job.Previous!;
        var wind = _wind!;
        void CheckOriginal()
        {
            SwitchGate.Check(_lib);
            var (rows, current) = wind.Listing();
            if (string.IsNullOrEmpty(current)) throw new InvalidOperationException("无法确认当前主题。");
            Check("reinstall", key, rows, current);
            if (!GetReplacementState(wind, key).Matches(previous))
                throw new InvalidOperationException("已安装内容已变化，请重新确认。");
        }
        CheckOriginal();
        if (!PathUtil.IsDirectPath(_folder!)) throw new InvalidOperationException("备份目录无效。");
        Directory.CreateDirectory(_folder!);
        var backup = ExportOne(wind, key, _folder!, removal: true);
        if (PackageMeta(backup) != (key, previous.Version)) throw new InvalidOperationException("原版备份身份不符，已取消重装。");
        var digest = PathUtil.Sha256File(backup);
        VerifyInstalled(wind.InstalledInfo(key) ?? throw new InvalidOperationException("无法核对安装版。"), backup);
        CheckOriginal();
        if (!PathUtil.BytesEqual(PathUtil.Sha256File(pkg), job.Stamp!))
            throw new InvalidOperationException("待安装的临时包已变化。");
        var cacheNotice = "";
        try
        {
            wind.RemoveTheme(key);
            Check("install", key, wind.Listing().Items, "");
            wind.Cli("theme", "import", pkg, "--id", key);
            VerifyImport(GetReplacementState(wind, key), previous, pkg);
            if (!wind.Listing().Items.ContainsKey(key)) throw new InvalidOperationException("清风未列出重装的主题。");
        }
        catch (Exception failure)
        {
            string recovery;
            try
            {
                // Never force an overwrite after a timeout or a concurrent installation.
                if (!wind.Listing().Items.ContainsKey(key) && wind.InstalledInfo(key) == null)
                {
                    if (!PathUtil.BytesEqual(digest, PathUtil.Sha256File(backup)))
                        throw new InvalidOperationException("原版备份发生变化。");
                    wind.Cli("theme", "import", backup, "--id", key);
                }
                recovery = GetReplacementState(wind, key).Matches(previous) ? "已核对原版仍在。" : "请核对当前安装内容。";
            }
            catch (Exception error) { recovery = "未能确认原版恢复。" + error.Message; }
            throw new InvalidOperationException($"重装未能确认。{failure.Message} {recovery} 原版备份在 {backup}", failure);
        }
        finally
        {
            _lib.Examples.Cancel();
            try { _lib.Previews.Clear(key); }
            catch (Exception ex) when (PreviewCache.Unavailable(ex)) { cacheNotice = "预览缓存未清理，请手动刷新。"; }
        }
        return "已重装。" + cacheNotice + "原版备份在 " + backup;
    }

    private static void VerifyImport(ReplacementState after, ReplacementState previous, string pkgPath)
    {
        using var zip = ZipFile.OpenRead(pkgPath);
        var expected = zip.Entries
            .Where(e => e.FullName == "theme.toml" || (e.FullName.StartsWith("assets/", StringComparison.Ordinal) && !e.FullName.EndsWith("/", StringComparison.Ordinal)))
            .ToList();
        if (!string.Equals(after.Folder, previous.Folder, StringComparison.OrdinalIgnoreCase)
            || expected.Any(e => !after.Files.ContainsKey(e.FullName)))
            throw new InvalidOperationException("主题文件不完整。");
        foreach (var e in expected)
        {
            using var s = e.Open();
            if (!PathUtil.BytesEqual(PathUtil.Sha256Stream(s), after.Files[e.FullName]))
                throw new InvalidOperationException("安装内容与主题包不一致。");
        }
    }

    private string Replace(string key, string pkgPath, ReplacementState previous, MarketCatalog.Entry? market = null)
    {
        if (market!=null && !PathUtil.IsDirectPath(_folder!)) throw new InvalidOperationException("备份目录无效，已取消覆盖。");
        Directory.CreateDirectory(_folder!);
        var backup = ExportOne(_wind!, key, _folder!, removal: true, market: market!=null);
        if (PackageMeta(backup).Name != (market?.Name ?? key))
            throw new InvalidOperationException("备份的主题 ID 不匹配，已取消覆盖。");
        var info = _wind!.InstalledInfo(key);
        if (info == null || Json.GetBool(info, "builtin") != false)
            throw new InvalidOperationException("未能确认原版，已取消覆盖。");
        VerifyInstalled(info, backup);
        Guard();
        if (!GetReplacementState(_wind, key,market?.Name).Matches(previous))
            throw new InvalidOperationException("安装内容已变化，已取消覆盖。");
        try
        {
            if (market == null) _wind.Cli("theme", "import", pkgPath, "--id", key, "--force");
            else
            {
                var result = Json.AsDict(_wind.Exchange("theme.importPackage",new() {
                    ["path"]=pkgPath, ["slug"]=key, ["force"]=true,
                    ["origin"]=new { kind="market", market_id=market.Id, version=market.Version }
                }));
                if (Json.GetBool(result,"ok")!=true || Json.GetString(result,"slug")!=key)
                    throw new InvalidOperationException("清风未确认更新。");
            }
            var after = GetReplacementState(_wind, key,market?.Name);
            if (market != null && after.Version != market.Version)
                throw new InvalidOperationException("安装后的版本号与目标版本不符。");
            VerifyImport(after, previous, pkgPath);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"未能确认覆盖结果。{ex.Message} 原版备份在 {backup}", ex);
        }
        return market != null ? $"已更新至 v{market.Version}" : "已覆盖，原版备份在 " + backup;
    }
}
