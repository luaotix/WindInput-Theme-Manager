using System;
using System.Collections.Generic;

namespace Wtm.Core;

// One run owns its clock, catalog, draw and activity record. Only a confirmed
// switch (or a deliberate keep) can persist changed progress.
internal sealed class PlanExecution(Manager library, PlanRepository repository, PlanReferences references,
    PlanSources sources, PlanActivityLog activity)
{
    internal string ExecuteAt(string id, SwitchSource source, DateTimeOffset trigger, Action<string>? reportFailure = null)
    {
        var run = new PlanRun(id, source, trigger);
        Action<string>? notify = null;
        try
        {
            return library.Mutations.Run(() =>
            {
                var next = RunPlan(run);
                run.Complete(next);
                return next;
            });
        }
        catch (Exception error)
        {
            run.Fail(error);
            if (source == SwitchSource.Phrase && error is not SwitchGate.Skipped) notify = reportFailure;
            throw;
        }
        finally { activity.LogAttempt(run, notify); }
    }

    private sealed record PlanPick(string Theme, HashSet<ThemePlan> Changed, bool Replay = false);

    private string RunPlan(PlanRun run)
    {
        run.Step = PlanStep.Load;
        var plan = repository.LoadPlan(run.Id);
        run.RecordPlan(plan);
        long last = Json.AsLong(library.GetPref("lastManualSwitch")) ?? 0;
        long now = run.Now;
        bool manual = run.Manual;
        if (!manual && now >= last && now - last < 5000)
            throw new SwitchGate.Skipped("刚刚手动切换过主题，本次自动切换已跳过。", retryOnInput: true);

        // A full refresh would recover another window's trial and scan projects.
        run.Step = PlanStep.Connect;
        var catalog = ThemeCatalogSnapshot.Read(library.Wind, out _, executing: true);
        var current = catalog.Current!;
        run.Connected(current);
        var pick = Choose(plan, catalog, run);
        if (pick.Replay && pick.Theme == current)
        {
            if (manual) library.PutPref("lastManualSwitch", now);
            return current;
        }

        // All paths reach the same write boundary. A rejected WindInput switch
        // leaves no persisted target cursor, period stamp or round changes.
        run.Step = PlanStep.Switch;
        if (pick.Theme != current) library.Wind.Switch(pick.Theme, current, plan: true);
        library.Db.RunInTransaction(() =>
        {
            foreach (var changed in pick.Changed) repository.Store(changed);
            if (pick.Theme != current) library.RecordSwitch(pick.Theme, current, manual);
            else if (manual) library.PutPref("lastManualSwitch", now);
        }, immediate: true);
        return pick.Theme;
    }

    private PlanPick Choose(ThemePlan plan, ThemeCatalogSnapshot catalog, PlanRun run)
    {
        if (plan.IsComposite) references.CheckBindings(plan);
        if (plan.Kind == PlanKind.Combination) return ChooseRoute(plan, catalog, run);
        var at = run.Trigger.DateTime;
        PlanSelection selection;
        if (plan.Kind == PlanKind.Calendar)
        {
            var rule = plan.Match(at);
            if (rule.Empty) throw new SwitchGate.Skipped("当前时间没有命中条件，已保持原主题。");
            var target = references.BoundTarget(rule, plan);
            if (target.Kind == PlanKind.Combination) return ChooseRoute(plan, catalog, run);
            run.RecordCondition(plan, rule, target);
            selection = new PlanSelection(target, sources.Pool(target.Source, catalog), at, plan, rule);
        }
        else selection = new PlanSelection(plan, sources.Pool(plan.Source, catalog), at);

        return ChooseTheme(selection, catalog, run);
    }

    private PlanPick ChooseTheme(PlanSelection selection, ThemeCatalogSnapshot catalog, PlanRun run)
    {
        var current = run.Current;
        var keys = selection.Keys;
        if (keys.Count == 0) throw new SwitchGate.Skipped("当前范围没有匹配的已安装主题，已保持原主题。");
        var previous = selection.Previous;
        var held = selection.Held(previous);
        run.RecordHold(held != null);
        if (held != null) return new PlanPick(held, new(), Replay: true);

        var seen = selection.StartDraw();
        string next;
        switch (selection.Target.Order)
        {
            case PlanOrder.Cycle:
                next = selection.NextCycle(previous, current);
                break;
            case PlanOrder.Random:
            case PlanOrder.Round:
                var settings = selection.Target.Source.Settings;
                var data = sources.ReadDraw(keys, catalog, settings);
                var weights = PlanDraw.NextWeights(keys, current, seen, settings, data, run.Now, null, out _);
                if (weights.Count == 0) throw new SwitchGate.Skipped("唯一匹配的主题已在使用。");
                next = PlanDraw.Pick(weights, new Random(Guid.NewGuid().GetHashCode()));
                break;
            default:
                throw new InvalidOperationException("切换策略无效。");
        }
        if (next == current && selection.Period == null)
            throw new SwitchGate.Skipped("唯一匹配的主题已在使用。");

        var changed = new HashSet<ThemePlan>();
        selection.Advance(next, seen, changed);
        return new PlanPick(next, changed);
    }

    private PlanPick ChooseRoute(ThemePlan plan, ThemeCatalogSnapshot catalog, PlanRun run)
    {
        var route = new PlanRouting(references, sources, plan, catalog, run.Trigger, simulation: false);
        if (!route.Evaluate()) throw new SwitchGate.Skipped("组合中没有可切换的目标，已保持原主题。");
        var (path, key) = route.Draw(new Random(Guid.NewGuid().GetHashCode()));
        run.RecordRoute(path);
        return new PlanPick(key, route.Changed);
    }
}
