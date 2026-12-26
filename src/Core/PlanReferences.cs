using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.ThemePlan;

namespace Wtm.Core;

internal sealed class PlanReferences(PlanRepository repository, PlanSources sources)
{
    internal PlanNormalization Drafts { get; } = new(sources);

    internal ThemePlan BoundTarget(PlanRule rule, ThemePlan owner)
    {
        if (rule.Direct is { } direct) return Drafts.Direct(direct.Document);
        if (rule.ReferenceId is not { } id || !ThemePlans.IsPlanId(id) || id == owner.Id)
            throw new ArgumentException("请选择普通方案、组合方案或主题来源。");
        if (Json.AsDict(Field(owner.Document, "lost")) is { } lost && lost.ContainsKey(id))
            throw new InvalidOperationException($"方案「{Text(lost, id)}」已删除，请重新选择。");
        var target = repository.LoadPlan(id);
        RequireGroup(target.Source);
        return target;
    }

    private void RequireGroup(PlanSource source)
    {
        if (source.Scope == "group") sources.ReadFolders().Require(long.Parse(source.Value));
    }

    internal static List<ThemePlan> Parents(List<ThemePlan> existing, string id)
    {
        var direct = existing.Where(p => p.IsComposite && p.References.Contains(id)).ToList();
        var ids = direct.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var indirect = existing.Where(p => p.IsComposite && !ids.Contains(p.Id) && p.References.Any(ids.Contains));
        return direct.Concat(indirect).ToList();
    }

    internal void CheckBindings(Row plan) => CheckBindings(new ThemePlan(plan));

    // Validate every destination, even an inactive condition or fallback.
    internal void CheckBindings(ThemePlan plan)
    {
        void Visit(ThemePlan node, int depth, bool timed, HashSet<string> path)
        {
            if (!node.IsComposite)
            {
                RequireGroup(node.Source);
                if (node.Source.Scope == "mine" && !sources.HasAuthor)
                    throw new InvalidOperationException("请先在制作模式的工作区设置制作者名字。");
                return;
            }
            if (!path.Add(node.Id)) throw new InvalidOperationException("不能循环引用方案。");
            if (depth >= 3) throw new InvalidOperationException("最多三层，第三层只能选择普通方案或主题来源。");
            bool calendar = node.Kind == PlanKind.Calendar;
            if (timed && calendar) throw new InvalidOperationException("同一路径只能按时间选择一次。");
            var issues = new List<string>();
            foreach (var rule in node.Destinations)
            {
                if (rule.IsFallback && rule.Empty) continue;
                try
                {
                    var target = BoundTarget(rule, node);
                    if (target.IsComposite && calendar && rule.Period != null)
                        throw new ArgumentException("周期只能设在直接选主题的目标上。");
                    Visit(target, depth + 1, timed || calendar, new HashSet<string>(path));
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    issues.Add(rule.Label(node.Kind) + " · " + ex.Message);
                }
            }
            if (issues.Count > 0) throw new InvalidOperationException(string.Join("；", issues));
        }
        Visit(plan, 1, false, new());
    }

    // Saving an intermediate node must not create a fourth level upstream.
    internal static void CheckIncoming(ThemePlan plan, List<ThemePlan> existing)
    {
        if (!plan.IsComposite || plan.Id == "") return;
        var parents = Parents(existing, plan.Id);
        if (parents.Count == 0) return;
        var children = plan.References.ToHashSet(StringComparer.Ordinal);
        if (existing.Any(p => p.IsComposite && children.Contains(p.Id)))
            throw new InvalidOperationException("此方案已被引用，继续嵌套将超过三层。请直接选主题来源或普通方案。");
        if (plan.Kind == PlanKind.Calendar && parents.Any(p => p.Kind == PlanKind.Calendar))
            throw new InvalidOperationException("上级已按时间选择，同一路径只能按时间选择一次。");
    }

    internal static IEnumerable<ThemePlan> Sources(ThemePlan plan) => plan.IsComposite
        ? plan.Destinations.Select(rule => rule.Direct).OfType<ThemePlan>() : new[] { plan };

    internal static HashSet<string> RestrictedPlans(List<ThemePlan> plans, Dictionary<string, string> available)
    {
        var ids = plans.Where(p => Sources(p).Any(t => !available.ContainsKey(t.Source.Scope)))
            .Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0) return ids;
        // Up to two reference edges. Parents can sort ahead of their children.
        for (int level = 0; level < 2; level++)
            foreach (var parent in plans.Where(p => p.IsComposite))
                if (parent.References.Any(ids.Contains)) ids.Add(parent.Id);
        return ids;
    }

    private void CheckSourceChanges(ThemePlan plan, ThemePlan? prior, List<ThemePlan> existing)
    {
        if (sources.AllSourcesAvailable) return;
        var available = sources.AvailableSources();
        var restricted = RestrictedPlans(existing, available);
        IEnumerable<string> RestrictedChoices(ThemePlan entry)
        {
            foreach (var direct in Sources(entry))
                if (!available.ContainsKey(direct.Source.Scope)) yield return direct.Source.Scope;
            if (!entry.IsComposite) yield break;
            foreach (var rule in entry.Destinations)
                if (rule.ReferenceId is { } id && restricted.Contains(id)) yield return id;
        }

        // Reordering an existing choice is allowed, adding another copy is not.
        var kept = prior == null ? new List<string>() : RestrictedChoices(prior).ToList();
        foreach (var choice in RestrictedChoices(plan))
            if (!kept.Remove(choice)) throw new InvalidOperationException("此来源仅在制作模式下可选。也可以改用「主题作者」。");
    }

    internal void RestoreProgress(ThemePlan plan, ThemePlan prior, bool preview)
    {
        if (plan.IsComposite)
        {
            if (preview) plan.Progress.PreviewFrom(prior);
            plan.Progress.RetainSources(plan, prior);
            if (!preview) plan.Progress.RetainChoices(plan, prior, rule => BoundTarget(rule, plan));
        }
        else if (plan.Order == PlanOrder.Round && prior.Kind == PlanKind.Source && prior.Order == PlanOrder.Round)
            plan.Progress.SetRound(prior.Progress.Seen);
    }

    // Headless previews validate the same references, mode and optimistic revision
    // as a write. Save repeats these checks inside the immediate transaction.
    internal ThemePlan PrepareForSave(Row input)
    {
        var plan = Drafts.Normalize(input);
        if (plan.IsComposite) CheckBindings(plan);
        var existing = repository.All();
        if (existing.Any(p => p.Id != plan.Id && string.Equals(p.Name, plan.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("已有同名主题方案。");
        RequireGroup(plan.Source);
        var prior = repository.CheckIdentity(plan, Text(input, "revision"), existing);
        if (prior != null && Json.GetBool(input, "reset") != true) RestoreProgress(plan, prior, preview: false);
        CheckIncoming(plan, existing);
        CheckSourceChanges(plan, prior, existing);
        return plan;
    }

    // The caller rechecks these revisions inside the group deletion transaction.
    internal List<Row> GroupImpact(long gid)
    {
        var folders = sources.ReadFolders();
        var ancestors = new HashSet<long>();
        for (var parent = folders.Require(gid).Parent; parent.HasValue; parent = folders.Require(parent).Parent)
            ancestors.Add(parent.Value);
        int Impact(PlanSource source)
        {
            if (source.Scope != "group" || !long.TryParse(source.Value, out var group)) return 0;
            if (group == gid) return 2;
            return ancestors.Contains(group) && source.Recursive ? 1 : 0;
        }
        var plans = repository.All();
        var byId = plans.ToDictionary(p => p.Id);
        var result = new List<Row>();
        foreach (var plan in plans)
        {
            int severity = 0;
            var details = new List<string>();
            void Visit(ThemePlan node, string path, int depth)
            {
                if (!node.IsComposite)
                {
                    int level = Impact(node.Source);
                    severity = Math.Max(severity, level);
                    if (level > 0 && path != "") details.Add(path);
                    return;
                }
                if (depth >= 3) return;
                foreach (var rule in node.Destinations)
                {
                    string place = path + rule.Label(node.Kind);
                    if (rule.Direct is { } direct) Visit(direct, place, depth + 1);
                    if (rule.ReferenceId is { } id && byId.TryGetValue(id, out var linked))
                        Visit(linked, place + " 经「" + linked.Name + "」", depth + 1);
                }
            }
            Visit(plan, "", 1);
            if (severity == 0) continue;
            result.Add(new Row
            {
                ["name"] = plan.Name,
                ["via"] = string.Join("、", details),
                ["broken"] = severity == 2,
                ["token"] = plan.Id + ":" + plan.Revision + ":" + severity
            });
        }
        return result;
    }

    internal void CheckRemoval(long gid, List<string> confirmed)
    {
        var expected = GroupImpact(gid).Select(r => Text(r, "token"));
        if (!new HashSet<string>(confirmed, StringComparer.Ordinal).SetEquals(expected))
            throw new InvalidOperationException("方案引用已变化，请重新核对后再删除分组。");
    }
}
