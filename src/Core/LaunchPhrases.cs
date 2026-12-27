using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.PhraseCommands;
using static Wtm.Core.PhraseStore;

namespace Wtm.Core;

internal sealed class LaunchPhrases(MutationGuard mutations, PhraseStore store, PlanPaths paths)
{
    private readonly Dictionary<string, (string Library, Row? Original)> _launchTargets = new(StringComparer.Ordinal);
    private readonly HashSet<string> _choices = new(StringComparer.Ordinal);

    internal Row Summary(Row row, string path, string library = "", bool enabled = true) => new()
    {
        ["code"] = Value(row, "code"), ["enabled"] = Json.GetBool(row, "enabled") == true,
        ["current"] = paths.IsCurrent(path), ["library"] = library, ["libraryEnabled"] = enabled
    };

    private IEnumerable<(Row Library, Row Phrase, string Path)> Find(IEnumerable<Row> libraries)
    {
        foreach (var (library, row) in store.ReadAll(libraries))
            if (LaunchPath(row) is { } path) yield return (library, row, path);
    }

    internal static int Priority(Row item) => (item["current"] is true ? 3 : 0)
        + (item["enabled"] is true ? (item["libraryEnabled"] is true ? 2 : 1) : 0);

    internal Row List()
    {
        _launchTargets.Clear();
        _choices.Clear();
        var libraries = store.Libraries();
        foreach (var library in libraries)
            if (Json.GetBool(library,"broken") != true) _choices.Add(Value(library,"name"));
        var items = new List<Row>();
        foreach (var (library, row, path) in Find(libraries))
        {
            var name = Value(library,"name");
            var item = Summary(row, path, name, library["enabled"] is true);
            var id = OperationToken.Create();
            item["id"] = id;
            item["program"] = path;
            items.Add(item);
            _launchTargets.Add(id, (name, row));
        }
        // Keep other installations available. A moved copy can be rebound
        // explicitly, or a separate copy added under a different code.
        var add = items.Any(x => x["current"] is true) ? null : OperationToken.Create();
        if (add != null) _launchTargets.Add(add, ("", null));
        return new Row
        {
            ["program"] = paths.CurrentProgram, ["add"] = add, ["libraries"] = libraries,
            ["items"] = items.OrderByDescending(Priority).ToList()
        };
    }

    internal bool Change(string id, string action, string code, string? library) => mutations.Run(() =>
    {
        if (!_launchTargets.TryGetValue(id, out var selected))
            throw new InvalidOperationException("启动短语已变化，请刷新后再操作。");
        var (source, old) = selected;
        var destination = action == "remove" ? source : library ?? source;
        var libraries = store.Libraries();
        bool Available(string name) => _choices.Contains(name) && libraries.Any(x =>
            Value(x, "name") == name && Json.GetBool(x,"broken") != true);
        if (!Available(source) || !Available(destination))
            throw new InvalidOperationException("短语词库已变化或无法使用，请刷新后再操作。");
        if (action == "remove" && old != null)
        {
            store.WriteChange(old, null, source: source);
        }
        else
        {
            var expected = old == null ? "add" : paths.IsCurrent(LaunchPath(old)!) ? "save" : "rebind";
            if (action != expected) throw new ArgumentException("请先核对要修改的启动短语和程序位置。");
            code = code.Trim();
            ValidateCode(code);
            paths.CheckProgram();
            if (old == null && Find(libraries).Any(x => paths.IsCurrent(x.Path)))
                throw new InvalidOperationException("清风里已有当前程序的启动短语，请刷新。");
            var target = new Row
            {
                ["code"] = code, ["text"] = LaunchText(paths.CurrentProgram), ["enabled"] = true,
                ["weight"] = old?["weight"] ?? 1000L, ["position"] = old?["position"] ?? 0L
            };
            if (old != null && source == destination && SamePhrase(old, target)) store.CheckOriginal(old, source);
            else
            {
                CheckWriteSize(source == destination ? old : null, target, destination);
                store.WriteChange(old, target, source: source, destination: destination);
            }
        }
        _launchTargets.Clear();
        return true;
    });
}
