using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Wtm.Core;

// Local article navigation never hands a Markdown URL to the OS or the browser.
// The only external action is opening a verified directory in the file manager.
public static class WorkDocuments
{
    public static string LocalPath(Workspace layout, string relative)
    {
        if (relative.Contains(":") || relative.Contains("\\") || relative.Any(char.IsControl)
            || relative.Split('/').Any(x => x is "" or "." or ".."))
            throw new InvalidOperationException("引用路径无效。");
        var path = layout.Resolve(relative);
        if (!string.Equals(layout.Relative(path), relative, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("引用路径已变化，请刷新。");
        return path;
    }

    public static string Resolve(Works.AlbumResult album, Workspace layout, string name)
    {
        if (album.Docs.Count == 0) throw new InvalidOperationException("该作品没有可阅读的工程文档。");
        if (!album.Docs.TryGetValue(name, out var file))
        {
            // Linked documents carry the portable workspace path, so a refresh
            // need not keep the previous album or its absolute paths alive.
            if (!name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || !name.Contains("/"))
                throw new InvalidOperationException("没有找到这份记录。");
            file = LocalPath(layout, name);
        }
        if (!layout.Contains(file) || !File.Exists(file) || !PathUtil.IsDirectPath(file))
            throw new InvalidOperationException("文档已移动或不在当前工作区内。");
        return file;
    }

    public static object?[] Links(Works.AlbumResult album, Workspace layout, string name, object?[] links)
    {
        var doc = Resolve(album, layout, name);
        var root = Path.GetDirectoryName(doc)!;
        var byPath = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in album.Files) byPath[item.Value] = item.Key;
        object? ResolveLink(object? item)
        {
            if (item is not string raw || raw.Length == 0) return null;
            var relative = Uri.UnescapeDataString(raw);
            if (relative.StartsWith("/",StringComparison.Ordinal) || relative.Contains(":") ||
                relative.Contains("\\") || relative.Any(char.IsControl)) return null;
            var file = PathUtil.TrimEndSep(Path.Combine(root, relative.Replace('/', '\\')));
            if (!layout.Contains(file) || !PathUtil.IsDirectPath(file)) return null;
            var path = layout.Relative(file);
            if (Directory.Exists(file)) return new {kind="folder", path};
            if (!File.Exists(file)) return null;
            var ext = Path.GetExtension(file);
            if (ext.Equals(".md",StringComparison.OrdinalIgnoreCase))
            {
                var local = album.Docs.FirstOrDefault(d => string.Equals(d.Value,file,StringComparison.OrdinalIgnoreCase)).Key;
                return new {kind="document", name=local ?? path};
            }
            if (Works.AssetExtensions.Contains(ext))
            {
                if (!byPath.TryGetValue(file, out var id))
                {
                    id = PathUtil.Sha256Hex("doc:" + path + ":" + PathUtil.MtimeTicks(file) + ":" + PathUtil.FileSize(file));
                    album.Files[id] = file;
                    byPath[file] = id;
                }
                return new {kind="image", id, url=Works.MediaUrl+id, path};
            }
            return new {kind="file", path=layout.Relative(Path.GetDirectoryName(file)!), file=Path.GetFileName(file)};
        }
        var result = new object?[links.Length];
        for (int i=0;i<links.Length;i++)
        {
            try { result[i]=ResolveLink(links[i]); }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException
                                        or NotSupportedException or UriFormatException)
            {
                // A stale or malformed reference must not break the rest of the article.
            }
        }
        return result;
    }
}
