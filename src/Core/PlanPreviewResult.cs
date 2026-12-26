using System;
using System.Collections.Generic;

namespace Wtm.Core;

// These are outputs of one calculation. Never serialize the selection, a mutable
// plan's private progress, or the simulation's branch objects directly.
internal sealed record PlanPreviewResult(ThemePlan Plan)
{
    internal PlanSelection? Selection { get; set; }
    internal IReadOnlyList<string> Keys { get; set; } = Array.Empty<string>();
    internal int? Used { get; set; }
    internal bool? NewRound { get; set; }

    internal DateTime? CheckedAt { get; init; }
    internal int? Matched { get; set; }
    internal ThemePlan? Target { get; set; }
    internal string? Held { get; set; }
    internal DateTime? StartDay { get; set; }
    internal DateTime? PeriodStart { get; set; }
    internal DateTime? PeriodEnd { get; set; }
    internal string? CycleNext { get; set; }
    internal CoverageResult? Coverage { get; set; }

    // A broken combination is still routed even if there is no usable path.
    internal bool Routed { get; init; }
    internal RoutePreviewResult? Route { get; set; }
    internal IReadOnlyList<DrawHints?>? Advice { get; set; }
    internal int? AutoLimit { get; set; }
    internal DrawChance[]? Chances { get; set; }
    internal IReadOnlyList<string>? Sequence { get; set; }
    internal string[][]? SequencePaths { get; set; }

    internal string? Error { get; set; }
    internal string? Broken { get; set; }
    internal string? TargetWarning { get; set; }
    internal string? DrawError { get; set; }
}

internal sealed record CoverageResult(List<CoverageDay> Week, int Free, int Overlap, bool Backup, List<CoverageNotice> Notices);
internal sealed record CoverageDay(DateTime Date, List<CoverageSegment> Parts);
internal sealed record CoverageSegment(int Start, int End, int[] Matches);
internal sealed record CoverageNotice(int Number, string Message);

internal sealed record RoutePreviewResult(bool Available, RouteTarget[] Targets, RoutePath[] Paths);
internal sealed record RouteTarget(int Number, string Name, double Chance, string Status, int Size);
internal sealed record RoutePath(string[] Names, string[] Levels, double Chance, int Size, string? Held);

internal sealed record DrawChance(string Key, double Chance, string Reason);
internal sealed record DrawHints(List<string> Warnings, List<string> Hints, List<DrawIssue> Issues);
internal sealed record DrawIssue(string Field, string Issue, int? Pool = null, long? Cooldown = null);
