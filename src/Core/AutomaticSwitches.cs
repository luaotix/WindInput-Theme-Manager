using System;
using System.Collections.Generic;
using System.Linq;

namespace Wtm.Core;

// Input Schema is WindInput's mode.schema. PlanId is a WTM theme plan.
// Minutes are local time, intervals include Start and exclude End.
public sealed record SwitchRule(string Id, string PlanId, string? Schema, int? Start, int? End,
    int EveryCharacters, bool OnEnter)
{
    internal int Specificity => (Schema != null ? 2 : 0) + (Start != null ? 1 : 0);

    internal bool Matches(string schema, int minute)
    {
        if (Schema != null && Schema != schema) return false;
        if (Start == null) return true;
        return Start < End ? minute >= Start && minute < End : minute >= Start || minute < End;
    }
}

// One instance per input stream. The future adapter supplies only counts and
// mode changes. No text, program names or key events enter the plan engine.
public sealed class AutomaticSwitches
{
    private readonly SwitchRule[] _rules;
    private readonly Dictionary<string,long> _counts = new(StringComparer.Ordinal);
    private bool _initialized;
    private string? _active;
    private string? _deferredEntry;
    private long _sequence = -1;
    private readonly Action<string> _execute;

    public AutomaticSwitches(IEnumerable<SwitchRule> rules, Action<string> execute)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _rules = rules.OrderByDescending(r=>r.Specificity).ToArray();
        if (_rules.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=_rules.Length ||
            _rules.Any(r=>string.IsNullOrWhiteSpace(r.Id) || !ThemePlans.IsPlanId(r.PlanId) ||
                r.EveryCharacters<0 || r.Start.HasValue!=r.End.HasValue || r.Start is <0 or >1439 ||
                r.End is <0 or >1439 || (r.Start!=null && r.Start==r.End)))
            throw new ArgumentException("自动切换规则无效。");
    }
    public long Count(string ruleId) => _counts.TryGetValue(ruleId,out var count) ? count : 0;

    // sequence belongs to one adapter connection, including its own clock ticks.
    // Coalesce simultaneous threshold and context changes into one request.
    public string? Accept(long sequence,string schema,TimeSpan localTime,int characters,bool paused=false)
    {
        if (characters<0 || localTime<TimeSpan.Zero || localTime>=TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException();
        if (sequence<=_sequence) return null;
        _sequence=sequence;
        if (paused) return null;
        var rule=_rules.FirstOrDefault(r=>r.Matches(schema,(int)localTime.TotalMinutes));
        bool enter=_initialized && rule!=null && rule.OnEnter && rule.Id!=_active;
        _initialized=true;
        if (!enter)
        {
            _active=rule?.Id;
            _deferredEntry=null;
        }
        if (rule==null) return null;
        bool due=false;
        int threshold=rule.EveryCharacters;
        if (threshold>0)
        {
            var total=Count(rule.Id)+characters;
            due=characters>0 && total>=threshold;
            _counts[rule.Id]=total;
        }
        // No queued switches: a failed entry is reconsidered only on new input
        // while the rule still matches. Clock ticks alone must not replay it.
        if (!due && (!enter || (_deferredEntry==rule.Id && characters==0))) return null;
        if (enter) _deferredEntry=rule.Id;
        try { _execute(rule.PlanId); }
        catch (SwitchGate.Skipped skip)
        {
            // An empty pool or a sole current theme is a completed no-op, not
            // a transient lock. Avoid logging a new entry on every keystroke.
            if (!skip.RetryOnInput)
            {
                _active=rule.Id;
                _deferredEntry=null;
                if (due) _counts[rule.Id]%=threshold;
            }
            return null;
        }
        _active=rule.Id;
        _deferredEntry=null;
        if (threshold>0)
        {
            // A successful entry starts a fresh interval. Only a large commit
            // made at the transition itself can contribute a threshold remainder.
            _counts[rule.Id]=enter ? (characters>=threshold ? characters%threshold : 0)
                                   : Count(rule.Id)%threshold;
        }
        return rule.PlanId;
    }
}
