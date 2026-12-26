using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// One index per scan. Manager.Items has always exposed a live mutable dictionary.
// Only callers taking that legacy reference opt into row-backed reads for the rest
// of this scan. Never keep a second, stale index beside a mutable one.
internal sealed class ThemeIndex
{
    private Dictionary<string, ThemeItem>? _items;
    private Dictionary<string, Row>? _rows;

    internal ThemeIndex(IEnumerable<ThemeItem> items) =>
        _items = items.ToDictionary(item => item.Id, StringComparer.Ordinal);

    internal static ThemeIndex FromRows(List<Row> rows) => new(rows);

    private ThemeIndex(List<Row> rows) =>
        _rows = rows.ToDictionary(row => (string)row["id"]!, StringComparer.Ordinal);

    internal Dictionary<string, Row> Export()
    {
        if (_rows != null) return _rows;
        _rows = _items!.ToDictionary(pair => pair.Key, pair => ThemeRows.Item(pair.Value), StringComparer.Ordinal);
        _items = null;
        return _rows;
    }

    internal List<Row> View() => _rows?.Values.ToList() ?? _items!.Values.Select(item => ThemeRows.Item(item)).ToList();

    internal bool ContainsKey(string key) => _rows?.ContainsKey(key) ?? _items!.ContainsKey(key);

    internal ThemeItem this[string key] => _rows == null ? _items![key] : ThemeRows.Read(_rows[key]);

    internal IEnumerable<ThemeItem> Values =>
        _rows == null ? _items!.Values : _rows.Values.Select(ThemeRows.Read);

    internal bool TryGetValue(string key, out ThemeItem item)
    {
        if (_rows == null) return _items!.TryGetValue(key, out item!);
        if (_rows.TryGetValue(key, out var row))
        {
            item = ThemeRows.Read(row);
            return true;
        }
        item = null!;
        return false;
    }
}
