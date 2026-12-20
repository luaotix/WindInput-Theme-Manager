using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

// Shared by the core tests and UITEST only. No fall-through to WindInput RPC.
internal sealed class PhraseFixture
{
    public readonly List<Row> Rows = new();
    public bool FailAdd { get; set; }
    public bool IgnoreDisable { get; set; }
    public bool ProtectNextAdd { get; set; }
    public int DisableCalls { get; private set; }
    public string? RejectUpdateCode { get; set; }

    public void Seed(string code, string text) => Rows.Add(new()
    {
        ["code"] = code, ["text"] = text, ["weight"] = 1000L, ["position"] = 0L,
        ["enabled"] = true, ["isSystem"] = false, ["overridesSystem"] = false
    });

    public Row Call(string method, Row p)
    {
        if (method == "phrase.listUser")
        {
            var list = Rows.Where(r => ((string)r["code"]!).StartsWith((string)p["prefix"]!, StringComparison.Ordinal)).ToList();
            return new()
            {
                ["items"] = list.Skip(Convert.ToInt32(p["offset"])).Take(2).Select(r => new Row(r)).ToArray(),
                ["total"] = (long)list.Count
            };
        }
        var old = Rows.SingleOrDefault(r => Equals(r["code"], p["code"]) && Equals(r["text"], p["text"]));
        if (method == "phrase.add" && old == null)
        {
            if (FailAdd) return new() { ["ok"] = false };
            Seed((string)p["code"]!, (string)p["text"]!);
            // WindInput 0.136.0 phrase.add creates an enabled phrase, even when
            // "enabled": false is sent. Only update/setEnabled change that flag.
            old = Rows.Last();
            old["overridesSystem"] = ProtectNextAdd;
            ProtectNextAdd = false;
        }
        else if (method == "phrase.setEnabled" && old != null)
        {
            if (p["enabled"] is false) DisableCalls++;
            if (!IgnoreDisable) old["enabled"] = p["enabled"];
            return new() { ["ok"] = true };
        }
        else if (method == "phrase.remove" && old != null)
        {
            Rows.Remove(old);
            return new() { ["ok"] = true };
        }
        else if (method == "phrase.update" && old != null && Equals(old["code"],RejectUpdateCode))
            return new() { ["ok"] = false };
        else if (method == "phrase.update" && old != null)
            old["text"] = p["newText"];
        else throw new InvalidOperationException("Unexpected phrase operation");
        foreach (var k in new[] { "weight", "position" }) old[k] = p[k];
        if (method == "phrase.update") old["enabled"] = p["enabled"];
        return new() { ["ok"] = true };
    }
}
