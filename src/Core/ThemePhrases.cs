using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class GroupPhrase
{
    private sealed record ThemeText(string Name, string Mode, List<string> Keys, Dictionary<string,string>? Labels = null);
    private sealed record Entry(Row Original, ThemeText Parsed, string? PathState = null);
    private sealed record Edit(string Token, Entry? Entry, Row Target, List<string> Keys);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private Edit? _edit;

    // Only expose complete theme commands. Ignore examples in strings and unrelated user phrases.
    private const string Literal = @"""(?:[^""\\]|\\.)*""";
    private static readonly Regex Header = new(@"^\s*\$(?:CC1?|SS)\s*\(\s*(" + Literal + @")\s*,");
    private static readonly Regex Actions = new(Literal + @"|(?:\bime\.theme(?:_cycle)?\s*\(|\bconfig\.set\s*\(\s*""ui\.theme\.name""\s*,)");
    private static readonly Regex Choice = new(@"\$CC\((" + Literal + @"), ime\.theme\((" + Literal + @")\)\)");
    private static readonly Regex Ring = new(@"""(\|(?:[^""\\]|\\.)*?\|)""");
    private static readonly Regex PlanCommand = new(@"\A\$CC\(("+Literal+@"), proc\.run\(("+Literal+@"), ""--run-plan"", ""("+ThemePlans.IdPattern+@")"", show=""hidden""\)\)\z");

    private string PlanText(string name, string id) =>
        $"$CC({Quote(name)}, proc.run({Quote(CurrentProgram)}, \"--run-plan\", \"{id}\", show=\"hidden\"))";

    internal bool HasPlanLink(string id) => ReadRows("").Any(r=>PlanCommand.Match(Value(r,"text")).Groups[3].Value==id);

    internal static void ValidateTitle(string name, string? prior=null)
    {
        if (string.IsNullOrWhiteSpace(name) || (name.Length > 64 && name != prior))
            throw new ArgumentException("请输入 1 至 64 个字的短语名称。");
        if (name != prior && name.Any(char.IsControl))
            throw new ArgumentException("短语名称不能包含控制字符。");
    }

    public bool LinkPlan(string id,string code,string revision,string? name=null) => SwitchGate.Enter(()=>
    {
        SwitchGate.Check(_lib);
        var plan=_lib.Plans.Load(id);
        _lib.Plans.CheckBindings(plan);
        if(Value(plan,"revision")!=revision)throw new InvalidOperationException("方案已变化，请刷新。");
        name ??= Value(plan,"name");
        ValidateTitle(name);
        code=code.Trim();
        ValidateCode(code);
        WriteChange(null,new Row
        {
            ["code"]=code, ["text"]=PlanText(name,id), ["enabled"]=true,
            ["weight"]=1000L, ["position"]=0L
        });
        return true;
    });
    private static string Decode(string raw) => Regex.Replace(raw, @"\\([\\""{}$])", "$1");
    private static string Unquote(string raw) => Decode(raw.Substring(1, raw.Length - 2));
    private static string Value(Row row, string field) => Json.GetString(row, field) ?? "";
    private static bool Protected(Row row) =>
        Json.GetBool(row, "isSystem") == true || Json.GetBool(row, "overridesSystem") == true;
    private static bool HasTitle(Row row, string title)
    {
        var m = Header.Match(Value(row, "text"));
        return m.Success && Unquote(m.Groups[1].Value) == title;
    }

    private static string ChoiceCommand(string name, List<string> keys, Dictionary<string,string> labels)
    {
        var entries = keys.Select(key =>
            $"$CC({Quote(labels.TryGetValue(key, out var label) ? label : key)}, ime.theme({Quote(key)}))");
        return $"$SS({Quote(name)}, {string.Join(", ", entries)})";
    }

    private static ThemeText? ParseTheme(string text)
    {
        var head = Header.Match(text);
        if (PlanCommand.IsMatch(text)) return new(Unquote(head.Groups[1].Value),"plan",new());
        if (!head.Success || !Actions.Matches(text).Cast<Match>().Any(m => m.Value[0] != '"')) return null;
        var name = Unquote(head.Groups[1].Value);
        // Round-trip before offering structured editing. Never reconstruct an unknown expression.
        try
        {
            if (text.StartsWith("$CC(", StringComparison.Ordinal))
            {
                var ring = Ring.Match(text, head.Length);
                if (ring.Success)
                {
                    var raw = ring.Groups[1].Value;
                    var keys = Decode(raw.Substring(1, raw.Length - 2)).Split('|').ToList();
                    if (keys.Distinct(StringComparer.Ordinal).Count() == keys.Count)
                        foreach (var mode in new[] { "cycle", "random" })
                            if (Command(name, keys, mode) == text) return new(name, mode, keys);
                }
            }
            if (text.StartsWith("$SS(", StringComparison.Ordinal))
            {
                var labels = new Dictionary<string,string>(StringComparer.Ordinal);
                var keys = new List<string>();
                foreach (Match item in Choice.Matches(text))
                {
                    var key = Unquote(item.Groups[2].Value);
                    labels.Add(key, Unquote(item.Groups[1].Value));
                    keys.Add(key);
                }
                if (keys.Count > 0 && ChoiceCommand(name, keys, labels) == text) return new(name, "choices", keys, labels);
            }
        }
        catch (ArgumentException) { /* Preserve noncanonical IDs and aliases in the original command. */ }
        return new(name, "custom", new());
    }

    internal static void ValidateCode(string code)
    {
        if (!Regex.IsMatch(code, @"\A[A-Za-z]{1,64}\z")) throw new ArgumentException("编码请填写 1 至 64 个英文字母。");
    }

    private IEnumerable<Row> ReadRows(string prefix)
    {
        int offset = 0;
        long? expected = null;
        while (true)
        {
            var page = _lib.Wind.Phrase("phrase.listUser", new()
            {
                ["prefix"] = prefix, ["offset"] = offset, ["limit"] = 100
            });
            var items = Json.AsArray(page.TryGetValue("items", out var rows) ? rows : null);
            var total = Json.GetLong(page, "total");
            if (items == null || total == null || total < 0 || (expected != null && total != expected)
                || offset + items.Length > total || (items.Length == 0 && offset < total))
                throw new InvalidOperationException("清风短语列表已变化或返回不完整，请刷新。");
            expected = total;
            foreach (var obj in items)
                yield return Json.AsDict(obj) ?? throw new InvalidOperationException("清风短语内容无效。");
            offset += items.Length;
            if (offset == total) yield break;
        }
    }

    private List<Row> ReadCode(string code) => ReadRows(code).Where(x => Value(x, "code") == code).ToList();

    public List<Row> ListThemes(bool plansOnly=false) => ReadThemes(plansOnly,out _);

    public Row ThemePage(bool plansOnly)
    {
        var items = ReadThemes(plansOnly,out var counts);
        var page = new Row { ["items"]=items, ["counts"]=counts };
        if (plansOnly) page["program"]=CurrentProgram;
        return page;
    }

    public Row ThemeCounts()
    {
        ReadThemes(null,out var counts);
        return counts;
    }

    // Count both categories in the same pass. A navigation refresh must not invalidate an open editor.
    private List<Row> ReadThemes(bool? plansOnly,out Row counts)
    {
        if (plansOnly.HasValue)
        {
            _entries.Clear();
            _edit = null;
        }
        var result = new List<Row>();
        var local = _lib.Plans.LocalIds();
        int nativeCount=0, pathCount=0;
        Row? launch = null;
        var states = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in ReadRows(""))
        {
            var text = Value(row, "text");
            if (LaunchPath(row) is { } pathToOpen)
            {
                if (launch == null || (CurrentPath(pathToOpen) && (launch["current"] is false || launch["enabled"] is false)))
                    launch = LaunchSummary(row, pathToOpen);
                continue;
            }
            if (Json.GetBool(row, "isSystem") == true || ParseTheme(text) is not { } parsed) continue;
            var plan = parsed.Mode == "plan";
            var match = plan ? PlanCommand.Match(text) : Match.Empty;
            bool differentPath = plan && IsPathCandidate(row,match,local);
            if (!plan) nativeCount++;
            if (differentPath) pathCount++;
            if (plansOnly != plan) continue;
            string id = RandomHex16();
            var item = new Row
            {
                ["id"] = id, ["code"] = Value(row, "code"), ["text"] = text,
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
                    if (!states.TryGetValue(path, out var state)) states[path] = state = PathState(path);
                    item["pathState"] = state;
                    item["program"] = path;
                }
            }
            if (!Protected(row)) _entries.Add(id, new(row, parsed, Json.GetString(item,"pathState")));
            result.Add(item);
        }
        counts = new Row { ["phrases"]=nativeCount, ["plans"]=local.Count, ["paths"]=pathCount };
        if (launch != null) counts["launch"] = launch;
        return result;
    }

    private Entry GetEntry(string id) => _entries.TryGetValue(id, out var entry) ? entry
        : throw new InvalidOperationException("短语已失效或受保护，请刷新列表。");

    private string ChoiceTitle(string key)
    {
        if (!_lib.Items.TryGetValue(key, out var item)) return key;
        var series = Value(item, "series");
        var title = Value(item, "title");
        return title.Length == 0 ? key : series.Length == 0 ? title : series + " · " + title;
    }

    public Row PreviewEdit(string? id, string name, string code, string mode, List<string> keys, bool enabled, int weight, int position, Row? labels = null)
    {
        _edit = null;
        var entry = id == null ? null : GetEntry(id);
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
        bool same = entry != null && SamePhrase(entry.Original, target);
        if (!same) CheckWriteSize(entry?.Original, target);
        _edit = new(RandomHex16(), entry, target, keys);
        return new() { ["token"] = _edit.Token, ["text"] = text, ["same"] = same };
    }

    public string? SaveEdit(string token) => SwitchGate.Enter(() =>
    {
        SwitchGate.Check(_lib);
        var plan = _edit;
        _edit = null;
        if (plan == null || plan.Token != token) throw new InvalidOperationException("预览已变化，请重新确认。");
        var original = plan.Entry?.Original;
        if (original != null && SamePhrase(original, plan.Target)) return null;
        var added = plan.Keys.Except(plan.Entry?.Parsed.Keys ?? [], StringComparer.Ordinal).ToList();
        if (added.Count > 0 && added.Except(_lib.Wind.Listing().Items.Keys, StringComparer.Ordinal).Any())
            throw new InvalidOperationException("新增主题已不在清风安装列表中，请刷新。");
        return WriteChange(original, plan.Target);
    });

    public string? Delete(string id) => SwitchGate.Enter(() =>
    {
        SwitchGate.Check(_lib);
        var entry = GetEntry(id);
        return WriteChange(entry.Original, null);
    });

    private void CheckOriginal(Row old)
    {
        var matches = ReadCode(Value(old, "code")).Where(r => Value(r, "text") == Value(old, "text")).ToArray();
        if (matches.Length != 1 || Protected(matches[0]) || !PhraseDictEquals(matches[0], old))
            throw new InvalidOperationException("清风中的原短语已变化，请刷新后再操作。");
    }

    private string Backup(Row old)
    {
        var dir = Path.Combine(_lib.Profile, "Backups", "Phrases");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss-ffffff}-{Guid.NewGuid():N}.json");
        var serialized = Json.Serialize(old);
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var bytes = new UTF8Encoding(false).GetBytes(serialized);
            fs.Write(bytes, 0, bytes.Length);
        }
        if (Json.Serialize(Json.Deserialize(File.ReadAllText(path, Encoding.UTF8))) != serialized)
            throw new InvalidOperationException("原短语备份校验失败。");
        return path;
    }

    private static (string Method, Row Args) WriteRequest(Row? old, Row target)
    {
        if (old == null || Value(old,"code") != Value(target,"code")) return ("phrase.add", new Row(target));
        return ("phrase.update", new Row(target) { ["text"]=old["text"], ["newText"]=target["text"] });
    }

    private static void CheckWriteSize(Row? old, Row target)
    {
        var (method, args) = WriteRequest(old, target);
        WindClient.EncodeRequest(method, args);
    }

    private static bool Verified(List<Row> rows, Row target)
    {
        var matches = rows.Where(r => Value(r,"text") == Value(target,"text")).Take(2).ToList();
        return matches.Count == 1 && !Protected(matches[0]) && SamePhrase(matches[0],target);
    }

    private void WriteTarget(Row? old, Row target)
    {
        var (method, args) = WriteRequest(old, target);
        var result = _lib.Wind.Phrase(method, args);
        string code = Value(target, "code");
        var actual = ReadCode(code);
        if (Json.GetBool(result, "ok") != true)
            throw new InvalidOperationException("清风未确认写入短语。");
        // In 0.136.0 phrase.add always enables a new entry. Only toggle the
        // exact, unprotected row we just verified. Newer servers may already
        // have honoured enabled=false, in which case no second write is needed.
        if (method == "phrase.add" && target["enabled"] is false &&
            Verified(actual, new Row(target) { ["enabled"]=true }))
        {
            result = _lib.Wind.Phrase("phrase.setEnabled", new()
            {
                ["code"]=code, ["text"]=target["text"], ["enabled"]=false
            });
            actual = ReadCode(code);
        }
        if (Json.GetBool(result, "ok") != true || !Verified(actual,target) ||
            (method == "phrase.update" && Value(old!, "text") != Value(target, "text") &&
                actual.Any(r => Value(r, "text") == Value(old!, "text"))))
            throw new InvalidOperationException("写入后回读与预览不一致。");
    }

    private string? WriteChange(Row? old, Row? target, string? preparedBackup = null)
    {
        if (old != null) CheckOriginal(old);
        var move = old != null && target != null && Value(old, "code") != Value(target, "code");
        if (target != null)
        {
            var title = Unquote(Header.Match(Value(target, "text")).Groups[1].Value);
            if (ReadCode(Value(target, "code")).Any(r =>
                (old == null || move || Value(r, "text") != Value(old, "text")) &&
                (Value(r, "text") == Value(target, "text") || HasTitle(r, title))))
                throw new InvalidOperationException(LaunchPath(target) != null
                    ? "该编码下已有「打开 WTM」，请换一个编码。"
                    : "该编码下已有同名短语，请更换名称或编码。");
        }
        var backup = old == null ? null : preparedBackup ?? Backup(old);
        try
        {
            if (target != null) WriteTarget(old, target);
            // Code is part of the key. Verify the new copy before retiring the old one.
            if (old != null && (move || target == null))
            {
                CheckOriginal(old);
                var result = _lib.Wind.Phrase("phrase.remove", new() { ["code"] = old["code"], ["text"] = old["text"] });
                if (Json.GetBool(result, "ok") != true ||
                    ReadCode(Value(old, "code")).Any(r => Value(r, "text") == Value(old, "text")))
                    throw new InvalidOperationException("未能确认原短语已删除。");
            }
        }
        catch (Exception ex)
        {
            string state = (old == null || move) && target?["enabled"] is false ? "新短语可能仍处于启用状态。" : "";
            throw new InvalidOperationException((move ? "改码可能保留了两条短语，请刷新核对。" : "请刷新核对清风用户短语。")
                + state + ex.Message + (backup != null ? $" 原短语备份在 {backup}" : ""), ex);
        }
        if (backup != null && preparedBackup == null) _lib.Storage.Maintain("Phrases");
        return backup;
    }
}
