using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static Wtm.Core.ThemePlan;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

internal sealed class PlanNormalization(PlanSources sources)
{
    // UI drafts can contain display-only fields. Rebuild only the v1 editable fields
    // in their original order. CLI input has already passed the stricter PlanDraft reader.
    internal ThemePlan Normalize(Row input, bool preview = false)
    {
        string name = Text(input, "name").Trim(), scope = Text(input, "scope"), mode = Text(input, "mode"), value = Text(input, "value").Trim();
        if (name.Length is < 1 or > 64 || name.Any(char.IsControl)) throw new ArgumentException("请填写 1 至 64 个字的方案名称。");
        if (mode == "combine") return NormalizeMix(input, name);
        if (mode == "conditional") return NormalizeConditions(input, name, preview);
        if (mode is not ("cycle" or "random" or "round")) throw new ArgumentException("请选择切换策略。");
        if (!PlanSources.Known(scope))
            throw new ArgumentException("请选择主题来源。");
        if (scope == "group" && !long.TryParse(value, out _)) throw new ArgumentException("请选择分组。");
        if ((scope is "author" or "series") && value.Length == 0) throw new ArgumentException("请选择来源。");
        if (scope is "mine" or "all" or "fav") value = "";
        return new ThemePlan(new Row
        {
            ["id"] = Text(input, "id"),
            ["name"] = name,
            ["mode"] = mode,
            ["scope"] = scope,
            ["value"] = value,
            ["draw"] = mode == "cycle" ? null : NormalizeDraw(Field(input, "draw")),
            ["recursive"] = scope == "group" && Json.GetBool(input, "recursive") == true,
            ["tags"] = Strings(input, "tags").Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToArray()
        });
    }

    internal ThemePlan Direct(Row raw)
    {
        string scope = Text(raw, "scope"), value = Text(raw, "value").Trim();
        if (Text(raw, "mode") is "conditional" or "combine") throw new ArgumentException("请选择已保存的组合方案。");
        var result = Normalize(new Row
        {
            ["name"] = "直接选择",
            ["mode"] = Text(raw, "mode"),
            ["scope"] = scope,
            ["draw"] = Field(raw, "draw"),
            ["value"] = value,
            ["recursive"] = Json.GetBool(raw, "recursive") == true
        });
        result.Document["name"] = sources.DirectName(scope, value);
        return result;
    }

    private ThemePlan NormalizeMix(Row input, string name)
    {
        var pick = Text(input, "pick");
        if (pick is not ("cycle" or "round" or "random")) throw new ArgumentException("请选择目标切换方式。");
        var rules = ThemePlan.ReadRules(input);
        if (rules.Length < 2) throw new ArgumentException("请至少添加两个目标。");
        var unique = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<Row>();
        foreach (var rule in rules)
        {
            var binding = Field(rule, "target");
            string token;
            if (binding is Row raw)
            {
                var direct = Direct(raw);
                token = direct.Source.RoundKey;
                binding = direct.Document;
            }
            else if (binding is string id && ThemePlans.IsPlanId(id)) token = id;
            else throw new ArgumentException($"目标 {rows.Count + 1} · 请选择方案或主题来源。");
            if (!unique.Add(token))
                throw new ArgumentException($"目标 {rows.Count + 1} 重复，请更换来源或引用另一份方案。");
            rows.Add(new Row { ["target"] = binding });
        }
        var plan = new ThemePlan(new Row { ["id"] = Text(input, "id"), ["mode"] = "combine", ["pick"] = pick, ["name"] = name, ["rules"] = rows });
        return plan;
    }

    private static bool Valid(string text, string format) =>
        DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private ThemePlan NormalizeConditions(Row input, string name, bool preview)
    {
        // Timing remains meaningful while a destination is missing or still being edited.
        object? Destination(object? raw)
        {
            if (raw is not Row direct) return raw;
            try { return Direct(direct).Document; }
            catch (Exception ex) when (preview && ex is (ArgumentException or InvalidOperationException))
            {
                return direct; // CheckBindings reports the position. Never persisted.
            }
        }
        var id = Text(input, "id");
        var rules = ThemePlan.ReadRules(input);
        if (rules.Length == 0) throw new ArgumentException("请至少添加一条条件。");
        var normalized = new List<Row>();
        var slots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            string prefix = $"第 {normalized.Count + 1} 条条件";
            var target = Destination(Field(rule, "target"));
            string start = Text(rule, "start"), end = Text(rule, "end"), days = Text(rule, "days");
            if (!rule.ContainsKey("days")) days = "1234567";
            if (Json.GetBool(rule, "allDay") == true || (!rule.ContainsKey("allDay") && start == "" && end == "")) start = end = "";
            else if (!Valid(start, "HH:mm") || !Valid(end, "HH:mm") || start == end)
                throw new ArgumentException(prefix + "请设置不同的起止时间，或勾选全天。");
            if (days.Length == 0 || days.Any(c => c < '1' || c > '7'))
                throw new ArgumentException(prefix + "请至少勾选一天。");
            string from = Text(rule, "from"), to = Text(rule, "to");
            if (from.Length != 0 || to.Length != 0)
            {
                if (!Valid(from, "yyyy-MM-dd") || !Valid(to, "yyyy-MM-dd") || string.CompareOrdinal(from, to) > 0)
                    throw new ArgumentException(prefix + "请检查起止日期。");
            }
            normalized.Add(new Row
            {
                ["period"] = NormalizePeriod(Field(rule, "period"), slots, prefix),
                ["target"] = target,
                ["start"] = start,
                ["end"] = end,
                ["allDay"] = start.Length == 0,
                ["days"] = new string(days.Distinct().OrderBy(c => c).ToArray()),
                ["from"] = from,
                ["to"] = to
            });
        }
        var fallback = Field(input, "fallback") ?? "";
        var plan = new ThemePlan(new Row
        {
            ["id"] = id,
            ["name"] = name,
            ["mode"] = "conditional",
            ["rules"] = normalized,
            ["fallbackPeriod"] = fallback is "" ? null : NormalizePeriod(Field(input, "fallbackPeriod"), slots, "备用目标"),
            ["fallback"] = Destination(fallback)
        });
        return plan;
    }

    private static Row? NormalizePeriod(object? value, HashSet<string> slots, string prefix)
    {
        if (value == null) return null;
        if (Json.AsDict(value) is not Row raw || Text(raw, "unit") is not ("day" or "week" or "month" or "custom"))
            throw new ArgumentException(prefix + " · 请选择有效的切换周期。");
        var slot = Text(raw, "slot");
        if (slot.Length == 0)
        {
            do { slot = Guid.NewGuid().ToString("N").Substring(0, 8); } while (slots.Contains(slot));
        }
        if (!ThemePlans.IsPlanId(slot) || !slots.Add(slot)) throw new ArgumentException(prefix + " · 周期标识无效，请刷新后重试。");
        var period = new Row { ["unit"] = Text(raw, "unit"), ["slot"] = slot };
        if (Text(raw, "unit") == "custom")
        {
            if (Json.GetLong(raw, "days") is not long days || days < 1 || days > 3650)
                throw new ArgumentException(prefix + " · 自定义周期须为 1 至 3650 天的整数。");
            if (!Valid(Text(raw, "anchor"), "yyyy-MM-dd"))
                throw new ArgumentException(prefix + " · 请填写起算日期。");
            period["days"] = days;
            period["anchor"] = Text(raw, "anchor");
        }
        return period;
    }

    private static Row? NormalizeDraw(object? raw)
    {
        if (raw == null) return null;
        var input = Json.AsDict(raw) ?? throw new ArgumentException("随机设置格式无效。");
        var result = new Row();
        foreach (var key in new[] { "avoid", "balance" })
        {
            if (!input.ContainsKey(key)) continue;
            if (Json.GetBool(input, key) is not bool enabled) throw new ArgumentException("请检查系列设置。");
            if (enabled) result[key] = true;
        }
        if (input.ContainsKey("period")) throw new ArgumentException("请在条件方案中设置切换周期。");
        if (input.ContainsKey("prefer"))
        {
            var value = Text(input, "prefer");
            if (value is not ("rare" or "stale")) throw new ArgumentException("请选择有效的抽取偏好。");
            result["prefer"] = value;
        }
        if (Text(input, "cooldown") == "auto") result["cooldown"] = "auto";
        else if (input.ContainsKey("cooldown"))
        {
            if (Json.GetLong(input, "cooldown") is not long n || n < 0 || n > 999)
                throw new ArgumentException("冷却数量须为 0 至 999 的整数。");
            if (n > 0) result["cooldown"] = n;
        }
        double Factor(Row row, string key)
        {
            if (Json.GetDouble(row, key) is not double value || !(value >= 0.1 && value <= 100))
                throw new ArgumentException("权重须在 0.1 至 100 倍之间。");
            return value;
        }
        foreach (var key in new[] { "favorite", "fresh" })
        {
            if (!input.ContainsKey(key)) continue;
            double factor = Factor(input, key);
            if (factor != 1) result[key] = factor;
        }
        if (result.ContainsKey("fresh"))
        {
            var days = input.ContainsKey("days") ? Json.GetLong(input, "days") : 7;
            if (days is null or < 1 or > 365) throw new ArgumentException("新作天数须为 1 至 365 的整数。");
            result["days"] = days;
        }
        if (input.ContainsKey("weights"))
        {
            var weights = new List<Row>();
            var added = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in Json.AsArray(input["weights"]) ?? throw new ArgumentException("主题权重格式无效。"))
            {
                var entry = Json.AsDict(item) ?? throw new ArgumentException("请选择加权主题。");
                string id = Text(entry, "key");
                if (string.IsNullOrWhiteSpace(id) || !added.Add(id)) throw new ArgumentException("请选择主题，每款只能设置一次权重。");
                weights.Add(new Row { ["key"] = id, ["factor"] = Factor(entry, "factor") });
            }
            if (weights.Count > 0) result["weights"] = weights;
        }
        return result.Count > 0 ? result : null;
    }
}
