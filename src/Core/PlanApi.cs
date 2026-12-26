using System;
using System.Collections.Generic;
using System.Linq;
using static Wtm.Core.ThemePlan;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// CLI-specific parsing has already passed PlanDraft. Nested previews reuse the
// same catalog as the outer request even if another client changes meanwhile.
internal sealed class PlanApi(Manager library, PlanRepository repository, PlanSources sourceReader,
    PlanReferences references, PlanPreview previews)
{
    internal object CliPlans() => repository.All().Select(p =>
    {
        var summary = new Row { ["id"] = p.Id, ["name"] = p.Name, ["mode"] = p.Mode };
        if (p.IsComposite)
        {
            summary["rules"] = p.Rules.Length;
            if (p.Kind == PlanKind.Combination) summary["pick"] = Text(p.Document, "pick");
        }
        else
        {
            summary["scope"] = p.Source.Scope;
            if (p.Source.Value != "") summary["value"] = p.Source.Value;
        }
        return summary;
    }).ToArray();

    // Export only editable state. Preserve period slots and the revision token,
    // never expose internal round/history fields as part of a replacement draft.
    internal Row CliGet(string id)
    {
        var stored = repository.LoadPlan(id);
        var plan = stored.Document;
        static void Compact(Row source)
        {
            if (Text(source, "value") == "") source.Remove("value");
            if (Json.GetBool(source, "recursive") != true) source.Remove("recursive");
            if (Strings(source, "tags").Length == 0) source.Remove("tags");
            if (Field(source, "draw") == null) source.Remove("draw");
        }
        foreach (var field in new[] { "seen", "rounds", "holds", "lost", "lastTarget", "usedTargets", "cursors" }) plan.Remove(field);
        if (!stored.IsComposite) Compact(plan);
        else
        {
            foreach (var rule in ThemePlan.ReadRules(plan))
            {
                rule.Remove("allDay");
                if (Text(rule, "days") == "1234567") rule.Remove("days");
                foreach (var key in new[] { "from", "to", "start", "end" }) if (Text(rule, key) == "") rule.Remove(key);
                if (Field(rule, "period") == null) rule.Remove("period");
            }
            if (Field(plan, "fallback") is "" or null) plan.Remove("fallback");
            if (Field(plan, "fallbackPeriod") == null) plan.Remove("fallbackPeriod");
            foreach (var source in PlanReferences.Sources(stored))
            {
                var target = source.Document;
                target.Remove("id");
                target.Remove("name");
                Compact(target);
            }
        }
        return plan;
    }

    internal object CliLibrary(string scope, string value, bool recursive, bool details)
    {
        var sources = sourceReader.AvailableSources();
        if (scope != "" && !sources.ContainsKey(scope)) throw new ArgumentException("请用 library 查看当前可用来源。");
        var catalog = ThemeCatalogSnapshot.Read(library.Wind, out _);
        List<string> Select(string kind, string arg = "", bool tree = false) =>
            sourceReader.Pool(references.Drafts.Normalize(new() { ["name"] = "library", ["mode"] = "cycle", ["scope"] = kind, ["value"] = arg, ["recursive"] = tree }).Source, catalog);
        Dictionary<string, int> Counts(Func<ThemeItem, string> field) => catalog.Items.Select(t => field(t).Trim()).Where(s => s != "")
            .GroupBy(s => s, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count());
        if (scope == "")
        {
            var groups = sourceReader.ReadFolders().Walk().Select(g =>
            {
                string id = g["id"]!.ToString()!;
                return new object?[] { id, g["name"], g["parent"]?.ToString(), Select("group", id).Count, Select("group", id, true).Count };
            }).ToArray();
            return new
            {
                current = catalog.Current,
                installed = catalog.Items.Count,
                scopes = sources.Keys,
                mine = sources.ContainsKey("mine") && sourceReader.HasAuthor ? (int?)Select("mine").Count : null,
                favorites = Select("fav").Count,
                groups,
                authors = Counts(t => t.Author),
                series = Counts(t => t.Series)
            };
        }
        var ids = Select(scope, value, recursive);
        if (!details) return ids;
        var themes = catalog.Items.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var recent = library.Db.Query("SELECT theme,seen,uses FROM recent").ToDictionary(x => (string)x[0]!, StringComparer.Ordinal);
        var favorites = Select("fav").ToHashSet(StringComparer.Ordinal);
        return ids.Select(id =>
        {
            var t = themes[id];
            var item = new Row { ["id"] = id };
            if (t.Title != "" && t.Title != id) item["title"] = t.Title;
            if (t.Author != "" && t.Author != id) item["author"] = t.Author;
            if (t.Series != "" && t.Series != id) item["series"] = t.Series;
            if (t.Tags.Count > 0) item["tags"] = t.Tags.ToList();
            if (favorites.Contains(id)) item["favorite"] = true;
            if (recent.TryGetValue(id, out var r)) { item["lastUsedMs"] = r[1]; item["uses"] = r[2]; }
            return item;
        }).ToArray();
    }

    internal Row CliPreview(Row draft, string at, int count, bool details)
    {
        var plan = references.PrepareForSave(draft);
        if (at != "" && !plan.IsComposite) throw new ArgumentException("--at 仅用于组合方案。");
        var catalog = ThemeCatalogSnapshot.Read(library.Wind, out _);
        var preview = previews.Calculate(new Row(draft) { ["previewAt"] = at, ["includeChances"] = true, ["drawCount"] = count }, catalog);
        foreach (var error in new[] { preview.Error, preview.Broken, preview.TargetWarning, preview.DrawError })
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        var warnings = new List<Row>();
        var result = PlanPreviewRows.Cli(preview, warnings, details);
        var series = catalog.Items.ToDictionary(t => t.Id, t => t.Series.Trim(), StringComparer.Ordinal);
        void CheckPool(ThemePlan target, string path, List<string> pool)
        {
            if (pool.Count == 0) warnings.Add(new() { ["field"] = path + "scope", ["issue"] = "empty_pool" });
            var draw = target.Source.Draw;
            if (draw == null) return;
            foreach (var issue in DrawPreview.Advice(target, pool, series).Issues)
                warnings.Add(PlanPreviewRows.Issue(issue, path));
            var missing = target.Source.Settings.Weights.Keys.Except(pool).ToArray();
            if (missing.Length != 0) warnings.Add(new() { ["field"] = path + "draw.weights", ["issue"] = "outside_pool", ["keys"] = missing });
        }
        if (!plan.IsComposite) CheckPool(plan, "", preview.Keys.ToList());
        else
        {
            var sizes = new List<int>();
            foreach (var rule in plan.Destinations)
            {
                if (rule.Empty) continue;
                var target = references.BoundTarget(rule, plan);
                string path = rule.IsFallback ? "fallback." : $"rules[{rule.Number - 1}].target.";
                if (target.IsComposite)
                {
                    var nested = previews.Calculate(new Row(target.Document) { ["previewAt"] = at, ["includeChances"] = false, ["drawCount"] = 0 }, catalog);
                    sizes.Add(nested.Keys.Count);
                    if (sizes.Last() == 0) warnings.Add(new() { ["field"] = path.TrimEnd('.'), ["issue"] = "empty_pool" });
                }
                else
                {
                    var pool = sourceReader.Pool(target.Source, catalog);
                    CheckPool(target, path, pool);
                    sizes.Add(pool.Count);
                }
            }
            result["pools"] = sizes;
            if (plan.Kind != PlanKind.Calendar) return result;
            foreach (var notice in preview.Coverage!.Notices)
            {
                int n = notice.Number;
                warnings.Add(new() { ["field"] = n == 0 ? "fallback" : $"rules[{n - 1}]", ["issue"] = "coverage", ["message"] = notice.Message });
            }
        }
        return result;
    }
}
