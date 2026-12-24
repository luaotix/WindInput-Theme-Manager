using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Row = System.Collections.Generic.Dictionary<string, object?>;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ManagerUITest")]

namespace Wtm.Core;

public enum SwitchSource { Page, Phrase, Extension }

// One writer per Windows session. TrialRoom holds a visible lease even before
// the first temporary change and while paused (when there is no journal).
internal static class SwitchGate
{
    internal sealed class Skipped(string message, bool retryOnInput=false) : InvalidOperationException(message)
    {
        internal bool RetryOnInput { get; } = retryOnInput;
    }
    private const string SessionGate = @"Local\WTM.ThemeSwitch.v1";
    private static string? _gate;
    private static string Name => Interlocked.CompareExchange(ref _gate,SessionGate,null) ?? SessionGate;

    // Isolate mock writers before the first gate use. The window test and its
    // command children share one scope. Real hosts always use the session gate.
    internal static void InitializeTestScope(Guid run)
    {
        if (run==Guid.Empty || Interlocked.CompareExchange(ref _gate,SessionGate+".Test."+run.ToString("N"),null)!=null)
            throw new InvalidOperationException("测试隔离标识无效或切换互斥已经初始化。");
    }
    public static T Enter<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, Name);
        try
        {
            if (!mutex.WaitOne(0)) throw new Skipped("正在处理另一次主题切换，请稍后再试。",retryOnInput:true);
        }
        catch (AbandonedMutexException) { /* ownership transferred, check the journal below */ }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    public static EventWaitHandle StartTrial()
    {
        var lease = new EventWaitHandle(false, EventResetMode.ManualReset, Name + ".Trial", out bool created);
        if (created) return lease;
        lease.Dispose();
        throw new InvalidOperationException("已有窗口正在试打。");
    }

    public static void Check(Manager lib)
    {
        if (EventWaitHandle.TryOpenExisting(Name + ".Trial", out var lease))
        {
            lease.Dispose();
            throw new Skipped("正在试打，已暂停主题切换。",retryOnInput:true);
        }
        if (lib.GetPref(TrialRoom.JournalKey) != null || lib.GetPref("trial") != null || lib.Room.Original != null)
            throw new InvalidOperationException("请先退出试打或恢复上次试打设置。");
    }
}

public sealed partial class ThemePlans
{
    private const string Prefix = "themePlan.v1.";
    private readonly Manager _lib;
    private List<Row> _installed=new();
    private string? _snapshotCurrent;
    private string? PlanCurrent => _snapshotCurrent??_lib.Current;
    internal void SetInstalled(List<Row> items)
    {
        _snapshotCurrent=null;
        _installed=items.Select(t=>new Row(t)).ToList();
    }
    private void ReadInstalled()
    {
        var (items,current)=_lib.Wind.Scan(planOnly:true);
        if(string.IsNullOrEmpty(current)) throw new InvalidOperationException("清风未连接，无法更新试算。");
        _installed=items;
        _snapshotCurrent=current;
    }

    internal Row Snapshot()
    {
        ReadInstalled();
        return new Row {["items"]=_installed,["current"]=PlanCurrent,["plans"]=List()};
    }
    private readonly Random _random = new(Guid.NewGuid().GetHashCode());
    internal ThemePlans(Manager lib) => _lib = lib;
    private static string S(Row r, string field) => Json.GetString(r, field) ?? "";
    private static string[] Strings(Row r, string field) =>
        r.TryGetValue(field, out var value) ? (Json.AsArray(value) ?? []).OfType<string>().ToArray() : [];
    internal const string IdPattern = "[0-9a-f]{8}";
    public static bool IsPlanId(string? id) => id != null && Regex.IsMatch(id, @"\A" + IdPattern + @"\z");
    private static string Key(string id) => IsPlanId(id) ? Prefix + id :
        throw new ArgumentException("无效的主题方案编号。");
    internal Row Load(string id) => Json.AsDict(_lib.GetPref(Key(id))) ??
        throw new InvalidOperationException("主题方案已不存在，请刷新。");
    internal HashSet<string> LocalIds() => new(_lib.Db.Query("SELECT key FROM prefs WHERE key LIKE ?", Prefix + "%")
        .Select(r => ((string)r[0]!).Substring(Prefix.Length)), StringComparer.Ordinal);
    private IEnumerable<Row> All() => _lib.Db.Query("SELECT value FROM prefs WHERE key LIKE ? ORDER BY key", Prefix + "%")
        .Select(r => Json.AsDict(Json.Deserialize((string)r[0]!)) ?? throw new InvalidOperationException("主题方案格式无效。"))
        .OrderBy(r => S(r, "name"), StringComparer.CurrentCultureIgnoreCase);

    // 侧栏和所有方案编辑入口只提供当前模式可选的来源。旧方案的执行和试算仍按原署名匹配。
    private static readonly Dictionary<string,string> SourceNames = new() {
        ["all"]="全部已安装主题", ["mine"]="我的作品", ["fav"]="我的收藏",
        ["group"]="我的分组", ["author"]="主题作者", ["series"]="主题系列"
    };
    internal Dictionary<string,string> AvailableSources() =>
        SourceNames.Where(pair=>pair.Key!="mine" || _lib.Creator).ToDictionary(pair=>pair.Key,pair=>pair.Value);

    private static HashSet<string> RestrictedPlans(List<Row> plans, Dictionary<string,string> available)
    {
        bool Restricted(Row source) => !available.ContainsKey(S(source,"scope"));
        var ids=plans.Where(p=>IsContainer(p)?Destinations(p).OfType<Row>().Any(Restricted):Restricted(p))
            .Select(p=>S(p,"id")).ToHashSet(StringComparer.Ordinal);
        if(ids.Count==0)return ids;
        // Up to two reference edges. Parents can sort ahead of their children.
        for(int level=0;level<2;level++)
            foreach(var parent in plans.Where(IsContainer))
                if(References(parent).Any(ids.Contains))ids.Add(S(parent,"id"));
        return ids;
    }

    private void CheckSourceChanges(Row plan, Row? prior, List<Row> existing)
    {
        var available=AvailableSources();
        if(available.Count==SourceNames.Count) return;
        // 允许原有条件调序、改名或移除，不能通过新增条件、备用目标或引用扩大受限来源。
        var restricted=RestrictedPlans(existing,available);
        IEnumerable<string> RestrictedChoices(Row entry)
        {
            IEnumerable<object?> choices=IsContainer(entry)?Destinations(entry):new object[]{entry};
            foreach(var choice in choices)
            {
                if(choice is Row direct && !available.ContainsKey(S(direct,"scope"))) yield return S(direct,"scope");
                if(choice is string id && restricted.Contains(id)) yield return id;
            }
        }
        var kept=prior==null?new List<string>():RestrictedChoices(prior).ToList();
        foreach(var choice in RestrictedChoices(plan))
            if(!kept.Remove(choice)) throw new InvalidOperationException("此来源仅在制作模式下可选。也可以改用「主题作者」。");
    }

    private Row Normalize(Row input, bool preview=false)
    {
        string name = S(input,"name").Trim(), scope = S(input,"scope"), mode = S(input,"mode"), value = S(input,"value").Trim();
        if (name.Length is < 1 or > 64 || name.Any(char.IsControl)) throw new ArgumentException("请填写 1 至 64 个字的方案名称。");
        if (IsMix(input)) return NormalizeMix(input,name,preview);
        if (IsConditional(input)) return NormalizeConditions(input,name,preview);
        if (mode is not ("cycle" or "random" or "round")) throw new ArgumentException("请选择切换策略。");
        if (!SourceNames.ContainsKey(scope))
            throw new ArgumentException("请选择主题来源。");
        if (scope == "group" && !long.TryParse(value, out _)) throw new ArgumentException("请选择分组。");
        if ((scope is "author" or "series") && value.Length == 0) throw new ArgumentException("请选择来源。");
        if (scope is "mine" or "all" or "fav") value = "";
        return new()
        {
            ["id"]=S(input,"id"), ["name"]=name, ["mode"]=mode, ["scope"]=scope, ["value"]=value,
            ["draw"]=mode=="cycle"?null:NormalizeDraw(Field(input,"draw")),
            ["recursive"]=scope == "group" && Json.GetBool(input,"recursive")==true,
            ["tags"]=Strings(input,"tags").Distinct(StringComparer.Ordinal).OrderBy(t=>t,StringComparer.Ordinal).ToArray()
        };
    }

    private List<string> Pool(Row plan, List<Row> items)
    {
        var source = S(plan,"scope");
        var value = S(plan,"value");
        var tags = Strings(plan,"tags");
        IEnumerable<Row> eligible = items.Where(t => Json.GetBool(t,"installed") != false && S(t,"id").Length > 0
            && (tags.Length == 0 || !tags.Except(Strings(t,"tags"), StringComparer.Ordinal).Any()));
        if (source == "mine")
        {
            if (_lib.Author.Trim().Length == 0) throw new InvalidOperationException("请先在制作模式的工作区设置制作者名字。");
            eligible = eligible.Where(t => Works.IsMine(t, _lib.Author));
        }
        else if (source == "fav")
        {
            var favorites = new HashSet<string>(_lib.Db.Query("SELECT theme FROM favorites").Select(r=>(string)r[0]!),StringComparer.Ordinal);
            eligible = eligible.Where(t=>favorites.Contains(S(t,"id")));
        }
        else if (source is "author" or "series")
            eligible = eligible.Where(t=>string.Equals(S(t,source).Trim(),value,StringComparison.OrdinalIgnoreCase));
        else if (source == "group")
        {
            var folders = new GroupFolders(_lib);
            var gid = long.Parse(value);
            folders.Require(gid);
            var groups = Json.GetBool(plan,"recursive")==true ? folders.Branch(gid) : new List<long>{gid};
            var allowed = new HashSet<string>(eligible.Select(t=>S(t,"id")),StringComparer.Ordinal);
            return groups.SelectMany(id=>_lib.OrderedMemberIds(id)).Where(allowed.Contains).Distinct(StringComparer.Ordinal).ToList();
        }
        else if (source != "all") throw new InvalidOperationException("主题来源无效。");
        return eligible.Select(t=>S(t,"id")).Distinct(StringComparer.Ordinal).OrderBy(k=>k,StringComparer.Ordinal).ToList();
    }

    private Row Describe(Row plan,List<Row> items)
    {
        var view = new Row(plan);
        try
        {
            var keys=Pool(plan,items);
            view["keys"]=keys;
            if(S(plan,"mode")=="round") DescribeRound(view,keys,Strings(plan,"seen"));
            else view["used"]=0;
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException)
        {
            view["error"]=e.Message;view["keys"]=Array.Empty<string>();view["used"]=0;
            if(S(plan,"scope")=="group") view["broken"]=e.Message;
        }
        view.Remove("seen");
        view.Remove("holds");
        return view;
    }
    public List<Row> List()
    {
        var now=DateTime.Now;
        var views=All().Select(p=>IsContainer(p)?DescribeConditions(p,now):Describe(p,_installed)).ToList();
        var unavailable=RestrictedPlans(views,AvailableSources());
        foreach(var view in views)
        {
            string id=S(view,"id");
            view["referencedBy"]=Parents(views,id).Select(p=>new Row {
                ["id"]=S(p,"id"),["name"]=S(p,"name"),["revision"]=S(p,"revision"),
                ["indirect"]=!References(p).Contains(id)
            }).ToArray();
            if(IsContainer(view))
            {
                view["depth"]=References(view).Any(x=>views.Any(v=>S(v,"id")==x&&IsContainer(v)))?3:2;
                view["restricted"]=unavailable.Contains(id);
            }
        }
        return views;
    }
    public Row Preview(Row input)
    {
        if(Json.GetBool(input,"useSnapshot")!=true) ReadInstalled();
        var plan=Normalize(input,preview:true);
        if(IsPlanId(S(plan,"id")) && Json.GetBool(input,"reset")!=true &&
            Json.AsDict(_lib.GetPref(Key(S(plan,"id")))) is Row prior)
        {
            if(IsContainer(plan))
            {
                // A draft may still have unresolved destinations. LastChoice checks the
                // selected slot, target signature and live pool after binding succeeds.
                if(prior.TryGetValue("lost",out var lost)) plan["lost"]=lost;
                if(prior.TryGetValue("holds",out var holds)) plan["holds"]=holds;
                KeepRounds(plan,prior);
                KeepMix(plan,prior);
            }
            else if(S(plan,"mode")=="round" && S(prior,"mode")=="round") plan["seen"]=Strings(prior,"seen");
        }
        var at=DateTime.Now;
        var sample=IsContainer(plan)?S(input,"previewAt"):"";
        if (sample.Length!=0 && !DateTime.TryParseExact(sample,"yyyy-MM-ddTHH:mm",
            System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out at))
            throw new ArgumentException("请填写完整的试算日期和时间。");
        DateTimeOffset instant;
        try { instant = new DateTimeOffset(at); }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("试算时间超出本地时区可表示的范围，请调整日期或时间。");
        }
        var result=IsContainer(plan)?DescribeConditions(plan,at):Describe(plan,_installed);
        if(IsConditional(plan)) result["coverage"]=Coverage(plan,at,DateTime.Now);
        if(IsContainer(plan)&&IsPlanId(S(plan,"id")))
        {
            try{CheckIncoming(plan,All().ToList());}
            catch(InvalidOperationException ex){result["broken"]=ex.Message;}
        }
        if(result.ContainsKey("routing")&&!input.ContainsKey("drawCount"))PreviewRoutes(result,plan,instant,-1);
        if(input.ContainsKey("drawCount") && !result.ContainsKey("error"))
        {
            var count=Json.GetLong(input,"drawCount");
            if(count is not (-1 or 0 or 10 or 100)) throw new ArgumentException("请选择有效的试算次数。");
            if(result.ContainsKey("routing")) PreviewRoutes(result,plan,instant,(int)count.Value);
            else if(!IsMix(plan)) PreviewDraw(result,plan,instant,(int)count.Value);
        }
        return result;
    }
    // Headless previews validate the same references, mode and optimistic revision
    // as a write. Save repeats these checks inside the immediate transaction.
    private Row PrepareForSave(Row input)
    {
        var plan = Normalize(input);
        string id = S(plan,"id");
        var existing=All().ToList();
        if (existing.Any(r=>S(r,"id")!=id && string.Equals(S(r,"name"),S(plan,"name"),StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("已有同名主题方案。");
        if (S(plan,"scope")=="group") new GroupFolders(_lib).Require(long.Parse(S(plan,"value")));
        Row? prior=null;
        if (id.Length==0)
        {
            // Reserve missing targets too, so a new plan cannot inherit a broken reference.
            var reserved=LocalIds();
            reserved.UnionWith(existing.Where(IsContainer).SelectMany(References));
            do { id=Guid.NewGuid().ToString("N").Substring(0,8); } while (reserved.Contains(id));
            plan["id"]=id;
        }
        else
        {
            prior=Load(id);
            if (IsContainer(prior)!=IsContainer(plan)) throw new ArgumentException("请新建另一种类型的方案。");
            if (S(prior,"revision")!=S(input,"revision")) throw new InvalidOperationException("方案已在其他窗口修改，请刷新。");
            if (IsContainer(plan)&&Json.GetBool(input,"reset")!=true)
            {
                KeepRounds(plan,prior);
                KeepMix(plan,prior);
            }
            if (Json.GetBool(input,"reset")!=true) KeepHolds(plan,prior);
            if (S(prior,"mode")=="round" && S(plan,"mode")=="round" && Json.GetBool(input,"reset")!=true)
                plan["seen"]=Strings(prior,"seen");
        }
        CheckIncoming(plan,existing);
        CheckSourceChanges(plan,prior,existing);
        return plan;
    }

    public Row Save(Row input) => SaveCore(input,false);
    internal Row SaveFromCli(Row input) => SaveCore(input,true);

    private Row SaveCore(Row input,bool checkTrial) => SwitchGate.Enter(()=>_lib.Db.RunInTransaction(()=>
    {
        if(checkTrial)SwitchGate.Check(_lib);
        var plan=PrepareForSave(input);
        var id=S(plan,"id");
        plan["revision"]=Guid.NewGuid().ToString("N");
        _lib.PutPref(Key(id),plan);
        return IsContainer(plan)?DescribeConditions(plan,DateTime.Now):Describe(plan,_installed);
    },immediate:true));

    public bool Delete(string id,string revision,List<string>? confirmed=null) => SwitchGate.Enter(()=>
    {
        var target=Load(id);
        if(S(target,"revision")!=revision) throw new InvalidOperationException("方案已修改，请刷新。");
        var parents=Parents(All().ToList(),id);
        var expected=parents.Select(p=>S(p,"id")+":"+S(p,"revision")).ToArray();
        if (!new HashSet<string>(confirmed??[],StringComparer.Ordinal).SetEquals(expected))
            throw new InvalidOperationException("引用关系已变化，请刷新后核对受影响的组合方案再删除。");
        if(_lib.Phrase.HasPlanLink(id)) throw new InvalidOperationException("请先删除此方案的关联短语。");
        _lib.Db.RunInTransaction(()=>{
            foreach(var parent in parents.Where(p=>References(p).Contains(id)))
            {
                var lost=Json.AsDict(Field(parent,"lost"))??new Row();
                lost[id]=S(target,"name");
                parent["lost"]=lost;
                parent["revision"]=Guid.NewGuid().ToString("N");
                _lib.PutPref(Key(S(parent,"id")),parent);
            }
            _lib.Db.Execute("DELETE FROM prefs WHERE key=?",Key(id));
        },immediate:true);
        return true;
    });

    public string Execute(string id, SwitchSource source) => ExecuteAt(id,source,DateTimeOffset.Now);

    public string ExecutePhrase(string id,Action<string> reportFailure) =>
        ExecuteAt(id,SwitchSource.Phrase,DateTimeOffset.Now,reportFailure);

    private string RunPlan(string id,SwitchSource source,DateTimeOffset trigger,Row record,ref PlanStep step)
    {
        SwitchGate.Check(_lib);
        step=PlanStep.Load;
        var plan=Load(id);
        record["name"]=S(plan,"name");
        var triggerTime=trigger.DateTime;
        var clock=triggerTime;
        long last=Manager.ToLong(_lib.GetPref("lastManualSwitch")) ?? 0;
        long now=trigger.ToUnixTimeMilliseconds();
        if (source==SwitchSource.Extension && now>=last && now-last<5000)
            throw new SwitchGate.Skipped("刚刚手动切换过主题，本次自动切换已跳过。",retryOnInput:true);

        // Do not call Refresh here. It restores unfinished trials and can scan project directories.
        step=PlanStep.Connect;
        var (items,current)=_lib.Wind.Scan(planOnly:true);
        if (string.IsNullOrEmpty(current)) throw new InvalidOperationException("清风未连接。");
        record["before"]=current;
        step=PlanStep.Resolve;
        Row? owner=null,period=null;
        bool direct=false;
        if (IsContainer(plan))
        {
            CheckBindings(plan);
            if(IsMix(plan))
                return RunRoute(plan,items,current,source,trigger,record,ref step);
            var (binding,number)=Resolve(plan,triggerTime);
            if (binding is "") throw new SwitchGate.Skipped("当前时间没有命中条件，已保持原主题。");
            var target=BoundTarget(binding,plan);
            if(IsMix(target))return RunRoute(plan,items,current,source,trigger,record,ref step);
            record["number"]=number;
            clock=PeriodClock(plan,number,triggerTime);
            owner=plan;
            period=PeriodAt(owner,number);
            direct=binding is not string;
            plan=target;
            record["target"]=S(plan,"name");
            record["path"]=new[]{S(owner,"name"),(number==0?"备用目标":"条件 "+number)+" · "+S(plan,"name")};
            record["levels"]=new[]{Branch.LevelName(owner),Branch.LevelName(plan)};
            if (direct) plan["seen"]=Strings(DirectRounds(owner),RoundKey(plan));
        }
        var keys=Pool(plan,items);
        if (keys.Count==0) throw new SwitchGate.Skipped("当前范围没有匹配的已安装主题，已保持原主题。");
        string next;
        var mode=S(plan,"mode");
        var settings=Json.AsDict(Field(plan,"draw"));
        var lastChoice=owner==null?null:LastChoice(owner,period,plan,keys);
        var pinned=HeldTheme(lastChoice,period,clock);
        record["held"]=pinned!=null;
        if(pinned!=null)
        {
            next=pinned;
            if(next==current)
            {
                if(source!=SwitchSource.Extension) _lib.PutPref("lastManualSwitch",now);
                return current;
            }
        }
        else if(mode=="cycle") next=NextCycle(keys,lastChoice,current);
        else if(mode is "random" or "round")
        {
            var seen = new HashSet<string>(mode=="round"?Strings(plan,"seen"):Array.Empty<string>(),StringComparer.Ordinal);
            var draw=settings??new Row();
            var data=ReadDrawData(keys,items,current,draw);
            var weights=NextWeights(keys,current,seen,draw,data,now,null,out _);
            if(weights.Count==0) throw new SwitchGate.Skipped("唯一匹配的主题已在使用。");
            next=Pick(weights,_random);
            if(mode=="round"){seen.Add(next);plan["seen"]=seen.ToArray();}
        }
        else throw new InvalidOperationException("切换策略无效。");
        step=PlanStep.Switch;
        if(next!=current) _lib.Wind.Switch(next,current,plan:true);
        else if(period==null) throw new SwitchGate.Skipped("唯一匹配的主题已在使用。");
        _lib.Db.RunInTransaction(()=>
        {
            if(pinned==null)
            {
                if(direct && mode=="round")
                {
                    var rounds=DirectRounds(owner!);
                    rounds[RoundKey(plan)]=plan["seen"];
                    owner!["rounds"]=rounds;
                }
                if(!direct && mode=="round") _lib.PutPref(Key(S(plan,"id")),plan);
                if(period!=null) RememberChoice(owner!,period,plan,next,clock);
                if(period!=null || (direct && mode=="round")) _lib.PutPref(Key(id),owner);
            }
            if(next!=current) _lib.RecordSwitch(next,current,source!=SwitchSource.Extension);
            else if(source!=SwitchSource.Extension) _lib.PutPref("lastManualSwitch",now);
        },immediate:true);
        return next;
    }
}
