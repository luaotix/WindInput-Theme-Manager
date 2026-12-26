using System;
using System.Collections.Generic;
using System.Linq;

namespace Wtm.Core;

/// <summary>
/// Stores up to 3 levels of group folders and icons
/// in prefs while keeping the flat groups/members tables readable by older versions.
/// </summary>
public sealed class GroupFolders
{
    public const int MaxLevels = 3;

    internal static bool IsSortMode(string mode) =>
        mode is "custom" or "updated" or "name" or "series" or "version" or "recent" or "used";

    public static readonly HashSet<string> Icons = new(StringComparer.Ordinal)
    {
        "default", "blue", "jade", "amber", "rose", "lilac",
        "breeze", "moon", "dawn", "hills", "leaf", "petals",
        "star", "heart", "palette", "film", "notes", "game"
    };

    public sealed class Node
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public long? Parent { get; set; }
        public string Icon { get; set; } = "default";
    }

    private readonly Manager _lib;
    private readonly Dictionary<long, Node> _nodes = new();
    private readonly Dictionary<long, List<long>> _children = new();
    private readonly List<long> _rootChildren = new();

    public GroupFolders(Manager lib)
    {
        _lib = lib;
        var rows = lib.Db.Query("""
            SELECT g.id, g.name, p.value FROM groups g
            LEFT JOIN prefs p ON p.key = 'folder.' || g.id ORDER BY g.id
            """);
        foreach (var row in rows)
        {
            long gid = Convert.ToInt64(row[0]);
            var name = row[1]?.ToString() ?? "";
            var raw = row[2] as string;
            var meta = !string.IsNullOrEmpty(raw) ? Json.AsDict(Json.Deserialize(raw!)) : null;
            var parent = Json.GetLong(meta, "parent");
            var icon = Json.GetString(meta, "icon");
            _nodes[gid] = new Node
            {
                Id = gid,
                Name = name,
                Parent = parent,
                Icon = icon != null && Icons.Contains(icon) ? icon : "default"
            };
        }

        foreach (var node in _nodes.Values)
        {
            if (node.Parent.HasValue && !_nodes.ContainsKey(node.Parent.Value))
                node.Parent = null;
        }
        foreach (var node in _nodes.Values)
        {
            int depth = 0;
            var cur = node.Parent;
            while (cur.HasValue)
            {
                if (cur.Value == node.Id || depth >= MaxLevels - 1)
                {
                    node.Parent = null;
                    break;
                }
                depth++;
                cur = _nodes[cur.Value].Parent;
            }
            ChildrenOf(node.Parent).Add(node.Id);
        }

        var orderArr = Json.AsArray(lib.GetPref("folderOrder")) ?? [];
        var rank = new Dictionary<long, int>();
        for (int i = 0; i < orderArr.Length; i++)
        {
            if (orderArr[i] is int iv) rank[iv] = i;
            else if (orderArr[i] is long lv) rank[lv] = i;
        }
        int fallback = orderArr.Length;
        SortSiblings(_rootChildren, rank, fallback);
        foreach (var list in _children.Values) SortSiblings(list, rank, fallback);
    }

    private static void SortSiblings(List<long> list, Dictionary<long, int> rank, int fallback)
    {
        var ordered = list
            .Select((id, idx) => (Id: id, Idx: idx, Rank: rank.TryGetValue(id, out var r) ? r : fallback))
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Idx)
            .Select(x => x.Id)
            .ToList();
        list.Clear();
        list.AddRange(ordered);
    }

    private List<long> ChildrenOf(long? parent)
    {
        if (!parent.HasValue) return _rootChildren;
        if (!_children.TryGetValue(parent.Value, out var list))
        {
            list = new List<long>();
            _children[parent.Value] = list;
        }
        return list;
    }

    private void SaveOrder() => _lib.PutPref("folderOrder", Walk().Select(n => n["id"]).ToList());

    public Node Require(long? gid)
    {
        if (!gid.HasValue || !_nodes.TryGetValue(gid.Value, out var node))
            throw new ArgumentException("分组已不存在，请刷新。");
        return node;
    }

    public IEnumerable<Dictionary<string, object?>> Walk(long? parent = null, List<long>? ancestors = null)
    {
        var anc = ancestors ?? new List<long>();
        foreach (var gid in ChildrenOf(parent).ToList())
        {
            var n = _nodes[gid];
            yield return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["id"] = n.Id,
                ["name"] = n.Name,
                ["parent"] = n.Parent,
                ["icon"] = n.Icon,
                ["ancestors"] = new List<long>(anc)
            };
            var nextAnc = new List<long>(anc) { gid };
            foreach (var child in Walk(gid, nextAnc)) yield return child;
        }
    }

    public List<long> Branch(long gid)
    {
        Require(gid);
        var list = new List<long> { gid };
        list.AddRange(Walk(gid).Select(n => (long)n["id"]!));
        return list;
    }

    public void Reorder(long? parent, List<long> previous, List<long> order)
    {
        if (parent.HasValue) Require(parent);
        var siblings = ChildrenOf(parent);
        if (!previous.SequenceEqual(siblings) || !order.OrderBy(x => x).SequenceEqual(siblings.OrderBy(x => x)))
            throw new InvalidOperationException("分组顺序已变化，请刷新后重试。");
        siblings.Clear();
        siblings.AddRange(order);
        SaveOrder();
    }

    private void SaveMeta(long gid, long? parent, string icon)
    {
        var key = $"folder.{gid}";
        if (!parent.HasValue && icon == "default")
            _lib.Db.Execute("DELETE FROM prefs WHERE key=?", key);
        else
            _lib.PutPref(key, new Dictionary<string, object?> { ["parent"] = parent, ["icon"] = icon });
    }

    private void CheckDestination(long? parent, long? gid = null)
    {
        int depth = 0;
        var cur = parent;
        while (cur.HasValue)
        {
            if (gid.HasValue && cur.Value == gid.Value)
                throw new ArgumentException("不能移入自身或自己的子文件夹。");
            cur = Require(cur).Parent;
            depth++;
        }
        int height = 1;
        if (gid.HasValue)
        {
            int maxSub = Walk(gid.Value).Select(n => ((List<long>)n["ancestors"]!).Count + 1).DefaultIfEmpty(0).Max();
            height += maxSub;
        }
        if (depth + height > MaxLevels)
            throw new ArgumentException("我的分组最多支持三级文件夹。");
    }

    // Use the table's own collation, including for case-only renames. The caller owns the write transaction.
    private static void CheckName(Manager library, string name, long? current = null)
    {
        var match = library.Db.QueryOne("SELECT id FROM groups WHERE name=?", name);
        if (match != null && (long)match[0]! != current)
            throw new InvalidOperationException("已经有同名分组了，请换一个名称。");
    }

    internal static void Rename(Manager library, long gid, string name)
    {
        CheckName(library, name, gid);
        library.Db.Execute("UPDATE groups SET name=? WHERE id=?", name, gid);
    }

    public long Create(string name, long? parent)
    {
        CheckDestination(parent);
        CheckName(_lib, name);
        _lib.Db.Execute("INSERT INTO groups(name) VALUES(?)", name);
        long gid = _lib.Db.LastInsertRowId();
        if (parent.HasValue) SaveMeta(gid, parent, "default");
        return gid;
    }

    public void Move(long gid, long? parent)
    {
        var node = Require(gid);
        CheckDestination(parent, gid);
        if (parent == node.Parent) return;
        SaveMeta(gid, parent, node.Icon);
        ChildrenOf(node.Parent).Remove(gid);
        ChildrenOf(parent).Add(gid);
        SaveOrder();
    }

    public void ChangeIcon(long gid, string icon, bool recursive = false)
    {
        if (!Icons.Contains(icon)) throw new ArgumentException("请选择有效的分组图标。");
        foreach (var id in recursive ? Branch(gid) : new List<long> { gid })
            SaveMeta(id, Require(id).Parent, icon);
    }

    public void Remove(long gid)
    {
        var parent = Require(gid).Parent;
        var kids = ChildrenOf(gid).ToList();
        foreach (var child in kids)
            SaveMeta(child, parent, _nodes[child].Icon);
        var siblings = ChildrenOf(parent);
        int idx = siblings.IndexOf(gid);
        if (idx >= 0)
        {
            siblings.RemoveAt(idx);
            siblings.InsertRange(idx, kids);
        }
        SaveOrder();
        _lib.Db.Execute("DELETE FROM groups WHERE id=?", gid);
        _lib.Db.Execute("DELETE FROM prefs WHERE key IN (?,?,?)", $"group.{gid}", $"folder.{gid}", $"foldedGroup.{gid}");
    }
}
