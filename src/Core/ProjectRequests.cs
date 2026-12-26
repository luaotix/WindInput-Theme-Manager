using System;
using System.Collections.Generic;
using System.IO;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>
/// Resolve the selected project before reading or saving its configuration, metadata or package.
/// </summary>
internal sealed class ProjectRequests
{
    private readonly Manager _session;

    internal ProjectRequests(Manager session) => _session = session;

    internal bool OpenLicense(string? key, Row args)
    {
        if (key == null || !_session.Themes.TryGetValue(key, out var licenseItem))
            throw new InvalidOperationException("请刷新主题库。");
        var terms = _session.Creator && licenseItem.Project is { Editable: true } project
            ? project.Terms : licenseItem.Terms;
        var link = Json.GetString(terms, "license_url")?.Trim();
        if (link != Json.GetString(args, "url")) throw new InvalidOperationException("协议链接已变化，请刷新。");
        PathUtil.OpenWithShell(ProjectMeta.LicenseUri(link).AbsoluteUri);
        return true;
    }

    internal Row ReadConfig(string? key, Row args)
    {
        if (key == null || !_session.Themes.TryGetValue(key, out var configItem))
            throw new InvalidOperationException("找不到当前主题，请刷新。");
        return ThemeConfig.Read(_session.Creator ? _session.Layout : null, _session.Wind, configItem, args);
    }

    private void RequireWorkspace()
    {
        if (!_session.Creator || string.IsNullOrEmpty(_session.WorkspacePath()))
            throw new InvalidOperationException("请先在制作模式下选择工程根目录。");
    }

    private ThemeItem ProjectItem(string? key)
    {
        RequireWorkspace();
        if (key == null || !_session.Themes.TryGetValue(key, out var item))
            throw new InvalidOperationException("找不到当前工程，请刷新。");
        return item;
    }

    internal Row SourceIndex()
    {
        RequireWorkspace();
        var result = Works.BuildSourceIndex(_session.Layout, _session.Themes, _session.LocalConfig, _session.Aliases);
        return new Row(StringComparer.Ordinal)
        {
            ["images"] = result.Images,
            ["files"] = result.Files,
            ["skipped"] = result.Skipped,
            ["owners"] = result.Owners
        };
    }

    internal Row SaveConfig(string? key, Row args)
    {
        var item = ProjectItem(key);
        var result = ThemeConfig.Save(_session.Profile, _session.Layout, _session.Wind, item, args);
        MaintainBackups(result);
        if (Json.GetBool(result, "changed") == true && item.Installed == false &&
            !_session.Media.InvalidatePreviews(item.Id, project: true)) result["cacheWarning"] = true;
        return result;
    }

    private ThemeItem MetadataSource(string? key)
    {
        var item = ProjectItem(key);
        ThemeConfig.Source(_session.Layout, _session.Wind, item);
        return item;
    }

    internal Row? PackageTarget(string? key)
    {
        var item = MetadataSource(key);
        return PackageMetadata.Offer(_session.Layout, _session.Wind, item);
    }

    internal Row ReadMetadata(string? key)
    {
        var item = MetadataSource(key);
        var info = ProjectMeta.Read(_session.Layout, item).Info;
        info["packageTarget"] = PackageMetadata.Offer(_session.Layout, _session.Wind, item);
        return info;
    }

    internal Row SaveMetadata(string? key, Row args)
    {
        var item = MetadataSource(key);
        var result = ProjectMeta.Save(_session.Profile, _session.Layout, item,
            Json.GetString(args, "revision") ?? "",
            Json.GetString(args, "description") ?? "",
            Json.GetString(args, "tags") ?? "", Json.GetString(args, "packageStamp"), _session.Wind, ProjectMeta.RequestedTerms(args));
        MaintainBackups(result);
        return result;
    }

    private void MaintainBackups(Row result)
    {
        if (result.ContainsKey("backup")) _session.Storage.Maintain("ThemeMetadata");
        if (Json.GetBool(result, "packageChanged") == true) _session.Storage.Maintain(ThemeBackupPolicy.Overwritten.Category);
    }

    internal List<string>? Compare(string? key)
    {
        if (string.IsNullOrEmpty(_session.Current) || !_session.IsInstalled(key))
            throw new InvalidOperationException("请先连接清风。");
        return Works.Compare(_session.Themes[key!], _session.Wind.UserThemesDir, _session.Layout);
    }

    internal string ProjectFolder(string? key)
    {
        if (key == null || !_session.Themes.TryGetValue(key, out var pItem)
            || pItem.Project is not { } pr)
            throw new InvalidOperationException("未找到对应工程。");
        var path = _session.Layout.Resolve(pr.Path);
        if (pr.PackageOnly)
        {
            if (!File.Exists(path) || _session.Layout.Role(pr.Path) != "packages")
                throw new InvalidOperationException("工程包已移动，请刷新。");
            path = Path.GetDirectoryName(path)!;
        }
        else if (!Directory.Exists(path) || _session.Layout.Role(pr.Path) is not ("projects" or "archive"))
            throw new InvalidOperationException("工程路径无效。");
        return path;
    }
}
