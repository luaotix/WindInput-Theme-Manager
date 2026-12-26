using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static Wtm.Core.ThemePlan;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// The caller supplies one catalog for all branches of a preview, including nested CLI previews.
internal sealed class PlanPreview(PlanRepository repository, PlanReferences references, PlanSources sources)
{
    private readonly DrawPreview _draw = new(references, sources);

    private static void DescribeRound(PlanPreviewResult result, List<string> keys, string[] progress,
        string? current, string? held = null)
    {
        var seen = new HashSet<string>(progress, StringComparer.Ordinal);
        result.Used = keys.Count(seen.Contains);
        result.NewRound = current is { Length: > 0 } && string.IsNullOrEmpty(held) &&
            PlanDraw.StartsNewRound(keys, current, seen);
    }

    internal PlanPreviewResult Describe(ThemePlan plan, DateTime at, ThemeCatalogSnapshot catalog)
    {
        if (plan.Kind == PlanKind.Combination) return DescribeMix(plan, at);
        if (plan.Kind == PlanKind.Calendar) return DescribeConditions(plan, at, catalog);
        var result = new PlanPreviewResult(plan);
        try
        {
            var keys = sources.Pool(plan.Source, catalog);
            result.Keys = keys;
            if (plan.Order == PlanOrder.Round) DescribeRound(result, keys, plan.Progress.Seen, catalog.Current);
            else result.Used = 0;
            result.Selection = new PlanSelection(plan, keys, at);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            result.Error = e.Message;
            result.Used = 0;
            if (plan.Source.Scope == "group") result.Broken = e.Message;
        }
        return result;
    }

    private PlanPreviewResult DescribeConditions(ThemePlan plan, DateTime at, ThemeCatalogSnapshot catalog)
    {
        var rule = plan.Match(at);
        var result = new PlanPreviewResult(plan) { CheckedAt = at, Matched = rule.Number };
        try { references.CheckBindings(plan); }
        catch (InvalidOperationException ex) { result.Broken = ex.Message; }
        if (rule.IsFallback && rule.Empty) return result;
        try
        {
            var target = references.BoundTarget(rule, plan);
            if (target.Kind == PlanKind.Combination && result.Broken == null) return DescribeMix(plan, at);
            result.Target = target;
            var keys = sources.Pool(target.Source, catalog);
            result.Keys = keys;
            var selection = new PlanSelection(target, keys, at, plan, rule);
            var clock = selection.Clock;
            var previous = selection.Previous;
            var held = selection.Held(previous);
            result.Held = held;
            if (target.Order == PlanOrder.Round) DescribeRound(result, keys, selection.Seen, catalog.Current, held);
            if (clock.Date != at.Date) result.StartDay = clock;
            if (rule.Period is { Unit: "custom" } period)
            {
                var start = period.Start(clock);
                var end = start.AddDays(Math.Min(period.Days - 1, (DateTime.MaxValue - start).Days));
                result.PeriodStart = start;
                result.PeriodEnd = end;
            }
            if (target.Order == PlanOrder.Cycle && keys.Count > 0)
                result.CycleNext = held ?? selection.NextCycle(previous, catalog.Current ?? "");
            result.Selection = selection;
            return result;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            result.TargetWarning = ex.Message;
            return result;
        }
    }

    private static DateTimeOffset PreviewInstant(Row input, bool composite)
    {
        var at = DateTime.Now;
        var sample = composite ? Text(input, "previewAt") : "";
        if (sample.Length != 0 && !DateTime.TryParseExact(sample, "yyyy-MM-ddTHH:mm",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out at))
            throw new ArgumentException("请填写完整的试算日期和时间。");
        try { return new DateTimeOffset(at); }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("试算时间超出本地时区可表示的范围，请调整日期或时间。");
        }
    }

    internal PlanPreviewResult Calculate(Row input, ThemeCatalogSnapshot catalog)
    {
        var plan = references.Drafts.Normalize(input, preview: true);
        if (ThemePlans.IsPlanId(plan.Id) && Json.GetBool(input, "reset") != true &&
            repository.Find(plan.Id) is Row stored)
            references.RestoreProgress(plan, new ThemePlan(stored), preview: true);

        var instant = PreviewInstant(input, plan.IsComposite);
        var preview = Describe(plan, instant.DateTime, catalog);
        if (plan.Kind == PlanKind.Calendar) preview.Coverage = PlanCoverage.Calculate(plan, instant.DateTime, DateTime.Now);
        if (plan.IsComposite && ThemePlans.IsPlanId(plan.Id))
        {
            try { PlanReferences.CheckIncoming(plan, repository.All()); }
            catch (InvalidOperationException ex) { preview.Broken = ex.Message; }
        }
        if (!input.ContainsKey("drawCount") && !input.ContainsKey("includeChances"))
        {
            if (preview.Routed) PreviewRoutes(preview, catalog, instant, DrawPreviewOptions.AdviceOnly);
        }
        else if (preview.Error == null)
        {
            var options = DrawPreviewOptions.Read(input);
            if (preview.Routed) PreviewRoutes(preview, catalog, instant, options);
            else _draw.Calculate(preview, catalog, instant, options);
        }
        return preview;
    }

    private PlanPreviewResult DescribeMix(ThemePlan plan, DateTime at)
    {
        var result = new PlanPreviewResult(plan) { CheckedAt = at, Routed = true };
        try { references.CheckBindings(plan); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { result.Broken = ex.Message; }
        return result;
    }

    private void PreviewRoutes(PlanPreviewResult result, ThemeCatalogSnapshot catalog, DateTimeOffset instant,
        DrawPreviewOptions options)
    {
        if (result.Broken != null) return;
        var at = instant.DateTime;
        var plan = result.Plan;
        var route = new PlanRouting(references, sources, plan, catalog, instant, simulation: true);
        var keys = route.Keys();
        result.Keys = keys;
        bool available = route.Evaluate();
        result.Matched = plan.Kind == PlanKind.Calendar ? plan.Match(at).Number : 0;
        var targets = route.Root.Children.Select(b => new RouteTarget(
            b.Number, b.Node.Name, b.Chance, b.Status,
            route.Paths.Where(p => p[1] == b).SelectMany(p => p.Last().Selection!.Keys).Distinct().Count())).ToArray();
        var pathsBeforeDraw = route.Paths.Where(p => PlanRouting.Odds(p) > 0).Select(p => new RoutePath(
            PlanRouting.Names(p), p.Select(b => b.Node.LevelName).ToArray(),
            PlanRouting.Odds(p), p.Last().Selection!.Keys.Count, p.Last().Held)).ToArray();
        result.Route = new(available, targets, pathsBeforeDraw);
        var series = catalog.Items.ToDictionary(t => t.Id, t => t.Series.Trim(), StringComparer.Ordinal);
        result.Advice = plan.Destinations.Select(rule => rule.Direct is { } target && target.Order != PlanOrder.Cycle
            ? DrawPreview.Advice(target, sources.Pool(target.Source, catalog), series) : null).ToArray();
        if (!options.IncludeChances) return;
        var odds = keys.ToDictionary(k => k, k => 0d, StringComparer.Ordinal);
        var reasons = keys.ToDictionary(k => k, k => new HashSet<string>(), StringComparer.Ordinal);
        foreach (var path in route.Paths.Where(p => PlanRouting.Odds(p) > 0))
        {
            var leaf = path.Last();
            var sum = leaf.Weights.Values.Sum();
            foreach (var pair in leaf.Weights)
            {
                odds[pair.Key] += PlanRouting.Odds(path) * pair.Value / sum;
                reasons[pair.Key].Add(leaf.Node.Name);
            }
        }
        result.Chances = keys.Select(k => new DrawChance(k, odds[k],
            odds[k] > 0 ? string.Join("、", reasons[k]) : k == catalog.Current ? "当前主题" : "本次未入选"))
            .OrderByDescending(c => c.Chance).ToArray();
        if (options.SampleCount == 0) return;
        var sequence = new List<string>();
        var paths = new List<string[]>();
        var random = new Random(Guid.NewGuid().GetHashCode());
        for (int i = 0; i < options.SampleCount && (i == 0 ? available : route.Evaluate()); i++)
        {
            var (path, key) = route.Draw(random);
            sequence.Add(key); paths.Add(PlanRouting.Names(path));
        }
        result.Sequence = sequence.ToArray();
        result.SequencePaths = paths.ToArray();
    }
}
