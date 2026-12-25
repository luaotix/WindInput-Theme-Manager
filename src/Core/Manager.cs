using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Wtm.Sqlite;

namespace Wtm.Core;

/// <summary>
/// Port of manager.py. Central in-process backend replacing the Python subprocess.
/// Preserves the exact op/args/data/error protocol consumed by the existing WebView2 UI.
/// </summary>
public sealed class Manager : IDisposable
{
    public const string Repository = "luaotix/WindInput-Theme-Manager";
    public const int SearchLimitDefault = 5;
    public const int MaxSearchLimit = 30;

    public static readonly string[] MainNav = ["all", "openRoom", "allPhotos", "fav", "mine", "local", "shelf", "themePhrases", "themePlans", "openDictionary"];
    public static readonly string[] SearchScopes = ["themes", "photos", "room"];
    public static readonly string[] UiThemes = ["nord", "nord-dark", "green", "cartridge"];

    public static readonly Dictionary<string, string> ProjectLinks = new(StringComparer.Ordinal)
    {
        ["github"] = "",
        ["releases"] = "/releases",
        ["latest"] = "/releases/latest",
        ["guide"] = "/blob/main/docs/guide.md",
        ["issues"] = "/issues",
        ["license"] = "/blob/main/LICENSE"
    };

    public static readonly Dictionary<string, string> DefaultShortcuts = new(StringComparer.Ordinal)
    {
        ["search"] = "Ctrl+F",
        ["refresh"] = "F5",
        ["rename"] = "F2",
        ["room"] = "Ctrl+T",
        ["settings"] = "Ctrl+,",
        ["useTheme"] = "Ctrl+R",
        ["favorite"] = "Ctrl+D",
        ["group"] = "Ctrl+G",
        ["preview"] = "Ctrl+P",
        ["random"] = "Ctrl+J",
        ["togglePane"] = "Ctrl+B",
        ["toggleTags"] = "Ctrl+L",
        ["clearTags"] = "F4",
        ["allPhotos"] = "Ctrl+I"
    };

    // 0.8.0 保存设置时严格检查这五项，新增操作分开保存，让两个版本能共用个人库。
    private static readonly string[] OriginalShortcuts = ["search", "refresh", "rename", "room", "settings"];

    public static readonly string[] ReservedKeys =
    [
        "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Y", "Ctrl+Z",
        "Ctrl+Shift+Z", "Ctrl+Shift+V", "Alt+F4", "Ctrl+W"
    ];

    private static readonly Regex ShortcutRegex = new(@"^(?:Ctrl\+)?(?:Alt\+)?(?:Shift\+)?(?:[A-Z0-9,.]|F(?:[1-9]|1[0-2]))$", RegexOptions.Compiled);
    private static readonly Regex TagVersionRegex = new(@"^v?(\d+\.\d+\.\d+)$", RegexOptions.Compiled);
    private static readonly Regex LocalVersionRegex = new(@"^(\d+\.\d+\.\d+)(-preview)?$", RegexOptions.Compiled);

    private static readonly HashSet<string> CreatorOnlyOps = new(StringComparer.Ordinal)
    {
        "album", "photoIndex", "favoritePhoto", "recyclePhoto", "dragPhoto",
        "photoFolder", "compare", "record", "recordLinks", "recordFolder", "project", "folder", "addImages", "keepImage"
    };

    public string Profile { get; }
    public bool ExistingProfile { get; }
    public Dictionary<string, object?> LocalConfig { get; }
    public Dictionary<string, string> Aliases { get; }
    public SqliteDb Db { get; }
    public WindClient Wind { get; private set; }
    internal string? ProgramFile { get; }
    public ThemeActions Batch { get; }
    public BackupStorage Storage { get; }
    public GroupPhrase Phrase { get; }
    public ThemePlans Plans { get; }
    private readonly bool _headless;
    public TrialRoom Room { get; }
    public ExternalPreview Examples { get; } = new();
    public PreviewCache Previews { get; }

    public bool Creator { get; private set; }
    public string ProjectRoot { get; private set; }
    private Workspace? _layout;
    public string Author { get; private set; }
    public Dictionary<string, object?> Font { get; private set; }
    public Dictionary<string, Dictionary<string, object?>> Items { get; private set; } = new(StringComparer.Ordinal);
    public string? Current { get; private set; }
    public string Error { get; private set; } = "";
    public string TrialNotice { get; private set; } = "";

    private readonly Dictionary<string, Works.AlbumResult> _media = new(StringComparer.Ordinal);
    private Dictionary<(string Path, string Id), string?> _photoPaths = new();
    private string? _dragDir;
    private readonly string _defaultProject;
    private readonly string _oneCommander;

    public Manager(string profile, bool existingProfile, WindClient wind, bool headless = false, string? programFile = null)
        : this(profile,existingProfile,wind,headless,programFile,false) { }

    public Manager(string profile, bool existingProfile, WindClient wind, bool headless, string? programFile,
        bool readOnlyProfile)
    {
        if (programFile != null)
        {
            if (!PathUtil.IsAbsolute(programFile)) throw new ArgumentException("请指定 WTM 主程序的完整路径。");
            ProgramFile = Path.GetFullPath(programFile);
        }
        _headless = headless;
        Profile = PathUtil.FullPath(profile);
        ExistingProfile = existingProfile;
        LocalConfig = MachineConfig.Load(Profile);
        Aliases = MachineConfig.GetAliases(LocalConfig);
        _defaultProject = MachineConfig.DefaultProject(LocalConfig, AppDomain.CurrentDomain.BaseDirectory);
        _oneCommander = Json.GetString(LocalConfig, "fileManager") ?? "OneCommander.exe";

        Db = WtmData.OpenLibrary(Profile, ExistingProfile, readOnlyProfile);
        Wind = wind;
        Batch = new ThemeActions(this);
        Storage = new BackupStorage(Profile);
        var previewLimit=ToLong(GetPref("previewLimitMB"));
        Previews = new PreviewCache(Profile, (previewLimit is >=1 and <=int.MaxValue
            ? previewLimit.Value : PreviewCache.DefaultLimitMB) * PreviewCache.MB);
        Phrase = new GroupPhrase(this);
        Plans = new ThemePlans(this);
        Room = new TrialRoom(this);

        Creator = GetPref("creator") is true;
        var savedWs = GetPref("workspace") as string;
        ProjectRoot = !string.IsNullOrEmpty(savedWs) ? PathUtil.TrimEndSep(savedWs!) : _defaultProject;
        var savedDirs = Json.AsDict(GetPref("workspaceDirs"));
        _layout = savedDirs != null ? new Workspace(savedDirs) : null;
        Author = GetPref("author") as string ?? Json.GetString(LocalConfig, "author") ?? "";
        Font = Json.AsDict(GetPref("font")) ?? TypographyDefaults();

        var savedProg = GetPref("program") as string;
        if (!string.IsNullOrEmpty(savedProg) && wind.GetType() == typeof(WindClient))
            Wind = new WindClient(savedProg);
        Wind.FontPrefs = Font;
    }

    public void Dispose()
    {
        if (!_headless)
        {
            try { Room.Close(); } catch { }
        }
        Examples.Dispose();
        Previews.Dispose();
        if (_dragDir != null && Directory.Exists(_dragDir))
        {
            try { Directory.Delete(_dragDir, recursive: true); } catch { }
            _dragDir = null;
        }
        Db.Dispose();
    }

    public static Dictionary<string, object?> TypographyDefaults() => new(StringComparer.Ordinal)
    {
        ["ui"] = "",
        ["size"] = 14,
        ["axes"] = new Dictionary<string, object?>(StringComparer.Ordinal),
        ["candidate"] = "",
        ["points"] = 28,
        ["weight"] = 0
    };

    public object? GetPref(string key, object? fallback = null)
    {
        var row = Db.QueryOne("SELECT value FROM prefs WHERE key=?", key);
        if (row == null || row[0] is not string raw) return fallback;
        return Json.Deserialize(raw);
    }

    public void PutPref(string key, object? value) =>
        Db.Execute("INSERT OR REPLACE INTO prefs VALUES(?,?)", key, Json.Serialize(value));

    public bool IsInstalled(string? key)
    {
        if (string.IsNullOrEmpty(key) || !Items.TryGetValue(key!, out var item)) return false;
        return !item.TryGetValue("installed", out var ins) || ins is true;
    }

    public string WorkspacePath() => ResolveWorkspace(GetPref("workspace"));

    private string ResolveWorkspace(object? v)
    {
        if (v is string s) return s;
        return !string.IsNullOrEmpty(Json.GetString(LocalConfig, "project")) ? _defaultProject : "";
    }

    public Workspace Layout => _layout ?? Workspace.Legacy(WorkspacePath());

    public string Opener() => ResolveOpener(GetPref("opener"));

    private string ResolveOpener(object? saved)
    {
        if (saved is string s) return s;
        return PathUtil.IsAbsolute(_oneCommander) ? _oneCommander : "";
    }

    private void Observed(string key, string? previous = null)
    {
        if (key != GetPref("last") as string)
        {
            PutPref("previous", previous);
            PutPref("last", key);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Db.Execute("""
                INSERT INTO recent VALUES(?,?,1)
                ON CONFLICT(theme) DO UPDATE SET seen=excluded.seen,uses=uses+1
                """, key, nowMs);
        }
        Current = key;
    }

    public static Func<string, Dictionary<string, object?>> ReleaseFetcher { get; set; } = LatestRelease;

    public void SetWorkspaceForTest(Workspace layout, string projectRoot)
    {
        _layout = layout;
        ProjectRoot = PathUtil.TrimEndSep(projectRoot);
        Db.RunInTransaction(() =>
        {
            PutPref("workspaceDirs", layout.Options);
            PutPref("workspace", ProjectRoot);
        });
    }

    public static Dictionary<string, object?> LatestRelease(string current)
    {
        var req = (HttpWebRequest)WebRequest.Create($"https://api.github.com/repos/{Repository}/releases/latest");
        req.UserAgent = "WindInput-Theme-Manager";
        req.AllowAutoRedirect = false;
        req.KeepAlive = false;
        req.Accept = "application/vnd.github+json";
        req.Timeout = 8000;
        req.ReadWriteTimeout = 8000;

        using var resp = req.GetResponse();
        if (((HttpWebResponse)resp).StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException("版本检查未返回正式发布信息。");
        using var stream = resp.GetResponseStream() ?? throw new InvalidOperationException("无效的发布信息");
        var buf = new byte[512 * 1024];
        int total = 0, read;
        while (total < buf.Length && (read = stream.Read(buf, total, buf.Length - total)) > 0)
            total += read;

        var release = Json.AsDict(Json.Deserialize(Encoding.UTF8.GetString(buf, 0, total)));
        if (release == null || Json.GetBool(release, "draft") == true || Json.GetBool(release, "prerelease") == true)
            throw new InvalidDataException("无效的发布信息");

        var tagMatch = TagVersionRegex.Match(Json.GetString(release, "tag_name") ?? "");
        var localMatch = LocalVersionRegex.Match(current);
        if (!tagMatch.Success || !localMatch.Success)
            throw new InvalidDataException("无法识别版本号");

        var remote = tagMatch.Groups[1].Value;
        var rNums = remote.Split('.').Select(int.Parse).ToArray();
        var lNums = localMatch.Groups[1].Value.Split('.').Select(int.Parse).ToArray();
        bool newer = Works.CompareVersionNumbers(rNums, lNums) > 0;
        bool isPreview = localMatch.Groups[2].Success;
        var state = newer ? "new" : (isPreview && remote == localMatch.Groups[1].Value) ? "stable" : "current";
        var body = (Json.GetString(release, "body") ?? "").Trim();
        if (body.Length > 4000) body = body.Substring(0, 4000);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["version"] = remote,
            ["state"] = state,
            ["notes"] = body
        };
    }

    private static List<string> ValidateMainOrder(object? raw)
    {
        var arr = Json.AsArray(raw);
        if (arr == null || arr.Length != MainNav.Length)
            throw new ArgumentException("左侧主菜单顺序无效。");
        var list = arr.Select(x => x as string ?? "").ToList();
        if (!MainNav.All(k => list.Contains(k, StringComparer.Ordinal)))
            throw new ArgumentException("左侧主菜单顺序无效。");
        return list;
    }

    private static Dictionary<string, object?> ReadShortcuts(object? previous, object? library)
    {
        var original = Json.AsDict(previous);
        var extra = Json.AsDict(library);
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        // 先保留已设置和已清空的按键，再为新增操作分配尚未占用的默认键。
        foreach (var id in DefaultShortcuts.Keys)
        {
            var saved = OriginalShortcuts.Contains(id) ? original : extra;
            if (saved != null && saved.TryGetValue(id, out var value) && value is string key)
                result[id] = used.Add(key) ? key : "";
        }
        foreach (var pair in DefaultShortcuts)
            if (!result.ContainsKey(pair.Key))
                result[pair.Key] = used.Add(pair.Value) ? pair.Value : "";
        return result;
    }

    private static Dictionary<string, object?> ValidateShortcuts(Dictionary<string, object?>? raw)
    {
        if (raw == null || raw.Count != DefaultShortcuts.Count || !DefaultShortcuts.Keys.All(raw.ContainsKey))
            throw new ArgumentException("快捷键设置不完整。");
        var used = new HashSet<string>(StringComparer.Ordinal);
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var kv in raw)
        {
            if (kv.Value is not string combo) throw new ArgumentException("不支持这个快捷键。");
            if (combo.Length > 0)
            {
                if (ReservedKeys.Contains(combo, StringComparer.Ordinal) || !ShortcutRegex.IsMatch(combo))
                    throw new ArgumentException("不支持这个快捷键。");
                if (!used.Add(combo))
                    throw new ArgumentException("多个操作不能使用同一快捷键。");
            }
            result[kv.Key] = combo;
        }
        return result;
    }

    private static Dictionary<string, object?> SidebarSettings(object? saved)
    {
        var prefs = Json.AsDict(saved) ?? new() { ["width"] = 0, ["collapsed"] = false };
        var width = Json.GetLong(prefs, "narrowWidth") ?? Json.GetLong(prefs, "width") ?? 0;
        var collapsed = Json.GetBool(prefs, "collapsed") == true;
        return new() { ["width"] = width, ["collapsed"] = collapsed };
    }

    private Dictionary<string, object?> SearchHistory(string? scope, string? term, bool remove = false)
    {
        if (scope == null || !SearchScopes.Contains(scope, StringComparer.Ordinal) || term == null || term.Length > 512)
            throw new ArgumentException("搜索记录无效。");
        term = term.Trim();
        if (remove && term.Length == 0) throw new ArgumentException("请选择要删除的搜索记录。");

        return Db.RunInTransaction(() =>
        {
            var history = Json.AsDict(GetPref("searchHistory")) ?? new(StringComparer.Ordinal);
            int limit = (int)(ToLong(GetPref("searchLimit")) ?? SearchLimitDefault);
            var existing = history.TryGetValue(scope, out var eo) ? (Json.AsArray(eo) ?? []).OfType<string>().ToList() : new();
            var previous = existing.Where(s => !string.Equals(s, term, StringComparison.OrdinalIgnoreCase)).ToList();
            if (remove && previous.Count > 0)
                history[scope] = previous;
            else if (!remove && term.Length > 0 && limit > 0)
                history[scope] = new[] { term }.Concat(previous.Take(limit - 1)).ToList();
            else
                history.Remove(scope);
            PutPref("searchHistory", history);
            return history;
        });
    }

    public Dictionary<string, object?> Settings()
    {
        // One read per snapshot. Do not load unrelated plan history, or keep a
        // process-wide copy that goes stale when another entry point writes.
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var row in Db.Query("""
            SELECT key,value FROM prefs WHERE key IN (
                'opener','uiTheme','workspace','stageRules','unpublishedFrom','nav.authors','nav.series','searchLimit','searchHistory',
                'shortcuts','libraryShortcuts','phraseDefaults','nav.main','sidebar','lightUiDarkPaper',
                'tagFiltersExpanded','paneWidth','paneFactsExpanded','paneFilesExpanded','phraseWidth',
                'phraseExpanded','program','quantity','dictionaryEnabled')
            """))
            if (row[0] is string key && row[1] is string raw) values[key] = Json.Deserialize(raw);
        object? Pref(string key) => values.TryGetValue(key, out var value) ? value : null;

        var opener = ResolveOpener(Pref("opener"));
        var theme = Pref("uiTheme") as string;
        var workspace = ResolveWorkspace(Pref("workspace"));
        var layout = _layout ?? Workspace.Legacy(workspace);
        var roles = new HashSet<string>(layout.Roots.Keys, StringComparer.Ordinal);
        var directories = new Dictionary<string, object?>(layout.Options, StringComparer.Ordinal);
        if (_layout == null && !string.IsNullOrEmpty(workspace))
        {
            foreach (var kv in layout.Roots)
            {
                if (!Directory.Exists(kv.Value))
                {
                    directories.Remove(kv.Key);
                    roles.Remove(kv.Key);
                }
            }
        }
        bool local = roles.Contains("projects") || roles.Contains("packages") || roles.Contains("archive");
        bool pictures = local || roles.Contains("originals") || roles.Any(r => r.StartsWith("extra", StringComparison.Ordinal));

        var nav = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var kind in new[] { "authors", "series" })
        {
            nav[kind] = Json.AsDict(Pref("nav." + kind)) ?? new Dictionary<string, object?>
            {
                ["sort"] = "most",
                ["order"] = new List<string>(),
                ["folded"] = false
            };
        }

        bool hasTools = Creator && roles.Contains("projects")
                        && Json.GetBool(LocalConfig, "tools") == true
                        && string.Equals(ProjectRoot, _defaultProject, StringComparison.OrdinalIgnoreCase)
                        && File.Exists(Path.Combine(_defaultProject, "tools", "isolated_theme_test.py"))
                        && File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sample_windows.py"));

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["uiTheme"] = theme != null && UiThemes.Contains(theme, StringComparer.Ordinal) ? theme : UiThemes[0],
            ["searchLimit"] = ToLong(Pref("searchLimit")) ?? SearchLimitDefault,
            ["maxSearchLimit"] = MaxSearchLimit,
            ["activityPolicy"] = Plans.ActivityPolicy(),
            ["previewLimitMB"] = Previews.LimitMB,
            ["previewDefaultLimitMB"] = PreviewCache.DefaultLimitMB,
            ["searchHistory"] = Json.AsDict(Pref("searchHistory")) ?? new(StringComparer.Ordinal),
            ["directories"] = directories,
            ["folderLabels"] = layout.DisplayLabels,
            ["hasProjects"] = local,
            ["hasPictures"] = pictures,
            ["dataDir"] = Profile,
            ["creator"] = Creator,
            ["themeSources"] = Plans.AvailableSources(),
            ["workspace"] = workspace,
            ["author"] = Author,
            ["stageRules"] = Pref("stageRules") ?? Array.Empty<object>(),
            ["unpublishedFrom"] = Pref("unpublishedFrom") as string ?? DefaultUnpublishedFrom,
            ["font"] = Font,
            ["uiAxes"] = Typography.UiAxes(Font),
            ["uiRenderName"] = Typography.UiRenderName(Font),
            ["shortcuts"] = ReadShortcuts(Pref("shortcuts"),Pref("libraryShortcuts")),
            ["shortcutDefaults"] = DefaultShortcuts.ToDictionary(k => k.Key, v => (object?)v.Value),
            ["reservedKeys"] = ReservedKeys,
            ["phrase"] = Json.AsDict(Pref("phraseDefaults")) ?? GroupPhrase.Defaults,
            ["mainOrder"] = (Json.AsArray(Pref("nav.main")) ?? []).OfType<string>()
                .Where(k => MainNav.Contains(k, StringComparer.Ordinal)).Union(MainNav, StringComparer.Ordinal).ToList(),
            ["mainDefaults"] = MainNav.ToList(),
            ["navigation"] = nav,
            ["foldedGroups"] = Db.Query("SELECT g.id FROM groups g JOIN prefs p ON p.key='foldedGroup.' || g.id WHERE p.value='true'")
                .Select(row => Convert.ToInt64(row[0])).ToArray(),
            ["sidebar"] = SidebarSettings(Pref("sidebar")),
            ["lightUiDarkPaper"] = Pref("lightUiDarkPaper") is true,
            ["tagFiltersExpanded"] = Pref("tagFiltersExpanded") is not false,
            ["paneWidth"] = ToLong(Pref("paneWidth")) ?? 0,
            ["paneFactsExpanded"] = Pref("paneFactsExpanded") is true,
            ["paneFilesExpanded"] = Pref("paneFilesExpanded") is true,
            ["phraseWidth"] = ToLong(Pref("phraseWidth")) ?? 0,
            ["phraseExpanded"] = Pref("phraseExpanded") is true,
            ["planNotices"] = Plans.NoticesEnabled,
            ["dictionaryEnabled"] = Pref("dictionaryEnabled") is true,
            ["opener"] = opener,
            ["program"] = Pref("program") as string ?? "",
            ["detected"] = Wind.ProgramPath,
            ["tools"] = hasTools,
            ["windows"] = ExternalPreview.Available,
            ["quantity"] = ToLong(Pref("quantity")) ?? 5,
            ["fileManager"] = !string.IsNullOrEmpty(opener) && File.Exists(opener) ? Path.GetFileNameWithoutExtension(opener) : "系统文件管理器"
        };
    }

    private Dictionary<string, object?> Configure(Dictionary<string, object?> args)
    {
        var creator = Json.GetBool(args, "creator");
        var count = Json.GetLong(args, "quantity");
        if (!creator.HasValue || !count.HasValue || count.Value is < 2 or > 10)
            throw new ArgumentException("请检查设置。");

        var author = (Json.GetString(args, "author") ?? Author).Trim();
        if (author.Length > 128) throw new ArgumentException("制作者名字过长。");

        var stages = args.TryGetValue("stageRules", out var rawStages) ? new StageRules(rawStages) : null;
        string? unpublishedFrom = null;
        if (args.TryGetValue("unpublishedFrom", out var minimum))
        {
            unpublishedFrom = (minimum as string)?.Trim();
            if (unpublishedFrom == null || (unpublishedFrom.Length > 0 && StageRules.Numeric(unpublishedFrom) == null))
                throw new ArgumentException("待发布起始版本请填写 1.0.0 这样的版本号，或留空关闭。");
        }
        string? uiTheme = null;
        if (args.TryGetValue("uiTheme", out var rawUi))
        {
            uiTheme = rawUi as string;
            if (uiTheme == null || !UiThemes.Contains(uiTheme, StringComparer.Ordinal))
                throw new ArgumentException("请选择有效的管理器主题。");
        }

        bool? planNotices = null;
        if (args.ContainsKey("planNotices"))
            planNotices = Json.GetBool(args, "planNotices") ?? throw new ArgumentException("请选择是否显示方案失败提示。");
        long? searchLimit = null;
        if (args.ContainsKey("searchLimit"))
        {
            searchLimit = Json.GetLong(args, "searchLimit");
            if (!searchLimit.HasValue || searchLimit.Value is < 0 or > MaxSearchLimit)
                throw new ArgumentException("请选择有效的搜索历史条数。");
        }

        var font = Typography.Validate(args.TryGetValue("font", out var rf) ? Json.AsDict(rf) : Font, Font);
        var shortcuts = args.TryGetValue("shortcuts", out var rs) ? ValidateShortcuts(Json.AsDict(rs)) : null;

        var opener = PathUtil.InputPath(Json.GetString(args, "opener") ?? Opener());
        if (opener.Length > 0 && opener != Opener())
        {
            if (!PathUtil.IsAbsolute(opener) || !opener.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(opener))
                throw new ArgumentException("请选择已安装的文件管理器程序。");
        }

        Workspace? layout = _layout;
        var project = ProjectRoot;
        var rawWs = WorkspacePath();
        if (args.TryGetValue("directories", out var rawDirs))
        {
            layout = new Workspace(Json.AsDict(rawDirs), validate: creator.Value);
            project = layout.Roots.Count > 0 ? (Path.GetDirectoryName(layout.Roots.Values.First()) ?? _defaultProject) : _defaultProject;
            rawWs = layout.Roots.Count > 0 ? project : "";
        }
        else if (args.TryGetValue("workspace", out var rawWsObj))
        {
            rawWs = PathUtil.InputPath(rawWsObj?.ToString());
            project = rawWs.Length > 0 ? Workspace.LegacyRoot(rawWs, creator.Value) : _defaultProject;
            layout = null;
        }

        var program = PathUtil.InputPath(Json.GetString(args, "program"));
        var oldProg = GetPref("program") as string ?? "";
        // A read-only or simulated client must never be replaced by a live client.
        if (program != oldProg && Wind.GetType() != typeof(WindClient))
            throw new InvalidOperationException("当前环境不允许更改清风程序路径。");
        if (program.Length > 0 && program != oldProg)
        {
            if (!PathUtil.IsAbsolute(program)
                || !string.Equals(Path.GetFileName(program), "wind_input.exe", StringComparison.OrdinalIgnoreCase)
                || !File.Exists(program))
                throw new ArgumentException("请选择清风安装目录中的 wind_input.exe。");
        }
        var replacement = program != oldProg ? new WindClient(program) : Wind;
        Examples.Cancel();

        long? previewLimit = null;
        if(args.ContainsKey("previewLimitMB"))
            previewLimit=Json.GetLong(args,"previewLimitMB") ?? throw new ArgumentException("请检查预览缓存上限。");

        void SaveSettings() => Db.RunInTransaction(() =>
        {
            if(previewLimit.HasValue)PutPref("previewLimitMB",previewLimit.Value);
            PutPref("creator", creator.Value);
            if (stages != null) PutPref("stageRules", stages.Rows);
            if (unpublishedFrom != null) PutPref("unpublishedFrom", unpublishedFrom);
            PutPref("workspace", rawWs.Length > 0 ? project : "");
            if (layout != null) PutPref("workspaceDirs", layout.Options);
            else if (args.ContainsKey("workspace")) Db.Execute("DELETE FROM prefs WHERE key='workspaceDirs'");
            PutPref("program", program);
            PutPref("quantity", count.Value);
            if (planNotices.HasValue) PutPref("planNotices", planNotices.Value);
            if (args.ContainsKey("dictionaryEnabled"))
                PutPref("dictionaryEnabled", Json.GetBool(args,"dictionaryEnabled") ?? throw new ArgumentException("请选择是否启用词库管理。"));
            if(args.ContainsKey("activityPolicy"))
                Plans.ConfigureActivity(Json.AsDict(args["activityPolicy"])??throw new ArgumentException("请检查执行记录设置。"));
            PutPref("author", author);
            PutPref("opener", opener);
            PutPref("font", font);
            if (uiTheme != null) PutPref("uiTheme", uiTheme);
            if (searchLimit.HasValue)
            {
                PutPref("searchLimit", searchLimit.Value);
                var hist = Json.AsDict(GetPref("searchHistory")) ?? new();
                if (searchLimit.Value == 0)
                    PutPref("searchHistory", new Dictionary<string, object?>());
                else
                {
                    var trimmed = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var kv in hist)
                        trimmed[kv.Key] = (Json.AsArray(kv.Value) ?? []).Take((int)searchLimit.Value).ToList();
                    PutPref("searchHistory", trimmed);
                }
            }
            if (args.TryGetValue("mainOrder", out var mo))
                PutPref("nav.main", ValidateMainOrder(mo));
            if (shortcuts != null)
            {
                PutPref("shortcuts", shortcuts.Where(p => OriginalShortcuts.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));
                PutPref("libraryShortcuts", shortcuts.Where(p => !OriginalShortcuts.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));
            }
        });

        bool trimmed = true;
        if(previewLimit.HasValue)
            trimmed=Previews.ChangeLimit(previewLimit.Value,Json.GetBool(args,"confirmPreviewTrim")==true,SaveSettings);
        else SaveSettings();

        _layout = layout;
        Creator = creator.Value;
        ProjectRoot = project;
        Wind = replacement;
        Author = author;
        Font = font;
        Wind.FontPrefs = font;
        var state = Refresh();
        if(!trimmed)state["previewTrimPending"]=true;
        return state;
    }

    public Dictionary<string, object?> Refresh()
    {
        if (Room.Original != null || GetPref(TrialRoom.JournalKey) != null)
        {
            try
            {
                var notice = Room.Close();
                TrialNotice = notice.Length > 0 ? notice : "已恢复上次试打前的清风设置。";
            }
            catch (Exception ex)
            {
                Current = null;
                Error = $"试打设置尚未恢复，请连接清风后刷新重试。{ex.Message}";
                return Snapshot();
            }
        }

        List<Dictionary<string, object?>> items;
        try
        {
            var (scanned, current) = Wind.Scan();
            items = scanned;
            Plans.SetInstalled(scanned);
            Error = "";
            Db.RunInTransaction(() =>
            {
                if (GetPref("trial") != null)
                {
                    Current = current;
                }
                else
                {
                    Observed(current);
                }
            }, immediate: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            Current = null;
            Error = ex.Message;
            items = new();
            Plans.SetInstalled(items);
        }

        _media.Clear();
        _photoPaths.Clear();
        if (Creator)
        {
            var stages = new StageRules(GetPref("stageRules", Array.Empty<object>()));
            if (!string.IsNullOrEmpty(WorkspacePath()) && Wind.Pipe == WindClient.PipePath)
                items = Works.Merge(items, Wind, Author, Layout, stages);
            else
                Works.Identify(items, Author, stages);
        }
        Items = items.ToDictionary(i => i["id"]!.ToString()!, StringComparer.Ordinal);
        return Snapshot();
    }

    internal List<string> OrderedMemberIds(long gid) => (List<string>)BuildGroup(gid,"")["members"]!;

    private Dictionary<string, object?> BuildGroup(long gid, string name)
    {
        var members = Db.Query("SELECT theme FROM members WHERE gid=? ORDER BY rowid", gid)
            .Select(r => r[0]?.ToString() ?? "");
        return BuildGroup(gid, name, members, GetPref($"group.{gid}"));
    }

    private static Dictionary<string, object?> BuildGroup(long gid, string name, IEnumerable<string> source, object? saved)
    {
        var prefs = Json.AsDict(saved) ?? new();
        var order = (Json.AsArray(prefs.TryGetValue("order", out var oo) ? oo : null) ?? []).OfType<string>().ToList();
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count; i++) rank[order[i]] = i;
        var members = source
            .Select((key, idx) => (Key: key, Idx: idx, Rank: rank.TryGetValue(key, out var r) ? r : rank.Count))
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Idx)
            .Select(x => x.Key)
            .ToList();
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = gid,
            ["name"] = name,
            ["members"] = members,
            ["sort"] = Json.GetString(prefs, "sort")
        };
    }

    private bool SortGroup(long gid, string sort, List<string>? order = null)
    {
        var row = Db.QueryOne("SELECT name FROM groups WHERE id=?", gid);
        if (row == null || !GroupPhrase.Sorts.Contains(sort, StringComparer.Ordinal))
            throw new ArgumentException("分组或排序方式无效。");
        var members = (List<string>)BuildGroup(gid, row[0]?.ToString() ?? "")["members"]!;
        if (order != null)
        {
            if (sort != "custom" || order.Count != members.Count || !order.ToHashSet(StringComparer.Ordinal).SetEquals(members))
                throw new InvalidOperationException("分组成员已变化，请刷新后重试。");
            members = order;
        }
        Db.RunInTransaction(() => PutPref($"group.{gid}", new Dictionary<string, object?> { ["sort"] = sort, ["order"] = members }));
        return true;
    }

    private const string DefaultUnpublishedFrom = "1.0.0";
    private MarketCatalog? _market;
    internal MarketCatalog Market => _market ??= MarketCatalog.Load(Db);
    public Dictionary<string, object?> SaveMarket(MarketCatalog catalog)
    {
        catalog.Save(Db);
        _market = catalog;
        return MatchMarket(GetPref("unpublishedFrom") as string ?? DefaultUnpublishedFrom);
    }

    private Dictionary<string, object?> MatchMarket(string minimum) =>
        Market.Match(Items.Values, Creator ? StageRules.Numeric(minimum) : null);

    public Dictionary<string, object?> Snapshot()
    {
        var folders = new GroupFolders(this);
        var groups = new List<Dictionary<string, object?>>();
        var members = Db.Query("SELECT gid,theme FROM members ORDER BY rowid")
            .ToLookup(row => (long)row[0]!, row => row[1]?.ToString() ?? "");
        var orders = Db.Query("SELECT g.id,p.value FROM groups g JOIN prefs p ON p.key='group.' || g.id")
            .ToDictionary(row => (long)row[0]!, row => row[1] is string raw ? Json.Deserialize(raw) : null);
        foreach (var node in folders.Walk())
        {
            var id = (long)node["id"]!;
            orders.TryGetValue(id, out var order);
            var merged = BuildGroup(id, node["name"]!.ToString()!, members[id], order);
            foreach (var kv in node) merged[kv.Key] = kv.Value;
            groups.Add(merged);
        }

        var note = TrialNotice;
        TrialNotice = "";
        var favs = Db.Query("SELECT theme FROM favorites").Select(r => r[0]?.ToString() ?? "").ToList();
        var recent = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var r in Db.Query("SELECT theme, seen, uses FROM recent"))
            recent[r[0]?.ToString() ?? ""] = new[] { Convert.ToInt64(r[1]), Convert.ToInt64(r[2]) };

        var settings = Settings();
        var view = GetPref("namesOnly") is true ? "names" : (GetPref("view") as string ?? "compact");
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["settings"] = settings,
            ["market"] = MatchMarket((string)settings["unpublishedFrom"]!),
            ["items"] = Items.Values.ToList(),
            ["current"] = Current,
            ["error"] = Error,
            ["notice"] = note,
            ["view"] = view,
            ["groups"] = groups,
            ["favorites"] = favs,
            ["recent"] = recent
        };
    }

    private Dictionary<string, object?> AddMembers(List<string> keys, long? gid, string name, long? parent)
    {
        if (keys.Count == 0 || keys.Any(k => !Items.ContainsKey(k)))
            throw new InvalidOperationException("所选主题已变化，请刷新后重试。");
        var unique = keys.Distinct(StringComparer.Ordinal).ToList();
        int added = 0;
        string finalName = name;

        Db.RunInTransaction(() =>
        {
            if (!gid.HasValue)
            {
                finalName = name.Trim();
                if (finalName.Length is < 1 or > 32) throw new ArgumentException("分组名需要 1 至 32 个字。");
                gid = new GroupFolders(this).Create(finalName, parent);
            }
            else
            {
                var row = Db.QueryOne("SELECT name FROM groups WHERE id=?", gid.Value)
                          ?? throw new InvalidOperationException("分组已不存在，请刷新。");
                finalName = row[0]?.ToString() ?? "";
            }
            foreach (var k in unique)
                added += Db.Execute("INSERT OR IGNORE INTO members(gid,theme) VALUES(?,?)", gid.Value, k);
            var pref = Json.AsDict(GetPref($"group.{gid.Value}"));
            if (added > 0 && pref != null)
            {
                PutPref($"group.{gid.Value}", new Dictionary<string, object?>
                {
                    ["sort"] = Json.GetString(pref, "sort"),
                    ["order"] = BuildGroup(gid.Value, finalName)["members"]
                });
            }
        }, immediate: !gid.HasValue);

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["state"] = Snapshot(),
            ["added"] = added,
            ["name"] = finalName
        };
    }

    private Dictionary<string, object?> Edit(string op, Dictionary<string, object?> args)
    {
        var key = Json.GetString(args, "key");
        var gid = Json.GetLong(args, "gid");
        if (op is "favorite" or "member" && (key == null || !Items.ContainsKey(key)))
            throw new InvalidOperationException("找不到主题，请刷新列表。");
        if (op is "member" or "rename" or "remove" && (!gid.HasValue || Db.QueryOne("SELECT id FROM groups WHERE id=?", gid.Value) == null))
            throw new InvalidOperationException("分组已不存在，请刷新。");
        string name = "";
        if (op is "create" or "rename")
        {
            name = (Json.GetString(args, "name") ?? "").Trim();
            if (name.Length is < 1 or > 32) throw new ArgumentException("分组名需要 1 至 32 个字。");
        }

        bool needsImmediate = op is "create" or "moveGroup" or "orderGroups" or "groupIcon" or "remove";
        Db.RunInTransaction(() =>
        {
            switch (op)
            {
                case "favorite":
                    if (Json.GetBool(args, "on") == true)
                        Db.Execute("INSERT OR IGNORE INTO favorites VALUES(?)", key);
                    else
                        Db.Execute("DELETE FROM favorites WHERE theme=?", key);
                    break;
                case "member":
                    if (Json.GetBool(args, "on") == true)
                        Db.Execute("INSERT OR IGNORE INTO members VALUES(?,?)", gid!.Value, key);
                    else
                        Db.Execute("DELETE FROM members WHERE gid=? AND theme=?", gid!.Value, key);
                    var pref = Json.AsDict(GetPref($"group.{gid!.Value}"));
                    if (pref != null)
                        PutPref($"group.{gid!.Value}", new Dictionary<string, object?>
                        {
                            ["sort"] = Json.GetString(pref, "sort"),
                            ["order"] = BuildGroup(gid!.Value, "")["members"]
                        });
                    break;
                case "create":
                    var created = new GroupFolders(this).Create(name, Json.GetLong(args, "parent"));
                    if (key != null && Items.ContainsKey(key))
                        Db.Execute("INSERT INTO members VALUES(?,?)", created, key);
                    break;
                case "moveGroup":
                    new GroupFolders(this).Move(gid!.Value, Json.GetLong(args, "parent"));
                    break;
                case "orderGroups":
                    new GroupFolders(this).Reorder(
                        Json.GetLong(args, "parent"),
                        ToLongList(args, "previous"),
                        ToLongList(args, "order"));
                    break;
                case "groupIcon":
                    new GroupFolders(this).ChangeIcon(gid!.Value, Json.GetString(args, "icon") ?? "", Json.GetBool(args, "recursive") == true);
                    break;
                case "remove":
                    Plans.CheckRemoval(gid!.Value,ToStringList(args,"confirmed"));
                    new GroupFolders(this).Remove(gid!.Value);
                    break;
                case "rename":
                    Db.Execute("UPDATE groups SET name=? WHERE id=?", name, gid!.Value);
                    break;
                default:
                    throw new ArgumentException("不支持的操作");
            }
        }, immediate: needsImmediate);

        return Snapshot();
    }

    private bool LaunchFolder(string path)
    {
        var opener = Opener();
        if (string.IsNullOrEmpty(opener) || !File.Exists(opener))
        {
            PathUtil.OpenWithShell(path);
            return true;
        }
        if (!PathUtil.IsAbsolute(opener) || !opener.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("文件管理器路径无效。");
        var isOneCmd = string.Equals(Path.GetFileName(opener), "OneCommander.exe", StringComparison.OrdinalIgnoreCase);
        var argument = WindClient.QuoteArg(path);
        var argStr = isOneCmd ? $"-o {argument} -newtab" : argument;
        Process.Start(new ProcessStartInfo
        {
            FileName = opener,
            Arguments = argStr,
            WorkingDirectory = Path.GetDirectoryName(opener) ?? "",
            UseShellExecute = false,
            CreateNoWindow = false
        });
        return true;
    }

    private Works.AlbumResult MediaFor(string key)
    {
        if (!Creator) throw new InvalidOperationException("请先启用制作模式。");
        if (!Items.TryGetValue(key, out var item)) throw new InvalidOperationException("作品已变化，请刷新。");
        if (!_media.TryGetValue(key, out var album))
        {
            album = !string.IsNullOrEmpty(WorkspacePath())
                ? Works.BuildAlbum(item, Layout, LocalConfig, Aliases)
                : new Works.AlbumResult(new() { ["images"] = new List<object>(), ["folders"] = new List<string>(), ["docs"] = new List<string>() },
                    new(), new(), new());
            _media[key] = album;
        }
        return album;
    }

    private byte[] NativePng(string key, string layout, string style, int? count, bool toolbar, bool force)
    {
        var entry=Previews.Key(Items[key],Wind.EngineStamp,Wind.UserThemesDir,new(
            toolbar?"toolbar":count.HasValue?"candidate":"gallery", layout,style,count,
            Json.GetString(Font,"candidate"),Json.GetLong(Font,"points"),Json.GetLong(Font,"weight")));
        if(!force && Previews.ReadPng(entry,1) is { } hit)return hit[0];
        var png=toolbar ? Wind.RenderToolbar(key,style) : Wind.Render(key,layout,style,count);
        Previews.WritePng(entry,[png]);
        return png;
    }

    private static string ImageData(byte[] png) => PreviewCache.Prefix + Convert.ToBase64String(png);

    private object? Preview(string key, string layout, string style, bool force, bool binary)
    {
        if (!Items.ContainsKey(key) || layout is not ("horizontal" or "vertical") || style is not ("light" or "dark"))
            throw new ArgumentException("无效的预览请求");
        if (!IsInstalled(key))
        {
            var images = (List<Dictionary<string, object?>>)MediaFor(key).Payload["images"]!;
            foreach (var cat in new[] { "预览", "过程", "原稿" })
            {
                var found = images.FirstOrDefault(e => e["category"]?.ToString() == cat);
                if (found != null) return found["url"]?.ToString();
            }
            return null;
        }
        if (string.IsNullOrEmpty(Current)) return null;
        var png = NativePng(key,layout,style,null,false,force);
        return binary ? png : ImageData(png);
    }

    internal void RecordSwitch(string key,string previous,bool manual)
    {
        Observed(key,previous);
        if(manual) PutPref("lastManualSwitch",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    private Dictionary<string, object?> Apply(string key, string expected)
    {
        SwitchGate.Check(this);
        if (string.IsNullOrEmpty(Current) || expected != Current || !IsInstalled(key))
            throw new InvalidOperationException("请先刷新，确认清风在线且目标主题仍已安装。");
        var old = Wind.Switch(key, expected);
        Db.RunInTransaction(() => RecordSwitch(key, old, true));
        return Snapshot();
    }

    private (string Name, HashSet<string> Marks) PictureMarks()
    {
        var name = "pictureFavorites:" + PathUtil.TrimEndSep(ProjectRoot).ToLowerInvariant();
        var set = (Json.AsArray(GetPref(name)) ?? []).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return (name, set);
    }

    private string PhotoFile(Dictionary<string, object?> args, bool drag)
    {
        var rel = Json.GetString(args, "path") ?? "";
        var token = Json.GetString(args, "id") ?? "";
        var owner = Json.GetString(args, "owner");
        Works.AlbumResult? album = owner != null && _media.TryGetValue(owner, out var a) ? a : null;
        if (token == "cover" && album != null)
        {
            var images = (List<Dictionary<string, object?>>)album.Payload["images"]!;
            var cover = images.FirstOrDefault(x => x["id"]?.ToString() == "cover" && x["path"]?.ToString() == rel);
            if (cover != null)
            {
                const string suffix = " / preview.png";
                var pkgRel = rel.EndsWith(suffix, StringComparison.Ordinal) ? rel.Substring(0, rel.Length - suffix.Length) : rel;
                var pkg = Layout.Resolve(pkgRel, "packages", "archive");
                if (!File.Exists(pkg)) throw new InvalidOperationException("主题包已移除，请刷新。");
                if (!drag) return pkg;
                _dragDir ??= Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"WTM-cover-{Guid.NewGuid():N}")).FullName;
                var url = cover["url"]!.ToString()!;
                var png = Convert.FromBase64String(url.Substring(url.IndexOf(',') + 1));
                var file = Path.Combine(_dragDir, $"preview-{PathUtil.Sha256Hex(png).Substring(0, 12)}.png");
                if (!File.Exists(file)) File.WriteAllBytes(file, png);
                return file;
            }
        }
        string? source = null;
        if (!_photoPaths.TryGetValue((rel, token), out source) && album != null)
            album.Files.TryGetValue(token, out source);
        if (!string.IsNullOrEmpty(source)
            && string.Equals(PathUtil.TrimEndSep(source!), Layout.Resolve(rel), StringComparison.OrdinalIgnoreCase)
            && File.Exists(source!)
            && Works.AssetExtensions.Contains(Path.GetExtension(source!)))
            return source!;
        throw new InvalidOperationException("图片已移除或位置已变化，请刷新。");
    }

    private bool ManagePhoto(string op, Dictionary<string, object?> args)
    {
        var rel = Json.GetString(args, "path") ?? "";
        var token = Json.GetString(args, "id") ?? "";
        var entry = (rel, token);
        if (string.IsNullOrEmpty(WorkspacePath()) || !_photoPaths.TryGetValue(entry, out var source))
            throw new InvalidOperationException("图片目录已变化，请刷新。");

        var (name, marks) = PictureMarks();
        if (op == "recyclePhoto")
        {
            if (string.IsNullOrEmpty(source)) throw new InvalidOperationException("不能单独删除主题包内的封面。");
            var path = PathUtil.TrimEndSep(source!);
            if (Works.IsProjectAsset(Layout, path))
                throw new InvalidOperationException("工程素材可能被主题引用，不能在图片库中删除。");
            if (!string.Equals(path, Layout.Resolve(rel), StringComparison.OrdinalIgnoreCase)
                || !PathUtil.IsDirectPath(path) || !File.Exists(path)
                || !Works.AssetExtensions.Contains(Path.GetExtension(path)))
                throw new InvalidOperationException("图片路径已变化，请刷新。");

            var ticks = PathUtil.MtimeTicks(path);
            var size = PathUtil.FileSize(path);
            var owner = Json.GetString(args, "owner") ?? "";
            var prefixes = new List<(string Prefix, string Rel)> { (owner, rel) };
            var role = Layout.Role(rel) ?? "";
            if (role == "originals" || role.StartsWith("extra", StringComparison.Ordinal))
            {
                int slash = rel.IndexOf('/');
                if (slash >= 0) prefixes.Add((role, rel.Substring(slash + 1)));
            }
            if (!prefixes.Any(p => PathUtil.Sha256Hex($"{p.Prefix}:{p.Rel}:{ticks}:{size}") == token))
                throw new InvalidOperationException("图片已更改，请刷新后重新选择。");

            Recycle.SendToRecycleBin(path);
            _media.Clear();
            _photoPaths = _photoPaths.Where(kv => kv.Value != source).ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        if (op == "favoritePhoto" && Json.GetBool(args, "favorite") == true)
            marks.Add(rel);
        else
            marks.Remove(rel);

        Db.RunInTransaction(() => PutPref(name, marks.OrderBy(x => x, StringComparer.Ordinal).ToList()));
        return marks.Contains(rel);
    }

    public object? Request(string op, Dictionary<string, object?> args) => Request(op,args,binaryGallery:false);

    public object? Request(string op, Dictionary<string, object?> args, bool binaryGallery)
    {
        if (op == "addMembers")
            return AddMembers(ToStringList(args, "keys"), Json.GetLong(args, "gid"), Json.GetString(args, "name") ?? "", Json.GetLong(args, "parent"));

        var key = Json.GetString(args, "key");
        if (op is "searchHistory" or "removeSearchTerm")
            return SearchHistory(Json.GetString(args, "scope"), Json.GetString(args, "term"), remove: op == "removeSearchTerm");

        if (op is "shutdown" or "roomExit")
        {
            var notice = Room.Close();
            return op == "roomExit" ? notice : true;
        }
        if (op is "roomFocus" or "roomUpdate" or "roomReset" or "roomSync" or "roomRetry")
            return Room.Operate(op, args);
        if (op == "roomPaper")
        {
            // 仅保存 WTM 浅色界面的稿纸偏好，独立于清风试打设置及恢复记录。
            var dark = Json.GetBool(args, "dark") ?? throw new ArgumentException("无效的稿纸背景。");
            Db.RunInTransaction(() => PutPref("lightUiDarkPaper", dark));
            return true;
        }
        if (op == "roomOpen")
        {
            Examples.Cancel();
            return Room.Start();
        }
        if (op is not ("refresh" or "cancelExamples" or "native" or "preview" or "album" or "fonts")
            && (Room.Original != null || GetPref(TrialRoom.JournalKey) != null))
            throw new InvalidOperationException("请先退出试打室或刷新以恢复试打设置。");

        switch (op)
        {
            case "openDictionary":
                if (GetPref("dictionaryEnabled") is not true) throw new InvalidOperationException("请先在常规设置中启用词库管理。");
                return Path.Combine(Profile, "WDM");
            case "previewStorage": return Previews.Usage();
            case "clearPreviews":
                if(Json.GetBool(args,"confirmed")!=true)throw new ArgumentException("请确认清理预览缓存。");
                Examples.Cancel();
                return Previews.Clear();
            case "resetPreview":
                if(key==null || !Items.ContainsKey(key))throw new ArgumentException("无效的主题。");
                Examples.Cancel();
                return Previews.Clear(key);
            case "backupStorage": return Storage.Overview();
            case "openBackupFolder": return LaunchFolder(Storage.Folder(key ?? ""));
            case "clearBackups": return Storage.Clear(Json.GetString(args,"token") ?? "");
            case "aboutLink":
                if (key == "data") return LaunchFolder(Profile);
                if (key == null || !ProjectLinks.TryGetValue(key, out var suffix))
                    throw new ArgumentException("未知的项目链接。");
                PathUtil.OpenWithShell($"https://github.com/{Repository}{suffix}");
                return true;
            case "detectDirectories":
                return Workspace.Detect(Json.GetString(args, "root") ?? "", Layout);
            case "sortGroup":
                return SortGroup(Json.GetLong(args, "gid") ?? -1, Json.GetString(args, "sort") ?? "",
                    args.TryGetValue("order", out var ordObj) && ordObj != null ? ToStringList(args, "order") : null);
            case "themePlans": return Plans.List();
            case "planSnapshot": return Plans.Snapshot();
            case "planActivity": return Plans.ActivityPage(args);
            case "activityStorage": return Plans.ActivityStorage();
            case "groupImpact": return Plans.GroupImpact(Json.GetLong(args,"gid")??-1);
            case "remove": return SwitchGate.Enter(()=>Edit(op,args));
            case "themeCounts": return Phrase.ThemeCounts();
            case "launchPhrases": return Phrase.LaunchPhrases();
            case "changeLaunchPhrase":
                return Phrase.ChangeLaunchPhrase(Json.GetString(args,"id") ?? "", Json.GetString(args,"action") ?? "",
                    Json.GetString(args,"code") ?? "");
            case "planLinks": return Phrase.ThemePage(plansOnly:true);
            case "repairPlanPaths": return Phrase.RepairPlanPaths(ToStringList(args,"ids"));
            case "previewPlan": return Plans.Preview(args);
            case "savePlan": return Plans.Save(args);
            case "deletePlan": return Plans.Delete(Json.GetString(args,"id") ?? "", Json.GetString(args,"revision") ?? "",ToStringList(args,"confirmed"));
            case "executePlan": return Plans.ExecuteFromPage(Json.GetString(args,"id") ?? "");
            case "linkPlan": return Phrase.LinkPlan(Json.GetString(args,"id") ?? "", Json.GetString(args,"code") ?? "",
                Json.GetString(args,"revision") ?? "", Json.GetString(args,"name"));
            case "themePhrases":
                return Phrase.ThemePage(plansOnly:false);
            case "previewNewPhrase":
            case "previewPhraseEdit":
                return Phrase.PreviewEdit(
                    op == "previewNewPhrase" ? null : Json.GetString(args, "id") ?? "", Json.GetString(args, "name") ?? "",
                    Json.GetString(args, "code") ?? "", Json.GetString(args, "mode") ?? "",
                    ToStringList(args, "keys"), Json.GetBool(args, "enabled") ?? throw new ArgumentException("请选择启用状态。"),
                    RequireInt32(args, "weight", "权重和顺序请填写整数。"),
                    RequireInt32(args, "position", "权重和顺序请填写整数。"),
                    args.TryGetValue("labels", out var labels) ? Json.AsDict(labels) ?? throw new ArgumentException("候选名称无效。") : null);
            case "savePhraseEdit":
                return Phrase.SaveEdit(Json.GetString(args, "token") ?? "");
            case "deleteThemePhrase":
                return Phrase.Delete(Json.GetString(args, "id") ?? "");
            case "preparePhrase":
            {
                bool recursive = false;
                if (args.TryGetValue("recursive", out var rawRec) && rawRec != null)
                {
                    if (rawRec is not bool b) throw new ArgumentException("请选择有效的导入范围。");
                    recursive = b;
                }
                return Phrase.Prepare(
                    Json.GetLong(args, "gid") ?? -1,
                    ToStringList(args, "keys"),
                    Json.GetString(args, "name") ?? "",
                    Json.GetString(args, "code") ?? "",
                    RequireInt32(args, "weight", "权重和顺序请填写整数。"),
                    RequireInt32(args, "position", "权重和顺序请填写整数。"),
                    Json.GetString(args, "sequence") ?? "current",
                    recursive, Json.GetString(args, "mode") ?? "cycle");
            }
            case "importPhrase":
                return Phrase.Commit(Json.GetString(args, "token") ?? "", Json.GetBool(args, "remember") == true);
            case "planThemes":
                return Batch.Plan(
                    Json.GetString(args, "action") ?? "",
                    args.TryGetValue("keys", out var pk) && pk != null ? ToStringList(args, "keys") : null,
                    args.TryGetValue("files", out var pf) && pf != null ? ToStringList(args, "files") : null,
                    Json.GetString(args, "folder"));
            case "runTheme":
                return Batch.Execute(Json.GetString(args, "token") ?? "", Json.GetBool(args, "overwrite") == true);
            case "cancelThemes":
                Batch.Clear(args.ContainsKey("tokens") ? ToStringList(args,"tokens") : null);
                return true;
            case "fonts":
                return Json.GetBool(args,"includeSaved")==true ? Typography.EditorInventory(Font) : Typography.Inventory(refresh:true);
            case "navigation":
            {
                var section = Json.GetString(args, "section");
                if (section == "main")
                {
                    var mainOrder = ValidateMainOrder(args.TryGetValue("order", out var mo) ? mo : null);
                    Db.RunInTransaction(() => PutPref("nav.main", mainOrder));
                    return true;
                }
                var sort = Json.GetString(args, "sort");
                var folded = Json.GetBool(args, "folded");
                var rawOrder = Json.AsArray(args.TryGetValue("order", out var no) ? no : null);
                var prefix = section == "authors" ? "a:" : "s:";
                if (section is not ("authors" or "series")
                    || sort is not ("most" or "least" or "recent" or "oldest" or "manual")
                    || !folded.HasValue || rawOrder == null
                    || rawOrder.Any(x => x is not string s || !s.StartsWith(prefix, StringComparison.Ordinal))
                    || rawOrder.Length != rawOrder.Distinct().Count())
                    throw new ArgumentException("分类排序设置无效。");
                Db.RunInTransaction(() => PutPref("nav." + section, new Dictionary<string, object?>
                {
                    ["sort"] = sort,
                    ["order"] = rawOrder.Cast<string>().ToList(),
                    ["folded"] = folded.Value
                }));
                return true;
            }
            case "groupFolded":
            {
                var gid = Json.GetLong(args, "gid") ?? throw new ArgumentException("请选择分组。");
                var folded = Json.GetBool(args, "folded") ?? throw new ArgumentException("无效的分组折叠状态。");
                Db.RunInTransaction(() =>
                {
                    if (Db.QueryOne("SELECT id FROM groups WHERE id=?", gid) == null)
                        throw new InvalidOperationException("分组已不存在，请刷新。");
                    if (folded) PutPref($"foldedGroup.{gid}", true);
                    else Db.Execute("DELETE FROM prefs WHERE key=?", $"foldedGroup.{gid}");
                }, immediate: true);
                return true;
            }
            case "tagFiltersExpanded":
            case "paneFactsExpanded":
            case "paneFilesExpanded":
            case "phraseExpanded":
            {
                var open = Json.GetBool(args, "open") ?? throw new ArgumentException("无效的展开状态。");
                Db.RunInTransaction(() => PutPref(op, open));
                return true;
            }
            case "phraseWidth":
            {
                var w = Json.GetLong(args, "width");
                if (!w.HasValue || (w.Value != 0 && w.Value is < 144 or > 760))
                    throw new ArgumentException("无效的短语列表宽度。");
                Db.RunInTransaction(() => PutPref("phraseWidth", w.Value));
                return true;
            }
            case "paneWidth":
            {
                var w = Json.GetLong(args, "width");
                if (!w.HasValue || (w.Value != 0 && w.Value is < 264 or > 760))
                    throw new ArgumentException("无效的详情栏宽度。");
                Db.RunInTransaction(() => PutPref("paneWidth", w.Value));
                return true;
            }
            case "sidebar":
            {
                var w = Json.GetLong(args, "width");
                var col = Json.GetBool(args, "collapsed");
                if (!w.HasValue || !col.HasValue || (w.Value != 0 && w.Value is < 88 or > 360))
                    throw new ArgumentException("无效的侧栏宽度。");
                var prefs = new Dictionary<string, object?> { ["width"] = w.Value, ["collapsed"] = col.Value };
                if (w.Value is > 0 and < 156)
                {
                    prefs["width"] = 156;
                    prefs["narrowWidth"] = w.Value;
                }
                Db.RunInTransaction(() => PutPref("sidebar", prefs));
                return true;
            }
            case "settings":
                return Configure(args);
        }

        if (!Creator && CreatorOnlyOps.Contains(op))
            throw new InvalidOperationException("请先启用制作模式。");

        if (op is "dragPhoto" or "photoFolder")
        {
            var file = PhotoFile(args, op == "dragPhoto");
            return op == "dragPhoto" ? file : LaunchFolder(Path.GetDirectoryName(file)!);
        }

        if (op == "apply" && Json.GetString(args, "intent") != "pane")
            throw new InvalidOperationException("WTM 仅允许通过详情面板的使用按钮切换主题。");
        if (op is "trial" or "inspect" or "import")
            throw new InvalidOperationException("WTM 已停用此旧版操作，请使用试打室或导入主题。");

        switch (op)
        {
            case "native":
            {
                if (string.IsNullOrEmpty(Current) || !IsInstalled(key))
                    throw new InvalidOperationException("实时预览需要连接清风并已安装该主题。");
                var layout = Json.GetString(args, "layout") ?? "";
                var style = Json.GetString(args, "style") ?? "";
                var count = Json.GetLong(args, "count") ?? -1;
                if (layout is not ("vertical" or "horizontal") || style is not ("light" or "dark") || count is < 2 or > 10)
                    throw new ArgumentException("预览参数无效。");
                return ImageData(NativePng(key!,layout,style,(int)count,Json.GetString(args,"kind")=="toolbar",Json.GetBool(args,"force")==true));
            }
            case "openLicense":
                if (key == null || !Items.TryGetValue(key, out var licenseItem))
                    throw new InvalidOperationException("请刷新主题库。");
                var origin = licenseItem;
                if (Creator && licenseItem.TryGetValue("project", out var projectValue) &&
                    Json.AsDict(projectValue) is { } sourceProject && Json.GetBool(sourceProject, "editable") == true)
                    origin = sourceProject;
                var link = origin.TryGetValue("terms", out var termsValue) ? Json.GetString(Json.AsDict(termsValue), "license_url")?.Trim() : null;
                if (link != Json.GetString(args, "url")) throw new InvalidOperationException("协议链接已变化，请刷新。");
                PathUtil.OpenWithShell(ProjectMeta.LicenseUri(link).AbsoluteUri);
                return true;
            case "readThemeConfig":
                if (key == null || !Items.TryGetValue(key, out var configItem))
                    throw new InvalidOperationException("找不到当前主题，请刷新。");
                return ThemeConfig.Read(Creator ? Layout : null, Wind, configItem, args);
            case "inspectThemeConfig":
                if (!Creator) throw new InvalidOperationException("请先启用制作模式。");
                return ThemeConfig.Inspect(Json.GetString(args, "text") ?? "");
            case "saveThemeConfig":
            case "packageTarget":
            case "projectMeta":
            case "saveProjectMeta":
            case "sourceIndex":
                if (!Creator || string.IsNullOrEmpty(WorkspacePath()))
                    throw new InvalidOperationException("请先在制作模式下选择工程根目录。");
                if (op == "sourceIndex")
                    return ToSourceIndexPayload(Works.SourceIndex(Layout, Items, LocalConfig, Aliases));
                if (key == null || !Items.TryGetValue(key, out var metaItem))
                    throw new InvalidOperationException("找不到当前工程，请刷新。");
                if (op == "saveThemeConfig")
                {
                    var result = ThemeConfig.Save(Profile, Layout, Wind, metaItem, args);
                    if (result.ContainsKey("backup")) Storage.Maintain("ThemeMetadata");
                    if (Json.GetBool(result, "packageChanged") == true) Storage.Maintain("Overwritten");
                    if (result.TryGetValue("changed", out var changed) && changed is true && !IsInstalled(key))
                    {
                        // The source is already committed. A stale preview is recoverable separately.
                        try { Previews.Clear(key); }
                        catch (Exception ex) when (PreviewCache.Unavailable(ex)) { result["cacheWarning"] = true; }
                    }
                    return result;
                }
                ThemeConfig.Source(Layout, Wind, metaItem);
                if (op == "packageTarget")
                    return PackageMetadata.Offer(Layout, Wind, metaItem);
                if (op == "projectMeta")
                {
                    var info = ProjectMeta.Read(Layout, metaItem).Info;
                    info["packageTarget"] = PackageMetadata.Offer(Layout, Wind, metaItem);
                    return info;
                }
                var savedMetadata = ProjectMeta.Save(Profile, Layout, metaItem,
                    Json.GetString(args, "revision") ?? "",
                    Json.GetString(args, "description") ?? "",
                    Json.GetString(args, "tags") ?? "", Json.GetString(args, "packageStamp"), Wind, ProjectMeta.RequestedTerms(args));
                if (savedMetadata.ContainsKey("backup")) Storage.Maintain("ThemeMetadata");
                if (Json.GetBool(savedMetadata, "packageChanged") == true) Storage.Maintain("Overwritten");
                return savedMetadata;
            case "album":
                return MediaFor(key ?? "").Payload;
            case "favoritePhoto":
            case "recyclePhoto":
                return ManagePhoto(op, args);
            case "photoIndex":
                return BuildPhotoIndex(key, Json.GetBool(args, "reload") == true);
            case "compare":
                if (string.IsNullOrEmpty(Current) || !IsInstalled(key))
                    throw new InvalidOperationException("请先连接清风。");
                return Works.Compare(Items[key!], Wind.UserThemesDir, Layout);
            case "record":
            case "recordLinks":
            {
                var name = Json.GetString(args, "name") ?? "";
                var alb = MediaFor(key ?? "");
                if (op == "recordLinks")
                    return WorkDocuments.Links(alb, Layout, name, Json.AsArray(args["links"]) ?? Array.Empty<object?>());
                return PathUtil.ReadUtf8Lenient(WorkDocuments.Resolve(alb, Layout, name));
            }
            case "recordFolder":
            {
                var relative = Json.GetString(args,"path") ?? "";
                var folder = WorkDocuments.LocalPath(Layout, relative);
                if (!Directory.Exists(folder))
                    throw new InvalidOperationException("该目录已移动，请刷新。");
                return LaunchFolder(folder);
            }
            case "addImages":
            case "keepImage":
                return HandleSaveImages(op, key, args);
            case "project":
            case "folder":
            {
                if (op == "project")
                {
                    if (key == null || !Items.TryGetValue(key, out var pItem)
                        || pItem["project"] is not Dictionary<string, object?> pr)
                        throw new InvalidOperationException("未找到对应工程。");
                    var path = Layout.Resolve(pr["path"]!.ToString()!);
                    if (pr.TryGetValue("packageOnly", out var po) && po is true)
                    {
                        if (!File.Exists(path) || Layout.Role(pr["path"]!.ToString()!) != "packages")
                            throw new InvalidOperationException("工程包已移动，请刷新。");
                        path = Path.GetDirectoryName(path)!;
                    }
                    else if (!Directory.Exists(path) || Layout.Role(pr["path"]!.ToString()!) is not ("projects" or "archive"))
                        throw new InvalidOperationException("工程路径无效。");
                    return LaunchFolder(path);
                }
                var folderName = Json.GetString(args, "name") ?? "";
                if (!MediaFor(key ?? "").Roots.TryGetValue(folderName, out var folderPath)
                    || !Directory.Exists(folderPath) || !PathUtil.IsDirectPath(folderPath) || !Layout.Contains(folderPath))
                    throw new InvalidOperationException("该目录已移动，请刷新。");
                return LaunchFolder(folderPath);
            }
            case "cancelExamples":
                Examples.CancelChannel(Json.GetBool(args,"windows")==true);
                return true;
            case "view":
            {
                var v = Json.GetString(args, "value");
                if (v is not ("grid" or "compact" or "list" or "names"))
                    throw new ArgumentException("未知视图");
                Db.RunInTransaction(() =>
                {
                    PutPref("namesOnly", v == "names");
                    if (v != "names") PutPref("view", v);
                });
                return true;
            }
            case "refresh":
            {
                var snapshot = Refresh();
                if (!_headless && Room.Original == null && GetPref(TrialRoom.JournalKey) == null) Storage.Maintain();
                return snapshot;
            }
            case "preview":
                return Preview(key ?? "", Json.GetString(args, "layout") ?? "horizontal", Json.GetString(args, "style") ?? "light",Json.GetBool(args,"force")==true,binaryGallery);
            case "apply":
                return SwitchGate.Enter(()=>Apply(key ?? "", Json.GetString(args, "expected") ?? ""));
            default:
                return Edit(op, args);
        }
    }

    public Dictionary<string, string>? GetAlbumFiles(string? key) =>
        key != null && _media.TryGetValue(key, out var alb) ? alb.Files : null;

    private static Dictionary<string, object?> ToSourceIndexPayload(Works.AssetWalkResult res) => new(StringComparer.Ordinal)
    {
        ["images"] = res.Images,
        ["files"] = res.Files,
        ["skipped"] = res.Skipped,
        ["owners"] = res.Owners
    };

    private Dictionary<string, object?> BuildPhotoIndex(string? key, bool reload)
    {
        if (string.IsNullOrEmpty(WorkspacePath()))
            return new() { ["images"] = new List<object>(), ["skipped"] = new List<string>(), ["files"] = new Dictionary<string, string>() };
        if (key != null && !Items.ContainsKey(key))
            throw new InvalidOperationException("当前作品已移除，请刷新。");

        var result = new List<Dictionary<string, object?>>();
        var skipped = new List<string>();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var targets = key != null ? new[] { Items[key] } : Items.Values.ToArray();
        foreach (var item in targets)
        {
            var owner = item["id"]!.ToString()!;
            try
            {
                if (reload) _media.Remove(owner);
                var alb = MediaFor(owner);
                foreach (var kv in alb.Files) files[kv.Key] = kv.Value;
                foreach (var e in (List<Dictionary<string, object?>>)alb.Payload["images"]!)
                {
                    var p = e["path"]!.ToString()!;
                    if (paths.Add(p))
                    {
                        var copy = new Dictionary<string, object?>(e, StringComparer.Ordinal) { ["owner"] = owner };
                        result.Add(copy);
                    }
                }
            }
            catch { skipped.Add(owner); }
        }

        var layout = Layout;
        foreach (var kv in layout.Roots)
        {
            var role = kv.Key;
            var root = kv.Value;
            if (role != "originals" && (key != null || !role.StartsWith("extra", StringComparison.Ordinal)))
                continue;
            if (!Directory.Exists(root) || !PathUtil.IsDirectPath(root) || layout.Ignored(root))
                continue;
            try
            {
                var assets = role == "originals"
                    ? Works.SourceIndex(layout, Items, LocalConfig, Aliases, key)
                    : Works.WalkAssets(root, new(), "图片", role, null, layout);
                if (assets.Skipped > 0) skipped.Add(role);
                foreach (var img in assets.Images)
                {
                    if (key != null && img["owner"]?.ToString() != key) continue;
                    var relPath = layout.Relative(Path.Combine(root, img["path"]!.ToString()!.Replace('/', '\\')));
                    if (!paths.Add(relPath)) continue;
                    var copy = new Dictionary<string, object?>(img, StringComparer.Ordinal)
                    {
                        ["path"] = relPath,
                        ["category"] = role == "originals" ? "原稿" : "图片",
                        ["saved"] = false,
                        ["version"] = ""
                    };
                    result.Add(copy);
                    files[img["id"]!.ToString()!] = assets.Files[img["id"]!.ToString()!];
                }
            }
            catch { skipped.Add(role); }
        }

        var (_, marks) = PictureMarks();
        foreach (var img in result)
        {
            var p = img["path"]!.ToString()!;
            var id = img["id"]!.ToString()!;
            files.TryGetValue(id, out var src);
            _photoPaths[(p, id)] = src;
            img["canRecycle"] = src != null && !Works.IsProjectAsset(layout, src);
            img["favorite"] = marks.Contains(p);
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["images"] = result,
            ["skipped"] = skipped,
            ["files"] = files,
            ["managePhotos"] = true
        };
    }

    private Dictionary<string, object?> HandleSaveImages(string op, string? key, Dictionary<string, object?> args)
    {
        if (key == null || !Items.TryGetValue(key, out var item) || Room.Original != null)
            throw new InvalidOperationException("请先选择作品并退出试打。");
        var project = item.TryGetValue("project", out var po) ? po as Dictionary<string, object?> : null;
        Works.PreviewFolder(key, project, Layout);
        var version = project!["version"]?.ToString() ?? "";
        List<string> paths;
        string category;

        if (op == "keepImage")
        {
            var alb = MediaFor(key);
            var id = Json.GetString(args, "id") ?? "";
            var entry = ((List<Dictionary<string, object?>>)alb.Payload["images"]!)
                .FirstOrDefault(x => x["id"]?.ToString() == id);
            if (entry == null || !alb.Files.TryGetValue(id, out var srcPath)
                || entry["saved"] is true || entry["category"]?.ToString() != "过程")
                throw new InvalidOperationException("请选择尚未归入工程的试作图。");
            paths = [srcPath];
            category = entry["category"]!.ToString()!;
            version = entry["version"]?.ToString() ?? "";
        }
        else
        {
            paths = ToStringList(args, "files");
            category = Json.GetString(args, "category") ?? "";
            if (args.TryGetValue("version", out var vObj) && vObj != null)
            {
                version = vObj.ToString()!.Trim();
                if (version.Length > 0) PathUtil.SafePart(version);
            }
        }

        var saved = new List<string>();
        var failed = new List<string>();
        foreach (var f in paths)
        {
            try
            {
                var dest = Works.Preserve(key, version, category, f, project, Layout);
                saved.Add(Layout.Relative(dest));
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                failed.Add(ex.Message);
            }
        }
        _media.Remove(key);
        return new Dictionary<string, object?>(StringComparer.Ordinal) { ["saved"] = saved, ["failed"] = failed };
    }

    public static string FriendlyError(Exception ex)
    {
        if (ex.Message.Contains("UNIQUE constraint failed: groups.name"))
            return "已经有同名分组了，请换一个名称。";
        var msg = ex.Message;
        if (string.IsNullOrWhiteSpace(msg)) return "操作未完成，请刷新后重试。";
        return msg.Length > 500 ? msg.Substring(0, 500) : msg;
    }

    internal static long? ToLong(object? v) => v switch
    {
        int i => i,
        long l => l,
        _ => null
    };

    private static int RequireInt32(Dictionary<string, object?> args, string key, string message)
    {
        if (!args.TryGetValue(key, out var raw) || raw == null)
            throw new ArgumentException(message);
        long value = raw switch
        {
            int i => i,
            long l => l,
            _ => throw new ArgumentException(message)
        };
        if (value is < int.MinValue or > int.MaxValue)
            throw new ArgumentException(message);
        return (int)value;
    }

    private static List<string> ToStringList(Dictionary<string, object?> args, string key)
    {
        if (!args.TryGetValue(key, out var raw) || raw == null) return new();
        var arr = Json.AsArray(raw) ?? throw new ArgumentException("参数列表无效。");
        return arr.Select(x => x?.ToString() ?? "").ToList();
    }

    private static List<long> ToLongList(Dictionary<string, object?> args, string key)
    {
        if (!args.TryGetValue(key, out var raw) || raw == null) return new();
        var arr = Json.AsArray(raw) ?? throw new ArgumentException("参数列表无效。");
        return arr.Select(x => ToLong(x) ?? throw new ArgumentException("参数列表无效。")).ToList();
    }
}
