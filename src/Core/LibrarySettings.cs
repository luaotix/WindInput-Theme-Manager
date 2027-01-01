using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Wtm.Sqlite;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>
/// Owns the saved preferences and the active workspace, font and client of a single library.
/// </summary>
internal sealed class LibrarySettings
{
    // 0.8.0 保存设置时严格检查这五项，新增操作分开保存，让两个版本能共用个人库。
    private static readonly string[] OriginalShortcuts = ["search", "refresh", "rename", "room", "settings"];

    private static readonly Regex ShortcutRegex = new(@"^(?:Ctrl\+)?(?:Alt\+)?(?:Shift\+)?(?:[A-Z0-9,.]|F(?:[1-9]|1[0-2]))$", RegexOptions.Compiled);
    internal const string DefaultUnpublishedFrom = "1.0.0";
    private static readonly long[] AutoRefreshChoices = [0, 3, 10, 30, 60, 120, 300, 600];

    private readonly string _profile;
    private readonly SqliteDb _db;
    private readonly Row _localConfig;
    private readonly string _defaultProject;
    private readonly string _defaultOpener;
    private Workspace? _layout;

    internal bool Creator { get; private set; }
    internal string ProjectRoot { get; private set; }
    internal string Author { get; private set; }
    internal Row Font { get; private set; }
    internal WindClient Wind { get; private set; }

    internal LibrarySettings(string profile, SqliteDb db, Row localConfig, WindClient wind)
    {
        _profile = profile;
        _db = db;
        _localConfig = localConfig;
        Wind = wind;
        _defaultProject = MachineConfig.DefaultProject(_localConfig, AppDomain.CurrentDomain.BaseDirectory);
        _defaultOpener = Json.GetString(_localConfig, "fileManager") ?? "OneCommander.exe";

        Creator = GetPref("creator") is true;
        var savedWorkspace = GetPref("workspace") as string;
        ProjectRoot = !string.IsNullOrEmpty(savedWorkspace) ? PathUtil.TrimEndSep(savedWorkspace!) : _defaultProject;
        var savedDirs = Json.AsDict(GetPref("workspaceDirs"));
        _layout = savedDirs != null ? new Workspace(savedDirs) : null;
        Author = GetPref("author") as string ?? Json.GetString(_localConfig, "author") ?? "";
        Font = Json.AsDict(GetPref("font")) ?? Manager.TypographyDefaults();

        var savedProgram = GetPref("program") as string;
        if (!string.IsNullOrEmpty(savedProgram) && wind.GetType() == typeof(WindClient))
            Wind = new WindClient(savedProgram);
        Wind.FontPrefs = Font;
    }

    internal object? GetPref(string key, object? fallback = null)
    {
        var row = _db.QueryOne("SELECT value FROM prefs WHERE key=?", key);
        if (row == null || row[0] is not string raw) return fallback;
        return Json.Deserialize(raw);
    }

    internal void PutPref(string key, object? value) =>
        _db.Execute("INSERT OR REPLACE INTO prefs VALUES(?,?)", key, Json.Serialize(value));

    internal string WorkspacePath() => ResolveWorkspace(GetPref("workspace"));

    private string ResolveWorkspace(object? saved)
    {
        if (saved is string path) return path;
        return !string.IsNullOrEmpty(Json.GetString(_localConfig, "project")) ? _defaultProject : "";
    }

    internal Workspace Layout => _layout ?? Workspace.Legacy(WorkspacePath());

    internal string Opener() => ResolveOpener(GetPref("opener"));

    private string ResolveOpener(object? saved)
    {
        if (saved is string path) return path;
        return PathUtil.IsAbsolute(_defaultOpener) ? _defaultOpener : "";
    }

    internal void SetWorkspaceForTest(Workspace layout, string projectRoot)
    {
        _layout = layout;
        ProjectRoot = PathUtil.TrimEndSep(projectRoot);
        _db.RunInTransaction(() =>
        {
            PutPref("workspaceDirs", layout.Options);
            PutPref("workspace", ProjectRoot);
        });
    }

    private static List<string> ValidateMainOrder(object? raw)
    {
        var arr = Json.AsArray(raw);
        if (arr == null || arr.Length != Manager.MainNav.Length)
            throw new ArgumentException("左侧主菜单顺序无效。");
        var list = arr.Select(x => x as string ?? "").ToList();
        if (!Manager.MainNav.All(k => list.Contains(k, StringComparer.Ordinal)))
            throw new ArgumentException("左侧主菜单顺序无效。");
        return list;
    }

    private static Row ReadShortcuts(object? previous, object? library)
    {
        var original = Json.AsDict(previous);
        var extra = Json.AsDict(library);
        var result = new Row(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        // 先保留已设置和已清空的按键，再为新增操作分配尚未占用的默认键。
        foreach (var id in Manager.DefaultShortcuts.Keys)
        {
            var saved = OriginalShortcuts.Contains(id) ? original : extra;
            if (saved != null && saved.TryGetValue(id, out var value) && value is string key)
                result[id] = used.Add(key) ? key : "";
        }
        foreach (var pair in Manager.DefaultShortcuts)
            if (!result.ContainsKey(pair.Key))
                result[pair.Key] = used.Add(pair.Value) ? pair.Value : "";
        return result;
    }

    private static Row ValidateShortcuts(Row? raw)
    {
        if (raw == null || raw.Count != Manager.DefaultShortcuts.Count || !Manager.DefaultShortcuts.Keys.All(raw.ContainsKey))
            throw new ArgumentException("快捷键设置不完整。");
        var used = new HashSet<string>(StringComparer.Ordinal);
        var result = new Row(StringComparer.Ordinal);
        foreach (var kv in raw)
        {
            if (kv.Value is not string combo) throw new ArgumentException("不支持这个快捷键。");
            if (combo.Length > 0)
            {
                if (Manager.ReservedKeys.Contains(combo, StringComparer.Ordinal) || !ShortcutRegex.IsMatch(combo))
                    throw new ArgumentException("不支持这个快捷键。");
                if (!used.Add(combo))
                    throw new ArgumentException("多个操作不能使用同一快捷键。");
            }
            result[kv.Key] = combo;
        }
        return result;
    }

    private static Row SidebarSettings(object? saved)
    {
        var prefs = Json.AsDict(saved) ?? new() { ["width"] = 0, ["collapsed"] = false };
        var width = Json.GetLong(prefs, "narrowWidth") ?? Json.GetLong(prefs, "width") ?? 0;
        var collapsed = Json.GetBool(prefs, "collapsed") == true;
        return new() { ["width"] = width, ["collapsed"] = collapsed };
    }

    internal Row SearchHistory(string? scope, string? term, bool remove = false)
    {
        if (scope == null || !Manager.SearchScopes.Contains(scope, StringComparer.Ordinal) || term == null || term.Length > 512)
            throw new ArgumentException("搜索记录无效。");
        term = term.Trim();
        if (remove && term.Length == 0) throw new ArgumentException("请选择要删除的搜索记录。");

        return _db.RunInTransaction(() =>
        {
            var history = Json.AsDict(GetPref("searchHistory")) ?? new(StringComparer.Ordinal);
            int limit = (int)(Json.AsLong(GetPref("searchLimit")) ?? Manager.SearchLimitDefault);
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

    private void SetSearchLimit(long limit)
    {
        PutPref("searchLimit", limit);
        var history = Json.AsDict(GetPref("searchHistory")) ?? new();
        var trimmed = new Row(StringComparer.Ordinal);
        if (limit > 0)
            foreach (var kv in history)
                trimmed[kv.Key] = (Json.AsArray(kv.Value) ?? []).Take((int)limit).ToList();
        PutPref("searchHistory", trimmed);
    }

    private Row ReadSnapshotPreferences()
    {
        // One read per snapshot. Do not load unrelated plan history, or keep a
        // process-wide copy that goes stale when another entry point writes.
        var values = new Row(StringComparer.Ordinal);
        foreach (var row in _db.Query("""
            SELECT key,value FROM prefs WHERE key IN (
                'opener','uiTheme','workspace','stageRules','unpublishedFrom','nav.authors','nav.series','searchLimit','searchHistory',
                'shortcuts','libraryShortcuts','phraseDefaults','nav.main','sidebar','lightUiDarkPaper','observatoryMotion',
                'tagFiltersExpanded','paneWidth','paneFactsExpanded','paneFilesExpanded','configTab','phraseWidth',
                'phraseExpanded','program','quantity','previewLayout','autoRefreshSeconds','dictionaryEnabled','backupBeforeRemoval')
            """))
            if (row[0] is string key && row[1] is string raw) values[key] = Json.Deserialize(raw);
        return values;
    }

    internal Row Snapshot(ThemePlans plans, PreviewCache previews)
    {
        var values = ReadSnapshotPreferences();
        object? Pref(string key) => values.TryGetValue(key, out var value) ? value : null;

        var opener = ResolveOpener(Pref("opener"));
        var theme = Pref("uiTheme") as string;
        var workspace = ResolveWorkspace(Pref("workspace"));
        var layout = _layout ?? Workspace.Legacy(workspace);
        var roles = new HashSet<string>(layout.Roots.Keys, StringComparer.Ordinal);
        var directories = new Row(layout.Options, StringComparer.Ordinal);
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

        var nav = new Row(StringComparer.Ordinal);
        foreach (var kind in new[] { "authors", "series" })
        {
            nav[kind] = Json.AsDict(Pref("nav." + kind)) ?? new Row
            {
                ["sort"] = "most",
                ["order"] = new List<string>(),
                ["folded"] = false
            };
        }

        return new Row(StringComparer.Ordinal)
        {
            ["uiTheme"] = theme != null && Manager.UiThemes.Contains(theme, StringComparer.Ordinal) ? theme : Manager.UiThemes[0],
            ["observatoryMotion"] = Pref("observatoryMotion") is not false,
            ["searchLimit"] = Json.AsLong(Pref("searchLimit")) ?? Manager.SearchLimitDefault,
            ["autoRefreshChoices"] = AutoRefreshChoices,
            ["autoRefreshSeconds"] = Json.AsLong(Pref("autoRefreshSeconds")) is long seconds && AutoRefreshChoices.Contains(seconds) ? seconds : 60L,
            ["maxSearchLimit"] = Manager.MaxSearchLimit,
            ["activityPolicy"] = plans.Activity.Policy(),
            ["previewLimitMB"] = previews.LimitMB,
            ["previewDefaultLimitMB"] = PreviewCache.DefaultLimitMB,
            ["backupBeforeRemoval"] = Pref("backupBeforeRemoval") is not false,
            ["searchHistory"] = Json.AsDict(Pref("searchHistory")) ?? new(StringComparer.Ordinal),
            ["directories"] = directories,
            ["folderLabels"] = layout.DisplayLabels,
            ["folderRoles"] = layout.FolderRoles,
            ["hasProjects"] = local,
            ["hasPictures"] = pictures,
            ["dataDir"] = _profile,
            ["creator"] = Creator,
            ["themeSources"] = plans.AvailableSources(),
            ["workspace"] = workspace,
            ["author"] = Author,
            ["stageRules"] = Pref("stageRules") ?? Array.Empty<object>(),
            ["unpublishedFrom"] = Pref("unpublishedFrom") as string ?? DefaultUnpublishedFrom,
            ["font"] = Font,
            ["uiAxes"] = Typography.UiAxes(Font),
            ["uiRenderName"] = Typography.UiRenderName(Font),
            ["shortcuts"] = ReadShortcuts(Pref("shortcuts"), Pref("libraryShortcuts")),
            ["shortcutDefaults"] = Manager.DefaultShortcuts.ToDictionary(k => k.Key, v => (object?)v.Value),
            ["reservedKeys"] = Manager.ReservedKeys,
            ["phrase"] = Json.AsDict(Pref("phraseDefaults")) ?? PhraseService.Defaults,
            ["mainOrder"] = (Json.AsArray(Pref("nav.main")) ?? []).OfType<string>()
                .Where(k => Manager.MainNav.Contains(k, StringComparer.Ordinal)).Union(Manager.MainNav, StringComparer.Ordinal).ToList(),
            ["mainDefaults"] = Manager.MainNav.ToList(),
            ["navigation"] = nav,
            ["foldedGroups"] = _db.Query("SELECT g.id FROM groups g JOIN prefs p ON p.key='foldedGroup.' || g.id WHERE p.value='true'")
                .Select(row => Convert.ToInt64(row[0])).ToArray(),
            ["sidebar"] = SidebarSettings(Pref("sidebar")),
            ["lightUiDarkPaper"] = Pref("lightUiDarkPaper") is true,
            ["tagFiltersExpanded"] = Pref("tagFiltersExpanded") is not false,
            ["paneWidth"] = Json.AsLong(Pref("paneWidth")) ?? 0,
            ["paneFactsExpanded"] = Pref("paneFactsExpanded") is true,
            ["paneFilesExpanded"] = Pref("paneFilesExpanded") is true,
            ["configTab"] = Pref("configTab") is "fonts" ? "fonts" : "source",
            ["phraseWidth"] = Json.AsLong(Pref("phraseWidth")) ?? 0,
            ["phraseExpanded"] = Pref("phraseExpanded") is true,
            ["planNotices"] = plans.Activity.NoticesEnabled,
            ["dictionaryEnabled"] = Pref("dictionaryEnabled") is true,
            ["opener"] = opener,
            ["program"] = Pref("program") as string ?? "",
            ["detected"] = Wind.ProgramPath,
            ["quantity"] = Json.AsLong(Pref("quantity")) ?? 5,
            ["previewLayout"] = Pref("previewLayout") is "vertical" ? "vertical" : "horizontal",
            ["fileManager"] = !string.IsNullOrEmpty(opener) && File.Exists(opener) ? Path.GetFileNameWithoutExtension(opener) : "系统文件管理器"
        };
    }

    // Explicit directories win over the older single-root option. An empty selection keeps
    // the machine default as ProjectRoot but must not enable workspace scanning.
    private (Workspace? Layout, string Project, string SavedPath) ReadWorkspace(Row args, bool creator)
    {
        var previousPath = WorkspacePath();
        if (args.TryGetValue("directories", out var directories))
        {
            var layout = new Workspace(Json.AsDict(directories), validate: creator);
            if (layout.Roots.Count == 0) return (layout, _defaultProject, "");
            var project = Path.GetDirectoryName(layout.Roots.Values.First()) ?? _defaultProject;
            return (layout, project, project);
        }
        if (args.TryGetValue("workspace", out var workspace))
        {
            var path = PathUtil.InputPath(workspace?.ToString());
            if (path.Length == 0) return (null, _defaultProject, "");
            var project = Workspace.LegacyRoot(path, creator);
            return (null, project, project);
        }
        return (_layout, ProjectRoot, previousPath.Length == 0 ? "" : ProjectRoot);
    }

    private WindClient SelectProgram(string program)
    {
        var previousPath = GetPref("program") as string ?? "";
        // A read-only or simulated client must never be replaced by a live client.
        if (program != previousPath && Wind.GetType() != typeof(WindClient))
            throw new InvalidOperationException("当前环境不允许更改清风程序路径。");
        if (program.Length > 0 && program != previousPath)
        {
            if (!PathUtil.IsAbsolute(program)
                || !string.Equals(Path.GetFileName(program), "wind_input.exe", StringComparison.OrdinalIgnoreCase)
                || !File.Exists(program))
                throw new ArgumentException("请选择清风安装目录中的 wind_input.exe。");
        }
        return program != previousPath ? new WindClient(program) : Wind;
    }

    private static string? ReadUnpublishedFrom(Row args)
    {
        if (!args.TryGetValue("unpublishedFrom", out var raw)) return null;
        var minimum = (raw as string)?.Trim();
        if (minimum == null || (minimum.Length > 0 && StageRules.Numeric(minimum) == null))
            throw new ArgumentException("待发布起始版本请填写 1.0.0 这样的版本号，或留空关闭。");
        return minimum;
    }

    private static string? ReadUiTheme(Row args)
    {
        if (!args.TryGetValue("uiTheme", out var raw)) return null;
        if (raw is not string theme || !Manager.UiThemes.Contains(theme, StringComparer.Ordinal))
            throw new ArgumentException("请选择有效的管理器主题。");
        return theme;
    }

    private static long? ReadSearchLimit(Row args)
    {
        if (!args.ContainsKey("searchLimit")) return null;
        var limit = Json.GetLong(args, "searchLimit");
        if (!limit.HasValue || limit.Value is < 0 or > Manager.MaxSearchLimit)
            throw new ArgumentException("请选择有效的搜索历史条数。");
        return limit;
    }

    private string ReadOpener(Row args)
    {
        var opener = PathUtil.InputPath(Json.GetString(args, "opener") ?? Opener());
        if (opener.Length > 0 && opener != Opener()
            && (!PathUtil.IsAbsolute(opener) || !opener.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(opener)))
            throw new ArgumentException("请选择已安装的文件管理器程序。");
        return opener;
    }

    // Only a verified limit joins the settings transaction.
    internal PreviewCache.LimitResult Save(Row args, ThemePlans plans, PreviewCache previews)
    {
        var creator = Json.GetBool(args, "creator");
        var count = Json.GetLong(args, "quantity");
        if (!creator.HasValue || !count.HasValue || count.Value is < 2 or > 10)
            throw new ArgumentException("请检查设置。");
        if (args.TryGetValue("previewLayout", out var previewLayout) && previewLayout is not ("horizontal" or "vertical"))
            throw new ArgumentException("请选择横排或竖排预览。");

        var author = (Json.GetString(args, "author") ?? Author).Trim();
        if (author.Length > 128) throw new ArgumentException("制作者名字过长。");

        var stages = args.TryGetValue("stageRules", out var rawStages) ? new StageRules(rawStages) : null;
        var unpublishedFrom = ReadUnpublishedFrom(args);
        var uiTheme = ReadUiTheme(args);
        bool? planNotices = null;
        if (args.ContainsKey("planNotices"))
            planNotices = Json.GetBool(args, "planNotices") ?? throw new ArgumentException("请选择是否显示方案失败提示。");
        var searchLimit = ReadSearchLimit(args);
        var interval = Json.GetLong(args, "autoRefreshSeconds");
        if (args.ContainsKey("autoRefreshSeconds") && (!interval.HasValue || !AutoRefreshChoices.Contains(interval.Value)))
            throw new ArgumentException("请选择主题库自动刷新间隔。");
        var font = Typography.Validate(args.TryGetValue("font", out var rawFont) ? Json.AsDict(rawFont) : Font, Font);
        var shortcuts = args.TryGetValue("shortcuts", out var rawKeys) ? ValidateShortcuts(Json.AsDict(rawKeys)) : null;
        var opener = ReadOpener(args);
        var (layout, project, savedPath) = ReadWorkspace(args, creator.Value);
        var program = PathUtil.InputPath(Json.GetString(args, "program"));
        var replacement = SelectProgram(program);

        long? previewLimit = null;
        if (args.ContainsKey("previewLimitMB"))
            previewLimit = Json.GetLong(args, "previewLimitMB") ?? throw new ArgumentException("请检查预览缓存上限。");

        void SaveSettings(long? acceptedLimit) => _db.RunInTransaction(() =>
        {
            if (acceptedLimit.HasValue) PutPref("previewLimitMB", acceptedLimit.Value);
            PutPref("creator", creator.Value);
            if (stages != null) PutPref("stageRules", stages.Rows);
            if (unpublishedFrom != null) PutPref("unpublishedFrom", unpublishedFrom);
            PutPref("workspace", savedPath);
            if (layout != null) PutPref("workspaceDirs", layout.Options);
            else if (args.ContainsKey("workspace")) _db.Execute("DELETE FROM prefs WHERE key='workspaceDirs'");
            PutPref("program", program);
            PutPref("quantity", count.Value);
            if (interval.HasValue) PutPref("autoRefreshSeconds", interval.Value);
            if (previewLayout != null) PutPref("previewLayout", previewLayout);
            if (planNotices.HasValue) PutPref("planNotices", planNotices.Value);
            if (args.ContainsKey("backupBeforeRemoval"))
                PutPref("backupBeforeRemoval", Json.GetBool(args, "backupBeforeRemoval") ?? throw new ArgumentException("请选择卸载前是否自动备份。"));
            if (args.ContainsKey("dictionaryEnabled"))
                PutPref("dictionaryEnabled", Json.GetBool(args, "dictionaryEnabled") ?? throw new ArgumentException("请选择是否启用词库管理。"));
            if (args.ContainsKey("activityPolicy"))
                plans.Activity.Configure(Json.AsDict(args["activityPolicy"]) ?? throw new ArgumentException("请检查执行记录设置。"));
            PutPref("author", author);
            PutPref("opener", opener);
            PutPref("font", font);
            if (uiTheme != null) PutPref("uiTheme", uiTheme);
            if (args.ContainsKey("observatoryMotion"))
                PutPref("observatoryMotion", Json.GetBool(args, "observatoryMotion") ?? throw new ArgumentException("请选择是否启用星图观测站的动态背景。"));
            if (searchLimit.HasValue) SetSearchLimit(searchLimit.Value);
            if (args.TryGetValue("mainOrder", out var order))
                PutPref("nav.main", ValidateMainOrder(order));
            if (shortcuts != null)
            {
                PutPref("shortcuts", shortcuts.Where(p => OriginalShortcuts.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));
                PutPref("libraryShortcuts", shortcuts.Where(p => !OriginalShortcuts.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));
            }
        });

        var result = PreviewCache.LimitResult.Applied;
        if (previewLimit.HasValue)
            result = previews.ChangeLimit(previewLimit.Value, Json.GetBool(args, "confirmPreviewTrim") == true, SaveSettings);
        else
            SaveSettings(null);

        _layout = layout;
        Creator = creator.Value;
        ProjectRoot = project;
        Wind = replacement;
        Author = author;
        Font = font;
        Wind.FontPrefs = font;
        return result;
    }

    internal bool SaveNavigation(Row args)
    {
        var section = Json.GetString(args, "section");
        if (section == "main")
        {
            var mainOrder = ValidateMainOrder(args.TryGetValue("order", out var mo) ? mo : null);
            _db.RunInTransaction(() => PutPref("nav.main", mainOrder));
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
        _db.RunInTransaction(() => PutPref("nav." + section, new Row
        {
            ["sort"] = sort,
            ["order"] = rawOrder.Cast<string>().ToList(),
            ["folded"] = folded.Value
        }));
        return true;
    }

    internal bool SaveExpanded(string key, Row args)
    {
        var open = Json.GetBool(args, "open") ?? throw new ArgumentException("无效的展开状态。");
        _db.RunInTransaction(() => PutPref(key, open));
        return true;
    }

    internal bool SaveWidth(string key, Row args)
    {
        bool phrase = key == "phraseWidth";
        var min = phrase ? 144 : 264;
        var width = Json.GetLong(args, "width");
        if (!width.HasValue || (width.Value != 0 && (width.Value < min || width.Value > 760)))
            throw new ArgumentException(phrase ? "无效的短语列表宽度。" : "无效的详情栏宽度。");
        _db.RunInTransaction(() => PutPref(key, width.Value));
        return true;
    }

    internal bool SaveSidebar(Row args)
    {
        var w = Json.GetLong(args, "width");
        var col = Json.GetBool(args, "collapsed");
        if (!w.HasValue || !col.HasValue || (w.Value != 0 && w.Value is < 88 or > 360))
            throw new ArgumentException("无效的侧栏宽度。");
        var prefs = new Row { ["width"] = w.Value, ["collapsed"] = col.Value };
        if (w.Value is > 0 and < 156)
        {
            prefs["width"] = 156;
            prefs["narrowWidth"] = w.Value;
        }
        _db.RunInTransaction(() => PutPref("sidebar", prefs));
        return true;
    }

    internal bool SaveConfigTab(Row args)
    {
        var tab = Json.GetString(args, "value");
        if (tab is not ("source" or "fonts")) throw new ArgumentException("无效的 TOML 页签。");
        _db.RunInTransaction(() => PutPref("configTab", tab));
        return true;
    }

    internal bool SaveView(Row args)
    {
        var v = Json.GetString(args, "value");
        if (v is not ("grid" or "compact" or "list" or "names"))
            throw new ArgumentException("未知视图");
        _db.RunInTransaction(() =>
        {
            PutPref("namesOnly", v == "names");
            if (v != "names") PutPref("view", v);
        });
        return true;
    }

    internal bool SavePaper(Row args)
    {
        // 仅保存 WTM 浅色界面的稿纸偏好，独立于清风试打设置及恢复记录。
        var dark = Json.GetBool(args, "dark") ?? throw new ArgumentException("无效的稿纸背景。");
        _db.RunInTransaction(() => PutPref("lightUiDarkPaper", dark));
        return true;
    }
}
