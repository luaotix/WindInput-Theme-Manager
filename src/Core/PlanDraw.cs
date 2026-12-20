using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Wtm.Tests")]

namespace Wtm.Core;

public sealed partial class ThemePlans
{
    private const long DayMs=86400000;

    private static Row? NormalizeDraw(object? raw)
    {
        if (raw==null) return null;
        var input=Json.AsDict(raw) ?? throw new ArgumentException("随机设置格式无效。");
        var result=new Row();
        foreach(var key in new[]{"avoid","balance"})
        {
            if(!input.ContainsKey(key)) continue;
            if(Json.GetBool(input,key) is not bool enabled) throw new ArgumentException("请检查系列设置。");
            if(enabled) result[key]=true;
        }
        if(input.ContainsKey("period")) throw new ArgumentException("请在条件方案中设置切换周期。");
        if(input.ContainsKey("prefer"))
        {
            var value=S(input,"prefer");
            if(value is not ("rare" or "stale")) throw new ArgumentException("请选择有效的抽取偏好。");
            result["prefer"]=value;
        }
        if(S(input,"cooldown")=="auto") result["cooldown"]="auto";
        else if(input.ContainsKey("cooldown"))
        {
            if(Json.GetLong(input,"cooldown") is not long n || n<0 || n>999)
                throw new ArgumentException("冷却数量须为 0 至 999 的整数。");
            if(n>0) result["cooldown"]=n;
        }
        double Factor(Row row,string key)
        {
            if(Json.GetDouble(row,key) is not double value || !(value>=0.1 && value<=100))
                throw new ArgumentException("权重须在 0.1 至 100 倍之间。");
            return value;
        }
        foreach(var key in new[]{"favorite","fresh"})
        {
            if(!input.ContainsKey(key)) continue;
            double factor=Factor(input,key);
            if(factor!=1) result[key]=factor;
        }
        if(result.ContainsKey("fresh"))
        {
            var days=input.ContainsKey("days")?Json.GetLong(input,"days"):7;
            if(days is null or <1 or >365) throw new ArgumentException("新作天数须为 1 至 365 的整数。");
            result["days"]=days;
        }
        if(input.ContainsKey("weights"))
        {
            var weights=new List<Row>();
            var added=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in Json.AsArray(input["weights"])??throw new ArgumentException("主题权重格式无效。"))
            {
                var entry=Json.AsDict(item)??throw new ArgumentException("请选择加权主题。");
                string id=S(entry,"key");
                if(string.IsNullOrWhiteSpace(id)||!added.Add(id)) throw new ArgumentException("请选择主题，每款只能设置一次权重。");
                weights.Add(new Row { ["key"]=id,["factor"]=Factor(entry,"factor") });
            }
            if(weights.Count>0) result["weights"]=weights;
        }
        return result.Count>0?result:null;
    }

    private sealed class DrawData
    {
        public readonly Dictionary<string,string> Series=new(StringComparer.Ordinal);
        public readonly Dictionary<string,long> Installed=new(StringComparer.Ordinal);
        public readonly Dictionary<string,(long seen,long uses)> History=new(StringComparer.Ordinal);
        public readonly HashSet<string> Favorites=new(StringComparer.Ordinal);
    }

    private DrawData ReadDrawData(List<string> keys,List<Row> items,string current,Row settings)
    {
        var data=new DrawData();
        var pool=new HashSet<string>(keys,StringComparer.Ordinal);
        foreach(var row in items)
        {
            var id=S(row,"id");
            if(!pool.Contains(id) && id!=current) continue;
            data.Series[id]=S(row,"series").Trim();
            if(!settings.ContainsKey("fresh") || Json.GetBool(row,"builtin")==true) continue;
            try
            {
                var folder=WindClient.InstalledPath(_lib.Wind.UserThemesDir,id);
                data.Installed[id]=new DateTimeOffset(Directory.GetCreationTimeUtc(folder)).ToUnixTimeMilliseconds();
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { /* Unknown installation time receives no boost. */ }
        }
        if(settings.ContainsKey("cooldown")||settings.ContainsKey("prefer"))
            foreach(var r in _lib.Db.Query("SELECT theme,seen,uses FROM recent"))
                data.History[(string)r[0]!]=(Convert.ToInt64(r[1]),Convert.ToInt64(r[2]));
        if(settings.ContainsKey("favorite"))
            data.Favorites.UnionWith(_lib.Db.Query("SELECT theme FROM favorites").Select(r=>(string)r[0]!));
        return data;
    }

    private static string Pick(Dictionary<string,double> weights,Random random)
    {
        double roll=random.NextDouble()*weights.Values.Sum();
        foreach(var pair in weights)
        {
            roll-=pair.Value;
            if(roll<0) return pair.Key;
        }
        return weights.Keys.Last();
    }

    internal static int SmartCooldown(int total,int remaining) =>
        Math.Max(0,Math.Min(Math.Min(10,(total+2)/5),remaining-2));

    // Check the live pool, including membership changes since the last successful draw.
    // A lone current theme cannot start another round.
    private static bool StartsNewRound(List<string> keys,string current,HashSet<string> seen) =>
        seen.Count!=0 && keys.Any(k=>k!=current) && keys.All(k=>k==current || seen.Contains(k));

    private void DescribeRound(Row result,List<string> keys,string[] progress)
    {
        var seen=new HashSet<string>(progress,StringComparer.Ordinal);
        result["used"]=keys.Count(seen.Contains);
        result["newRound"]=PlanCurrent is { Length: >0 } current && S(result,"held").Length==0 &&
            StartsNewRound(keys,current,seen);
    }

    // Both preview and execution start with a private copy of the round.
    private static Dictionary<string,double> NextWeights(List<string> keys,string current,HashSet<string> seen,
        Row settings,DrawData data,long now,Dictionary<string,string>? reasons,out int? automatic)
    {
        if(StartsNewRound(keys,current,seen)) seen.Clear();
        var pool=keys.Where(k=>k!=current && !seen.Contains(k)).ToList();
        automatic=S(settings,"cooldown")=="auto"?SmartCooldown(keys.Count,pool.Count):null;
        if(reasons!=null)
            foreach(var key in keys)
            {
                if(key==current) reasons[key]="当前主题";
                else if(seen.Contains(key)) reasons[key]="本轮已用";
            }
        if(pool.Count==0) return new(StringComparer.Ordinal);
        var days=Json.GetLong(settings,"days")??0;
        var fresh=new HashSet<string>(data.Installed.Where(x=>x.Value<=now && x.Value>=now-days*DayMs).Select(x=>x.Key),StringComparer.Ordinal);
        return DrawWeights(pool,current,settings,now,data.History,data.Series,data.Favorites,fresh,reasons,automatic);
    }
    // Only the unseen, non-current pool reaches this step. Soft exclusions never widen it.
    internal static Dictionary<string,double> DrawWeights(List<string> pool,string current,Row settings,long now,
        Dictionary<string,(long seen,long uses)> history,Dictionary<string,string> series,
        HashSet<string> favorites,HashSet<string> fresh,Dictionary<string,string>? reasons=null,int? automatic=null)
    {
        int n=automatic??(int)(Json.GetLong(settings,"cooldown")??0);
        if(n>0)
        {
            var recent=history.Where(x=>automatic==null || x.Key!=current)
                .OrderByDescending(x=>x.Value.seen).ThenBy(x=>x.Key,StringComparer.Ordinal)
                .Take(n).Select(x=>x.Key).ToList();
            var allowed=pool.Except(recent,StringComparer.Ordinal).ToList();
            if(reasons!=null) foreach(string k in pool.Intersect(recent)) reasons[k]="冷却中";
            if(allowed.Count==0)
            {
                var oldest=recent.Last(pool.Contains);
                allowed.Add(oldest);
                if(reasons!=null) reasons[oldest]="冷却放宽";
            }
            pool=allowed;
        }
        string Series(string k)=>series.TryGetValue(k,out var value)?value:"";
        var last=Series(current);
        if(Json.GetBool(settings,"avoid")==true && last.Length>0)
        {
            var other=pool.Where(k=>!string.Equals(Series(k),last,StringComparison.OrdinalIgnoreCase)).ToList();
            if(other.Count>0)
            {
                if(reasons!=null) foreach(string k in pool.Except(other)) reasons[k]="同系列避让";
                pool=other;
            }
        }
        var manual=(Json.AsArray(Field(settings,"weights"))??Array.Empty<object?>())
            .Select(x=>Json.AsDict(x)!).ToDictionary(x=>S(x,"key"),x=>Json.GetDouble(x,"factor")!.Value,StringComparer.Ordinal);
        var weights=new Dictionary<string,double>(StringComparer.Ordinal);
        foreach(string key in pool)
        {
            bool known=history.TryGetValue(key,out var entry);
            double value=S(settings,"prefer") switch {
                "rare"=>1/Math.Sqrt(1+Math.Max(0d,entry.uses)),
                "stale"=>known?1+Math.Min(30,Math.Max(0,(now-entry.seen)/(double)DayMs)):31,
                _=>1
            };
            if(favorites.Contains(key)) value*=Json.GetDouble(settings,"favorite")??1;
            if(fresh.Contains(key)) value*=Json.GetDouble(settings,"fresh")??1;
            if(manual.TryGetValue(key,out var factor)) value*=factor;
            if(reasons!=null)
            {
                var labels=new List<string>();
                if(reasons.TryGetValue(key,out var reason)) labels.Add(reason);
                if(settings.ContainsKey("prefer")) labels.Add((S(settings,"prefer")=="rare"?"冷门":"久未使用")+"加权");
                if(favorites.Contains(key)) labels.Add("收藏 ×"+settings["favorite"]);
                if(fresh.Contains(key)) labels.Add("新作 ×"+settings["fresh"]);
                if(manual.ContainsKey(key)) labels.Add("自定 ×"+factor);
                reasons[key]=labels.Count>0?string.Join(" · ",labels):"默认权重";
            }
            weights.Add(key,value);
        }
        // Equal total probability per series. Unclassified works stand on their own.
        if(Json.GetBool(settings,"balance")==true)
        {
            foreach(var group in pool.GroupBy(k=>Series(k),StringComparer.OrdinalIgnoreCase))
            {
                if(group.Key.Length==0 || group.Count()==1)
                {
                    foreach(var k in group)
                    {
                        weights[k]=1;
                        if(reasons!=null && !reasons[k].Contains("冷却放宽")) reasons[k]="独立一组 · 等权";
                    }
                    continue;
                }
                var sum=group.Sum(k=>weights[k]);
                foreach(var k in group) weights[k]/=sum;
            }
        }
        return weights;
    }
}
