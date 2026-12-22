using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Wtm.Sqlite;

/// <summary>
/// Minimal P/Invoke wrapper over pinned e_sqlite3.dll for .NET Framework 4.8.
/// Explicitly marshals UTF-8 strings because LPUTF8Str is unavailable on net48.
/// </summary>
public sealed class SqliteDb : IDisposable
{
    private const string Lib = "e_sqlite3";
    private const int SQLITE_OK = 0;
    private const int SQLITE_BUSY = 5;
    private const int SQLITE_LOCKED = 6;
    private const int SQLITE_ROW = 100;
    private const int SQLITE_DONE = 101;
    private const int SQLITE_OPEN_READONLY = 0x00000001;
    private const int SQLITE_OPEN_READWRITE = 0x00000002;
    private const int SQLITE_OPEN_CREATE = 0x00000004;
    private const int SQLITE_OPEN_URI = 0x00000040;
    private const int SQLITE_INTEGER = 1;
    private const int SQLITE_FLOAT = 2;
    private const int SQLITE_TEXT = 3;
    private const int SQLITE_BLOB = 4;
    private const int SQLITE_NULL = 5;
    private static readonly IntPtr SQLITE_TRANSIENT = new(-1);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] filename, out DatabaseHandle db, int flags, IntPtr zVfs);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close_v2(IntPtr db);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(DatabaseHandle db, int ms);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(DatabaseHandle db);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(DatabaseHandle db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr errmsg);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void sqlite3_free(IntPtr ptr);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(DatabaseHandle db, byte[] zSql, int nByte, out IntPtr ppStmt, out IntPtr pzTail);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr stmt);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr stmt);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_count(IntPtr stmt);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_type(IntPtr stmt, int iCol);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr stmt, int iCol);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern double sqlite3_column_double(IntPtr stmt, int iCol);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr stmt, int iCol);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_bytes(IntPtr stmt, int iCol);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_blob(IntPtr stmt, int iCol);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_null(IntPtr stmt, int idx);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_int64(IntPtr stmt, int idx, long value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_double(IntPtr stmt, int idx, double value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_text(IntPtr stmt, int idx, byte[] value, int nByte, IntPtr destructor);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_blob(IntPtr stmt, int idx, byte[] value, int nByte, IntPtr destructor);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_last_insert_rowid(DatabaseHandle db);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_changes(DatabaseHandle db);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_backup_init(DatabaseHandle pDest, byte[] zDestName, DatabaseHandle pSource, byte[] zSourceName);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_backup_step(IntPtr pBackup, int nPage);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_backup_finish(IntPtr pBackup);

    private sealed class DatabaseHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public DatabaseHandle() : base(true) { }
        protected override bool ReleaseHandle() => sqlite3_close_v2(handle) == SQLITE_OK;
    }

    private readonly DatabaseHandle _handle;
    private int _txDepth;
    private bool _immediate;

    private SqliteDb(DatabaseHandle handle) => _handle = handle;

    public static SqliteDb Open(string pathOrUri, bool createIfMissing, bool readOnly = false, bool isUri = false, int timeoutMs = 4000)
    {
        int flags = readOnly
            ? SQLITE_OPEN_READONLY
            : (createIfMissing ? (SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE) : SQLITE_OPEN_READWRITE);
        if (isUri) flags |= SQLITE_OPEN_URI;

        var rc = sqlite3_open_v2(ToUtf8Z(pathOrUri), out var handle, flags, IntPtr.Zero);
        if (rc != SQLITE_OK)
        {
            using (handle)
            {
                var message = !handle.IsInvalid ? FromUtf8Z(sqlite3_errmsg(handle)) : $"SQLite error {rc}";
                throw new InvalidOperationException($"无法打开数据库：{message}");
            }
        }
        var db = new SqliteDb(handle);
        if (timeoutMs > 0) sqlite3_busy_timeout(handle, timeoutMs);
        return db;
    }

    public void Dispose() => _handle.Dispose();

    private void EnsureOpen()
    {
        if (_handle.IsClosed || _handle.IsInvalid) throw new ObjectDisposedException(nameof(SqliteDb));
    }

    private string LastError()
    {
        var text = FromUtf8Z(sqlite3_errmsg(_handle));
        GC.KeepAlive(_handle);
        return text;
    }

    public void Exec(string sql)
    {
        EnsureOpen();
        var rc = sqlite3_exec(_handle, ToUtf8Z(sql), IntPtr.Zero, IntPtr.Zero, out var errPtr);
        if (rc != SQLITE_OK)
        {
            string msg = errPtr != IntPtr.Zero ? FromUtf8Z(errPtr) : LastError();
            if (errPtr != IntPtr.Zero) sqlite3_free(errPtr);
            throw new InvalidOperationException($"SQLite 执行失败 ({rc})：{msg}");
        }
    }

    public int Execute(string sql, params object?[] args)
    {
        EnsureOpen();
        using var stmt = Prepare(sql, args);
        var rc = sqlite3_step(stmt.Handle);
        if (rc != SQLITE_DONE && rc != SQLITE_ROW)
            throw new InvalidOperationException($"SQLite 执行失败 ({rc})：{LastError()}");
        return sqlite3_changes(_handle);
    }

    public long LastInsertRowId()
    {
        EnsureOpen();
        return sqlite3_last_insert_rowid(_handle);
    }

    public List<object?[]> Query(string sql, params object?[] args)
    {
        EnsureOpen();
        var rows = new List<object?[]>();
        using var stmt = Prepare(sql, args);
        int colCount = sqlite3_column_count(stmt.Handle);
        while (ReadRow(stmt.Handle, colCount) is { } row) rows.Add(row);
        return rows;
    }

    private object?[]? ReadRow(IntPtr stmt, int colCount)
    {
        var rc = sqlite3_step(stmt);
        if (rc == SQLITE_DONE) return null;
        if (rc != SQLITE_ROW)
            throw new InvalidOperationException($"SQLite 查询失败 ({rc})：{LastError()}");
        var row = new object?[colCount];
        for (int i = 0; i < colCount; i++) row[i] = ReadColumn(stmt, i);
        return row;
    }

    public object?[]? QueryOne(string sql, params object?[] args)
    {
        EnsureOpen();
        using var stmt = Prepare(sql, args);
        return ReadRow(stmt.Handle, sqlite3_column_count(stmt.Handle));
    }

    public T? QueryScalar<T>(string sql, params object?[] args)
    {
        var row = QueryOne(sql, args);
        if (row == null || row.Length == 0 || row[0] == null) return default;
        var val = row[0]!;
        if (val is T typed) return typed;
        return (T)Convert.ChangeType(val, typeof(T), CultureInfo.InvariantCulture);
    }

    public void RunInTransaction(Action action, bool immediate = false)
    {
        EnsureOpen();
        bool nested = _txDepth > 0;
        if (nested && immediate && !_immediate)
            throw new InvalidOperationException("需要在最外层事务中指定 BEGIN IMMEDIATE。");
        string point = "wtm_" + _txDepth.ToString(CultureInfo.InvariantCulture);
        Exec(nested ? "SAVEPOINT " + point : immediate ? "BEGIN IMMEDIATE" : "BEGIN");
        if (!nested) _immediate = immediate;
        _txDepth++;
        try
        {
            action();
            Exec(nested ? "RELEASE " + point : "COMMIT");
        }
        catch
        {
            try { Exec(nested ? $"ROLLBACK TO {point}; RELEASE {point}" : "ROLLBACK"); }
            catch (InvalidOperationException e) { Trace.WriteLine(e.Message); }
            throw;
        }
        finally
        {
            _txDepth--;
        }
    }

    public T RunInTransaction<T>(Func<T> func, bool immediate = false)
    {
        T result = default!;
        RunInTransaction((Action)(() => { result = func(); }), immediate);
        return result;
    }

    public void BackupTo(SqliteDb destination)
    {
        EnsureOpen();
        destination.EnsureOpen();
        var main = ToUtf8Z("main");
        var backup = sqlite3_backup_init(destination._handle, main, _handle, main);
        if (backup == IntPtr.Zero)
            throw new InvalidOperationException($"SQLite 备份初始化失败：{destination.LastError()}");
        int stepRc, finishRc;
        try
        {
            // Some lock conflicts bypass the connection's busy handler. Include
            // time already spent in that handler in the retry budget.
            var clock = Stopwatch.StartNew();
            while (true)
            {
                stepRc = sqlite3_backup_step(backup, -1);
                if (stepRc is not (SQLITE_BUSY or SQLITE_LOCKED) || clock.ElapsedMilliseconds >= 1000) break;
                Thread.Sleep(25);
            }
        }
        finally
        {
            finishRc = sqlite3_backup_finish(backup);
            GC.KeepAlive(_handle);
            GC.KeepAlive(destination._handle);
        }
        if (stepRc != SQLITE_DONE || finishRc != SQLITE_OK)
            throw new InvalidOperationException($"SQLite 备份失败 (step={stepRc}, finish={finishRc})：{destination.LastError()}");
    }

    private Statement Prepare(string sql, object?[] args)
    {
        var bytes = ToUtf8Z(sql);
        var rc = sqlite3_prepare_v2(_handle, bytes, -1, out var stmt, out _);
        if (rc != SQLITE_OK)
            throw new InvalidOperationException($"SQLite 预编译失败 ({rc})：{LastError()}");
        var wrapper = new Statement(stmt);
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                int bindRc = Bind(stmt, i + 1, args[i]);
                if (bindRc != SQLITE_OK)
                    throw new InvalidOperationException($"SQLite 绑定参数失败 ({bindRc})：{LastError()}");
            }
            return wrapper;
        }
        catch
        {
            wrapper.Dispose();
            throw;
        }
    }

    private static int Bind(IntPtr stmt, int idx, object? value) => value switch
    {
        null => sqlite3_bind_null(stmt, idx),
        bool b => sqlite3_bind_int64(stmt, idx, b ? 1 : 0),
        byte by => sqlite3_bind_int64(stmt, idx, by),
        short s => sqlite3_bind_int64(stmt, idx, s),
        int i => sqlite3_bind_int64(stmt, idx, i),
        long l => sqlite3_bind_int64(stmt, idx, l),
        float f => sqlite3_bind_double(stmt, idx, f),
        double d => sqlite3_bind_double(stmt, idx, d),
        byte[] blob => sqlite3_bind_blob(stmt, idx, blob, blob.Length, SQLITE_TRANSIENT),
        string str => BindText(stmt, idx, str),
        _ => BindText(stmt, idx, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")
    };

    private static int BindText(IntPtr stmt, int idx, string str)
    {
        var bytes = Encoding.UTF8.GetBytes(str);
        return sqlite3_bind_text(stmt, idx, bytes, bytes.Length, SQLITE_TRANSIENT);
    }

    private static object? ReadColumn(IntPtr stmt, int col)
    {
        return sqlite3_column_type(stmt, col) switch
        {
            SQLITE_NULL => null,
            SQLITE_INTEGER => sqlite3_column_int64(stmt, col),
            SQLITE_FLOAT => sqlite3_column_double(stmt, col),
            SQLITE_TEXT => FromUtf8(sqlite3_column_text(stmt, col), sqlite3_column_bytes(stmt, col)),
            SQLITE_BLOB => ReadBlob(stmt, col),
            _ => null
        };
    }

    private static byte[] ReadBlob(IntPtr stmt, int col)
    {
        int len = sqlite3_column_bytes(stmt, col);
        var buf = new byte[len];
        if (len > 0)
            Marshal.Copy(sqlite3_column_blob(stmt, col), buf, 0, len);
        return buf;
    }

    private static byte[] ToUtf8Z(string s)
    {
        var count = Encoding.UTF8.GetByteCount(s);
        var buf = new byte[count + 1];
        Encoding.UTF8.GetBytes(s, 0, s.Length, buf, 0);
        return buf;
    }

    private static string FromUtf8Z(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return "";
        int len = 0;
        while (Marshal.ReadByte(ptr, len) != 0) len++;
        return FromUtf8(ptr, len);
    }

    private static string FromUtf8(IntPtr ptr, int len)
    {
        if (ptr == IntPtr.Zero || len <= 0) return "";
        var buf = new byte[len];
        Marshal.Copy(ptr, buf, 0, len);
        return Encoding.UTF8.GetString(buf);
    }

    private sealed class Statement : IDisposable
    {
        public IntPtr Handle { get; private set; }
        public Statement(IntPtr handle) => Handle = handle;
        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                sqlite3_finalize(Handle);
                Handle = IntPtr.Zero;
            }
        }
    }
}
