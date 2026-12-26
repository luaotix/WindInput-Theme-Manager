using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Wtm.Core;

// A manual export is user-owned. Only the two dated layouts below are maintained by WTM.
internal sealed record ThemeBackupPolicy
{
    internal static readonly ThemeBackupPolicy Manual = new(category: null);
    internal static readonly ThemeBackupPolicy Uninstalled = new("Uninstalled");
    internal static readonly ThemeBackupPolicy Overwritten = new("Overwritten");
    internal const int RetentionDays = 30;

    internal string? Category { get; }
    internal bool Managed => Category != null;

    private ThemeBackupPolicy(string? category) => Category = category;

    internal string NewFolder(string profile) =>
        Path.Combine(profile, "Backups", Category ?? throw new InvalidOperationException("请选择备份目录。"),
            BackupStorage.NewStamp());

    internal static bool IsManaged(string category) =>
        category == Uninstalled.Category || category == Overwritten.Category;

    private static readonly Regex SafeVerRegex = new(@"[^0-9a-zA-Z.+_-]", RegexOptions.Compiled);

    internal static string ExportStem(string name, string version)
    {
        var stem = name + (version.Length > 0 ? "-v" + SafeVerRegex.Replace(version, "_") : "");
        // A market display name need not be a legal Windows file name. Derive
        // the fallback from the package itself so cleanup can verify it later.
        if (stem.Length <= 230)
        {
            try { return PathUtil.SafePart(stem); }
            catch (ArgumentException) { }
        }
        return "wtm-" + PathUtil.Sha256Hex(Json.Serialize(new[] { name, version }));
    }

    internal static bool MatchesExportName(string path, string packageName, string version)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var stem = ExportStem(packageName, version);
        return name == stem || (name.StartsWith(stem, StringComparison.Ordinal) &&
            Regex.IsMatch(name.Substring(stem.Length), @"\A \([0-9]+\)\z"));
    }
}
