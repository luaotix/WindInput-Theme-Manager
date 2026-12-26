using System;
using System.Collections.Generic;
using System.Linq;

namespace Wtm.Core;

internal static class PlanDraw
{
    private const long DayMs = 86400000;

    internal static string Pick(Dictionary<string, double> weights, Random random)
    {
        double roll = random.NextDouble() * weights.Values.Sum();
        foreach (var pair in weights)
        {
            roll -= pair.Value;
            if (roll < 0) return pair.Key;
        }
        return weights.Keys.Last();
    }

    internal static int SmartCooldown(int total, int remaining) =>
        Math.Max(0, Math.Min(Math.Min(10, (total + 2) / 5), remaining - 2));

    // Check the live pool, including membership changes since the last successful draw.
    // A lone current theme cannot start another round.
    internal static bool StartsNewRound(List<string> keys, string current, HashSet<string> seen) =>
        seen.Count != 0 && keys.Any(k => k != current) && keys.All(k => k == current || seen.Contains(k));

    // Both preview and execution start with a private copy of the round.
    internal static Dictionary<string, double> NextWeights(List<string> keys, string current, HashSet<string> seen,
        DrawSettings settings, DrawData data, long now, Dictionary<string, string>? reasons, out int? automatic)
    {
        if (StartsNewRound(keys, current, seen)) seen.Clear();
        var pool = keys.Where(k => k != current && !seen.Contains(k)).ToList();
        automatic = settings.Automatic ? SmartCooldown(keys.Count, pool.Count) : null;
        if (reasons != null)
            foreach (var key in keys)
            {
                if (key == current) reasons[key] = "当前主题";
                else if (seen.Contains(key)) reasons[key] = "本轮已用";
            }
        if (pool.Count == 0) return new(StringComparer.Ordinal);
        var fresh = new HashSet<string>(StringComparer.Ordinal);
        if (settings.Fresh != null)
        {
            var since = now - settings.Days * DayMs;
            foreach (var entry in data.Installed)
                if (entry.Value >= since && entry.Value <= now) fresh.Add(entry.Key);
        }
        return DrawWeights(pool, current, settings, now, data, fresh, reasons, automatic);
    }
    // Only the unseen, non-current pool reaches this step. Soft exclusions never widen it.
    internal static Dictionary<string, double> DrawWeights(List<string> pool, string current, DrawSettings settings, long now,
        DrawData data, HashSet<string> fresh, Dictionary<string, string>? reasons = null, int? automatic = null)
    {
        string? relaxedKey = null;
        int n = automatic ?? (int)(settings.Cooldown ?? 0);
        if (n > 0)
        {
            var recent = data.History.Where(x => automatic == null || x.Key != current)
                .OrderByDescending(x => x.Value.seen).ThenBy(x => x.Key, StringComparer.Ordinal)
                .Take(n).Select(x => x.Key).ToList();
            var allowed = pool.Except(recent, StringComparer.Ordinal).ToList();
            if (reasons != null) foreach (string k in pool.Intersect(recent)) reasons[k] = "冷却中";
            if (allowed.Count == 0)
            {
                relaxedKey = recent.Last(pool.Contains);
                allowed.Add(relaxedKey);
                if (reasons != null) reasons[relaxedKey] = "冷却放宽";
            }
            pool = allowed;
        }
        string Series(string k) => data.Series.TryGetValue(k, out var value) ? value : "";
        var last = Series(current);
        if (settings.AvoidSeries && last.Length > 0)
        {
            var other = pool.Where(k => !string.Equals(Series(k), last, StringComparison.OrdinalIgnoreCase)).ToList();
            if (other.Count > 0)
            {
                if (reasons != null) foreach (string k in pool.Except(other)) reasons[k] = "同系列避让";
                pool = other;
            }
        }
        var manual = settings.Weights;
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string key in pool)
        {
            bool known = data.History.TryGetValue(key, out var entry);
            double value = settings.Preference switch
            {
                "rare" => 1 / Math.Sqrt(1 + Math.Max(0d, entry.uses)),
                "stale" => known ? 1 + Math.Min(30, Math.Max(0, (now - entry.seen) / (double)DayMs)) : 31,
                _ => 1
            };
            bool isFavorite = settings.Favorite.HasValue && data.Favorites.Contains(key);
            bool isFresh = settings.Fresh.HasValue && fresh.Contains(key);
            if (isFavorite) value *= settings.Favorite.GetValueOrDefault();
            if (isFresh) value *= settings.Fresh.GetValueOrDefault();
            if (manual.TryGetValue(key, out var factor)) value *= factor;
            if (reasons != null)
            {
                var labels = new List<string>();
                if (reasons.TryGetValue(key, out var reason)) labels.Add(reason);
                if (settings.Preference != null) labels.Add((settings.Preference == "rare" ? "冷门" : "久未使用") + "加权");
                if (isFavorite) labels.Add("收藏 ×" + settings.Favorite);
                if (isFresh) labels.Add("新作 ×" + settings.Fresh);
                if (manual.ContainsKey(key)) labels.Add("自定 ×" + factor);
                reasons[key] = labels.Count > 0 ? string.Join(" · ", labels) : "默认权重";
            }
            weights.Add(key, value);
        }
        // Equal total probability per series. Unclassified works stand on their own.
        if (settings.BalanceSeries)
        {
            foreach (var group in pool.GroupBy(k => Series(k), StringComparer.OrdinalIgnoreCase))
            {
                if (group.Key.Length == 0 || group.Count() == 1)
                {
                    foreach (var k in group)
                    {
                        weights[k] = 1;
                        if (reasons != null && k != relaxedKey) reasons[k] = "独立一组 · 等权";
                    }
                    continue;
                }
                var sum = group.Sum(k => weights[k]);
                foreach (var k in group) weights[k] /= sum;
            }
        }
        return weights;
    }
}
