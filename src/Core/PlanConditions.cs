using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class ThemePlans
{
    private const string Conditional = "conditional";
    private static bool IsConditional(Row plan) => S(plan, "mode") == Conditional;

    private static Row[] Rules(Row plan) =>
        (plan.TryGetValue("rules", out var value) ? Json.AsArray(value) : null)?
        .Select(r => Json.AsDict(r) ?? throw new ArgumentException("条件格式无效。")).ToArray()
        ?? throw new ArgumentException("请添加切换条件。");

    // Existing string IDs remain references. A direct source lives inside this plan only.
    private static object? Field(Row row,string key) => row.TryGetValue(key,out var value)?value:null;
    private static IEnumerable<object?> Destinations(Row plan) =>
        Rules(plan).Select(r=>Field(r,"target")).Append(Field(plan,"fallback")??"");
    private static IEnumerable<string> References(Row plan) =>
        Destinations(plan).OfType<string>().Where(id=>id.Length!=0).Distinct(StringComparer.Ordinal);

    private Row Direct(Row raw)
    {
        string scope=S(raw,"scope"), value=S(raw,"value").Trim();
        if (IsContainer(raw)) throw new ArgumentException("请选择已保存的组合方案。");
        var result=Normalize(new Row {
            ["name"]="直接选择",["mode"]=S(raw,"mode"),["scope"]=scope,
            ["draw"]=Field(raw,"draw"),
            ["value"]=value,["recursive"]=Json.GetBool(raw,"recursive")==true
        });
        result["name"]=scope switch {
            "group"=>"分组 · "+new GroupFolders(_lib).Require(long.Parse(value)).Name,
            "author"=>"作者 · "+value, "series"=>"系列 · "+value,
            "mine" when !_lib.Creator=>"按制作者署名",
            "mine" or "fav" or "all"=>SourceNames[scope],
            _=>throw new ArgumentException("主题来源无效。")
        };
        return result;
    }

    private Row BoundTarget(object? binding,Row owner)
    {
        if (Json.AsDict(binding) is Row raw) return Direct(raw);
        if (binding is not string id || !IsPlanId(id) || id==S(owner,"id"))
            throw new ArgumentException("请选择普通方案、组合方案或主题来源。");
        var lost=Json.AsDict(Field(owner,"lost"));
        if (lost!=null && lost.ContainsKey(id))
            throw new InvalidOperationException($"方案「{S(lost,id)}」已删除，请重新选择。");
        var target=Load(id);
        if (S(target,"scope")=="group") new GroupFolders(_lib).Require(long.Parse(S(target,"value")));
        return target;
    }

    private static bool IsMix(Row plan) => S(plan,"mode")=="combine";
    private static bool IsContainer(Row plan) => IsMix(plan)||IsConditional(plan);
    private static string TargetKey(object? binding) => binding is Row direct ? RoundKey(direct) : binding as string??"";

    private Row NormalizeMix(Row input,string name,bool preview)
    {
        var pick=S(input,"pick");
        if(pick is not ("cycle" or "round" or "random"))throw new ArgumentException("请选择目标切换方式。");
        var rules=Rules(input);
        if(rules.Length<2)throw new ArgumentException("请至少添加两个目标。");
        var unique=new HashSet<string>(StringComparer.Ordinal);
        var rows=new List<Row>();
        foreach(var rule in rules)
        {
            var binding=Field(rule,"target");
            if(binding is Row raw)binding=Direct(raw);
            if(binding is not Row && !IsPlanId(binding as string))
                throw new ArgumentException($"目标 {rows.Count+1} · 请选择方案或主题来源。");
            if(!unique.Add(TargetKey(binding)))
                throw new ArgumentException($"目标 {rows.Count+1} 重复，请更换来源或引用另一份方案。");
            rows.Add(new Row{["target"]=binding});
        }
        var plan=new Row {["id"]=S(input,"id"),["mode"]="combine",["pick"]=pick,["name"]=name,["rules"]=rows};
        if(!preview)CheckBindings(plan);
        return plan;
    }

    // A target's identity follows it across reordering. Only the parent owns
    // the order of targets. A referenced plan keeps its own draw history.
    private static void KeepMix(Row plan,Row prior)
    {
        if(!IsContainer(plan)||!IsContainer(prior))return;
        var keys=Destinations(plan).Select(TargetKey).Where(k=>k!="").ToHashSet(StringComparer.Ordinal);
        if(IsMix(plan)&&S(plan,"pick")==S(prior,"pick"))
        {
            if(keys.Contains(S(prior,"lastTarget")))plan["lastTarget"]=prior["lastTarget"];
            plan["usedTargets"]=Strings(prior,"usedTargets").Where(keys.Contains).ToArray();
        }
        var cursors=Json.AsDict(Field(prior,"cursors"));
        if(cursors!=null)plan["cursors"]=cursors.Where(x=>keys.Contains(x.Key)).ToDictionary(x=>x.Key,x=>x.Value);
    }

    private static List<Row> Parents(List<Row> existing,string id)
    {
        var direct=existing.Where(p=>IsContainer(p)&&References(p).Contains(id)).ToList();
        var set=direct.Select(p=>S(p,"id")).ToHashSet(StringComparer.Ordinal);
        return direct.Concat(existing.Where(p=>IsContainer(p)&&!set.Contains(S(p,"id"))&&References(p).Any(set.Contains))).ToList();
    }

    // A path contains at most two decisions and one terminal source. Count
    // inline and saved sources alike. Check every edge, even inactive ones.
    internal void CheckBindings(Row plan)
    {
        void Visit(Row node,int depth,bool timed,HashSet<string> path)
        {
            if(!IsContainer(node))
            {
                if(S(node,"scope")=="group")new GroupFolders(_lib).Require(long.Parse(S(node,"value")));
                if(S(node,"scope")=="mine"&&_lib.Author.Trim().Length==0)
                    throw new InvalidOperationException("请先在制作模式的工作区设置制作者名字。");
                return;
            }
            if(!path.Add(S(node,"id")))throw new InvalidOperationException("不能循环引用方案。");
            if(depth>=3)throw new InvalidOperationException("最多三层，第三层只能选择普通方案或主题来源。");
            if(timed&&IsConditional(node))throw new InvalidOperationException("同一路径只能按时间选择一次。");
            int n=0,count=Rules(node).Length;
            var issues=new List<string>();
            foreach(var binding in Destinations(node))
            {
                n++;
                if(n>count && binding is "")continue;
                try
                {
                    var target=BoundTarget(binding,node);
                    if(IsContainer(target)&&IsConditional(node)&&PeriodAt(node,n>count?0:n)!=null)
                        throw new ArgumentException("周期只能设在直接选主题的目标上。");
                    Visit(target,depth+1,timed||IsConditional(node),new HashSet<string>(path));
                }
                catch(Exception ex) when(ex is ArgumentException or InvalidOperationException)
                {
                    var where=n>count?"备用目标":IsMix(node)?$"目标 {n}":$"条件 {n}";
                    issues.Add(where+" · "+ex.Message);
                }
            }
            if(issues.Count>0)throw new InvalidOperationException(string.Join("；",issues));
        }
        Visit(plan,1,false,new());
    }

    // Saving an intermediate node must not create a fourth level upstream.
    private static void CheckIncoming(Row plan,List<Row> existing)
    {
        if(!IsContainer(plan)||S(plan,"id")=="")return;
        var parents=Parents(existing,S(plan,"id"));
        if(parents.Count==0)return;
        var children=References(plan).ToHashSet(StringComparer.Ordinal);
        if(existing.Any(p=>IsContainer(p)&&children.Contains(S(p,"id"))))
            throw new InvalidOperationException("此方案已被引用，继续嵌套将超过三层。请直接选主题来源或普通方案。");
        if(IsConditional(plan)&&parents.Any(IsConditional))
            throw new InvalidOperationException("上级已按时间选择，同一路径只能按时间选择一次。");
    }

    private static string RoundKey(Row direct) =>
        Json.Serialize(new object[]{S(direct,"scope"),S(direct,"value"),Json.GetBool(direct,"recursive")==true});

    private static Row DirectRounds(Row plan) => Json.AsDict(Field(plan,"rounds"))??new Row();

    private static void KeepRounds(Row plan,Row prior)
    {
        var previous=DirectRounds(prior);
        var rounds=new Row();
        foreach (var target in Destinations(plan).OfType<Row>().Where(r=>S(r,"mode")=="round"))
        {
            string key=RoundKey(target);
            if (previous.TryGetValue(key,out var seen)) rounds[key]=seen;
        }
        plan["rounds"]=rounds;
    }

    private static bool Valid(string text, string format) =>
        DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private Row NormalizeConditions(Row input, string name, bool preview)
    {
        // Timing remains meaningful while a destination is missing or still being edited.
        object? Destination(object? raw)
        {
            if (raw is not Row direct) return raw;
            try { return Direct(direct); }
            catch (Exception ex) when (preview && ex is (ArgumentException or InvalidOperationException))
            {
                return direct; // CheckBindings reports the position. Never persisted.
            }
        }
        var id = S(input,"id");
        var rules = Rules(input);
        if (rules.Length == 0) throw new ArgumentException("请至少添加一条条件。");
        var normalized = new List<Row>();
        var slots=new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            string prefix = $"第 {normalized.Count+1} 条条件";
            var target = Destination(Field(rule,"target"));
            string start=S(rule,"start"), end=S(rule,"end"), days=S(rule,"days");
            if (!rule.ContainsKey("days")) days="1234567";
            if (Json.GetBool(rule,"allDay")==true || (!rule.ContainsKey("allDay") && start=="" && end=="")) start=end="";
            else if (!Valid(start,"HH:mm") || !Valid(end,"HH:mm") || start==end)
                throw new ArgumentException(prefix+"请设置不同的起止时间，或勾选全天。");
            if (days.Length==0 || days.Any(c=>c<'1'||c>'7'))
                throw new ArgumentException(prefix+"请至少勾选一天。");
            string from=S(rule,"from"), to=S(rule,"to");
            if (from.Length!=0 || to.Length!=0)
            {
                if (!Valid(from,"yyyy-MM-dd") || !Valid(to,"yyyy-MM-dd") || string.CompareOrdinal(from,to)>0)
                    throw new ArgumentException(prefix+"请检查起止日期。");
            }
            normalized.Add(new Row {
                ["period"]=NormalizePeriod(Field(rule,"period"),slots,prefix),
                ["target"]=target, ["start"]=start, ["end"]=end, ["allDay"]=start.Length==0,
                ["days"]=new string(days.Distinct().OrderBy(c=>c).ToArray()), ["from"]=from, ["to"]=to
            });
        }
        var fallback=Field(input,"fallback")??"";
        var plan = new Row {
            ["id"]=id, ["name"]=name, ["mode"]=Conditional, ["rules"]=normalized,
            ["fallbackPeriod"]=fallback is ""?null:NormalizePeriod(Field(input,"fallbackPeriod"),slots,"备用目标"),
            ["fallback"]=Destination(fallback)
        };
        if (!preview) CheckBindings(plan);
        return plan;
    }

    private static bool Matches(Row rule,DateTime at) => new Window(rule).Matches(at);

    private static (object? Binding,int Number) Resolve(Row plan,DateTime at)
    {
        var rules=Rules(plan);
        for (int i=0;i<rules.Length;i++)
            if (Matches(rules[i],at)) return (Field(rules[i],"target"),i+1);
        return (Field(plan,"fallback")??"",0);
    }

    private Row DescribeConditions(Row plan, DateTime at)
    {
        if(IsMix(plan))return DescribeMix(plan,at);
        var (binding,number)=Resolve(plan,at);
        var result=new Row(plan) {
            ["checkedAt"]=at.ToString("yyyy-MM-ddTHH:mm",CultureInfo.InvariantCulture),
            ["matched"]=number, ["keys"]=Array.Empty<string>()
        };
        result.Remove("rounds");
        result.Remove("cursors");
        result.Remove("holds");
        try { CheckBindings(plan); }
        catch(InvalidOperationException ex) { result["broken"]=ex.Message; }
        if (number==0 && binding is "") return result;
        try
        {
            var target=BoundTarget(binding,plan);
            if(IsMix(target)&&!result.ContainsKey("broken"))return DescribeMix(plan,at);
            result["targetName"]=S(target,"name");
            result["targetMode"]=S(target,"mode");
            result["targetDraw"]=Field(target,"draw");
            var keys=Pool(target,_installed);
            result["keys"]=keys;
            var period=PeriodAt(plan,number);
            result["targetPeriod"]=period;
            var last=LastChoice(plan,period,target,keys);
            var clock=PeriodClock(plan,number,at);
            result["held"]=HeldTheme(last,period,clock);
            if(S(target,"mode")=="round")
                DescribeRound(result,keys,binding is string ? Strings(target,"seen") : Strings(DirectRounds(plan),RoundKey(target)));
            if(clock.Date!=at.Date) result["startDay"]=clock.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            if(period!=null && S(period,"unit")=="custom")
            {
                var start=PeriodStart(period,clock);
                var length=(int)Json.GetLong(period,"days")!.Value;
                var end=start.AddDays(Math.Min(length-1,(DateTime.MaxValue-start).Days));
                result["periodStart"]=start.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                result["periodEnd"]=end.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            }
            if(S(target,"mode")=="cycle" && keys.Count>0)
                result["cycleNext"]=result["held"]??NextCycle(keys,last,PlanCurrent??"");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            result["targetWarning"]=ex.Message;
        }
        return result;
    }
}
