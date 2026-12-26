using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// Parsed once per source. A 100-step preview reuses the same factors and
// computes the eligible themes again at every step.
internal sealed class DrawSettings(Row? settings)
{
    internal bool AvoidSeries { get; } = Json.GetBool(settings, "avoid") == true;
    internal bool BalanceSeries { get; } = Json.GetBool(settings, "balance") == true;
    internal bool Automatic { get; } = Json.GetString(settings, "cooldown") == "auto";
    internal long? Cooldown { get; } = Json.GetLong(settings, "cooldown");
    internal string? Preference { get; } = Json.GetString(settings, "prefer");
    internal double? Favorite { get; } = Json.GetDouble(settings, "favorite");
    internal double? Fresh { get; } = Json.GetDouble(settings, "fresh");
    internal long Days { get; } = Json.GetLong(settings, "days") ?? 0;

    internal bool NeedsHistory => Automatic || Cooldown != null || Preference != null;
    internal bool Weighted => Favorite != null || Fresh != null || Preference != null || settings?.ContainsKey("weights") == true;

    private Dictionary<string, double>? _weights;
    internal Dictionary<string, double> Weights => _weights ??= ReadWeights();

    private Dictionary<string, double> ReadWeights()
    {
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        if (settings != null && settings.TryGetValue("weights", out var entries))
            foreach (var item in Json.AsArray(entries) ?? [])
            {
                var entry = Json.AsDict(item);
                weights.Add(Json.GetString(entry, "key") ?? "", Json.GetDouble(entry, "factor")!.Value);
            }
        return weights;
    }
}

// Snapshot for a single draw or simulation. Only a simulation moves this clock
// and records artificial uses. A real switch updates the library after success.
internal sealed class DrawData
{
    internal Dictionary<string, string> Series { get; init; } = new(StringComparer.Ordinal);
    internal Dictionary<string, long> Installed { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, (long seen, long uses)> History { get; init; } = new(StringComparer.Ordinal);
    internal HashSet<string> Favorites { get; init; } = new(StringComparer.Ordinal);

    internal static DrawData Read(Manager library, List<string> keys, ThemeCatalogSnapshot catalog, params DrawSettings[] sources)
    {
        var data = new DrawData();
        bool needDates = sources.Any(s => s.Fresh != null);
        var pool = new HashSet<string>(keys, StringComparer.Ordinal);
        foreach (var row in catalog.Items)
        {
            var id = row.Id;
            if (!pool.Contains(id) && id != catalog.Current) continue;
            data.Series[id] = row.Series.Trim();
            if (!needDates || row.Builtin) continue;
            try
            {
                var folder = WindClient.InstalledPath(catalog.UserThemesDir, id);
                data.Installed[id] = new DateTimeOffset(Directory.GetCreationTimeUtc(folder)).ToUnixTimeMilliseconds();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { /* Unknown installation time receives no boost. */ }
        }
        if (sources.Any(s => s.NeedsHistory))
            foreach (var r in library.Db.Query("SELECT theme,seen,uses FROM recent"))
                data.History[(string)r[0]!] = (Convert.ToInt64(r[1]), Convert.ToInt64(r[2]));
        if (sources.Any(s => s.Favorite != null))
            data.Favorites.UnionWith(library.Db.Query("SELECT theme FROM favorites").Select(r => (string)r[0]!));
        return data;
    }

    internal void ShiftForPreview(long now)
    {
        long shift = Math.Max(DateTimeOffset.Now.ToUnixTimeMilliseconds(),
            History.Values.Select(h => h.seen + 1).DefaultIfEmpty().Max()) - now;
        if (shift <= 0) return;
        foreach (var key in History.Keys.ToArray())
        {
            var entry = History[key];
            History[key] = (entry.seen - shift, entry.uses);
        }
        foreach (var key in Installed.Keys.ToArray()) Installed[key] -= shift;
    }

    internal void RecordUse(string key, long time)
    {
        History.TryGetValue(key, out var prior);
        History[key] = (time, prior.uses + 1);
    }
}
