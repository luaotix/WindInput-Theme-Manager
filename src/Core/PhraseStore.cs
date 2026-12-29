using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.PhraseCommands;

namespace Wtm.Core;

// At least one mutating request was attempted. The client may already have
// applied it even if a later verification or removal failed.
internal sealed class PhraseWriteException(string message, Exception cause) : InvalidOperationException(message, cause);

// Storage operations always read the selected client. No page handles or pending edits live here.
internal sealed class PhraseStore(LibrarySettings settings, string profile, BackupStorage storage)
{
    internal List<Row> Libraries()
    {
        var list = settings.Wind.Phrase("phraseLibs.list", new());
        var rows = Json.AsArray(list.TryGetValue("items", out var items) ? items : null)
            ?? throw new InvalidOperationException("清风短语分库列表无效，请刷新。");
        var result = new List<Row> { new() { ["name"] = "", ["enabled"] = true } };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var obj in rows)
        {
            var row = Json.AsDict(obj);
            var name = Json.GetString(row, "name");
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name!) || Json.GetBool(row,"broken") is not bool broken)
                throw new InvalidOperationException("清风短语分库信息不完整，请刷新。");
            result.Add(new() { ["name"] = name, ["broken"] = broken, ["enabled"] = Json.GetBool(row,"enabled") == true,
                ["restricted"] = row!.TryGetValue("offSchemas", out var off) && Json.AsArray(off)?.Length > 0 });
        }
        return result;
    }

    internal IEnumerable<Row> ReadRows(string prefix, string library = "")
    {
        int offset = 0;
        long? expected = null;
        while (true)
        {
            var args = new Row { ["prefix"] = prefix, ["offset"] = offset, ["limit"] = 100 };
            if (library != "") args["name"] = library;
            var page = settings.Wind.Phrase(library == "" ? "phrase.listUser" : "phraseLibs.entries", args);
            var items = Json.AsArray(page.TryGetValue("items", out var rows) ? rows : null);
            var total = Json.GetLong(page, "total");
            if (items == null || total == null || total < 0 || (expected != null && total != expected)
                || offset + items.Length > total || (items.Length == 0 && offset < total))
                throw new InvalidOperationException("清风短语列表已变化或返回不完整，请刷新。");
            expected = total;
            foreach (var obj in items)
                yield return Json.AsDict(obj) ?? throw new InvalidOperationException("清风短语内容无效。");
            offset += items.Length;
            if (offset == total) yield break;
        }
    }

    internal static void RequireLibrary(IEnumerable<Row> libraries, string name)
    {
        if (!libraries.Any(x => Value(x, "name") == name && Json.GetBool(x, "broken") != true))
            throw new InvalidOperationException("短语词库已变化或无法使用，请刷新后再操作。");
    }

    internal IEnumerable<(Row Library, Row Phrase)> ReadAll(IEnumerable<Row> libraries)
    {
        foreach (var library in libraries)
        {
            if (Json.GetBool(library, "broken") == true) continue;
            foreach (var row in ReadRows("", Value(library, "name"))) yield return (library, row);
        }
    }

    internal List<Row> ReadCode(string code, string library = "") =>
        ReadRows(code, library).Where(x => Value(x, "code") == code).ToList();

    internal static bool SamePhrase(Row row, Row target) =>
        Json.GetString(row, "code") == Json.GetString(target, "code")
        && Json.GetString(row, "text") == Json.GetString(target, "text")
        && Json.GetBool(row, "enabled") == Json.GetBool(target, "enabled")
        && Json.GetLong(row, "weight") == Json.GetLong(target, "weight")
        && Json.GetLong(row, "position") == Json.GetLong(target, "position");

    internal static bool PhraseDictEquals(Row? a, Row? b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        return Json.Serialize(a) == Json.Serialize(b);
    }

    internal void CheckOriginal(Row old, string library = "")
    {
        var matches = ReadCode(Value(old, "code"), library).Where(r => Value(r, "text") == Value(old, "text")).ToArray();
        if (matches.Length != 1 || Protected(matches[0]) || !PhraseDictEquals(matches[0], old))
            throw new InvalidOperationException("清风中的原短语已变化，请刷新后再操作。");
    }

    internal string Backup(Row old, string library = "")
    {
        var dir = Path.Combine(profile, "Backups", "Phrases");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{BackupStorage.NewStamp()}-{Guid.NewGuid():N}.json");
        var serialized = Json.Serialize(library == "" ? old : new Row(old) { ["library"] = library });
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var bytes = new UTF8Encoding(false).GetBytes(serialized);
            fs.Write(bytes, 0, bytes.Length);
        }
        if (Json.Serialize(Json.Deserialize(File.ReadAllText(path, Encoding.UTF8))) != serialized)
            throw new InvalidOperationException("原短语备份校验失败。");
        return path;
    }

    private static (string Method, Row Args) WriteRequest(Row? old, Row target, string library)
    {
        var args = new Row(target);
        if (library != "") args["name"] = library;
        if (old == null || Value(old,"code") != Value(target,"code"))
            return (library == "" ? "phrase.add" : "phraseLibs.add", args);
        args["text"] = old["text"];
        args["newText"] = target["text"];
        return (library == "" ? "phrase.update" : "phraseLibs.update", args);
    }

    private static (string Method, Row Args) DisableRequest(Row target, string library) =>
        library == ""
            ? ("phrase.setEnabled", new Row { ["code"]=target["code"], ["text"]=target["text"], ["enabled"]=false })
            : WriteRequest(target, target, library);

    internal static void CheckWriteSize(Row? old, Row target, string library = "")
    {
        var (method, args) = WriteRequest(old, target, library);
        WindPipeTransport.EncodeRequest(method, args);
        if (method is "phrase.add" or "phraseLibs.add" && target["enabled"] is false)
        {
            // Older clients add an enabled copy first. The sub-library update
            // carries both text and newText and can exceed the frame limit.
            var disable = DisableRequest(target, library);
            WindPipeTransport.EncodeRequest(disable.Method, disable.Args);
        }
    }

    private static bool Verified(List<Row> rows, Row target)
    {
        var matches = rows.Where(r => Value(r,"text") == Value(target,"text")).Take(2).ToList();
        return matches.Count == 1 && !Protected(matches[0]) && SamePhrase(matches[0],target);
    }

    private void WriteTarget(Row? old, Row target, string library)
    {
        var (method, args) = WriteRequest(old, target, library);
        var result = settings.Wind.Phrase(method, args);
        string code = Value(target, "code");
        var actual = ReadCode(code, library);
        if (Json.GetBool(result, "ok") != true)
            throw new InvalidOperationException("清风未确认写入短语。");
        // In 0.136.0 phrase.add always enables a new entry. Only toggle the
        // exact, unprotected row we just verified. Newer servers may already
        // have honoured enabled=false, in which case no second write is needed.
        if (method is "phrase.add" or "phraseLibs.add" && target["enabled"] is false &&
            Verified(actual, new Row(target) { ["enabled"]=true }))
        {
            // phraseLibs.setEnabled toggles the entire library. Update only the verified entry.
            var disable = DisableRequest(target, library);
            result = settings.Wind.Phrase(disable.Method, disable.Args);
            actual = ReadCode(code, library);
        }
        if (Json.GetBool(result, "ok") != true || !Verified(actual,target) ||
            (method is "phrase.update" or "phraseLibs.update" && Value(old!, "text") != Value(target, "text") &&
                actual.Any(r => Value(r, "text") == Value(old!, "text"))))
            throw new InvalidOperationException("写入后回读与预览不一致。");
    }

    internal string? WriteChange(Row? old, Row? target, string? preparedBackup = null,
        string source = "", string destination = "")
    {
        if (source != "" || destination != "")
        {
            var libraries = Libraries();
            RequireLibrary(libraries, source);
            RequireLibrary(libraries, destination);
        }
        if (old != null) CheckOriginal(old, source);
        var move = old != null && target != null && (source != destination || Value(old, "code") != Value(target, "code"));
        if (target != null)
        {
            CheckWriteSize(move ? null : old, target, destination);
            var title = Unquote(Header.Match(Value(target, "text")).Groups[1].Value);
            if (ReadCode(Value(target, "code"), destination).Any(r =>
                (old == null || move || Value(r, "text") != Value(old, "text")) &&
                (Value(r, "text") == Value(target, "text") || HasTitle(r, title))))
                throw new InvalidOperationException(LaunchPath(target) != null
                    ? "该编码下已有「打开 WTM」，请换一个编码。"
                    : "该编码下已有同名短语，请更换名称或编码。");
        }
        var backup = old == null ? null : preparedBackup ?? Backup(old, source);
        bool verified = false;
        try
        {
            if (target != null)
            {
                WriteTarget(move ? null : old, target, destination);
                verified = true;
            }
            // Both code and library are part of the key. Verify the new copy before retiring the old one.
            if (old != null && (move || target == null))
            {
                CheckOriginal(old, source);
                var args = new Row { ["code"] = old["code"], ["text"] = old["text"] };
                if (source != "") args["name"] = source;
                var result = settings.Wind.Phrase(source == "" ? "phrase.remove" : "phraseLibs.remove", args);
                if (Json.GetBool(result, "ok") != true ||
                    ReadCode(Value(old, "code"), source).Any(r => Value(r, "text") == Value(old, "text")))
                    throw new InvalidOperationException("未能确认原短语已删除。");
            }
        }
        catch (Exception ex)
        {
            string state = !verified && (old == null || move) && target?["enabled"] is false ? "新短语可能仍处于启用状态。" : "";
            throw new PhraseWriteException((move ? (source != destination ? "换库" : "改码") + "可能保留了两条短语，请刷新核对。" : "请刷新核对清风用户短语。")
                + state + ex.Message + (backup != null ? $" 原短语备份在 {backup}" : ""), ex);
        }
        if (backup != null && preparedBackup == null) storage.Maintain("Phrases");
        return backup;
    }
}
