using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.ThemePlan;

namespace Wtm.Core;

// The v1 document stays intact on progress writes. Only explicit edits issue a new revision.
internal sealed class PlanRepository(Manager library)
{
    private const string Prefix = "themePlan.v1.";

    private static string Key(string id) => ThemePlans.IsPlanId(id) ? Prefix + id :
        throw new ArgumentException("无效的主题方案编号。");
    internal Row Load(string id) => Find(id) ??
        throw new InvalidOperationException("主题方案已不存在，请刷新。");
    internal HashSet<string> LocalIds() => new(library.Db.Query("SELECT key FROM prefs WHERE key LIKE ?", Prefix + "%")
        .Select(r => ((string)r[0]!).Substring(Prefix.Length)), StringComparer.Ordinal);

    internal ThemePlan LoadPlan(string id) => new(Load(id));
    internal void Store(ThemePlan plan) => library.PutPref(Key(plan.Id), plan.Document);

    internal List<ThemePlan> All() => library.Db.Query("SELECT value FROM prefs WHERE key LIKE ? ORDER BY key", Prefix + "%")
        .Select(r => new ThemePlan(Json.AsDict(Json.Deserialize((string)r[0]!)) ??
            throw new InvalidOperationException("主题方案格式无效。")))
        .OrderBy(plan => plan.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    internal Row? Find(string id) => Json.AsDict(library.GetPref(Key(id)));

    // Save calls this inside its immediate transaction. The CLI also validates a
    // draft without writing, but a subsequent save must repeat the same checks.
    internal ThemePlan? CheckIdentity(ThemePlan plan, string revision, List<ThemePlan> existing)
    {
        if (plan.Id.Length == 0)
        {
            // Reserve missing targets too, so a new plan cannot inherit a broken reference.
            var reserved = LocalIds();
            reserved.UnionWith(existing.Where(p => p.IsComposite).SelectMany(p => p.References));
            string id;
            do { id = Guid.NewGuid().ToString("N").Substring(0, 8); } while (reserved.Contains(id));
            plan.Document["id"] = id;
            return null;
        }

        var prior = LoadPlan(plan.Id);
        if (prior.IsComposite != plan.IsComposite) throw new ArgumentException("请新建另一种类型的方案。");
        if (prior.Revision != revision) throw new InvalidOperationException("方案已在其他窗口修改，请刷新。");
        return prior;
    }

    internal void StoreEdit(ThemePlan plan)
    {
        plan.Document["revision"] = Guid.NewGuid().ToString("N");
        Store(plan);
    }

    internal (ThemePlan Target, List<ThemePlan> Parents) CheckDeletion(string id, string revision, List<string>? confirmed)
    {
        var target = LoadPlan(id);
        if (target.Revision != revision) throw new InvalidOperationException("方案已修改，请刷新。");
        var parents = PlanReferences.Parents(All(), id);
        var expected = parents.Select(p => p.Id + ":" + p.Revision);
        if (!new HashSet<string>(confirmed ?? [], StringComparer.Ordinal).SetEquals(expected))
            throw new InvalidOperationException("引用关系已变化，请刷新后核对受影响的组合方案再删除。");
        return (target, parents);
    }

    internal void Delete(string id, string revision, List<string>? confirmed)
    {
        library.Db.RunInTransaction(() =>
        {
            // The phrase query may take time. Check parent revisions again at the write boundary.
            var (target, parents) = CheckDeletion(id, revision, confirmed);
            foreach (var parent in parents.Where(p => p.References.Contains(id)))
            {
                var lost = Json.AsDict(Field(parent.Document, "lost")) ?? new Row();
                lost[id] = target.Name;
                parent.Document["lost"] = lost;
                StoreEdit(parent);
            }
            library.Db.Execute("DELETE FROM prefs WHERE key=?", Key(id));
        }, immediate: true);
    }
}
