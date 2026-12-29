using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Wtm.Sqlite;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// Only the capacity preference belongs in the personal library. Opening the
// gallery, running plans or changing settings must not depend on a cache file.
public sealed class PreviewCache : IDisposable
{
    public const string DatabaseFile = "previews.sqlite3";
    public const string Prefix = "data:image/png;base64,";
    public const int DefaultLimitMB = 100;
    public const long MB = 1024L * 1024;
    const int Format = 1; // renderer revision
    const int ApplicationId = 0x57544D50; // WTMP
    const int MaxEntry = 64 * 1024 * 1024;
    static readonly byte[] Signature = [137,80,78,71,13,10,26,10];

    readonly object gate = new();
    readonly string path;
    readonly Dictionary<string,long> touches = new(StringComparer.Ordinal);
    // If eviction failed on a locked/read-only file, bypass that theme until
    // we can retire all of its old views together with a successful write.
    readonly HashSet<string> invalidated = new(StringComparer.Ordinal);
    int flushedAt = Environment.TickCount;
    SqliteDb? database;
    bool disposed;
    int generation;
    long capacity;
    public long LimitMB { get { lock(gate) return capacity / MB; } }

    public PreviewCache(string profile, long limit = DefaultLimitMB * MB)
    {
        path = Path.Combine(Path.GetFullPath(profile),DatabaseFile);
        capacity = limit;
    }

    public sealed record View(string Scene, string Layout, string Style, long? Count=null,
        string? Family=null, long? Size=null, long? Weight=null, string[]? Parts=null);
    public sealed record Entry(string Key, int Generation, string Theme, string Version, string Origin, View View);

    public Entry Key(Row item, string engine, string? source, View view) =>
        KeyFor(ThemeRows.Read(item), engine, source, view);

    internal Entry KeyFor(ThemeItem item, string engine, string? source, View view)
    {
        var id = item.Id;
        var version = item.Version;
        var origin = item.Builtin ? "builtin" : item.Installed == false ? "project" : "installed";
        // Keep the persistent key format. Installed copies use version + invalidation at
        // the write boundary. A working tree can change on disk without a WTM write.
        var format = view.Scene == "toolbar" ? 2 : Format;
        var stamp = Json.Serialize(new { Format = format, engine, source, id, version, origin, view });
        if (origin == "project") stamp += "\n" + item.Revision;
        var key = PathUtil.Sha256Hex(stamp);
        lock (gate) return new(key, generation, id, version, origin, view);
    }

    public void Dispose()
    {
        lock(gate)
        {
            if(database!=null) FlushTouches(database);
            disposed=true;
            database?.Dispose();
            database=null;
        }
    }

    // Called under gate.
    SqliteDb? Open(bool create=false)
    {
        if(disposed) return null;
        if(database!=null) return database;
        // File.Exists also returns false for access failures. Only a missing
        // database is known to be empty when deciding if a trim needs consent.
        bool exists=true;
        try
        {
            if((File.GetAttributes(path)&FileAttributes.Directory)!=0)
                throw new IOException("预览缓存路径不可用。");
        }
        catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException) { exists=false; }
        if(!exists && !create) return null;
        if(!PathUtil.IsDirectPath(path)) throw new IOException("预览缓存路径不可用。");
        bool fresh=!exists || new FileInfo(path).Length==0;
        if(fresh) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var db=SqliteDb.Open(path,createIfMissing:create,timeoutMs:250);
        try
        {
            db.Exec("PRAGMA foreign_keys=ON; PRAGMA trusted_schema=OFF;");
            if(fresh)
            {
                // Reclaim freed pages on commit, including after a limit reduction.
                db.Exec("PRAGMA auto_vacuum=FULL;");
                db.RunInTransaction(()=>db.Exec($"""
                    PRAGMA application_id={ApplicationId};
                    PRAGMA user_version=1;
                    CREATE TABLE previews(
                        id INTEGER PRIMARY KEY, cache_key TEXT NOT NULL UNIQUE,
                        theme_id TEXT NOT NULL, version TEXT NOT NULL, origin TEXT NOT NULL,
                        scene TEXT NOT NULL, layout TEXT NOT NULL, style TEXT NOT NULL,
                        candidate_count INTEGER, font_family TEXT, font_size INTEGER, font_weight INTEGER,
                        frame_count INTEGER NOT NULL CHECK(frame_count BETWEEN 1 AND 5),
                        bytes INTEGER NOT NULL CHECK(bytes BETWEEN 1 AND {MaxEntry}),
                        last_used INTEGER NOT NULL
                    );
                    CREATE INDEX previews_by_theme ON previews(theme_id);
                    CREATE INDEX previews_by_age ON previews(last_used,id);
                    CREATE TABLE frames(
                        preview_id INTEGER NOT NULL REFERENCES previews(id) ON DELETE CASCADE,
                        position INTEGER NOT NULL, kind TEXT NOT NULL, png BLOB NOT NULL,
                        sha256 BLOB NOT NULL, PRIMARY KEY(preview_id,position)
                    );
                    """),immediate:true);
            }
            if(db.QueryScalar<long>("PRAGMA application_id")!=ApplicationId ||
               db.QueryScalar<long>("PRAGMA user_version")!=1)
                throw new InvalidDataException("预览数据库格式不匹配。");
            return database=db;
        }
        catch { db.Dispose(); throw; }
    }

    internal static bool Unavailable(Exception ex) => ex is IOException or UnauthorizedAccessException
        or InvalidOperationException or InvalidDataException or FormatException;

    static bool Png(byte[] data) => data.Length>=33 && data.Take(8).SequenceEqual(Signature);
    static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // The hit path is read-only between batches. Apply pending ages before any
    // eviction, using the stable key (SQLite can reuse a deleted row's id).
    void ApplyTouches(SqliteDb db)
    {
        foreach(var pair in touches)
            db.Execute("UPDATE previews SET last_used=? WHERE cache_key=? AND last_used<?",
                pair.Value,pair.Key,pair.Value);
    }

    void FlushTouches(SqliteDb db)
    {
        if(touches.Count==0)return;
        try { db.RunInTransaction(()=>ApplyTouches(db),immediate:true); }
        catch(Exception ex) when(Unavailable(ex)) { /* Ages are best effort, even on read-only media. */ }
        touches.Clear();
        flushedAt=Environment.TickCount;
    }

    public string[]? Read(Entry entry, int count) =>
        ReadPng(entry,count)?.Select(png=>Prefix+Convert.ToBase64String(png)).ToArray();

    internal byte[][]? ReadPng(Entry entry, int count)
    {
        lock(gate) try
        {
            if(entry.Generation!=generation || invalidated.Contains(entry.Theme) ||
               count is <1 or >5 || Open() is not { } db)return null;
            var rows=db.Query("""
                SELECT p.bytes,f.position,f.png,f.sha256 FROM previews p
                JOIN frames f ON f.preview_id=p.id
                WHERE p.cache_key=? AND p.frame_count=? AND p.bytes BETWEEN 1 AND ?
                      AND length(f.png)<=p.bytes AND length(f.sha256)=32
                ORDER BY f.position LIMIT 6
                """,entry.Key,count,MaxEntry);
            if(rows.Count!=count)return null;
            var result=new byte[count][];
            int bytes=0;
            for(int i=0;i<count;i++)
            {
                var row=rows[i];
                if(!Equals(row[1],(long)i) || row[2] is not byte[] png || !Png(png) ||
                   row[3] is not byte[] digest || !PathUtil.Sha256Bytes(png).SequenceEqual(digest))return null;
                bytes+=png.Length;
                result[i]=png;
            }
            if(!Equals(rows[0][0],(long)bytes))return null;
            touches[entry.Key]=Now();
            if(touches.Count>=128 || unchecked((uint)(Environment.TickCount-flushedAt))>=30000)FlushTouches(db);
            return result;
        }
        catch(Exception ex) when(Unavailable(ex)) { return null; }
    }

    public void Write(Entry entry, string[] frames)
    {
        if(frames.Length is <1 or >5)return;
        var decoded=new byte[frames.Length][];
        long bytes=0;
        for(int i=0;i<frames.Length;i++)
        {
            var frame=frames[i];
            if(string.IsNullOrEmpty(frame) || !frame.StartsWith(Prefix,StringComparison.Ordinal)
                || frame.Length-Prefix.Length>4*((MaxEntry-bytes+2)/3))return;
            try { decoded[i]=Convert.FromBase64String(frame.Substring(Prefix.Length)); }
            catch(FormatException) { return; }
            bytes+=decoded[i].Length;
            if(bytes>MaxEntry)return;
        }
        WritePng(entry,decoded);
    }

    internal void WritePng(Entry entry, byte[][] frames)
    {
        if(frames.Length is <1 or >5 || (entry.View.Parts!=null && entry.View.Parts.Length!=frames.Length))return;
        try
        {
            var digests=new byte[frames.Length][];
            long bytes=0;
            for(int i=0;i<frames.Length;i++)
            {
                var png=frames[i];
                bytes+=png.Length;
                if(bytes>MaxEntry || !Png(png))return;
                digests[i]=PathUtil.Sha256Bytes(png);
            }
            lock(gate)
            {
                if(entry.Generation!=generation || bytes>capacity || Open(true) is not { } db)return;
                var v=entry.View;
                db.RunInTransaction(()=>
                {
                    ApplyTouches(db);
                    if(invalidated.Contains(entry.Theme)) db.Execute("DELETE FROM previews WHERE theme_id=?",entry.Theme);
                    else db.Execute("DELETE FROM previews WHERE cache_key=?",entry.Key);
                    db.Execute("""
                        INSERT INTO previews(cache_key,theme_id,version,origin,scene,layout,style,
                            candidate_count,font_family,font_size,font_weight,frame_count,bytes,last_used)
                        VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?)
                        """,entry.Key,entry.Theme,entry.Version,entry.Origin,v.Scene,v.Layout,v.Style,
                        v.Count,v.Family,v.Size,v.Weight,frames.Length,bytes,Now());
                    long id=db.LastInsertRowId();
                    for(int i=0;i<frames.Length;i++)
                        db.Execute("INSERT INTO frames(preview_id,position,kind,png,sha256) VALUES(?,?,?,?,?)",
                            id,i,v.Parts?[i]??v.Scene,frames[i],digests[i]);
                    if(Size(db)>capacity) Trim(db,Math.Max(bytes,capacity*95/100));
                },immediate:true);
                invalidated.Remove(entry.Theme);
                touches.Clear();
                flushedAt=Environment.TickCount;
            }
        }
        catch(Exception ex) when(Unavailable(ex)) { /* Rendering still succeeds when the cache cannot be saved. */ }
    }

    static long Size(SqliteDb db) => db.QueryScalar<long>("SELECT coalesce(sum(bytes),0) FROM previews");

    static void Trim(SqliteDb db,long target) => db.Execute("""
        DELETE FROM previews WHERE id IN (
            SELECT id FROM (
                SELECT id, sum(bytes) OVER (ORDER BY last_used DESC,id DESC) AS accumulated FROM previews
            ) WHERE accumulated>?
        )
        """,target);

    internal enum LimitResult { Applied, KeptPrevious, TrimPending }

    internal LimitResult ChangeLimit(long limitMB, bool confirmed, Action<long?> save)
    {
        if(limitMB is < 1 or > int.MaxValue)
            throw new ArgumentException("预览缓存上限必须是正整数（MiB）。");
        lock(gate)
        {
            long next=limitMB*MB;
            SqliteDb? db=null;
            bool trim=false;
            if(next<capacity)
            {
                try { db=Open(); trim=db!=null && Size(db)>next; }
                catch(Exception ex) when(Unavailable(ex))
                {
                    // Do not persist a smaller limit that a later write could
                    // enforce without ever showing the size and getting consent.
                    save(null);
                    return LimitResult.KeptPrevious;
                }
            }
            if(trim && !confirmed)
                throw new InvalidOperationException("当前预览缓存已超出新上限，请在存储管理中刷新并确认清理。");
            save(limitMB);
            capacity=next;
            if(trim)
            {
                try
                {
                    db!.RunInTransaction(()=>{ ApplyTouches(db); Trim(db,capacity); },immediate:true);
                    touches.Clear();
                    flushedAt=Environment.TickCount;
                }
                catch(Exception ex) when(Unavailable(ex)) { return LimitResult.TrimPending; }
            }
            return LimitResult.Applied;
        }
    }

    public object Usage()
    {
        lock(gate)
        {
            var row=Open()?.QueryOne("SELECT count(*),coalesce(sum(bytes),0) FROM previews");
            return new { count=row?[0]??0L, bytes=row?[1]??0L, capacity };
        }
    }

    public int Clear(string? id=null)
    {
        lock(gate)
        {
            generation++;
            if(id!=null) invalidated.Add(id);
            if(Open() is { } db)
            {
                if(id==null)
                {
                    db.Execute("DELETE FROM previews");
                    touches.Clear();
                }
                else db.Execute("DELETE FROM previews WHERE theme_id=?",id);
            }
            if(id==null) invalidated.Clear();
            else invalidated.Remove(id);
            return 0;
        }
    }
}
