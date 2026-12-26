using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

/// <summary>
/// Membership, sorting and favorites. GroupFolders owns the folder tree and its structure.
/// </summary>
internal sealed class LibraryGroups
{
    private readonly Manager _session;

    internal LibraryGroups(Manager session) => _session = session;

    private IEnumerable<string> Members(long gid) =>
        _session.Db.Query("SELECT theme FROM members WHERE gid=? ORDER BY rowid", gid)
            .Select(r => r[0]?.ToString() ?? "");

    internal List<string> OrderedMemberIds(long gid) =>
        OrderMembers(Members(gid), Json.AsDict(_session.GetPref($"group.{gid}")));

    private static List<string> OrderMembers(IEnumerable<string> source, Row? prefs)
    {
        var order = prefs != null && prefs.TryGetValue("order", out var saved)
            ? (Json.AsArray(saved) ?? []).OfType<string>().ToList() : new List<string>();
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < order.Count; i++) rank[order[i]] = i;
        return source
            .Select((key, idx) => (Key: key, Idx: idx, Rank: rank.TryGetValue(key, out var r) ? r : rank.Count))
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Idx)
            .Select(x => x.Key)
            .ToList();
    }

    // Read all members and sort preferences in two queries, even for nested groups.
    internal List<Row> Snapshot()
    {
        var folders = new GroupFolders(_session);
        var groups = new List<Row>();
        var members = _session.Db.Query("SELECT gid,theme FROM members ORDER BY rowid")
            .ToLookup(row => (long)row[0]!, row => row[1]?.ToString() ?? "");
        var orders = _session.Db.Query("SELECT g.id,p.value FROM groups g JOIN prefs p ON p.key='group.' || g.id")
            .ToDictionary(row => (long)row[0]!, row => row[1] is string raw ? Json.Deserialize(raw) : null);
        foreach (var node in folders.Walk())
        {
            var id = (long)node["id"]!;
            orders.TryGetValue(id, out var order);
            var prefs = Json.AsDict(order);
            var merged = new Row(StringComparer.Ordinal)
            {
                ["id"] = id,
                ["name"] = node["name"]!.ToString()!,
                ["members"] = OrderMembers(members[id], prefs),
                ["sort"] = Json.GetString(prefs, "sort")
            };
            foreach (var kv in node) merged[kv.Key] = kv.Value;
            groups.Add(merged);
        }
        return groups;
    }

    internal bool SortGroup(long gid, string sort, List<string>? order)
    {
        if (_session.Db.QueryOne("SELECT name FROM groups WHERE id=?", gid) == null || !GroupFolders.IsSortMode(sort))
            throw new ArgumentException("分组或排序方式无效。");
        var members = OrderedMemberIds(gid);
        if (order != null)
        {
            if (sort != "custom" || order.Count != members.Count || !order.ToHashSet(StringComparer.Ordinal).SetEquals(members))
                throw new InvalidOperationException("分组成员已变化，请刷新后重试。");
            members = order;
        }
        _session.Db.RunInTransaction(() => _session.PutPref($"group.{gid}", new Row { ["sort"] = sort, ["order"] = members }));
        return true;
    }

    internal bool SetFolded(Row args)
    {
        var gid = Json.GetLong(args, "gid") ?? throw new ArgumentException("请选择分组。");
        var folded = Json.GetBool(args, "folded") ?? throw new ArgumentException("无效的分组折叠状态。");
        _session.Db.RunInTransaction(() =>
        {
            if (_session.Db.QueryOne("SELECT id FROM groups WHERE id=?", gid) == null)
                throw new InvalidOperationException("分组已不存在，请刷新。");
            if (folded) _session.PutPref($"foldedGroup.{gid}", true);
            else _session.Db.Execute("DELETE FROM prefs WHERE key=?", $"foldedGroup.{gid}");
        }, immediate: true);
        return true;
    }

    private void UpdateSavedOrder(long gid)
    {
        var prefs = Json.AsDict(_session.GetPref($"group.{gid}"));
        if (prefs == null) return;
        _session.PutPref($"group.{gid}", new Row
        {
            ["sort"] = Json.GetString(prefs, "sort"),
            ["order"] = OrderMembers(Members(gid), prefs)
        });
    }

    internal Row AddMembers(List<string> keys, long? gid, string name, long? parent)
    {
        if (keys.Count == 0 || keys.Any(k => !_session.Themes.ContainsKey(k)))
            throw new InvalidOperationException("所选主题已变化，请刷新后重试。");
        var unique = keys.Distinct(StringComparer.Ordinal).ToList();
        int added = 0;
        string finalName = name;

        _session.Db.RunInTransaction(() =>
        {
            if (!gid.HasValue)
            {
                finalName = name.Trim();
                if (finalName.Length is < 1 or > 32) throw new ArgumentException("分组名需要 1 至 32 个字。");
                gid = new GroupFolders(_session).Create(finalName, parent);
            }
            else
            {
                var row = _session.Db.QueryOne("SELECT name FROM groups WHERE id=?", gid.Value)
                          ?? throw new InvalidOperationException("分组已不存在，请刷新。");
                finalName = row[0]?.ToString() ?? "";
            }
            foreach (var k in unique)
                added += _session.Db.Execute("INSERT OR IGNORE INTO members(gid,theme) VALUES(?,?)", gid.Value, k);
            if (added > 0) UpdateSavedOrder(gid.Value);
        }, immediate: !gid.HasValue);

        return new Row(StringComparer.Ordinal)
        {
            ["state"] = _session.BuildLibrarySnapshot(),
            ["added"] = added,
            ["name"] = finalName
        };
    }

    // A removal can invalidate a running plan. Confirm its references under the switch gate.
    internal Row Edit(string op, Row args) =>
        op == "remove" ? SwitchGate.Enter(() => ApplyEdit(op, args)) : ApplyEdit(op, args);

    private Row ApplyEdit(string op, Row args)
    {
        var key = Json.GetString(args, "key");
        var gid = Json.GetLong(args, "gid");
        if (op is "favorite" or "member" && (key == null || !_session.Themes.ContainsKey(key)))
            throw new InvalidOperationException("找不到主题，请刷新列表。");
        if (op is "member" or "rename" or "remove" or "moveGroup" or "groupIcon" && (!gid.HasValue || _session.Db.QueryOne("SELECT id FROM groups WHERE id=?", gid.Value) == null))
            throw new InvalidOperationException("分组已不存在，请刷新。");
        string name = "";
        if (op is "create" or "rename")
        {
            name = (Json.GetString(args, "name") ?? "").Trim();
            if (name.Length is < 1 or > 32) throw new ArgumentException("分组名需要 1 至 32 个字。");
        }

        bool needsImmediate = op is "create" or "rename" or "moveGroup" or "orderGroups" or "groupIcon" or "remove";
        _session.Db.RunInTransaction(() =>
        {
            switch (op)
            {
                case "favorite":
                    if (Json.GetBool(args, "on") == true)
                        _session.Db.Execute("INSERT OR IGNORE INTO favorites VALUES(?)", key);
                    else
                        _session.Db.Execute("DELETE FROM favorites WHERE theme=?", key);
                    break;
                case "member":
                    if (Json.GetBool(args, "on") == true)
                        _session.Db.Execute("INSERT OR IGNORE INTO members VALUES(?,?)", gid!.Value, key);
                    else
                        _session.Db.Execute("DELETE FROM members WHERE gid=? AND theme=?", gid!.Value, key);
                    UpdateSavedOrder(gid!.Value);
                    break;
                case "create":
                    var created = new GroupFolders(_session).Create(name, Json.GetLong(args, "parent"));
                    if (key != null && _session.Themes.ContainsKey(key))
                        _session.Db.Execute("INSERT INTO members VALUES(?,?)", created, key);
                    break;
                case "moveGroup":
                    new GroupFolders(_session).Move(gid!.Value, Json.GetLong(args, "parent"));
                    break;
                case "orderGroups":
                    new GroupFolders(_session).Reorder(
                        Json.GetLong(args, "parent"),
                        Json.GetLongList(args, "previous"),
                        Json.GetLongList(args, "order"));
                    break;
                case "groupIcon":
                    new GroupFolders(_session).ChangeIcon(gid!.Value, Json.GetString(args, "icon") ?? "", Json.GetBool(args, "recursive") == true);
                    break;
                case "remove":
                    _session.Plans.CheckRemoval(gid!.Value, Json.GetStringList(args, "confirmed"));
                    new GroupFolders(_session).Remove(gid!.Value);
                    break;
                case "rename":
                    GroupFolders.Rename(_session, gid!.Value, name);
                    break;
                default:
                    throw new ArgumentException("不支持的操作");
            }
        }, immediate: needsImmediate);

        return _session.BuildLibrarySnapshot();
    }
}
