using System;
using System.Collections.Generic;
using System.Linq;

namespace Wtm.Core;

// Only installed metadata participates in a plan. Freeze the tags as well as the
// collection: a client can reuse its rows, and the authoring view can overlay a project.
internal sealed record ThemeCatalogSnapshot
{
    internal IReadOnlyList<ThemeItem> Items { get; }
    internal string? Current { get; private init; }
    internal string UserThemesDir { get; }

    internal ThemeCatalogSnapshot(IEnumerable<ThemeItem> items, string? current, string userThemesDir)
    {
        Items = Array.AsReadOnly(items.Select(t => new ThemeItem(t.Id)
        {
            Title = t.Title, Series = t.Series, Author = t.Author, Installed = t.Installed,
            Builtin = t.Builtin, Tags = Array.AsReadOnly(t.Tags.ToArray())
        }).ToArray());
        Current = current;
        UserThemesDir = userThemesDir;
    }

    internal ThemeCatalogSnapshot WithCurrent(string? current) =>
        Current == current ? this : this with { Current = current };

    internal static ThemeCatalogSnapshot Read(WindClient wind, out ThemeScan scan, bool executing = false)
    {
        scan = wind.ReadThemes(planOnly: true);
        if (string.IsNullOrEmpty(scan.Current))
            throw new InvalidOperationException(executing ? "清风未连接。" : "清风未连接，无法更新试算。");
        return new(scan.Items, scan.Current, scan.UserThemesDir ?? wind.UserThemesDir);
    }
}
