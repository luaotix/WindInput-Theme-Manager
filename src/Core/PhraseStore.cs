using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.PhraseCommands;

namespace Wtm.Core;

// Storage operations always read the selected client. No page handles or pending edits live here.
internal sealed class PhraseStore(LibrarySettings settings, string profile, BackupStorage storage)
{
    internal IEnumerable<Row> ReadRows(string prefix)
    {
        int offset = 0;
        long? expected = null;
        while (true)
        {
            var page = settings.Wind.Phrase("phrase.listUser", new()
            {
                ["prefix"] = prefix, ["offset"] = offset, ["limit"] = 100
            });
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

    internal List<Row> ReadCode(string code) => ReadRows(code).Where(x => Value(x, "code") == code).ToList();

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

    internal void CheckOriginal(Row old)
    {
        var matches = ReadCode(Value(old, "code")).Where(r => Value(r, "text") == Value(old, "text")).ToArray();
        if (matches.Length != 1 || Protected(matches[0]) || !PhraseDictEquals(matches[0], old))
            throw new InvalidOperationException("清风中的原短语已变化，请刷新后再操作。");
    }

    internal string Backup(Row old)
    {
        var dir = Path.Combine(profile, "Backups", "Phrases");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{BackupStorage.NewStamp()}-{Guid.NewGuid():N}.json");
        var serialized = Json.Serialize(old);
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var bytes = new UTF8Encoding(false).GetBytes(serialized);
            fs.Write(bytes, 0, bytes.Length);
        }
        if (Json.Serialize(Json.Deserialize(File.ReadAllText(path, Encoding.UTF8))) != serialized)
            throw new InvalidOperationException("原短语备份校验失败。");
        return path;
    }

    private static (string Method, Row Args) WriteRequest(Row? old, Row target)
    {
        if (old == null || Value(old,"code") != Value(target,"code")) return ("phrase.add", new Row(target));
        return ("phrase.update", new Row(target) { ["text"]=old["text"], ["newText"]=target["text"] });
    }

    internal static void CheckWriteSize(Row? old, Row target)
    {
        var (method, args) = WriteRequest(old, target);
        WindPipeTransport.EncodeRequest(method, args);
    }

    private static bool Verified(List<Row> rows, Row target)
    {
        var matches = rows.Where(r => Value(r,"text") == Value(target,"text")).Take(2).ToList();
        return matches.Count == 1 && !Protected(matches[0]) && SamePhrase(matches[0],target);
    }

    private void WriteTarget(Row? old, Row target)
    {
        var (method, args) = WriteRequest(old, target);
        var result = settings.Wind.Phrase(method, args);
        string code = Value(target, "code");
        var actual = ReadCode(code);
        if (Json.GetBool(result, "ok") != true)
            throw new InvalidOperationException("清风未确认写入短语。");
        // In 0.136.0 phrase.add always enables a new entry. Only toggle the
        // exact, unprotected row we just verified. Newer servers may already
        // have honoured enabled=false, in which case no second write is needed.
        if (method == "phrase.add" && target["enabled"] is false &&
            Verified(actual, new Row(target) { ["enabled"]=true }))
        {
            result = settings.Wind.Phrase("phrase.setEnabled", new()
            {
                ["code"]=code, ["text"]=target["text"], ["enabled"]=false
            });
            actual = ReadCode(code);
        }
        if (Json.GetBool(result, "ok") != true || !Verified(actual,target) ||
            (method == "phrase.update" && Value(old!, "text") != Value(target, "text") &&
                actual.Any(r => Value(r, "text") == Value(old!, "text"))))
            throw new InvalidOperationException("写入后回读与预览不一致。");
    }

    internal string? WriteChange(Row? old, Row? target, string? preparedBackup = null)
    {
        if (old != null) CheckOriginal(old);
        var move = old != null && target != null && Value(old, "code") != Value(target, "code");
        if (target != null)
        {
            var title = Unquote(Header.Match(Value(target, "text")).Groups[1].Value);
            if (ReadCode(Value(target, "code")).Any(r =>
                (old == null || move || Value(r, "text") != Value(old, "text")) &&
                (Value(r, "text") == Value(target, "text") || HasTitle(r, title))))
                throw new InvalidOperationException(LaunchPath(target) != null
                    ? "该编码下已有「打开 WTM」，请换一个编码。"
                    : "该编码下已有同名短语，请更换名称或编码。");
        }
        var backup = old == null ? null : preparedBackup ?? Backup(old);
        try
        {
            if (target != null) WriteTarget(old, target);
            // Code is part of the key. Verify the new copy before retiring the old one.
            if (old != null && (move || target == null))
            {
                CheckOriginal(old);
                var result = settings.Wind.Phrase("phrase.remove", new() { ["code"] = old["code"], ["text"] = old["text"] });
                if (Json.GetBool(result, "ok") != true ||
                    ReadCode(Value(old, "code")).Any(r => Value(r, "text") == Value(old, "text")))
                    throw new InvalidOperationException("未能确认原短语已删除。");
            }
        }
        catch (Exception ex)
        {
            string state = (old == null || move) && target?["enabled"] is false ? "新短语可能仍处于启用状态。" : "";
            throw new InvalidOperationException((move ? "改码可能保留了两条短语，请刷新核对。" : "请刷新核对清风用户短语。")
                + state + ex.Message + (backup != null ? $" 原短语备份在 {backup}" : ""), ex);
        }
        if (backup != null && preparedBackup == null) storage.Maintain("Phrases");
        return backup;
    }
}
