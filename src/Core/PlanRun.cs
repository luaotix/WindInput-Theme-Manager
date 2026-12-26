using System;
using System.Globalization;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

internal enum PlanStep { Recovery, Load, Connect, Resolve, Switch }

// A failed run can end at any stage, even before a plan is loaded.
// The activity row records only the facts known at that point.
internal sealed class PlanRun(string id, SwitchSource source, DateTimeOffset trigger)
{
    internal string Id { get; } = id;
    internal DateTimeOffset Trigger { get; } = trigger;
    internal long Now { get; } = trigger.ToUnixTimeMilliseconds();
    internal bool Manual { get; } = source != SwitchSource.Extension;
    internal PlanStep Step = PlanStep.Recovery;
    internal string Current { get; private set; } = "";
    internal Row Activity { get; } = new()
    {
        ["id"] = id,
        ["source"] = source.ToString(),
        ["status"] = "failed",
        ["at"] = trigger.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
    };

    internal void RecordPlan(ThemePlan plan) => Activity["name"] = plan.Name;
    internal void RecordHold(bool held) => Activity["held"] = held;

    internal void Connected(string current)
    {
        Current = current;
        Activity["before"] = current;
        Step = PlanStep.Resolve;
    }

    internal void RecordCondition(ThemePlan plan, PlanRule rule, ThemePlan target)
    {
        Activity["number"] = rule.Number;
        Activity["target"] = target.Name;
        Activity["path"] = new[] { plan.Name, rule.Label(plan.Kind) + " · " + target.Name };
        Activity["levels"] = new[] { plan.LevelName, target.LevelName };
    }

    internal void RecordRoute(PlanRouting.Branch[] path)
    {
        Activity["path"] = PlanRouting.Names(path);
        Activity["levels"] = path.Select(branch => branch.Node.LevelName).ToArray();
        Activity["held"] = path.Last().Held != null;
        Activity["target"] = path.Last().Node.Name;
        if (path[0].Node.Kind == PlanKind.Calendar) Activity["number"] = path[1].Number;
    }

    internal void Complete(string next)
    {
        Activity["after"] = next;
        Activity["status"] = next == Current ? "kept" : "switched";
    }

    internal void Fail(Exception error)
    {
        if (error is SwitchGate.Skipped) Activity["status"] = "skipped";
        var reason = error.Message;
        if (reason.Length > 240)
        {
            int cut = char.IsHighSurrogate(reason[239]) ? 239 : 240;
            reason = reason.Substring(0, cut).TrimEnd('…') + "……";
        }
        Activity["reason"] = reason;
    }
}
