using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// Only the detached document is changed here. Simulation discards it. Execution
// writes the changed documents in one transaction after the switch succeeds.
internal sealed class PlanProgress(Row document)
{
    private Row? Map(string key) => document.TryGetValue(key, out var raw) ? Json.AsDict(raw) : null;
    private Row MapForWrite(string key)
    {
        if (Map(key) is { } existing) return existing;
        var map = new Row();
        document[key] = map;
        return map;
    }

    internal string[] Seen => ThemePlan.Strings(document, "seen");
    internal string[] DirectRound(string key) =>
        Map("rounds") is { } rounds ? ThemePlan.Strings(rounds, key) : [];
    internal string LastTarget => Json.GetString(document, "lastTarget") ?? "";
    internal string[] UsedTargets => ThemePlan.Strings(document, "usedTargets");
    internal string Cursor(string token) => Json.GetString(Map("cursors"), token) ?? "";

    internal void SetRound(IEnumerable<string> seen) => document["seen"] = seen.ToArray();
    internal void SetDirectRound(string key, IEnumerable<string> seen) => MapForWrite("rounds")[key] = seen.ToArray();
    internal void SetLastTarget(string token) => document["lastTarget"] = token;
    internal void SetUsedTargets(IEnumerable<string> used) => document["usedTargets"] = used.ToArray();
    internal void SetCursor(string token, string key) => MapForWrite("cursors")[token] = key;

    internal PlanChoice? LastChoice(PlanPeriod? period, ThemePlan target, List<string> pool)
    {
        if (period == null || Entry(period) is not { } entry ||
            Json.GetString(entry, "selection") != period.SelectionKey(target)) return null;
        var key = Json.GetString(entry, "key") ?? "";
        return pool.Contains(key) ? new PlanChoice(key, Json.GetString(entry, "stamp") ?? "") : null;
    }

    private Row? Entry(PlanPeriod period) =>
        Map("holds") is { } holds && holds.TryGetValue(period.Slot, out var entry) ? Json.AsDict(entry) : null;

    internal void Remember(PlanPeriod period, ThemePlan target, string key, DateTime clock)
    {
        MapForWrite("holds")[period.Slot] = new Row
        {
            ["selection"] = period.SelectionKey(target),
            ["key"] = key,
            ["stamp"] = period.Stamp(clock)
        };
    }

    // Editing may change order, remove a source or change its strategy. Target
    // cursors follow the source, while a calendar choice follows a stable slot.
    internal void RetainSources(ThemePlan plan, ThemePlan prior)
    {
        var previous = prior.Progress;
        var rounds = new Row();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in plan.Destinations)
        {
            var key = rule.Token;
            if (key != "") keys.Add(key);
            if (rule.Direct?.Order == PlanOrder.Round &&
                previous.Map("rounds") is { } old && old.TryGetValue(key, out var seen))
                rounds[key] = seen;
        }
        document["rounds"] = rounds;
        if (!prior.IsComposite) return;
        if (plan.Kind == PlanKind.Combination && plan.Order == prior.Order)
        {
            if (keys.Contains(previous.LastTarget)) SetLastTarget(previous.LastTarget);
            SetUsedTargets(previous.UsedTargets.Where(keys.Contains));
        }
        if (previous.Map("cursors") is { } cursors)
            document["cursors"] = cursors.Where(p => keys.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
    }

    // An incomplete draft may have missing targets. Keep its old data available
    // for validation on demand, but do not resolve or save those references.
    internal void PreviewFrom(ThemePlan prior)
    {
        foreach (var key in new[] { "lost", "holds" })
            if (prior.Document.TryGetValue(key, out var value)) document[key] = value;
    }

    internal void RetainChoices(ThemePlan plan, ThemePlan prior, Func<PlanRule, ThemePlan> resolve)
    {
        if (plan.Kind != PlanKind.Calendar || prior.Progress.Map("holds") == null) return;
        foreach (var rule in plan.Destinations)
        {
            if (rule.Period is not { } period || prior.Progress.Entry(period) is not { } saved) continue;
            if (Json.GetString(saved, "selection") == period.SelectionKey(resolve(rule)))
                MapForWrite("holds")[period.Slot] = saved;
        }
    }
}

internal sealed record PlanChoice(string Key, string Stamp);

// A reference uses its own round. An inline source has no saved ID, so its
// calling plan owns that round. Periods and path cursors always belong to the caller.
internal sealed class PlanSelection
{
    private readonly ThemePlan _owner;
    private readonly string? _inlineKey;
    private readonly string? _cursorKey;
    private readonly bool _routed;
    internal ThemePlan Target { get; }
    internal List<string> Keys { get; }
    internal DateTime Clock { get; }
    internal PlanPeriod? Period { get; }

    internal PlanSelection(ThemePlan target, List<string> keys, DateTime at)
    {
        Target = _owner = target;
        Keys = keys;
        Clock = at;
    }

    internal PlanSelection(ThemePlan target, List<string> keys, DateTime at, ThemePlan owner, PlanRule rule,
        bool routed = false) : this(target, keys, at)
    {
        _owner = owner;
        _routed = routed;
        if (rule.Direct != null) _inlineKey = target.Source.RoundKey;
        if (owner.Kind == PlanKind.Calendar)
        {
            Clock = rule.PeriodClock(at);
            Period = rule.Period;
        }
        if (routed && target.Order == PlanOrder.Cycle && Period == null) _cursorKey = rule.Token;
    }

    internal string[] Seen => _inlineKey == null
        ? Target.Progress.Seen : _owner.Progress.DirectRound(_inlineKey);

    internal HashSet<string> StartDraw() =>
        new(Target.Order == PlanOrder.Round ? Seen : Array.Empty<string>(), StringComparer.Ordinal);

    internal PlanChoice? Previous => _owner.Progress.LastChoice(Period, Target, Keys);
    internal string? Held(PlanChoice? previous) =>
        previous != null && previous.Stamp == Period?.Stamp(Clock) ? previous.Key : null;

    internal string NextCycle(PlanChoice? previous, string current)
    {
        string Next(string key) => Keys[(Keys.IndexOf(key) + 1) % Keys.Count];
        // A calendar resumes from the previous period, other routed cycles from
        // their cursor. Both kinds of route must skip the current theme.
        var cursor = _cursorKey == null ? previous?.Key : _owner.Progress.Cursor(_cursorKey);
        var next = Next(string.IsNullOrEmpty(cursor) ? current : cursor!);
        return _routed && next == current ? Next(next) : next;
    }

    // Keep the resolved source and advance across real calendar boundaries.
    internal long SampleTime(DateTime at, int index)
    {
        var time = Period == null ? at.AddMilliseconds(index) : Period.Sample(Clock, index).Add(at.Date - Clock.Date);
        return new DateTimeOffset(time).ToUnixTimeMilliseconds();
    }

    internal void Advance(string key, HashSet<string> seen, HashSet<ThemePlan> changed)
    {
        if (Target.Order == PlanOrder.Round)
        {
            seen.Add(key);
            if (_inlineKey != null)
            {
                _owner.Progress.SetDirectRound(_inlineKey, seen);
                changed.Add(_owner);
            }
            else
            {
                Target.Progress.SetRound(seen);
                changed.Add(Target);
            }
        }
        if (_cursorKey != null)
        {
            _owner.Progress.SetCursor(_cursorKey, key);
            changed.Add(_owner);
        }
        if (Period != null)
        {
            _owner.Progress.Remember(Period, Target, key, Clock);
            changed.Add(_owner);
        }
    }
}
