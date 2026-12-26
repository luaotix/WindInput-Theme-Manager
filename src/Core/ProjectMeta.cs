using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace Wtm.Core;

public sealed class ProjectConflictException(string message, bool afterWrite = false) : InvalidOperationException(message)
{
    public bool AfterWrite { get; } = afterWrite;
}

/// <summary>
/// Edits description, tags and licensing in place while
/// preserving comments, ordering, BOM, and line endings, backed up by SHA-256 revision.
/// </summary>
public static class ProjectMeta
{
    private static readonly Regex TagSplit = new(@"[,，、]", RegexOptions.Compiled);

    internal static readonly string[] LicenseKeys = ["license", "license_text", "license_url"];

    internal static Dictionary<string, object?> Terms(Dictionary<string, object?> meta)
    {
        var terms = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var key in LicenseKeys)
            if (meta.TryGetValue(key, out var value)) terms[key] = value;
        return terms;
    }

    internal static Dictionary<string, object?>? RequestedTerms(Dictionary<string, object?> args)
    {
        if (!args.TryGetValue("terms", out var value)) return null;
        return Json.AsDict(value) ?? throw new ArgumentException("协议格式无效。");
    }

    internal static void ValidateTerms(Dictionary<string, object?> terms)
    {
        if (terms.Any(kv => !LicenseKeys.Contains(kv.Key) || kv.Value is not string))
            throw new ArgumentException("协议字段请使用文本。");
        if (Json.GetString(terms, "license_url") is { Length: > 0 } url) LicenseUri(url);
    }

    internal static Uri LicenseUri(string? url)
    {
        // .NET Framework 的 IsWellFormedOriginalString 会拒绝中文路径。
        // 与 validLicenseLink 一致，在解析器替换空白、反斜杠或转义符之前检查原文。
        if (string.IsNullOrEmpty(url) ||
            !Regex.IsMatch(url, @"\Ahttps?://[^/?#@%]+(?:[/?#]|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            Regex.IsMatch(url, @"[\s\p{Cc}\uFEFF\\""<>^|{}\x60]|%(?![0-9a-fA-F]{2})") ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            uri.UserInfo.Length != 0 || string.IsNullOrEmpty(uri.Host))
            throw new ArgumentException("协议链接请使用完整的 HTTP 或 HTTPS 网址。");
        return uri;
    }

    public static bool IsSource(Dictionary<string, object?> item) =>
        ThemeRows.Read(item).Project?.IsSource == true;

    public static string Folder(Workspace layout, Dictionary<string, object?> item) =>
        Folder(layout, ThemeRows.Read(item));

    private static string Folder(Workspace layout, ThemeItem item)
    {
        if (item.Project is not { IsSource: true } project) throw new ArgumentException("没有本地主题工程。");
        var path = layout.Resolve(project.Path, "projects");
        if (!Directory.Exists(path)) throw new ArgumentException("主题工程路径已变化。");
        return path;
    }

    internal static string SourceFile(Workspace layout, ThemeItem item)
    {
        var folder = Folder(layout, item);
        var path = System.IO.Path.Combine(folder, "theme.toml");
        if (layout.Ignored(path) || !PathUtil.IsDirectPath(path) || !File.Exists(path))
            throw new ArgumentException("工程配置不存在或为链接，不能直接编辑。");
        return path;
    }

    public static (string Path, byte[] Raw, Dictionary<string, object?> Info) Read(
        Workspace layout, Dictionary<string, object?> item) => Read(layout, ThemeRows.Read(item));

    internal static (string Path, byte[] Raw, Dictionary<string, object?> Info) Read(
        Workspace layout, ThemeItem item, string? expectedRevision = null)
    {
        var path = SourceFile(layout, item);
        var raw = File.ReadAllBytes(path);
        var revision = PathUtil.Sha256Hex(raw);
        if (expectedRevision != null && revision != expectedRevision)
            throw new ProjectConflictException("工程已在外部更改，未覆盖。请先复制要保留的文字，再取消并重新编辑。");
        var config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(raw));
        var meta = TomlMini.GetTable(config, "meta") ?? throw new InvalidDataException("缺少 [meta]");
        var name = TomlMini.GetString(meta, "name");
        var version = meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : "";
        if (name != item.Id || version != item.Project!.Version)
            throw new ProjectConflictException("工程身份或版号已变化，请刷新。");

        var desc = meta.TryGetValue("description", out var dv) ? dv : "";
        var tags = meta.TryGetValue("tags", out var tv) ? tv : "";
        if (desc is not string descStr || tags is not string tagsStr)
            throw new ArgumentException("描述和标签需要使用清风的文本格式。");

        var info = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["description"] = descStr,
            ["terms"] = Terms(meta),
            ["tags"] = tagsStr,
            ["revision"] = revision
        };
        return (path, raw, info);
    }

    internal static string? DescriptionWarning(string description)
    {
        const int min = 10, max = 200;
        // Textareas expose CRLF as one newline. Count code points without changing the source.
        description = description.Replace("\r\n", "\n");
        int count = 0;
        for (int i = 0; i < description.Length; i++)
        {
            if (char.IsSurrogatePair(description, i)) i++;
            count++;
        }
        if (count < min) return $"描述至少 {min} 字，还差 {min - count} 字。";
        return count > max ? $"描述最多 {max} 字，已超出 {count - max} 字。" : null;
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

    public static byte[] Rewrite(byte[] raw, string description, string tags,
        Dictionary<string, object?>? terms = null) =>
        RewriteFields(raw, "meta", terms, description, tags);

    internal static byte[] RewriteFields(byte[] raw, string section, Dictionary<string, object?>? terms,
        string? description = null, string? tags = null)
    {
        var text = PathUtil.DecodeUtf8Strict(raw);
        var expected = TomlMini.Parse(text);
        var meta = TomlMini.GetTable(expected, section) ?? throw new InvalidDataException($"缺少 [{section}]");
        var changed = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (description != null && description != (TomlMini.GetString(meta, "description") ?? ""))
            changed["description"] = description;
        if (tags != null)
        {
            var normalized = NormalizeTags(tags);
            var old = TomlMini.GetString(meta, "tags") ?? "";
            if (tags != old && normalized != old) changed["tags"] = normalized;
        }
        if (terms != null)
        {
            ValidateTerms(terms);
            foreach (var key in LicenseKeys)
            {
                if (meta.TryGetValue(key, out var prior) && prior is not string)
                    throw new InvalidOperationException($"{section}.{key} 请使用字符串。");
                var value = TomlMini.GetString(terms, key);
                if (string.IsNullOrEmpty(value)) value = null;
                if (value != TomlMini.GetString(meta, key)) changed[key] = value;
            }
        }
        if (changed.Count == 0) return raw;

        var tree = SyntaxParser.Parse(text, section + ".toml", true);
        var table = tree.Tables.FirstOrDefault(t => t.Kind == SyntaxKind.Table && TomlMini.SimpleKey(t.Name) == section)
            ?? throw new InvalidOperationException($"没有可直接编辑的 [{section}] 段。");
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var insert = new StringBuilder();
        var edits = new List<(int Offset, int Length, string Value)>();
        foreach (var kv in changed)
        {
            if (kv.Value == null)
            {
                var field = table.Items.FirstOrDefault(p => TomlMini.SimpleKey(p.Key) == kv.Key);
                if (field?.Value is not StringValueSyntax old)
                    throw new InvalidOperationException($"无法移除 {section}.{kv.Key}。");
                // Keep an inline comment as its own line. Remove a bare assignment including its newline.
                var start = field.Key!.Span.Offset;
                var end = old.Span.Offset + old.Span.Length;
                var nextLine = text.IndexOf('\n', end);
                var tail = nextLine < 0 ? text.Length : nextLine + 1;
                if (string.IsNullOrWhiteSpace(text.Substring(end, tail - end)))
                {
                    start = text.LastIndexOf('\n', start) + 1;
                    end = tail;
                }
                edits.Add((start, end - start, ""));
                meta.Remove(kv.Key);
                continue;
            }
            var literal = TomlMini.FormatString(kv.Value);
            if (!meta.ContainsKey(kv.Key))
                insert.Append(kv.Key).Append(" = ").Append(literal).Append(newline);
            else
            {
                var pair = table.Items.FirstOrDefault(p => TomlMini.SimpleKey(p.Key) == kv.Key);
                if (pair?.Value is not StringValueSyntax value)
                    throw new InvalidOperationException($"{section}.{kv.Key} 请使用字符串，已保留原文件。");
                edits.Add((value.Span.Offset, value.Span.Length, literal));
            }
            meta[kv.Key] = kv.Value;
        }

        var buffer = new StringBuilder(text);
        foreach (var (offset, length, value) in edits.OrderByDescending(e => e.Offset))
            buffer.Remove(offset, length).Insert(offset, value);
        if (insert.Length > 0)
        {
            var end = text.IndexOf('\n', table.CloseBracket!.Span.End.Offset + 1);
            if (end < 0) buffer.Append(newline).Append(insert);
            else buffer.Insert(end + 1, insert.ToString());
        }
        var updated = buffer.ToString();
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
        string tags,
        string? packageStamp = null, WindClient? wind = null, Dictionary<string, object?>? terms = null) =>
        Save(profile, layout, ThemeRows.Read(item), revision, description, tags, packageStamp, wind, terms);

    internal static Dictionary<string, object?> Save(
        string profile,
        Workspace layout,
        ThemeItem item,
        string revision,
        string description,
        string tags,
        string? packageStamp = null, WindClient? wind = null, Dictionary<string, object?>? terms = null)
    {
        var (path, raw, current) = Read(layout, item, revision ?? "");

        if (DescriptionWarning(description) is string warning) throw new ArgumentException(warning);
        var updated = Rewrite(raw, description, tags, terms);
        Dictionary<string, object?> SaveProject()
        {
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
        return packageStamp == null ? SaveProject() : PackageMetadata.Save(profile, layout,
            wind ?? throw new ArgumentNullException(nameof(wind)), item, packageStamp, updated, SaveProject);
    }

    // Both editors use the same revision history and replace only the verified source.
    internal static string Commit(string profile, Workspace layout, ThemeItem item,
        string path, byte[] raw, byte[] updated)
    {
        var revision = PathUtil.Sha256Hex(raw);
        var folder = Path.Combine(profile, "Backups", "ThemeMetadata", PathUtil.Sha256Hex(item.Id).Substring(0, 16));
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
                throw new ProjectConflictException("工程文件已变化，未覆盖。请重新读取。");
            File.Replace(temp, path, destinationBackupFileName: null);
        }
        finally
        {
            if (File.Exists(temp)) try { File.Delete(temp); } catch { }
        }

        if (SourceFile(layout, item) != path || !PathUtil.BytesEqual(updated, File.ReadAllBytes(path)))
            throw new ProjectConflictException("保存后工程文件又发生变化，请刷新核对。", afterWrite: true);
        return PathUtil.RelativePath(profile, backup);
    }

}
