using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>
/// Owns the current scan, selection and market. Building a snapshot never scans or recovers a trial.
/// </summary>
internal sealed class ThemeLibrary
{
    private readonly Manager _session;
    private MarketCatalog? _market;
    private string? _libraryErrorCode;
    private LibraryScanCache.Entries? _lastScan;

    internal ThemeLibrary(Manager session) => _session = session;

    internal ThemeIndex Themes { get; private set; } = new(Array.Empty<ThemeItem>());
    internal string? Current { get; private set; }

    // The page explicitly refreshes the choices visible in its editor. A standalone
    // preview and a real execution read their own catalogs and never publish them here.
    private ThemeCatalogSnapshot _installedCatalog = new([], null, "");
    private ThemeCatalogSnapshot? _planPage;
    internal ThemeCatalogSnapshot PlanCatalog => _planPage ?? _installedCatalog.WithCurrent(Current);
    internal void ShowPlanCatalog(ThemeCatalogSnapshot snapshot) => _planPage = snapshot;

    internal string Error { get; private set; } = "";
    internal MarketCatalog Market => _market ??= MarketCatalog.Load(_session.Db);

    internal bool IsInstalled(string? key)
    {
        if (string.IsNullOrEmpty(key) || !Themes.TryGetValue(key!, out var item)) return false;
        return item.Installed != false;
    }

    // Only the foreground library may recover a trial. Its notice belongs to this response.
    internal Row RecoverTrialAndRefreshLibrary(bool incremental = false)
    {
        string notice = "";
        if (_session.HasTrialOrRecovery)
        {
            try
            {
                notice = _session.Room.Close();
                if (notice.Length == 0) notice = "已恢复上次试打前的清风设置。";
            }
            catch (Exception ex)
            {
                Current = null;
                _libraryErrorCode = "trialRecoveryPending";
                Error = $"试打设置尚未恢复，请连接清风后刷新重试。{ex.Message}";
                return BuildLibrarySnapshot();
            }
        }

        ReloadThemeLibrary(incremental);
        var snapshot = BuildLibrarySnapshot();
        snapshot["notice"] = notice;
        return snapshot;
    }

    private void ReloadThemeLibrary(bool incremental)
    {
        var cache = new LibraryScanCache(incremental ? _lastScan : null);
        _libraryErrorCode = null;
        ThemeScan scan;
        try
        {
            scan = _session.Wind.ReadThemes(cache: cache);
            var current = scan.Current;
            Error = "";
            _session.Db.RunInTransaction(() =>
            {
                if (_session.GetPref("trial") != null)
                {
                    Current = current;
                }
                else
                {
                    RecordSelection(current);
                }
            }, immediate: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            Current = null;
            Error = ex.Message;
            scan = new([], "");
        }

        _installedCatalog = new ThemeCatalogSnapshot(scan.Items, Current, scan.UserThemesDir ?? _session.Wind.UserThemesDir);
        _planPage = null;
        _session.Media.Invalidate();
        var stages = _session.Creator ? new StageRules(_session.GetPref("stageRules", Array.Empty<object>())) : null;
        var layout = _session.Creator && !string.IsNullOrEmpty(_session.WorkspacePath()) && _session.Wind.Pipe == WindClient.PipePath
            ? _session.Layout : null;
        Themes = scan.Index(_session.Wind, _session.Author, stages, layout, cache);
        _lastScan = cache.Next;
        if (scan.UserThemesDir != null) _session.Wind.UserThemesDir = scan.UserThemesDir;
    }

    private void RecordSelection(string key, string? previous = null)
    {
        if (key != _session.GetPref("last") as string)
        {
            _session.PutPref("previous", previous);
            _session.PutPref("last", key);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _session.Db.Execute("""
                INSERT INTO recent VALUES(?,?,1)
                ON CONFLICT(theme) DO UPDATE SET seen=excluded.seen,uses=uses+1
                """, key, nowMs);
        }
        Current = key;
    }

    internal void RecordSwitch(string key, string previous, bool manual)
    {
        RecordSelection(key, previous);
        if (manual) _session.PutPref("lastManualSwitch", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    internal Row ApplyFromPane(string? key, Row args)
    {
        if (Json.GetString(args, "intent") != "pane")
            throw new InvalidOperationException("WTM 仅允许通过详情面板的使用按钮切换主题。");
        return _session.Mutations.Run(() => Apply(key ?? "", Json.GetString(args, "expected") ?? ""));
    }

    private Row Apply(string key, string expected)
    {
        if (string.IsNullOrEmpty(Current) || expected != Current || !IsInstalled(key))
            throw new InvalidOperationException("请先刷新，确认清风在线且目标主题仍已安装。");
        var old = _session.Wind.Switch(key, expected);
        _session.Db.RunInTransaction(() => RecordSwitch(key, old, true));
        return BuildLibrarySnapshot();
    }

    internal Row SaveMarket(MarketCatalog catalog)
    {
        catalog.Save(_session.Db);
        _market = catalog;
        return MatchMarket(_session.GetPref("unpublishedFrom") as string ?? LibrarySettings.DefaultUnpublishedFrom);
    }

    private Row MatchMarket(string minimum) =>
        Market.Match(Themes.Values, _session.Creator ? StageRules.Numeric(minimum) : null);

    internal Row BuildLibrarySnapshot()
    {
        var groups = _session.Groups.Snapshot();
        var favs = _session.Db.Query("SELECT theme FROM favorites").Select(r => r[0]?.ToString() ?? "").ToList();
        var recent = new Row(StringComparer.Ordinal);
        foreach (var r in _session.Db.Query("SELECT theme, seen, uses FROM recent"))
            recent[r[0]?.ToString() ?? ""] = new[] { Convert.ToInt64(r[1]), Convert.ToInt64(r[2]) };

        var settings = _session.Settings();
        var view = _session.GetPref("namesOnly") is true ? "names" : (_session.GetPref("view") as string ?? "compact");
        return new Row(StringComparer.Ordinal)
        {
            ["settings"] = settings,
            ["market"] = MatchMarket((string)settings["unpublishedFrom"]!),
            ["items"] = Themes.View(),
            ["current"] = Current,
            ["error"] = Error,
            ["errorCode"] = _libraryErrorCode,
            ["notice"] = "",
            ["view"] = view,
            ["groups"] = groups,
            ["favorites"] = favs,
            ["recent"] = recent
        };
    }
}
