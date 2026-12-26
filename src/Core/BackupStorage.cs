using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// Only the four WTM-generated layouts have a retention policy. Other files are counted separately.
public sealed class BackupStorage
{
    private const int PhraseLimit = 100, MetadataLimit = 10;
    private static readonly string[] Managed = ["Phrases","ThemeMetadata",ThemeBackupPolicy.Uninstalled.Category!,ThemeBackupPolicy.Overwritten.Category!];
    private static readonly Regex PhraseFile = new(@"\A(\d{8}-\d{6}-\d{6})-[a-f0-9]{32}\.json\z");
    private static readonly Regex MetadataFile = new(@"\A[a-f0-9]{64}\.toml\z");
    private static readonly Regex ThemeFolder = new(@"\A[a-f0-9]{16}\z");
    private readonly string _root;
    private readonly Dictionary<string,List<Item>> _pending = new();
    private DateTime _lastRun;
    private readonly HashSet<string> _warnings = new();
    private sealed record Item(string Key, string Path, long Size, DateTime Modified, DateTime Created);
    public BackupStorage(string profile) => _root = Path.Combine(Path.GetFullPath(profile),"Backups");

    private const string Stamp = "yyyyMMdd-HHmmss-ffffff";
    internal static string NewStamp() => DateTime.Now.ToString(Stamp, CultureInfo.InvariantCulture);

    private static bool Timestamp(string value, out DateTime time) =>
        DateTime.TryParseExact(value, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private static string Classify(string category, string parent, string name)
    {
        switch(category)
        {
            case "Phrases" when parent == "":
                var match = PhraseFile.Match(name);
                if (match.Success && Timestamp(match.Groups[1].Value, out _)) return category;
                break;
            case "ThemeMetadata" when ThemeFolder.IsMatch(parent) && MetadataFile.IsMatch(name):
            case var _ when ThemeBackupPolicy.IsManaged(category) && Timestamp(parent,out _) && name.EndsWith(".wtheme",StringComparison.OrdinalIgnoreCase):
                return category;
        }
        return "Other";
    }

    private static bool Direct(FileSystemInfo entry) =>
        (entry.Attributes & FileAttributes.ReparsePoint) == 0 && PathUtil.IsDirectPath(entry.FullName);

    private List<Item> Scan(string? only = null)
    {
        var result = new List<Item>();
        var root = new DirectoryInfo(_root);
        if (!root.Exists) return result;
        if (!Direct(root)) throw new IOException("备份目录已重定向，未执行清理。");
        void Visit(DirectoryInfo folder, string category, string parent)
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (entry is DirectoryInfo child)
                {
                    if (!Direct(child)) continue;
                    if (folder == root)
                    {
                        if (only != null && child.Name != only) continue;
                        Visit(child, child.Name, "");
                    }
                    else if (parent.Length == 0 && category != "Phrases")
                        Visit(child, category, child.Name);
                    continue;
                }
                if (entry is not FileInfo file) continue;
                var key = Classify(category,parent,file.Name);
                if (only == null || key == only)
                    result.Add(new(key,file.FullName,file.Length,file.LastWriteTimeUtc,file.CreationTimeUtc));
            }
        }
        Visit(root, "", "");
        return result.OrderByDescending(f=>f.Modified).ThenByDescending(f=>f.Path,StringComparer.Ordinal).ToList();
    }

    // A damaged copy must not displace one of the last good versions.
    private IEnumerable<Item> Overflow(IEnumerable<Item> candidates,int limit)
    {
        var ordered=candidates.ToList();
        if (ordered.Count <= limit) yield break;
        int kept=0;
        foreach(var item in ordered)
        {
            if (kept >= limit) { yield return item; continue; }
            try
            {
                if (Unchanged(item) && ValidBackup(item)) kept++;
                else _warnings.Add(item.Key);
            }
            catch (Exception) { _warnings.Add(item.Key); }
        }
    }

    private IEnumerable<Item> Expired(List<Item> files, DateTime utc)
    {
        foreach(var f in Overflow(files.Where(f=>f.Key=="Phrases"),PhraseLimit)) yield return f;
        foreach(var group in files.Where(f=>f.Key=="ThemeMetadata").GroupBy(f=>Path.GetDirectoryName(f.Path)))
            foreach(var f in Overflow(group,MetadataLimit)) yield return f;
        var cutoff = utc.AddDays(-ThemeBackupPolicy.RetentionDays);
        foreach(var f in files.Where(f=>ThemeBackupPolicy.IsManaged(f.Key)))
            if (f.Modified <= cutoff && Timestamp(new FileInfo(f.Path).Directory!.Name,out var batch)
                && batch.ToUniversalTime() <= cutoff) yield return f;
    }

    private bool Unchanged(Item item)
    {
        var info = new FileInfo(item.Path);
        return info.Exists && info.Length == item.Size && info.LastWriteTimeUtc == item.Modified
            && info.CreationTimeUtc == item.Created && !info.IsReadOnly
            && PathUtil.IsSafeFile(info.FullName, Path.Combine(_root,item.Key));
    }

    private static bool ValidBackup(Item item)
    {
        if (item.Key == "ThemeMetadata")
            return PathUtil.ToHex(PathUtil.Sha256File(item.Path)) == Path.GetFileNameWithoutExtension(item.Path);
        if (item.Key == "Phrases")
        {
            if (item.Size > 16 * 1024 * 1024) return false;
            var data = Json.AsDict(Json.Deserialize(File.ReadAllText(item.Path)));
            return data != null && !string.IsNullOrEmpty(Json.GetString(data,"code"))
                && !string.IsNullOrEmpty(Json.GetString(data,"text")) && Json.GetBool(data,"enabled") != null;
        }
        if (!ThemeBackupPolicy.IsManaged(item.Key)) return false;
        var meta = ThemeArchive.Identity(item.Path);
        return ThemeBackupPolicy.MatchesExportName(item.Path,meta.Name,meta.Version);
    }

    private (int count,long bytes) Remove(IEnumerable<Item> files)
    {
        int count = 0;
        long bytes = 0;
        foreach(var file in files)
        {
            try
            {
                if (!Unchanged(file) || !ValidBackup(file) || !Unchanged(file))
                {
                    _warnings.Add(file.Key);
                    continue;
                }
                File.Delete(file.Path);
                count++;
                bytes += file.Size;
                if (file.Key != "Phrases")
                {
                    var folder = Path.GetDirectoryName(file.Path)!;
                    if (Directory.Exists(folder) && PathUtil.IsDirectPath(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                        Directory.Delete(folder,recursive:false);
                }
            }
            catch (Exception) { _warnings.Add(file.Key); } // Keep locked, malformed and changed backups.
        }
        return (count,bytes);
    }

    // Called by the desktop worker. Maintenance failures must never fail an unrelated user operation.
    internal void Maintain(string? category = null)
    {
        var now = DateTime.UtcNow;
        if (category == null && now.Date == _lastRun.Date) return;
        if (category == null)
        {
            _lastRun = now;
            _warnings.Clear();
        }
        else _warnings.Remove(category);
        try { Remove(Expired(Scan(category),now)); }
        catch (Exception) { _warnings.Add(category ?? "Other"); }
    }

    public string Folder(string key)
    {
        if (key != "Other" && !Managed.Contains(key)) throw new ArgumentException("未知的备份类型。");
        var path = key == "Other" ? _root : Path.Combine(_root,key);
        if (!Directory.Exists(path) || !PathUtil.IsDirectPath(path))
            throw new IOException("备份目录不存在或路径已变化，请刷新。");
        return path;
    }

    public Row Overview()
    {
        _pending.Clear();
        var all = Scan();
        var groups = new List<Row>();
        foreach (var category in Managed.Concat(new[]{"Other"}))
        {
            var files = all.Where(f=>f.Key==category).ToList();
            var path = category == "Other" ? _root : Path.Combine(_root,category);
            var token = "";
            if (files.Count != 0 && category != "Other")
            {
                token = OperationToken.Create();
                _pending[token] = files;
            }
            groups.Add(new Row {
                ["key"]=category, ["path"]=path, ["count"]=files.Count, ["bytes"]=files.Sum(f=>f.Size),
                ["exists"]=Directory.Exists(path) && PathUtil.IsDirectPath(path), ["token"]=token,
                ["warning"]=_warnings.Contains(category)
            });
        }
        return new Row { ["groups"]=groups, ["count"]=all.Count, ["bytes"]=all.Sum(f=>f.Size),
            ["path"]=_root, ["phrases"]=PhraseLimit, ["versions"]=MetadataLimit, ["days"]=ThemeBackupPolicy.RetentionDays };
    }

    // A one-use handle binds confirmation to the exact category and files displayed by the settings page.
    public Row Clear(string token)
    {
        if (!_pending.TryGetValue(token,out var files)) throw new InvalidOperationException("请刷新后重新确认清理范围。");
        _pending.Clear();
        var key = files[0].Key;
        if (!Scan(key).SequenceEqual(files)) throw new InvalidOperationException("备份已变化，请刷新后重新确认。");
        _warnings.Remove(key);
        var (count,bytes) = Remove(files);
        return new Row { ["removed"]=count, ["bytes"]=bytes, ["skipped"]=files.Count-count };
    }
}
