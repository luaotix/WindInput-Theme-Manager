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
        if (IsConditional(raw)) throw new ArgumentException("不能嵌套条件方案。");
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
            throw new ArgumentException("请选择普通方案或主题来源。");
        var lost=Json.AsDict(Field(owner,"lost"));
        if (lost!=null && lost.ContainsKey(id))
            throw new InvalidOperationException($"普通方案「{S(lost,id)}」已删除，请重新选择。");
        var target=Load(id);
        if (IsConditional(target)) throw new ArgumentException("不能嵌套条件方案。");
        if (S(target,"scope")=="group") new GroupFolders(_lib).Require(long.Parse(S(target,"value")));
        return target;
    }

    // Validate the whole chain, even if today's rule would have used a different target.
    internal void CheckBindings(Row plan)
    {
        if (!IsConditional(plan))
        {
            if(S(plan,"scope")=="group")new GroupFolders(_lib).Require(long.Parse(S(plan,"value")));
            return;
        }
        var issues = new List<string>();
        int i=0, count=Rules(plan).Length;
        foreach(var binding in Destinations(plan))
        {
            i++;
            if (i>count && binding is "") continue;
            try
            {
                var target=BoundTarget(binding,plan);
                var scope=S(target,"scope");
                // Authors and series are filters. An empty pool can refill without repairing the plan.
                if (scope=="mine" && _lib.Author.Trim().Length==0)
                    throw new InvalidOperationException("请先在制作模式的工作区设置制作者名字。");
            }
            catch(Exception ex) when(ex is ArgumentException or InvalidOperationException)
            {
                var where=i>count?"备用目标":$"条件 {i}";
                issues.Add(where+" · "+ex.Message);
            }
        }
        if (issues.Count>0) throw new InvalidOperationException(string.Join("；",issues));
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
        var (binding,number)=Resolve(plan,at);
        var result=new Row(plan) {
            ["checkedAt"]=at.ToString("yyyy-MM-ddTHH:mm",CultureInfo.InvariantCulture),
            ["matched"]=number, ["keys"]=Array.Empty<string>()
        };
        result.Remove("rounds");
        result.Remove("holds");
        try { CheckBindings(plan); }
        catch(InvalidOperationException ex) { result["broken"]=ex.Message; }
        if (number==0 && binding is "") return result;
        try
        {
            var target=BoundTarget(binding,plan);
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
