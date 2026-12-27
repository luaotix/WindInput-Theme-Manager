using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.PhraseCommands;
using static Wtm.Core.PhraseStore;

namespace Wtm.Core;

internal sealed class GroupPhraseImport(Manager lib, PhraseStore store)
{
    private PendingGroupImport? _pendingImport;

    private sealed record PendingGroupImport(
        string Token,
        long Gid,
        List<string> Keys,
        string Name,
        string Library,
        Row Prefs,
        Row? Old,
        Row Target,
        string Action,
        bool Recursive,
        List<long> Branch);

    private (Row? Old, int Others) Target(string code, string name, string library)
    {
        if (library != "") RequireLibrary(store.Libraries(), library);
        var rows = store.ReadCode(code, library);
        var matches = rows.Where(r => HasTitle(r, name)).ToList();
        if (matches.Count > 0)
        {
            var old = matches[0];
            if (matches.Count > 1 || Protected(old) || !IsGenerated(name, Value(old, "text")))
                throw new InvalidOperationException("同一编码下有同名短语，无法安全更新。请更换名称或编码。");
            return (old, rows.Count - 1);
        }
        return (null, rows.Count);
    }

    private (HashSet<string> Members, List<long> Branch) CheckMembers(long gid, List<string> keys, bool recursive)
    {
        var folders = new GroupFolders(lib);
        folders.Require(gid);
        var branch = recursive ? folders.Branch(gid) : new List<long> { gid };
        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in branch)
        {
            foreach (var r in lib.Db.Query("SELECT theme FROM members WHERE gid=?", folder))
                members.Add(r[0]?.ToString() ?? "");
        }
        var installed = members.Where(lib.IsInstalled).ToHashSet(StringComparer.Ordinal);
        if (installed.Count == 0 || keys.Count != installed.Count || !installed.SetEquals(keys))
            throw new InvalidOperationException("请刷新分组，确认已安装的主题后再导入。");
        if (string.IsNullOrEmpty(lib.Current) || lib.Room.Original != null)
            throw new InvalidOperationException("请先连接清风并退出试打。");
        return (members, branch);
    }

    internal Row Prepare(long gid, List<string> keys, string name, string code,
        int weight, int position, string sequence, bool recursive = false, string mode = "cycle", string library = "")
    {
        _pendingImport = null;
        code = code.Trim();
        ValidateTitle(name);
        ValidateCode(code);
        if (sequence != "current" && !GroupFolders.IsSortMode(sequence))
            throw new ArgumentException("轮换顺序无效。");

        var (_, branch) = CheckMembers(gid, keys, recursive);
        var text = Command(name, keys, mode);
        var (old, others) = Target(code, name, library);
        var target = new Row(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["text"] = text,
            ["enabled"] = true,
            ["weight"] = (long)weight,
            ["position"] = (long)position
        };
        var action = old == null ? "add"
            : SamePhrase(old, target) ? "same" : "update";
        if (action != "same") CheckWriteSize(old, target, library);
        // A group has no persistent link to a generated phrase. Warn before adding
        // a second copy, but never redirect an import based on the title alone.
        var otherLibraries = new List<string>();
        if (old == null)
        {
            foreach (var book in store.Libraries())
            {
                var other = Value(book, "name");
                if (other == library || Json.GetBool(book, "broken") == true) continue;
                if (store.ReadCode(code, other).Any(r => HasTitle(r, name))) otherLibraries.Add(other);
            }
        }

        var token = OperationToken.Create();
        var prefs = new Row(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["weight"] = weight,
            ["position"] = position,
            ["sequence"] = sequence,
            ["mode"] = mode
        };
        _pendingImport = new PendingGroupImport(token, gid, keys, name, library, prefs, old, target, action, recursive, branch);
        return new Row(StringComparer.Ordinal)
        {
            ["token"] = token,
            ["action"] = action,
            ["text"] = text,
            ["otherLibraries"] = otherLibraries,
            ["others"] = others
        };
    }

    internal Row Commit(string token, bool remember = false) => lib.Mutations.Run(() =>
    {
        var pending = _pendingImport;
        _pendingImport = null;
        if (pending == null || token != pending.Token)
            throw new InvalidOperationException("预览已变化，请重新确认。");

        var code = pending.Prefs["code"]!.ToString()!;
        var (members, currentBranch) = CheckMembers(pending.Gid, pending.Keys, pending.Recursive);
        if (!currentBranch.SequenceEqual(pending.Branch))
            throw new InvalidOperationException("分组层级已变化，请刷新后重新预览。");
        var (online, _) = lib.Wind.Listing();
        var inter = members.Intersect(online.Keys, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        if (!inter.SetEquals(pending.Keys))
            throw new InvalidOperationException("清风的安装列表已变化，请先刷新分组。");

        var currentOld = Target(code, pending.Name, pending.Library).Old;
        if (!PhraseDictEquals(pending.Old, currentOld))
            throw new InvalidOperationException("清风中的同名短语已变化，请重新确认。");

        var backup = pending.Action == "same" ? null : store.WriteChange(pending.Old, pending.Target,
            source: pending.Library, destination: pending.Library);

        if (remember)
            lib.Db.RunInTransaction(() => lib.PutPref("phraseDefaults", pending.Prefs));

        return new Row(StringComparer.Ordinal)
        {
            ["action"] = pending.Action,
            ["defaults"] = remember ? pending.Prefs : null,
            ["backup"] = backup
        };
    });
}
