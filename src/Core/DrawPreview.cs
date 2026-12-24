using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class ThemePlans
{
    private static Row DrawAdvice(Row target,List<string> keys,Dictionary<string,string> series)
    {
        var settings=Json.AsDict(Field(target,"draw"))??new Row();
        var warnings=new List<string>();
        var issues=new List<Row>();
        var hints=new List<string>();
        int n=keys.Count;
        bool weighted=settings.Keys.Any(k=>k is "favorite" or "fresh" or "prefer" or "weights");
        bool balance=Json.GetBool(settings,"balance")==true;
        var groups=keys.GroupBy(k=>series.TryGetValue(k,out var s)?s:"",StringComparer.OrdinalIgnoreCase).ToList();
        if(n is 1 or 2) hints.Add(n==1?"只有一款，已在使用时保持不变。":"仅两款，排除当前主题后会交替使用。");
        if(n>1 && Json.GetLong(settings,"cooldown")>=n-1)
        {
            issues.Add(new(){["field"]="draw.cooldown",["issue"]="cooldown_may_force_rotation",
                ["pool"]=n,["value"]=settings["cooldown"],["suggest"]="auto"});
            warnings.Add($"共 {n} 款，冷却 {settings["cooldown"]} 款可能变成固定轮换。建议改用智能冷却。");
        }
        if(S(settings,"cooldown")=="auto")
            hints.Add($"当前范围的智能冷却上限为 {SmartCooldown(n,n-1)} 款，候选不足时自动缩减。");
        if(Json.GetBool(settings,"avoid")==true && n>1 && groups.Count==1)
            hints.Add("范围内只有一个系列或都没有系列，同系列避让无法进一步筛选。");
        if(balance && weighted)
        {
            if(n>1 && !groups.Any(g=>g.Key!="" && g.Count()>1))
            {
                issues.Add(new(){["field"]="draw.balance",["issue"]="balance_cancels_weights",["suggest"]=false});
                warnings.Add("各系列都只有一款或没有系列，系列均衡会抵消所有加权。");
            }
            else hints.Add("系列均衡下，各组机会相同，权重只影响组内选择。");
        }
        if(weighted && S(target,"mode")=="round")
            hints.Add("单轮随机中，加权只改变抽取顺序，每轮每款仍只抽一次。");
        if(S(target,"scope")=="fav" && settings.ContainsKey("favorite"))
            hints.Add("范围内全是收藏，统一加权不会改变概率。");
        return new Row { ["warnings"]=warnings,["hints"]=hints,["issues"]=issues };
    }

    // -1 only checks the configuration. Detailed estimates run on demand for one destination.
    private void PreviewDraw(Row result,Row plan,DateTimeOffset instant,int count)
    {
        var at=instant.DateTime;
        var series=_installed.GroupBy(x=>S(x,"id"),StringComparer.Ordinal)
            .ToDictionary(g=>g.Key,g=>S(g.First(),"series").Trim(),StringComparer.Ordinal);
        Row target=plan;
        if(IsConditional(plan))
        {
            var (binding,number)=Resolve(plan,at);
            var advice=new List<Row?>();
            int index=0,activeIndex=number==0?Rules(plan).Length+1:number;
            foreach(var dest in Destinations(plan))
            {
                index++;
                if(dest is "") { advice.Add(null);continue; }
                if(dest is string && activeIndex!=index) { advice.Add(null);continue; }
                try
                {
                    var item=BoundTarget(dest,plan);
                    if(activeIndex==index) target=item;
                    advice.Add(S(item,"mode")=="cycle" ? null : DrawAdvice(item,Pool(item,_installed),series));
                }
                catch(Exception ex) when(ex is ArgumentException or InvalidOperationException) { advice.Add(null); }
            }
            result["advice"]=advice;
            if(binding is "" || result.ContainsKey("targetWarning")) return;
            if(binding is not string) target["seen"]=Strings(DirectRounds(plan),RoundKey(target));
        }
        else if(S(target,"mode")!="cycle")
            result["advice"]=new[]{DrawAdvice(target,Strings(result,"keys").ToList(),series)};
        if(count<0 || S(target,"mode")=="cycle") return;
        var keys=Strings(result,"keys").ToList();
        if(keys.Count==0) return;
        var current=PlanCurrent;
        if(string.IsNullOrEmpty(current)) { result["drawError"]="请刷新主题列表后再试算。";return; }
        var settings=Json.AsDict(Field(target,"draw"))??new Row();
        var data=ReadDrawData(keys,_installed,current!,settings);
        bool round=S(target,"mode")=="round";
        var seen=new HashSet<string>(round?Strings(target,"seen"):Array.Empty<string>(),StringComparer.Ordinal);
        var reasons=new Dictionary<string,string>(StringComparer.Ordinal);
        var now=instant.ToUnixTimeMilliseconds();
        // A past probe uses today's library. Preserve ages, including installation age,
        // even when the draw does not need any usage history.
        long shift=Math.Max(DateTimeOffset.Now.ToUnixTimeMilliseconds(),
            data.History.Values.Select(h=>h.seen+1).DefaultIfEmpty().Max())-now;
        if(shift>0)
        {
            foreach(var k in data.History.Keys.ToArray())
            {
                var h=data.History[k];
                data.History[k]=(h.seen-shift,h.uses);
            }
            foreach(var k in data.Installed.Keys.ToArray()) data.Installed[k]-=shift;
        }
        var held=S(result,"held");
        var weights=new Dictionary<string,double>(StringComparer.Ordinal);
        if(held.Length>0)
        {
            weights[held]=1;
            foreach(var key in keys) reasons[key]=key==held?"本周期已选定":"本周期不再抽取";
        }
        else
        {
            weights=NextWeights(keys,current!,seen,settings,data,now,reasons,out var automatic);
            result["autoLimit"]=automatic;
        }
        double sum=weights.Values.Sum();
        result["chances"]=keys.Select(key=>new Row {
            ["key"]=key,["reason"]=reasons[key],
            ["chance"]=weights.TryGetValue(key,out var w)?w/sum:0d
        }).OrderByDescending(row=>(double)row["chance"]!).ToArray();
        if(count==0 || weights.Count==0) return;

        // Keep the resolved source and advance over actual calendar boundaries.
        var period=Json.AsDict(Field(result,"targetPeriod"));
        var clock=period==null?at:PeriodClock(plan,(int)result["matched"]!,at);
        var random=new Random(Guid.NewGuid().GetHashCode());
        var sequence=new List<string>(count);
        for(int i=0;i<count;i++)
        {
            long time=now;
            if(i>0)
            {
                try { time=new DateTimeOffset(SampleTime(period,clock,i).Add(at.Date-clock.Date)).ToUnixTimeMilliseconds(); }
                catch(ArgumentOutOfRangeException) { break; }
                weights=NextWeights(keys,current!,seen,settings,data,time,null,out _);
                if(weights.Count==0) break;
            }
            string key=Pick(weights,random);
            sequence.Add(key);
            if(round && !(i==0 && held.Length>0)) seen.Add(key);
            if(current!=key)
            {
                data.History.TryGetValue(key,out var prior);
                data.History[key]=(time,prior.uses+1);
                current=key;
            }
        }
        result["sequence"]=sequence;
    }
}
