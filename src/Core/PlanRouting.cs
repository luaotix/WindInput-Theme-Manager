using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class ThemePlans
{
    // Build only the currently matched calendar branches. All candidates are
    // evaluated against the same snapshot, with one state object per saved ID.
    private sealed class Branch(Row node)
    {
        internal readonly Row Node=node;
        internal readonly List<Branch> Children=new();
        internal Row? Parent;
        internal string Token="";
        internal int Number;
        internal bool Direct;
        internal List<string> Keys=new();
        internal Row? Period;
        internal DateTime Clock;
        internal string Label => LevelName(Node);
        internal static string LevelName(Row node) => IsConditional(node)?"按时段选择":IsMix(node)?S(node,"pick") switch {
            "cycle"=>"目标轮换","round"=>"目标单轮随机",_=>"目标随机"
        }:S(node,"mode") switch {"cycle"=>"主题轮换","round"=>"主题单轮随机",_=>"主题随机"};
        internal string Name => S(Node,"name");
        internal string Status="";
        internal double Chance;
        internal string[] Prior=Array.Empty<string>();
        internal string? Held;
        internal HashSet<string> Seen=new();
        internal Dictionary<string,double> Weights=new();
    }

    private sealed class Routing
    {
        private readonly ThemePlans _plans;
        private readonly Dictionary<string,Row> _saved=new();
        private readonly List<Row> _items;
        private readonly DateTime _at;
        private readonly DrawData _data;
        private long _now;
        private string _current;
        internal readonly Branch Root;
        internal readonly List<Branch[]> Paths=new();
        internal readonly HashSet<Row> Changed=new();

        internal Routing(ThemePlans plans,Row plan,List<Row> items,string current,DateTime at,long now,bool simulation)
        {
            _plans=plans;_items=items;_current=current;_at=at;_now=now;
            Root=new Branch(plan);
            Build(new[]{Root});
            var settings=new Row();
            foreach(var path in Paths)
                if(Json.AsDict(Field(path.Last().Node,"draw")) is Row draw)
                    foreach(string key in draw.Keys)settings[key]=true;
            _data=plans.ReadDrawData(Keys(),items,current,settings);
            if(simulation)
            {
                var shift=Math.Max(DateTimeOffset.Now.ToUnixTimeMilliseconds(),
                    _data.History.Values.Select(h=>h.seen+1).DefaultIfEmpty().Max())-now;
                if(shift>0)
                {
                    foreach(var k in _data.History.Keys.ToArray())
                    {
                        var h=_data.History[k];_data.History[k]=(h.seen-shift,h.uses);
                    }
                    foreach(var k in _data.Installed.Keys.ToArray())_data.Installed[k]-=shift;
                }
            }
        }
        internal List<string> Keys()=>Paths.SelectMany(p=>p.Last().Keys).Distinct(StringComparer.Ordinal).ToList();
        private void Build(Branch[] path)
        {
            var b=path.Last();
            if(!IsContainer(b.Node))
            {
                b.Keys=_plans.Pool(b.Node,_items);
                Paths.Add(path);
                return;
            }
            if(path.Length>=3)throw new InvalidOperationException("方案路径超过三层。");
            void Add(object? binding,int n)
            {
                if(binding is "" or null)return;
                var token=TargetKey(binding);
                if(binding is not string || !_saved.TryGetValue(token,out var target))
                {
                    target=_plans.BoundTarget(binding,b.Node);
                    if(binding is string)_saved[token]=target;
                }
                var child=new Branch(target){Parent=b.Node,Number=n,Token=token,Direct=binding is Row,Clock=_at};
                if(IsConditional(b.Node))
                {
                    child.Period=PeriodAt(b.Node,n);
                    child.Clock=PeriodClock(b.Node,n,_at);
                }
                b.Children.Add(child);
                Build(path.Append(child).ToArray());
            }
            if(IsConditional(b.Node))
            {
                var (binding,n)=Resolve(b.Node,_at);
                Add(binding,n);
            }
            else
            {
                int n=0;
                foreach(var rule in Rules(b.Node))Add(Field(rule,"target"),++n);
            }
        }

        private bool Leaf(Branch b)
        {
            var owner=b.Parent!;
            var last=LastChoice(owner,b.Period,b.Node,b.Keys);
            b.Held=HeldTheme(last,b.Period,b.Clock);
            b.Weights=new();
            if(b.Held!=null)
            {
                if(b.Held!=_current)b.Weights[b.Held]=1;
                else b.Status="本期主题正在使用";
            }
            else if(!b.Keys.Any(k=>k!=_current))b.Status=b.Keys.Count==0?"暂无匹配":"仅有当前主题";
            else if(S(b.Node,"mode")=="cycle")
            {
                var cursors=Json.AsDict(Field(owner,"cursors"));
                string start=b.Period==null&&cursors!=null?S(cursors,b.Token):"";
                var next=NextCycle(b.Keys,last,start!=""?start:_current);
                if(next==_current)next=NextCycle(b.Keys,null,next);
                b.Weights[next]=1;
            }
            else
            {
                var used=b.Direct?Strings(DirectRounds(owner),RoundKey(b.Node)):Strings(b.Node,"seen");
                b.Seen=new HashSet<string>(S(b.Node,"mode")=="round"?used:Array.Empty<string>(),StringComparer.Ordinal);
                b.Weights=NextWeights(b.Keys,_current,b.Seen,Json.AsDict(Field(b.Node,"draw"))??new Row(),_data,_now,null,out _);
            }
            return b.Weights.Count>0;
        }

        // First allocate probability among available targets, then within each
        // selected target. A 3-theme source and a 30-theme source have equal odds.
        private bool Evaluate(Branch b)
        {
            b.Chance=0;b.Status="";
            if(!IsContainer(b.Node))return Leaf(b);
            var available=b.Children.Where(Evaluate).ToList();
            if(available.Count==0){b.Status=b.Children.Count==0?"未命中时段":"没有可切换的目标";return false;}
            if(S(b.Node,"pick")=="cycle")
            {
                int last=b.Children.FindIndex(x=>x.Token==S(b.Node,"lastTarget"));
                var next=b.Children.Skip(last+1).Concat(b.Children.Take(last+1)).First(available.Contains);
                foreach(var c in available)if(c!=next)c.Status="等待轮换";
                available=new(){next};
            }
            else if(S(b.Node,"pick")=="round")
            {
                b.Prior=Strings(b.Node,"usedTargets");
                if(available.All(c=>b.Prior.Contains(c.Token)))b.Prior=Array.Empty<string>();
                foreach(var c in available)if(b.Prior.Contains(c.Token))c.Status="本轮已用";
                available.RemoveAll(c=>c.Status!="");
            }
            foreach(var child in available)child.Chance=1d/available.Count;
            return true;
        }

        internal bool Evaluate()=>Evaluate(Root);
        internal static double Odds(Branch[] path)=>path.Skip(1).Aggregate(1d,(v,b)=>v*b.Chance);

        private static void Advance(Branch parent,Branch child)
        {
            if(S(parent.Node,"pick")=="cycle")parent.Node["lastTarget"]=child.Token;
            if(S(parent.Node,"pick")=="round")parent.Node["usedTargets"]=parent.Prior.Append(child.Token).ToArray();
        }
        internal static string[] Names(Branch[] path)=>path.Select((b,i)=>
            (i>0&&IsConditional(path[i-1].Node)?(b.Number==0?"备用":"条件 "+b.Number)+" · ":"")+b.Name).ToArray();

        internal (Branch[] path,string key) Draw(Random random)
        {
            var path=new List<Branch>{Root};
            var branch=Root;
            while(IsContainer(branch.Node))
            {
                var choices=branch.Children.Where(c=>c.Chance>0).ToArray();
                var child=choices[random.Next(choices.Length)];
                if(IsMix(branch.Node)&&S(branch.Node,"pick")!="random")
                {
                    Advance(branch,child);Changed.Add(branch.Node);
                }
                path.Add(child);branch=child;
            }
            var b=branch;
            var owner=b.Parent!;
            string key=Pick(b.Weights,random);
            if(b.Held==null)
            {
                if(S(b.Node,"mode")=="round")
                {
                    b.Seen.Add(key);
                    if(b.Direct)
                    {
                        var rounds=DirectRounds(owner);
                        rounds[RoundKey(b.Node)]=b.Seen.ToArray();
                        owner["rounds"]=rounds;Changed.Add(owner);
                    }
                    else{b.Node["seen"]=b.Seen.ToArray();Changed.Add(b.Node);}
                }
                if(S(b.Node,"mode")=="cycle"&&b.Period==null)
                {
                    var cursors=Json.AsDict(Field(owner,"cursors"))??new Row();
                    cursors[b.Token]=key;owner["cursors"]=cursors;Changed.Add(owner);
                }
                if(b.Period!=null){RememberChoice(owner,b.Period,b.Node,key,b.Clock);Changed.Add(owner);}
            }
            _data.History.TryGetValue(key,out var h);
            _data.History[key]=(_now++,h.uses+1);
            _current=key;
            return (path.ToArray(),key);
        }
    }

    private string RunRoute(Row plan,List<Row> items,string current,SwitchSource source,DateTimeOffset trigger,Row record,ref PlanStep step)
    {
        var route=new Routing(this,plan,items,current,trigger.DateTime,trigger.ToUnixTimeMilliseconds(),false);
        if(!route.Evaluate())throw new SwitchGate.Skipped("组合中没有可切换的目标，已保持原主题。");
        var (path,key)=route.Draw(_random);
        record["path"]=Routing.Names(path);
        record["levels"]=path.Select(b=>b.Label).ToArray();
        record["held"]=path.Last().Held!=null;
        record["target"]=path.Last().Name;
        if(IsConditional(plan))record["number"]=path[1].Number;
        step=PlanStep.Switch;
        _lib.Wind.Switch(key,current,plan:true);
        _lib.Db.RunInTransaction(()=>{
            foreach(var node in route.Changed)_lib.PutPref(Key(S(node,"id")),node);
            _lib.RecordSwitch(key,current,source!=SwitchSource.Extension);
        },immediate:true);
        return key;
    }
    private Row DescribeMix(Row plan,DateTime at)
    {
        var result=new Row(plan){["keys"]=Array.Empty<string>(),["routing"]=true,
            ["checkedAt"]=at.ToString("yyyy-MM-ddTHH:mm",System.Globalization.CultureInfo.InvariantCulture)};
        foreach(var k in new[]{"rounds","holds","lastTarget","usedTargets","cursors"})result.Remove(k);
        try{CheckBindings(plan);}
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException){result["broken"]=ex.Message;}
        return result;
    }

    private void PreviewRoutes(Row result,Row plan,DateTimeOffset instant,int count)
    {
        if(result.ContainsKey("broken"))return;
        var at=instant.DateTime;
        var route=new Routing(this,plan,_installed,PlanCurrent??"",at,instant.ToUnixTimeMilliseconds(),true);
        var keys=route.Keys();
        result["keys"]=keys;
        bool available=route.Evaluate();
        result["available"]=available;
        result["matched"]=IsConditional(plan)?Resolve(plan,at).Number:0;
        result["targets"]=route.Root.Children.Select(b=>new Row{
            ["number"]=b.Number,["name"]=b.Name,["chance"]=b.Chance,["status"]=b.Status,
            ["size"]=route.Paths.Where(p=>p[1]==b).SelectMany(p=>p.Last().Keys).Distinct().Count()
        }).ToArray();
        result["paths"]=route.Paths.Where(p=>Routing.Odds(p)>0).Select(p=>new Row{
            ["names"]=Routing.Names(p),["levels"]=p.Select(b=>b.Label).ToArray(),["chance"]=Routing.Odds(p),
            ["size"]=p.Last().Keys.Count,["held"]=p.Last().Held
        }).ToArray();
        var series=_installed.ToDictionary(t=>S(t,"id"),t=>S(t,"series").Trim(),StringComparer.Ordinal);
        result["advice"]=Destinations(plan).Select(x=>x is Row t&&S(t,"mode")!="cycle"?DrawAdvice(t,Pool(t,_installed),series):null).ToArray();
        if(count<0)return;
        var odds=keys.ToDictionary(k=>k,k=>0d,StringComparer.Ordinal);
        var reasons=keys.ToDictionary(k=>k,k=>new HashSet<string>(),StringComparer.Ordinal);
        foreach(var path in route.Paths.Where(p=>Routing.Odds(p)>0))
        {
            var leaf=path.Last();
            var sum=leaf.Weights.Values.Sum();
            foreach(var pair in leaf.Weights)
            {
                odds[pair.Key]+=Routing.Odds(path)*pair.Value/sum;
                reasons[pair.Key].Add(leaf.Name);
            }
        }
        result["chances"]=keys.Select(k=>new Row{["key"]=k,["chance"]=odds[k],
            ["reason"]=odds[k]>0?string.Join("、",reasons[k]):k==PlanCurrent?"当前主题":"本次未入选"})
            .OrderByDescending(r=>(double)r["chance"]!).ToArray();
        if(count==0)return;
        var sequence=new List<string>();
        var paths=new List<string[]>();
        var random=new Random(Guid.NewGuid().GetHashCode());
        for(int i=0;i<count&&(i==0?available:route.Evaluate());i++)
        {
            var (path,key)=route.Draw(random);
            sequence.Add(key);paths.Add(Routing.Names(path));
        }
        result["sequence"]=sequence.ToArray();
        result["sequencePaths"]=paths.ToArray();
    }
}
