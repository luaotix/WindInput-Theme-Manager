using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// Desktop and CLI share a calculation, but have different public envelopes.
// In particular, an absent target differs from a matched one with a null period.
internal static class PlanPreviewRows
{
    private static string Date(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static Row Coverage(CoverageResult result) => new()
    {
        ["week"] = result.Week.Select(day => new Row
        {
            ["date"] = Date(day.Date),
            ["parts"] = day.Parts.Select(part => new Row
            {
                ["start"] = part.Start, ["end"] = part.End, ["matches"] = part.Matches
            }).ToList()
        }).ToList(),
        ["free"] = result.Free, ["overlap"] = result.Overlap, ["backup"] = result.Backup,
        ["notices"] = result.Notices.Select(n => new Row { ["number"] = n.Number, ["message"] = n.Message }).ToList()
    };

    internal static Row Issue(DrawIssue issue, string prefix = "")
    {
        var row = new Row { ["field"] = prefix + issue.Field, ["issue"] = issue.Issue };
        if (issue.Pool.HasValue)
        {
            row["pool"] = issue.Pool;
            row["value"] = issue.Cooldown;
            row["suggest"] = "auto";
        }
        else row["suggest"] = false;
        return row;
    }

    private static Row? Advice(DrawHints? advice) => advice == null ? null : new Row
    {
        ["warnings"] = advice.Warnings, ["hints"] = advice.Hints,
        ["issues"] = advice.Issues.Select(issue => Issue(issue)).ToList()
    };

    private static void Summary(Row row, PlanPreviewResult result, bool desktop)
    {
        if (result.CheckedAt is { } at) row["checkedAt"] = at.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
        if (result.Matched.HasValue) row["matched"] = result.Matched;
        if (result.Target is { } target)
        {
            row["targetName"] = target.Name;
            row["targetMode"] = target.Mode;
            if (desktop) row["targetDraw"] = target.Source.Draw;
            if (desktop && result.Selection != null) row["targetPeriod"] = result.Selection.Period?.Document;
        }
        if (result.Used.HasValue) row["used"] = result.Used;
        if (result.NewRound.HasValue) row["newRound"] = result.NewRound;
        if (result.AutoLimit.HasValue || (desktop && result.Chances != null && !result.Routed && result.Held == null))
            row["autoLimit"] = result.AutoLimit;
        if (result.Held != null || (desktop && result.Target != null && result.Selection != null)) row["held"] = result.Held;
        if (result.StartDay is { } startDay) row["startDay"] = Date(startDay);
        if (result.PeriodStart is { } start) row["periodStart"] = Date(start);
        if (result.PeriodEnd is { } end) row["periodEnd"] = Date(end);
        if (result.CycleNext != null) row["cycleNext"] = result.CycleNext;
        if (result.Sequence != null) row["sequence"] = result.Sequence;
        if (result.Route is { } route)
        {
            row["targets"] = route.Targets.Select(t => new Row
            {
                ["number"] = t.Number, ["name"] = t.Name, ["chance"] = t.Chance, ["status"] = t.Status, ["size"] = t.Size
            }).ToArray();
            row["paths"] = route.Paths.Select(p => new Row
            {
                ["names"] = p.Names, ["levels"] = p.Levels, ["chance"] = p.Chance, ["size"] = p.Size, ["held"] = p.Held
            }).ToArray();
        }
        if (result.Routed) row["routing"] = true;
        if (result.Route != null) row["available"] = result.Route.Available;
    }

    private static void Details(Row row, PlanPreviewResult result)
    {
        row["keys"] = result.Keys;
        if (result.Chances != null)
            row["chances"] = result.Chances.Select(c => result.Routed
                ? new Row { ["key"] = c.Key, ["chance"] = c.Chance, ["reason"] = c.Reason }
                : new Row { ["key"] = c.Key, ["reason"] = c.Reason, ["chance"] = c.Chance }).ToArray();
        if (result.Coverage != null) row["coverage"] = Coverage(result.Coverage);
        if (result.Advice != null)
        {
            var advice = result.Advice.Select(Advice);
            row["advice"] = result.Plan.Kind == PlanKind.Calendar && !result.Routed ? advice.ToList() : advice.ToArray();
        }
        if (result.SequencePaths != null) row["sequencePaths"] = result.SequencePaths;
    }

    internal static Row Page(PlanPreviewResult result)
    {
        var row = new Row(result.Plan.Document);
        row.Remove("holds");
        if (!result.Plan.IsComposite) row.Remove("seen");
        else
        {
            row.Remove("rounds");
            row.Remove("cursors");
            if (result.Routed)
            {
                row.Remove("lastTarget");
                row.Remove("usedTargets");
            }
        }
        Summary(row, result, desktop: true);
        Details(row, result);
        if (result.Error != null) row["error"] = result.Error;
        if (result.Broken != null) row["broken"] = result.Broken;
        if (result.TargetWarning != null) row["targetWarning"] = result.TargetWarning;
        if (result.DrawError != null) row["drawError"] = result.DrawError;
        return row;
    }

    internal static Row Cli(PlanPreviewResult result, List<Row> warnings, bool details)
    {
        var row = new Row { ["valid"] = true, ["pool"] = result.Keys.Count, ["warnings"] = warnings };
        Summary(row, result, desktop: false);
        if (result.Chances != null) row["eligible"] = result.Chances.Count(c => c.Chance > 0);
        if (details) Details(row, result);
        return row;
    }
}
