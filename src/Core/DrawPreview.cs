using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

internal readonly record struct DrawPreviewOptions(bool IncludeChances, int SampleCount)
{
    internal static DrawPreviewOptions AdviceOnly => new(false, 0);

    internal static DrawPreviewOptions Read(Row input)
    {
        var count = input.ContainsKey("drawCount") ? Json.GetLong(input, "drawCount") : 0;
        var includeChances = Json.GetBool(input, "includeChances");
        // Older callers requested advice with -1 and probabilities with 0.
        if (!input.ContainsKey("includeChances"))
        {
            if (count == -1) return AdviceOnly;
            includeChances = true;
        }
        if (includeChances == null || count is not (0 or 10 or 100) || (!includeChances.Value && count != 0))
            throw new ArgumentException("请选择有效的试算次数。");
        return new(includeChances.Value, (int)count.Value);
    }
}

internal sealed class DrawPreview(PlanReferences references, PlanSources sources)
{
    internal static DrawHints Advice(ThemePlan target, List<string> keys, Dictionary<string, string> series)
    {
        var settings = target.Source.Settings;
        var warnings = new List<string>();
        var issues = new List<DrawIssue>();
        var hints = new List<string>();
        int n = keys.Count;
        bool weighted = settings.Weighted;
        bool balance = settings.BalanceSeries;
        var groups = keys.GroupBy(k => series.TryGetValue(k, out var s) ? s : "", StringComparer.OrdinalIgnoreCase).ToList();
        if (n is 1 or 2) hints.Add(n == 1 ? "只有一款，已在使用时保持不变。" : "仅两款，排除当前主题后会交替使用。");
        if (n > 1 && settings.Cooldown >= n - 1)
        {
            issues.Add(new("draw.cooldown", "cooldown_may_force_rotation", n, settings.Cooldown));
            warnings.Add($"共 {n} 款，冷却 {settings.Cooldown} 款可能变成固定轮换。建议改用智能冷却。");
        }
        if (settings.Automatic)
            hints.Add($"当前范围的智能冷却上限为 {PlanDraw.SmartCooldown(n, n - 1)} 款，候选不足时自动缩减。");
        if (settings.AvoidSeries && n > 1 && groups.Count == 1)
            hints.Add("范围内只有一个系列或都没有系列，同系列避让无法进一步筛选。");
        if (balance && weighted)
        {
            if (n > 1 && !groups.Any(g => g.Key != "" && g.Count() > 1))
            {
                issues.Add(new("draw.balance", "balance_cancels_weights"));
                warnings.Add("各系列都只有一款或没有系列，系列均衡会抵消所有加权。");
            }
            else hints.Add("系列均衡下，各组机会相同，权重只影响组内选择。");
        }
        if (weighted && target.Order == PlanOrder.Round)
            hints.Add("单轮随机中，加权只改变抽取顺序，每轮每款仍只抽一次。");
        if (target.Source.Scope == "fav" && settings.Favorite != null)
            hints.Add("范围内全是收藏，统一加权不会改变概率。");
        return new DrawHints(warnings, hints, issues);
    }

    internal void Calculate(PlanPreviewResult preview, ThemeCatalogSnapshot catalog, DateTimeOffset instant, DrawPreviewOptions options)
    {
        var plan = preview.Plan;
        var selection = preview.Selection;
        var series = catalog.Items.GroupBy(item => item.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Series.Trim(), StringComparer.Ordinal);

        if (plan.Kind == PlanKind.Calendar)
        {
            var matched = plan.Match(instant.DateTime);
            var advice = new List<DrawHints?>();
            foreach (var rule in plan.Destinations)
            {
                // Keep an entry for every editor slot, including an empty fallback.
                // Inactive references are edited in the referenced plan itself.
                if (rule == matched)
                {
                    advice.Add(selection != null && selection.Target.Order != PlanOrder.Cycle
                        ? Advice(selection.Target, selection.Keys, series) : null);
                }
                else if (rule.Direct != null)
                {
                    try
                    {
                        var source = references.BoundTarget(rule, plan);
                        advice.Add(source.Order == PlanOrder.Cycle ? null :
                            Advice(source, sources.Pool(source.Source, catalog), series));
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { advice.Add(null); }
                }
                else advice.Add(null);
            }
            preview.Advice = advice;
        }
        else if (selection != null && plan.Order != PlanOrder.Cycle)
            preview.Advice = new[] { Advice(plan, selection.Keys, series) };

        if (!options.IncludeChances || selection == null || selection.Target.Order == PlanOrder.Cycle ||
            selection.Keys.Count == 0) return;
        var current = catalog.Current;
        if (string.IsNullOrEmpty(current)) { preview.DrawError = "请刷新主题列表后再试算。"; return; }
        var keys = selection.Keys;
        var settings = selection.Target.Source.Settings;
        var data = sources.ReadDraw(keys, catalog, settings);
        var seen = selection.StartDraw();
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        var now = instant.ToUnixTimeMilliseconds();
        data.ShiftForPreview(now);
        var held = selection.Held(selection.Previous);
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        if (held != null)
        {
            weights[held] = 1;
            foreach (var key in keys) reasons[key] = key == held ? "本周期已选定" : "本周期不再抽取";
        }
        else
        {
            weights = PlanDraw.NextWeights(keys, current!, seen, settings, data, now, reasons, out var automatic);
            preview.AutoLimit = automatic;
        }
        double sum = weights.Values.Sum();
        preview.Chances = keys.Select(key => new DrawChance(key,
            weights.TryGetValue(key, out var w) ? w / sum : 0d, reasons[key]))
            .OrderByDescending(c => c.Chance).ToArray();
        if (options.SampleCount == 0 || weights.Count == 0) return;

        var random = new Random(Guid.NewGuid().GetHashCode());
        var sequence = new List<string>(options.SampleCount);
        for (int i = 0; i < options.SampleCount; i++)
        {
            long time = now;
            if (i > 0)
            {
                try { time = selection.SampleTime(instant.DateTime, i); }
                catch (ArgumentOutOfRangeException) { break; }
                weights = PlanDraw.NextWeights(keys, current!, seen, settings, data, time, null, out _);
                if (weights.Count == 0) break;
            }
            string key = PlanDraw.Pick(weights, random);
            sequence.Add(key);
            if (selection.Target.Order == PlanOrder.Round && !(i == 0 && held != null)) seen.Add(key);
            if (current != key)
            {
                data.RecordUse(key, time);
                current = key;
            }
        }
        preview.Sequence = sequence;
    }
}
