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

    public static long? GetLong(Dictionary<string, object?>? dict, string key)
    {
        if (dict == null || !dict.TryGetValue(key, out var val) || val == null) return null;
        return val switch
        {
            int i => i,
            long l => l,
            _ => null
        };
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
