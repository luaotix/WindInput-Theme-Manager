using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed class PackageSyncException(Exception cause) : InvalidOperationException(cause.Message, cause);

// The package is a separate deliverable. Never rebuild it from the working tree.
internal static class PackageMetadata
{
    private static string Target(Workspace layout, WindClient wind, Row item)
    {
        var project = Json.AsDict(item["project"])!;
        var version = Json.GetString(project, "version");
        if (!ProjectMeta.IsSource(item) || string.IsNullOrWhiteSpace(version) ||
            !project.TryGetValue("packages", out var value) || value is not List<Row> packages)
            throw new InvalidOperationException("没有同版成品包。");
        var matches = packages.Where(p => Json.GetString(p, "version") == version).ToList();
        if (matches.Count != 1) throw new InvalidOperationException(matches.Count == 0
            ? "没有同版成品包。" : "有多个同版成品包，无法唯一确定。");
        var relative = Json.GetString(matches[0], "path")!;
        var path = layout.Resolve(relative, "packages");
        if (!File.Exists(path) || !path.EndsWith(".wtheme", StringComparison.OrdinalIgnoreCase) ||
            layout.Relative(path) != relative || PathUtil.IsRelativeTo(path, wind.UserThemesDir) ||
            PathUtil.IsRelativeTo(path, Path.Combine(wind.DataDir, "themes")))
            throw new InvalidOperationException("成品包路径无效，请刷新。");
        return path;
    }

    private static string Stamp(string path, byte[] digest) =>
        PathUtil.Sha256Hex(path + "\n" + PathUtil.ToHex(digest));

    // A second same-version package may have appeared since the library scan.
    private static void CheckCopies(Workspace layout, string target, Row meta)
    {
        foreach (var (folder, files, _) in layout.Walk("packages"))
        foreach (var file in files)
        {
            if (!file.EndsWith(".wtheme", StringComparison.OrdinalIgnoreCase)) continue;
            var path = Path.Combine(folder, file);
            if (string.Equals(path, target, StringComparison.OrdinalIgnoreCase) ||
                layout.Ignored(path) || !PathUtil.IsDirectPath(path)) continue;
            Row other;
            try { other = Works.ReadPackageMeta(path); }
            catch (Exception ex) when (ex is InvalidDataException or DecoderFallbackException) { continue; }
            if (Json.GetString(other, "name") == Json.GetString(meta, "name") &&
                Json.GetString(other, "version") == Json.GetString(meta, "version"))
                throw new InvalidOperationException("有多个同版成品包，请取消同步或整理后刷新。");
        }
    }

    internal static Row? Offer(Workspace layout, WindClient wind, Row item)
    {
        if (!layout.Roots.ContainsKey("packages")) return null;
        try
        {
            var path = Target(layout, wind, item);
            return new() { ["path"] = layout.Relative(path), ["stamp"] = Stamp(path, PathUtil.Sha256File(path)) };
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return new() { ["issue"] = ex is InvalidOperationException ? ex.Message : "成品包不可用，请刷新。" };
        }
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        var length = entry.Length;
        if (length > 4 * 1024 * 1024) throw new InvalidDataException("成品包配置过大。");
        using var stream = entry.Open();
        return PathUtil.ReadContent(stream, length);
    }

    private static Row Table(byte[] bytes, string name) =>
        TomlMini.GetTable(TomlMini.Parse(PathUtil.DecodeUtf8Strict(bytes)), name)
        ?? throw new InvalidDataException($"缺少 [{name}]。");

    private static (byte[] Theme, byte[] Manifest) Patch(string file, Row project)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
        var entries = ThemeActions.UniqueEntries(zip);
        if (!entries.TryGetValue("theme.toml", out var config) || !entries.TryGetValue("package.toml", out var manifest))
            throw new InvalidDataException("成品包缺少配置或清单。");
        var raw = Read(config);
        var meta = Table(raw, "meta");
        var originalManifest = Read(manifest);
        var package = Table(originalManifest, "package");
        if (Json.GetLong(package, "format_version") != 1 || Json.GetString(package, "kind") != "theme" ||
            package.ContainsKey("description") || package.ContainsKey("tags"))
            throw new InvalidDataException("成品包清单格式不支持文案同步。");
        static string Identity(Row row, string key) =>
            key == "author" && !row.ContainsKey(key) ? "" :
            Json.GetString(row, key) ?? throw new InvalidDataException($"工程或成品包中的 {key} 需要使用字符串。");
        foreach (var key in new[] { "name", "version", "author" })
        {
            var expected = Identity(project, key);
            if (Identity(package, key) != expected || Identity(meta, key) != expected)
                throw new InvalidDataException("工程、成品包和清单的名称、版号或作者不一致。");
        }
        var description = Json.GetString(project, "description") ?? "";
        if (ProjectMeta.DescriptionWarning(description) is string warning) throw new InvalidDataException(warning);
        var terms = ProjectMeta.Terms(project);
        var updated = ProjectMeta.Rewrite(raw, description, Json.GetString(project, "tags") ?? "", terms);
        var updatedManifest = ProjectMeta.RewriteFields(originalManifest, "package", terms);
        static void Replace(ZipArchiveEntry entry, byte[] original, byte[] content)
        {
            if (PathUtil.BytesEqual(original, content)) return;
            using var output = entry.Open();
            output.SetLength(0);
            output.Write(content, 0, content.Length);
        }
        Replace(config, raw, updated);
        Replace(manifest, originalManifest, updatedManifest);
        return (updated, updatedManifest);
    }

    private static bool Verify(string original, string candidate, (byte[] Theme, byte[] Manifest) expected)
    {
        ThemeActions.VerifyZipIntegrity(candidate);
        using var before = ZipFile.OpenRead(original);
        using var after = ZipFile.OpenRead(candidate);
        var entries = ThemeActions.UniqueEntries(after);
        if (before.Entries.Count != entries.Count) throw new InvalidDataException("成品包文件数量发生变化。");
        foreach (var prior in before.Entries)
        {
            if (!entries.TryGetValue(prior.FullName, out var next)) throw new InvalidDataException("成品包缺件。");
            if (prior.FullName is "theme.toml" or "package.toml") continue;
            using var a = prior.Open();
            using var b = next.Open();
            if (!PathUtil.BytesEqual(PathUtil.Sha256Stream(a), PathUtil.Sha256Stream(b)))
                throw new InvalidDataException("成品包中其他文件发生变化。");
        }
        if (!PathUtil.BytesEqual(Read(entries["theme.toml"]), expected.Theme) ||
            !PathUtil.BytesEqual(Read(entries["package.toml"]), expected.Manifest))
            throw new InvalidDataException("成品包配置或协议校验失败。");
        return !PathUtil.BytesEqual(Read(before.GetEntry("theme.toml")!), expected.Theme) ||
               !PathUtil.BytesEqual(Read(before.GetEntry("package.toml")!), expected.Manifest);
    }

    internal static Row Save(string profile, Workspace layout, WindClient wind, Row item,
        string stamp, byte[] source, Func<Row> saveProject)
    {
        string? temp = null;
        bool preparing = true;
        try
        {
            var target = Target(layout, wind, item);
            void CheckTarget()
            {
                if (Target(layout, wind, item) != target || Stamp(target, PathUtil.Sha256File(target)) != stamp)
                    throw new InvalidOperationException("成品包已变化，未覆盖。请刷新后重新编辑。");
            }
            CheckTarget();
            var meta = Table(source, "meta");
            if (Json.GetString(meta, "name") != Json.GetString(item, "id") ||
                Json.GetString(meta, "version") != Json.GetString(Json.AsDict(item["project"]), "version"))
                throw new InvalidOperationException("工程名称或版号有变动，请取消同步。");
            CheckCopies(layout, target, meta);
            temp = Path.Combine(Path.GetDirectoryName(target)!, $".wtm-{Guid.NewGuid():N}.tmp");
            File.Copy(target, temp);
            if (Stamp(target, PathUtil.Sha256File(temp)) != stamp) throw new IOException("成品包在读取时发生变化。");
            ThemeActions.VerifyZipIntegrity(temp);
            var expected = Patch(temp, meta);
            var changed = Verify(target, temp, expected);
            var digest = PathUtil.Sha256File(temp);
            if (changed)
            {
                var folder = Path.Combine(profile, "Backups", "Overwritten",
                    DateTime.Now.ToString("yyyyMMdd-HHmmss-ffffff", CultureInfo.InvariantCulture));
                var stem = ThemeActions.ExportStem(Json.GetString(meta, "name")!, Json.GetString(meta, "version")!);
                var backup = Path.Combine(folder, PathUtil.SafePart(stem + ".wtheme"));
                if (!PathUtil.IsDirectPath(backup)) throw new IOException("成品包备份目录已重定向。");
                Directory.CreateDirectory(folder);
                if (!PathUtil.IsDirectPath(backup)) throw new IOException("无法核实成品包备份位置。");
                File.Copy(target, backup);
                if (Stamp(target, PathUtil.Sha256File(backup)) != stamp) throw new IOException("成品包备份校验失败。");
                File.SetLastWriteTimeUtc(backup, DateTime.UtcNow);
            }
            CheckTarget();
            preparing = false;
            var result = saveProject();
            try
            {
                CheckTarget();
                if (changed)
                {
                    if (!PathUtil.BytesEqual(File.ReadAllBytes(ThemeConfig.Source(layout, wind, item)), source) ||
                        !PathUtil.IsDirectPath(temp) || !PathUtil.BytesEqual(PathUtil.Sha256File(temp), digest))
                        throw new IOException("工程或待写入的成品包已变化。");
                    File.Replace(temp, target, null);
                    if (!PathUtil.BytesEqual(PathUtil.Sha256File(target), digest))
                        throw new IOException("替换后回读不一致，请核对原包备份。");
                }
                result["packageChanged"] = changed;
            }
            catch (Exception ex)
            {
                // A committed source must not be reported as an unsaved draft.
                result["packageWarning"] = "工程已保存，成品包同步未能确认。" + ex.Message;
            }
            return result;
        }
        catch (Exception ex) when (preparing) { throw new PackageSyncException(ex); }
        finally { try { if (temp != null) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
