using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Wtm.Core;

/// <summary>
/// JSON helper backed by System.Text.Json (already bundled via Tomlyn).
/// Preserves Unicode and HTML characters verbatim to match Python json.dumps(..., ensure_ascii=False),
/// and normalizes deserialized values to plain Dictionary/List/string/bool/long/double/null.
/// </summary>
public static class Json
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        MaxDepth = 128
    };

    public static string Serialize(object? value) => JsonSerializer.Serialize(value, WriteOptions);
    internal static byte[] SerializeUtf8(object? value) => JsonSerializer.SerializeToUtf8Bytes(value, WriteOptions);

    public static object? Deserialize(string raw)
    {
        using var doc = JsonDocument.Parse(raw, ReadOptions);
        return ConvertElement(doc.RootElement);
    }

    // CLI drafts are user input. Reject ambiguous duplicate fields at any depth
    // without changing how the application reads earlier saved settings.
    internal static Dictionary<string, object?> ReadDraft(string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        static void Check(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array)
                foreach (var child in element.EnumerateArray()) Check(child);
            if (element.ValueKind != JsonValueKind.Object) return;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in element.EnumerateObject())
            {
                if (!names.Add(field.Name)) throw new ArgumentException("重复字段 " + field.Name);
                Check(field.Value);
            }
        }
        Check(doc.RootElement);
        return AsDict(ConvertElement(doc.RootElement)) ?? throw new ArgumentException("stdin 需要一份 JSON 方案对象。");
    }

    public static T Deserialize<T>(string raw) => JsonSerializer.Deserialize<T>(raw)!;

    private static object? ConvertElement(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => el.GetString(),
        JsonValueKind.Number => el.TryGetInt64(out var l) ? (object)l : el.GetDouble(),
        JsonValueKind.Array => ConvertArray(el),
        JsonValueKind.Object => ConvertObject(el),
        _ => null
    };

    private static List<object?> ConvertArray(JsonElement el)
    {
        var list = new List<object?>(el.GetArrayLength());
        foreach (var item in el.EnumerateArray())
            list.Add(ConvertElement(item));
        return list;
    }

    private static Dictionary<string, object?> ConvertObject(JsonElement el)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var prop in el.EnumerateObject())
            dict[prop.Name] = ConvertElement(prop.Value);
        return dict;
    }

    public static Dictionary<string, object?>? AsDict(object? value) =>
        value as Dictionary<string, object?>;

    public static object?[]? AsArray(object? value) => value switch
    {
        object?[] arr => arr,
        List<object?> list => list.ToArray(),
        System.Collections.ArrayList al => al.ToArray(),
        System.Collections.IList il => CopyList(il),
        _ => null
    };

    private static object?[] CopyList(System.Collections.IList list)
    {
        var arr = new object?[list.Count];
        list.CopyTo(arr, 0);
        return arr;
    }

    public static string? GetString(Dictionary<string, object?>? dict, string key)
    {
        if (dict == null || !dict.TryGetValue(key, out var val) || val == null) return null;
        return val is string s ? s : null;
    }

    public static bool? GetBool(Dictionary<string, object?>? dict, string key)
    {
        if (dict == null || !dict.TryGetValue(key, out var val) || val == null) return null;
        return val is bool b ? b : null;
    }

    internal static long? AsLong(object? value) => value switch
    {
        int i => i,
        long l => l,
        _ => null
    };

    public static long? GetLong(Dictionary<string, object?>? dict, string key) =>
        dict != null && dict.TryGetValue(key, out var value) ? AsLong(value) : null;

    internal static List<string> GetStringList(Dictionary<string, object?> args, string key)
    {
        var result = new List<string>();
        foreach (var item in ListItems(args, key)) result.Add(item?.ToString() ?? "");
        return result;
    }

    internal static List<long> GetLongList(Dictionary<string, object?> args, string key)
    {
        var result = new List<long>();
        foreach (var item in ListItems(args, key))
            result.Add(AsLong(item) ?? throw new ArgumentException("参数列表无效。"));
        return result;
    }

    private static object?[] ListItems(Dictionary<string, object?> args, string key)
    {
        if (!args.TryGetValue(key, out var raw) || raw == null) return [];
        return AsArray(raw) ?? throw new ArgumentException("参数列表无效。");
    }

    public static double? GetDouble(Dictionary<string, object?>? dict, string key)
    {
        if (dict == null || !dict.TryGetValue(key, out var val) || val == null) return null;
        return val switch
        {
            int i => i,
            long l => l,
            float f => f,
            double d => d,
            decimal m => (double)m,
            _ => null
        };
    }
}
