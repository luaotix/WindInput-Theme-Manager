using System;
using System.Collections.Generic;
using System.IO;
using Wtm.Sqlite;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>
/// Owns one library session. Desktop requests run on the backend queue.
/// Headless plan commands use their own session and must not recover the window's trial.
/// </summary>
public sealed class Manager : IDisposable
{
    public const string Repository = "luaotix/WindInput-Theme-Manager";
    public const int SearchLimitDefault = 5;
    public const int MaxSearchLimit = 30;

    public static readonly string[] MainNav = ["all", "openRoom", "allPhotos", "fav", "mine", "local", "shelf", "themePhrases", "themePlans", "openDictionary"];
    public static readonly string[] SearchScopes = ["themes", "photos", "room"];
    public static readonly string[] UiThemes = ["nord", "nord-dark", "green", "cartridge", "observatory"];

    public static readonly Dictionary<string, string> ProjectLinks = new(StringComparer.Ordinal)
    {
        ["github"] = "",
        ["releases"] = "/releases",
        ["latest"] = "/releases/latest",
        ["guide"] = "/blob/main/docs/guide.md",
        ["issues"] = "/issues",
        ["license"] = "/blob/main/LICENSE"
    };

    public static readonly Dictionary<string, string> DefaultShortcuts = new(StringComparer.Ordinal)
    {
        ["search"] = "Ctrl+F",
        ["refresh"] = "F5",
        ["rename"] = "F2",
        ["room"] = "Ctrl+T",
        ["settings"] = "Ctrl+,",
        ["useTheme"] = "Ctrl+R",
        ["favorite"] = "Ctrl+D",
        ["group"] = "Ctrl+G",
        ["preview"] = "Ctrl+P",
        ["random"] = "Ctrl+J",
        ["togglePane"] = "Ctrl+B",
        ["toggleTags"] = "Ctrl+L",
        ["clearTags"] = "F4",
        ["allPhotos"] = "Ctrl+I"
    };

    public static readonly string[] ReservedKeys =
    [
        "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Y", "Ctrl+Z",
        "Ctrl+Shift+Z", "Ctrl+Shift+V", "Alt+F4", "Ctrl+W"
    ];

    public static Func<string, Row> ReleaseFetcher { get; set; } = LatestRelease;
    public static Row LatestRelease(string current) => ReleaseCheck.Fetch(current);

    private readonly bool _headless;
    private readonly ManagerRequests _requests;
    internal string? ProgramFile { get; }
    public string Profile { get; }
    public bool ExistingProfile { get; }
    public Row LocalConfig { get; }
    public Dictionary<string, string> Aliases { get; }
    public SqliteDb Db { get; }

    internal LibrarySettings Preferences { get; }
    internal LibraryMedia Media { get; }
    internal ThemeLibrary Library { get; }
    internal LibraryGroups Groups { get; }
    public ThemeActions Batch { get; }
    public BackupStorage Storage { get; }
    public PhraseService Phrase { get; }
    public ThemePlans Plans { get; }
    public TrialRoom Room { get; }
    public PreviewCache Previews { get; }

    // Always read the active session. Saving settings or rescanning can replace these objects.
    public WindClient Wind => Preferences.Wind;
    public bool Creator => Preferences.Creator;
    public string ProjectRoot => Preferences.ProjectRoot;
    public string Author => Preferences.Author;
    public Row Font => Preferences.Font;
    public Workspace Layout => Preferences.Layout;
    internal ThemeIndex Themes => Library.Themes;
    public Dictionary<string, Row> Items => Themes.Export();
    public string? Current => Library.Current;
    public string Error => Library.Error;
    internal MarketCatalog Market => Library.Market;
    internal MutationGuard Mutations { get; }
    internal bool HasTrialOrRecovery => Mutations.HasTrialOrRecovery;

    public Manager(string profile, bool existingProfile, WindClient wind, bool headless = false, string? programFile = null)
        : this(profile, existingProfile, wind, headless, programFile, false) { }

    public Manager(string profile, bool existingProfile, WindClient wind, bool headless, string? programFile,
        bool readOnlyProfile)
    {
        if (programFile != null)
        {
            if (!PathUtil.IsAbsolute(programFile)) throw new ArgumentException("请指定 WTM 主程序的完整路径。");
            ProgramFile = Path.GetFullPath(programFile);
        }
        _headless = headless;
        Profile = PathUtil.FullPath(profile);
        ExistingProfile = existingProfile;
        LocalConfig = MachineConfig.Load(Profile);
        Aliases = MachineConfig.GetAliases(LocalConfig);

        Db = WtmData.OpenLibrary(Profile, ExistingProfile, readOnlyProfile);
        try
        {
            Preferences = new LibrarySettings(Profile, Db, LocalConfig, wind);
            Media = new LibraryMedia(this);
            Library = new ThemeLibrary(this);
            Groups = new LibraryGroups(this);
            Mutations = new MutationGuard(this);
            Batch = new ThemeActions(this);
            Storage = new BackupStorage(Profile);
            var previewLimit = Json.AsLong(GetPref("previewLimitMB"));
            Previews = new PreviewCache(Profile, (previewLimit is >= 1 and <= int.MaxValue
                ? previewLimit.Value : PreviewCache.DefaultLimitMB) * PreviewCache.MB);
            Phrase = new PhraseService(this);
            Plans = new ThemePlans(this);
            Room = new TrialRoom(this);
            _requests = new ManagerRequests(this);
        }
        catch
        {
            Db.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        try
        {
            if (!_headless || Room.Original != null) Room.Close();
        }
        catch { /* The next foreground session will retry the persisted journal. */ }
        finally { Room.ReleaseLease(); }
        Previews.Dispose();
        Media.Dispose();
        Db.Dispose();
    }

    public static Row TypographyDefaults() => new(StringComparer.Ordinal)
    {
        ["ui"] = "",
        ["size"] = 14,
        ["axes"] = new Row(StringComparer.Ordinal),
        ["candidate"] = "",
        ["points"] = 28,
        ["weight"] = 0
    };

    public object? GetPref(string key, object? fallback = null) => Preferences.GetPref(key, fallback);
    public void PutPref(string key, object? value) => Preferences.PutPref(key, value);

    public bool IsInstalled(string? key) => Library.IsInstalled(key);

    public string WorkspacePath() => Preferences.WorkspacePath();
    public string Opener() => Preferences.Opener();

    public void SetWorkspaceForTest(Workspace layout, string projectRoot) =>
        Preferences.SetWorkspaceForTest(layout, projectRoot);

    public Row Settings() => Preferences.Snapshot(Plans, Previews);

    internal Row Configure(Row args)
    {
        var limit = Preferences.Save(args, Plans, Previews);
        var state = RecoverTrialAndRefreshLibrary();
        if (limit == PreviewCache.LimitResult.KeptPrevious) state["previewLimitUnchanged"] = true;
        if (limit == PreviewCache.LimitResult.TrimPending) state["previewTrimPending"] = true;
        return state;
    }

    internal List<string> OrderedMemberIds(long gid) => Groups.OrderedMemberIds(gid);
    public Row SaveMarket(MarketCatalog catalog) => Library.SaveMarket(catalog);
    public Row RecoverTrialAndRefreshLibrary() => Library.RecoverTrialAndRefreshLibrary();
    public Row BuildLibrarySnapshot() => Library.BuildLibrarySnapshot();
    internal void RecordSwitch(string key, string previous, bool manual) => Library.RecordSwitch(key, previous, manual);

    internal Row RefreshFromPage(string? redraw, bool incremental)
    {
        var snapshot = Library.RecoverTrialAndRefreshLibrary(incremental && redraw == null);
        if (HasTrialOrRecovery) return snapshot;
        if (redraw != null && Themes.ContainsKey(redraw) && !Media.InvalidatePreviews(redraw))
            snapshot["cacheWarning"] = true;
        if (!_headless) Storage.Maintain();
        return snapshot;
    }

    public object? Request(string op, Row args) => Request(op, args, binaryGallery: false);

    public object? Request(string op, Row args, bool binaryGallery) =>
        _requests.Dispatch(op, args, binaryGallery);

    public Dictionary<string, string>? GetAlbumFiles(string? key) => Media.GetAlbumFiles(key);

    public static string FriendlyError(Exception ex)
    {
        var msg = ex.Message;
        if (string.IsNullOrWhiteSpace(msg)) return "操作未完成，请刷新后重试。";
        return msg.Length > 500 ? msg.Substring(0, 500) : msg;
    }
}
