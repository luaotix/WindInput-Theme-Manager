using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>
/// Prepares batches for confirmation and executes install, overwrite,
/// backup, and uninstall operations with SHA-256 verification before destructive steps.
/// </summary>
public sealed class ThemeActions
{
    // These entry points are part of Wtm.Core. Package readers and writers share one implementation.
    public static (string Name, string Version) PackageMeta(string path) => ThemeArchive.Identity(path);
    public static void BuildProject(string folder, string targetZip) => ThemeArchive.BuildProject(folder, targetZip);
    public static void VerifyZipIntegrity(string zipPath) => ThemeArchive.VerifyZipIntegrity(zipPath);
    internal static void VerifyZipIntegrity(FileStream fs, int maxEntries, long remainingBytes)
        => ThemeArchive.VerifyZipIntegrity(fs, maxEntries, remainingBytes);

    private sealed record Job(string Key, string? Source, byte[]? Stamp, InstalledTheme? Previous, MarketCatalog.Entry? Market)
    {
        public InstalledTheme? RemovalSnapshot { get; init; }
    }

    // Tokens, the client they were checked against and their backup folder expire together.
    private sealed class Batch(string action, WindClient wind, string? folder)
    {
        public string Action { get; } = action;
        public WindClient Wind { get; } = wind;
        public string? Folder { get; set; } = folder;
        public Dictionary<string, Job> Jobs { get; } = new(StringComparer.Ordinal);
    }

    private readonly Manager _lib;
    private Batch? _pending;
    internal MarketDownload Downloader { get; set; } = new();

    public ThemeActions(Manager lib) => _lib = lib;

    public void Discard(IEnumerable<string>? tokens = null)
    {
        if (_pending == null) return;
        if (tokens == null) _pending = null;
        else foreach (var token in tokens) _pending.Jobs.Remove(token);
    }

    public Row Prepare(string action, List<string>? keys = null, List<string>? files = null, string? folder = null)
    {
        _pending = null;
        _lib.Mutations.RequireIdleBatch();
        bool fromFiles = ValidateRequest(action, keys, files);
        var batch = new Batch(action, _lib.Wind, BackupFolder(action, folder));
        _pending = batch;
        // A market update checks the selected item against the live installed copy instead.
        var (rows, current) = action == "update" ? (new Dictionary<string, Row>(StringComparer.Ordinal), _lib.Current ?? "") : batch.Wind.Listing();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<Row>();
        var skipped = new List<Row>();

        var requestedList = (fromFiles ? files! : (keys ?? new())).Distinct(StringComparer.Ordinal);
        foreach (var requested in requestedList)
        {
            var label = fromFiles ? Path.GetFileName(requested) : requested;
            try
            {
                var target = ReadTarget(action, requested, fromFiles);
                if (!seen.Add(target.Key)) throw new InvalidOperationException("已选择同名主题。");
                entries.Add(PrepareItem(batch, target, files, rows, current));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                           or InvalidDataException or InvalidOperationException or TimeoutException)
            {
                skipped.Add(new Row(StringComparer.Ordinal)
                {
                    ["key"] = label,
                    ["error"] = ex.Message
                });
            }
        }

        return new Row(StringComparer.Ordinal)
        {
            ["entries"] = entries,
            ["skipped"] = skipped,
            ["folder"] = batch.Folder ?? ""
        };
    }

    private bool ValidateRequest(string action, List<string>? keys, List<string>? files)
    {
        bool hasFiles = files is { Count: > 0 };
        bool hasKeys = keys is { Count: > 0 };
        if (action == "reinstall")
        {
            if (keys?.Count != 1 || files is { Count: > 1 }) throw new ArgumentException("一次只能重装一款主题。");
            // A selected file supplies the package, never the target ID.
            hasFiles = false;
        }
        else if (action is not ("install" or "remove" or "backup" or "update") || (hasFiles && (hasKeys || action != "install")))
            throw new ArgumentException("无效的主题操作。");
        if (action != "backup") _lib.Mutations.Check();
        return hasFiles;
    }

    private string? BackupFolder(string action, string? folder)
    {
        if (action == "backup")
        {
            if (!PathUtil.IsAbsolute(folder) || !Directory.Exists(folder!))
                throw new ArgumentException("请选择备份目录。");
            return PathUtil.TrimEndSep(folder!);
        }
        if (action == "remove" && _lib.GetPref("backupBeforeRemoval") is false) return null;
        return action is "remove" or "reinstall" ? ThemeBackupPolicy.Uninstalled.NewFolder(_lib.Profile) : null;
    }

    private sealed record Target(string Key, string Version, ThemeItem? Item, string? Source);

    private Target ReadTarget(string action, string requested, bool fromFiles)
    {
        if (fromFiles)
        {
            if (!PathUtil.IsDirectPath(requested)) throw new ArgumentException("主题包路径无效。");
            var identity = PackageMeta(requested);
            return new Target(identity.Name, identity.Version, null, requested);
        }
        if (!_lib.Themes.TryGetValue(requested, out var item))
            throw new InvalidOperationException("主题列表已变化，请刷新。");
        var key = item.Id;
        var version = item.Version;
        bool installed = item.Installed == true;
        if (action == "install" && installed) throw new InvalidOperationException("已安装，不覆盖。");
        if (action != "install" && !installed) throw new InvalidOperationException("未安装。");
        return new Target(key, version, item, null);
    }

    private Row PrepareItem(Batch batch, Target target, List<string>? files, Dictionary<string, Row> rows, string current)
    {
        var (key, version, item, source) = target;
        var action = batch.Action;
        var wind = batch.Wind;
        InstalledTheme? previous = null;
        MarketCatalog.Entry? market = null;
        if (action == "update")
        {
            market = _lib.Market.Find(item!) ?? throw new InvalidOperationException("没有匹配的市场主题。");
            previous = InstalledTheme.Capture(wind,key,market.Name);
            if (previous.Version != version || !MarketCatalog.Newer(market.Version,previous.Version))
                throw new InvalidOperationException("本地版本已变化或无需更新，请刷新主题库。");
            version = market.Version;
        }
        else if (source != null && rows.TryGetValue(key, out var existingRow))
        {
            if (existingRow["builtin"] is true) throw new InvalidOperationException("内置主题不能覆盖。");
            previous = InstalledTheme.Capture(wind, key);
        }
        else
        {
            CheckTarget(action, key, rows, current);
        }
        if (action == "install" && source == null)
            source = ProjectSource(item!);

        var token = OperationToken.Create();
        byte[]? stamp = null;
        if (action == "reinstall")
        {
            previous = InstalledTheme.Capture(wind, key);
            var fromProject = _lib.Creator && item!.Project?.IsSource == true;
            source = fromProject ? Path.GetDirectoryName(ThemeConfig.Source(_lib.Layout, wind, item!))! :
                files?.SingleOrDefault() ?? throw new InvalidOperationException("请选择同名主题包。");
            if (fromProject && files?.Count > 0 || !fromProject && !File.Exists(source))
                throw new InvalidOperationException("重装来源已变化，请重新确认。");
            (version, stamp) = WithPackage(source, pkg =>
            {
                var identity = PackageMeta(pkg);
                if (identity.Name != key) throw new InvalidOperationException("主题名称与安装 ID 不一致，不能重装。");
                return (identity.Version, PathUtil.Sha256File(pkg));
            });
        }
        else if (source != null)
            stamp = PathUtil.Sha256File(File.Exists(source) ? source : Path.Combine(source, "theme.toml"));
        var job = new Job(key, source, stamp, previous, market)
        {
            RemovalSnapshot = action == "remove" && batch.Folder == null ? InstalledTheme.CaptureFiles(wind, key) : null
        };
        batch.Jobs[token] = job;

        if (previous != null) batch.Folder ??= ThemeBackupPolicy.Overwritten.NewFolder(_lib.Profile);
        return ConfirmationEntry(token, job, version, current);
    }

    private static Row ConfirmationEntry(string token, Job job, string version, string current)
    {
        var (key, source, _, previous, market) = job;
        var origin = source != null ? (Directory.Exists(source) ? "工程临时制包" : Path.GetFileName(source)) : "";
        var entry = new Row(StringComparer.Ordinal)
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
            entry["replace"] = true;
            entry["previous"] = previous.Version;
            entry["active"] = current == key;
        }
        return entry;
    }

    private string ProjectSource(ThemeItem item)
    {
        if (!_lib.Creator || string.IsNullOrEmpty(_lib.WorkspacePath()) || item.Project is not { } project)
            throw new InvalidOperationException("没有可用的主题工程，请从文件导入。");
        var package = project.Packages.FirstOrDefault(p => p.Version == project.Version);
        if (package == null) return Works.ProjectFolder(item.Id, project, _lib.Layout);
        var path = _lib.Layout.Resolve(package.Path, project.Shelved ? "archive" : "packages");
        if (PackageMeta(path) != (item.Id, project.Version))
            throw new InvalidOperationException("留存包与主题或版号不符，请刷新。");
        return path;
    }

    private static void CheckTarget(string action, string key, Dictionary<string, Row> rows, string current)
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

    public string ExecuteItem(string token, bool overwrite = false)
    {
        var batch = _pending;
        if (batch == null || !batch.Jobs.TryGetValue(token, out var job) || !ReferenceEquals(batch.Wind, _lib.Wind))
            throw new InvalidOperationException("请重新确认主题清单。");
        batch.Jobs.Remove(token);
        _lib.Mutations.RequireIdleBatch();
        if (batch.Action == "reinstall") return ExecuteReinstall(batch, job, overwrite);
        if (job.Market is { } market) return ExecuteUpdate(batch, job, market, overwrite);
        if (batch.Action == "backup") return ExecuteLocal(batch, job, overwrite);

        // Serialize the final listing, backup and write with plan and trial operations.
        return _lib.Mutations.Run(() => ExecuteLocal(batch, job, overwrite));
    }

    private string ExecuteLocal(Batch batch, Job job, bool overwrite)
    {
        var wind = batch.Wind;
        var (rows, current) = wind.Listing();
        if (job.Previous != null)
        {
            if (!overwrite) throw new InvalidOperationException("未确认覆盖，已保留原版。");
            if (!rows.TryGetValue(job.Key, out var r) || r["builtin"] is true || !InstalledTheme.Capture(wind, job.Key).Matches(job.Previous))
                throw new InvalidOperationException("已安装的主题有变化，请重新确认。");
        }
        else
        {
            CheckTarget(batch.Action, job.Key, rows, current);
        }

        return batch.Action switch
        {
            "install" => Install(batch, job, rows),
            "backup" => ThemeBackup.Export(wind, job.Key, batch.Folder!, ThemeBackupPolicy.Manual),
            "remove" => Remove(wind, job, batch.Folder),
            _ => throw new InvalidOperationException("请重新确认主题清单。")
        };
    }

    private string ExecuteReinstall(Batch batch, Job job, bool overwrite)
    {
        if (!overwrite || job.Previous == null) throw new InvalidOperationException("请确认重装。");
        return WithPackage(job.Source!, pkg =>
        {
            if (!PathUtil.BytesEqual(PathUtil.Sha256File(pkg), job.Stamp!) || PackageMeta(pkg).Name != job.Key)
                throw new InvalidOperationException("待安装的配置或素材已变化，请重新确认。");
            VerifyZipIntegrity(pkg);
            batch.Wind.Cli("theme", "preview", pkg);
            return _lib.Mutations.Run(() => Reinstall(batch, job, pkg));
        });
    }

    private string ExecuteUpdate(Batch batch, Job job, MarketCatalog.Entry market, bool overwrite)
    {
        var wind = batch.Wind;
        if (!overwrite || job.Previous == null) throw new InvalidOperationException("未确认更新，已保留原版。");
        _lib.Mutations.Check();
        if (!_lib.Themes.TryGetValue(job.Key,out var item) || _lib.Market.Find(item) != market ||
            !InstalledTheme.Capture(wind,job.Key,market.Name).Matches(job.Previous))
            throw new InvalidOperationException("主题或市场目录已变化，请重新确认。");
        return Downloader.Install(market,pkg =>
        {
            var preview = Json.AsDict(wind.Exchange("theme.previewPackage",new() { ["path"]=pkg }));
            if (Json.GetString(preview,"display_name") != market.Name || Json.GetString(preview,"version") != market.Version)
                throw new InvalidOperationException("清风未确认目标主题和版本，未安装。");
            return _lib.Mutations.Run(() => Replace(batch, job.Key, pkg, job.Previous, market));
        });
    }

    private string Install(Batch batch, Job job, Dictionary<string, Row> rows)
    {
        var wind = batch.Wind;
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
                using var s = SafeZipEntry.ByArchiveName(zip)["theme.toml"].Open();
                actual = PathUtil.Sha256Stream(s);
            }
            else
            {
                if (!PathUtil.IsDirectPath(job.Source!)) throw new InvalidOperationException("主题包路径已变化。");
                File.Copy(job.Source!, pkg, overwrite: true);
                actual = PathUtil.Sha256File(pkg);
            }
            if (job.Stamp == null || !PathUtil.BytesEqual(actual, job.Stamp) || PackageMeta(pkg).Name != job.Key)
                throw new InvalidOperationException("待安装内容已变化，请重新确认。");
            VerifyZipIntegrity(pkg);
            wind.Cli("theme", "preview", pkg);
            if (job.Previous != null)
                return Replace(batch, job.Key, pkg, job.Previous);
            _lib.Mutations.Check();
            CheckTarget("install", job.Key, wind.Listing().Items, "");
            _lib.Mutations.ChangeInstallation(job.Key, () => wind.Cli("theme", "import", pkg));
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
        var (after, _) = wind.Listing();
        var installed = after.FirstOrDefault(kv => !rows.ContainsKey(kv.Key)
            && (kv.Key == job.Key || Json.GetString(kv.Value, "display_name") == job.Key)).Key;
        if (installed == null) throw new InvalidOperationException("清风未确认安装结果，请刷新。");
        if (installed != job.Key) _lib.Media.InvalidatePreviews(installed);
        return "";
    }

    private string Remove(WindClient wind, Job job, string? folder)
    {
        var key = job.Key;
        if ((_lib.GetPref("backupBeforeRemoval") is not false) != (folder != null))
            throw new InvalidOperationException("卸载备份设置已变化，请重新确认。");
        var backup = "";
        if (folder != null)
        {
            backup = ThemeBackup.Export(wind, key, folder, ThemeBackupPolicy.Uninstalled);
            var info = wind.InstalledInfo(key);
            if (info == null || Json.GetBool(info, "builtin") != false)
                throw new InvalidOperationException("未能确认用户主题。");
            InstalledTheme.VerifyBackup(info, backup);
        }
        else if (job.RemovalSnapshot == null || !job.RemovalSnapshot.Matches(InstalledTheme.CaptureFiles(wind, key)))
            throw new InvalidOperationException("已安装的主题有变化，请重新确认。");
        _lib.Mutations.Check();
        var (r2, cur2) = wind.Listing();
        CheckTarget("remove", key, r2, cur2);
        _lib.Mutations.ChangeInstallation(key, () => wind.RemoveTheme(key));
        if (wind.Listing().Items.ContainsKey(key))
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

    private string Reinstall(Batch batch, Job job, string pkg)
    {
        var key = job.Key;
        var previous = job.Previous!;
        var wind = batch.Wind;
        void CheckOriginal()
        {
            var (rows, current) = wind.Listing();
            if (string.IsNullOrEmpty(current)) throw new InvalidOperationException("无法确认当前主题。");
            CheckTarget("reinstall", key, rows, current);
            if (!InstalledTheme.Capture(wind, key).Matches(previous))
                throw new InvalidOperationException("已安装内容已变化，请重新确认。");
        }
        CheckOriginal();
        var backup = ThemeBackup.Export(wind, key, batch.Folder!, ThemeBackupPolicy.Uninstalled);
        if (PackageMeta(backup) != (key, previous.Version)) throw new InvalidOperationException("原版备份身份不符，已取消重装。");
        var digest = PathUtil.Sha256File(backup);
        InstalledTheme.VerifyBackup(wind.InstalledInfo(key) ?? throw new InvalidOperationException("无法核对安装版。"), backup);
        _lib.Mutations.Check();
        CheckOriginal();
        if (!PathUtil.BytesEqual(PathUtil.Sha256File(pkg), job.Stamp!))
            throw new InvalidOperationException("待安装的临时包已变化。");
        var cacheNotice = _lib.Mutations.ChangeInstallation(key, ImportAndVerify);
        return "已重装。" + cacheNotice + "原版备份在 " + backup;

        void ImportAndVerify()
        {
            try
            {
                wind.RemoveTheme(key);
                CheckTarget("install", key, wind.Listing().Items, "");
                wind.Cli("theme", "import", pkg, "--id", key);
                previous.VerifyImport(InstalledTheme.Capture(wind, key), pkg);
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
                    recovery = InstalledTheme.Capture(wind, key).Matches(previous) ? "已核对原版仍在。" : "请核对当前安装内容。";
                }
                catch (Exception error) { recovery = "未能确认原版恢复。" + error.Message; }
                throw new InvalidOperationException($"重装未能确认。{failure.Message} {recovery} 原版备份在 {backup}", failure);
            }
        }
    }

    private string Replace(Batch batch, string key, string pkgPath, InstalledTheme previous, MarketCatalog.Entry? market = null)
    {
        var wind = batch.Wind;
        var backup = ThemeBackup.Export(wind, key, batch.Folder!, ThemeBackupPolicy.Overwritten, market: market != null);
        if (PackageMeta(backup).Name != (market?.Name ?? key))
            throw new InvalidOperationException("备份的主题 ID 不匹配，已取消覆盖。");
        var info = wind.InstalledInfo(key);
        if (info == null || Json.GetBool(info, "builtin") != false)
            throw new InvalidOperationException("未能确认原版，已取消覆盖。");
        InstalledTheme.VerifyBackup(info, backup);
        _lib.Mutations.Check();
        if (!InstalledTheme.Capture(wind, key,market?.Name).Matches(previous))
            throw new InvalidOperationException("安装内容已变化，已取消覆盖。");
        _lib.Mutations.ChangeInstallation(key, () =>
        {
            try
            {
                if (market == null) wind.Cli("theme", "import", pkgPath, "--id", key, "--force");
                else
                {
                    var result = Json.AsDict(wind.Exchange("theme.importPackage",new() {
                        ["path"]=pkgPath, ["slug"]=key, ["force"]=true,
                        ["origin"]=new { kind="market", market_id=market.Id, version=market.Version }
                    }));
                    if (Json.GetBool(result,"ok")!=true || Json.GetString(result,"slug")!=key)
                        throw new InvalidOperationException("清风未确认更新。");
                }
                var after = InstalledTheme.Capture(wind, key,market?.Name);
                if (market != null && after.Version != market.Version)
                    throw new InvalidOperationException("安装后的版本号与目标版本不符。");
                previous.VerifyImport(after, pkgPath);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"未能确认覆盖结果。{ex.Message} 原版备份在 {backup}", ex);
            }
        });
        return market != null ? $"已更新至 v{market.Version}" : "已覆盖，原版备份在 " + backup;
    }
}
