using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public static partial class Works
{
    public sealed record AlbumResult(
        Row Payload,
        Dictionary<string, string> Files,
        Dictionary<string, string> Roots,
        Dictionary<string, string> Docs);

    public static AlbumResult BuildAlbum(
        Row item,
        Workspace layout,
        Row localConfig,
        Dictionary<string, string> aliases) =>
        BuildAlbum(ThemeRows.Read(item), layout, localConfig, aliases);

    internal static AlbumResult BuildAlbum(
        ThemeItem item,
        Workspace layout,
        Row localConfig,
        Dictionary<string, string> aliases)
    {
        return new AlbumBuilder(item.Id, layout).Build(item.Project, localConfig, aliases);
    }

    // One builder per request. The URL and folder maps belong to this album snapshot only.
    private sealed class AlbumBuilder(string key, Workspace layout)
    {
        private static readonly Regex MdLinkPairs = new(@"\[([^\]\n]*)\]\(([^)\n]+)\)", RegexOptions.Compiled);
        private static readonly Regex VersionSearch = new(@"(?<!\d)\d+\.\d+\.\d+", RegexOptions.Compiled);
        private readonly Dictionary<string, string> roots = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> docs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> files = new(StringComparer.Ordinal);
        private readonly List<Row> entries = new();
        private readonly List<Row> images = new();
        private readonly HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        public AlbumResult Build(ProjectInfo? project, Row localConfig, Dictionary<string, string> aliases)
        {
            string? folder = null;
            if (project != null && !project.PackageOnly)
                folder = ReadProject(project, localConfig, aliases);

            SortDistinctPhotos();
            AddPackageCover(project, folder);

            // Assets are added after the gallery: identical bytes at different paths must survive.
            if (folder != null)
            {
                if (layout.Role(project!.Path) == "projects") AddAssets(folder);
                FindPackageFolder(project!);
            }
            return Result(project);
        }

        private string ReadProject(ProjectInfo pr, Row localConfig, Dictionary<string, string> aliases)
        {
            var folder = layout.Resolve(pr.Path, "projects", "archive");
            if (!Directory.Exists(folder)) throw new ArgumentException("作品目录已变化，请刷新。");
            foreach (var name in new[] { "README.md", "CHANGELOG.md" })
            {
                var p = Path.Combine(folder, name);
                if (!layout.Ignored(p) && PathUtil.IsSafeFile(p, folder)) docs[name] = p;
            }
            var srcPaths = Sources(pr, layout, localConfig, aliases);
            foreach (var kv in srcPaths)
            {
                if (!layout.Ignored(kv.Value) && Directory.Exists(kv.Value) && PathUtil.IsDirectPath(kv.Value))
                    roots[kv.Key] = kv.Value;
            }

            AddPreviews(folder);
            if (docs.TryGetValue("README.md", out var readme)) AddReadmeImages(readme, folder, srcPaths);
            if (roots.TryGetValue("originals", out var origRoot))
            {
                foreach (var file in Photos(origRoot, true, layout))
                    Add(file, "原稿", origRoot);
            }
            return folder;
        }

        private void AddPreviews(string folder)
        {
            if (!string.IsNullOrEmpty(layout.PreviewName))
            {
                var previews = Path.Combine(folder, layout.PreviewName);
                if (Directory.Exists(previews) && PathUtil.IsDirectPath(previews) && !layout.Ignored(previews)
                    && !layout.Roots.Values.Contains(previews, StringComparer.OrdinalIgnoreCase) && !IsProjectAsset(layout, previews))
                {
                    roots["previews"] = previews;
                    foreach (var file in Photos(previews, true, layout))
                    {
                        var (cat, ver, lbl) = PreviewInfo(PathUtil.RelativePath(previews, file));
                        Add(file, cat, previews, lbl, ver, saved: true);
                    }
                }
            }
            foreach (var file in Photos(folder, false, layout))
                Add(file, "预览", folder, Path.GetFileName(file) == "preview.png" ? "市场封面" : "");
        }

        private void AddReadmeImages(string readme, string folder, Dictionary<string, string> srcPaths)
        {
            var text = PathUtil.ReadUtf8Lenient(readme);
            foreach (Match m in MdLinkPairs.Matches(text))
            {
                var label = m.Groups[1].Value;
                var href = Uri.UnescapeDataString(m.Groups[2].Value.Split('#')[0]);
                if (string.IsNullOrEmpty(href) || href.Contains(':') || href.Contains('\\') || href.StartsWith("/", StringComparison.Ordinal))
                    continue;
                string candidate;
                try { candidate = PathUtil.TrimEndSep(Path.Combine(folder, href.Replace('/', '\\'))); }
                catch { continue; }
                if (!ImageExtensions.Contains(Path.GetExtension(candidate))) continue;
                foreach (var kv in srcPaths)
                {
                    if (PathUtil.IsRelativeTo(candidate, kv.Value) && PathUtil.IsDirectPath(kv.Value))
                    {
                        var vm = VersionSearch.Match(PathUtil.RelativePath(kv.Value, candidate));
                        var cleanLabel = label.StartsWith("![", StringComparison.Ordinal) ? label.Substring(2) : label;
                        Add(candidate, kv.Key == "drafts" ? "过程" : "原稿", kv.Value, cleanLabel, vm.Success ? vm.Value : "");
                    }
                }
            }
        }

        private void Add(string path, string category, string root, string label = "", string version = "", bool saved = false)
        {
            bool asset = category == "工程素材";
            if (layout.Ignored(path) || !(asset ? AssetExtensions : ImageExtensions).Contains(Path.GetExtension(path)) || !PathUtil.IsSafeFile(path, root))
                return;
            var full = PathUtil.TrimEndSep(path);
            if (!seen.Add(full)) return;
            var rel = layout.Relative(full);
            var info = new FileInfo(full);
            var size = info.Length;
            var ticks = info.LastWriteTimeUtc.Ticks;
            var modMs = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
            var token = PathUtil.Sha256Hex($"{key}:{rel}:{ticks}:{size}");
            files[token] = full;
            // 工程素材按路径保留，同一张图可能分别用于浅色、深色或不同状态。
            (asset ? images : entries).Add(new Row(StringComparer.Ordinal)
            {
                ["id"] = token,
                ["url"] = MediaUrl + token,
                ["path"] = rel,
                ["name"] = string.IsNullOrEmpty(label) ? Path.GetFileNameWithoutExtension(full) : label,
                ["category"] = category,
                ["saved"] = saved,
                ["version"] = version,
                ["bytes"] = size,
                ["modified"] = modMs
            });
        }

        private void SortDistinctPhotos()
        {
            // Deduplicate by content when sizes match.
            var bySize = entries.GroupBy(e => (long)e["bytes"]!);
            var keepOrder = new HashSet<string>(StringComparer.Ordinal);
            foreach (var grp in bySize)
            {
                var list = grp.ToList();
                if (list.Count == 1)
                {
                    keepOrder.Add(list[0]["id"]!.ToString()!);
                    continue;
                }
                var hashes = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in list)
                {
                    var id = entry["id"]!.ToString()!;
                    var hex = PathUtil.ToHex(PathUtil.Sha256File(files[id]));
                    if (hashes.Add(hex)) keepOrder.Add(id);
                }
            }
            images.AddRange(entries.Where(e => keepOrder.Contains(e["id"]!.ToString()!)));

            static int CatRank(string c) => c == "预览" ? 0 : c == "过程" ? 1 : 2;
            static int NameRank(string n) => n.Contains("横排预览") ? 0 : n.Contains("市场封面") ? 1 : 2;
            images.Sort((a, b) =>
            {
                int c = CatRank(a["category"]!.ToString()!).CompareTo(CatRank(b["category"]!.ToString()!));
                if (c != 0) return c;
                bool sa = a["saved"] is true, sb = b["saved"] is true;
                if (sa != sb) return sa ? -1 : 1;
                return NameRank(a["name"]!.ToString()!).CompareTo(NameRank(b["name"]!.ToString()!));
            });
        }

        private void AddPackageCover(ProjectInfo? project, string? folder)
        {
            if (project?.Packages is not { Count: > 0 } packages) return;
            if (!project.PackageOnly && folder != null && File.Exists(Path.Combine(folder, "preview.png"))) return;
            var pkg = packages[0];
            try
            {
                var pkgPath = layout.Resolve(pkg.Path, "packages", "archive");
                if (!File.Exists(pkgPath)) return;
                using var zip = ZipFile.OpenRead(pkgPath);
                if (!SafeZipEntry.ByArchiveName(zip).TryGetValue("preview.png", out var cover)
                    || cover.Length > 4L * 1024 * 1024) return;
                using var stream = cover.Open();
                var picture = PathUtil.ReadContent(stream, cover.Length);
                if (picture.Length < 8 || picture[0] != 0x89 || picture[1] != 0x50 || picture[2] != 0x4E || picture[3] != 0x47) return;
                if (images.Any(x => (long)x["bytes"]! == picture.Length
                    && PathUtil.BytesEqual(PathUtil.ReadDirectBytes(files[x["id"]!.ToString()!]), picture))) return;

                int insertAt = images.Count(x => x["category"]!.ToString() == "预览");
                images.Insert(insertAt, new Row(StringComparer.Ordinal)
                {
                    ["id"] = "cover",
                    ["category"] = "预览",
                    ["version"] = pkg.Version,
                    ["name"] = "包内封面",
                    ["path"] = pkg.Path + " / preview.png",
                    ["url"] = "data:image/png;base64," + Convert.ToBase64String(picture),
                    ["bytes"] = (long)picture.Length,
                    ["saved"] = false,
                    ["modified"] = PathUtil.MtimeMs(pkgPath)
                });
            }
            catch { } // A bad optional cover must not hide other images.
        }

        private void AddAssets(string folder)
        {
            var assets = Path.Combine(folder, "assets");
            if (layout.Contains(assets) && Directory.Exists(assets) && PathUtil.IsDirectPath(assets))
                roots["assets"] = assets;
            foreach (var file in Photos(folder, true, layout, projectAssets: true))
                Add(file, "工程素材", folder, Path.GetFileName(file));
        }

        private void FindPackageFolder(ProjectInfo project)
        {
            foreach (var package in project.Packages)
            {
                var relative = package.Path;
                if (layout.Role(relative) != "packages") continue;
                string file;
                try { file = layout.Resolve(relative, "packages"); }
                catch (ArgumentException) { continue; } // Another copy may still be available.
                if (!File.Exists(file)) continue;
                roots["packages"] = Path.GetDirectoryName(file)!;
                break;
            }
        }

        private AlbumResult Result(ProjectInfo? pr)
        {
            bool writable = pr?.Editable == true && !string.IsNullOrEmpty(layout.PreviewName);
            var timeline = new List<Row>();
            var firstDraft = "";
            if (docs.TryGetValue("CHANGELOG.md", out var changelog))
            {
                try { timeline = ParseChangelog(changelog, 4, out firstDraft); }
                catch { timeline = new(); }
            }

            var payload = new Row(StringComparer.Ordinal)
            {
                ["images"] = images,
                ["folders"] = roots.Keys.ToList(),
                ["docs"] = docs.Keys.ToList(),
                ["canSave"] = writable,
                ["timeline"] = timeline,
                ["firstDraft"] = firstDraft
            };
            return new AlbumResult(payload, files, roots, docs);
        }
    }
}
