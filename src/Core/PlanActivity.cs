using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class ThemePlans
{
    private const string OldLogKey="planActivity.v1", PolicyKey="planActivity.policy";
    private const long MB=1024L*1024;
    private const int PageSize=100;

    internal Row ActivityPolicy() => Json.AsDict(_lib.GetPref(PolicyKey)) ??
        new Row{["mode"]="count",["limit"]=100L};

    // Leave the original, bounded list in place as the oldest records. Reading
    // settings/history does not create tables, convert data or change progress.
    private Row[] OldActivity() => (Json.AsArray(_lib.GetPref(OldLogKey))??[])
        .Select(Json.AsDict).OfType<Row>().ToArray();
    private bool HasLog() => _lib.Db.QueryOne("SELECT 1 FROM sqlite_master WHERE type='table' AND name='plan_activity'")!=null;
    private static int Size(Row row) => System.Text.Encoding.UTF8.GetByteCount(Json.Serialize(row));

    private void EnsureLog()
    {
        if(HasLog())return;
        _lib.Db.Exec("CREATE TABLE plan_activity(seq INTEGER PRIMARY KEY,pos INTEGER NOT NULL,plan TEXT NOT NULL,status TEXT NOT NULL,data TEXT NOT NULL)");
        _lib.Db.Exec("CREATE INDEX pa_pos ON plan_activity(pos)");
        _lib.Db.Exec("CREATE INDEX pa_plan ON plan_activity(plan,seq)");
        _lib.Db.Exec("CREATE INDEX pa_status ON plan_activity(status,seq)");
    }

    // The log only appends and drops prefixes. Byte positions keep size-based
    // eviction indexed, even after years of logging. They exclude SQLite overhead.
    private (long seq,long end) Tail()
    {
        var row=_lib.Db.QueryOne("SELECT seq,pos+length(CAST(data AS BLOB)) FROM plan_activity ORDER BY seq DESC LIMIT 1");
        return row==null?(0L,0L):((long)row[0]!, (long)row[1]!);
    }

    internal Row ActivityStorage() => _lib.Db.RunInTransaction(()=>{
        var old=OldActivity();
        long count=old.Length,bytes=old.Sum(Size);
        if(HasLog() && _lib.Db.QueryOne("SELECT seq,pos FROM plan_activity ORDER BY seq LIMIT 1") is { } first)
        {
            var (last,end)=Tail();
            count+=last-(long)first[0]!+1;
            bytes+=end-(long)first[1]!;
        }
        return new Row{["count"]=count,["bytes"]=bytes,["policy"]=ActivityPolicy()};
    });

    private void TrimActivity(Row policy,long seq,long end)
    {
        if(S(policy,"mode")=="forever")return;
        bool size=S(policy,"mode")=="size";
        long limit=Json.GetLong(policy,"limit")!.Value*(size?MB:1);
        long cutoff=(size?end:seq)-limit;
        if(seq>0 && cutoff>0)
            _lib.Db.Execute(size?"DELETE FROM plan_activity WHERE pos<?":"DELETE FROM plan_activity WHERE seq<=?",cutoff);
        var old=OldActivity();
        if(old.Length==0)return;
        // Until the original tail is exhausted, the new entries start at pos 0 and seq 1.
        long remaining=-cutoff;
        int keep=0;
        foreach(var item in old)
        {
            remaining-=size?Size(item):1;
            if(remaining<0)break;
            keep++;
        }
        if(keep<old.Length)_lib.PutPref(OldLogKey,old.Take(keep).ToArray());
    }

    internal void ConfigureActivity(Row input)
    {
        var mode=S(input,"mode");
        var policy=new Row{["mode"]=mode};
        if(mode is not ("count" or "size" or "forever"))throw new ArgumentException("请选择执行记录的保留方式。");
        if(mode!="forever")
        {
            if(Json.GetLong(input,"limit") is not long limit || limit is <1 or >int.MaxValue)
                throw new ArgumentException("执行记录上限须为正整数。");
            policy["limit"]=limit;
            var info=ActivityStorage();
            bool trim=mode=="size"?(long)info["bytes"]!>limit*MB:(long)info["count"]!>limit;
            if(trim && Json.GetBool(input,"confirmed")!=true)
                throw new InvalidOperationException("记录数量或大小已变化，请刷新存储管理并确认清理范围。");
            if(trim)
            {
                var (seq,end)=HasLog()?Tail():(0L,0L);
                TrimActivity(policy,seq,end);
            }
        }
        _lib.PutPref(PolicyKey,policy);
    }

    internal void AppendActivity(Row record)
    {
        EnsureLog();
        var (seq,end)=Tail();
        string data=Json.Serialize(record);
        _lib.Db.Execute("INSERT INTO plan_activity(pos,plan,status,data) VALUES(?,?,?,?)",end,S(record,"id"),S(record,"status"),data);
        TrimActivity(ActivityPolicy(),seq+1,end+System.Text.Encoding.UTF8.GetByteCount(data));
    }

    // Positive cursors are SQLite row IDs. The original list uses 0, -1, ...
    // so a new headless execution cannot shift records between pages.
    internal Row ActivityPage(Row args) => _lib.Db.RunInTransaction(()=>{
        string filter=S(args,"filter"),id=S(args,"id");
        bool brief=Json.GetBool(args,"brief")==true;
        int limit=brief?1:PageSize;
        long before=Json.GetLong(args,"before")??long.MaxValue;
        string where=filter switch {
            "local" when IsPlanId(id)=>"plan=? AND ",
            "failed"=>"status='failed' AND ",
            "all" or ""=>"",
            _=>throw new ArgumentException("执行记录筛选无效。")
        };
        var records=new List<(long seq,Row data)>();
        if(before>0 && HasLog())
        {
            string sql="SELECT seq,data FROM plan_activity WHERE "+where+"seq<? ORDER BY seq DESC LIMIT ?";
            var rows=filter=="local"?_lib.Db.Query(sql,id,before,limit+1):_lib.Db.Query(sql,before,limit+1);
            foreach(var row in rows)records.Add(((long)row[0]!,Json.AsDict(Json.Deserialize((string)row[1]!))!));
        }
        if(records.Count<=limit)
        {
            int index=0;
            foreach(var row in OldActivity())
            {
                long cursor=-index++;
                if(cursor>=before || (filter=="local"&&S(row,"id")!=id) || (filter=="failed"&&S(row,"status")!="failed"))continue;
                records.Add((cursor,row));
                if(records.Count>limit)break;
            }
        }
        return new Row{
            ["items"]=records.Take(limit).Select(r=>r.data).ToArray(),
            ["next"]=records.Count>limit?records[limit-1].seq:null,
            ["policy"]=ActivityPolicy()
        };
    });

    internal object ExecuteFromPage(string id)
    {
        try { return Execute(id,SwitchSource.Page); }
        catch(SwitchGate.Skipped skip) { return new Row{["skipped"]=skip.Message}; }
    }

    // A phrase launches a fresh process. Reserve its notice in the same transaction
    // as the log entry so concurrent invocations cannot all display the first failure.
    private enum PlanStep { Recovery, Load, Connect, Resolve, Switch }
    internal bool NoticesEnabled => _lib.GetPref("planNotices") is not false;
    private string? ReserveNotice(PlanStep step,DateTimeOffset trigger)
    {
        if(!NoticesEnabled)return null;
        var key="planNotice.last."+step;
        long now=trigger.ToUnixTimeSeconds();
        if(Manager.ToLong(_lib.GetPref(key)) is long last && last<=now && now-last<300)return null;
        _lib.PutPref(key,now);
        // Keep paths, theme names and raw exception text off the desktop.
        return step switch {
            PlanStep.Recovery=>"请打开 WTM，先恢复上一次试打的设置。",
            PlanStep.Load=>"无法读取方案，请在 WTM 中检查关联短语。",
            PlanStep.Connect=>"无法读取当前主题，请检查清风是否正在运行。",
            PlanStep.Resolve=>"请在 WTM 中检查方案的主题范围和引用。",
            _=>"未能确认切换结果，请查看 WTM 中的执行记录。"
        };
    }

    internal string ExecuteAt(string id,SwitchSource source,DateTimeOffset trigger,Action<string>? reportFailure=null)
    {
        var step=PlanStep.Recovery;
        bool notify=false;
        var record=new Row {
            ["id"]=id,["source"]=source.ToString(),["status"]="failed",
            ["at"]=trigger.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)
        };
        try
        {
            return SwitchGate.Enter(()=>{
                var next=RunPlan(id,source,trigger,record,ref step);
                record["after"]=next;
                record["status"]=next==S(record,"before")?"kept":"switched";
                return next;
            });
        }
        catch(Exception e)
        {
            if(e is SwitchGate.Skipped)record["status"]="skipped";
            notify=source==SwitchSource.Phrase && reportFailure!=null && S(record,"status")=="failed";
            string reason=e.Message;
            if (reason.Length > 240)
            {
                int cut = char.IsHighSurrogate(reason[239]) ? 239 : 240;
                reason = reason.Substring(0, cut).TrimEnd('…') + "……";
            }
            record["reason"]=reason;
            throw;
        }
        finally
        {
            // Include rejected calls, even when the switch gate was busy. Never
            // report a successful switch as failed if diagnostics cannot be saved.
            if(IsPlanId(id))
            {
                try
                {
                    var notice=_lib.Db.RunInTransaction(()=>{
                        if(!record.ContainsKey("name") && Json.AsDict(_lib.GetPref(Key(id))) is Row plan)
                            record["name"]=S(plan,"name");
                        AppendActivity(record);
                        return notify ? ReserveNotice(step,trigger) : null;
                    },immediate:true);
                    if(notice!=null)reportFailure!(notice);
                }
                catch(Exception e) { System.Diagnostics.Trace.WriteLine(e.Message); }
            }
        }
    }

    // The caller rechecks these revisions inside the group deletion transaction.
    internal List<Row> GroupImpact(long gid)
    {
        var folders=new GroupFolders(_lib);
        var ancestors=new HashSet<long>();
        for(var parent=folders.Require(gid).Parent;parent.HasValue;parent=folders.Require(parent).Parent)
            ancestors.Add(parent.Value);
        int Impact(Row target)
        {
            if(S(target,"scope")!="group" || !long.TryParse(S(target,"value"),out var group))return 0;
            if(group==gid)return 2;
            return ancestors.Contains(group)&&Json.GetBool(target,"recursive")==true?1:0;
        }
        var all=All().ToList();
        var basic=all.Where(p=>!IsConditional(p)).ToDictionary(p=>S(p,"id"));
        var result=new List<Row>();
        foreach(var plan in all)
        {
            int severity=0;
            var details=new List<string>();
            if(!IsConditional(plan)) severity=Impact(plan);
            else
            {
                int n=0,count=Rules(plan).Length;
                foreach(var binding in Destinations(plan))
                {
                    string place=++n>count?"备用目标":"条件 "+n;
                    Row? target=Json.AsDict(binding);
                    if(binding is string id && basic.TryGetValue(id,out var linked))
                    {
                        target=linked;
                        place+=" 经「"+S(linked,"name")+"」";
                    }
                    if(target==null || Impact(target)==0)continue;
                    severity=Math.Max(severity,Impact(target));
                    details.Add(place);
                }
            }
            if(severity==0) continue;
            result.Add(new Row{
                ["name"]=S(plan,"name"),["via"]=string.Join("、",details),["broken"]=severity==2,
                ["token"]=S(plan,"id")+":"+S(plan,"revision")+":"+severity
            });
        }
        return result;
    }

    internal void CheckRemoval(long gid,List<string> confirmed)
    {
        var expected=GroupImpact(gid).Select(r=>S(r,"token"));
        if(!new HashSet<string>(confirmed,StringComparer.Ordinal).SetEquals(expected))
            throw new InvalidOperationException("方案引用已变化，请重新核对后再删除分组。");
    }
}
