using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>
/// Desktop operation names, trial rules and conversion between wire payloads and library calls.
/// </summary>
internal sealed class ManagerRequests
{
    private readonly Manager _session;
    private readonly ProjectRequests _projects;

    internal ManagerRequests(Manager session)
    {
        _session = session;
        _projects = new ProjectRequests(session);
    }

    internal object? Dispatch(string op, Row args, bool binaryGallery)
    {
        var key = Json.GetString(args, "key");
        var settings = _session.Preferences;
        var media = _session.Media;
        var groups = _session.Groups;

        // These requests also work during a trial, including a pending recovery.
        switch (op)
        {
            case "refresh": return _session.RefreshFromPage(Json.GetString(args, "redraw"), Json.GetBool(args, "incremental") == true);
            case "shutdown" or "roomExit":
                var notice = _session.Room.Close();
                return op == "roomExit" ? notice : true;
            case "roomOpen":
                return _session.Room.Start();
            case "roomFocus" or "roomUpdate" or "roomReset" or "roomSync" or "roomRetry":
                return _session.Room.Operate(op, args);
            case "roomPaper": return settings.SavePaper(args);
            case "searchHistory" or "removeSearchTerm":
                return settings.SearchHistory(Json.GetString(args, "scope"), Json.GetString(args, "term"), remove: op == "removeSearchTerm");
            case "addMembers":
                return groups.AddMembers(Json.GetStringList(args, "keys"), Json.GetLong(args, "gid"),
                    Json.GetString(args, "name") ?? "", Json.GetLong(args, "parent"));
            case "native": return media.NativePreview(key, args);
            case "preview": return media.GalleryPreview(key ?? "", args, binaryGallery);
            case "album": return media.Album(key);
            case "fonts":
                return Json.GetBool(args, "includeSaved") == true ? Typography.EditorInventory(_session.Font) : Typography.Inventory(refresh: true);
        }

        if (_session.HasTrialOrRecovery)
            throw new InvalidOperationException("请先退出试打室或刷新以恢复试打设置。");
        if (!_session.Creator && op is "inspectThemeConfig" or "compare" or "project" or "folder"
            or "record" or "recordLinks" or "recordFolder" or "addImages" or "keepImage"
            or "photoIndex" or "favoritePhoto" or "recyclePhoto" or "dragPhoto" or "photoFolder")
            throw new InvalidOperationException("请先启用制作模式。");

        var plans = _session.Plans;
        var phrase = _session.Phrase;
        string Text(string field) => Json.GetString(args, field) ?? "";
        List<string>? OptionalList(string field) =>
            args.TryGetValue(field, out var value) && value != null ? Json.GetStringList(args, field) : null;

        return op switch
        {
            "settings" => _session.Configure(args),
            "navigation" => settings.SaveNavigation(args),
            "sidebar" => settings.SaveSidebar(args),
            "phraseWidth" or "paneWidth" => settings.SaveWidth(op, args),
            "tagFiltersExpanded" or "paneFactsExpanded" or "paneFilesExpanded" or "phraseExpanded" => settings.SaveExpanded(op, args),
            "view" => settings.SaveView(args),
            "configTab" => settings.SaveConfigTab(args),
            "openDictionary" => DictionaryDirectory(),
            "detectDirectories" => Workspace.Detect(Text("root"), _session.Layout),
            "aboutLink" => OpenAboutLink(key),

            "previewStorage" => _session.Previews.Usage(),
            "clearPreviews" => ClearPreviews(args),
            "resetPreview" => ResetPreview(key),
            "backupStorage" => _session.Storage.Overview(),
            "openBackupFolder" => LaunchFolder(_session.Storage.Folder(key ?? "")),
            "clearBackups" => _session.Storage.Clear(Text("token")),

            "apply" => _session.Library.ApplyFromPane(key, args),
            "trial" or "inspect" or "import" =>
                throw new InvalidOperationException("WTM 已停用此旧版操作，请使用试打室或导入主题。"),
            "prepareThemeBatch" => _session.Batch.Prepare(Text("action"), OptionalList("keys"), OptionalList("files"), Json.GetString(args, "folder")),
            "executeBatchItem" => _session.Batch.ExecuteItem(Text("token"), Json.GetBool(args, "overwrite") == true),
            "discardBatchItems" => DiscardBatch(args),

            "sortGroup" => groups.SortGroup(Json.GetLong(args, "gid") ?? -1, Text("sort"), OptionalList("order")),
            "groupFolded" => groups.SetFolded(args),
            "groupImpact" => plans.GroupImpact(Json.GetLong(args, "gid") ?? -1),
            "favorite" or "member" or "create" or "rename" or "remove" or "moveGroup" or "orderGroups" or "groupIcon" => groups.Edit(op, args),

            "listThemePlans" => plans.List(),
            "planSnapshot" => plans.RefreshSnapshot(),
            "planActivity" => plans.Activity.Page(args),
            "activityStorage" => plans.Activity.Storage(),
            "previewPlan" => plans.Preview(args),
            "savePlan" => plans.Save(args),
            "deletePlan" => plans.Delete(Text("id"), Text("revision"), Json.GetStringList(args, "confirmed")),
            "executePlan" => plans.ExecuteFromPage(Text("id")),

            "themeCounts" => phrase.ReadPhraseCounts(),
            "phraseLibraries" => phrase.Libraries(),
            "launchPhrases" => phrase.LaunchPhrases(),
            "changeLaunchPhrase" => phrase.ChangeLaunchPhrase(Text("id"), Text("action"), Text("code"), Json.GetString(args, "library")),
            "planLinks" => PlanLinks(),
            "repairPlanPaths" => phrase.RepairPlanPaths(Json.GetStringList(args, "ids")),
            "linkPlan" => phrase.LinkPlan(Text("id"), Text("code"), Text("revision"), Json.GetString(args, "name"), Text("library")),
            "themePhrases" => ThemePhrases(),
            "previewNewPhrase" or "previewPhraseEdit" => PreviewPhrase(op == "previewNewPhrase" ? null : Text("id"), args),
            "savePhraseEdit" => phrase.SaveEdit(Text("token")),
            "deleteThemePhrase" => phrase.Delete(Text("id")),
            "preparePhrase" => PreparePhrase(args),
            "importPhrase" => phrase.CommitGroupImport(Text("token"), Json.GetBool(args, "remember") == true),

            "openLicense" => _projects.OpenLicense(key, args),
            "readThemeConfig" => _projects.ReadConfig(key, args),
            "inspectThemeConfig" => ThemeConfig.Inspect(Text("text")),
            "saveThemeConfig" => _projects.SaveConfig(key, args),
            "packageTarget" => _projects.PackageTarget(key),
            "projectMeta" => _projects.ReadMetadata(key),
            "saveProjectMeta" => _projects.SaveMetadata(key, args),
            "sourceIndex" => _projects.SourceIndex(),
            "compare" => _projects.Compare(key),
            "project" => LaunchFolder(_projects.ProjectFolder(key)),

            "photoIndex" => media.BuildPhotoIndex(key, Json.GetBool(args, "reload") == true),
            "favoritePhoto" or "recyclePhoto" => media.ManagePhoto(op, args),
            "dragPhoto" => media.PhotoFile(args, drag: true),
            "photoFolder" => LaunchFolder(Path.GetDirectoryName(media.PhotoFile(args, drag: false))!),
            "folder" => LaunchFolder(media.AlbumFolder(key, Text("name"))),
            "record" or "recordLinks" => media.ReadRecord(key, args, links: op == "recordLinks"),
            "recordFolder" => LaunchFolder(media.RecordFolder(args)),
            "addImages" or "keepImage" => media.SaveImages(op, key, args),

            _ => throw new ArgumentException("不支持的操作")
        };
    }

    private string DictionaryDirectory()
    {
        if (_session.GetPref("dictionaryEnabled") is not true) throw new InvalidOperationException("请先在常规设置中启用词库管理。");
        return Path.Combine(_session.Profile, "WDM");
    }

    private int ClearPreviews(Row args)
    {
        if (Json.GetBool(args, "confirmed") != true) throw new ArgumentException("请确认清理预览缓存。");
        return _session.Media.ClearPreviews();
    }

    private int ResetPreview(string? key)
    {
        if (key == null || !_session.Themes.ContainsKey(key)) throw new ArgumentException("无效的主题。");
        return _session.Media.InvalidatePreviews(key) ? 0 : 1;
    }

    private bool DiscardBatch(Row args)
    {
        _session.Batch.Discard(args.ContainsKey("tokens") ? Json.GetStringList(args, "tokens") : null);
        return true;
    }

    private Row PlanLinks()
    {
        var (links, counts) = _session.Phrase.ReadPlanLinks();
        return new Row { ["items"] = links, ["counts"] = counts, ["libraries"] = _session.Phrase.PageLibraries, ["program"] = _session.Phrase.CurrentProgram };
    }

    private Row ThemePhrases()
    {
        var (phrases, counts) = _session.Phrase.ReadNativePhrases();
        return new Row { ["items"] = phrases, ["counts"] = counts, ["libraries"] = _session.Phrase.PageLibraries };
    }

    private Row PreviewPhrase(string? id, Row args) =>
        _session.Phrase.PreviewEdit(id, Json.GetString(args, "name") ?? "",
            Json.GetString(args, "code") ?? "", Json.GetString(args, "mode") ?? "",
            Json.GetStringList(args, "keys"), Json.GetBool(args, "enabled") ?? throw new ArgumentException("请选择启用状态。"),
            PhraseNumber(args, "weight"), PhraseNumber(args, "position"),
            args.TryGetValue("labels", out var labels) ? Json.AsDict(labels) ?? throw new ArgumentException("候选名称无效。") : null,
            Json.GetString(args, "library"));

    private Row PreparePhrase(Row args)
    {
        bool recursive = false;
        if (args.TryGetValue("recursive", out var raw) && raw != null)
        {
            if (raw is not bool value) throw new ArgumentException("请选择有效的导入范围。");
            recursive = value;
        }
        return _session.Phrase.PrepareGroupImport(
            Json.GetLong(args, "gid") ?? -1, Json.GetStringList(args, "keys"),
            Json.GetString(args, "name") ?? "", Json.GetString(args, "code") ?? "",
            PhraseNumber(args, "weight"), PhraseNumber(args, "position"),
            Json.GetString(args, "sequence") ?? "current", recursive, Json.GetString(args, "mode") ?? "cycle", Json.GetString(args, "library") ?? "");
    }

    private static int PhraseNumber(Row args, string field)
    {
        long? value = Json.GetLong(args, field);
        if (!value.HasValue || value.Value is < int.MinValue or > int.MaxValue)
            throw new ArgumentException("权重和顺序请填写整数。");
        return (int)value.Value;
    }

    private bool OpenAboutLink(string? key)
    {
        if (key == "data") return LaunchFolder(_session.Profile);
        if (key == null || !Manager.ProjectLinks.TryGetValue(key, out var suffix))
            throw new ArgumentException("未知的项目链接。");
        PathUtil.OpenWithShell($"https://github.com/{Manager.Repository}{suffix}");
        return true;
    }

    private bool LaunchFolder(string path)
    {
        var opener = _session.Opener();
        if (string.IsNullOrEmpty(opener) || !File.Exists(opener))
        {
            PathUtil.OpenWithShell(path);
            return true;
        }
        if (!PathUtil.IsAbsolute(opener) || !opener.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("文件管理器路径无效。");
        var isOneCmd = string.Equals(Path.GetFileName(opener), "OneCommander.exe", StringComparison.OrdinalIgnoreCase);
        var argument = WindCliRunner.QuoteArg(path);
        var argStr = isOneCmd ? $"-o {argument} -newtab" : argument;
        Process.Start(new ProcessStartInfo
        {
            FileName = opener,
            Arguments = argStr,
            WorkingDirectory = Path.GetDirectoryName(opener) ?? "",
            UseShellExecute = false,
            CreateNoWindow = false
        });
        return true;
    }
}
