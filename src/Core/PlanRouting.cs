using System;
using System.Collections.Generic;
using System.Linq;

namespace Wtm.Core;

// One mutable path graph per simulation or real draw. Do not share its progress across calls.
internal sealed class PlanRouting
{
    // A branch belongs to one path. Its probability, candidates and status
    // are private even when two branches lead to the same saved plan.
    internal sealed class Branch(ThemePlan node, PlanRule? rule = null)
    {
        internal ThemePlan Node { get; } = node;
        internal string Token => rule?.Token ?? "";
        internal int Number => rule?.Number ?? 0;
        internal readonly List<Branch> Children = new();
        internal PlanSelection? Selection;
        internal string Status = "";
        internal double Chance;
        internal string[] Prior = [];
        internal string? Held;
        internal HashSet<string> Seen = new();
        internal Dictionary<string, double> Weights = new();
    }

    private readonly PlanReferences _references;
    private readonly PlanSources _sources;
    private readonly Dictionary<string, ThemePlan> _saved = new();
    private readonly ThemeCatalogSnapshot _catalog;
    private readonly DateTime _at;
    private readonly DrawData _data;
    private long _now;
    private string _current;
    internal readonly Branch Root;
    internal readonly List<Branch[]> Paths = new();
    internal readonly HashSet<ThemePlan> Changed = new();

    internal PlanRouting(PlanReferences references, PlanSources sources, ThemePlan plan,
        ThemeCatalogSnapshot catalog, DateTimeOffset instant, bool simulation)
    {
        _references = references;
        _sources = sources;
        _catalog = catalog;
        _current = catalog.Current ?? "";
        _at = instant.DateTime;
        _now = instant.ToUnixTimeMilliseconds();
        Root = new Branch(plan);
        Build(new[] { Root });
        var settings = Paths.Select(path => path.Last().Node.Source.Settings).ToArray();
        _data = sources.ReadDraw(Keys(), catalog, settings);
        if (simulation) _data.ShiftForPreview(_now);
    }

    internal List<string> Keys() => Paths.SelectMany(path => path.Last().Selection!.Keys)
        .Distinct(StringComparer.Ordinal).ToList();

    // Only visit the active time slot here. CheckBindings already examined
    // every slot. A shared reference keeps one round across paths and draws.
    private void Build(Branch[] path)
    {
        var parent = path.Last();
        var plan = parent.Node;
        if (path.Length >= 3) throw new InvalidOperationException("方案路径超过三层。");
        IEnumerable<PlanRule> choices = plan.Kind == PlanKind.Calendar ? new[] { plan.Match(_at) } : plan.Rules;
        foreach (var rule in choices)
        {
            if (rule.Empty) continue;
            if (rule.ReferenceId == null || !_saved.TryGetValue(rule.ReferenceId, out var target))
            {
                target = _references.BoundTarget(rule, plan);
                if (rule.ReferenceId != null) _saved[rule.ReferenceId] = target;
            }
            var child = new Branch(target, rule);
            parent.Children.Add(child);
            var next = path.Append(child).ToArray();
            if (target.IsComposite) Build(next);
            else
            {
                child.Selection = new PlanSelection(target, _sources.Pool(target.Source, _catalog), _at, plan, rule, routed: true);
                Paths.Add(next);
            }
        }
    }

    private bool EvaluateSource(Branch branch, PlanSelection selection)
    {
        var keys = selection.Keys;
        var previous = selection.Previous;
        branch.Held = selection.Held(previous);
        branch.Weights = new();
        if (branch.Held != null)
        {
            if (branch.Held != _current) branch.Weights[branch.Held] = 1;
            else branch.Status = "本期主题正在使用";
        }
        else if (!keys.Any(key => key != _current))
            branch.Status = keys.Count == 0 ? "暂无匹配" : "仅有当前主题";
        else if (branch.Node.Order == PlanOrder.Cycle)
        {
            branch.Weights[selection.NextCycle(previous, _current)] = 1;
        }
        else
        {
            branch.Seen = selection.StartDraw();
            branch.Weights = PlanDraw.NextWeights(keys, _current, branch.Seen, branch.Node.Source.Settings,
                _data, _now, null, out _);
        }
        return branch.Weights.Count > 0;
    }

    // Allocate probability among available targets before choosing a theme.
    // Sources of 3 and 30 themes get the same chance of being selected.
    private bool Evaluate(Branch branch)
    {
        branch.Chance = 0;
        branch.Status = "";
        if (branch.Selection is { } source) return EvaluateSource(branch, source);
        var available = branch.Children.Where(Evaluate).ToList();
        if (available.Count == 0)
        {
            branch.Status = branch.Children.Count == 0 ? "未命中时段" : "没有可切换的目标";
            return false;
        }
        var progress = branch.Node.Progress;
        if (branch.Node.Order == PlanOrder.Cycle)
        {
            int last = branch.Children.FindIndex(child => child.Token == progress.LastTarget);
            var next = branch.Children.Skip(last + 1).Concat(branch.Children.Take(last + 1)).First(available.Contains);
            foreach (var child in available)
                if (child != next) child.Status = "等待轮换";
            available = new() { next };
        }
        else if (branch.Node.Order == PlanOrder.Round)
        {
            branch.Prior = progress.UsedTargets;
            if (available.All(child => branch.Prior.Contains(child.Token))) branch.Prior = [];
            foreach (var child in available)
                if (branch.Prior.Contains(child.Token)) child.Status = "本轮已用";
            available.RemoveAll(child => child.Status != "");
        }
        foreach (var child in available) child.Chance = 1d / available.Count;
        return true;
    }

    internal bool Evaluate() => Evaluate(Root);
    internal static double Odds(Branch[] path) => path.Skip(1).Aggregate(1d, (value, branch) => value * branch.Chance);

    internal static string[] Names(Branch[] path) => path.Select((branch, i) =>
        (i > 0 && path[i - 1].Node.Kind == PlanKind.Calendar
            ? (branch.Number == 0 ? "备用" : "条件 " + branch.Number) + " · " : "") + branch.Node.Name).ToArray();

    internal (Branch[] path, string key) Draw(Random random)
    {
        var path = new List<Branch> { Root };
        var branch = Root;
        while (branch.Node.IsComposite)
        {
            var choices = branch.Children.Where(child => child.Chance > 0).ToArray();
            var child = choices[random.Next(choices.Length)];
            var parent = branch.Node;
            if (parent.Order == PlanOrder.Cycle)
            {
                parent.Progress.SetLastTarget(child.Token);
                Changed.Add(parent);
            }
            else if (parent.Order == PlanOrder.Round)
            {
                parent.Progress.SetUsedTargets(branch.Prior.Append(child.Token));
                Changed.Add(parent);
            }
            path.Add(child);
            branch = child;
        }
        string key = PlanDraw.Pick(branch.Weights, random);
        if (branch.Held == null) branch.Selection!.Advance(key, branch.Seen, Changed);
        _data.RecordUse(key, _now++);
        _current = key;
        return (path.ToArray(), key);
    }
}
