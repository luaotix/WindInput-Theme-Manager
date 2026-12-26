using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace Wtm.Core;

/// <summary>Read original text, never serialize the parsed model over an author's file.</summary>
public static class ThemeConfig
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static string Source(Workspace layout, WindClient wind, ThemeItem item)
    {
        if (item.Project?.Editable != true)
            throw new InvalidOperationException("请在制作模式下选择可编辑的主题工程。");
        var path = ProjectMeta.SourceFile(layout, item);
        if (PathUtil.IsRelativeTo(path, wind.UserThemesDir) ||
            PathUtil.IsRelativeTo(path, Path.Combine(wind.DataDir, "themes")) ||
            layout.Roots.Any(r => (r.Key is "archive" or "packages") && PathUtil.IsRelativeTo(path, r.Value)))
            throw new InvalidOperationException("安装、内置、停做和成品目录中的配置不可修改。请检查工作区。");
        return path;
    }

    private static byte[] ReadBytes(string path)
    {
        if (!PathUtil.IsDirectPath(path) || !File.Exists(path))
            throw new InvalidOperationException("找不到 theme.toml，或配置指向了链接。请刷新主题库。");
        if (PathUtil.FileSize(path) > MaxBytes) throw new InvalidDataException("配置超过 4 MiB，无法在此打开。");
        return File.ReadAllBytes(path);
    }

    // Source offsets in the WebView textarea are UTF-16 offsets with LF line breaks.
    private static string Plain(byte[] raw) => PathUtil.DecodeUtf8Strict(raw).Replace("\r\n", "\n");

    public static Dictionary<string, object?> Read(Workspace? layout, WindClient wind,
        Dictionary<string, object?> item, Dictionary<string, object?> args) =>
        Read(layout, wind, ThemeRows.Read(item), args);

    internal static Dictionary<string, object?> Read(Workspace? layout, WindClient wind,
        ThemeItem item, Dictionary<string, object?> args)
    {
        bool editable = layout != null && item.Project?.IsSource == true;
        string path;
        if (editable) path = Source(layout!, wind, item);
        else
        {
            if (item.Installed != true) throw new InvalidOperationException("这款主题没有可查看的配置文件。");
            var root = item.Builtin ? Path.Combine(wind.DataDir, "themes") : wind.UserThemesDir;
            path = Path.Combine(WindClient.InstalledPath(root, item.Id), "theme.toml");
        }

        var raw = ReadBytes(path);
        var revision = PathUtil.Sha256Hex(raw);
        var original = Plain(raw);
        var text = original;
        if (editable && Json.GetString(args, "revision") is string pending)
        {
            if (pending != revision) throw Changed();
            text = Plain(ProjectMeta.Rewrite(raw, Json.GetString(args, "description") ?? "", Json.GetString(args, "tags") ?? "", ProjectMeta.RequestedTerms(args)));
        }
        return new()
        {
            ["editable"] = editable, ["text"] = text, ["original"] = original,
            ["source"] = PathUtil.Sha256Hex(path), ["revision"] = revision,
            ["created"] = ThemeScanner.CreatedMs(path), ["modified"] = PathUtil.MtimeMs(path),
            ["analysis"] = Inspect(text)
        };
    }

    private static ProjectConflictException Changed() =>
        new("工程文件或路径已变化，未覆盖。请先复制要保留的内容，再重新读取 TOML。");

    public static Dictionary<string, object?> Save(string profile, Workspace layout, WindClient wind,
        Dictionary<string, object?> item, Dictionary<string, object?> args) =>
        Save(profile, layout, wind, ThemeRows.Read(item), args);

    internal static Dictionary<string, object?> Save(string profile, Workspace layout, WindClient wind,
        ThemeItem item, Dictionary<string, object?> args)
    {
        var path = Source(layout, wind, item);
        var raw = ReadBytes(path);
        if (Json.GetString(args, "source") != PathUtil.Sha256Hex(path) ||
            Json.GetString(args, "revision") != PathUtil.Sha256Hex(raw)) throw Changed();
        var text = Json.GetString(args, "text") ?? throw new ArgumentException("缺少待保存的配置。");
        if (text.Contains('\r') || text.StartsWith("\uFEFF", StringComparison.Ordinal))
            throw new ArgumentException("请移除重复的文件头或单独的回车字符。");
        if (Utf8.GetByteCount(text) > MaxBytes) throw new InvalidDataException("配置超过 4 MiB。");
        var before = PathUtil.DecodeUtf8Strict(raw);
        var prior = TomlMini.GetTable(TomlMini.Parse(before), "meta");
        if (TomlMini.GetString(prior, "name") != item.Id ||
            (TomlMini.GetString(prior, "version") ?? "") != item.Project!.Version) throw Changed();
        var updated = ProjectMeta.Encode(raw, RestoreLines(before, text));
        if (updated.Length > MaxBytes) throw new InvalidDataException("配置超过 4 MiB。");
        var stamp = Json.GetString(args, "packageStamp");
        var changed = !PathUtil.BytesEqual(updated, raw);
        if (!changed && stamp == null) return new() { ["changed"] = false };

        var config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(updated));
        var meta = TomlMini.GetTable(config, "meta") ?? throw new InvalidDataException("请保留 [meta] 段。");
        if (TomlMini.GetString(meta, "name") != item.Id)
            throw new InvalidDataException("请保留原来的 meta.name。工程更名还需要同步目录、素材和索引。");
        var version = TomlMini.GetString(meta, "version");
        if (version != TomlMini.GetString(prior, "version") &&
            (!Regex.IsMatch(version ?? "", @"\A[0-9]+\.[0-9]+\.[0-9]+\z") || !Version.TryParse(version, out _)))
            throw new InvalidDataException("新版号请使用三段数字，例如 1.0.1。");
        meta.TryGetValue("description", out var description);
        if (DescriptionProblem(description) is string warning)
            throw new InvalidDataException(warning);
        if (meta.TryGetValue("tags", out var tags) &&
            !(prior != null && prior.TryGetValue("tags", out var old) && TomlMini.DeepEquals(tags, old)))
        {
            if (tags is not string s) throw new InvalidDataException("meta.tags 请使用字符串。");
            ProjectMeta.NormalizeTags(s);
        }
        // 原文与作品介绍共用草稿。保留未改动的旧字段，向成品包同步时再校验完整协议。
        var terms = ProjectMeta.Terms(meta);
        if (prior == null || !TomlMini.DeepEquals(terms, ProjectMeta.Terms(prior)))
            ProjectMeta.ValidateTerms(terms);
        Dictionary<string, object?> SaveProject()
        {
            if (!changed) return new() { ["changed"] = false };
            var backup = ProjectMeta.Commit(profile, layout, item, path, raw, updated);
            return new() { ["changed"] = true, ["backup"] = backup, ["revision"] = PathUtil.Sha256Hex(updated),
                ["created"] = ThemeScanner.CreatedMs(path), ["modified"] = PathUtil.MtimeMs(path) };
        }
        return stamp == null ? SaveProject() : PackageMetadata.Save(profile, layout, wind, item, stamp, updated, SaveProject);
    }

    private static string? DescriptionProblem(object? value) => value is null or string
        ? ProjectMeta.DescriptionWarning((string?)value ?? "") : "meta.description 请使用字符串。";

    private static string RestoreLines(string before, string text)
    {
        if (!before.Contains("\r\n")) return text;
        if (!before.Replace("\r\n", "").Contains('\n')) return text.Replace("\n", "\r\n");
        // Mixed source: retain each existing separator for line edits, including trailing blank lines.
        var old = before.Split('\n');
        var lines = text.Split('\n');
        var fallback = old.Count(v => v.EndsWith("\r", StringComparison.Ordinal)) * 2 >= old.Length ? "\r\n" : "\n";
        var result = new StringBuilder(text.Length);
        int suffix = 0;
        while (suffix < Math.Min(old.Length, lines.Length) &&
               old[old.Length - 1 - suffix].TrimEnd('\r') == lines[lines.Length - 1 - suffix]) suffix++;
        for (int i = 0; i < lines.Length; i++)
        {
            result.Append(lines[i]);
            if (i == lines.Length - 1) break;
            int j = i >= lines.Length - suffix ? i + old.Length - lines.Length : i;
            result.Append(j >= old.Length - 1 ? fallback : old[j].EndsWith("\r", StringComparison.Ordinal) ? "\r\n" : "\n");
        }
        return result.ToString();
    }

    // Intervals refer to original text, not to HTML or to normalized TOML values.
    public static object Inspect(string text)
    {
        if (Utf8.GetByteCount(text) > MaxBytes) throw new InvalidDataException("配置超过 4 MiB。");
        var tree = SyntaxParser.Parse(text, "theme.toml", true);
        var diagnostic = tree.Diagnostics.FirstOrDefault(d => d.Kind == DiagnosticMessageKind.Error);
        if (diagnostic != null)
            return new { error = diagnostic.Message, row = diagnostic.Span.Start.Line + 1, column = diagnostic.Span.Start.Column + 1 };
        var marks = new List<object[]>();
        var tables = new List<object>();
        object? description = null;
        bool metadataNeedsSource = false;
        void Mark(SourceSpan span, string kind)
        {
            int start = span.Start.Offset, length = span.Length;
            if (start >= 0 && length > 0 && start <= text.Length - length)
                marks.Add([start, length, kind]);
        }
        void Comments(List<SyntaxTrivia>? list)
        {
            if (list == null) return;
            foreach (var trivia in list) if (trivia.Kind == TokenKind.Comment) Mark(trivia.Span, "comment");
        }
        void Walk(SyntaxNode? node)
        {
            if (node == null) return;
            Comments(node.LeadingTrivia);
            Comments(node.TrailingTrivia);
            var kind = node.Kind switch
            {
                SyntaxKind.Key => "key",
                SyntaxKind.String => "string",
                SyntaxKind.Boolean => "bool",
                SyntaxKind.Float or SyntaxKind.Integer or SyntaxKind.LocalDate or SyntaxKind.LocalDateTime or
                    SyntaxKind.LocalTime or SyntaxKind.OffsetDateTimeByNumber or SyntaxKind.OffsetDateTimeByZ => "number",
                _ => null
            };
            if (kind != null && !(node is KeySyntax && node.Parent is TableSyntaxBase))
                Mark(node.Span, kind);
            for (int i = 0; i < node.ChildrenCount; i++) Walk(node.GetChild(i));
        }
        Walk(tree);
        foreach (var table in tree.Tables)
        {
            var start = table.OpenBracket!.Span.Start;
            int end = table.CloseBracket!.Span.End.Offset + 1;
            bool array = table.Kind == SyntaxKind.TableArray;
            marks.Add([start.Offset, end - start.Offset, array ? "array" : "table"]);
            var name = TomlMini.SimpleKey(table.Name) ?? table.Name!.ToString().Trim();
            // A child table occupies the same key as a plain field. Never offer to insert it again.
            if (TomlMini.KeyPart(table.Name?.Key) == "meta" &&
                TomlMini.KeyPart(table.Name?.DotKeys?.FirstOrDefault()?.Key) is "description" or "tags" or "license" or "license_text" or "license_url")
                metadataNeedsSource = true;
            var fields = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var pair in table.Items)
            {
                var key = TomlMini.SimpleKey(pair.Key);
                if (name == "meta" && key == null && TomlMini.KeyPart(pair.Key?.Key) is "description" or "tags" or "license" or "license_text" or "license_url")
                    metadataNeedsSource = true;
                if (key is not ("description" or "tags" or "license" or "license_text" or "license_url" or "font_family" or "font_size" or "font_weight")) continue;
                var value = pair.Value!;
                var span = value.Span;
                if (!array && name == "meta" && key == "description" && value is StringValueSyntax desc)
                    description = desc.Value;
                fields[key] = new { keyStart = pair.Key!.Span.Offset, start = span.Offset, length = span.Length,
                    value = value is StringValueSyntax literal ? literal.Value : text.Substring(span.Offset, span.Length),
                    kind = value.Kind.ToString() };
            }
            var add = text.IndexOf('\n', end);
            tables.Add(new { name, array, row = start.Line + 1, add = add < 0 ? text.Length : add, fields });
        }
        // Dotted paths, inline tables and non-string values need semantic lookup.
        if (description == null)
        {
            try { TomlMini.GetTable(TomlMini.Parse(text), "meta")?.TryGetValue("description", out description); }
            catch (InvalidDataException ex) { return new { error = ex.Message }; }
        }
        return new { marks, tables, metadataNeedsSource, descriptionWarning = DescriptionProblem(description) };
    }
}
