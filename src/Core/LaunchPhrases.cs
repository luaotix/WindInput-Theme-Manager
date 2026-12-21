using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class GroupPhrase
{
    // --open-wtm follows normal window activation. Only manage our exact marked
    // command, never a similar user-written launcher, example or plan link.
    private const string LaunchPrefix = "$CC(\"打开 WTM\", proc.run(";
    private const string LaunchSuffix = ", \"--open-wtm\"))";
    private static readonly Regex LaunchCommand = new(@"\A" + Regex.Escape(LaunchPrefix) +
        "(" + Literal + ")" + Regex.Escape(LaunchSuffix) + @"\z");
    private readonly Dictionary<string, Row?> _launchTargets = new(StringComparer.Ordinal);

    private static string LaunchText(string path) => LaunchPrefix + Quote(path) + LaunchSuffix;

    private static string? LaunchPath(Row row)
    {
        var text = Value(row, "text");
        if (!text.StartsWith(LaunchPrefix, StringComparison.Ordinal) || Protected(row)) return null;
        var command = LaunchCommand.Match(text);
        if (!command.Success) return null;
        var path = Unquote(command.Groups[1].Value);
        return PathUtil.IsAbsolute(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !path.Any(char.IsControl) && LaunchText(path) == text ? path : null;
    }

    private bool CurrentPath(string path) => string.Equals(path, _lib.ProgramFile, StringComparison.OrdinalIgnoreCase);

    private Row LaunchSummary(Row row, string path) => new()
    {
        ["code"] = Value(row, "code"), ["enabled"] = Json.GetBool(row, "enabled") == true,
        ["current"] = CurrentPath(path)
    };

    public Row LaunchPhrases()
    {
        _launchTargets.Clear();
        var items = new List<Row>();
        foreach (var row in ReadRows(""))
        {
            if (LaunchPath(row) is not { } path) continue;
            var item = LaunchSummary(row, path);
            var id = RandomHex16();
            item["id"] = id;
            item["program"] = path;
            items.Add(item);
            _launchTargets.Add(id, row);
        }
        // Keep other installations available. A moved copy can be rebound
        // explicitly, or a separate copy added under a different code.
        var add = items.Any(x => x["current"] is true) ? null : RandomHex16();
        if (add != null) _launchTargets.Add(add, null);
        return new Row
        {
            ["program"] = CurrentProgram, ["add"] = add,
            ["items"] = items.OrderByDescending(x => x["current"] is true)
                .ThenByDescending(x => x["enabled"] is true).ToList()
        };
    }

    public bool ChangeLaunchPhrase(string id, string action, string code) => SwitchGate.Enter(() =>
    {
        SwitchGate.Check(_lib);
        if (!_launchTargets.TryGetValue(id, out var old))
            throw new InvalidOperationException("启动短语已变化，请刷新后再操作。");
        if (action == "remove" && old != null)
        {
            WriteChange(old, null);
        }
        else
        {
            var expected = old == null ? "add" : CurrentPath(LaunchPath(old)!) ? "save" : "rebind";
            if (action != expected) throw new ArgumentException("请先核对要修改的启动短语和程序位置。");
            code = code.Trim();
            ValidateCode(code);
            if (!File.Exists(CurrentProgram)) throw new InvalidOperationException("当前程序已移动，请从新位置重新打开 WTM。");
            if (old == null && ReadRows("").Any(r => LaunchPath(r) is { } path && CurrentPath(path)))
                throw new InvalidOperationException("清风里已有当前程序的启动短语，请刷新。");
            var target = new Row
            {
                ["code"] = code, ["text"] = LaunchText(CurrentProgram), ["enabled"] = true,
                ["weight"] = old?["weight"] ?? 1000L, ["position"] = old?["position"] ?? 0L
            };
            if (old != null && SamePhrase(old, target)) CheckOriginal(old);
            else
            {
                CheckWriteSize(old, target);
                WriteChange(old, target);
            }
        }
        _launchTargets.Clear();
        return true;
    });
}
