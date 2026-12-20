using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Wtm.Core;

/// <summary>
/// Port of group_phrase.py. Generates and safely updates WindInput cycling command phrases.
/// </summary>
public sealed partial class GroupPhrase
{
    public static readonly string[] Sorts = ["custom", "updated", "name", "series", "version", "recent", "used"];

    public static Dictionary<string, object?> Defaults => new(StringComparer.Ordinal)
    {
        ["code"] = "wtm",
        ["weight"] = 1000,
        ["position"] = 0,
        ["sequence"] = "current",
        ["mode"] = "cycle"
    };

    private readonly Manager _lib;
    private PlanState? _plan;

    private sealed record PlanState(
        string Token,
        long Gid,
        List<string> Keys,
        string Name,
        Dictionary<string, object?> Prefs,
        Dictionary<string, object?>? Old,
        Dictionary<string, object?> Target,
        string Action,
        bool Recursive,
        List<long> Branch);

    public GroupPhrase(Manager lib) => _lib = lib;

    public static string Quote(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Any(c => c < 32))
            throw new ArgumentException("名称或主题 ID 为空或包含控制字符。");
        var sb = new StringBuilder("\"");
        foreach (var c in value)
        {
            if (c is '\\' or '"' or '{' or '}' or '$') sb.Append('\\');
            sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    public static string Command(string name, List<string> keys, string mode = "cycle")
    {
        if (keys.Count == 0) throw new ArgumentException("分组内没有已安装的主题。");
        if (keys.Any(k => string.IsNullOrEmpty(k) || k.Contains('|')))
            throw new ArgumentException("切换短语无法使用含竖线的主题 ID。");
        var ring = Quote("|" + string.Join("|", keys) + "|");
        if (mode == "random")
        {
            var caption = Quote(name);
            if (keys.Count == 1) return Command(name, keys);
            // Keep delimiters when removing the current ID, then count the remaining separators.
            var pool = $"replace({ring},concat(\"|\",config.get(\"ui.theme.name\"),\"|\"),\"|\")";
            var count = $"len(regex({pool},\"[^|]\",\"\"))";
            var index = $"calc(concat(num(concat(\"0x\",sub(uuid(),1,8)),10),\"%(\",{count},\"-1)+1\"))";
            return $"$CC({caption},ime.theme(split(trim({pool},\"|\"),\"|\",{index})))";
        }
        if (mode != "cycle") throw new ArgumentException("请选择有效的切换方式。");
        return $"$CC({Quote(name)}, ime.theme(default(split(split({ring}, concat(\"|\", config.get(\"ui.theme.name\"), \"|\"), 2), \"|\", 1), {Quote(keys[0])})))";
    }

    public static bool IsGenerated(string name, string text) =>
        ParseTheme(text) is { Mode: "cycle" or "random" } parsed && parsed.Name == name;

    private (Dictionary<string, object?>? Old, int Others) Target(string code, string name)
    {
        var rows = ReadCode(code);
        var matches = rows.Where(r => HasTitle(r, name)).ToList();
        if (matches.Count > 0)
        {
            var old = matches[0];
            bool isSystem = Json.GetBool(old, "isSystem") == true;
            bool overridesSystem = Json.GetBool(old, "overridesSystem") == true;
            var oldText = Json.GetString(old, "text") ?? "";
            if (matches.Count > 1 || isSystem || overridesSystem || !IsGenerated(name, oldText))
                throw new InvalidOperationException("同一编码下有同名短语，无法安全更新。请更换名称或编码。");
            return (old, rows.Count - 1);
        }
        return (null, rows.Count);
    }

    private (HashSet<string> Members, List<long> Branch) CheckMembers(long gid, List<string> keys, bool recursive)
    {
        var folders = new GroupFolders(_lib);
        folders.Require(gid);
        var branch = recursive ? folders.Branch(gid) : new List<long> { gid };
        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in branch)
        {
            foreach (var r in _lib.Db.Query("SELECT theme FROM members WHERE gid=?", folder))
                members.Add(r[0]?.ToString() ?? "");
        }
        var installed = members.Where(_lib.IsInstalled).ToHashSet(StringComparer.Ordinal);
        if (installed.Count == 0 || keys.Count != installed.Count || !installed.SetEquals(keys))
            throw new InvalidOperationException("请刷新分组，确认已安装的主题后再导入。");
        if (string.IsNullOrEmpty(_lib.Current) || _lib.Room.Original != null)
            throw new InvalidOperationException("请先连接清风并退出试打。");
        return (members, branch);
    }

    public Dictionary<string, object?> Prepare(long gid, List<string> keys, string name, string code, int weight, int position, string sequence, bool recursive = false, string mode = "cycle")
    {
        _plan = null;
        code = code.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64)
            throw new ArgumentException("请输入 1 至 64 个字的短语名称。");
        ValidateCode(code);
        if (sequence != "current" && !Sorts.Contains(sequence, StringComparer.Ordinal))
            throw new ArgumentException("轮换顺序无效。");

        var (_, branch) = CheckMembers(gid, keys, recursive);
        var text = Command(name, keys, mode);
        var (old, others) = Target(code, name);
        var target = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["text"] = text,
            ["enabled"] = true,
            ["weight"] = (long)weight,
            ["position"] = (long)position
        };
        var action = old == null ? "add"
            : SamePhrase(old, target) ? "same" : "update";
        if (action != "same") CheckWriteSize(old, target);

        var token = RandomHex16();
        var prefs = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["weight"] = weight,
            ["position"] = position,
            ["sequence"] = sequence,
            ["mode"] = mode
        };
        _plan = new PlanState(token, gid, keys, name, prefs, old, target, action, recursive, branch);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["token"] = token,
            ["action"] = action,
            ["text"] = text,
            ["others"] = others
        };
    }

    public Dictionary<string, object?> Commit(string token, bool remember = false) => SwitchGate.Enter(() =>
    {
        SwitchGate.Check(_lib);
        var plan = _plan;
        _plan = null;
        if (plan == null || token != plan.Token)
            throw new InvalidOperationException("预览已变化，请重新确认。");

        var code = plan.Prefs["code"]!.ToString()!;
        var (members, currentBranch) = CheckMembers(plan.Gid, plan.Keys, plan.Recursive);
        if (!currentBranch.SequenceEqual(plan.Branch))
            throw new InvalidOperationException("分组层级已变化，请刷新后重新预览。");
        var (online, _) = _lib.Wind.Listing();
        var inter = members.Intersect(online.Keys, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        if (!inter.SetEquals(plan.Keys))
            throw new InvalidOperationException("清风的安装列表已变化，请先刷新分组。");

        var currentOld = Target(code, plan.Name).Old;
        if (!PhraseDictEquals(plan.Old, currentOld))
            throw new InvalidOperationException("清风中的同名短语已变化，请重新确认。");

        var backup = plan.Action == "same" ? null : WriteChange(plan.Old, plan.Target);

        if (remember)
            _lib.Db.RunInTransaction(() => _lib.PutPref("phraseDefaults", plan.Prefs));

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["action"] = plan.Action,
            ["defaults"] = remember ? plan.Prefs : null,
            ["backup"] = backup
        };
    });

    private static bool SamePhrase(Dictionary<string, object?> row, Dictionary<string, object?> target) =>
        Json.GetString(row, "code") == Json.GetString(target, "code")
        && Json.GetString(row, "text") == Json.GetString(target, "text")
        && Json.GetBool(row, "enabled") == Json.GetBool(target, "enabled")
        && Json.GetLong(row, "weight") == Json.GetLong(target, "weight")
        && Json.GetLong(row, "position") == Json.GetLong(target, "position");

    private static bool PhraseDictEquals(Dictionary<string, object?>? a, Dictionary<string, object?>? b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        return Json.Serialize(a) == Json.Serialize(b);
    }

    internal static string RandomHex16()
    {
        var buf = new byte[16];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(buf);
        return PathUtil.ToHex(buf);
    }
}
