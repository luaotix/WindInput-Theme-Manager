using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class ThemePlans
{
    internal object CliPlans() => All().Select(p=>
    {
        var summary=new Row {["id"]=p["id"],["name"]=p["name"],["mode"]=p["mode"]};
        if(IsContainer(p))
        {
            summary["rules"]=Rules(p).Length;
            if(IsMix(p))summary["pick"]=S(p,"pick");
        }
        else
        {
            summary["scope"]=p["scope"];
            if(S(p,"value")!="")summary["value"]=p["value"];
        }
        return summary;
    }).ToArray();

    // Export only editable state. Preserve period slots and the revision token,
    // never expose internal round/history fields as part of a replacement draft.
    internal Row CliGet(string id)
    {
        var plan=Load(id);
        static void Compact(Row source)
        {
            if(S(source,"value")=="")source.Remove("value");
            if(Json.GetBool(source,"recursive")!=true)source.Remove("recursive");
            if(Strings(source,"tags").Length==0)source.Remove("tags");
            if(Field(source,"draw")==null)source.Remove("draw");
        }
        foreach(var field in new[]{"seen","rounds","holds","lost","lastTarget","usedTargets","cursors"})plan.Remove(field);
        if(!IsContainer(plan))Compact(plan);
        else
        {
            foreach(var rule in Rules(plan))
            {
                rule.Remove("allDay");
                if(S(rule,"days")=="1234567")rule.Remove("days");
                foreach(var key in new[]{"from","to","start","end"})if(S(rule,key)=="")rule.Remove(key);
                if(Field(rule,"period")==null)rule.Remove("period");
            }
            if(Field(plan,"fallback") is "" or null)plan.Remove("fallback");
            if(Field(plan,"fallbackPeriod")==null)plan.Remove("fallbackPeriod");
            foreach(var target in Destinations(plan).OfType<Row>())
            {
                target.Remove("id");target.Remove("name");Compact(target);
            }
        }
        return plan;
    }

    internal object CliLibrary(string scope,string value,bool recursive,bool details)
    {
        var sources=AvailableSources();
        if(scope!=""&&!sources.ContainsKey(scope))throw new ArgumentException("请用 library 查看当前可用来源。");
        ReadInstalled();
        List<string> Select(string kind,string arg="",bool tree=false) =>
            Pool(Normalize(new(){["name"]="library",["mode"]="cycle",["scope"]=kind,["value"]=arg,["recursive"]=tree}),_installed);
        Dictionary<string,int> Counts(string field) => _installed.Select(t=>S(t,field).Trim()).Where(s=>s!="")
            .GroupBy(s=>s,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.Count());
        if(scope=="")
        {
            var groups=new GroupFolders(_lib).Walk().Select(g=>{
                string id=g["id"]!.ToString()!;
                return new object?[]{id,g["name"],g["parent"]?.ToString(),Select("group",id).Count,Select("group",id,true).Count};
            }).ToArray();
            return new {
                current=PlanCurrent,installed=_installed.Count,scopes=sources.Keys,
                mine=sources.ContainsKey("mine")&&_lib.Author.Trim()!=""?(int?)Select("mine").Count:null,
                favorites=Select("fav").Count,groups,authors=Counts("author"),series=Counts("series")
            };
        }
        var ids=Select(scope,value,recursive);
        if(!details)return ids;
        var themes=_installed.ToDictionary(x=>S(x,"id"),StringComparer.Ordinal);
        var recent=_lib.Db.Query("SELECT theme,seen,uses FROM recent").ToDictionary(x=>(string)x[0]!,StringComparer.Ordinal);
        var favorites=Select("fav").ToHashSet(StringComparer.Ordinal);
        return ids.Select(id=>{
            var t=themes[id];
            var item=new Row{["id"]=id};
            foreach(var field in new[]{"title","author","series"})
                if(S(t,field)!=""&&S(t,field)!=id)item[field]=t[field];
            if(Strings(t,"tags").Length>0)item["tags"]=t["tags"];
            if(favorites.Contains(id))item["favorite"]=true;
            if(recent.TryGetValue(id,out var r)){item["lastUsedMs"]=r[1];item["uses"]=r[2];}
            return item;
        }).ToArray();
    }

    internal Row CliPreview(Row draft,string at,int count,bool details)
    {
        var plan=PrepareForSave(draft);
        if(at!=""&&!IsContainer(plan))throw new ArgumentException("--at 仅用于组合方案。");
        var view=Preview(new Row(draft){["previewAt"]=at,["drawCount"]=count});
        foreach(string error in new[]{"error","broken","targetWarning","drawError"})
            if(S(view,error)!="")throw new InvalidOperationException(S(view,error));
        var keys=Strings(view,"keys");
        var warnings=new List<Row>();
        var result=new Row {["valid"]=true,["pool"]=keys.Length,["warnings"]=warnings};
        foreach(string field in new[]{"checkedAt","matched","targetName","targetMode","used","newRound","autoLimit",
            "held","startDay","periodStart","periodEnd","cycleNext","sequence","targets","paths","routing","available"})
            if(Field(view,field)!=null)result[field]=view[field];
        if(Field(view,"chances") is Row[] chances)
            result["eligible"]=chances.Count(x=>Json.GetDouble(x,"chance")>0);
        if(details)
            foreach(string field in new[]{"keys","chances","coverage","advice","sequencePaths"})
                if(Field(view,field)!=null)result[field]=view[field];

        var series=_installed.ToDictionary(t=>S(t,"id"),t=>S(t,"series").Trim(),StringComparer.Ordinal);
        void CheckPool(Row target,string path,List<string> pool)
        {
            if(pool.Count==0)warnings.Add(new(){["field"]=path+"scope",["issue"]="empty_pool"});
            var draw=Json.AsDict(Field(target,"draw"));
            if(draw==null)return;
            foreach(var issue in (List<Row>)DrawAdvice(target,pool,series)["issues"]!)
                warnings.Add(new(issue){["field"]=path+issue["field"]});
            var missing=(Json.AsArray(Field(draw,"weights"))??[]).OfType<Row>().Select(w=>S(w,"key")).Except(pool).ToArray();
            if(missing.Length!=0)warnings.Add(new(){["field"]=path+"draw.weights",["issue"]="outside_pool",["keys"]=missing});
        }
        if(!IsContainer(plan))CheckPool(plan,"",keys.ToList());
        else
        {
            var sizes=new List<int>();
            int i=0,ruleCount=Rules(plan).Length;
            foreach(var binding in Destinations(plan))
            {
                if(binding is "")continue;
                var target=BoundTarget(binding,plan);
                string path=i<ruleCount?$"rules[{i}].target.":"fallback.";
                if(IsContainer(target))
                {
                    var nested=Preview(new Row(target){["previewAt"]=at,["useSnapshot"]=true,["drawCount"]=-1L});
                    sizes.Add(Strings(nested,"keys").Length);
                    if(sizes.Last()==0)warnings.Add(new(){["field"]=path.TrimEnd('.'),["issue"]="empty_pool"});
                }
                else
                {
                    var pool=Pool(target,_installed);
                    CheckPool(target,path,pool);
                    sizes.Add(pool.Count);
                }
                i++;
            }
            result["pools"]=sizes;
            if(!IsConditional(plan))return result;
            var coverage=(Row)view["coverage"]!;
            foreach(var notice in (List<Row>)coverage["notices"]!)
            {
                int n=(int)notice["number"]!;
                warnings.Add(new(){["field"]=n==0?"fallback":$"rules[{n-1}]",["issue"]="coverage",["message"]=notice["message"]});
            }
        }
        return result;
    }
}
