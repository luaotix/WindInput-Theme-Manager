using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class ThemePlans
{
    // A stable slot follows one condition when reordered. References share the
    // ordinary plan's round, never its caller's calendar or sequential cursor.
    private static Row? NormalizePeriod(object? value,HashSet<string> slots,string prefix)
    {
        if(value==null) return null;
        if(Json.AsDict(value) is not Row raw || S(raw,"unit") is not ("day" or "week" or "month" or "custom"))
            throw new ArgumentException(prefix+" · 请选择有效的切换周期。");
        var slot=S(raw,"slot");
        if(slot.Length==0)
        {
            do { slot=Guid.NewGuid().ToString("N").Substring(0,8); } while(slots.Contains(slot));
        }
        if(!IsPlanId(slot)||!slots.Add(slot)) throw new ArgumentException(prefix+" · 周期标识无效，请刷新后重试。");
        var period=new Row { ["unit"]=S(raw,"unit"),["slot"]=slot };
        if(S(raw,"unit")=="custom")
        {
            if(Json.GetLong(raw,"days") is not long days || days<1 || days>3650)
                throw new ArgumentException(prefix+" · 自定义周期须为 1 至 3650 天的整数。");
            if(!Valid(S(raw,"anchor"),"yyyy-MM-dd"))
                throw new ArgumentException(prefix+" · 请填写起算日期。");
            period["days"]=days;
            period["anchor"]=S(raw,"anchor");
        }
        return period;
    }

    private static Row? PeriodAt(Row plan,int number) =>
        Json.AsDict(number==0?Field(plan,"fallbackPeriod"):Field(Rules(plan)[number-1],"period"));

    // Calendar boundaries use local dates. A custom anchor sets the phase in both directions.
    internal static DateTime PeriodStart(Row period,DateTime at)
    {
        var day=at.Date;
        switch(S(period,"unit"))
        {
            case "day": return day;
            case "week": return day.AddDays(-(((int)day.DayOfWeek+6)%7));
            case "month": return day.AddDays(1-day.Day);
            case "custom":
                var anchor=DateTime.ParseExact(S(period,"anchor"),"yyyy-MM-dd",CultureInfo.InvariantCulture);
                int days=(int)Json.GetLong(period,"days")!.Value;
                int offset=(((day-anchor).Days%days)+days)%days;
                return day.Ticks<offset*TimeSpan.TicksPerDay?DateTime.MinValue:day.AddDays(-offset);
            default: throw new ArgumentException("切换周期无效。");
        }
    }

    internal static DateTime SampleTime(Row? period,DateTime at,int index)
    {
        if(index==0) return at;
        if(period==null) return at.AddMilliseconds(index);
        var start=PeriodStart(period,at);
        if(S(period,"unit")=="month") return start.AddMonths(index);
        int days=S(period,"unit")=="week"?7:(int)(Json.GetLong(period,"days")??1);
        return start.AddDays(days*index);
    }

    private static string SelectionKey(Row period,Row target) => Json.Serialize(new object?[]{
        period,S(target,"id"),RoundKey(target),S(target,"mode"),Field(target,"tags"),Field(target,"draw")
    });

    private static Row? LastChoice(Row owner,Row? period,Row target,List<string> keys)
    {
        if(period==null || Json.AsDict(Field(owner,"holds")) is not Row holds ||
            Json.AsDict(Field(holds,S(period,"slot"))) is not Row entry ||
            S(entry,"selection")!=SelectionKey(period,target) || !keys.Contains(S(entry,"key"))) return null;
        return entry;
    }

    private static string? HeldTheme(Row? entry,Row? period,DateTime at) =>
        entry!=null && period!=null && S(entry,"stamp")==PeriodStart(period,at).ToString("yyyyMMdd",CultureInfo.InvariantCulture)
            ? S(entry,"key"):null;

    private static string NextCycle(List<string> keys,Row? last,string current) =>
        keys[(keys.IndexOf(last==null?current:S(last,"key"))+1)%keys.Count];

    private static void RememberChoice(Row owner,Row period,Row target,string next,DateTime at)
    {
        var holds=Json.AsDict(Field(owner,"holds"))??new Row();
        holds[S(period,"slot")]=new Row {
            ["selection"]=SelectionKey(period,target),["key"]=next,
            ["stamp"]=PeriodStart(period,at).ToString("yyyyMMdd",CultureInfo.InvariantCulture)
        };
        owner["holds"]=holds;
    }

    private void KeepHolds(Row plan,Row prior)
    {
        if(!IsConditional(plan)||Json.AsDict(Field(prior,"holds")) is not Row previous) return;
        var holds=new Row();
        void Carry(object? raw,object? binding)
        {
            if(Json.AsDict(raw) is not Row period) return;
            string slot=S(period,"slot");
            if(Json.AsDict(Field(previous,slot)) is Row saved &&
                S(saved,"selection")==SelectionKey(period,BoundTarget(binding,plan))) holds[slot]=saved;
        }
        foreach(var rule in Rules(plan)) Carry(Field(rule,"period"),Field(rule,"target"));
        Carry(Field(plan,"fallbackPeriod"),Field(plan,"fallback"));
        if(holds.Count>0) plan["holds"]=holds;
    }
}
