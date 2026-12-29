using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.PhraseCommands;
using static Wtm.Core.PhraseStore;

namespace Wtm.Core;

internal sealed record PhraseEntry(Row Original, ThemeText Parsed, string Library, string? PathState = null);

/// <summary>每个窗口独立持有主题短语的编辑会话。分组导入与启动短语各自管理待确认操作。</summary>
public sealed class PhraseService
{
    public static Row Defaults => new(StringComparer.Ordinal)
    {
        ["code"] = "wtm",
        ["weight"] = 1000,
        ["position"] = 0,
        ["sequence"] = "current",
        ["mode"] = "cycle"
    };

    private readonly Manager _lib;
    private readonly PhraseStore _store;
    private readonly GroupPhraseImport _group;
    private readonly LaunchPhrases _launch;
    private readonly PlanPaths _paths;
    private sealed record Edit(string Token, PhraseEntry? Entry, Row Target, List<string> Keys, string Destination);
    internal List<Row> PageLibraries { get; private set; } = new();
    internal List<Row> Libraries() => _store.Libraries();
    private Dictionary<string, PhraseEntry> _entries = new(StringComparer.Ordinal);
    private Edit? _edit;

    public PhraseService(Manager lib)
    {
        _lib = lib;
        _store = new PhraseStore(lib.Preferences, lib.Profile, lib.Storage);
        _paths = new PlanPaths(lib.ProgramFile);
        _group = new GroupPhraseImport(lib, _store);
        _launch = new LaunchPhrases(lib.Mutations, _store, _paths);
    }

    public static string Quote(string value) => PhraseCommands.Quote(value);
    public static string Command(string name, List<string> keys, string mode = "cycle") =>
        PhraseCommands.Command(name, keys, mode);
    public static bool IsGenerated(string name, string text) => PhraseCommands.IsGenerated(name, text);

    public Row PrepareGroupImport(long gid, List<string> keys, string name, string code,
        int weight, int position, string sequence, bool recursive = false, string mode = "cycle", string library = "") =>
        _group.Prepare(gid, keys, name, code, weight, position, sequence, recursive, mode, library);

    public Row CommitGroupImport(string token, bool remember = false) => _group.Commit(token, remember);
    public Row LaunchPhrases() => _launch.List();
    public bool ChangeLaunchPhrase(string id, string action, string code, string? library = null) =>
        _launch.Change(id, action, code, library);

    internal string CurrentProgram => _paths.CurrentProgram;
    internal bool HasPlanLink(string id)
    {
        var libraries = Libraries();
        if (_store.ReadAll(libraries).Any(x => PlanCommand.Match(Value(x.Phrase, "text")).Groups[3].Value == id)) return true;
        if (libraries.Any(l => Json.GetBool(l, "broken") == true))
            throw new InvalidOperationException("有异常短语分库，无法核对全部关联。请修复分库后再删除方案。");
        return false;
    }

    public bool LinkPlan(string id, string code, string revision, string? name = null, string library = "") => _lib.Mutations.Run(() =>
    {
        var plan = _lib.Plans.Load(id);
        _lib.Plans.CheckBindings(plan);
        if (Value(plan, "revision") != revision) throw new InvalidOperationException("方案已变化，请刷新。");
        name ??= Value(plan, "name");
        ValidateTitle(name);
        code = code.Trim();
        ValidateCode(code);
        _store.WriteChange(null, new Row
        {
            ["code"] = code, ["text"] = PlanText(name, id, CurrentProgram), ["enabled"] = true,
            ["weight"] = 1000L, ["position"] = 0L
        }, destination: library);
        return true;
    });

    // The view may only select handles from the last plan page. It cannot supply a path or expression.
    public Row RepairPlanPaths(List<string> ids) => _lib.Mutations.Run(() =>
    {
        if (ids.Count == 0 || ids.Distinct().Count() != ids.Count)
            throw new ArgumentException("请选择要更新的关联短语。");
        var target = _paths.CheckProgram();
        var result = PlanPaths.Repair(ids.Select(GetEntry).ToList(), target, _lib.Plans, _store);
        foreach (var id in ids) _entries.Remove(id);
        _lib.Storage.Maintain("Phrases");
        return result;
    });

    private enum PhraseView { CountsOnly, NativePhrases, PlanLinks }

    public (List<Row> Items, Row Counts) ReadNativePhrases() => ScanPhrases(PhraseView.NativePhrases);
    public (List<Row> Items, Row Counts) ReadPlanLinks() => ScanPhrases(PhraseView.PlanLinks);
    public Row ReadPhraseCounts() => ScanPhrases(PhraseView.CountsOnly).Counts;

    // Each page refresh rebuilds its edit handles. A sidebar count must leave the active edit intact.
    private (List<Row> Items, Row Counts) ScanPhrases(PhraseView view)
    {
        if (view != PhraseView.CountsOnly)
        {
            PageLibraries = new();
            _entries.Clear();
            _edit = null;
        }
        var entries = new Dictionary<string, PhraseEntry>(StringComparer.Ordinal);
        var result = new List<Row>();
        var local = _lib.Plans.LocalIds();
        int nativeCount=0, pathCount=0;
        Row? launch = null;
        var states = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var libraries = Libraries();
        foreach (var (book, row) in _store.ReadAll(libraries))
        {
            var library = Value(book, "name");
            var text = Value(row, "text");
            if (LaunchPath(row) is { } pathToOpen)
            {
                var candidate = _launch.Summary(row, pathToOpen, library, book["enabled"] is true);
                if (launch == null || Wtm.Core.LaunchPhrases.Priority(candidate) > Wtm.Core.LaunchPhrases.Priority(launch))
                    launch = candidate;
                continue;
            }
            if (Json.GetBool(row, "isSystem") == true || ParseTheme(text) is not { } parsed) continue;
            var plan = parsed.Mode == "plan";
            var match = plan ? PlanCommand.Match(text) : Match.Empty;
            bool differentPath = plan && _paths.IsPathCandidate(row, match, local);
            if (!plan) nativeCount++;
            if (differentPath) pathCount++;
            if (view != (plan ? PhraseView.PlanLinks : PhraseView.NativePhrases)) continue;
            string id = OperationToken.Create();
            var item = new Row
            {
                ["id"] = id, ["library"] = library, ["code"] = Value(row, "code"), ["text"] = text,
                ["enabled"] = Json.GetBool(row, "enabled"), ["weight"] = Json.GetLong(row, "weight"),
                ["position"] = Json.GetLong(row, "position"), ["name"] = parsed.Name,
                ["mode"] = parsed.Mode, ["keys"] = parsed.Keys, ["readOnly"] = Protected(row)
            };
            if (parsed.Labels != null) item["labels"] = parsed.Labels;
            if (plan)
            {
                item["planId"] = match.Groups[3].Value;
                var path = Unquote(match.Groups[2].Value);
                item["outdated"] = !string.Equals(path, CurrentProgram, StringComparison.OrdinalIgnoreCase);
                if (differentPath)
                {
                    if (!states.TryGetValue(path, out var state)) states[path] = state = PlanPaths.PathState(path);
                    item["pathState"] = state;
                    item["program"] = path;
                }
            }
            if (!Protected(row)) entries.Add(id, new(row, parsed, library, Json.GetString(item,"pathState")));
            result.Add(item);
        }
        var counts = new Row { ["phrases"]=nativeCount, ["plans"]=local.Count, ["paths"]=pathCount };
        if (view != PhraseView.CountsOnly)
        {
            _entries = entries;
            PageLibraries = libraries;
        }
        if (launch != null) counts["launch"] = launch;
        return (result, counts);
    }

    private PhraseEntry GetEntry(string id) => _entries.TryGetValue(id, out var entry) ? entry
        : throw new InvalidOperationException("短语已失效或受保护，请刷新列表。");

    private string ChoiceTitle(string key)
    {
        if (!_lib.Themes.TryGetValue(key, out var item)) return key;
        var series = item.Series;
        var title = item.Title;
        return title.Length == 0 ? key : series.Length == 0 ? title : series + " · " + title;
    }

    public Row PreviewEdit(string? id, string name, string code, string mode, List<string> keys, bool enabled, int weight, int position, Row? labels = null, string? library = null)
    {
        _edit = null;
        var entry = id == null ? null : GetEntry(id);
        var source = entry?.Library ?? "";
        var destination = library ?? source;
        if (destination != "") RequireLibrary(PageLibraries.Count == 0 ? Libraries() : PageLibraries, destination);
        var parsed = entry?.Parsed;
        code = code.Trim();
        if (entry == null || code != Value(entry.Original, "code")) ValidateCode(code);
        string text;
        if (entry != null && parsed?.Mode is "custom" or "plan")
        {
            if (mode != parsed.Mode || keys.Count != 0) throw new ArgumentException("自定义短语需要保留原表达式。");
            text = Value(entry.Original, "text");
            if (name != parsed.Name)
            {
                ValidateTitle(name);
                // ParseTheme verified the quoted header. Leave all command arguments verbatim.
                var title = Header.Match(text).Groups[1];
                text = text.Remove(title.Index, title.Length).Insert(title.Index, Quote(name));
            }
        }
        else
        {
            ValidateTitle(name,parsed?.Name);
            if (keys.Count == 0 || keys.Distinct(StringComparer.Ordinal).Count() != keys.Count)
                throw new ArgumentException("请至少选择一款主题，且不能重复。");
            if (mode == "choices" && (parsed == null || parsed.Mode == "choices"))
            {
                var names = keys.ToDictionary(k => k,
                    k => parsed?.Labels?.TryGetValue(k, out var alias) == true ? alias : ChoiceTitle(k), StringComparer.Ordinal);
                if (labels != null)
                    foreach (var pair in labels)
                    {
                        if (!names.TryGetValue(pair.Key, out var prior) || pair.Value is not string label)
                            throw new ArgumentException("候选名称与所选主题不匹配。");
                        if (label != prior && (string.IsNullOrWhiteSpace(label) || label.Length > 64))
                            throw new ArgumentException("请为每个主题填写 1 至 64 个字的候选名称。");
                        names[pair.Key] = label;
                    }
                text = ChoiceCommand(name, keys, names);
            }
            else if (parsed?.Mode != "choices" && mode is "cycle" or "random") text = Command(name, keys, mode);
            else throw new ArgumentException("短语类型无效。");
        }
        var target = new Row
        {
            ["code"] = code, ["text"] = text, ["enabled"] = enabled,
            ["weight"] = (long)weight, ["position"] = (long)position
        };
        bool same = entry != null && source == destination && SamePhrase(entry.Original, target);
        if (!same) CheckWriteSize(source == destination ? entry?.Original : null, target, destination);
        _edit = new(OperationToken.Create(), entry, target, keys, destination);
        return new() { ["token"] = _edit.Token, ["text"] = text, ["same"] = same };
    }

    public string? SaveEdit(string token) => _lib.Mutations.Run(() =>
    {
        var plan = _edit;
        _edit = null;
        if (plan == null || plan.Token != token) throw new InvalidOperationException("预览已变化，请重新确认。");
        var original = plan.Entry?.Original;
        var source = plan.Entry?.Library ?? "";
        if (original != null && source == plan.Destination && SamePhrase(original, plan.Target)) return null;
        var added = plan.Keys.Except(plan.Entry?.Parsed.Keys ?? [], StringComparer.Ordinal).ToList();
        if (added.Count > 0 && added.Except(_lib.Wind.Listing().Items.Keys, StringComparer.Ordinal).Any())
            throw new InvalidOperationException("新增主题已不在清风安装列表中，请刷新。");
        return _store.WriteChange(original, plan.Target, source: source, destination: plan.Destination);
    });

    public string? Delete(string id) => _lib.Mutations.Run(() =>
    {
        var entry = GetEntry(id);
        return _store.WriteChange(entry.Original, null, source: entry.Library);
    });
}
