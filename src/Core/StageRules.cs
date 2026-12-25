using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>Personal display rules, evaluated in the order shown in the workspace.</summary>
public sealed class StageRules
{
    private static readonly Regex Number = new(@"\A[0-9]+\.[0-9]+(?:\.[0-9]+)?\z");
    private static readonly Regex Prefix = new(@"\A[0-9]+(?:\.[0-9]+)?\.\*\z");
    private readonly List<(string Pattern, Version? Minimum, bool Strict)> _rules = new();
    public List<Row> Rows { get; } = new();

    // Exact matches keep the spelling of the version. For thresholds, 1.0 equals 1.0.0.
    internal static Version? Numeric(string text) =>
        Number.IsMatch(text) && Version.TryParse(text, out var v)
            ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;

    public StageRules(object? value)
    {
        var rows = Json.AsArray(value) ?? throw new ArgumentException("请检查作品阶段。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var patterns = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in rows)
        {
            var row = Json.AsDict(entry);
            var name = Json.GetString(row, "name")?.Trim() ?? "";
            var pattern = Json.GetString(row, "pattern")?.Trim() ?? "";
            var final = Json.GetBool(row, "final");
            var color = row != null && row.ContainsKey("color") ? Json.GetString(row, "color") : "auto";
            if (color is not ("auto" or "green" or "blue" or "purple" or "orange" or "cyan" or "rose"))
                throw new ArgumentException("请选择有效的作品阶段颜色。");
            if (name.Length is 0 or > 20 || !names.Add(name) || final == null)
                throw new ArgumentException("作品阶段名称须为 1 至 20 个字符且不重复，请选择定稿归类。");
            if (patterns.Contains("*")) throw new ArgumentException("请把匹配其余版本的 * 放在最后。");
            if (!patterns.Add(pattern)) throw new ArgumentException("作品阶段的版本条件不能重复。");
            Version? minimum = null;
            bool strict = pattern.StartsWith(">", StringComparison.Ordinal) && !pattern.StartsWith(">=", StringComparison.Ordinal);
            if (pattern.StartsWith(">", StringComparison.Ordinal))
                minimum = Numeric(pattern.Substring(strict ? 1 : 2)) ?? throw new ArgumentException("请在 > 或 >= 后填写版本号。");
            else if (pattern != "*" && !Prefix.IsMatch(pattern) && Numeric(pattern) == null)
                throw new ArgumentException("请填写有效版本条件，例如 2.0.0、2.1.*、>=2.0 或 *。");
            _rules.Add((pattern, minimum, strict));
            Rows.Add(new() { ["name"] = name, ["pattern"] = pattern, ["final"] = final.Value, ["color"] = color });
        }
    }

    public string Match(string version)
    {
        if (_rules.Count == 0) return "mine";
        if (Numeric(version) is not { } number) return "unknown";
        foreach (var (pattern, minimum, strict) in _rules)
        {
            bool match = minimum != null ? (strict ? number > minimum : number >= minimum)
                : pattern.EndsWith("*", StringComparison.Ordinal)
                    ? version.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.Ordinal)
                    : version == pattern;
            if (match) return "rule:" + pattern;
        }
        return "unknown";
    }
}
