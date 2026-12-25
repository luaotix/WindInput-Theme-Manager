using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Wtm.Sqlite;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// One complete, public snapshot. Only the explicit check command calls Fetch.
public sealed class MarketCatalog
{
    internal sealed record Entry(string Id, string Name, string Version, string Notes, long Published, long Bytes);
    private readonly List<Entry> _entries;
    private readonly Dictionary<string,Entry> _byName = new(StringComparer.Ordinal);
    // A listing counts even if its version cannot be used for an update.
    private readonly HashSet<string> _listedNames = new(StringComparer.Ordinal);
    private readonly long _checkedAt;

    private MarketCatalog(List<Entry> entries, long checkedAt)
    {
        _entries = entries;
        _checkedAt = checkedAt;
        foreach (var entry in entries)
        {
            _listedNames.Add(entry.Name);
            if (Parts(entry.Version) != null &&
                (!_byName.TryGetValue(entry.Name, out var old) || Newer(entry.Version, old.Version)))
                _byName[entry.Name] = entry;
        }
    }

    private static string[]? Parts(string version)
    {
        var text = version.Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text.Substring(1);
        var parts = text.Split('.');
        if (parts.Any(p => p.Length == 0 || p.Any(c => c < '0' || c > '9'))) return null;
        return parts.Select(p => p.TrimStart('0')).ToArray();
    }

    internal static bool Newer(string remote, string local)
    {
        var a = Parts(remote);
        var b = Parts(local);
        if (a == null || b == null) return false;
        for (int i = 0; i < Math.Max(a.Length,b.Length); i++)
        {
            var x = i < a.Length ? a[i] : "";
            var y = i < b.Length ? b[i] : "";
            if (x.Length != y.Length) return x.Length > y.Length;
            if (x != y) return string.CompareOrdinal(x,y) > 0;
        }
        return false;
    }

    public static MarketCatalog Fetch()
    {
        var timer = Stopwatch.StartNew();
        try { return Read(FetchPage); }
        catch (WebException ex)
        {
            ex.Response?.Dispose();
            throw;
        }

        string FetchPage(int page)
        {
            const int maxBytes = 2 * 1024 * 1024;
            int Remaining() => timer.ElapsedMilliseconds >= 45000 ? throw new TimeoutException()
                : (int)Math.Min(10000,45000 - timer.ElapsedMilliseconds);
            var request = (HttpWebRequest)WebRequest.Create(
                $"https://api.windinput.com/v1/market/items?kind=theme&page={page}&size=60");
            request.UserAgent = "WindInput-Theme-Manager";
            request.Accept = "application/json";
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = Remaining();
            using var response = (HttpWebResponse)request.GetResponse();
            if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > maxBytes)
                throw new InvalidDataException();
            using var stream = response.GetResponseStream() ?? throw new InvalidDataException();
            using var body = new MemoryStream();
            var buffer = new byte[16384];
            for (int n; (n = stream.Read(buffer,0,buffer.Length)) > 0;)
            {
                Remaining();
                if (body.Length + n > maxBytes) throw new InvalidDataException();
                body.Write(buffer,0,n);
            }
            return new UTF8Encoding(false,true).GetString(body.ToArray());
        }
    }

    internal static MarketCatalog Read(Func<int,string> getPage)
    {
        var entries = new List<Entry>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        long? total = null, size = null;
        for (int page = 1; page <= 200; page++)
        {
            var doc = Json.AsDict(Json.Deserialize(getPage(page))) ?? throw new InvalidDataException();
            total ??= Json.GetLong(doc,"total");
            size ??= Json.GetLong(doc,"size");
            if (total is not (> 0 and <= 12000) || size is not (> 0 and <= 60)
                || Json.GetLong(doc,"page") != page || Json.GetLong(doc,"total") != total
                || Json.GetLong(doc,"size") != size || !doc.TryGetValue("items",out var items)
                || Json.AsArray(items) is not { } rows || rows.Length != Math.Min(size.Value,total.Value-entries.Count))
                throw new InvalidDataException();
            foreach (var value in rows)
            {
                var item = Json.AsDict(value);
                var id = Json.GetString(item,"id");
                var name = Json.GetString(item,"title");
                if (item == null || Json.GetString(item,"kind") != "theme" || string.IsNullOrWhiteSpace(id)
                    || !ids.Add(id!) || string.IsNullOrWhiteSpace(name) || !item.TryGetValue("version",out var raw)
                    || Json.AsDict(raw) is not { } release || Json.GetString(release,"version") is not { Length: > 0 } version)
                    throw new InvalidDataException();
                var notes = Json.GetString(release,"changelog")?.Trim() ?? "";
                var files = release.TryGetValue("files",out var f) ? Json.AsArray(f) : null;
                var main = files?.Select(Json.AsDict).FirstOrDefault(x => Json.GetString(x,"role") == "main");
                entries.Add(new(id!,name!,version,notes.Length > 4000 ? notes.Substring(0,4000) : notes,
                    Json.GetLong(release,"created_at") ?? Json.GetLong(item,"published_at") ?? 0,
                    Json.GetLong(main,"size") ?? 0));
            }
            if (entries.Count == total)
                return new MarketCatalog(entries,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
        throw new InvalidDataException();
    }

    internal void Save(SqliteDb db)
    {
        db.RunInTransaction(() =>
        {
            db.Exec("CREATE TABLE IF NOT EXISTS market_catalog(id TEXT PRIMARY KEY,name TEXT,version TEXT,notes TEXT,published INTEGER,bytes INTEGER,checked_at INTEGER)");
            db.Exec("DELETE FROM market_catalog");
            foreach (var e in _entries)
                db.Execute("INSERT INTO market_catalog(id,name,version,notes,published,bytes,checked_at) VALUES(?,?,?,?,?,?,?)",
                    e.Id,e.Name,e.Version,e.Notes,e.Published,e.Bytes,_checkedAt);
        }, immediate:true);
    }

    internal static MarketCatalog Load(SqliteDb db)
    {
        var entries = new List<Entry>();
        long stamp = 0;
        if (db.QueryOne("SELECT 1 FROM sqlite_master WHERE type='table' AND name='market_catalog'") != null)
            foreach (var row in db.Query("SELECT id,name,version,notes,published,bytes,checked_at FROM market_catalog"))
            {
                entries.Add(new((string)row[0]!, (string)row[1]!, (string)row[2]!, (string)row[3]!,
                    Convert.ToInt64(row[4]),Convert.ToInt64(row[5])));
                stamp = Convert.ToInt64(row[6]);
            }
        return new MarketCatalog(entries,stamp);
    }

    private static string FullName(Row item) =>
        Json.GetString(item,"marketName") ?? Json.GetString(item,"label") ?? "";

    internal Entry? Find(Row item)
    {
        if (Json.GetBool(item,"installed") != true || Json.GetBool(item,"builtin") == true) return null;
        return _byName.TryGetValue(FullName(item),out var entry) ? entry : null;
    }

    internal Row Match(IEnumerable<Row> items, Version? unpublishedFrom = null)
    {
        var matches = new Row(StringComparer.Ordinal);
        var unpublished = new Row(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (_checkedAt > 0 && unpublishedFrom != null && Json.GetBool(item,"mine") == true
                && Json.GetBool(item,"builtin") != true && !string.IsNullOrWhiteSpace(FullName(item))
                && !_listedNames.Contains(FullName(item))
                && StageRules.Numeric(Json.GetString(item,"version") ?? "") is { } version && version >= unpublishedFrom)
                unpublished[(string)item["id"]!] = true;
            if (Find(item) is not { } entry) continue;
            matches[(string)item["id"]!] = new Row {
                ["version"]=entry.Version, ["notes"]=entry.Notes, ["published"]=entry.Published, ["bytes"]=entry.Bytes,
                ["newer"]=Newer(entry.Version,Json.GetString(item,"version") ?? "")
            };
        }
        return new Row { ["checkedAt"]=_checkedAt, ["matches"]=matches, ["unpublished"]=unpublished };
    }
}
