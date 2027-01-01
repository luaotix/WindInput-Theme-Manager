using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

internal sealed record ThemeScan(List<ThemeItem> Items, string Current, List<Row>? ClientRows = null, string? UserThemesDir = null)
{
    // An override may forward base.Scan().Items after adding its own fields.
    // Carry the directory with that list, outside the rows serialized for callers.
    private sealed class ScannedRows(ThemeScan scan, bool planOnly)
        : List<Row>(scan.Items.Select(item => ThemeRows.Item(item, planOnly)))
    {
        internal string? UserThemesDir { get; } = scan.UserThemesDir;
    }

    internal List<Row> Rows(bool planOnly) => ClientRows ?? new ScannedRows(this, planOnly);

    internal static ThemeScan FromClient(List<Row> rows, string current, string fallbackDirectory) =>
        new(rows.Select(ThemeRows.Read).ToList(), current, rows,
            (rows as ScannedRows)?.UserThemesDir ?? fallbackDirectory);

    internal ThemeIndex Index(WindClient wind, string author, StageRules? stages, Workspace? layout, LibraryScanCache? cache = null)
    {
        if (layout != null)
        {
            var merged = Works.MergeProjects(Items, wind, author, layout, stages, cache);
            return ClientRows == null ? new ThemeIndex(merged) : ThemeIndex.FromRows(ThemeRows.Merge(ClientRows, merged));
        }
        if (ClientRows != null)
        {
            if (stages != null) Works.Identify(ClientRows, author, stages);
            return ThemeIndex.FromRows(ClientRows);
        }
        return new ThemeIndex(stages == null ? Items : Items.Select(t => t.Identify(author, stages)));
    }
}

// Compatibility boundary for WebView, public Wtm.Core methods and custom WindClient scans.
// TOML metadata and licence fields retain their original value types.
internal static class ThemeRows
{
    private static string Text(Row row, string key) => Json.GetString(row, key) ?? "";
    private static Row? Table(Row row, string key) => row.TryGetValue(key, out var value) ? Json.AsDict(value) : null;
    private static IReadOnlyList<string> Strings(Row row, string key) =>
        row.TryGetValue(key, out var value) && Json.AsArray(value) is { } list
            ? Array.AsReadOnly(list.OfType<string>().ToArray()) : Array.Empty<string>();

    internal static ThemeItem Read(Row row) => new(Text(row, "id"))
    {
        Label = Text(row, "label"),
        MarketName = Json.GetString(row, "marketName") ?? Text(row, "label"),
        Title = Text(row, "title"),
        Series = Text(row, "series"),
        Author = Text(row, "author"),
        Version = Text(row, "version"),
        Builtin = Json.GetBool(row, "builtin") == true,
        Mine = Json.GetBool(row, "mine") == true,
        Stage = Text(row, "stage"),
        Bytes = Json.GetLong(row, "bytes") ?? 0,
        Description = Text(row, "description"),
        Terms = Table(row, "terms"),
        Tags = Strings(row, "tags"),
        Background = Text(row, "bg"),
        Updated = Json.GetLong(row, "updated") ?? 0,
        TomlCreated = Json.GetLong(row, "tomlCreated") ?? 0,
        Spelling = Strings(row, "spelling"),
        Revision = Text(row, "revision"),
        Installed = Json.GetBool(row, "installed"),
        Project = Table(row, "project") is { } project ? ReadProject(project) : null
    };

    internal static ProjectInfo ReadProject(Row row)
    {
        var packages = row.TryGetValue("packages", out var value) ? Json.AsArray(value) : null;
        return new(Text(row, "path"), Text(row, "version"))
        {
            Editable = Json.GetBool(row, "editable"),
            Shelved = Json.GetBool(row, "shelved") == true,
            PackageOnly = Json.GetBool(row, "packageOnly") == true,
            TomlCreated = Json.GetLong(row, "tomlCreated") ?? 0,
            TomlModified = Json.GetLong(row, "tomlModified") ?? 0,
            Description = Text(row, "description"),
            Tags = Text(row, "tags"),
            Terms = Table(row, "terms"),
            PackageMeta = Table(row, "meta"),
            Packages = (packages ?? []).OfType<Row>()
                .Select(p => new ProjectPackage(Text(p, "version"), Text(p, "path"))).ToArray()
        };
    }

    internal static Row Project(ProjectInfo project, bool includePackages = true)
    {
        var row = new Row(StringComparer.Ordinal);
        if (project.Editable.HasValue)
        {
            row["path"] = project.Path;
            row["editable"] = project.Editable.Value;
            row["tomlCreated"] = project.TomlCreated;
            row["tomlModified"] = project.TomlModified;
            row["shelved"] = project.Shelved;
            row["version"] = project.Version;
            row["description"] = project.Description;
            row["terms"] = project.Terms;
            row["tags"] = project.Tags;
        }
        else
        {
            row[project.Shelved ? "shelved" : "packageOnly"] = true;
            row["path"] = project.Path;
            row["version"] = project.Version;
            row["meta"] = project.PackageMeta;
        }
        if (includePackages) row["packages"] = project.Packages
            .Select(p => new Row(StringComparer.Ordinal) { ["version"] = p.Version, ["path"] = p.Path }).ToList();
        return row;
    }

    internal static Row Describe(ThemeItem item, bool planOnly)
    {
        if (planOnly) return new()
        {
            ["id"] = item.Id, ["title"] = item.Title, ["builtin"] = item.Builtin,
            ["author"] = item.Author, ["series"] = item.Series, ["tags"] = item.Tags.ToList()
        };
        return new(StringComparer.Ordinal)
        {
            ["id"] = item.Id, ["label"] = item.Label, ["marketName"] = item.MarketName,
            ["title"] = item.Title, ["series"] = item.Series, ["mine"] = item.Mine,
            ["author"] = item.Author, ["version"] = item.Version, ["stage"] = item.Stage,
            ["bytes"] = item.Bytes, ["builtin"] = item.Builtin, ["description"] = item.Description,
            ["terms"] = item.Terms, ["tags"] = item.Tags.ToList(), ["bg"] = item.Background,
            ["updated"] = item.Updated, ["tomlCreated"] = item.TomlCreated,
            ["spelling"] = item.Spelling.ToList(), ["revision"] = item.Revision
        };
    }

    internal static List<Row> Merge(List<Row> items, List<ThemeItem> merged)
    {
        // Keep any caller-supplied fields and the sparse shape of the public API.
        return merged.Select((item, index) =>
        {
            if (index >= items.Count) return ThemeRows.Item(item);
            var row = new Row(items[index], StringComparer.Ordinal)
            {
                ["installed"] = true,
                ["project"] = item.Project == null ? null : ThemeRows.Project(item.Project)
            };
            if (item.Project?.Editable == true)
            {
                row["description"] = item.Description;
                row["tags"] = item.Tags.ToList();
            }
            row["mine"] = item.Mine;
            row["stage"] = item.Stage;
            return row;
        }).ToList();
    }

    internal static Row Item(ThemeItem item, bool planOnly = false)
    {
        var row = Describe(item, planOnly);
        row["installed"] = item.Installed;
        row["project"] = item.Project == null ? null : Project(item.Project);
        return row;
    }
}
