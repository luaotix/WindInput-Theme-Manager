using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Wtm.Core;

/// <summary>
/// Port of trial_room.py. Temporarily modifies global WindInput display settings with
/// write-ahead journaling and verified restore on pause, exit, or crash recovery.
/// </summary>
public sealed class TrialRoom
{
    public const string JournalKey = "trialRoom";

    public static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal)
    {
        ["theme"] = "ui.theme.name",
        ["style"] = "ui.theme.style",
        ["preedit"] = "ui.candidate.preedit_display",
        ["layout"] = "ui.candidate.layout",
        ["count"] = "ui.candidate.per_page",
        ["extended"] = "ui.candidate.per_page_extended",
        ["size"] = "ui.candidate.font_size",
    };

    public static readonly Dictionary<string, string[]> Choices = new(StringComparer.Ordinal)
    {
        ["layout"] = ["horizontal", "vertical"],
        ["style"] = ["system", "light", "dark"],
        ["preedit"] = ["candidate_top", "candidate_inline", "app_inline"],
    };

    private readonly Manager _lib;
    private System.Threading.EventWaitHandle? _lease;
    public Dictionary<string, object?>? Original { get; private set; }
    public Dictionary<string, object?>? Desired { get; private set; }
    public bool Paused { get; private set; }
    public bool Failed { get; private set; }

    public TrialRoom(Manager lib) => _lib = lib;

    private Dictionary<string, object?> Read()
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var kv in Keys)
        {
            Dictionary<string, object?>? res;
            try { res = Json.AsDict(_lib.Wind.RoomRpc("config.getItem", new() { ["key"] = kv.Value })); }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                throw new InvalidOperationException("暂时无法读取清风设置，请确认清风已运行后重试。", ex);
            }
            if (res == null || Json.GetString(res, "key") != kv.Value || !res.TryGetValue("value", out var v) || v == null)
                throw new InvalidOperationException("清风未能读取 " + kv.Value);
            values[kv.Key] = NormalizeValue(v);
        }
        return values;
    }

    private void Write(Dictionary<string, object?> changes)
    {
        var items = changes.Select(kv => new Dictionary<string, object?>
        {
            ["key"] = Keys[kv.Key],
            ["value"] = kv.Value
        }).ToList();
        var res = Json.AsDict(_lib.Wind.RoomRpc("config.setItems", new() { ["items"] = items }));
        if (!WindClient.ConfigApplied(res, items.Count))
            throw new InvalidOperationException("清风未能即时应用全部试打设置。");
    }

    private void SaveJournal(Dictionary<string, object?> before, Dictionary<string, object?> target)
    {
        _lib.Db.RunInTransaction(() =>
            _lib.PutPref(JournalKey, new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["original"] = Original,
                ["before"] = before,
                ["target"] = target
            }));
    }

    public string Restore()
    {
        if (_lease != null) return RestoreCore();
        if (_lib.GetPref(JournalKey) == null) return "";
        // Only the window holding the trial lease may restore a live journal.
        // After a crash, acquire both the writer lock and a temporary lease.
        return SwitchGate.Enter(() =>
        {
            using var recovery = SwitchGate.StartTrial();
            return RestoreCore();
        });
    }

    private string RestoreCore()
    {
        var record = Json.AsDict(_lib.GetPref(JournalKey));
        if (record == null) return "";
        var original = Json.AsDict(record["original"]) ?? throw new InvalidDataException("试打恢复记录损坏。");
        var before = Json.AsDict(record["before"]) ?? throw new InvalidDataException("试打恢复记录损坏。");
        var target = Json.AsDict(record["target"]) ?? throw new InvalidDataException("试打恢复记录损坏。");

        var current = Read();
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var k in Keys.Keys)
        {
            var curVal = current[k];
            var origVal = NormalizeValue(original[k]);
            var befVal = NormalizeValue(before[k]);
            var tgtVal = NormalizeValue(target[k]);
            if (!ValuesEqual(curVal, origVal) && (ValuesEqual(curVal, befVal) || ValuesEqual(curVal, tgtVal)))
                changes[k] = origVal;
        }

        if (changes.Count > 0)
        {
            bool missing = changes.ContainsKey("theme") && _lib.Wind.InstalledInfo(original["theme"]?.ToString() ?? "") == null;
            if (missing) changes.Remove("theme");
            if (changes.Count > 0)
            {
                Write(changes);
                current = Read();
            }
            if (missing)
                throw new InvalidOperationException("原主题已被移除。请重新安装，或在清风里选择其他主题后重试。");
            if (changes.Any(kv => !ValuesEqual(current[kv.Key], kv.Value)))
                throw new InvalidOperationException("清风尚未确认恢复全部试打设置，请重试。");
        }

        _lib.Db.RunInTransaction(() => _lib.Db.Execute("DELETE FROM prefs WHERE key=?", JournalKey));
        return !DictsEqual(current, original)
            ? "检测到清风设置在外部更改，已保留外部修改并恢复其余试打项。"
            : "";
    }

    public string Close()
    {
        Failed = true;
        var notice = Restore();
        Original = Desired = null;
        ReleaseLease();
        Failed = Paused = false;
        return notice;
    }

    // Keep the lease after an interactive failure until retry or final disposal.
    internal void ReleaseLease()
    {
        _lease?.Dispose();
        _lease = null;
    }

    public Dictionary<string, object?> State() => new(StringComparer.Ordinal)
    {
        ["original"] = Original,
        ["values"] = Desired,
        ["paused"] = Paused
    };

    public Dictionary<string, object?> Start() => SwitchGate.Enter(StartCore);

    private void Validate(Dictionary<string, object?> values, bool checkTheme)
    {
        if (checkTheme && (values["theme"] is not string theme || string.IsNullOrWhiteSpace(theme)
            || _lib.Wind.InstalledInfo(theme) == null))
            throw new InvalidOperationException("当前主题不可用，请在清风中选择已安装的主题。");
        if (Choices.Any(kv => values[kv.Key] is not string s || !kv.Value.Contains(s, StringComparer.Ordinal))
            || values["count"] is not long count || count < 1
            || values["extended"] is not long extended || extended < 0
            || values["size"] is not (long or double or decimal) || Convert.ToDouble(values["size"]) < 0)
            throw new InvalidOperationException("无法识别当前显示设置，请在清风中检查编码、排列、明暗、候选数和字号。");
    }

    private Dictionary<string, object?> StartCore()
    {
        if (Original != null || _lib.GetPref(JournalKey) != null || _lib.GetPref("trial") != null)
            throw new InvalidOperationException("请先结束已有试打，或刷新以恢复上次设置。");
        var values = Read();
        Validate(values, true);
        _lease = SwitchGate.StartTrial();
        Original = Desired = values;
        Paused = Failed = false;
        return State();
    }

    // 前台对比试打值，切回时对比日用值。只有外部改动的字段成为新的恢复基准。
    private bool Sync(Dictionary<string, object?> current)
    {
        if (_lib.GetPref("trial") != null)
            throw new InvalidOperationException("检测到另一项待恢复的试用设置，请先结束该试用。");
        var expected = Paused ? Original! : Desired!;
        if (DictsEqual(current, expected)) return false;
        Validate(current, !ValuesEqual(current["theme"], expected["theme"]));
        var original = new Dictionary<string, object?>(Original!, StringComparer.Ordinal);
        var desired = new Dictionary<string, object?>(Desired!, StringComparer.Ordinal);
        foreach (var k in Keys.Keys)
            if (!ValuesEqual(current[k], expected[k])) original[k] = desired[k] = current[k];
        Original = original;
        Desired = desired;
        // 保留其余临时改动的恢复记录。仅同步外部修改时不写清风。
        if (!Paused && _lib.GetPref(JournalKey) != null) SaveJournal(current, current);
        return true;
    }

    private void Apply(Dictionary<string, object?> current, Dictionary<string, object?> values)
    {
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var kv in values)
        {
            if (!ValuesEqual(kv.Value, current[kv.Key])) changes[kv.Key] = kv.Value;
        }
        if (changes.Count > 0)
        {
            if (changes.ContainsKey("theme") && _lib.Wind.InstalledInfo(values["theme"]?.ToString() ?? "") == null)
                throw new InvalidOperationException("主题已不在清风安装列表中。");
            SaveJournal(current, values);
            Write(changes);
            var actual = Read();
            if (changes.Any(kv => !ValuesEqual(actual[kv.Key], kv.Value)))
                throw new InvalidOperationException("清风未确认试打设置。");
            Desired = values;
            Paused = false;
            if (!Sync(actual)) SaveJournal(values, values);
            return;
        }
        Desired = values;
    }

    private Dictionary<string, object?> Retry()
    {
        // 保持本次试打的互斥锁。未完成的写入必须先恢复，不能直接当成日用值。
        Restore();
        if (_lib.GetPref("trial") != null)
            throw new InvalidOperationException("请先结束另一项试用。");
        var values = Read();
        Validate(values, true);
        Original = Desired = values;
        Paused = Failed = false;
        return State();
    }

    public Dictionary<string, object?>? Operate(string op, Dictionary<string, object?> args)
    {
        if (op == "roomRetry" && Failed && Original != null)
            return SwitchGate.Enter(Retry);
        if (Original == null || Failed)
        {
            if (op is "roomFocus" or "roomSync") return null;
            throw new InvalidOperationException("试打已暂停，请点击「继续试打」。");
        }
        if (op == "roomRetry") return State();
        try
        {
            if (op == "roomFocus")
            {
                bool active = Json.GetBool(args, "active") == true;
                if (!active && !Paused)
                {
                    Sync(Read());
                    var notice = Restore();
                    Paused = true;
                    if (notice.Length > 0) Sync(Read());
                }
                else if (active && Paused)
                {
                    var current = Read();
                    Sync(current);
                    Apply(current, Desired!);
                    Paused = false;
                }
            }
            else if (op == "roomSync")
            {
                if (Paused || !Sync(Read())) return null;
            }
            else if (!Paused)
            {
                var current = Read();
                Sync(current);
                var target = new Dictionary<string, object?>(Original, StringComparer.Ordinal);
                if (op == "roomUpdate")
                {
                    var k = Json.GetString(args, "field") ?? "";
                    args.TryGetValue("value", out var rawVal);
                    var v = NormalizeValue(rawVal);
                    bool valid = (Choices.TryGetValue(k, out var opts) && v is string sv && opts.Contains(sv, StringComparer.Ordinal))
                                 || (k == "theme" && v is string tv && (_lib.IsInstalled(tv) || Equals(tv, Original["theme"])))
                                 || (k == "count" && v is long cl && cl is >= 2 and <= 10)
                                 || (k == "size" && v is long sl && (sl == 0 || sl is >= 10 and <= 72));
                    if (!valid) throw new ArgumentException("试打参数无效。");
                    target = new Dictionary<string, object?>(Desired!, StringComparer.Ordinal) { [k] = v };
                    if (k == "count" && Original["extended"] is long ext && ext != 0)
                        target["extended"] = ValuesEqual(v, Original["count"]) ? ext : v;
                }
                Apply(current, target);
            }
            return State();
        }
        catch (Exception ex)
        {
            Failed = true;
            try { Restore(); }
            catch (Exception err)
            {
                throw new InvalidOperationException($"日用设置尚未确认恢复。{err.Message}", ex);
            }
            throw new InvalidOperationException($"试打已暂停。{ex.Message}", ex);
        }
    }

    private static object? NormalizeValue(object? v) => v switch
    {
        int i => (long)i,
        decimal m => decimal.Truncate(m) == m && m >= long.MinValue && m <= long.MaxValue ? (object)(long)m : (double)m,
        _ => v
    };

    private static bool ValuesEqual(object? a, object? b)
    {
        a = NormalizeValue(a);
        b = NormalizeValue(b);
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        if (IsNumeric(a) && IsNumeric(b))
            return Convert.ToDouble(a).Equals(Convert.ToDouble(b));
        return a.Equals(b);
    }

    private static bool IsNumeric(object v) => v is int or long or float or double or decimal;

    private static bool DictsEqual(Dictionary<string, object?> a, Dictionary<string, object?> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var kv in a)
        {
            if (!b.TryGetValue(kv.Key, out var bv) || !ValuesEqual(kv.Value, bv)) return false;
        }
        return true;
    }
}
