using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Syntax;

namespace Wtm.Core;

/// <summary>
/// TOML 1.0 parser backed by Tomlyn (BSD-2-Clause, netstandard2.0).
/// Normalizes TomlTable / TomlTableArray / TomlArray into plain Dictionary/List
/// graphs for uniform handling and structural DeepEquals comparison.
/// </summary>
public static class TomlMini
{
    // A quoted single key can contain escapes or literal dots. A dotted path is a different key.
    internal static string? SimpleKey(KeySyntax? key) =>
        key?.DotKeys is { ChildrenCount: > 0 } ? null : KeyPart(key?.Key);

    internal static string? KeyPart(BareKeyOrStringValueSyntax? part) => part switch
    {
        BareKeySyntax bare => bare.Key?.Text,
        StringValueSyntax quoted => quoted.Value,
        _ => null
    };

    public static Dictionary<string, object?> Parse(string text)
    {
        var clean = text.StartsWith("\uFEFF", StringComparison.Ordinal) ? text.Substring(1) : text;
        try
        {
            var table = TomlSerializer.Deserialize<TomlTable>(clean)
                        ?? new TomlTable();
            return (Dictionary<string, object?>)ConvertValue(table)!;
        }
        catch (TomlException ex)
        {
            throw new InvalidDataException($"TOML 配置解析失败：{ex.Message}", ex);
        }
    }

    /// <summary>
    /// Encodes a string as a TOML 1.0 basic single-line string literal.
    /// Emits supplementary-plane Unicode (e.g. Emoji, CJK Ext-B+) as raw UTF-8
    /// rather than invalid UTF-16 surrogate escapes (\uD83C\uDF0A).
    /// </summary>
    public static string FormatString(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\b': sb.Append("\\b"); break;
                case '\t': sb.Append("\\t"); break;
                case '\n': sb.Append("\\n"); break;
                case '\f': sb.Append("\\f"); break;
                case '\r': sb.Append("\\r"); break;
                case '\x7f': sb.Append("\\u007f"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4"));
                    }
                    else if (char.IsHighSurrogate(c))
                    {
                        if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                            throw new ArgumentException("文本包含无效的 Unicode 代理字符。");
                        sb.Append(c);
                        sb.Append(value[++i]);
                    }
                    else if (char.IsLowSurrogate(c))
                    {
                        throw new ArgumentException("文本包含无效的 Unicode 代理字符。");
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    public static Dictionary<string, object?>? GetTable(Dictionary<string, object?> root, string key) =>
        root.TryGetValue(key, out var v) ? v as Dictionary<string, object?> : null;

    public static string? GetString(Dictionary<string, object?>? table, string key) =>
        table != null && table.TryGetValue(key, out var v) && v is string s ? s : null;

    public static bool DeepEquals(object? a, object? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        if (a is Dictionary<string, object?> da && b is Dictionary<string, object?> db)
        {
            if (da.Count != db.Count) return false;
            foreach (var kv in da)
            {
                if (!db.TryGetValue(kv.Key, out var vb) || !DeepEquals(kv.Value, vb))
                    return false;
            }
            return true;
        }
        if (a is List<object?> la && b is List<object?> lb)
        {
            if (la.Count != lb.Count) return false;
            for (int i = 0; i < la.Count; i++)
                if (!DeepEquals(la[i], lb[i])) return false;
            return true;
        }
        if (a is double d1 && b is double d2)
            return double.IsNaN(d1) && double.IsNaN(d2) || d1.Equals(d2);
        return a.Equals(b);
    }

    private static object? ConvertValue(object? value) => value switch
    {
        null => null,
        TomlTable table => ConvertTable(table),
        TomlTableArray tableArray => ConvertList(tableArray),
        TomlArray array => ConvertList(array),
        _ => value
    };

    private static Dictionary<string, object?> ConvertTable(TomlTable table)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var kv in table)
            dict[kv.Key] = ConvertValue(kv.Value);
        return dict;
    }

    private static List<object?> ConvertList(System.Collections.IEnumerable seq)
    {
        var list = new List<object?>();
        foreach (var item in seq)
            list.Add(ConvertValue(item));
        return list;
    }
}
