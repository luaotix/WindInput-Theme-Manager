using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.PhraseCommands;
using static Wtm.Core.PhraseStore;

namespace Wtm.Core;

internal sealed class LaunchPhrases(MutationGuard mutations, PhraseStore store, PlanPaths paths)
{
    private readonly Dictionary<string, Row?> _launchTargets = new(StringComparer.Ordinal);

    internal Row Summary(Row row, string path) => new()
    {
        ["code"] = Value(row, "code"), ["enabled"] = Json.GetBool(row, "enabled") == true,
        ["current"] = paths.IsCurrent(path)
    };

    internal Row List()
    {
        _launchTargets.Clear();
        var items = new List<Row>();
        foreach (var row in store.ReadRows(""))
        {
            if (LaunchPath(row) is not { } path) continue;
            var item = Summary(row, path);
            var id = OperationToken.Create();
            item["id"] = id;
            item["program"] = path;
            items.Add(item);
            _launchTargets.Add(id, row);
        }
        // Keep other installations available. A moved copy can be rebound
        // explicitly, or a separate copy added under a different code.
        var add = items.Any(x => x["current"] is true) ? null : OperationToken.Create();
        if (add != null) _launchTargets.Add(add, null);
        return new Row
        {
            ["program"] = paths.CurrentProgram, ["add"] = add,
            ["items"] = items.OrderByDescending(x => x["current"] is true)
                .ThenByDescending(x => x["enabled"] is true).ToList()
        };
    }

    internal bool Change(string id, string action, string code) => mutations.Run(() =>
    {
        if (!_launchTargets.TryGetValue(id, out var old))
            throw new InvalidOperationException("启动短语已变化，请刷新后再操作。");
        if (action == "remove" && old != null)
        {
            store.WriteChange(old, null);
        }
        else
        {
            var expected = old == null ? "add" : paths.IsCurrent(LaunchPath(old)!) ? "save" : "rebind";
            if (action != expected) throw new ArgumentException("请先核对要修改的启动短语和程序位置。");
            code = code.Trim();
            ValidateCode(code);
            paths.CheckProgram();
            if (old == null && store.ReadRows("").Any(r => LaunchPath(r) is { } path && paths.IsCurrent(path)))
                throw new InvalidOperationException("清风里已有当前程序的启动短语，请刷新。");
            var target = new Row
            {
                ["code"] = code, ["text"] = LaunchText(paths.CurrentProgram), ["enabled"] = true,
                ["weight"] = old?["weight"] ?? 1000L, ["position"] = old?["position"] ?? 0L
            };
            if (old != null && SamePhrase(old, target)) store.CheckOriginal(old);
            else
            {
                CheckWriteSize(old, target);
                store.WriteChange(old, target);
            }
        }
        _launchTargets.Clear();
        return true;
    });
}
