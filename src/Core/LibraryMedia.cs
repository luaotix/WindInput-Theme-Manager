using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>
/// Session-scoped album and image paths, preview rendering and temporary cover files.
/// </summary>
internal sealed class LibraryMedia : IDisposable
{
    private readonly Manager _session;
    private readonly Dictionary<string, Works.AlbumResult> _albums = new(StringComparer.Ordinal);
    private Dictionary<(string Path, string Id), string?> _photoPaths = new();
    private readonly HashSet<string> _pendingPackages = new(StringComparer.OrdinalIgnoreCase);
    private string? _dragDir;

    internal LibraryMedia(Manager session) => _session = session;

    internal void Invalidate()
    {
        RetryPackageCleanup();
        _albums.Clear();
        _photoPaths.Clear();
    }

    public void Dispose()
    {
        RetryPackageCleanup();
        if (_dragDir != null && Directory.Exists(_dragDir))
        {
            try { Directory.Delete(_dragDir, recursive: true); } catch { }
            _dragDir = null;
        }
    }

    internal Dictionary<string, string>? GetAlbumFiles(string? key) =>
        key != null && _albums.TryGetValue(key, out var album) ? album.Files : null;

    private Works.AlbumResult AlbumFor(string key)
    {
        if (!_session.Creator) throw new InvalidOperationException("请先启用制作模式。");
        if (!_session.Themes.TryGetValue(key, out var item)) throw new InvalidOperationException("作品已变化，请刷新。");
        if (!_albums.TryGetValue(key, out var album))
        {
            album = !string.IsNullOrEmpty(_session.WorkspacePath())
                ? Works.BuildAlbum(item, _session.Layout, _session.LocalConfig, _session.Aliases)
                : new Works.AlbumResult(new() { ["images"] = new List<object>(), ["folders"] = new List<string>(), ["docs"] = new List<string>() },
                    new(), new(), new());
            _albums[key] = album;
        }
        return album;
    }

    internal object Album(string? key) => AlbumFor(key ?? "").Payload;

    internal string AlbumFolder(string? key, string name)
    {
        if (!AlbumFor(key ?? "").Roots.TryGetValue(name, out var path)
            || !Directory.Exists(path) || !PathUtil.IsDirectPath(path) || !_session.Layout.Contains(path))
            throw new InvalidOperationException("该目录已移动，请刷新。");
        return path;
    }

    internal string RecordFolder(Row args)
    {
        var relative = Json.GetString(args,"path") ?? "";
        var folder = WorkDocuments.LocalPath(_session.Layout, relative);
        if (!Directory.Exists(folder))
            throw new InvalidOperationException("该目录已移动，请刷新。");
        return folder;
    }

    internal object ReadRecord(string? key, Row args, bool links)
    {
        var name = Json.GetString(args, "name") ?? "";
        var album = AlbumFor(key ?? "");
        if (links)
            return WorkDocuments.Links(album, _session.Layout, name, Json.AsArray(args.TryGetValue("links", out var values) ? values : null) ?? Array.Empty<object?>());
        return PathUtil.ReadUtf8Lenient(WorkDocuments.Resolve(album, _session.Layout, name));
    }

    internal int ClearPreviews(string? key = null) => _session.Previews.Clear(key);

    // Cache maintenance cannot turn a committed file change into a failed operation.
    internal bool InvalidatePreviews(string key)
    {
        try { ClearPreviews(key); return true; }
        catch (Exception ex) when (PreviewCache.Unavailable(ex)) { return false; }
    }

    internal object NativePreview(string? key, Row args)
    {
        if (string.IsNullOrEmpty(_session.Current))
            throw new InvalidOperationException("请先连接清风。");
        if (key == null || !_session.Themes.TryGetValue(key, out var item))
            throw new InvalidOperationException("请刷新主题库后重试。");
        var kind = Json.GetString(args, "kind") ?? "candidate";
        var layout = Json.GetString(args, "layout") ?? "";
        var style = Json.GetString(args, "style") ?? "";
        var count = Json.GetLong(args, "count") ?? -1;
        if (kind is not ("candidate" or "toolbar" or "comparison") || layout is not ("vertical" or "horizontal")
            || style is not ("light" or "dark") || count is < 2 or > 10)
            throw new ArgumentException("预览参数无效。");
        if ((item.Installed == false || args.ContainsKey("revision")) && Json.GetString(args, "revision") != item.Revision)
            throw new InvalidOperationException("主题已变化，请刷新后重试。");
        if (_session.HasTrialOrRecovery && (item.Installed == false || kind == "comparison"))
            throw new InvalidOperationException("请先退出临时试打。");

        var frames = NativePngs(item, kind, kind == "toolbar" ? "horizontal" : layout, style,
            kind switch { "toolbar" => null, "comparison" => 5, _ => (int)count }, Json.GetBool(args, "force") == true);
        return kind == "comparison" ? frames.Select(ImageData).ToArray() : ImageData(frames[0]);
    }

    private byte[][] NativePngs(ThemeItem item, string kind, string layout, string style, int? count, bool force)
    {
        var wind = _session.Wind;
        var project = PreviewProject(item);
        var source = project?.Path ?? wind.UserThemesDir;
        bool package = project != null;

        string[]? positions = kind == "comparison" ? ["candidate_top", "candidate_inline"] : null;
        var entry = _session.Previews.KeyFor(item, wind.EngineStamp, source, new(
            kind, layout, style, count, Json.GetString(_session.Font, "candidate"), Json.GetLong(_session.Font, "points"),
            Json.GetLong(_session.Font, "weight"), positions));
        if (!force && _session.Previews.ReadPng(entry, positions?.Length ?? 1) is { } hit) return hit;

        byte[][] Render(string target)
        {
            if (kind == "toolbar") return [wind.RenderToolbar(target, style, package)];
            if (positions == null) return [wind.RenderCandidate(target, layout, style, count, package)];

            var pair = positions.Select(mode => wind.RenderCandidate(target, layout, style, count, package, mode)).ToArray();
            if (pair[0].SequenceEqual(pair[1])) throw new InvalidOperationException("当前清风未区分这两种编码位置。");
            return pair;
        }

        var frames = package ? WithPreviewPackage(source, Render) : Render(item.Id);
        project?.Verify();
        if (!_session.HasTrialOrRecovery) _session.Previews.WritePng(entry, frames);
        return frames;
    }

    internal ThemeScanner.ProjectPreview? PreviewProject(ThemeItem item)
    {
        if (item.Installed != false) return null;
        if (!_session.Creator || item.Project is not { } project)
            throw new InvalidOperationException("请在制作模式下选择主题工程。");
        var source = new ThemeScanner.ProjectPreview(project.PreviewPath(_session.Layout), item.Id,
            project.Version, _session.Wind.EngineStamp, item.Revision);
        source.Verify();
        return source;
    }

    // Only send indexed theme packages to the running input method. An editable
    // project gets one temporary archive for the entire request, including both views.
    private byte[][] WithPreviewPackage(string source, Func<string, byte[][]> render)
    {
        RetryPackageCleanup();
        if (!Directory.Exists(source))
        {
            if (File.Exists(source) && source.EndsWith(".wtheme", StringComparison.OrdinalIgnoreCase)) return render(source);
            throw new InvalidDataException("找不到可预览的主题，请刷新主题库。");
        }

        var package = Path.Combine(Path.GetTempPath(), "wtm-preview-" + Guid.NewGuid().ToString("N") + ".wtheme");
        if (!PathUtil.IsDirectPath(package) || File.Exists(package)) throw new IOException("无法创建临时主题包。");
        try
        {
            ThemeArchive.BuildProject(source, package);
            return render(package);
        }
        finally { if (!TryDeletePackage(package)) _pendingPackages.Add(package); }
    }

    // A timed-out reader can still hold a handle. Retry only our own temporary
    // files on the next preview, refresh or exit, preserving the render result.
    private void RetryPackageCleanup() => _pendingPackages.RemoveWhere(TryDeletePackage);

    private static bool TryDeletePackage(string package)
    {
        if (!PathUtil.IsDirectPath(package)) return false;
        try { File.Delete(package); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string ImageData(byte[] png) => PreviewCache.Prefix + Convert.ToBase64String(png);

    internal object? GalleryPreview(string key, Row args, bool binary)
    {
        var layout = Json.GetString(args, "layout") ?? "horizontal";
        var style = Json.GetString(args, "style") ?? "light";
        bool force = Json.GetBool(args, "force") == true;
        if (!_session.Themes.ContainsKey(key) || layout is not ("horizontal" or "vertical") || style is not ("light" or "dark"))
            throw new ArgumentException("无效的预览请求");
        if (!_session.IsInstalled(key))
        {
            var images = (List<Row>)AlbumFor(key).Payload["images"]!;
            // 未安装工程的卡片只读留存图，优先同版同排列，其次是不带版号的同排列预览。
            var name = layout == "vertical" ? "竖排" : "横排";
            var version = _session.Themes[key].Version;
            var matching = images.Where(e => e["category"] is "预览" && e["name"] is string label
                && label.StartsWith(name, StringComparison.Ordinal) && (Equals(e["version"], version) || e["version"] is ""))
                .OrderByDescending(e => Equals(e["version"], version)).FirstOrDefault();
            if (matching != null) return matching["url"]?.ToString();
            foreach (var cat in new[] { "预览", "过程", "原稿" })
            {
                var found = images.FirstOrDefault(e => e["category"]?.ToString() == cat);
                if (found != null) return found["url"]?.ToString();
            }
            return null;
        }
        if (string.IsNullOrEmpty(_session.Current)) return null;
        var png = NativePngs(_session.Themes[key], "gallery", layout, style, null, force)[0];
        return binary ? png : ImageData(png);
    }

    private (string Name, HashSet<string> Marks) PictureMarks()
    {
        var name = "pictureFavorites:" + PathUtil.TrimEndSep(_session.ProjectRoot).ToLowerInvariant();
        var set = (Json.AsArray(_session.GetPref(name)) ?? []).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return (name, set);
    }

    internal string PhotoFile(Row args, bool drag)
    {
        var rel = Json.GetString(args, "path") ?? "";
        var token = Json.GetString(args, "id") ?? "";
        var owner = Json.GetString(args, "owner");
        Works.AlbumResult? album = owner != null && _albums.TryGetValue(owner, out var a) ? a : null;
        if (token == "cover" && album != null)
        {
            var images = (List<Row>)album.Payload["images"]!;
            var cover = images.FirstOrDefault(x => x["id"]?.ToString() == "cover" && x["path"]?.ToString() == rel);
            if (cover != null)
            {
                const string suffix = " / preview.png";
                var pkgRel = rel.EndsWith(suffix, StringComparison.Ordinal) ? rel.Substring(0, rel.Length - suffix.Length) : rel;
                var pkg = _session.Layout.Resolve(pkgRel, "packages", "archive");
                if (!File.Exists(pkg)) throw new InvalidOperationException("主题包已移除，请刷新。");
                if (!drag) return pkg;
                _dragDir ??= Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"WTM-cover-{Guid.NewGuid():N}")).FullName;
                var url = cover["url"]!.ToString()!;
                var png = Convert.FromBase64String(url.Substring(url.IndexOf(',') + 1));
                var file = Path.Combine(_dragDir, $"preview-{PathUtil.Sha256Hex(png).Substring(0, 12)}.png");
                if (!File.Exists(file)) File.WriteAllBytes(file, png);
                return file;
            }
        }
        string? source = null;
        if (!_photoPaths.TryGetValue((rel, token), out source) && album != null)
            album.Files.TryGetValue(token, out source);
        if (!string.IsNullOrEmpty(source)
            && string.Equals(PathUtil.TrimEndSep(source!), _session.Layout.Resolve(rel), StringComparison.OrdinalIgnoreCase)
            && File.Exists(source!)
            && Works.AssetExtensions.Contains(Path.GetExtension(source!)))
            return source!;
        throw new InvalidOperationException("图片已移除或位置已变化，请刷新。");
    }

    internal bool ManagePhoto(string op, Row args)
    {
        var rel = Json.GetString(args, "path") ?? "";
        var token = Json.GetString(args, "id") ?? "";
        if (string.IsNullOrEmpty(_session.WorkspacePath()) || !_photoPaths.TryGetValue((rel, token), out var source))
            throw new InvalidOperationException("图片目录已变化，请刷新。");

        var (name, marks) = PictureMarks();
        if (op == "recyclePhoto")
            RecyclePhoto(source, rel, token, Json.GetString(args, "owner") ?? "");

        if (op == "favoritePhoto" && Json.GetBool(args, "favorite") == true)
            marks.Add(rel);
        else
            marks.Remove(rel);

        _session.Db.RunInTransaction(() => _session.PutPref(name, marks.OrderBy(x => x, StringComparer.Ordinal).ToList()));
        return marks.Contains(rel);
    }

    private void RecyclePhoto(string? source, string rel, string token, string owner)
    {
        if (string.IsNullOrEmpty(source)) throw new InvalidOperationException("不能单独删除主题包内的封面。");
        var path = PathUtil.TrimEndSep(source!);
        if (Works.IsProjectAsset(_session.Layout, path))
            throw new InvalidOperationException("工程素材可能被主题引用，不能在图片库中删除。");
        if (!string.Equals(path, _session.Layout.Resolve(rel), StringComparison.OrdinalIgnoreCase)
            || !PathUtil.IsDirectPath(path) || !File.Exists(path)
            || !Works.AssetExtensions.Contains(Path.GetExtension(path)))
            throw new InvalidOperationException("图片路径已变化，请刷新。");

        var ticks = PathUtil.MtimeTicks(path);
        var size = PathUtil.FileSize(path);
        var prefixes = new List<(string Prefix, string Rel)> { (owner, rel) };
        var role = _session.Layout.Role(rel) ?? "";
        if (role == "originals" || role.StartsWith("extra", StringComparison.Ordinal))
        {
            int slash = rel.IndexOf('/');
            if (slash >= 0) prefixes.Add((role, rel.Substring(slash + 1)));
        }
        if (!prefixes.Any(p => PathUtil.Sha256Hex($"{p.Prefix}:{p.Rel}:{ticks}:{size}") == token))
            throw new InvalidOperationException("图片已更改，请刷新后重新选择。");

        Recycle.SendToRecycleBin(path);
        _albums.Clear();
        _photoPaths = _photoPaths.Where(kv => kv.Value != source).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    internal Row BuildPhotoIndex(string? key, bool reload)
    {
        if (string.IsNullOrEmpty(_session.WorkspacePath()))
            return new() { ["images"] = new List<object>(), ["skipped"] = new List<string>(), ["files"] = new Dictionary<string, string>() };
        if (key != null && !_session.Themes.ContainsKey(key))
            throw new InvalidOperationException("当前作品已移除，请刷新。");

        // The UI drops its global index on both album and library reloads.
        if (reload)
        {
            _photoPaths.Clear();
            if (key == null) _albums.Clear();
            else _albums.Remove(key);
        }
        var result = new List<Row>();
        var skipped = new List<string>();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Album entries win when a file is also present in a separate image directory.
        var targets = key != null ? new[] { _session.Themes[key] } : _session.Themes.Values.ToArray();
        foreach (var item in targets)
        {
            var owner = item.Id;
            try
            {
                var album = AlbumFor(owner);
                foreach (var kv in album.Files) files[kv.Key] = kv.Value;
                foreach (var e in (List<Row>)album.Payload["images"]!)
                {
                    var p = e["path"]!.ToString()!;
                    if (paths.Add(p))
                    {
                        var copy = new Row(e, StringComparer.Ordinal) { ["owner"] = owner };
                        result.Add(copy);
                    }
                }
            }
            catch { skipped.Add(owner); }
        }

        var layout = _session.Layout;
        foreach (var kv in layout.Roots)
        {
            var role = kv.Key;
            var root = kv.Value;
            if (role != "originals" && (key != null || !role.StartsWith("extra", StringComparison.Ordinal)))
                continue;
            if (!Directory.Exists(root) || !PathUtil.IsDirectPath(root) || layout.Ignored(root))
                continue;
            try
            {
                var assets = role == "originals"
                    ? Works.BuildSourceIndex(layout, _session.Themes, _session.LocalConfig, _session.Aliases, key)
                    : Works.WalkAssets(root, new(), "图片", role, null, layout);
                if (assets.Skipped > 0) skipped.Add(role);
                foreach (var img in assets.Images)
                {
                    if (key != null && img["owner"]?.ToString() != key) continue;
                    var relPath = layout.Relative(Path.Combine(root, img["path"]!.ToString()!.Replace('/', '\\')));
                    if (!paths.Add(relPath)) continue;
                    var copy = new Row(img, StringComparer.Ordinal)
                    {
                        ["path"] = relPath,
                        ["category"] = role == "originals" ? "原稿" : "图片",
                        ["saved"] = false,
                        ["version"] = ""
                    };
                    result.Add(copy);
                    files[img["id"]!.ToString()!] = assets.Files[img["id"]!.ToString()!];
                }
            }
            catch { skipped.Add(role); }
        }

        // Index only images returned to this window. A full refresh drops all old paths.
        var (_, marks) = PictureMarks();
        foreach (var img in result)
        {
            var p = img["path"]!.ToString()!;
            var id = img["id"]!.ToString()!;
            files.TryGetValue(id, out var src);
            _photoPaths[(p, id)] = src;
            img["canRecycle"] = src != null && !Works.IsProjectAsset(layout, src);
            img["favorite"] = marks.Contains(p);
        }

        return new Row(StringComparer.Ordinal)
        {
            ["images"] = result,
            ["skipped"] = skipped,
            ["files"] = files,
            ["managePhotos"] = true
        };
    }

    internal Row SaveImages(string op, string? key, Row args)
    {
        if (key == null || !_session.Themes.TryGetValue(key, out var item) || _session.Room.Original != null)
            throw new InvalidOperationException("请先选择作品并退出试打。");
        var project = item.Project;
        Works.PreviewFolder(key, project, _session.Layout);
        var version = project!.Version;
        List<string> paths;
        string category;

        if (op == "keepImage")
        {
            var album = AlbumFor(key);
            var id = Json.GetString(args, "id") ?? "";
            var entry = ((List<Row>)album.Payload["images"]!)
                .FirstOrDefault(x => x["id"]?.ToString() == id);
            if (entry == null || !album.Files.TryGetValue(id, out var srcPath)
                || entry["saved"] is true || entry["category"]?.ToString() != "过程")
                throw new InvalidOperationException("请选择尚未归入工程的试作图。");
            paths = [srcPath];
            category = entry["category"]!.ToString()!;
            version = entry["version"]?.ToString() ?? "";
        }
        else
        {
            paths = Json.GetStringList(args, "files");
            category = Json.GetString(args, "category") ?? "";
            if (args.TryGetValue("version", out var vObj) && vObj != null)
            {
                version = vObj.ToString()!.Trim();
                if (version.Length > 0) PathUtil.SafePart(version);
            }
        }

        var saved = new List<string>();
        var failed = new List<string>();
        foreach (var f in paths)
        {
            try
            {
                var dest = Works.Preserve(key, version, category, f, project, _session.Layout);
                saved.Add(_session.Layout.Relative(dest));
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                failed.Add(ex.Message);
            }
        }
        _albums.Remove(key);
        return new Row(StringComparer.Ordinal) { ["saved"] = saved, ["failed"] = failed };
    }
}
