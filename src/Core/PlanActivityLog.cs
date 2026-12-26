using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.ThemePlan;

namespace Wtm.Core;

internal sealed class PlanActivityLog(Manager library, PlanRepository repository)
{
    private const string OldLogKey = "planActivity.v1", PolicyKey = "planActivity.policy";
    private const long MB = 1024L * 1024;
    private const int PageSize = 100;

    internal Row Policy() => Json.AsDict(library.GetPref(PolicyKey)) ??
        new Row { ["mode"] = "count", ["limit"] = 100L };

    // Leave the original, bounded list in place as the oldest records. Reading
    // settings/history does not create tables, convert data or change progress.
    private Row[] OldActivity() => (Json.AsArray(library.GetPref(OldLogKey)) ?? [])
        .Select(Json.AsDict).OfType<Row>().ToArray();
    private bool HasLog() => library.Db.QueryOne("SELECT 1 FROM sqlite_master WHERE type='table' AND name='plan_activity'") != null;
    private static int Size(Row row) => System.Text.Encoding.UTF8.GetByteCount(Json.Serialize(row));

    private void EnsureLog()
    {
        if (HasLog()) return;
        library.Db.Exec("CREATE TABLE plan_activity(seq INTEGER PRIMARY KEY,pos INTEGER NOT NULL,plan TEXT NOT NULL,status TEXT NOT NULL,data TEXT NOT NULL)");
        library.Db.Exec("CREATE INDEX pa_pos ON plan_activity(pos)");
        library.Db.Exec("CREATE INDEX pa_plan ON plan_activity(plan,seq)");
        library.Db.Exec("CREATE INDEX pa_status ON plan_activity(status,seq)");
    }

    // The log only appends and drops prefixes. Byte positions keep size-based
    // eviction indexed, even after years of logging. They exclude SQLite overhead.
    private (long seq, long end) Tail()
    {
        var row = library.Db.QueryOne("SELECT seq,pos+length(CAST(data AS BLOB)) FROM plan_activity ORDER BY seq DESC LIMIT 1");
        return row == null ? (0L, 0L) : ((long)row[0]!, (long)row[1]!);
    }

    internal Row Storage() => library.Db.RunInTransaction(() =>
    {
        var old = OldActivity();
        long count = old.Length, bytes = old.Sum(Size);
        if (HasLog() && library.Db.QueryOne("SELECT seq,pos FROM plan_activity ORDER BY seq LIMIT 1") is { } first)
        {
            var (last, end) = Tail();
            var rows = library.Db.QueryScalar<long>("SELECT count(*) FROM plan_activity");
            count += rows;
            bytes += rows == last - (long)first[0]! + 1 ? end - (long)first[1]! :
                library.Db.QueryScalar<long>("SELECT sum(length(CAST(data AS BLOB))) FROM plan_activity");
        }
        return new Row { ["count"] = count, ["bytes"] = bytes, ["policy"] = Policy() };
    });

    private void TrimActivity(Row policy, long seq, long end)
    {
        if (Text(policy, "mode") == "forever") return;
        bool size = Text(policy, "mode") == "size";
        long limit = Json.GetLong(policy, "limit")!.Value * (size ? MB : 1);
        if (seq > 0 && (size ? end : seq) > limit)
        {
            long first = library.Db.QueryScalar<long>("SELECT min(seq) FROM plan_activity");
            long rows = library.Db.QueryScalar<long>("SELECT count(*) FROM plan_activity");
            if (rows == seq - first + 1)
            {
                // The normal contiguous log can trim directly by the indexed
                // positions. Avoid walking an entire large history on each append.
                if (size) library.Db.Execute("DELETE FROM plan_activity WHERE pos<?", end - limit);
                else if (rows > limit) library.Db.Execute("DELETE FROM plan_activity WHERE seq<=?", seq - limit);
            }
            else if (size)
            {
                // An interior deletion leaves a gap in both seq and pos.
                library.Db.Execute("""
                    DELETE FROM plan_activity WHERE seq<=(
                        SELECT max(seq) FROM (
                            SELECT seq,sum(length(CAST(data AS BLOB))) OVER (ORDER BY seq DESC) AS bytes
                            FROM plan_activity
                        ) WHERE bytes>?
                    )
                    """, limit);
            }
            else if (rows > limit)
                library.Db.Execute("""
                    DELETE FROM plan_activity WHERE seq<=(
                        SELECT seq FROM plan_activity ORDER BY seq DESC LIMIT 1 OFFSET ?
                    )
                    """, limit);
        }
        var old = OldActivity();
        if (old.Length == 0) return;
        long remaining = limit - (seq == 0 ? 0 : library.Db.QueryScalar<long>(size
            ? "SELECT coalesce(sum(length(CAST(data AS BLOB))),0) FROM plan_activity"
            : "SELECT count(*) FROM plan_activity"));
        int keep = 0;
        foreach (var item in old)
        {
            remaining -= size ? Size(item) : 1;
            if (remaining < 0) break;
            keep++;
        }
        if (keep < old.Length) library.PutPref(OldLogKey, old.Take(keep).ToArray());
    }

    internal void Configure(Row input)
    {
        var mode = Text(input, "mode");
        var policy = new Row { ["mode"] = mode };
        if (mode is not ("count" or "size" or "forever")) throw new ArgumentException("请选择执行记录的保留方式。");
        if (mode != "forever")
        {
            if (Json.GetLong(input, "limit") is not long limit || limit is < 1 or > int.MaxValue)
                throw new ArgumentException("执行记录上限须为正整数。");
            policy["limit"] = limit;
            var info = Storage();
            bool trim = mode == "size" ? (long)info["bytes"]! > limit * MB : (long)info["count"]! > limit;
            if (trim && Json.GetBool(input, "confirmed") != true)
                throw new InvalidOperationException("记录数量或大小已变化，请刷新存储管理并确认清理范围。");
            if (trim)
            {
                var (seq, end) = HasLog() ? Tail() : (0L, 0L);
                TrimActivity(policy, seq, end);
            }
        }
        library.PutPref(PolicyKey, policy);
    }

    internal void Append(Row record)
    {
        EnsureLog();
        var (_, end) = Tail();
        string data = Json.Serialize(record);
        library.Db.Execute("INSERT INTO plan_activity(pos,plan,status,data) VALUES(?,?,?,?)", end, Text(record, "id"), Text(record, "status"), data);
        TrimActivity(Policy(), library.Db.LastInsertRowId(), end + System.Text.Encoding.UTF8.GetByteCount(data));
    }

    // Positive cursors are SQLite row IDs. The original list uses 0, -1, ...
    // so a new headless execution cannot shift records between pages.
    internal Row Page(Row args) => library.Db.RunInTransaction(() =>
    {
        string filter = Text(args, "filter"), id = Text(args, "id");
        bool brief = Json.GetBool(args, "brief") == true;
        int limit = brief ? 1 : PageSize;
        long before = Json.GetLong(args, "before") ?? long.MaxValue;
        string where = filter switch
        {
            "local" when ThemePlans.IsPlanId(id) => "plan=? AND ",
            "failed" => "status='failed' AND ",
            "all" or "" => "",
            _ => throw new ArgumentException("执行记录筛选无效。")
        };
        var records = new List<(long seq, Row data)>();
        if (before > 0 && HasLog())
        {
            string sql = "SELECT seq,data FROM plan_activity WHERE " + where + "seq<? ORDER BY seq DESC LIMIT ?";
            var rows = filter == "local" ? library.Db.Query(sql, id, before, limit + 1) : library.Db.Query(sql, before, limit + 1);
            foreach (var row in rows) records.Add(((long)row[0]!, Json.AsDict(Json.Deserialize((string)row[1]!))!));
        }
        if (records.Count <= limit)
        {
            int index = 0;
            foreach (var row in OldActivity())
            {
                long cursor = -index++;
                if (cursor >= before || (filter == "local" && Text(row, "id") != id) || (filter == "failed" && Text(row, "status") != "failed")) continue;
                records.Add((cursor, row));
                if (records.Count > limit) break;
            }
        }
        return new Row
        {
            ["items"] = records.Take(limit).Select(r => r.data).ToArray(),
            ["next"] = records.Count > limit ? records[limit - 1].seq : null,
            ["policy"] = Policy()
        };
    });

    // A phrase launches a fresh process. Reserve its notice in the same transaction
    // as the log entry so concurrent invocations cannot all display the first failure.
    internal bool NoticesEnabled => library.GetPref("planNotices") is not false;
    private string? ReserveNotice(PlanStep step, DateTimeOffset trigger)
    {
        if (!NoticesEnabled) return null;
        var key = "planNotice.last." + step;
        long now = trigger.ToUnixTimeSeconds();
        if (Json.AsLong(library.GetPref(key)) is long last && last <= now && now - last < 300) return null;
        library.PutPref(key, now);
        // Keep paths, theme names and raw exception text off the desktop.
        return step switch
        {
            PlanStep.Recovery => "请打开 WTM，先恢复上一次试打的设置。",
            PlanStep.Load => "无法读取方案，请在 WTM 中检查关联短语。",
            PlanStep.Connect => "无法读取当前主题，请检查清风是否正在运行。",
            PlanStep.Resolve => "请在 WTM 中检查方案的主题范围和引用。",
            _ => "未能确认切换结果，请查看 WTM 中的执行记录。"
        };
    }

    // Include rejected calls even when the switch gate was busy. Logging
    // failures must never turn a successful switch into a second switch.
    internal void LogAttempt(PlanRun run, Action<string>? reportFailure)
    {
        if (!ThemePlans.IsPlanId(run.Id)) return;
        try
        {
            var notice = library.Db.RunInTransaction(() =>
            {
                var record = run.Activity;
                if (!record.ContainsKey("name") && repository.Find(run.Id) is Row plan)
                    record["name"] = Text(plan, "name");
                Append(record);
                return reportFailure != null ? ReserveNotice(run.Step, run.Trigger) : null;
            }, immediate: true);
            if (notice != null) reportFailure?.Invoke(notice);
        }
        catch (Exception error) { System.Diagnostics.Trace.WriteLine(error.Message); }
    }
}
