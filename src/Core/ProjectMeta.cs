using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Wtm.Core;

/// <summary>
/// Port of project_meta.py. Edits only description and tags inside [meta] while
/// preserving comments, ordering, BOM, and line endings, backed up by SHA-256 revision.
/// </summary>
public static class ProjectMeta
{
    private static readonly Regex TagSplit = new(@"[,，、]", RegexOptions.Compiled);
    private static readonly Regex MetaHeader = new(@"^[ \t]*\[meta\][ \t]*(?:#.*)?$", RegexOptions.Compiled);

    public static bool IsSource(Dictionary<string, object?> item)
    {
        var project = item.TryGetValue("project", out var po) ? po as Dictionary<string, object?> : null;
        return project != null
               && !string.IsNullOrEmpty(Json.GetString(project, "path"))
               && !(project.TryGetValue("shelved", out var sh) && sh is true)
               && !(project.TryGetValue("packageOnly", out var pOnly) && pOnly is true);
    }

    public static string Folder(Workspace layout, Dictionary<string, object?> item)
    {
        if (!IsSource(item)) throw new ArgumentException("没有本地主题工程。");
        var project = (Dictionary<string, object?>)item["project"]!;
        var path = layout.Resolve(project["path"]!.ToString()!, "projects");
        if (!Directory.Exists(path)) throw new ArgumentException("主题工程路径已变化。");
        return path;
    }

    internal static string SourceFile(Workspace layout, Dictionary<string, object?> item)
    {
        var folder = Folder(layout, item);
        var path = System.IO.Path.Combine(folder, "theme.toml");
        if (layout.Ignored(path) || !PathUtil.IsDirectPath(path) || !File.Exists(path))
            throw new ArgumentException("工程配置不存在或为链接，不能直接编辑。");
        return path;
    }

    public static (string Path, byte[] Raw, Dictionary<string, object?> Info) Read(Workspace layout, Dictionary<string, object?> item)
    {
        var path = SourceFile(layout, item);
        var raw = File.ReadAllBytes(path);
        var config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(raw));
        var meta = TomlMini.GetTable(config, "meta") ?? throw new InvalidDataException("缺少 [meta]");
        var project = (Dictionary<string, object?>)item["project"]!;
        var name = TomlMini.GetString(meta, "name");
        var version = meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
        if (name != item["id"]?.ToString() || version != project["version"]?.ToString())
            throw new InvalidOperationException("工程身份或版号已变化，请刷新。");

        var desc = meta.TryGetValue("description", out var dv) ? dv : "";
        var tags = meta.TryGetValue("tags", out var tv) ? tv : "";
        if (desc is not string descStr || tags is not string tagsStr)
            throw new ArgumentException("描述和标签需要使用清风的文本格式。");

        var info = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["description"] = descStr,
            ["tags"] = tagsStr,
            ["revision"] = PathUtil.Sha256Hex(raw)
        };
        return (path, raw, info);
    }

    internal static string NormalizeTags(string tags)
    {
        var labels = TagSplit.Split(tags).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (labels.Count > 5 || labels.Distinct(StringComparer.Ordinal).Count() != labels.Count)
            throw new ArgumentException("最多 5 个标签，不能重复。");
        if (labels.Any(s => s.Contains('\n') || s.Contains('\r')))
            throw new ArgumentException("标签请用逗号分隔。");
        return string.Join(",", labels);
    }

    public static byte[] Rewrite(byte[] raw, string description, string tags)
    {
        var normalized = NormalizeTags(tags);
        var text = PathUtil.DecodeUtf8Strict(raw);
        var expected = TomlMini.Parse(text);
        var meta = TomlMini.GetTable(expected, "meta") ?? throw new InvalidDataException("缺少 [meta]");

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["description"] = description,
            ["tags"] = normalized
        };
        var changed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in values)
        {
            var old = meta.TryGetValue(kv.Key, out var ov) ? ov?.ToString() ?? "" : "";
            if (old != kv.Value && !(kv.Key == "tags" && tags == old))
                changed[kv.Key] = kv.Value;
        }
        if (changed.Count == 0) return raw;

        var lines = SplitLinesKeepEnds(text);
        int header = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].TrimEnd('\r', '\n');
            if (MetaHeader.IsMatch(trimmed)) { header = i; break; }
        }
        if (header < 0) throw new InvalidOperationException("没有可直接编辑的 [meta] 段。");
        int end = lines.Count;
        for (int i = header + 1; i < lines.Count; i++)
        {
            if (lines[i].TrimStart().StartsWith("[", StringComparison.Ordinal)) { end = i; break; }
        }
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var insert = new List<string>();
        foreach (var kv in changed)
        {
            var literal = TomlMini.FormatString(kv.Value);
            if (!meta.ContainsKey(kv.Key))
            {
                insert.Add($"{kv.Key} = {literal}{newline}");
            }
            else
            {
                var pattern = new Regex($@"^([ \t]*{Regex.Escape(kv.Key)}[ \t]*=[ \t]*)(?:""(?:\\.|[^""\\])*""|'[^']*')([ \t]*(?:#[^\r\n]*)?)(\r?\n)?$");
                bool replaced = false;
                for (int i = header + 1; i < end; i++)
                {
                    var m = pattern.Match(lines[i]);
                    if (m.Success)
                    {
                        lines[i] = m.Groups[1].Value + literal + m.Groups[2].Value + m.Groups[3].Value;
                        replaced = true;
                        break;
                    }
                }
                if (!replaced)
                    throw new InvalidOperationException("当前字段不是标准单行字符串，已保留原文件。");
            }
            meta[kv.Key] = kv.Value;
        }

        if (insert.Count > 0)
        {
            if (!lines[header].EndsWith("\n", StringComparison.Ordinal)) lines[header] += newline;
            lines.InsertRange(header + 1, insert);
        }

        var updated = string.Concat(lines);
        if (!TomlMini.DeepEquals(TomlMini.Parse(updated), expected))
            throw new InvalidOperationException("校验发现其他配置会发生变化，已取消保存。");

        return Encode(raw, updated);
    }

    internal static byte[] Encode(byte[] raw, string updated)
    {
        bool hasBom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
        var utf8 = new UTF8Encoding(false, true).GetBytes(updated);
        if (!hasBom) return utf8;
        var withBom = new byte[3 + utf8.Length];
        withBom[0] = 0xEF; withBom[1] = 0xBB; withBom[2] = 0xBF;
        Buffer.BlockCopy(utf8, 0, withBom, 3, utf8.Length);
        return withBom;
    }

    public static Dictionary<string, object?> Save(
        string profile,
        Workspace layout,
        Dictionary<string, object?> item,
        string revision,
        string description,
        string tags)
    {
        var (path, raw, current) = Read(layout, item);
        if (current["revision"]?.ToString() != revision)
            throw new InvalidOperationException("工程已在外部更改，未覆盖。请先复制要保留的文字，再重新读取。");

        var updated = Rewrite(raw, description, tags);
        if (PathUtil.BytesEqual(updated, raw))
        {
            current["changed"] = false;
            return current;
        }

        var backup = Commit(profile, layout, item, path, raw, updated);
        var info = Read(layout, item).Info;
        info["changed"] = true;
        info["backup"] = backup;
        return info;
    }

    // Both editors use the same revision history and replace only the verified source.
    internal static string Commit(string profile, Workspace layout, Dictionary<string, object?> item,
        string path, byte[] raw, byte[] updated)
    {
        var revision = PathUtil.Sha256Hex(raw);
        var folder = Path.Combine(profile, "Backups", "ThemeMetadata", PathUtil.Sha256Hex(item["id"]!.ToString()!).Substring(0, 16));
        var backup = Path.Combine(folder, revision + ".toml");
        if (!PathUtil.IsDirectPath(backup)) throw new InvalidOperationException("备份位置已变化，已停止保存。");
        Directory.CreateDirectory(folder);
        if (!PathUtil.IsDirectPath(folder) || !PathUtil.IsDirectPath(backup))
            throw new InvalidOperationException("备份位置已变化，已停止保存。");
        if (!File.Exists(backup))
        {
            using var fs = new FileStream(backup, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            fs.Write(raw, 0, raw.Length);
        }
        if (!PathUtil.BytesEqual(File.ReadAllBytes(backup), raw))
            throw new InvalidOperationException("备份校验失败，已停止保存。");
        // Reusing an identical revision must also renew its place in the last ten versions.
        File.SetLastWriteTimeUtc(backup, DateTime.UtcNow);

        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".wtm-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temp, updated);
            if (!PathUtil.BytesEqual(File.ReadAllBytes(temp), updated)
                || SourceFile(layout, item) != path || !PathUtil.BytesEqual(File.ReadAllBytes(path), raw))
                throw new InvalidOperationException("文件已变化，未覆盖。请重新读取。");
            File.Replace(temp, path, destinationBackupFileName: null);
        }
        finally
        {
            if (File.Exists(temp)) try { File.Delete(temp); } catch { }
        }

        if (SourceFile(layout, item) != path || !PathUtil.BytesEqual(updated, File.ReadAllBytes(path)))
            throw new InvalidOperationException("保存后文件又发生变化，请刷新核对。");
        return PathUtil.RelativePath(profile, backup);
    }

    private static List<string> SplitLinesKeepEnds(string text)
    {
        var list = new List<string>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                list.Add(text.Substring(start, i - start + 1));
                start = i + 1;
            }
        }
        if (start < text.Length) list.Add(text.Substring(start));
        return list;
    }
}
