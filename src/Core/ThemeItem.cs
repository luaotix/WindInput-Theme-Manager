using System;
using System.Collections.Generic;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// An installed copy and the author's project can have different versions, tags and terms.
internal sealed record ThemeItem(string Id)
{
    internal string Label { get; init; } = "";
    internal string MarketName { get; init; } = "";
    internal string Title { get; init; } = "";
    internal string Series { get; init; } = "";
    internal string Author { get; init; } = "";
    internal string Version { get; init; } = "";
    internal bool Builtin { get; init; }
    internal bool Mine { get; init; }
    internal string Stage { get; init; } = "";
    internal long Bytes { get; init; }
    internal string Description { get; init; } = "";
    internal Row? Terms { get; init; }
    internal IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    internal string Background { get; init; } = "";
    internal long Updated { get; init; }
    internal long TomlCreated { get; init; }
    internal IReadOnlyList<string> Spelling { get; init; } = Array.Empty<string>();
    internal string Revision { get; init; } = "";

    // Older clients omit the installed flag when supplying an installed-only list.
    internal bool? Installed { get; init; }
    internal ProjectInfo? Project { get; init; }

    internal bool IsMine(string author)
    {
        var wanted = author.Trim();
        if (wanted.Length == 0 || Builtin) return false;
        var actual = Author.Trim();
        int split = Id.IndexOf('·');
        if (actual.Length == 0 && split > 0) actual = Id.Substring(0, split).Trim();
        return string.Equals(actual, wanted, StringComparison.OrdinalIgnoreCase);
    }

    internal ThemeItem Identify(string author, StageRules? stages)
    {
        bool mine = IsMine(author);
        return this with
        {
            Mine = mine,
            Stage = Builtin ? "builtin" : !mine ? "other" : stages?.Match(Version) ?? "mine"
        };
    }
}

internal sealed record ProjectPackage(string Version, string Path);

internal sealed record ProjectInfo(string Path, string Version)
{
    // A package without a TOML source has no editable flag, even in the archive.
    internal bool? Editable { get; init; }
    internal bool Shelved { get; init; }
    internal bool PackageOnly { get; init; }
    internal long TomlCreated { get; init; }
    internal long TomlModified { get; init; }
    internal string Description { get; init; } = "";
    internal string Tags { get; init; } = "";
    internal Row? Terms { get; init; }
    internal Row? PackageMeta { get; init; }
    internal IReadOnlyList<ProjectPackage> Packages { get; init; } = Array.Empty<ProjectPackage>();

    internal bool IsSource => Path.Length != 0 && !Shelved && !PackageOnly;

    // The archive folder remains the album root. A package-only work is
    // scanned and rendered from its selected file, even inside that folder.
    internal string PreviewPath(Workspace layout)
    {
        if (Shelved && !Editable.HasValue)
        {
            foreach (var package in Packages)
                if (package.Version == Version) return layout.Resolve(package.Path, "archive");
            throw new InvalidOperationException("找不到归档主题包，请刷新主题库。");
        }
        return layout.Resolve(Path, "projects", "archive", "packages");
    }
}
