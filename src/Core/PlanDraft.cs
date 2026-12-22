using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// The UI sends computed fields alongside a draft. CLI input is deliberately
// narrower: a typo must never silently broaden a filter or drop a condition.
internal static class PlanDraft
{
    private static ArgumentException Invalid(string path,string expected) => new($"{path} · {expected}");
    private static void Fields(Row row,string path,string allowed)
    {
        var names=allowed.Split(' ');
        foreach(var key in row.Keys)
            if(!names.Contains(key))throw Invalid(path+key,"未知或不适用的字段。");
    }
    private static Row Object(object? value,string path) => value as Row ?? throw Invalid(path,"需要 JSON 对象。");
    private static object?[] Array(object? value,string path) => Json.AsArray(value) ?? throw Invalid(path,"需要数组。");
    private static void Text(Row row,string key,string path)
    {
        if(row.TryGetValue(key,out var v) && (v is not string s || string.IsNullOrWhiteSpace(s)))
            throw Invalid(path+key,"需要非空字符串。");
    }
    private static void Bool(Row row,string key,string path)
    {
        if(row.TryGetValue(key,out var v) && v is not bool)throw Invalid(path+key,"需要布尔值。");
    }

    internal static Row Read(string raw)
    {
        var plan=Json.ReadDraft(raw);
        foreach(var key in new[]{"name","id","revision"})Text(plan,key,"");
        if(plan.ContainsKey("revision")!=plan.ContainsKey("id") ||
            plan.ContainsKey("id")&&!ThemePlans.IsPlanId(Json.GetString(plan,"id")))
            throw Invalid("id/revision","新建时省略，更新时保留 get 返回的两项。");
        Bool(plan,"reset","");
        const string common="id revision name mode reset ";
        if(Json.GetString(plan,"mode")=="combine")
        {
            Fields(plan,"",common+"pick rules");
            if(!plan.TryGetValue("rules",out var entries))throw Invalid("rules","缺少组合目标。");
            int i=0;
            foreach(var entry in Array(entries,"rules"))
            {
                string prefix=$"rules[{i++}].";
                var item=Object(entry,prefix);
                Fields(item,prefix,"target");
                if(!item.ContainsKey("target"))throw Invalid(prefix+"target","缺少目标。");
                Target(item,"target","period",prefix);
            }
            return plan;
        }
        if(Json.GetString(plan,"mode")!="conditional")
        {
            Source(plan,"",common+"tags ");
            if(plan.TryGetValue("tags",out var tags) && Array(tags,"tags").Any(t=>t is not string s||string.IsNullOrWhiteSpace(s)))
                throw Invalid("tags","需要非空字符串组成的数组。");
            return plan;
        }
        Fields(plan,"",common+"rules fallback fallbackPeriod");
        if(!plan.TryGetValue("rules",out var rawRules))throw Invalid("rules","缺少条件。");
        int index=0;
        foreach(var obj in Array(rawRules,"rules"))
        {
            string path=$"rules[{index++}].";
            var rule=Object(obj,path);
            Fields(rule,path,"target days start end from to period");
            foreach(string key in new[]{"days","start","end","from","to"})Text(rule,key,path);
            if(!rule.ContainsKey("target"))throw Invalid(path+"target","缺少目标。");
            Target(rule,"target","period",path);
        }
        Target(plan,"fallback","fallbackPeriod","");
        return plan;
    }

    private static void Target(Row row,string key,string period,string path)
    {
        if(row.TryGetValue(key,out var target) && !(target is string id&&ThemePlans.IsPlanId(id)))
            Source(Object(target,path+key),path+key+".","mode ");
        if(!row.TryGetValue(period,out var value))return;
        if(!row.ContainsKey(key))throw Invalid(path+period,"缺少对应目标。");
        var p=Object(value,path+period);
        Fields(p,path+period+".",Json.GetString(p,"unit")=="custom"?"unit slot days anchor":"unit slot");
        Text(p,"slot",path+period+".");
    }

    private static void Source(Row row,string path,string prefix)
    {
        var scope=Json.GetString(row,"scope");
        string allowed=prefix+"scope";
        if(scope is "group" or "author" or "series")
        {
            allowed+=" value";
            Text(row,"value",path);
        }
        if(scope=="group"){allowed+=" recursive";Bool(row,"recursive",path);}
        if(Json.GetString(row,"mode")!="cycle")allowed+=" draw";
        Fields(row,path,allowed);
        if(!row.TryGetValue("draw",out var value))return;
        var draw=Object(value,path+"draw");
        Fields(draw,path+"draw.","avoid balance prefer cooldown favorite fresh days weights");
        if(draw.ContainsKey("days") && Json.GetDouble(draw,"fresh") is null or 1)
            throw Invalid(path+"draw.days","需要同时设置非 1 倍的 fresh。");
        if(draw.TryGetValue("weights",out var weights))
        {
            int i=0;
            foreach(var entry in Array(weights,path+"draw.weights"))
            {
                var at=path+$"draw.weights[{i++}]";
                Fields(Object(entry,at),at+".","key factor");
            }
        }
    }
}
