using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// A plan is local to one read, preview or execution. The v1 document stays intact
// so progress updates preserve unknown fields and the order of selection keys.
internal enum PlanKind { Source, Calendar, Combination }
internal enum PlanOrder { Unknown, Cycle, Random, Round }

internal sealed class ThemePlan
{
    internal Row Document { get; }
    internal string Id => Json.GetString(Document, "id") ?? "";
    internal string Name => Json.GetString(Document, "name") ?? "";
    internal string Revision => Json.GetString(Document, "revision") ?? "";
    internal string Mode { get; }
    internal PlanKind Kind { get; }
    internal PlanOrder Order { get; }
    internal bool IsComposite => Kind != PlanKind.Source;
    internal PlanSource Source { get; }
    internal PlanProgress Progress { get; }

    internal ThemePlan(Row document)
    {
        Document = document;
        Mode = Json.GetString(document, "mode") ?? "";
        Kind = Mode switch
        {
            "conditional" => PlanKind.Calendar,
            "combine" => PlanKind.Combination,
            _ => PlanKind.Source
        };
        Order = (Kind == PlanKind.Combination ? Json.GetString(document, "pick") : Mode) switch
        {
            "cycle" => PlanOrder.Cycle,
            "random" => PlanOrder.Random,
            "round" => PlanOrder.Round,
            _ => PlanOrder.Unknown
        };
        Source = new PlanSource(document);
        Progress = new PlanProgress(document);
    }

    internal string LevelName => Kind switch
    {
        PlanKind.Calendar => "按时段选择",
        PlanKind.Combination => Order switch
        {
            PlanOrder.Cycle => "目标轮换",
            PlanOrder.Round => "目标单轮随机",
            _ => "目标随机"
        },
        _ => Order switch
        {
            PlanOrder.Cycle => "主题轮换",
            PlanOrder.Round => "主题单轮随机",
            _ => "主题随机"
        }
    };

    // A caller may need only an ID or name (for example when repairing links).
    // Read the rules only when traversing a composite.
    private PlanRule[]? _rules;
    private PlanRule? _fallback;
    internal PlanRule[] Rules => _rules ??= ReadRules(Document)
        .Select((rule, index) => new PlanRule(index + 1, rule)).ToArray();
    internal PlanRule Fallback => _fallback ??= new PlanRule(0, Document);
    internal IEnumerable<PlanRule> Destinations => Rules.Append(Fallback);

    private string[]? _references;
    internal string[] References => _references ??= Destinations.Select(rule => rule.ReferenceId)
        .OfType<string>().Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();

    internal static string Text(Row r, string field) => Json.GetString(r, field) ?? "";
    internal static object? Field(Row row, string key) => row.TryGetValue(key, out var value) ? value : null;

    internal static string[] Strings(Row row, string key) =>
        row.TryGetValue(key, out var raw) ? (Json.AsArray(raw) ?? []).OfType<string>().ToArray() : [];

    internal static Row[] ReadRules(Row plan) =>
        (plan.TryGetValue("rules", out var value) ? Json.AsArray(value) : null)?
            .Select(r => Json.AsDict(r) ?? throw new ArgumentException("条件格式无效。")).ToArray()
        ?? throw new ArgumentException("请添加切换条件。");

    internal PlanRule Match(DateTime at) => Rules.FirstOrDefault(rule => rule.Window.Matches(at)) ?? Fallback;
}

internal sealed class PlanSource(Row document)
{
    internal string Scope { get; } = Json.GetString(document, "scope") ?? "";
    internal string Value { get; } = Json.GetString(document, "value") ?? "";
    internal bool Recursive { get; } = Json.GetBool(document, "recursive") == true;
    internal string[] Tags { get; } = ThemePlan.Strings(document, "tags");
    internal Row? Draw { get; } = document.TryGetValue("draw", out var draw) ? Json.AsDict(draw) : null;

    private DrawSettings? _settings;
    internal DrawSettings Settings => _settings ??= new DrawSettings(Draw);

    // Different rules that draw directly from this same source share a round.
    private string? _roundKey;
    internal string RoundKey => _roundKey ??= Json.Serialize(new object[] { Scope, Value, Recursive });
}

// Rule numbers are one-based in the UI and logs. Zero denotes the fallback.
// An empty fallback is intentional. A missing rule target is an unfinished draft.
internal sealed class PlanRule
{
    private readonly Row _rule;
    private PlanWindow? _window;
    internal int Number { get; }
    internal bool IsFallback => Number == 0;
    internal ThemePlan? Direct { get; }
    internal string? ReferenceId { get; }
    internal bool Empty => ReferenceId == "";
    internal string Token => Direct?.Source.RoundKey ?? ReferenceId ?? "";
    internal PlanPeriod? Period { get; }
    internal PlanWindow Window => _window ??= new PlanWindow(_rule);

    internal PlanRule(int number, Row rule)
    {
        Number = number;
        _rule = rule;
        rule.TryGetValue(IsFallback ? "fallback" : "target", out var target);
        if (target is Row direct) Direct = new ThemePlan(direct);
        else ReferenceId = (IsFallback ? target ?? "" : target) as string;
        if (rule.TryGetValue(IsFallback ? "fallbackPeriod" : "period", out var raw) && raw is Row period)
            Period = new PlanPeriod(period);
    }

    internal string Label(PlanKind owner) =>
        IsFallback ? "备用目标" : (owner == PlanKind.Combination ? "目标 " : "条件 ") + Number;

    internal DateTime PeriodClock(DateTime at) =>
        IsFallback ? at : at.AddDays(-Window.Offset(at.Hour * 60 + at.Minute));
}
