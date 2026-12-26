using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public enum SwitchSource { Page, Phrase, Extension }

// Public session entry points. Catalogs belong to the library page or to one call.
// No preview, log or progress state is shared between calculations.
public sealed class ThemePlans
{
    internal const string IdPattern = "[0-9a-f]{8}";
    private readonly Manager _lib;
    private readonly PlanRepository _repository;
    private readonly PlanSources _sources;
    private readonly PlanReferences _references;
    private readonly PlanPreview _preview;
    private readonly PlanExecution _execution;
    private readonly PlanApi _api;
    internal PlanActivityLog Activity { get; }

    internal ThemePlans(Manager lib)
    {
        _lib = lib;
        _repository = new(lib);
        _sources = new(lib);
        _references = new(_repository, _sources);
        _preview = new(_repository, _references, _sources);
        Activity = new(lib, _repository);
        _execution = new(lib, _repository, _references, _sources, Activity);
        _api = new(lib, _repository, _sources, _references, _preview);
    }

    public static bool IsPlanId(string? id) => id != null && Regex.IsMatch(id, @"\A" + IdPattern + @"\z");
    internal Row Load(string id) => _repository.Load(id);
    internal HashSet<string> LocalIds() => _repository.LocalIds();
    internal Dictionary<string, string> AvailableSources() => _sources.AvailableSources();
    internal List<Row> GroupImpact(long gid) => _references.GroupImpact(gid);
    internal void CheckRemoval(long gid, List<string> confirmed) => _references.CheckRemoval(gid, confirmed);
    internal void CheckBindings(Row plan) => _references.CheckBindings(plan);

    internal Row RefreshSnapshot()
    {
        var catalog = ThemeCatalogSnapshot.Read(_lib.Wind, out var scan);
        var plans = List(catalog);
        _lib.Library.ShowPlanCatalog(catalog);
        return new Row { ["items"] = scan.Rows(planOnly: true), ["current"] = catalog.Current, ["plans"] = plans };
    }

    public List<Row> List() => List(_lib.Library.PlanCatalog);

    private List<Row> List(ThemeCatalogSnapshot catalog)
    {
        var now = DateTime.Now;
        var plans = _repository.All();
        var unavailable = PlanReferences.RestrictedPlans(plans, AvailableSources());
        var compositeIds = plans.Where(p => p.IsComposite).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var views = new List<Row>(plans.Count);
        foreach (var plan in plans)
        {
            var view = PlanPreviewRows.Page(_preview.Describe(plan, now, catalog));
            view["referencedBy"] = PlanReferences.Parents(plans, plan.Id).Select(parent => new Row
            {
                ["id"] = parent.Id,
                ["name"] = parent.Name,
                ["revision"] = parent.Revision,
                ["indirect"] = !parent.References.Contains(plan.Id)
            }).ToArray();
            if (plan.IsComposite)
            {
                view["depth"] = plan.References.Any(compositeIds.Contains) ? 3 : 2;
                view["restricted"] = unavailable.Contains(plan.Id);
            }
            views.Add(view);
        }
        return views;
    }

    public Row Preview(Row input)
    {
        var catalog = Json.GetBool(input, "useSnapshot") == true
            ? _lib.Library.PlanCatalog : ThemeCatalogSnapshot.Read(_lib.Wind, out _);
        return PlanPreviewRows.Page(_preview.Calculate(input, catalog));
    }

    public Row Save(Row input) => SaveCore(input, false);
    internal Row SaveFromCli(Row input) => SaveCore(input, true);

    private Row SaveCore(Row input, bool checkTrial) => SwitchGate.Enter(() => _lib.Db.RunInTransaction(() =>
    {
        if (checkTrial) _lib.Mutations.Check();
        var plan = _references.PrepareForSave(input);
        _repository.StoreEdit(plan);
        return PlanPreviewRows.Page(_preview.Describe(plan, DateTime.Now, _lib.Library.PlanCatalog));
    }, immediate: true));

    public bool Delete(string id, string revision, List<string>? confirmed = null) => SwitchGate.Enter(() =>
    {
        _repository.CheckDeletion(id, revision, confirmed);
        if (_lib.Phrase.HasPlanLink(id)) throw new InvalidOperationException("请先删除此方案的关联短语。");
        _repository.Delete(id, revision, confirmed);
        return true;
    });

    public string Execute(string id, SwitchSource source) => ExecuteAt(id, source, DateTimeOffset.Now);

    public string ExecutePhrase(string id, Action<string> reportFailure) =>
        ExecuteAt(id, SwitchSource.Phrase, DateTimeOffset.Now, reportFailure);

    internal object ExecuteFromPage(string id)
    {
        try { return Execute(id, SwitchSource.Page); }
        catch (SwitchGate.Skipped skip) { return new Row { ["skipped"] = skip.Message }; }
    }

    internal string ExecuteAt(string id, SwitchSource source, DateTimeOffset trigger, Action<string>? reportFailure = null) =>
        _execution.ExecuteAt(id, source, trigger, reportFailure);

    internal object CliPlans() => _api.CliPlans();
    internal Row CliGet(string id) => _api.CliGet(id);
    internal object CliLibrary(string scope, string value, bool recursive, bool details) =>
        _api.CliLibrary(scope, value, recursive, details);
    internal Row CliPreview(Row draft, string at, int count, bool details) =>
        _api.CliPreview(draft, at, count, details);
}
