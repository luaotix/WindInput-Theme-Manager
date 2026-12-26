using System;
using System.Collections.Generic;
using System.Linq;

namespace Wtm.Core;

// Resolves dynamic source choices against one catalog and the current local library.
internal sealed class PlanSources(Manager library)
{
    // 侧栏和所有方案编辑入口只提供当前模式可选的来源。旧方案的执行和试算仍按原署名匹配。
    private static readonly Dictionary<string, string> SourceNames = new()
    {
        ["all"] = "全部已安装主题",
        ["mine"] = "我的作品",
        ["fav"] = "我的收藏",
        ["group"] = "我的分组",
        ["author"] = "主题作者",
        ["series"] = "主题系列"
    };
    internal Dictionary<string, string> AvailableSources() =>
        SourceNames.Where(pair => pair.Key != "mine" || library.Creator).ToDictionary(pair => pair.Key, pair => pair.Value);

    internal static bool Known(string scope) => SourceNames.ContainsKey(scope);
    internal bool HasAuthor => library.Author.Trim().Length != 0;
    internal bool AllSourcesAvailable => library.Creator;
    internal GroupFolders ReadFolders() => new(library);

    internal string DirectName(string scope, string value) => scope switch
    {
        "group" => "分组 · " + ReadFolders().Require(long.Parse(value)).Name,
        "author" => "作者 · " + value,
        "series" => "系列 · " + value,
        "mine" when !library.Creator => "按制作者署名",
        "mine" or "fav" or "all" => SourceNames[scope],
        _ => throw new ArgumentException("主题来源无效。")
    };

    internal DrawData ReadDraw(List<string> keys, ThemeCatalogSnapshot catalog, params DrawSettings[] settings) =>
        DrawData.Read(library, keys, catalog, settings);

    internal List<string> Pool(PlanSource filter, ThemeCatalogSnapshot catalog)
    {
        var source = filter.Scope;
        var value = filter.Value;
        var tags = filter.Tags;
        var eligible = catalog.Items.Where(t => t.Installed != false && t.Id.Length > 0
            && (tags.Length == 0 || !tags.Except(t.Tags, StringComparer.Ordinal).Any()));
        if (source == "mine")
        {
            if (!HasAuthor) throw new InvalidOperationException("请先在制作模式的工作区设置制作者名字。");
            eligible = eligible.Where(t => t.IsMine(library.Author));
        }
        else if (source == "fav")
        {
            var favorites = new HashSet<string>(library.Db.Query("SELECT theme FROM favorites").Select(r => (string)r[0]!), StringComparer.Ordinal);
            eligible = eligible.Where(t => favorites.Contains(t.Id));
        }
        else if (source is "author" or "series")
            eligible = eligible.Where(t => string.Equals((source == "author" ? t.Author : t.Series).Trim(), value, StringComparison.OrdinalIgnoreCase));
        else if (source == "group")
        {
            var folders = ReadFolders();
            var gid = long.Parse(value);
            folders.Require(gid);
            var groups = filter.Recursive ? folders.Branch(gid) : new List<long> { gid };
            var allowed = new HashSet<string>(eligible.Select(t => t.Id), StringComparer.Ordinal);
            return groups.SelectMany(id => library.OrderedMemberIds(id)).Where(allowed.Contains).Distinct(StringComparer.Ordinal).ToList();
        }
        else if (source != "all") throw new InvalidOperationException("主题来源无效。");
        return eligible.Select(t => t.Id).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
    }
}
