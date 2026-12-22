using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Wtm.Sqlite;

namespace Wtm.Core;

/// <summary>
/// Port of wtm_data.py. Keeps user data separate from program files and refuses
/// to silently create an empty database when an explicit location is missing.
/// </summary>
public static class WtmData
{
    public const int SchemaVersion = 1;
    public const string DatabaseFile = "library.sqlite3";

    private static readonly (string Name, string Ddl, string[] Columns)[] Tables =
    [
        ("prefs", "key TEXT PRIMARY KEY,value TEXT", ["key", "value"]),
        ("favorites", "theme TEXT PRIMARY KEY", ["theme"]),
        ("groups", "id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT UNIQUE NOT NULL COLLATE NOCASE", ["id", "name"]),
        ("members", "gid INTEGER REFERENCES groups(id) ON DELETE CASCADE,theme TEXT, PRIMARY KEY(gid,theme)", ["gid", "theme"]),
        ("recent", "theme TEXT PRIMARY KEY,seen INTEGER NOT NULL,uses INTEGER NOT NULL", ["theme", "seen", "uses"]),
    ];

    public static string WindowKey(string profile)
    {
        var path = PathUtil.TrimEndSep(profile);
        // The first launch can precede creation of the Data directory. Resolve
        // its existing ancestor so the key stays stable across that first launch.
        var ancestor = path;
        while (!Directory.Exists(ancestor))
        {
            var parent = Path.GetDirectoryName(ancestor);
            if (string.IsNullOrEmpty(parent)) break;
            ancestor = parent;
        }
        if (PathUtil.FinalPath(ancestor) is string resolved)
            path = PathUtil.TrimEndSep(Path.Combine(resolved, path.Substring(ancestor.Length).TrimStart('\\')));
        return @"Local\WTM-UI-" + PathUtil.Sha256Hex(path.ToUpperInvariant());
    }

    public static string DefaultLocalRoot()
    {
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(localAppData))
            localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
        return Path.Combine(localAppData, "WTM");
    }

    public static (string Profile, bool Existing) Locate(string appDir, string localRoot, string? overrideDir = null)
    {
        if (!string.IsNullOrEmpty(overrideDir))
        {
            if (!Path.IsPathRooted(overrideDir))
                throw new ArgumentException("WTM_DATA_DIR 必须是绝对路径。");
            return (Path.GetFullPath(overrideDir), false);
        }

        if (File.Exists(Path.Combine(appDir, "portable.flag")))
            return (Path.GetFullPath(Path.Combine(appDir, "Data")), false);

        var locator = Path.Combine(localRoot, "data-location.json");
        if (!File.Exists(locator))
        {
            var defaultDir = Path.Combine(localRoot, "Data");
            if (!File.Exists(Path.Combine(defaultDir, DatabaseFile))
                && File.Exists(Path.Combine(appDir, "Profile", DatabaseFile)))
            {
                throw new InvalidOperationException($"检测到旧版 Profile，请先迁移数据或恢复 {locator}，已停止创建空库。");
            }
            return (Path.GetFullPath(defaultDir), false);
        }

        string? directory;
        try
        {
            var raw = ReadUtf8NoBom(locator);
            var parsed = Json.AsDict(Json.Deserialize(raw));
            directory = Json.GetString(parsed, "directory");
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory))
                throw new InvalidDataException();
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
        {
            throw new InvalidOperationException($"WTM 数据目录配置无效，请检查 {locator}", ex);
        }

        var full = Path.GetFullPath(directory);
        if (!File.Exists(Path.Combine(full, DatabaseFile)))
            throw new InvalidOperationException($"找不到 WTM 数据库，请检查磁盘和目录 {full}。已停止创建空库。");
        return (full, true);
    }

    public static string Backup(SqliteDb db, string folder)
    {
        Directory.CreateDirectory(folder);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-ffffff");
        var path = Path.Combine(folder, $"library-{stamp}.sqlite3");
        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        using (var copy = SqliteDb.Open(path, createIfMissing: true))
        {
            db.BackupTo(copy);
            var checks = copy.Query("PRAGMA integrity_check");
            if (checks.Count != 1 || !string.Equals(checks[0][0] as string, "ok", StringComparison.Ordinal))
                throw new InvalidOperationException($"备份校验失败，已取消升级。请检查 {path}");
        }
        return path;
    }

    public static SqliteDb OpenLibrary(string profile, bool required) => OpenLibrary(profile, required, false);

    internal static SqliteDb OpenLibrary(string profile, bool required, bool readOnly)
    {
        var dbPath = Path.GetFullPath(Path.Combine(profile, DatabaseFile));
        // Discovery before first launch needs an empty schema, not an on-disk profile.
        bool scratch = readOnly && !required && !File.Exists(dbPath);
        if (!required && !readOnly)
            Directory.CreateDirectory(profile);
        var db = SqliteDb.Open(scratch ? ":memory:" : dbPath, createIfMissing: scratch || (!required && !readOnly),
            readOnly: readOnly && !scratch, timeoutMs: 4000);
        try
        {
            db.Exec("PRAGMA foreign_keys=ON");
            var version = db.QueryScalar<long>("PRAGMA user_version");
            if (version != 0 && version != SchemaVersion)
                throw new InvalidOperationException($"此版本无法使用格式为 {version} 的数据库，请更新 WTM。");

            var tables = db.Query("SELECT name FROM sqlite_master WHERE type='table'")
                .Select(r => r[0] as string ?? "")
                .ToHashSet(StringComparer.Ordinal);

            if (tables.Count == 0 && version == 0 && !required && (!readOnly || scratch))
            {
                db.RunInTransaction(() =>
                {
                    foreach (var table in Tables)
                        db.Exec($"CREATE TABLE {table.Name} ({table.Ddl})");
                    db.Exec($"PRAGMA user_version={SchemaVersion}");
                }, immediate: true);
            }
            else
            {
                foreach (var table in Tables)
                {
                    if (!tables.Contains(table.Name))
                        throw new InvalidOperationException($"WTM 数据表结构不匹配，请检查 {dbPath} 或恢复备份。");
                    var actualCols = db.Query($"PRAGMA table_info({table.Name})")
                        .Select(r => r[1] as string ?? "")
                        .ToArray();
                    if (!actualCols.SequenceEqual(table.Columns, StringComparer.Ordinal))
                        throw new InvalidOperationException($"WTM 数据表结构不匹配，请检查 {dbPath} 或恢复备份。");
                }

                if (version == 0 && !readOnly)
                {
                    Backup(db, Path.Combine(profile, "Backups"));
                    db.RunInTransaction(() => db.Exec($"PRAGMA user_version={SchemaVersion}"));
                }
            }
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    internal static string ReadUtf8NoBom(string path) =>
        File.ReadAllText(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true))
            .TrimStart('\uFEFF');
}
