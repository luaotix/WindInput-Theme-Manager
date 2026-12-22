using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Wtm.Core;
using Wtm.Sqlite;
using Row = System.Collections.Generic.Dictionary<string, object?>;

static class Program
{
    static int _passed;
    static int _failed;

    static void Check(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex}");
        }
    }

    static Row[] Activity(Manager ui) => (Row[])ui.Plans.ActivityPage(new())["items"]!;
    static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    static void AssertThrows(Action action, string msg)
    {
        try { action(); }
        catch { return; }
        throw new InvalidOperationException(msg);
    }

    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"wtm-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    class FakeWind : WindClient
    {
        public Dictionary<string, object?> Config { get; } = new(StringComparer.Ordinal)
        {
            ["ui.theme.name"] = "alpha",
            ["ui.theme.style"] = "light",
            ["ui.candidate.preedit_display"] = "candidate_top",
            ["ui.candidate.layout"] = "horizontal",
            ["ui.candidate.per_page"] = 5L,
            ["ui.candidate.per_page_extended"] = 9L,
            ["ui.candidate.font_size"] = 24L
        };

        public FakeWind() : base(@"C:\nonexistent\wind_input.exe", @"C:\nonexistent\themes") { }

        public override (Dictionary<string, Dictionary<string, object?>> Items, string Selected) Listing()
        {
            var rows = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal)
            {
                ["alpha"] = new() { ["name"] = "alpha", ["display_name"] = "甲", ["builtin"] = false },
                ["beta"] = new() { ["name"] = "beta", ["display_name"] = "乙", ["builtin"] = false }
            };
            return (rows, Config["ui.theme.name"]!.ToString()!);
        }

        public override Dictionary<string, object?>? InstalledInfo(string key) =>
            key is "alpha" or "beta"
                ? new() { ["name"] = key, ["builtin"] = false }
                : null;

        public bool RoomOffline;
        public int RoomWrites;
        public Action? AfterRoomWrite;
        public override object? RoomRpc(string method, Dictionary<string, object?> paramsDict)
        {
            if (RoomOffline) throw new TimeoutException("清风连接中断");
            if (method == "config.getItem")
            {
                var k = paramsDict["key"]!.ToString()!;
                return new Dictionary<string, object?> { ["key"] = k, ["value"] = Config[k] };
            }
            if (method == "config.setItems")
            {
                var items = (IEnumerable<Dictionary<string, object?>>)paramsDict["items"]!;
                int count = 0;
                foreach (var it in items)
                {
                    Config[it["key"]!.ToString()!] = it["value"];
                    count++;
                }
                RoomWrites++;
                AfterRoomWrite?.Invoke();
                return new Dictionary<string, object?> { ["applied"] = (long)count };
            }
            throw new NotSupportedException(method);
        }

        public readonly PhraseFixture Phrases = new();
        public override Dictionary<string, object?> Phrase(string method, Dictionary<string, object?> paramsDict) =>
            Phrases.Call(method, paramsDict);

        public override (List<Dictionary<string, object?>> Items, string Current) Scan(bool planOnly=false)
        {
            return (new List<Dictionary<string, object?>>
            {
                new() { ["id"] = "alpha", ["label"] = "甲", ["installed"] = true, ["builtin"] = false, ["version"] = "1.0.0", ["author"] = "me" },
                new() { ["id"] = "beta", ["label"] = "乙", ["installed"] = true, ["builtin"] = false, ["version"] = "1.1.0", ["author"] = "me" }
            }, Config["ui.theme.name"]!.ToString()!);
        }
    }

    static readonly byte[] Pixel=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    sealed class PreviewWind : FakeWind
    {
        public int Calls;
        public override byte[] Render(string key,string layout,string style,int? count=null)
        {
            Calls++; return Pixel;
        }
    }

    sealed class PlanWind : FakeWind
    {
        public bool NewTheme, Fail, ExtraSeries;
        public override (List<Dictionary<string,object?>> Items,string Current) Scan(bool planOnly=false)
        {
            var scan = base.Scan();
            if(ExtraSeries)scan.Items.Add(new(){["id"]="spring",["author"]="another",["series"]="春",["installed"]=true});
            if(NewTheme)scan.Items.Add(new(){["id"]="yyy",["author"]="me",["installed"]=true,["tags"]=new[]{"夜间"}});
            return scan;
        }
        public override string Switch(string key,string expected,bool plan=false)
        {
            if(Fail||!Equals(Config["ui.theme.name"],expected))throw new InvalidOperationException("模拟切换失败");
            Config["ui.theme.name"]=key;
            return expected;
        }
    }

    sealed class OnlineWind : WindClient
    {
        public string Current = "alpha";
        public int Writes, CliCalls;
        public bool Uncertain, Incomplete, Builtin;
        public OnlineWind(string root,bool detected=false) : base(detected?null:Path.Combine(root,"wind_input.exe"), root) {}
        public override string Cli(params string[] args)
        {
            CliCalls++;
            if(args[0]=="theme")return "* alpha 用户 甲\nbeta 用户 乙";
            throw new InvalidOperationException("Unexpected fallback write");
        }
        public override object? Exchange(string method, Row args, bool trackTimeout=false)
        {
            if (method=="theme.list") return new Row[] {
                new(){["name"]="alpha",["builtin"]=Builtin,["dir"]="",["display_name"]=Builtin?"作者·风景·蓝":"甲"},
                new(){["name"]="beta",["builtin"]=Incomplete ? null : false}
            };
            if (method=="config.getItem") return new Row{["key"]=args["key"],["value"]=Current};
            if (method!="config.setItems") throw new InvalidOperationException(method);
            Writes++;
            var item=((IEnumerable<Row>)args["items"]!).Single();
            Assert(Equals(item["key"],"ui.theme.name"),"Unexpected setting");
            Current=(string)item["value"]!;
            if(Uncertain) throw new TimeoutException();
            return new Row { ["applied"]=1L,["skipped"]=Array.Empty<object>(),["needsRestart"]=false };
        }
    }

    // Minimal OpenType directory with a multilingual name table and one optional axis.
    static void WriteTestFont(string path, bool variable)
    {
        var names=new (int Lang,int Id,string Name)[]{
            (0x0411,16,"日本語名"), (0x0409,16,"Test Sans"), (0x0804,16,"示例黑体"),
            (0x0409,1,variable?"Test Sans Light":"Test Sans Bold"), (0x0804,1,variable?"示例黑体 细":"示例黑体 粗"),
            (0x0409,256,"Weight"), (0x0804,256,"字重")
        };
        using var output=File.Create(path);
        void Short(int n){output.WriteByte((byte)(n>>8));output.WriteByte((byte)n);}
        void Long(int n){Short(n>>16);Short(n);}
        void Bytes(byte[] bytes)=>output.Write(bytes,0,bytes.Length);
        var strings=names.Select(n=>Encoding.BigEndianUnicode.GetBytes(n.Name)).ToArray();
        var header=6+12*names.Length;
        var size=header+strings.Sum(b=>b.Length);
        var tables=variable?2:1;
        var offset=12+tables*16;
        Long(0x10000);Short(tables);Short(0);Short(0);Short(0);
        Bytes(Encoding.ASCII.GetBytes("name"));Long(0);Long(offset);Long(size);
        if(variable){Bytes(Encoding.ASCII.GetBytes("fvar"));Long(0);Long(offset+size);Long(36);}
        Short(0);Short(names.Length);Short(header);
        int pos=0;
        for(int i=0;i<names.Length;i++)
        {
            Short(3);Short(1);Short(names[i].Lang);Short(names[i].Id);Short(strings[i].Length);Short(pos);
            pos+=strings[i].Length;
        }
        foreach(var data in strings)Bytes(data);
        if(!variable)return;
        Long(0x10000);Short(16);Short(2);Short(1);Short(20);Short(0);Short(8);
        Bytes(Encoding.ASCII.GetBytes("wght"));Long(100<<16);Long(400<<16);Long(900<<16);Short(0);Short(256);
    }

    static ProcessStartInfo TestProcess(string mode) => new()
    {
        FileName = typeof(Program).Assembly.Location, Arguments = mode,
        UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
    };

    static int Main(string[] args)
    {
        // A synthetic preview tree that ignores EOF, without Python or an input method.
        if (args.Length == 1 && args[0] == "--idle-child") { Thread.Sleep(15000); return 0; }
        if (args.Length == 1 && args[0] == "--blocked-sampler")
        {
            if(Console.ReadLine()==null)return 0;
            using var child=Process.Start(TestProcess("--idle-child"));
            Console.WriteLine(Json.Serialize(new{frame=child.Id.ToString()}));
            Console.Out.Flush();
            Thread.Sleep(15000);
            return 0;
        }
        Console.OutputEncoding = Encoding.UTF8;
        SwitchGate.InitializeTestScope(Guid.NewGuid());
        var root = TempDir();
        try
        {
            Check("A blocked sampler and its child exit together; racing submissions cannot restart it", () =>
            {
                var first=new TaskCompletionSource<int>();
                int starts=0;
                using var preview=new ExternalPreview(()=>{
                    Interlocked.Increment(ref starts);
                    return new PreviewSession(TestProcess("--blocked-sampler"));
                });
                void Submit()=>preview.Submit(77,new(){["id"]="demo",["revision"]="r"},
                    new(){["revision"]="r",["layout"]="horizontal",["style"]="light"},data=>{
                        var reply=Json.AsDict(Json.Deserialize(Json.Serialize(data)));
                        if(Json.GetString(reply,"frame") is string frame)first.TrySetResult(int.Parse(frame));
                        if(Json.GetString(reply,"error") is string error)first.TrySetException(new Exception(error));
                    },null,"examples",new());
                Submit();
                Assert(first.Task.Wait(5000),"Sampler did not receive the request");
                using var child=Process.GetProcessById(first.Task.Result);
                var clock=Stopwatch.StartNew();
                preview.Dispose();
                Assert(child.WaitForExit(1500)&&clock.ElapsedMilliseconds<4500,"Preview tree left running");
                AssertThrows(Submit,"Submission accepted during shutdown");
                Assert(starts==1,"Started another session after shutdown");
            });
            Check("A sampler that never reads a large request cannot stall shutdown", () =>
            {
                using var session=new PreviewSession(TestProcess("--idle-child"));
                using var process=Process.GetProcessById(session.Process.Id);
                var response=session.ExchangeAsync(new byte[256*1024]);
                Assert(!response.IsCompleted,"A blocked write was expected");
                session.Dispose();
                Assert(process.WaitForExit(2000),"Stalled input kept the sampler alive");
                Assert(SpinWait.SpinUntil(()=>response.IsCompleted,2000),"Preview I/O left outstanding");
            });
            Check("SQLite first-row reads, nested rollback, immediate boundaries and disposal", () =>
            {
                using var db=SqliteDb.Open(":memory:",true);
                db.Exec("CREATE TABLE values_test(n INTEGER)");
                db.RunInTransaction(()=>{
                    db.Execute("INSERT INTO values_test VALUES(1)");
                    AssertThrows(()=>db.RunInTransaction(()=>{
                        db.Execute("INSERT INTO values_test VALUES(2)");
                        throw new InvalidOperationException("inner");
                    }),"Inner failure swallowed");
                    db.RunInTransaction(()=>db.Execute("INSERT INTO values_test VALUES(3)"),immediate:true);
                },immediate:true);
                Assert(db.QueryScalar<long>("SELECT sum(n) FROM values_test")==4,"Nested transaction leaked or rolled back outer work");
                db.RunInTransaction(()=>AssertThrows(()=>db.RunInTransaction(()=>{},immediate:true),"Deferred lock silently upgraded"));
                const string query="SELECT 7 UNION ALL SELECT abs(-9223372036854775808)";
                Assert(db.QueryScalar<long>(query)==7,"QueryOne stepped past its first result");
                AssertThrows(()=>db.Query(query),"Invalid second row unexpectedly valid");
                db.Dispose();
                AssertThrows(()=>db.Query("SELECT 1"),"Disposed database reused");
            });
            Check("Backup retries a temporary lock and releases the destination", () =>
            {
                var file=Path.Combine(root,"busy.sqlite3");
                using var source=SqliteDb.Open(file,true,timeoutMs:0);
                using var target=SqliteDb.Open(":memory:",true,timeoutMs:0);
                source.Exec("CREATE TABLE test(v TEXT); INSERT INTO test VALUES('ok')");
                using var locked=new ManualResetEventSlim();
                var holder=Task.Run(()=>{
                    using var other=SqliteDb.Open(file,false,timeoutMs:0);
                    other.Exec("BEGIN EXCLUSIVE");
                    locked.Set();
                    Thread.Sleep(150);
                    other.Exec("COMMIT");
                });
                Assert(locked.Wait(3000),"No exclusive lock");
                source.BackupTo(target);
                holder.GetAwaiter().GetResult();
                Assert(target.QueryScalar<string>("SELECT v FROM test")=="ok"&&target.QueryScalar<string>("PRAGMA integrity_check")=="ok","Bad copy");
            });
            Check("Ordinary gallery and manual switch prefer a complete online list, with one write at most", () =>
            {
                var wind=new OnlineWind(root,detected:true);
                var scan=wind.Scan();
                Assert(scan.Current=="alpha"&&scan.Items.Count==2&&wind.CliCalls==0,"Gallery spawned CLI");
                AssertThrows(()=>wind.Switch("beta","other"),"Stale selection accepted");
                Assert(wind.Writes==0&&wind.Switch("beta","alpha")=="alpha"&&wind.Writes==1&&wind.CliCalls==0,"Manual switch not confirmed");
                wind.Uncertain=true;
                AssertThrows(()=>wind.Switch("alpha","beta"),"Uncertain write accepted");
                Assert(wind.Writes==2&&wind.CliCalls==0,"Duplicate write after timeout");
                wind.Incomplete=true;
                Assert(wind.Scan().Current=="alpha"&&wind.CliCalls==1,"Invalid list accepted");
                var explicitPath=new OnlineWind(root);
                Assert(explicitPath.Scan().Current=="alpha"&&explicitPath.CliCalls==1,"Explicit installation was ignored");
            });
            Check("Composition alternates independent rounds, skips unavailable pools and commits only on success", () =>
            {
                var dir=Path.Combine(root,"mixed");
                var wind=new PlanWind{ExtraSeries=true,NewTheme=true};
                using var ui=new Manager(dir,false,wind,true,Path.Combine(root,"test.exe"));
                var p=ui.Plans;
                var light=new GroupFolders(ui).Create("浅色",null);
                var dark=new GroupFolders(ui).Create("深色",null);
                foreach(string key in new[]{"alpha","beta","spring","yyy"})
                    ui.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)",key is "alpha" or "beta"?light:dark,key);
                Row Group(long id)=>new(){["target"]=new Row{["scope"]="group",["value"]=id.ToString(),["mode"]="round"}};
                var draft=new Row{["name"]="交替",["mode"]="combine",["pick"]="cycle",["rules"]=new[]{
                    Group(light),new Row{["target"]=new Row{["scope"]="fav",["mode"]="random"}},Group(dark)}};
                var combo=p.Save(draft);
                string id=(string)combo["id"]!;
                string State()=>Json.Serialize(p.Load(id));
                var before=State();
                var preview=p.Preview(new(combo){["drawCount"]=100});
                var seq=(string[])preview["sequence"]!;
                Assert(seq.Length==100&&seq.Select((key,i)=>(key is "alpha" or "beta")==(i%2==0)).All(x=>x),"Not alternating");
                Assert(seq.Take(4).Distinct().Count()==4&&before==State(),"Repeated before round end or preview writes");
                Assert(p.Execute(id,SwitchSource.Page)=="beta","First target");
                before=State();
                wind.Fail=true;
                AssertThrows(()=>p.Execute(id,SwitchSource.Phrase),"Failure accepted");
                Assert(State()==before,"Failed switch consumed a target");
                wind.Fail=false;
                using(var cli=new Manager(dir,true,wind,true))
                    Assert(cli.Plans.Execute(id,SwitchSource.Phrase) is "spring" or "yyy","Position lost on reopen");
                var renamed=PlanDraft.Read(Json.Serialize(p.CliGet(id)));
                renamed["name"]="浅深";
                p.Save(renamed);
                Assert(p.Execute(id,SwitchSource.Phrase)=="alpha","Rename lost child round");
                var log=Activity(ui).First();
                Assert(Json.AsArray(log["path"])!.Length==2&&Json.AsArray(log["levels"])!.Length==2,"Missing route log");
                var repeat=new Row(draft){["name"]="重复",["rules"]=new[]{Group(light),Group(light)}};
                AssertThrows(()=>p.Save(repeat),"Duplicate targets accepted");
                var lightCycle=Group(light);
                ((Row)lightCycle["target"]!)["mode"]="cycle";
                var byTime=p.Save(new(){["name"]="按时间顺序",["mode"]="conditional",["rules"]=new[]{lightCycle}});
                var alternating=p.Save(new(){["name"]="隔次轮换",["mode"]="combine",["pick"]="cycle",
                    ["rules"]=new[]{new Row{["target"]=byTime["id"]},Group(dark)}});
                var simulated=(string[])p.Preview(new(alternating){["drawCount"]=10})["sequence"]!;
                Assert(simulated[0]=="beta"&&simulated[2]=="alpha","Nested cycle kept returning to first theme");
                for(int i=0;i<3;i++){
                    var actual=p.Execute((string)alternating["id"]!,SwitchSource.Page);
                    if(i!=1)Assert(actual==simulated[i],"Cycle diverged from preview");
                }
                ui.Db.Execute("DELETE FROM members");
                before=State();
                AssertThrows(()=>p.Execute(id,SwitchSource.Phrase),"Empty plan executed");
                Assert(State()==before,"Empty plan consumed progress");
            });
            Check("Composition uses target probabilities, nested calendars, shared state and three-level guards", () =>
            {
                var wind=new PlanWind{NewTheme=true,ExtraSeries=true};
                using var ui=new Manager(Path.Combine(root,"nested-combo"),false,wind);
                var p=ui.Plans;
                Row Ref(object? target)=>new(){["target"]=target};
                Row Source(string value)=>new(){["scope"]="author",["value"]=value,["mode"]="round"};
                Row Mix(string name,string pick,params object?[] stems)=>new(){["mode"]="combine",["name"]=name,
                    ["pick"]=pick,["rules"]=stems.Select(Ref).ToArray()};
                Row Timed(string name,object? target)=>new(){["name"]=name,["mode"]="conditional",["rules"]=new[]{Ref(target)}};
                var a=p.Save(new Row(Source("me")){["name"]="作者"});
                var calendar=Timed("夜间",a["id"]);
                var rule=((Row[])calendar["rules"]!)[0];
                rule["start"]="22:00";rule["end"]="06:00";rule["period"]=new Row{["unit"]="day"};
                var day=p.Save(calendar);
                var combo=p.Save(Mix("交替","cycle",day["id"],Source("another")));
                var id=(string)combo["id"]!;
                DateTimeOffset At(int hour)=>new(2026,12,21,hour,0,0,TimeSpan.Zero);
                var report=p.CliPreview(p.CliGet(id),"2026-12-21T22:00",10,true);
                Assert(((string[][])report["sequencePaths"]!)[0].Length==3,"Missing preview path");
                Assert(((string[])report["sequence"]!).Distinct().Count()==2,"Held daily choice changed");
                var first=p.ExecuteAt(id,SwitchSource.Page,At(22));
                Assert((first is "beta" or "yyy") && Json.AsArray(p.Load((string)a["id"]!)["seen"])!.Length==1,"Reference round lost");
                Assert(p.ExecuteAt(id,SwitchSource.Page,At(22))=="spring"&&p.ExecuteAt(id,SwitchSource.Page,At(23))==first,"Hold replay failed");
                Assert(Json.AsArray(p.Load((string)a["id"]!)["seen"])!.Length==1,"Pinned consumed round");
                AssertThrows(()=>p.Save(Mix("第四层","cycle",combo["id"],Source("me"))),"Fourth level accepted");
                AssertThrows(()=>p.Save(Timed("双重日历",day["id"])),"Second calendar accepted");
                var pair=p.Save(Mix("两组","random",Source("me"),Source("another")));
                var chain=p.Save(Timed("按时间执行组合",pair["id"]));
                Assert(p.ExecuteAt((string)chain["id"]!,SwitchSource.Phrase,At(10))!=first,"Calendar did not delegate");
                var invalid=Timed("错误周期",pair["id"]);
                ((Row[])invalid["rules"]!)[0]["period"]=new Row{["unit"]="week"};
                AssertThrows(()=>p.Save(invalid),"Period on composite accepted");
                Row Replace(Row saved,object? child)=>new(saved){["rules"]=new[]{Ref(child),Ref(Source("another"))}};
                AssertThrows(()=>p.Save(Replace(pair,chain["id"])),"Indirect cycle accepted");
                AssertThrows(()=>p.Save(Replace(pair,day["id"])),"Parent limit bypass");
                AssertThrows(()=>p.Save(Replace(pair,pair["id"])),"Self-reference accepted");
                wind.Config["ui.theme.name"]="alpha";
                // The previous random execution may already have used a member
                // of either source. Compare fresh pools, independent of that draw.
                var weighted=p.Preview(new(pair){["drawCount"]=100,["reset"]=true});
                double Odds(string name)=>(double)((Row[])weighted["chances"]!).Single(t=>Equals(t["key"],name))["chance"]!;
                Assert(Odds("spring")==0.5 && Odds("yyy")==0.25,"Weighted by pool size");
                var cross=p.Save(Mix("单轮分配","round",pair["id"],day["id"]));
                Row Simulate(Row draft)=>p.Preview(new(draft){["drawCount"]=10,["previewAt"]="2026-12-21T22:00"});
                // The pair may pick the very theme pinned by the calendar. In
                // that case the calendar cannot switch until the pair moves on.
                var shared=Simulate(cross);
                var paths=(string[][])shared["sequencePaths"]!;
                var draws=(string[])shared["sequence"]!;
                Assert(paths.Length==10&&draws.Length==10&&draws.Zip(draws.Skip(1),(x,y)=>x!=y).All(ok=>ok),"Invalid shared target");
                var held=paths[0][1]=="两组"&&draws[0]==first;
                Assert((paths[0][1]==paths[1][1])==held,"Did not skip exactly the unavailable target");
                var disjoint=Simulate(Mix("各自可用","round",Source("another"),day["id"]));
                var separate=(string[][])disjoint["sequencePaths"]!;
                Assert(separate.Length==10&&separate[0][1]!=separate[1][1],"Top-level round broken");
                var state=p.List().First(x=>Equals(x["id"],a["id"]));
                var parents=Json.AsArray(state["referencedBy"])!.OfType<Row>().ToList();
                Assert(parents.Count==3&&parents.Count(x=>x["indirect"] is true)==2,"Missing indirect parents");
                p.Delete((string)a["id"]!,(string)a["revision"]!,parents.Select(x=>x["id"]+":"+x["revision"]).ToList());
                Assert(p.List().First(x=>Equals(x["id"],id)).ContainsKey("broken"),"Lost nested deletion");
                AssertThrows(()=>p.Execute(id,SwitchSource.Page),"Deleted descendant executed");
            });
            Check("AI CLI discovery, UTF-8 drafts, rules, conflict recovery and phrase verification", () =>
            {
                var dir=Path.Combine(root,"cli");
                var wind=new PlanWind{ExtraSeries=true,NewTheme=true};
                Manager Open(bool write)=>new(dir,false,wind,true,Path.Combine(root,"WTM.exe"),readOnlyProfile:!write);
                string Call(string args,string input="",int expected=0)
                {
                    var output=new StringWriter();
                    int exit=PlanCli.Run(args.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries),"test",Open,new StringReader(input),output);
                    string json=output.ToString().Trim();
                    Assert(exit==expected && Json.Deserialize(json)!=null,args+" "+json);
                    return json;
                }
                Row Read(string text)=>Json.AsDict(Json.Deserialize(text))!;
                Assert(Call("").Contains("examples")&&Call("rules").Contains("rare"),"Discovery");
                Assert(Call("library").Contains("\"installed\":4")&&Call("library series 春 --details").Contains("spring"),"Scopes");
                Assert(Call("plans")=="[]"&&!Directory.Exists(dir),"Read-only discovery created profile");
                const string plain="""{"name":"四季","mode":"round","scope":"all","draw":{"cooldown":3,"prefer":"rare","favorite":2}}""";
                var preview=Call("preview --draws 10",plain);
                Assert(preview.Contains("cooldown_may_force_rotation")&&preview.Contains("sequence")&&!preview.Contains("chances"),preview);
                Assert(!Directory.Exists(dir),"Preview created profile");
                Call("save",plain.Replace("cooldown","coolDown"),2);
                Call("save",plain.Replace("\"四季\"","\"春\",\"name\":\"秋\""),2);
                Call("save --link a1",plain,2);
                Call("save",plain.Replace("all","mine"),1);
                using(SwitchGate.StartTrial())
                {
                    Call("save",plain,1);
                    Call("preview",plain);
                }
                Assert(Call("plans")=="[]","Invalid plan saved");
                var created=Read(Call("save --link qabc 春风",plain));
                string id=(string)created["id"]!;
                Assert(created["linked"] is true&&Call("links "+id).Contains("春风")&&wind.Phrases.Rows.Count==1,"Missing link");
                Assert(Call("link "+id+" qabc 春风","",1).Contains("link_unconfirmed")&&wind.Phrases.Rows.Count==1,"Duplicate link");
                Assert(Call("history "+id)=="[]"&&Call("plans").Contains(id),"List");
                string get=Call("get "+id);
                var changed=Read(Call("save",get.Replace("四季","四时")));
                Assert(Equals(changed["id"],id)&&!Equals(changed["revision"],created["revision"]),"Edit lost revision");
                Call("save",get,1);
                Assert(Call("get "+id).Contains("四时"),"Stale write won");
                string condition="""{"mode":"conditional","name":"夜航","rules":[{"target":"REF","start":"22:00","end":"05:00","days":"5","period":{"unit":"week"}},{"target":{"mode":"random","scope":"series","value":"空"}}],"fallback":{"mode":"cycle","scope":"all"}}""".Replace("REF",id);
                string report=Call("preview --at 2026-12-26T01:00 --details",condition);
                Assert(report.Contains("\"matched\":1")&&report.Contains("empty_pool")&&report.Contains("chances"),report);
                Call("preview",condition.Replace("\"week\"","\"bad\""),2);
                Call("preview",condition.Replace(id,"ffffffff"),1);
                wind.Phrases.FailAdd=true;
                var partial=Read(Call("save --link yyy",condition,1));
                Assert(partial["saved"] is true&&partial.ContainsKey("error"),"Lost partial save");
                string conditional=(string)partial["id"]!;
                string edited=Call("get "+conditional);
                Assert(edited.Contains("slot")&&!edited.Contains("allDay"),"Internal state leaked");
                Call("save",edited);
                var first=Json.AsDict(Json.AsArray(Read(edited)["rules"])![0])!;
                string slot=(string)Json.AsDict(first["period"])!["slot"]!;
                Assert(Call("get "+conditional).Contains(slot),"Slot lost");
                Call("preview "+conditional+" --at 2026-12-26T01:00 --draws 100");
                wind.Phrases.FailAdd=false;
                Call("link "+conditional+" yyy");
                Assert(wind.Phrases.Rows.Count==2&&wind.RoomWrites==0&&Equals(wind.Config["ui.theme.name"],"alpha"),"Unexpected write");
                using var ui=Open(false);
                Assert(ui.Db.Query("select * from recent").Count==0&&Activity(ui).Length==0,"Preview advanced history");
                AssertThrows(()=>ui.PutPref("oops",true),"Read-only connection wrote preferences");
            });
            Check("AI group filters and editable plans preserve real round and hold state", () =>
            {
                string dir=Path.Combine(root,"cli-edit");
                var wind=new PlanWind();
                using var ui=new Manager(dir,false,wind,true);
                var folders=new GroupFolders(ui);
                long parent=folders.Create("主组",null),child=new GroupFolders(ui).Create("子组",parent);
                ui.Db.Execute("insert into members(gid,theme) values(?,?)",child,"beta");
                string Members(bool tree)=>Json.Serialize(ui.Plans.CliLibrary("group",parent.ToString(),tree,false));
                Assert(Members(false)=="[]"&&Members(true)=="[\"beta\"]","Group recursion");
                Assert(Json.Serialize(ui.Plans.CliLibrary("","",false,false)).Contains("\"主组\",null,0,1"),"Group counts");
                var plan=PlanDraft.Read("""{"mode":"conditional","name":"每日","rules":[{"target":{"mode":"round","scope":"all","draw":{"cooldown":"auto"}},"period":{"unit":"day"}}]}""");
                string id=(string)ui.Plans.SaveFromCli(plan)["id"]!;
                var at=new DateTimeOffset(2026,12,21,11,0,0,TimeSpan.Zero);
                ui.Plans.ExecuteAt(id,SwitchSource.Page,at);
                string export=Json.Serialize(ui.Plans.CliGet(id));
                Assert(!export.Contains("rounds")&&!export.Contains("holds"),"Progress exported");
                var draft=PlanDraft.Read(export.Replace("每日","清晨"));
                ui.Plans.SaveFromCli(draft);
                var preview=ui.Plans.CliPreview(ui.Plans.CliGet(id),"2026-12-21T12:00",0,false);
                Assert(Equals(preview["held"],"beta")&&Equals(preview["used"],1),"Edit lost progress");
            });
            Check("Market compares numeric segments, ignores zero padding and skips unknown versions", () =>
            {
                Assert(MarketCatalog.Newer("1.10","1.9.5"),"numeric ordering");
                Assert(MarketCatalog.Newer("v1.0.1","1"),"missing patch");
                Assert(!MarketCatalog.Newer("1.0","1.0.0") && !MarketCatalog.Newer("1.0.0","1.0"),"padding");
                Assert(!MarketCatalog.Newer("1.01","1.1") && !MarketCatalog.Newer("1.1","1.20"),"minor");
                Assert(!MarketCatalog.Newer("beta2","1.2") && !MarketCatalog.Newer("2.0","") &&
                       !MarketCatalog.Newer("2.0","1..0"),"unknown version");
            });
            Check("Market downloads pin destination, full name, target version, size and SHA-256", () =>
            {
                var entry = new MarketCatalog.Entry("demo","春山","1.1","",0,0);
                int installs=0,downloads=0;
                const string url="https://res.windinput.com/theme/demo/test.toml";
                string? staging=null;
                string Install(string resource=url,string title="春山",string version="1.1",string fileName="春山",
                    string fileVersion="1.1",bool corrupt=false,int extra=0)
                {
                    var bytes=Encoding.UTF8.GetBytes($"[meta]\nname=\"{fileName}\"\nversion=\"{fileVersion}\"\n");
                    var client=new MarketDownload((uri,stream,limit)=>{
                        byte[] payload;
                        if (uri.Host=="api.windinput.com")
                            payload=Encoding.UTF8.GetBytes(Json.Serialize(new {
                                title,kind="theme",status="published",id="demo",version=new {version,files=new[]{
                                    new {role="main",url=resource,size=bytes.Length+extra,sha256=PathUtil.Sha256Hex(bytes)}
                                }}
                            }));
                        else
                        {
                            downloads++;
                            payload=(byte[])bytes.Clone();
                            if (corrupt)payload[1]++;
                        }
                        stream.Write(payload,0,payload.Length);
                    });
                    return client.Install(entry,path=>{
                        installs++;
                        staging=Path.GetDirectoryName(path);
                        Assert(ThemeActions.PackageMeta(path)==("春山","1.1"),"TOML conversion");
                        return "done";
                    });
                }
                AssertThrows(()=>Install("https://example.invalid/theme/demo/test.toml"),"external host");
                AssertThrows(()=>Install("https://res.windinput.com/theme/other/test.toml"),"wrong item");
                AssertThrows(()=>Install(version:"1.2"),"newer than confirmation");
                AssertThrows(()=>Install(title:"春山2"),"remote name changed");
                Assert(downloads==0,"invalid metadata triggered download");
                AssertThrows(()=>Install(fileVersion:"1.0"),"mismatched package version");
                AssertThrows(()=>Install(fileName:"秋水"),"mismatched package");
                AssertThrows(()=>Install(corrupt:true),"hash mismatch");
                AssertThrows(()=>Install(extra:1),"truncated file");
                Assert(installs==0 && Install()=="done" && installs==1 && !Directory.Exists(staging),"installation or cleanup");
            });
            Check("Market uses complete names and retains the last full catalog after failures and restart", () =>
            {
                var profile=Path.Combine(root,"market");
                string Page(int n,string title,string version) => Json.Serialize(new {
                    page=n,size=1,total=2,items=new[]{new {id="id"+n,kind="theme",title,
                        version=new {version,changelog="更新说明",created_at=12345,files=new[]{new {role="main",size=99}}}}}
                });
                var catalog=MarketCatalog.Read(n=>n==1?Page(1,"甲","1.10"):Page(2,"乙","1.1"));
                var next=MarketCatalog.Read(n=>n==1?Page(1,"丙","3.0"):Page(2,"乙","2.0"));
                long stamp;
                using(var manager=new Manager(profile,false,new FakeWind()))
                {
                    var first=(Row)manager.Refresh()["market"]!;
                    Assert((long)first["checkedAt"]! == 0 && ((Row)first["matches"]!).Count==0,"first use");
                    var saved=manager.SaveMarket(catalog);
                    stamp=(long)saved["checkedAt"]!;
                    Assert(stamp>0 && (bool)((Row)((Row)saved["matches"]!)["alpha"]!)["newer"]!,"first update");
                    AssertThrows(()=>MarketCatalog.Read(n=>Page(1,"甲","2.0")),"wrong page");
                    AssertThrows(()=>MarketCatalog.Read(n=>n==1?Page(n,"甲","2.0"):throw new TimeoutException()),"partial");
                    AssertThrows(()=>MarketCatalog.Read(n=>"""{"page":1,"size":60,"total":2,"items":[]}"""),"missing rows");
                    manager.Db.Exec("CREATE TRIGGER block_second BEFORE INSERT ON market_catalog WHEN NEW.id='id2' BEGIN SELECT RAISE(ABORT,'test'); END");
                    AssertThrows(()=>manager.SaveMarket(next),"failure inserting second row");
                    manager.Db.Exec("DROP TRIGGER block_second");
                }
                using var reopened=new Manager(profile,true,new FakeWind());
                var cached=(Row)reopened.Refresh()["market"]!;
                var map=(Row)cached["matches"]!;
                Assert((long)cached["checkedAt"]! == stamp && map.Count==2,"failed update lost cache");
                var item=(Row)map["alpha"]!;
                Assert((string)item["notes"]! == "更新说明" && (long)item["bytes"]! == 99 &&
                    (long)item["published"]! == 12345 && (bool)item["newer"]! && !(bool)((Row)map["beta"]!)["newer"]!,"metadata");
                reopened.Items["alpha"]["version"]="1.10.0";
                var current=(Row)((Row)reopened.Snapshot()["market"]!)["matches"]!;
                Assert(!(bool)((Row)current["alpha"]!)["newer"]!,"updated locally");
                reopened.Items["alpha"]["marketName"]="系列·甲";
                reopened.Items["beta"]["builtin"]=true;
                Assert(((Row)((Row)reopened.Snapshot()["market"]!)["matches"]!).Count==0,"partial name or builtin");
                reopened.Items["beta"]["builtin"]=false;
                reopened.Items["beta"]["installed"]=false;
                Assert(((Row)reopened.SaveMarket(next)["matches"]!).Count==0,"uninstalled project");
                Assert(((Row)((Row)reopened.Refresh()["market"]!)["matches"]!).Count==1,"complete replacement");
            });
            Check("Storage keeps 100 phrases, 10 revisions per theme and protects unrelated files", () =>
            {
                var profile=Path.Combine(root,"storage");
                var dir=Path.Combine(profile,"Backups");
                var now=DateTime.UtcNow;
                string Seed(string sub,string file,string content,int age)
                {
                    var path=Path.Combine(Directory.CreateDirectory(Path.Combine(dir,sub)).FullName,file);
                    File.WriteAllText(path,content);
                    File.SetLastWriteTimeUtc(path,now.AddMinutes(-age));
                    return path;
                }
                var phrases=Enumerable.Range(0,103).Select(i=>Seed("Phrases",$"20260101-120101-{i:D6}-{Guid.NewGuid():N}.json",
                    "{\"code\":\"test\",\"enabled\":true,\"text\":\"demo\"}",i)).ToList();
                var misc=Seed("Phrases","notes.json","personal",999);
                var db=Seed("Workspace","library-old.sqlite3","protected",999);
                var corrupt=Seed("Phrases",$"20260101-110101-000000-{Guid.NewGuid():N}.json","broken",-1);
                var extra=Seed("Uninstalled","keep.wtheme","do not touch",999);
                var revisions=new List<string>();
                foreach(var key in new[]{"aaaaaaaaaaaaaaaa","bbbbbbbbbbbbbbbb"})
                    for(int i=0;i<12;i++)revisions.Add(Seed(Path.Combine("ThemeMetadata",key),PathUtil.Sha256Hex(i.ToString())+".toml",i.ToString(),i));
                using(var headless=new Manager(profile,false,new FakeWind(),headless:true))
                    headless.Request("refresh",new());
                Assert(phrases.All(File.Exists),"Command run deleted backups");
                using var mgr=new Manager(profile,false,new FakeWind());
                mgr.Request("refresh",new());
                Assert(phrases.Take(100).All(File.Exists)&&!phrases.Skip(100).Any(File.Exists),"Incorrect phrase retention");
                Assert(revisions.Select((path,i)=>File.Exists(path)==(i%12<10)).All(x=>x),"Revisions are not per theme");
                var storage=mgr.Storage;
                string Token(string key)=> (string)((List<Dictionary<string,object?>>)storage.Overview()["groups"]!)
                    .Single(g=>Equals(g["key"],key))["token"]!;
                Assert(Token("Other")==""&&storage.Folder("Other")==dir,"Unexpected migration handling");
                AssertThrows(()=>storage.Folder(@"..\.."),"Folder escape");
                AssertThrows(()=>storage.Clear("Other"),"Invalid token");
                var token=Token("Phrases");
                File.AppendAllText(phrases[0]," ");
                AssertThrows(()=>storage.Clear(token),"Stale confirmation");
                Assert(phrases.Take(100).All(File.Exists),"Partial stale deletion");
                token=Token("Phrases");
                var result=storage.Clear(token);
                Assert(Equals(result["removed"],100)&&Equals(result["skipped"],1)&&File.Exists(corrupt),"Unexpected manual count");
                AssertThrows(()=>storage.Clear(token),"Reused token");
                Assert(File.Exists(misc)&&File.Exists(db)&&File.Exists(extra)&&File.Exists(revisions[0]),"Non-target deletion");
            });
            Check("Storage expires 30 day theme packages only in managed batches", () =>
            {
                var profile=Path.Combine(root,"storage-packages");
                var source=Directory.CreateDirectory(Path.Combine(profile,"sample")).FullName;
                File.WriteAllText(Path.Combine(source,"theme.toml"),"[meta]\nname=\"示例\"\nversion=\"1.0\"\n");
                string Package(string category,int age,int fileAge,string name)
                {
                    var batch=DateTime.Now.AddDays(-age).ToString("yyyyMMdd-HHmmss-ffffff");
                    var path=Path.Combine(Directory.CreateDirectory(Path.Combine(profile,"Backups",category,batch)).FullName,name+".wtheme");
                    ThemeActions.BuildProject(source,path);
                    File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-fileAge));
                    return path;
                }
                var remove=Package("Uninstalled",31,31,"示例-v1.0");
                var replace=Package("Overwritten",31,31,"示例-v1.0 (2)");
                var recent=Package("Uninstalled",29,29,"示例-v1.0");
                var copied=Package("Uninstalled",40,1,"示例-v1.0");
                var foreign=Package("Overwritten",31,31,"私人包");
                var other=Package("Archive",40,40,"示例-v1.0");
                using var mgr=new Manager(profile,false,new FakeWind());
                mgr.Request("refresh",new());
                Assert(!File.Exists(remove)&&!File.Exists(replace)&&!Directory.Exists(Path.GetDirectoryName(remove)),"Expired package left");
                Assert(new[]{recent,copied,foreign,other}.All(File.Exists),"Deleted protected package");
            });
            Check("Online plans verify current and confirm writes without CLI, with no retry after timeout", () =>
            {
                var wind=new OnlineWind(root);
                using var ui=new Manager(Path.Combine(root,"online"),false,wind);
                var id=(string)ui.Plans.Save(new(){["name"]="在线",["scope"]="all",["mode"]="cycle"})["id"]!;
                Assert(ui.Plans.Execute(id,SwitchSource.Phrase)=="beta" && wind.Writes==1 && wind.CliCalls==0,"Online switch failed");
                AssertThrows(()=>wind.Switch("beta","alpha",plan:true),"External change ignored");
                wind.Uncertain=true;
                AssertThrows(()=>ui.Plans.Execute(id,SwitchSource.Phrase),"Unconfirmed switch accepted");
                Assert(wind.Writes==2&&wind.CliCalls==0,"Retried a possibly applied write");
                wind.Incomplete=true;
                Assert(wind.Scan(true).Current=="alpha"&&wind.CliCalls==1,"Incomplete pipe data trusted");
            });
            Check("Timed out pipe read releases the connection", () =>
            {
                string name="wtm-test-"+Guid.NewGuid().ToString("N");
                using var server=new System.IO.Pipes.NamedPipeServerStream(name,System.IO.Pipes.PipeDirection.InOut);
                var peer=System.Threading.Tasks.Task.Run(()=>{
                    server.WaitForConnection();
                    byte[] buf=new byte[4096];
                    int read=server.Read(buf,0,buf.Length);
                    while(server.Read(buf,0,buf.Length)>0) { }
                    return read;
                });
                var wind=new WindClient { Pipe=name };
                var client=System.Threading.Tasks.Task.Run(()=>{
                    try { wind.RoomRpc("config.setItems",new(){["items"]=new[]{new Row{["key"]="ui.theme.name",["value"]="demo"}}}); throw new Exception("Late read accepted"); }
                    catch(TimeoutException) { }
                });
                Assert(client.Wait(8500),"Client failed to stop after deadline");
                Assert(peer.Wait(2000)&&peer.Result>0,"Pipe still open or failed to connect");
            });
            Check("Window scope, empty labels, quoted Windows roots and missing profile", () =>
            {
                Assert(WtmData.WindowKey(root)==WtmData.WindowKey(root.ToUpperInvariant()+@"\"),"Case or slash changed scope");
                Assert(WtmData.WindowKey(root)!=WtmData.WindowKey(Path.Combine(root,"other")),"Different profiles share a window");
                var absent=Directory.CreateDirectory(Path.Combine(root,"must-exist # 100%")).FullName;
                AssertThrows(()=>WtmData.OpenLibrary(absent,true),"Missing database created");
                Assert(!File.Exists(Path.Combine(absent,WtmData.DatabaseFile)),"Empty database created");
                Assert(WindClient.QuoteArg(@"D:\")==@"D:\"&&WindClient.QuoteArg("D:\\a b\\")=="\"D:\\a b\\\\\"","Bad path quoting");
                var (rows,selected)=WindClient.ParseList("* alpha 用户\n beta 内置  \n");
                Assert(rows.Count==2&&selected=="alpha"&&Equals(rows[selected]["display_name"],""),"Missing display name");
            });
            Check("Mine uses the library's exact fallback and honors explicit authors and builtins", () =>
            {
                var dir=Path.Combine(root,"mine");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir,"machine.json"),"{\"author\":\"Me\"}");
                using var ui=new Manager(dir,false,new FakeWind());
                var rows=new List<Row>{
                    new(){["id"]="me·legacy"},new(){["id"]="me·other",["author"]="other"},
                    new(){["id"]="me·builtin",["builtin"]=true},new(){["id"]="me2·foreign"},
                    new(){["id"]="explicit",["author"]=" ME "},new(){["id"]="me"}
                };
                Works.Identify(rows,ui.Author);
                ui.Plans.SetInstalled(rows);
                var r=ui.Plans.Preview(new(){["scope"]="mine",["mode"]="cycle",["name"]="作品",["useSnapshot"]=true});
                Assert(Json.AsArray(r["keys"])!.SequenceEqual(new[]{"explicit","me·legacy"}),"Wrong mine pool");
            });
            Check("Plan sources follow the active mode without expanding or losing saved author bindings", () =>
            {
                using var ui=new Manager(Path.Combine(root,"source-mode"),false,new PlanWind{ExtraSeries=true});
                void Mode(bool enabled)=>ui.Request("settings",new(){["creator"]=enabled,["quantity"]=5L,["author"]="another"});
                Row Mine()=>new(){["scope"]="mine",["mode"]="cycle",["name"]="按署名"};
                Row Rule(object target,object fallback)=>new(){["name"]="条件",["mode"]="conditional",
                    ["rules"]=new[]{new Row{["target"]=target,["allDay"]=true}},["fallback"]=fallback};
                Mode(true);
                Assert(ui.Plans.AvailableSources().ContainsKey("mine"),"Creator source missing");
                var saved=ui.Plans.Save(Mine());
                var id=(string)saved["id"]!;
                var old=ui.Plans.Save(Rule(Mine(),id));
                Mode(false);
                Assert(ui.Plans.AvailableSources().Keys.OrderBy(s=>s).SequenceEqual(new[]{"all","author","fav","group","series"}),"Reader sources");
                void Reject(Row row){
                    row["name"]="新方案";
                    try{ui.Plans.Save(row);}
                    catch(InvalidOperationException e) when(e.Message.Contains("制作模式")){return;}
                    throw new Exception("Reader gained a creator-only source");
                }
                Reject(Mine());
                Reject(Rule(Mine(),""));
                Reject(Rule(new Row{["scope"]="all",["mode"]="cycle"},Mine()));
                Reject(Rule(id,""));
                old["name"]="保留条件";
                old=ui.Plans.Save(old);
                saved["name"]="保留署名";
                ui.Plans.Save(saved);
                Assert(ui.Plans.Execute((string)old["id"]!,SwitchSource.Phrase)=="spring","Old phrase lost its author filter");
                old["fallback"]=Mine();
                Reject(old);
                Assert(ui.Plans.List().Count==2,"Rejected plan persisted");
                Mode(true);
                ui.Plans.Save(old);
            });
            Check("Partial repairs retain coverage and simulate only usable targets", () =>
            {
                var wind=new PlanWind();
                using var ui=new Manager(Path.Combine(root,"repair-probe"),false,wind);
                Row first=new(){["allDay"]=true,["target"]="deadbeef"};
                Row second=new(){["allDay"]=true,["target"]=new Row{["scope"]="group",["mode"]="round",["value"]="987"}};
                Row d=new(){["name"]="修复",["mode"]="conditional",["rules"]=new[]{first,second},["drawCount"]=10};
                var result=ui.Plans.Preview(d);
                Assert(result.ContainsKey("coverage") && result.ContainsKey("targetWarning") &&
                    ((string)result["broken"]!).Contains("条件 2"),"Missing or hidden target errors");
                first["target"]=new Row{["scope"]="all",["mode"]="round"};
                result=ui.Plans.Preview(d);
                Assert(result.ContainsKey("broken")&&result.ContainsKey("coverage")&&
                    Json.AsArray(result["sequence"])!.Length==10,"Remaining invalid group blocked live simulation");
                AssertThrows(()=>ui.Plans.Save(d),"Broken target saved");
                second["target"]="";
                Assert(ui.Plans.Preview(d).ContainsKey("broken"),"Empty target accepted");
            });
            Check("Plan scans recover missing builtin metadata from the detected non-default installation", () =>
            {
                string app=Path.Combine(root,"portable-wind");
                string theme=Directory.CreateDirectory(Path.Combine(app,"data","themes","alpha")).FullName;
                File.WriteAllText(Path.Combine(theme,"theme.toml"),"[meta]\nname=\"alpha\"\nauthor=\"作者\"\ntags=\"白天,风景\"\n",new UTF8Encoding(false));
                var wind=new OnlineWind(app){Builtin=true};
                var scanned=wind.Scan(planOnly:true).Items.Single(x=>Equals(x["id"],"alpha"));
                Assert(Equals(scanned["series"],"风景")&&Equals(scanned["author"],"作者")&&
                    Json.AsArray(scanned["tags"])!.Length==2,"Did not read metadata for empty dir");
                var missing=new OnlineWind(Path.Combine(root,"not-installed")){Builtin=true}.Scan(planOnly:true).Items[0];
                Assert(Equals(missing["series"],"")&&Json.AsArray(missing["tags"])!.Length==0,"Fixture had metadata outside the install directory");
                Assert(wind.CliCalls==0&&wind.Writes==0,"Read-only scan performed a write or started the CLI");
            });
            Check("A deleted reference with an executed period keeps coverage and other held draws", () =>
            {
                using var ui=new Manager(Path.Combine(root,"held-reference"),false,new PlanWind{NewTheme=true});
                var plans=ui.Plans;
                var basic=plans.Save(new(){["name"]="轮换",["scope"]="all",["mode"]="cycle"});
                var saved=plans.Save(new(){["name"]="时段",["mode"]="conditional",["rules"]=new[]{
                    new Row{["target"]=basic["id"],["start"]="08:00",["end"]="18:00",["period"]=new Row{["unit"]="day"}}},
                    ["fallback"]=new Row{["scope"]="all",["mode"]="round"},["fallbackPeriod"]=new Row{["unit"]="day"}});
                var id=(string)saved["id"]!;
                var day=new DateTimeOffset(2026,12,17,12,0,0,TimeSpan.FromHours(8));
                plans.ExecuteAt(id,SwitchSource.Page,day);
                var night=plans.ExecuteAt(id,SwitchSource.Page,day.AddHours(9));
                Assert(Json.AsDict(plans.Load(id)["holds"])!.Count==2,"Need both executed slots");
                plans.Delete((string)basic["id"]!,(string)basic["revision"]!,[id+":"+saved["revision"]]);
                var before=Json.Serialize(plans.Load(id));
                var draft=plans.List().Single();
                Row At(string time)=>plans.Preview(new(draft){["previewAt"]="2026-12-17T"+time,["drawCount"]=10});
                var broken=At("12:00");
                Assert(broken.ContainsKey("broken")&&broken.ContainsKey("coverage")&&broken.ContainsKey("targetWarning")&&
                    !broken.ContainsKey("sequence")&&!broken.ContainsKey("holds"),"Missing target blocked or leaked held state");
                var valid=At("21:00");
                Assert(valid.ContainsKey("coverage")&&Equals(valid["held"],night)&&
                    Equals(Json.AsArray(valid["sequence"])![0],night),"Broken daytime rule lost a valid night hold");
                AssertThrows(()=>plans.Save(draft),"Saved a deleted reference");
                AssertThrows(()=>plans.ExecuteAt(id,SwitchSource.Page,day.AddHours(9)),"Executed invalid plan");
                Assert(before==Json.Serialize(plans.Load(id)),"Probe mutated an invalid plan");
                Json.AsDict(Json.AsArray(draft["rules"])![0])!["target"]=new Row{["scope"]="all",["mode"]="random"};
                Assert(At("12:00")["held"]==null,"Changed target inherited an unrelated hold");
                var repaired=plans.Save(draft);
                Assert(!repaired.ContainsKey("broken")&&Json.AsDict(plans.Load(id)["holds"])!.Count==1&&
                    Equals(At("21:00")["held"],night),"Repair discarded the unaffected slot");
            });
            Check("Partially edited and removed group slots with prior holds stay previewable", () =>
            {
                using var ui=new Manager(Path.Combine(root,"held-group"),false,new PlanWind());
                var folders=new GroupFolders(ui);
                long group=ui.Db.RunInTransaction(()=>folders.Create("有周期",null));
                ui.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)",group,"beta");
                Row Direct(string value)=>new(){["scope"]="group",["value"]=value,["mode"]="round"};
                var p=ui.Plans;
                var entry=p.Save(new(){["name"]="备用",["mode"]="conditional",
                    ["rules"]=new[]{new Row{["start"]="08:00",["end"]="18:00",["target"]=new Row{["scope"]="all",["mode"]="round"},
                        ["period"]=new Row{["unit"]="day"}}},["fallback"]=Direct(group.ToString()),
                    ["fallbackPeriod"]=new Row{["unit"]="day"}});
                string id=(string)entry["id"]!;
                var at=new DateTimeOffset(2026,12,17,21,0,0,TimeSpan.FromHours(8));
                p.ExecuteAt(id,SwitchSource.Page,at);
                var held=p.ExecuteAt(id,SwitchSource.Page,at.AddHours(-9));
                var before=Json.Serialize(p.Load(id));
                Row At(string time)=>p.Preview(new(entry){["previewAt"]="2026-12-17T"+time,["drawCount"]=10});
                var rule=Json.AsDict(Json.AsArray(entry["rules"])![0])!;
                var original=rule["target"];
                foreach(var invalid in new object[]{"",Direct("")})
                {
                    rule["target"]=invalid;
                    var probe=At("12:00");
                    Assert(probe.ContainsKey("coverage")&&probe.ContainsKey("broken")&&probe.ContainsKey("targetWarning"),"Incomplete slot blocked coverage");
                    AssertThrows(()=>p.Save(entry),"Saved an incomplete rule");
                }
                rule["target"]=original;
                entry["fallback"]=Direct("");
                Assert(At("21:00").ContainsKey("targetWarning")&&Equals(At("12:00")["held"],held),"Invalid fallback blocked another slot");
                entry["fallback"]=Direct(group.ToString());
                ui.Db.RunInTransaction(()=>new GroupFolders(ui).Remove(group));
                Assert(At("21:00").ContainsKey("coverage")&&At("21:00").ContainsKey("broken")&&Equals(At("12:00")["held"],held),"Removed group blocked coverage");
                AssertThrows(()=>p.Save(entry),"Saved a missing group");
                Assert(before==Json.Serialize(p.Load(id)),"Group preview changed stored holds");
            });
            Check("Duplicate individual draw weights are rejected before preview and persistence", () =>
            {
                using var ui=new Manager(Path.Combine(root,"duplicate-weights"),false,new PlanWind());
                var rule=new Row{["scope"]="all",["mode"]="round",["name"]="单独加权",["draw"]=new Row{
                    ["weights"]=new[]{new Row{["key"]="alpha",["factor"]=2},new Row{["key"]="alpha",["factor"]=3}}}};
                AssertThrows(()=>ui.Plans.Preview(rule),"Repeated weight accepted in preview");
                AssertThrows(()=>ui.Plans.Save(rule),"Last factor won over a duplicate");
                var conditional=new Row{["name"]="直接选择",["mode"]="conditional",["rules"]=new[]{new Row{["target"]=rule}}};
                Assert(ui.Plans.Preview(conditional).ContainsKey("broken"),"Nested duplicate went unreported");
                AssertThrows(()=>ui.Plans.Save(conditional),"Nested duplicate saved");
                Assert(ui.Plans.List().Count==0,"Duplicates persisted");
            });
            Check("Earlier previews preserve fresh weight even without history", () =>
            {
                var wind=new PlanWind { NewTheme=true, UserThemesDir=Path.Combine(root,"new-themes") };
                Directory.CreateDirectory(Path.Combine(wind.UserThemesDir,"beta"));
                using var ui=new Manager(Path.Combine(root,"fresh"),false,wind);
                Row target=new(){["scope"]="all",["mode"]="random",["draw"]=new Row{["fresh"]=3}};
                var result=ui.Plans.Preview(new(){["name"]="过去",["mode"]="conditional",
                    ["rules"]=new Row[]{new(){["allDay"]=true,["target"]=target}},["drawCount"]=0,
                    ["previewAt"]=DateTime.Now.AddDays(-2).ToString("yyyy-MM-ddTHH:mm")});
                Assert((double)Json.AsArray(result["chances"])!.Cast<Row>().Single(r=>Equals(r["key"],"beta"))["chance"]! == .75,"Fresh boost lost");
            });
            Check("Handwritten phrase escapes survive preview and trial blocks writes across profiles", () =>
            {
                var wind=new FakeWind();
                using var ui=new Manager(Path.Combine(root,"phrase-gate"),false,wind);
                wind.Phrases.Seed("demo","$CC(\"a\\nb\\t\", ime.theme_cycle())");
                var row=ui.Phrase.ListThemes().Single();
                Assert(Equals(row["name"],@"a\nb\t"),"Title escapes dropped");
                string id=(string)row["id"]!;
                var edit=ui.Phrase.PreviewEdit(id,(string)row["name"]!,"demo","custom",[],false,10,0);
                Assert(Equals(edit["text"],row["text"]),"Handwritten expression reconstructed");
                using var lease=SwitchGate.StartTrial();
                AssertThrows(()=>ui.Phrase.SaveEdit((string)edit["token"]!),"Saved during trial");
                AssertThrows(()=>ui.Phrase.Delete(id),"Deleted during trial");
                Assert(wind.Phrases.Rows.Count==1,"Trial wrote user phrases");
            });
            Check("WtmData locate, schema, UTF-8, backup", () =>
            {
                var app = Path.Combine(root, "app");
                var local = Path.Combine(root, "local");
                var data = Path.Combine(root, "data");
                Directory.CreateDirectory(app);
                Directory.CreateDirectory(local);

                // Refuse missing explicit location
                File.WriteAllText(Path.Combine(local, "data-location.json"), Json.Serialize(new { directory = Path.Combine(root, "missing") }));
                AssertThrows(() => WtmData.Locate(app, local), "Should refuse missing explicit DB");

                // Legacy Profile refusal
                var local2 = Path.Combine(root, "local2");
                Directory.CreateDirectory(Path.Combine(app, "Profile"));
                File.WriteAllText(Path.Combine(app, "Profile", WtmData.DatabaseFile), "old");
                AssertThrows(() => WtmData.Locate(app, local2), "Should refuse legacy Profile");

                // Create fresh DB and test Chinese round-trip + backup
                var (prof, req) = WtmData.Locate(app, local, data);
                Assert(!req, "Override should allow creating new DB");
                using var db = WtmData.OpenLibrary(prof, req);
                Assert(db.QueryScalar<long>("PRAGMA user_version") == 1, "Expected user_version=1");
                db.Execute("INSERT INTO prefs VALUES(?,?)", "greeting", "清风主题管理器测试");
                Assert(db.QueryScalar<string>("SELECT value FROM prefs WHERE key=?", "greeting") == "清风主题管理器测试", "UTF-8 mismatch");
                var bak = WtmData.Backup(db, Path.Combine(prof, "Backups"));
                Assert(File.Exists(bak), "Backup file missing");
                using var bakDb = SqliteDb.Open(bak, false, readOnly: true);
                Assert(bakDb.QueryScalar<string>("SELECT value FROM prefs WHERE key=?", "greeting") == "清风主题管理器测试", "Backup content mismatch");
            });

            Check("TomlMini parse & DeepEquals", () =>
            {
                var toml = """
                    # top comment
                    [meta]
                    name = "测试·晨光"
                    version = "1.2.3"
                    tags = "浅色,简约"
                    enabled = true

                    [colors]
                    bg = { light = "#dde3ec", dark = "#2e3440" }
                    accent = '#88c0d0'
                    opacity = 0.95
                    candidates = [1, 2, 3]
                    """;
                var a = TomlMini.Parse(toml);
                var b = TomlMini.Parse(toml + "\n# extra comment\n");
                Assert(TomlMini.DeepEquals(a, b), "Comments should not break DeepEquals");
                Assert(TomlMini.GetString(TomlMini.GetTable(a, "meta"), "name") == "测试·晨光", "Name mismatch");
                var bg = TomlMini.GetTable(a, "colors")!["bg"] as Dictionary<string, object?>;
                Assert(TomlMini.GetString(bg, "dark") == "#2e3440", "Inline table mismatch");
            });

            Check("ProjectMeta preserve comments, BOM, CRLF, conflict check & backup", () =>
            {
                var wsDir = Path.Combine(root, "ws-meta");
                var projDir = Path.Combine(wsDir, "demo");
                var profile = Path.Combine(root, "prof-meta");
                Directory.CreateDirectory(projDir);
                var origText = "# header\r\n[meta]\r\nname = \"demo\" # id\r\nversion = \"1.0.0\"\r\ndescription = \"旧描述\" # keep comment\r\ntags = \"浅色\"\r\n[colors]\r\nbg = \"#ffffff\"\r\n";
                var origBytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(origText)).ToArray();
                var tomlPath = Path.Combine(projDir, "theme.toml");
                File.WriteAllBytes(tomlPath, origBytes);

                var ws = new Workspace(new() { ["projects"] = wsDir });
                var item = new Dictionary<string, object?>
                {
                    ["id"] = "demo",
                    ["project"] = new Dictionary<string, object?> { ["path"] = ws.Relative(projDir), ["version"] = "1.0.0" }
                };

                var (_, _, info) = ProjectMeta.Read(ws, item);
                AssertThrows(() => ProjectMeta.Save(profile, ws, item, "wrong-rev", "新描述", "浅色"), "Should reject stale revision");
                AssertThrows(() => ProjectMeta.Rewrite(origBytes, "d", "a,b,c,d,e,f"), "Should reject >5 tags");

                var saved = ProjectMeta.Save(profile, ws, item, info["revision"]!.ToString()!, "新描述", "浅色、极简");
                Assert(saved["changed"] is true, "Expected changed=true");
                var newBytes = File.ReadAllBytes(tomlPath);
                Assert(newBytes[0] == 0xEF && newBytes[1] == 0xBB && newBytes[2] == 0xBF, "BOM lost");
                var newText = Encoding.UTF8.GetString(newBytes, 3, newBytes.Length - 3);
                Assert(newText.Contains("# keep comment\r\n"), "Comment or CRLF lost");
                Assert(newText.Contains("description = \"新描述\""), "Description not updated");
                Assert(newText.Contains("tags = \"浅色,极简\""), "Tags not normalized");
                Assert(File.Exists(Path.Combine(profile, saved["backup"]!.ToString()!.Replace('/', '\\'))), "Backup missing");
            });

            Check("TOML syntax locations, repeated sections and diagnostics use original UTF-16 text", () =>
            {
                var text = "# 🐱中文\n[meta] # 说明\nname='主题'\n[colors]\nbg={light='#FFEE11', dark='#333333'}\n[[skin.decor]]\na=2\n[[skin.decor]]\na=true\n";
                var result = Json.AsDict(Json.Deserialize(Json.Serialize(ThemeConfig.Inspect(text))))!;
                var marks = Json.AsArray(result["marks"])!.Select(m => Json.AsArray(m)!).ToArray();
                string Slice(object?[] m) => text.Substring(Convert.ToInt32(m[0]), Convert.ToInt32(m[1]));
                foreach (var (kind, expected) in new[] { ("comment", "# 🐱中文"), ("comment","# 说明"), ("table", "[meta]"),
                    ("key","light"), ("string","'#FFEE11'"), ("number","2"), ("bool","true") })
                    Assert(marks.Any(m => (string)m[2]! == kind && Slice(m) == expected), $"Missing {kind} {expected}");
                Assert(marks.Count(m => (string)m[2]! == "array" && Slice(m) == "[[skin.decor]]") == 2, "Repeated arrays merged");
                var error = Json.AsDict(Json.Deserialize(Json.Serialize(ThemeConfig.Inspect("[meta]\na=1\na=2"))))!;
                Assert(Json.GetLong(error,"row")==3 && !string.IsNullOrEmpty(Json.GetString(error,"error")), "Duplicate key location");
            });

            Check("TOML editor binds to the source, shares metadata backups and rejects stale writes", () =>
            {
                var area = Directory.CreateDirectory(Path.Combine(root,"editor")).FullName;
                var folder = Directory.CreateDirectory(Path.Combine(area,"themes","A")).FullName;
                var dir = Directory.CreateDirectory(Path.Combine(area,"installed","demo")).FullName;
                var dist = Directory.CreateDirectory(Path.Combine(area,"dist")).FullName;
                var file = Path.Combine(folder,"theme.toml");
                var original = "# 第一款 🐱\r\n[meta]\r\nname='demo'\r\nversion='1.0.0'\r\ntags='甲'\r\n[text]\r\nfont_family = '宋体' # 保留\r\n";
                File.WriteAllText(file,original,new UTF8Encoding(true));
                File.WriteAllText(Path.Combine(dir,"theme.toml"),"# 安装版");
                var ws = new Workspace(new(){["projects"]=Path.Combine(area,"themes"),["packages"]=dist});
                var wind = new WindClient(Path.Combine(area,"clear.exe"),Path.Combine(area,"installed"));
                var pr = WindClient.ProjectIndex(ws)["demo"];
                var item = new Row { ["project"]=pr, ["id"]="demo", ["installed"]=true };
                var first = ThemeConfig.Read(ws,wind,item,new());
                var text = (string)first["text"]!;
                Assert(!text.Contains('\r') && text.Contains("宋体") && Json.GetLong(first,"created")>0, "Wrong source");
                Assert(ThemeConfig.Read(null,wind,item,new())["editable"] is false,"Browse mode wrote project");
                Row TrySave(string value) => ThemeConfig.Save(area,ws,wind,item,new() {
                    ["text"]=value,["source"]=first["source"],["revision"]=first["revision"] });
                var bytes = File.ReadAllBytes(file);
                Assert(TrySave(text)["changed"] is false && !Directory.Exists(Path.Combine(area,"Backups")), "No-op wrote a file");
                foreach (var bad in new[] { text + "[bad", text.Replace("demo","other"), text.Replace("'甲'", "'甲,甲'"),
                             text.Replace("1.0.0","bad"), text.Replace("tags='甲'","tags=1") })
                    AssertThrows(()=>TrySave(bad),"Invalid edit accepted");
                var withMeta = ThemeConfig.Read(ws,wind,item,new() { ["revision"]=first["revision"],["description"]="说明",["tags"]="浅色、花" });
                Assert(((string)withMeta["text"]!).Contains("浅色,花") && bytes.SequenceEqual(File.ReadAllBytes(file)), "Draft persisted too early");
                var changed = text.Replace("宋体","仿宋");
                var saved = TrySave(changed);
                Assert(Json.GetLong(first,"created")==Json.GetLong(saved,"created"),"Lost source creation time");
                Assert(File.ReadAllBytes(Path.Combine(area,(string)saved["backup"]!)).SequenceEqual(bytes), "Backup changed");
                Assert(File.ReadAllBytes(file).SequenceEqual(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(original.Replace("宋体","仿宋")))),
                    "Comment, encoding or line breaks changed");
                AssertThrows(()=>TrySave(text),"Old revision overwrote new file");
                AssertThrows(()=>ProjectMeta.Save(area,ws,item,(string)first["revision"]!,"",""), "Old metadata overwrote font");
                Assert(File.ReadAllText(Path.Combine(dir,"theme.toml"))=="# 安装版","Installed file modified");
                first = ThemeConfig.Read(ws,wind,item,new());
                File.AppendAllText(file,"# 外部改动");
                AssertThrows(()=>TrySave(text),"Overwrote external edit");
                Assert(File.ReadAllText(file).EndsWith("# 外部改动"),"Conflict changed file");
                var same = Directory.CreateDirectory(Path.Combine(area,"themes","B")).FullName;
                File.WriteAllBytes(Path.Combine(same,"theme.toml"),bytes);
                pr["path"]=ws.Relative(same);
                first["revision"]=PathUtil.Sha256Hex(bytes);
                AssertThrows(()=>TrySave(changed),"Wrong path with same ID and bytes");
                pr["packageOnly"]=true;
                AssertThrows(()=>TrySave(text),"Package-only source accepted");
                pr.Remove("packageOnly"); pr["shelved"]=true;
                AssertThrows(()=>TrySave(text),"Archived source accepted");
            });

            Check("First draft date only comes from an explicit valid 0.0.1 release, beyond the excerpt", () =>
            {
                var file = Path.Combine(root,"log-first.md");
                File.WriteAllText(file,"## 1.0.0 · 2026-11-01\n首发\n## 回顾 0.0.1 · 2026-10-01\n说明\n## 0.0.1 · 2026-02-30\n不合法日期\n");
                Works.ParseChangelog(file,1,out var none);
                Assert(none=="","Inferred date from another version or an impossible date");
                File.AppendAllText(file,"## v0.0.1 · 2026年10月3日\n第一稿\n");
                var excerpt=Works.ParseChangelog(file,1,out var date);
                Assert(date=="2026-10-03" && excerpt.Count==1 && (string?)excerpt[0]["version"]=="1.0.0","First draft replaced excerpt");
            });

            Check("Workspace roots, disabled sub-dir exclusion, relative/resolve", () =>
            {
                var baseDir = Path.Combine(root, "ws-layout");
                var proj = Path.Combine(baseDir, "themes");
                var arch = Path.Combine(proj, "shelved");
                Directory.CreateDirectory(arch);
                var ws = new Workspace(new()
                {
                    ["projects"] = proj,
                    ["archive"] = arch,
                    ["disabled"] = new[] { "archive" }
                }, validate: true);
                Assert(ws.Ignored(arch), "Disabled subdir inside enabled root must be ignored");
                var sub = Path.Combine(proj, "one");
                Directory.CreateDirectory(sub);
                var rel = ws.Relative(sub);
                Assert(string.Equals(ws.Resolve(rel, "projects"), sub, StringComparison.OrdinalIgnoreCase), "Resolve mismatch");
                AssertThrows(() => new Workspace(new() { ["projects"] = @"C:\" }), "Should reject drive root");
            });

            Check("Snapshot preserves saved and insertion order and re-reads external preferences", () =>
            {
                var dir=Path.Combine(root,"snapshot");
                using var ui=new Manager(dir,false,new FakeWind());
                long group=new GroupFolders(ui).Create("测试",null);
                long empty=new GroupFolders(ui).Create("空组",group);
                foreach(string id in new[]{"third","second","first","other"})
                    ui.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)",group,id);
                List<Row> Groups()=>(List<Row>)ui.Snapshot()["groups"]!;
                Assert(((List<string>)Groups()[0]["members"]!).SequenceEqual(new[]{"third","second","first","other"}),"rowid order");
                using(var other=new Manager(dir,true,new FakeWind()))
                {
                    other.PutPref($"group.{group}",new{sort="custom",order=new[]{"first","second"}});
                    other.PutPref("quantity",9L);
                    other.PutPref("tagFiltersExpanded",false);
                }
                var snapshot=ui.Snapshot();
                var settings=(Row)snapshot["settings"]!;
                var groups=(List<Row>)snapshot["groups"]!;
                Assert(groups.Count==2&&Equals(groups[1]["id"],empty)&&((List<string>)groups[1]["members"]!).Count==0,"empty child lost");
                var members=(List<string>)groups[0]["members"]!;
                Assert(members.SequenceEqual(new[]{"first","second","third","other"})&&members.SequenceEqual(ui.OrderedMemberIds(group)),"different member order");
                Assert(Equals(settings["quantity"],9L)&&settings["tagFiltersExpanded"] is false,"stale settings");
            });
            Check("Group folds survive restart, rename and move independently, and are removed with the group", () =>
            {
                var path=Path.Combine(root,"group-folds");
                long parent,child,other;
                long[] Folds(Manager ui)=>(long[])ui.Settings()["foldedGroups"]!;
                void Fold(Manager ui,long id,bool folded)=>ui.Request("groupFolded",new(){["gid"]=id,["folded"]=folded});
                using(var ui=new Manager(path,false,new FakeWind())){
                    parent=new GroupFolders(ui).Create("上级",null);
                    child=new GroupFolders(ui).Create("下级",parent);
                    new GroupFolders(ui).Create("最内层",child);
                    other=new GroupFolders(ui).Create("其他",null);
                    Assert(Folds(ui).Length==0,"Unexpected initial fold");
                    Fold(ui,child,true);Fold(ui,parent,true);
                    AssertThrows(()=>ui.Request("groupFolded",new(){["gid"]=child}),"Missing fold state accepted");
                }
                using(var ui=new Manager(path,true,new FakeWind())){
                    Assert(Folds(ui).ToHashSet().SetEquals(new[]{parent,child}),"Nested folds lost");
                    Fold(ui,parent,false);
                    ui.Request("rename",new(){["gid"]=child,["name"]="改名"});
                    ui.Request("moveGroup",new(){["gid"]=child,["parent"]=other});
                    ui.Request("settings",new(){["creator"]=true,["quantity"]=5L});
                    Assert(Folds(ui).Single()==child,"Child fold changed with its parent, name or mode");
                }
                using var back=new Manager(path,true,new FakeWind());
                Assert(Folds(back).Single()==child,"Reopened parent did not persist");
                back.Db.RunInTransaction(()=>new GroupFolders(back).Remove(child));
                AssertThrows(()=>Fold(back,child,true),"Deleted group accepted");
                Assert(back.GetPref($"foldedGroup.{child}")==null&&Folds(back).Length==0,"Stale fold");
            });
            Check("GroupFolders 3-level hierarchy, cycle guard, icons, remove promotion", () =>
            {
                var prof = Path.Combine(root, "prof-groups");
                using var mgr = new Manager(prof, false, new FakeWind());
                var g1 = mgr.Db.RunInTransaction(() => new GroupFolders(mgr).Create("一级", null));
                var g2 = mgr.Db.RunInTransaction(() => new GroupFolders(mgr).Create("二级", g1));
                var g3 = mgr.Db.RunInTransaction(() => new GroupFolders(mgr).Create("三级", g2));
                AssertThrows(() => new GroupFolders(mgr).Create("四级", g3), "Should reject 4th level");
                AssertThrows(() => new GroupFolders(mgr).Move(g1, g2), "Should reject cycle");
                mgr.Db.RunInTransaction(() => new GroupFolders(mgr).ChangeIcon(g1, "jade", recursive: true));
                Assert(new GroupFolders(mgr).Require(g3).Icon == "jade", "Recursive icon failed");
                mgr.Db.RunInTransaction(() => new GroupFolders(mgr).Remove(g2));
                Assert(new GroupFolders(mgr).Require(g3).Parent == g1, "Child should promote on parent delete");
            });

            Check("GroupPhrase quote, command, isGenerated round-trip", () =>
            {
                var cmd = GroupPhrase.Command("常用$组", ["theme\"1", "theme\\2"]);
                Assert(GroupPhrase.IsGenerated("常用$组", cmd), "Round-trip IsGenerated failed");
                Assert(!GroupPhrase.IsGenerated("其他", cmd), "Wrong name must not match");
                AssertThrows(() => GroupPhrase.Command("组", ["bad|id"]), "Pipe in key must fail");
            });

            Check("Typography lists one localized family, accepts hidden aliases and preserves their axes", () =>
            {
                var system=Environment.GetEnvironmentVariable("WINDIR");
                var local=Environment.GetEnvironmentVariable("LOCALAPPDATA");
                var dir=Path.Combine(root,"synthetic-fonts");
                Directory.CreateDirectory(Path.Combine(dir,"Fonts"));
                var file=Path.Combine(dir,"Fonts","light.ttf");
                WriteTestFont(file,true);
                WriteTestFont(Path.Combine(dir,"Fonts","bold.ttf"),false);
                try
                {
                    Environment.SetEnvironmentVariable("WINDIR",dir);
                    Environment.SetEnvironmentVariable("LOCALAPPDATA",dir);
                    var listed=Typography.Inventory(true);
                    Assert(listed.Count==1&&listed.ContainsKey("示例黑体")&&listed["示例黑体"].Single().name=="字重",
                        "Alternate names or static subfamilies leaked into the list: "+string.Join(", ",listed.Keys));
                    var settings=new Row{["ui"]="test sans light",["candidate"]="日本語名",["axes"]=new Row{["wght"]=550}};
                    var valid=Typography.Validate(settings);
                    Assert(Typography.UiRenderName(new(){["ui"]="示例黑体"})=="Test Sans","Missing Windows family for localized name");
                    var picker=Json.AsDict(Json.Deserialize(Json.Serialize(Typography.EditorInventory(settings))))!;
                    Assert(Json.AsDict(picker["families"])!.Count==1&&Json.AsDict(picker["saved"])!.Count==2&&
                        Json.AsArray(Json.AsDict(picker["saved"])!["test sans light"])!.Length==1,"Lost selected alias axes in the editor");
                    Assert(Equals(valid["ui"],"test sans light")&&Equals(valid["candidate"],"日本語名")&&
                        Equals(Json.AsDict(valid["axes"])!["wght"],550d),"Saved alias or its variable axis was lost");
                    Typography.Validate(new(){["ui"]="示例黑体 粗",["candidate"]="Test Sans"});
                    AssertThrows(()=>Typography.Validate(new(settings){["axes"]=new Row{["wght"]=901}}),"Alias bypassed axis limits");
                    var bytes=File.ReadAllBytes(file);
                    var timestamp=File.GetLastWriteTimeUtc(file);
                    bytes[43]=16; // fvar header only. Axis bytes still exist beyond the declared table.
                    File.WriteAllBytes(file,bytes);
                    File.SetLastWriteTimeUtc(file,timestamp.AddMinutes(1));
                    Assert(Typography.Inventory(true)["示例黑体"].Count==0,"Stale axes or read past fvar");
                    bytes[27]=6; bytes[26]=0; // name header only
                    File.WriteAllBytes(file,bytes);
                    Assert(!Typography.ReadFaces(file).Any(),"Read past declared name table");
                    WriteTestFont(file,true);
                    File.SetLastWriteTimeUtc(file,timestamp.AddMinutes(2));
                    Assert(Typography.Inventory(true)["示例黑体"].Single().tag=="wght","Same-size replacement not refreshed");
                    File.Delete(file);
                    var refreshed=Typography.Inventory(true);
                    Assert(refreshed.Count==1&&refreshed["示例黑体"].Count==0,"Old variable axes survived refresh");
                    AssertThrows(()=>Typography.Validate(settings),"Removed alias accepted after refresh");
                    Assert(Typography.UiAxes(settings)==null && Typography.UiAxes(new(){["ui"]="示例黑体"})?.Count==0,
                        "Missing and installed static families were confused");
                    var moved=Typography.Validate(new(settings){["size"]=16},settings);
                    Assert(Equals(moved["ui"],"test sans light") && Equals(Json.AsDict(moved["axes"])!["wght"],550d),
                        "Saving other preferences lost a missing family");
                    AssertThrows(()=>Typography.Validate(new(settings){["ui"]="未安装的新字体"},settings),
                        "A new missing family was accepted");
                    AssertThrows(()=>Typography.Validate(new(settings){["axes"]=new Row{["wght"]=620}},settings),
                        "An unverified change to a missing axis was accepted");
                }
                finally
                {
                    Environment.SetEnvironmentVariable("WINDIR",system);
                    Environment.SetEnvironmentVariable("LOCALAPPDATA",local);
                    Typography.Inventory(true);
                }
            });
            Check("Typography inventory and validate", () =>
            {
                var inv = Typography.Inventory();
                Assert(inv.Count > 0, "Should discover at least one Windows font");
                var validated = Typography.Validate(new() { ["size"] = 15, ["points"] = 30, ["weight"] = 400 });
                Assert((int)validated["size"]! == 15, "Size validation mismatch");
                AssertThrows(() => Typography.Validate(new() { ["ui"] = "NoSuchFont_XYZ_123" }), "Should reject missing font");
            });

            Check("Light UI paper preference survives restart without writing to WindInput", () =>
            {
                var folder = Path.Combine(root, "room-paper");
                var wind = new FakeWind();
                using (var ui = new Manager(folder, false, wind))
                {
                    Assert(ui.Settings()["lightUiDarkPaper"] is false, "Initial paper should be light");
                    ui.Refresh();
                    ui.Room.Start();
                    var writes = wind.RoomWrites;
                    ui.Request("roomPaper", new(){["dark"]=true});
                    AssertThrows(()=>ui.Request("roomPaper", new()), "Missing tone accepted");
                    Assert(writes == wind.RoomWrites, "Paper selection changed WindInput");
                    ui.Room.Close();
                }
                using var reopened = new Manager(folder, true, wind);
                Assert(reopened.Settings()["lightUiDarkPaper"] is true, "Paper preference lost");
            });

            Check("TrialRoom external preedit sync, pause/resume, update and close", () =>
            {
                var prof = Path.Combine(root, "prof-room");
                var wind = new FakeWind();
                using var mgr = new Manager(prof, false, wind);
                mgr.Refresh();
                var room = mgr.Room;
                room.Start();
                room.Operate("roomUpdate", new() { ["field"] = "theme", ["value"] = "beta" });
                Assert(wind.Config["ui.theme.name"]!.ToString() == "beta", "Expected beta applied");

                wind.Config["ui.candidate.preedit_display"]="candidate_inline";
                int writes=wind.RoomWrites;
                Assert(mgr.Request("roomSync",new())!=null && mgr.Request("roomSync",new())==null,"Only changed state should repaint");
                Assert(writes==wind.RoomWrites && Equals(room.Original!["preedit"],"candidate_inline")
                    && Equals(room.Desired!["theme"],"beta"),"copm affected the temporary theme or wrote settings");
                var journal=Json.AsDict(mgr.GetPref(TrialRoom.JournalKey))!;
                Assert(Equals(Json.AsDict(journal["original"])!["preedit"],"candidate_inline"),"Crash recovery lost external preedit");
                room.Operate("roomFocus", new() { ["active"] = false });
                Assert(wind.Config["ui.theme.name"]!.ToString() == "alpha", "Expected alpha restored on blur");

                Assert(Equals(wind.Config["ui.candidate.preedit_display"],"candidate_inline"),"Lost copm on blur");
                wind.Config["ui.theme.style"]="dark";
                room.Operate("roomFocus", new() { ["active"] = true });
                Assert(wind.Config["ui.theme.name"]!.ToString() == "beta", "Expected beta reapplied on focus");

                // A manual update may arrive before the next foreground sync.
                wind.Config["ui.candidate.font_size"] = 32L;
                room.Operate("roomUpdate", new() { ["field"] = "count", ["value"] = 8 });
                Assert(Equals(wind.Config["ui.candidate.per_page_extended"],8L)&&!room.Failed,"Update should continue");
                room.Close();
                Assert(Equals(wind.Config["ui.theme.style"],"dark")&&Equals(wind.Config["ui.candidate.per_page_extended"],9L),"Wrong baseline");
                Assert(Convert.ToInt64(wind.Config["ui.candidate.font_size"]) == 32L, "External font_size must be preserved");
                Assert(wind.Config["ui.theme.name"]!.ToString() == "alpha", "Theme should still restore to alpha");
                Assert(mgr.GetPref(TrialRoom.JournalKey) == null, "Journal should be cleared after close");
            });

            Check("TrialRoom external theme and changes during a write survive reset", () =>
            {
                var wind=new FakeWind();
                using var mgr=new Manager(Path.Combine(root,"room-merge"),false,wind);
                mgr.Refresh();
                mgr.Request("roomOpen",new());
                wind.AfterRoomWrite=()=>wind.Config["ui.candidate.preedit_display"]="app_inline";
                mgr.Request("roomUpdate",new(){["field"]="layout",["value"]="vertical"});
                wind.AfterRoomWrite=null;
                Assert(Equals(mgr.Room.Original!["preedit"],"app_inline"),"Lost concurrent change");
                wind.Config["ui.theme.name"]="beta";
                wind.Config["ui.candidate.per_page"]=7L;
                mgr.Request("roomSync",new());
                Assert(Equals(mgr.Room.Desired!["theme"],"beta")&&Equals(mgr.Room.Desired["layout"],"vertical"),"External theme not merged");
                mgr.Request("roomUpdate",new(){["field"]="preedit",["value"]="candidate_top"});
                mgr.Request("roomReset",new());
                Assert(Equals(wind.Config["ui.candidate.preedit_display"],"app_inline")&&Equals(wind.Config["ui.theme.name"],"beta")
                    &&Equals(wind.Config["ui.candidate.per_page"],7L)&&Equals(wind.Config["ui.candidate.layout"],"horizontal"),"Wrong reset");
                mgr.Request("roomExit",new());
            });

            Check("TrialRoom retry verifies pending recovery and rejects invalid settings", () =>
            {
                var wind=new FakeWind();
                using var mgr=new Manager(Path.Combine(root,"room-retry"),false,wind);
                mgr.Refresh();
                mgr.Request("roomOpen",new());
                mgr.Request("roomUpdate",new(){["field"]="theme",["value"]="beta"});
                wind.RoomOffline=true;
                AssertThrows(()=>mgr.Request("roomSync",new()),"Offline read succeeded");
                AssertThrows(()=>mgr.Request("roomRetry",new()),"Offline retry succeeded");
                Assert(mgr.Room.Failed&&mgr.GetPref(TrialRoom.JournalKey)!=null,"Pending recovery lost");
                wind.RoomOffline=false;
                wind.Config["ui.candidate.preedit_display"]="unknown";
                AssertThrows(()=>mgr.Request("roomRetry",new()),"Invalid external setting accepted");
                Assert(Equals(wind.Config["ui.theme.name"],"alpha")&&mgr.Room.Failed,"Retry skipped restore");
                wind.Config["ui.candidate.preedit_display"]="app_inline";
                mgr.Request("roomRetry",new());
                Assert(!mgr.Room.Failed&&Equals(mgr.Room.Original!["preedit"],"app_inline"),"Retry did not resume");
                mgr.Request("roomUpdate",new(){["field"]="size",["value"]=32L});
                wind.Config["ui.candidate.layout"]="unknown";
                AssertThrows(()=>mgr.Request("roomSync",new()),"Unknown layout accepted");
                Assert(mgr.Room.Failed&&Equals(wind.Config["ui.candidate.font_size"],24L),"Invalid setting did not pause");
                wind.Config["ui.candidate.layout"]="vertical";
                mgr.Request("roomRetry",new());
                mgr.Request("roomExit",new());
                Assert(mgr.GetPref(TrialRoom.JournalKey)==null&&Equals(wind.Config["ui.candidate.layout"],"vertical"),"Retry/exit lost user changes");
            });

            Check("WindClient ParseList, ThemeName, StageOf, InstalledPath", () =>
            {
                var (items, sel) = WindClient.ParseList("  a  内置  默认\n* me.nord  用户  我的·Nord·霜\n");
                Assert(sel == "me.nord" && items.Count == 2, "ParseList mismatch");
                Assert(WindClient.ThemeName("我的·Nord·霜", "我的") == ("Nord", "霜"), "ThemeName author+series failed");
                Assert(WindClient.StageOf(true, "1.0.0") == "first", "StageOf first failed");
                AssertThrows(() => WindClient.InstalledPath(@"C:\themes", @"..\evil"), "Path traversal must fail");
            });

            Check("ThemeActions BuildProject & PackageMeta round-trip", () =>
            {
                var proj = Path.Combine(root, "pack-proj");
                Directory.CreateDirectory(Path.Combine(proj, "assets"));
                Directory.CreateDirectory(Path.Combine(proj, "previews"));
                File.WriteAllText(Path.Combine(proj, "theme.toml"), "[meta]\nname = \"pack.one\"\nauthor = \"me\"\nversion = \"1.0.0\"\n[colors]\nbg = \"assets/bg.png\"\n");
                File.WriteAllBytes(Path.Combine(proj, "assets", "bg.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
                File.WriteAllBytes(Path.Combine(proj, "previews", "ignored.png"), [1, 2, 3]);
                File.WriteAllBytes(Path.Combine(proj, "preview.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
                var zipPath = Path.Combine(root, "pack.wtheme");
                var modified = new DateTime(2025, 7, 6, 12, 30, 40);
                File.SetLastWriteTime(Path.Combine(proj, "theme.toml"), modified);
                ThemeActions.BuildProject(proj, zipPath);
                Assert(ThemeActions.PackageMeta(zipPath) == ("pack.one", "1.0.0"), "PackageMeta mismatch");
                using var zip = ZipFile.OpenRead(zipPath);
                Assert(zip.GetEntry("theme.toml")!.LastWriteTime.DateTime == modified &&
                       zip.GetEntry("package.toml")!.LastWriteTime.DateTime == modified, "Source TOML time was lost");
                var names = zip.Entries.Select(e => e.FullName).OrderBy(x => x).ToArray();
                Assert(names.SequenceEqual(["assets/bg.png", "package.toml", "preview.png", "theme.toml"]),
                    $"Unexpected entries: {string.Join(", ", names)}");
            });

            Check("TomlMini repeated array-of-tables subtable (skin.horizontal.decor.states)", () =>
            {
                var decorToml = """
                    [meta]
                    name = "decor.demo"
                    version = "1.0.0"

                    [[skin.horizontal.decor]]
                    id = "d1"
                    [skin.horizontal.decor.states]
                    idle = "assets/a.png"

                    [[skin.horizontal.decor]]
                    id = "d2"
                    [skin.horizontal.decor.states]
                    idle = "assets/b.png"
                    """;
                var parsed = TomlMini.Parse(decorToml);
                var skin = TomlMini.GetTable(parsed, "skin")!;
                var horiz = TomlMini.GetTable(skin, "horizontal")!;
                var decor = (List<object?>)horiz["decor"]!;
                Assert(decor.Count == 2, "Expected 2 decor entries");
                var d1 = (Dictionary<string, object?>)decor[0]!;
                var d2 = (Dictionary<string, object?>)decor[1]!;
                Assert(TomlMini.GetString(TomlMini.GetTable(d1, "states"), "idle") == "assets/a.png", "d1 state mismatch");
                Assert(TomlMini.GetString(TomlMini.GetTable(d2, "states"), "idle") == "assets/b.png", "d2 state mismatch");
            });

            Check("Native random command and group import", () =>
            {
                var wind = new FakeWind();
                using var mgr = new Manager(Path.Combine(root, "random"), false, wind);
                mgr.Refresh();
                var id = new GroupFolders(mgr).Create("常用", null);
                foreach (var k in new[] { "alpha", "beta" })
                    mgr.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)", id, k);
                var p = mgr.Phrase;
                var cmd = GroupPhrase.Command("常用·随机", ["alpha", "beta"], "random");
                Assert(cmd.StartsWith("$CC(\"常用·随机\",", StringComparison.Ordinal), "Random name wrapped without permission");
                var oldText = GroupPhrase.Command("【常用·随机】", ["alpha", "beta"]);
                Assert(GroupPhrase.IsGenerated("【常用·随机】", oldText) && !GroupPhrase.IsGenerated("常用·随机", oldText),
                    "Explicit brackets must be part of the title");
                wind.Phrases.Seed("wtm", oldText);
                var separate = p.Prepare(id, ["alpha","beta"], "常用·随机", "wtm", 1000, 0, "current", mode:"random");
                Assert(Equals(separate["action"], "add") && Equals(separate["others"], 1), "Bracketed title should be a different entry");
                var exact = p.Prepare(id, ["alpha","beta"], "【常用·随机】", "wtm", 1000, 0, "current");
                Assert(Equals(exact["action"], "same") && Equals(p.ListThemes().Single()["name"], "【常用·随机】"), "Existing title lost brackets");
                wind.Phrases.Rows.Clear();
                Assert(cmd.Contains("uuid()") && cmd.Contains("ui.theme.name") && GroupPhrase.IsGenerated("常用·随机", cmd), "Invalid random command");
                Assert(!GroupPhrase.IsGenerated("常用·随机", cmd.Replace("uuid()", "now()")), "Edited expression treated as generated");
                Assert(!GroupPhrase.Command("单款", ["alpha"], "random").Contains("uuid()"), "Single random divides by zero");
                var special = GroupPhrase.Command("组\"{}", ["A$", "A\\1", "A\"{}", "猫🐈"], "random");
                Assert(GroupPhrase.IsGenerated("组\"{}", special), "Escaped random command failed round trip");
                var plan = p.Prepare(id, ["alpha", "beta"], "常用·随机", "wtm", 1000, 0, "current", mode:"random");
                p.Commit((string)plan["token"]!, true);
                Assert(Json.GetString(Json.AsDict(mgr.GetPref("phraseDefaults")), "mode") == "random", "Mode default lost");
                Assert(Json.GetString(wind.Phrases.Rows.Single(),"text") == cmd, "Import changed command");
                var refresh = p.Prepare(id, ["alpha", "beta"], "常用·随机", "wtm", 1000, 0, "current", mode:"random");
                Assert((string)refresh["action"]! == "same", "Import did not detect existing command");
                var update = p.Prepare(id, ["beta", "alpha"], "常用·随机", "wtm", 1000, 0, "current");
                Assert(File.Exists((string?)p.Commit((string)update["token"]!)["backup"]), "Missing import backup");
                Assert((string)p.ListThemes().Single()["mode"]! == "cycle", "Failed to replace random with cycle");
            });

            Check("WindInput frame limit counts the encoded request including old and new phrase text", () =>
            {
                var body=new Row{["text"]=""};
                int room=WindClient.MaxMessageSize-WindClient.EncodeRequest("phrase.add",body).Length;
                body["text"]=new string('x',room);
                Assert(WindClient.EncodeRequest("phrase.add",body).Length==WindClient.MaxMessageSize,"Exact frame rejected");
                body["text"]=new string('界',3000000);
                body["newText"]=body["text"];
                try { WindClient.EncodeRequest("phrase.update",body); throw new Exception("Oversized update accepted"); }
                catch(InvalidDataException e){Assert(e.Message.Contains("16 MiB")&&e.Message.Contains("方案"),"Opaque size error");}
            });
            Check("Long UTF-8 native random expressions keep both lists across parsing and editing", () =>
            {
                var wind=new FakeWind();
                using var mgr=new Manager(Path.Combine(root,"long-native"),false,wind);
                var ids=Enumerable.Range(0,160).Select(i=>"样例作者·主题系列·春日山水🌱"+i).ToList();
                var text=GroupPhrase.Command("长名单",ids,"random");
                Assert(System.Text.Encoding.UTF8.GetByteCount(text)>8192 && text.Split(new[]{ids.Last()},StringSplitOptions.None).Length==3,"Insufficient fixture");
                wind.Phrases.Seed("longname",text);
                var entry=mgr.Phrase.ListThemes().Single();
                Assert(Equals(entry["mode"],"random")&&Json.AsArray(entry["keys"])!.SequenceEqual(ids),"Long list parsed incorrectly");
                var result=mgr.Phrase.PreviewEdit((string)entry["id"]!,"长名单","longname","random",ids,true,123,0);
                Assert(Equals(result["text"],text),"Rebuilt expression changed");
                mgr.Phrase.SaveEdit((string)result["token"]!);
                Assert(Equals(wind.Phrases.Rows.Single()["text"],text),"Long fixture write truncated");
            });
            Check("Theme phrases filter, edit, move, back up and delete without touching siblings", () =>
            {
                var wind = new FakeWind();
                using var mgr = new Manager(Path.Combine(root, "manage"), false, wind);
                var f = wind.Phrases;
                var p = mgr.Phrase;
                f.Seed("wtm", "normal ime.theme(\"abc\")");
                f.Seed("wtm", "$CC(\"其他\", type(\"ime.theme(abc)\"))");
                f.Seed("wtm", GroupPhrase.Command("一", ["alpha", "beta"]));
                f.Seed("wtm", GroupPhrase.Command("二", ["beta", "alpha"]));
                f.Seed("other", "$CC(\"手写\", ime.theme_cycle())");
                f.Seed("menu", "$SS(\"【选择】\", $CC(\"蓝色\", ime.theme(\"alpha\")), $CC(\"绿色\", ime.theme(\"beta\")))");
                f.Seed("system", "$CC(\"系统\", ime.theme_cycle())");
                f.Rows.Last()["isSystem"] = true;
                f.Seed("protected", "$CC(\"覆盖\", ime.theme_cycle())");
                f.Rows.Last()["overridesSystem"] = true;
                var all = p.ListThemes();
                Assert(all.Count == 5 && all.Last()["readOnly"] is true, "Unrelated, paginated or protected row filtering");
                AssertThrows(()=>p.Delete((string)all.Last()["id"]!), "Protected row deleted");
                var id = (string)all[0]["id"]!;
                var clash = p.PreviewEdit(id, "二", "wtm", "random", ["alpha","beta"], true, 5, 2);
                AssertThrows(()=>p.SaveEdit((string)clash["token"]!), "Name collision allowed");
                var edit = p.PreviewEdit(id, "三", "wtm", "random", ["alpha","beta"], false, 55, 2);
                var backup = p.SaveEdit((string)edit["token"]!);
                var original = Json.AsDict(Json.Deserialize(File.ReadAllText(backup!)));
                Assert(Json.GetString(original, "text") == GroupPhrase.Command("一", ["alpha","beta"]) &&
                    f.Rows[2]["enabled"] is false, "Backup or disable failed");
                AssertThrows(()=>p.Delete(id), "Stale delete after edit");
                var moved = p.ListThemes().Single(r=>Equals(r["name"],"三"));
                id=(string)moved["id"]!;
                var change = p.PreviewEdit(id, "三", "newcode", "random", ["alpha","beta"], true, 60, 1);
                f.FailAdd = true;
                AssertThrows(()=>p.SaveEdit((string)change["token"]!), "Failed cross-code write accepted");
                Assert(f.Rows.Count==8 && Equals(f.Rows[2]["code"],"wtm"), "Source lost after failed move");
                f.FailAdd = false;
                change = p.PreviewEdit(id, "三", "newcode", "random", ["alpha","beta"], true, 60, 1);
                p.SaveEdit((string)change["token"]!);
                var item = p.ListThemes().Single(r=>Equals(r["code"],"newcode"));
                Assert(File.Exists(p.Delete((string)item["id"]!)) && f.Rows.Count==7 && Equals(f.Rows[2]["text"],GroupPhrase.Command("二",["beta","alpha"])),"Wrong sibling removed");
                var menu = p.ListThemes().Single(r=>Equals(r["mode"],"choices"));
                Assert(Equals(menu["name"], "【选择】"), "Choice title lost brackets");
                var preview = p.PreviewEdit((string)menu["id"]!, "新选择", "menu", "choices", ["beta"], true, 20, 1);
                Assert(((string)preview["text"]!).StartsWith("$SS(\"新选择\",", StringComparison.Ordinal), "Choice name wrapped without permission");
                Assert(((string)preview["text"]!).Contains("绿色") && !((string)preview["text"]!).Contains("蓝色"), "Lost aliases");
                f.Rows.Single(r=>Equals(r["code"],"menu"))["weight"]=42L;
                AssertThrows(()=>p.SaveEdit((string)preview["token"]!), "External modification overwritten");
            });

            Check("Custom CC and choice names preserve the original command and theme bindings", () =>
            {
                var wind = new FakeWind();
                using var mgr = new Manager(Path.Combine(root, "cc-names"), false, wind);
                var p = mgr.Phrase;
                const string suffix = " , ime.theme( \"alpha\" ) )  ";
                wind.Phrases.Seed("prev", " $CC ( \"alpha\"" + suffix);
                string title = "蓝\"$CC{夏}\\";
                var custom = (string)p.ListThemes().Single()["id"]!;
                var changed = p.PreviewEdit(custom,title,"prev","custom",[],true,1,0);
                Assert(Equals(changed["text"], " $CC ( " + GroupPhrase.Quote(title) + suffix), "Custom action or whitespace changed");
                p.SaveEdit((string)changed["token"]!);
                Assert(Equals(p.ListThemes().Single()["name"], title), "Custom name did not round-trip");
                wind.Phrases.Seed("choice","$SS(\"选\", $CC(\"蓝\", ime.theme(\"alpha\")), $CC(\"绿\", ime.theme(\"beta\")))");
                var id = (string)p.ListThemes().Last()["id"]!;
                AssertThrows(()=>p.PreviewEdit(id,"选","choice","choices",["alpha"],true,1,0,new(){["alpha"]="  "}), "Blank label");
                AssertThrows(()=>p.PreviewEdit(id,"选","choice","choices",["alpha"],true,1,0,new(){["alpha"]=new string('x',65)}), "Long label");
                var edit = p.PreviewEdit(id,"选","choice","choices",["beta","alpha"],true,1,0,new(){["alpha"]=title});
                Assert(Equals(edit["text"], "$SS(\"选\", $CC(\"绿\", ime.theme(\"beta\")), $CC("+GroupPhrase.Quote(title)+", ime.theme(\"alpha\")))"), "Labels changed target after reorder");
                p.SaveEdit((string)edit["token"]!);
                var saved = (Dictionary<string,string>)p.ListThemes().Last()["labels"]!;
                Assert(saved["alpha"]==title && saved["beta"]=="绿", "Saved labels lost");
            });
            Check("Disabled moves check the new entry and its state before removing the original", () =>
            {
                var wind=new FakeWind();
                using var mgr=new Manager(Path.Combine(root,"disabled-move"),false,wind);
                var f=wind.Phrases;
                var phrase=mgr.Phrase;
                f.Seed("old",GroupPhrase.Command("样例",["alpha"]));
                f.Rows[0]["enabled"]=false;
                void Move(string code)
                {
                    var id=(string)phrase.ListThemes().Single(row=>Equals(row["code"],"old"))["id"]!;
                    var preview=phrase.PreviewEdit(id,"样例",code,"cycle",["alpha"],false,55,2);
                    phrase.SaveEdit((string)preview["token"]!);
                }
                f.ProtectNextAdd=true;
                AssertThrows(()=>Move("protected"),"Protected entry edited");
                Assert(f.DisableCalls==0&&f.Rows.Single(row=>Equals(row["code"],"protected"))["enabled"] is true,"Protected state overwritten");
                f.IgnoreDisable=true;
                AssertThrows(()=>Move("refused"),"Unverified disable accepted");
                Assert(f.DisableCalls==1,"Newly enabled copy was not disabled");
                Assert(f.Rows.Single(row=>Equals(row["code"],"old"))["enabled"] is false,"Original removed before confirming new state");
                f.IgnoreDisable=false;
                Move("moved");
                var result=f.Rows.Single(row=>Equals(row["code"],"moved"));
                Assert(f.DisableCalls==2&&result["enabled"] is false&&Equals(result["weight"],55L)&&Equals(result["position"],2L)&&
                    f.Rows.All(row=>!Equals(row["code"],"old")),"Disabled move failed");
            });
            Check("New theme phrases keep the compact command and never replace an existing entry", () =>
            {
                var wind = new FakeWind();
                using var mgr = new Manager(Path.Combine(root, "new-phrase"), false, wind);
                var p = mgr.Phrase;
                var args = new Dictionary<string,object?>
                {
                    ["name"]="自选 (A) \"B\"", ["code"]="demo", ["mode"]="random", ["keys"]=new object[]{"alpha","beta"},
                    ["enabled"]=false, ["weight"]=1000L, ["position"]=0L
                };
                AssertThrows(()=>mgr.Request("previewPhraseEdit",args), "Missing id turned edit into create");
                var plan = Json.AsDict(mgr.Request("previewNewPhrase",args))!;
                var raw = GroupPhrase.Command((string)args["name"]!, ["alpha","beta"], "random");
                Assert(Equals(plan["text"],raw) && wind.Phrases.Rows.Count==0, "Preview changed data");
                var token = (string)plan["token"]!;
                p.SaveEdit(token);
                AssertThrows(()=>p.SaveEdit(token), "Replayed preview");
                Assert(Equals(wind.Phrases.Rows.Single()["text"],raw) && wind.Phrases.Rows.Single()["enabled"] is false, "Add changed command");
                var conflict = p.PreviewEdit(null,(string)args["name"]!,"demo","cycle",["beta"],true,1,0);
                AssertThrows(()=>p.SaveEdit((string)conflict["token"]!), "Overwrote same-name sibling");
                var missing = p.PreviewEdit(null,"缺失","demo","cycle",["missing"],true,1,0);
                AssertThrows(()=>p.SaveEdit((string)missing["token"]!), "Uninstalled theme added");
                AssertThrows(()=>p.PreviewEdit(null,"重复","demo","cycle",["alpha","alpha"],true,1,0), "Duplicate member");
                var menu = p.PreviewEdit(null,"选择","demo","choices",["beta","alpha"],true,1,0);
                p.SaveEdit((string)menu["token"]!);
                Assert(p.ListThemes().Count==2 && Equals(p.ListThemes().Last()["mode"],"choices"), "Menu did not round-trip");
            });

            Check("Library shortcuts preserve old bindings, resolve collisions and round-trip cleared keys", () =>
            {
                var folder=Path.Combine(root,"library-keys");
                Row Keys(Manager ui) => (Row)ui.Settings()["shortcuts"]!;
                void Save(Manager ui,Row keys) => ui.Request("settings",new(){["creator"]=false,["quantity"]=5L,["shortcuts"]=keys});
                using(var ui=new Manager(folder,false,new FakeWind())){
                    var defaults=Keys(ui);
                    Assert(defaults.Count==13 && Equals(defaults["useTheme"],"Ctrl+R") &&
                        Equals(defaults["allPhotos"],"Ctrl+I"),"Wrong shortcut defaults");
                    ui.PutPref("libraryShortcuts",new Row{["preview"]="Ctrl+I"});
                    Assert(Equals(Keys(ui)["allPhotos"],"")&&Equals(Keys(ui)["preview"],"Ctrl+I"),"Photo key displaced an existing shortcut");
                    ui.PutPref("shortcuts",new Row{["search"]="Ctrl+R",["refresh"]="",["rename"]="F2",["room"]="Ctrl+T",["settings"]="Ctrl+,"});
                    var keys=Keys(ui);
                    Assert(Equals(keys["search"],"Ctrl+R")&&Equals(keys["refresh"],"")&&Equals(keys["useTheme"],"")
                        &&Equals(keys["favorite"],"Ctrl+D"),"Upgrade replaced a user binding");
                    AssertThrows(()=>Save(ui,new Row(keys){["useTheme"]="Ctrl+R"}),"Duplicate key accepted");
                    AssertThrows(()=>Save(ui,new Row(keys){["useTheme"]="Ctrl+C"}),"Reserved key accepted");
                    keys["useTheme"]="Alt+F8";keys["toggleTags"]="";keys["allPhotos"]="Ctrl+M";
                    Save(ui,keys);
                    Assert(Json.AsDict(ui.GetPref("shortcuts"))!.Count==5,"Old version can no longer save settings");
                }
                using var restored=new Manager(folder,true,new FakeWind());
                var actual=Keys(restored);
                Assert(Equals(actual["useTheme"],"Alt+F8")&&Equals(actual["toggleTags"],"")&&Equals(actual["allPhotos"],"Ctrl+M")
                    &&Equals(actual["search"],"Ctrl+R")&&Equals(actual["refresh"],""),"Edited bindings lost");
                Save(restored,(Row)restored.Settings()["shortcutDefaults"]!);
                Assert(Manager.DefaultShortcuts.All(p=>Equals(Keys(restored)[p.Key],p.Value)),"Reset failed");
            });
            Check("Tag filters remember the last explicit choice across restarts", () =>
            {
                var folder=Path.Combine(root,"tag-layout");
                using(var ui=new Manager(folder,false,new FakeWind())){
                    Assert(ui.Settings()["tagFiltersExpanded"] is true,"New profiles should show all tags");
                    ui.Request("tagFiltersExpanded",new(){["open"]=false});
                    AssertThrows(()=>ui.Request("tagFiltersExpanded",new()),"Missing state accepted");
                }
                using(var ui=new Manager(folder,true,new FakeWind())){
                    Assert(ui.Settings()["tagFiltersExpanded"] is false,"Collapsed tags reopened");
                    ui.Request("tagFiltersExpanded",new(){["open"]=true});
                }
                using var restored=new Manager(folder,true,new FakeWind());
                Assert(restored.Settings()["tagFiltersExpanded"] is true,"Expanded tags collapsed");
            });
            Check("Detail sections persist independently across restarts and do not affect the phrase editor", () =>
            {
                var folder=Path.Combine(root,"detail-layout");
                using(var ui=new Manager(folder,false,new FakeWind())){
                    var layout=ui.Settings();
                    Assert(layout["paneFilesExpanded"] is false && layout["paneFactsExpanded"] is false,"Bad defaults");
                    ui.Request("paneFilesExpanded",new(){["open"]=true});
                    AssertThrows(()=>ui.Request("paneFactsExpanded",new()),"Missing state accepted");
                }
                using(var ui=new Manager(folder,true,new FakeWind())){
                    var layout=ui.Settings();
                    Assert(layout["paneFilesExpanded"] is true && layout["paneFactsExpanded"] is false,"Files setting lost");
                    ui.Request("paneFactsExpanded",new(){["open"]=true});
                    ui.Request("paneFilesExpanded",new(){["open"]=false});
                }
                using var restored=new Manager(folder,true,new FakeWind());
                var final=restored.Settings();
                Assert(final["paneFactsExpanded"] is true && final["paneFilesExpanded"] is false &&
                    final["phraseExpanded"] is false && Equals(final["paneWidth"],0L),"Cross-section layout change");
            });
            Check("Phrase page remembers its layout separately from theme details", () =>
            {
                var folder = Path.Combine(root, "phrase-layout");
                using (var mgr = new Manager(folder, false, new FakeWind()))
                {
                    mgr.Request("phraseWidth", new(){["width"]=314L});
                    mgr.Request("phraseWidth", new(){["width"]=144L});
                    mgr.Request("phraseExpanded", new(){["open"]=true});
                    AssertThrows(()=>mgr.Request("phraseWidth",new(){["width"]=143L}), "Invalid width accepted");
                }
                using var again = new Manager(folder, true, new FakeWind());
                var settings = again.Settings();
                Assert(Equals(settings["phraseWidth"],144L) && settings["phraseExpanded"] is true && Equals(settings["paneWidth"],0L), "Layout not restored");
            });
            Check("Smart cooldown keeps two candidates and yields at round end", () =>
            {
                Assert(ThemePlans.SmartCooldown(84,83)==10 && ThemePlans.SmartCooldown(5,4)==1,"Smart limit");
                Assert(ThemePlans.SmartCooldown(100,3)==1 && ThemePlans.SmartCooldown(20,2)==0 &&
                    ThemePlans.SmartCooldown(1,0)==0,"Shrinking pool");
                var history=new Dictionary<string,(long,long)>{{"here",(5,1)},{"b",(4,1)},{"a",(3,1)}};
                var w=ThemePlans.DrawWeights(["a","b","c"],"here",new(){["cooldown"]="auto"},5,history,new(),[],[],null,1);
                Assert(w.Count==2&&!w.ContainsKey("b"),"Current theme used up smart cooldown");
            });

            Check("Draw preview shows exact probabilities, warnings and isolated 100-step rounds", () =>
            {
                var wind=new PlanWind{NewTheme=true};
                using var ui=new Manager(Path.Combine(root,"draw-preview"),false,wind);
                ui.Refresh();
                var prefs=new Row{["cooldown"]="auto",["weights"]=new[]{new Row{["key"]="beta",["factor"]=3}}};
                var saved=ui.Plans.Save(new(){["name"]="试算",["scope"]="all",["mode"]="round",["draw"]=prefs});
                var id=(string)saved["id"]!;
                string State()=>Json.Serialize(new object[]{ui.Plans.Load(id),ui.Db.Query("select * from recent order by theme"),
                    ui.GetPref("lastManualSwitch")!,wind.Config["ui.theme.name"]!});
                string before=State();
                var result=ui.Plans.Preview(new(saved){["drawCount"]=100});
                var rows=Json.AsArray(result["chances"])!.Cast<Row>().ToDictionary(r=>(string)r["key"]!);
                Assert((double)rows["beta"]["chance"]! == .75 && (double)rows["yyy"]["chance"]! == .25 &&
                    Equals(rows["alpha"]["reason"],"当前主题"),"Wrong probability");
                var seq=Json.AsArray(result["sequence"])!.Cast<string>().ToArray();
                Assert(seq.Length==100 && seq[0]!="alpha" && seq.Skip(1).Where((k,i)=>k==seq[i]).Count()==0,"Repeated theme");
                for(int i=0;i+2<seq.Length;i+=3) Assert(seq.Skip(i).Take(3).Distinct().Count()==3,"Simulated round repeated");
                var warn=ui.Plans.Preview(new(saved){["drawCount"]=-1,["draw"]=new Row(prefs){["balance"]=true,["cooldown"]=3}});
                var advice=Json.Serialize(warn["advice"]);
                Assert(advice.Contains("固定轮换")&&advice.Contains("抵消")&&advice.Contains("抽取顺序")&&!warn.ContainsKey("sequence"),"Conflict advice");
                AssertThrows(()=>ui.Plans.Preview(new(saved){["drawCount"]=10000}),"Unbounded simulation");
                Assert(State()==before,"Simulation wrote state");
                string first=ui.Plans.Execute(id,SwitchSource.Page);
                wind.Config["ui.theme.name"]="alpha";
                ui.Refresh();
                before=State();
                result=ui.Plans.Preview(new(saved){["drawCount"]=10});
                var available=Json.AsArray(result["chances"])!.Cast<Row>().Single(r=>(double)r["chance"]!>0);
                Assert(!Equals(available["key"],first) && (double)available["chance"]! == 1,"Saved progress ignored");
                var reset=ui.Plans.Preview(new(saved){["drawCount"]=0,["reset"]=true});
                Assert(Json.AsArray(reset["chances"])!.Cast<Row>().Count(r=>(double)r["chance"]!>0)==2 && State()==before,"Draft reset persisted");
                Assert(Equals(ui.Plans.Execute(id,SwitchSource.Phrase),available["key"]),"Prediction and execution diverged");
            });

            Check("Conditional simulation follows time, references, held themes, direct sources and fallback", () =>
            {
                var wind=new PlanWind{NewTheme=true};
                using var ui=new Manager(Path.Combine(root,"draw-routes"),false,wind);
                ui.Refresh();
                Row Target()=>new(){["scope"]="all",["mode"]="round",["draw"]=new Row{["cooldown"]="auto"}};
                var basic=ui.Plans.Save(new(Target()){["name"]="日间"});
                var id=(string)basic["id"]!;
                var rule=new Row{["target"]=id,["period"]=new Row{["unit"]="day"},["days"]="1234567",["allDay"]=true};
                var route=ui.Plans.Save(new(){["name"]="按时段",["mode"]="conditional",["rules"]=new[]{rule},["fallback"]=Target(),
                    ["fallbackPeriod"]=new Row{["unit"]="week"}});
                var pinned=ui.Plans.Execute((string)route["id"]!,SwitchSource.Page);
                var before=Json.Serialize(ui.Plans.Load(id));
                var result=ui.Plans.Preview(new(route){["drawCount"]=10});
                var seq=Json.AsArray(result["sequence"])!;
                Assert(Equals(result["held"],pinned)&&Equals(seq[0],pinned)&&!Equals(seq[1],pinned),"Period simulation");
                rule["allDay"]=false;rule["start"]="08:00";rule["end"]="10:00";rule["target"]=Target();
                Row At(string clock)=>ui.Plans.Preview(new(route){["rules"]=new[]{rule},["previewAt"]="2030-01-07T"+clock,["drawCount"]=100});
                Assert(Equals(At("09:00")["matched"],1) && Equals(At("11:00")["matched"],0) &&
                    Equals(Json.AsDict(At("11:00")["targetPeriod"])!["unit"],"week"),"Wrong conditional destination");
                Assert(Json.AsArray(At("09:00")["sequence"])!.Length==100 && before==Json.Serialize(ui.Plans.Load(id)),"Conditional simulation wrote to regular plan");
                var none=ui.Plans.Preview(new(route){["rules"]=new[]{rule},["fallback"]="",["previewAt"]="2030-01-07T12:00",["drawCount"]=10});
                Assert(!none.ContainsKey("chances"),"Unexpected unmatched simulation");
            });
            Check("Draw weights combine history, favorites, new installs and personal multipliers", () =>
            {
                const long day=86400000, now=day*100;
                var history=new Dictionary<string,(long,long)>{{"a",(now-day,8)},{"b",(now-20*day,0)}};
                var series=new Dictionary<string,string>{{"a","Cloud"},{"b","cloud"},{"c","Ocean"},{"here","CLOUD"}};
                Dictionary<string,double> Weights(Row config)=>ThemePlans.DrawWeights(
                    ["a","b","c","d","e"],"here",config,now,history,series,["a"],["a","b"]);
                var weighted=Weights(new(){["favorite"]=2,["fresh"]=3,["prefer"]="rare",
                    ["weights"]=new[]{new Row{["key"]="a",["factor"]=0.5}}});
                Assert(weighted["a"]==1&&weighted["b"]==3&&weighted["c"]==1,"Factors are not multiplicative");
                var older=Weights(new(){["prefer"]="stale"});
                Assert(older["a"]<older["b"]&&older["b"]<older["c"],"Age did not favor long-unused themes");
                var balanced=Weights(new(){["balance"]=true,["favorite"]=3});
                Assert(balanced["a"]==0.75 && balanced["b"]==0.25 && balanced["c"]==1 &&
                    balanced["d"]==1&&balanced["e"]==1,"Series were not equal or unrelated themes grouped");
                Assert(Weights(new(){["avoid"]=true}).Keys.OrderBy(x=>x).SequenceEqual(new[]{"c","d","e"}),"Series avoid");
                Assert(!Weights(new(){["cooldown"]=1}).ContainsKey("a"),"Recent theme selected");
                var last=ThemePlans.DrawWeights(["a","b"],"here",new(){["cooldown"]=10,["avoid"]=true},now,history,series,[],[]);
                Assert(last.Keys.Single()=="b","Failed to relax cooldown from oldest");
                Assert(ThemePlans.DrawWeights(["a"],"here",new(){["avoid"]=true},now,history,series,[],[]).Keys.Single()=="a","Same-series fallback");
            });

            Check("Conditional periods use local Mondays, month boundaries and anchored days", () =>
            {
                var sunday=new DateTime(2027,1,3,23,59,59);
                var week=new Row{["unit"]="week"};
                var month=new Row{["unit"]="month"};
                var custom=new Row{["unit"]="custom",["days"]=3,["anchor"]="2028-02-28"};
                Assert(ThemePlans.PeriodStart(week,sunday)==new DateTime(2026,12,28),"Sunday week");
                Assert(ThemePlans.PeriodStart(week,sunday.AddSeconds(1))==new DateTime(2027,1,4),"Monday week");
                Assert(ThemePlans.PeriodStart(new(){["unit"]="day"},sunday)==sunday.Date,"Local day");
                Assert(ThemePlans.PeriodStart(month,new(2028,2,29))==new DateTime(2028,2,1),"Leap month");
                Assert(ThemePlans.SampleTime(month,new(2028,1,31),1)==new DateTime(2028,2,1),"Month step");
                Assert(ThemePlans.SampleTime(month,new(2028,12,31),2)==new DateTime(2029,2,1),"Year rollover");
                Assert(ThemePlans.PeriodStart(custom,new(2028,3,1))==new DateTime(2028,2,28),"Leap day");
                Assert(ThemePlans.SampleTime(custom,new(2028,3,1),1)==new DateTime(2028,3,2),"Custom next");
                Assert(ThemePlans.PeriodStart(custom,new(2028,2,27))==new DateTime(2028,2,25),"Prior anchor");
            });

            Check("Conditional daily holds survive rename, reopen and failure, ordinary plans never pin", () =>
            {
                var wind=new PlanWind{NewTheme=true};
                var profile=Path.Combine(root,"draw-period");
                using var ui=new Manager(profile,false,wind);
                ui.Refresh();
                var input=new Row {["name"]="日常",["scope"]="all",["mode"]="round",
                    ["draw"]=new Row{["cooldown"]=999,["prefer"]="rare",["balance"]=true,
                    ["fresh"]=3,["days"]=5,["favorite"]=2,["weights"]=new[]{new Row{["key"]="beta",["factor"]=0.2}}}};
                var plan=ui.Plans.Save(input);
                string basic=(string)plan["id"]!;
                var saved=ui.Plans.Save(new(){["name"]="每日",["mode"]="conditional",["rules"]=new[]{
                    new Row{["target"]=basic,["period"]=new Row{["unit"]="day"}}}});
                string id=(string)saved["id"]!;
                int Used()=>(int)ui.Plans.List().Single(x=>Equals(x["id"],basic))["used"]!;
                wind.Fail=true;
                AssertThrows(()=>ui.Plans.Execute(id,SwitchSource.Page),"Failed switch");
                Assert(!ui.Plans.Load(id).ContainsKey("holds")&&Used()==0,"Failed draw consumed state");
                wind.Fail=false;
                string first=ui.Plans.Execute(id,SwitchSource.Page);
                Assert(Equals(ui.Plans.Preview(saved)["held"],first),"Daily choice not displayed");
                wind.Fail=true;
                Assert(ui.Plans.Execute(id,SwitchSource.Page)==first,"Repeated invocation tried switching again");
                wind.Fail=false;
                ui.Plans.Save(new(saved){["name"]="改名"});
                wind.Config["ui.theme.name"]="alpha";
                using var cli=new Manager(profile,true,wind,headless:true);
                Assert(cli.Plans.Execute(id,SwitchSource.Phrase)==first&&Used()==1,"Reused theme consumed a turn");
                Assert(cli.Plans.Execute(basic,SwitchSource.Phrase)!=first && Used()==2,"Direct execution pinned");
                Assert(!ui.Plans.Load(basic).ContainsKey("holds"),"Reference leaked into ordinary plan");
                Assert(cli.Plans.Execute(id,SwitchSource.Phrase)==first&&Used()==2,"Reference pin lost");
                Assert(ui.Plans.ExecuteAt(id,SwitchSource.Page,DateTimeOffset.Now.AddDays(1))!=first && Used()==3,"Expired period not advanced");
                foreach(var bad in new Row[]{new(){["period"]="day"},new(){["prefer"]="bad"},new(){["favorite"]=0},
                    new(){["cooldown"]=-1},new(){["fresh"]=3,["days"]=0},new(){["weights"]=new[]{new Row{["key"]="a",["factor"]=102}}}})
                    AssertThrows(()=>ui.Plans.Preview(new(input){["draw"]=bad}),"Invalid policy accepted");
            });

            Check("Conditional cycles advance from each branch cursor and keep independent periods on reorder", () =>
            {
                var wind=new PlanWind{NewTheme=true};
                using var ui=new Manager(Path.Combine(root,"period-cycle"),false,wind);
                ui.Refresh();
                var basic=ui.Plans.Save(new(){["name"]="轮换",["scope"]="all",["mode"]="cycle"});
                Row Rule(string start,string end,string unit)=>new(){["target"]=basic["id"],["start"]=start,["end"]=end,
                    ["days"]="1234567",["period"]=new Row{["unit"]=unit}};
                var saved=ui.Plans.Save(new(){["name"]="分时",["mode"]="conditional",
                    ["rules"]=new[]{Rule("06:00","10:00","day"),Rule("10:00","20:00","month")},
                    ["fallback"]=new Row{["scope"]="all",["mode"]="cycle"},
                    ["fallbackPeriod"]=new Row{["unit"]="custom",["days"]=3,["anchor"]="2028-02-28"}});
                var id=(string)saved["id"]!;
                string Run(int day,int hour)=>ui.Plans.ExecuteAt(id,SwitchSource.Page,new DateTimeOffset(2028,2,28,hour,0,0,TimeSpan.Zero).AddDays(day));
                Assert(Run(0,8)=="beta"&&Run(0,14)=="yyy"&&Run(0,9)=="beta","Branches shared a single hold");
                var reversed=Json.AsArray(saved["rules"])!.AsEnumerable().Reverse().ToArray();
                saved=ui.Plans.Save(new(saved){["rules"]=reversed});
                Assert(Run(0,15)=="yyy"&&Run(0,7)=="beta","Reordering lost slots");
                wind.Config["ui.theme.name"]="alpha";
                Assert(Run(1,8)=="yyy","Manual change moved cursor");
                Assert(Run(1,12)=="yyy"&&Run(2,12)=="alpha","Month boundary");
                Assert(Run(0,23)=="beta"&&Run(2,23)=="beta","Custom fallback hold");
                wind.Config["ui.theme.name"]="alpha";
                Assert(Run(3,23)=="yyy","Custom boundary");
                var clock=new Row(saved){["previewAt"]="2028-03-02T23:59"};
                Assert(Equals(ui.Plans.Preview(clock)["held"],"yyy"),"Custom preview");
                Assert(Equals(ui.Plans.Preview(clock)["periodEnd"],"2028-03-04"),"Custom end date");
                wind.NewTheme=false;
                wind.Config["ui.theme.name"]="alpha";
                Assert(Run(3,23)=="beta","Unavailable hold not replaced");
                foreach(var bad in new Row[]{new(){["unit"]="hour"},new(){["unit"]="custom",["days"]=0},
                    new(){["unit"]="custom",["days"]=2,["anchor"]="2027-02-29"}})
                    AssertThrows(()=>ui.Plans.Preview(new(saved){["fallbackPeriod"]=bad}),"Bad period accepted");
            });

            Check("Direct random periods share their round but not their selected theme", () =>
            {
                var wind=new PlanWind{NewTheme=true};
                using var ui=new Manager(Path.Combine(root,"draw-conditional"),false,wind);
                ui.Refresh();
                var target=new Row{["scope"]="all",["mode"]="round",["draw"]=new Row{["prefer"]="stale",["avoid"]=true,["cooldown"]=5}};
                var rule=new Row{["start"]="06:00",["end"]="12:00",["target"]=target,["period"]=new Row{["unit"]="week"}};
                var saved=ui.Plans.Save(new(){["name"]="按日期",["mode"]="conditional",["rules"]=new[]{rule},["fallback"]=target,
                    ["fallbackPeriod"]=new Row{["unit"]="day"}});
                var id=(string)saved["id"]!;
                string Run(int hour)=>ui.Plans.ExecuteAt(id,SwitchSource.Phrase,new DateTimeOffset(2028,2,28,hour,0,0,TimeSpan.Zero));
                string first=Run(9);
                var second=Run(13);
                Assert(first!=second&&Run(10)==first&&Run(15)==second,"Branch hold replaced");
                Assert(Json.AsArray(Json.AsDict(ui.Plans.Load(id)["rounds"])!.Values.Single())!.Length==2,"Repeat consumed a turn");
            });
            Check("Theme plan round survives reopen, new installs, failures and a stable phrase", () =>
            {
                var dir=Path.Combine(root,"plan-run");
                var wind=new PlanWind();
                using var ui=new Manager(dir,false,wind,programFile:System.Reflection.Assembly.GetEntryAssembly()!.Location);
                ui.Refresh();
                var saved=ui.Plans.Save(new(){["name"]="全库",["scope"]="all",["mode"]="round"});
                var id=(string)saved["id"]!;
                Assert(id.Length==8 && ThemePlans.IsPlanId(id) && ThemePlans.IsPlanId("000000af"),"Invalid short plan ID");
                foreach(var bad in new[]{id+"0",id.Substring(1),id+"\n","1234567g",Guid.NewGuid().ToString("N")})
                    Assert(!ThemePlans.IsPlanId(bad),"Invalid plan ID accepted");
                ui.Phrase.LinkPlan(id,"wtmss",(string)saved["revision"]!);
                var link=ui.Phrase.ListThemes(true).Single();
                Assert(Equals(link["mode"],"plan")&&((string)link["text"]!).Contains(id),"Invalid linked command");
                AssertThrows(()=>ui.Plans.Delete(id,(string)saved["revision"]!), "Deleted linked plan");
                Assert(ui.Plans.Execute(id,SwitchSource.Page)=="beta","Immediate repeat");
                AssertThrows(()=>ui.Plans.Execute(id,SwitchSource.Extension),"Automation beat manual action");
                wind.NewTheme=true;
                wind.Fail=true;
                AssertThrows(()=>ui.Plans.Execute(id,SwitchSource.Phrase),"Failure ignored");
                Assert(Equals(ui.Plans.List().Single()["used"],1),"Failed command consumed turn");
                wind.Fail=false;
                using(var cli=new Manager(dir,true,wind,headless:true))
                {
                    var second=cli.Plans.Execute(id,SwitchSource.Phrase);
                    var third=cli.Plans.Execute(id,SwitchSource.Phrase);
                    Assert(new[]{second,third}.OrderBy(k=>k).SequenceEqual(new[]{"alpha","yyy"}),"New member or duplicate");
                    Assert(cli.Plans.Execute(id,SwitchSource.Phrase)!=third,"Repeated across boundary");
                }
                ui.Refresh();
                Assert(Equals(ui.Plans.List().Single()["used"],1),"Progress lost");
                saved["name"]="改名";
                var updated=ui.Plans.Save(saved);
                AssertThrows(()=>ui.Plans.Save(saved),"Stale edit");
                Assert(Equals(updated["id"],id)&&Equals(ui.Phrase.ListThemes(true).Single()["text"],link["text"]),"Rewrote shortcut");
                ui.Phrase.Delete((string)ui.Phrase.ListThemes(true).Single()["id"]!);
                ui.Plans.Delete(id,(string)updated["revision"]!);
                AssertThrows(()=>ui.Plans.Execute(id,SwitchSource.Phrase),"Missing plan fell back to all");
            });

            Check("Conditional plans route dates, weekdays and overnight windows without consuming progress", () =>
            {
                var folder=Path.Combine(root,"conditions");
                var wind=new PlanWind();
                using var ui=new Manager(folder,false,wind,programFile:System.Reflection.Assembly.GetEntryAssembly()!.Location);
                ui.Refresh();
                var a=ui.Plans.Save(new(){["name"]="A",["mode"]="round",["scope"]="all"});
                var b=ui.Plans.Save(new(){["name"]="B",["mode"]="round",["scope"]="all"});
                var c=ui.Plans.Save(new(){["name"]="C",["mode"]="cycle",["scope"]="all"});
                var special=new Dictionary<string,object?> {["target"]=a["id"],["days"]="5",["start"]="22:00",["end"]="02:00",["from"]="2026-12-18",["to"]="2026-12-25"};
                var night=new Dictionary<string,object?> {["target"]=b["id"],["days"]="1234567",["start"]="20:00",["end"]="07:00"};
                var entry=new Dictionary<string,object?> {["name"]="按时间",["mode"]="conditional",["rules"]=new[]{special,night},["fallback"]=c["id"]};
                string? At(string at) {
                    var result=ui.Plans.Preview(new(entry){["previewAt"]=at});
                    return Json.GetString(result,"targetName");
                }
                Assert(At("2026-12-18T21:59")=="B" && At("2026-12-18T22:00")=="A","Start boundary");
                Assert(At("2026-12-26T01:59")=="A" && At("2026-12-26T02:00")=="B","Friday end date across midnight");
                Assert(At("2026-12-19T22:00")=="B"&&At("2027-01-01T22:00")=="B","Week and date filters");
                Assert(At("2026-12-26T07:00")=="C","Fallback");
                entry["fallback"]="";
                Assert(At("2026-12-26T07:00")==null,"Unmatched rule widened the pool");
                special["end"]="22:00";
                AssertThrows(()=>ui.Plans.Save(entry),"Zero length time accepted");
                special["allDay"]=true;
                special["from"]=special["to"]="2026-12-18";
                Assert(At("2026-12-18T07:00")=="A" && At("2026-12-25T07:00")==null,"Single day");
                special["days"]="1234567";
                special["from"]="2000-01-01";special["to"]="2000-01-02";
                entry["rules"]=new[]{special};
                var saved=ui.Plans.Save(entry);
                var id=(string)saved["id"]!;
                AssertThrows(()=>ui.Plans.Execute(id,SwitchSource.Phrase),"No match changed theme");
                entry["fallback"]=c["id"];special["from"]=special["to"]="";
                saved=ui.Plans.Save(new(entry){["id"]=id,["revision"]=saved["revision"]});
                ui.Phrase.LinkPlan(id,"wtmwhen",(string)saved["revision"]!);
                var original=ui.Phrase.ListThemes(true).Single()["text"];
                AssertThrows(()=>ui.Plans.Delete((string)a["id"]!,(string)a["revision"]!),"Deleted target");
                AssertThrows(()=>ui.Plans.Delete((string)c["id"]!,(string)c["revision"]!),"Deleted fallback");
                AssertThrows(()=>ui.Plans.Save(new(entry){["name"]="nested",["fallback"]=id}),"Nested conditions");
                AssertThrows(()=>ui.Plans.Save(new(entry){["name"]="missing",["fallback"]="00000000"}),"Missing target");
                a["name"]="改名";ui.Plans.Save(a);
                Assert(At("2026-12-18T07:00")=="改名","Lost renamed target");
                using(var cli=new Manager(folder,true,wind,headless:true))
                {
                    Assert(cli.Plans.Execute(id,SwitchSource.Phrase)=="beta","Headless route");
                    Assert(cli.Plans.Execute((string)a["id"]!,SwitchSource.Page)=="alpha","Direct progress");
                }
                var plans=ui.Plans.List();
                Assert(Equals(plans.Single(x=>Equals(x["id"],a["id"]))["used"],2)&&Equals(plans.Single(x=>Equals(x["id"],b["id"]))["used"],0),"Independent shared progress");
                special["target"]=b["id"];
                ui.Plans.Save(new(entry){["id"]=id,["revision"]=saved["revision"]});
                Assert(Equals(ui.Phrase.ListThemes(true).Single()["text"],original),"Rewrote shortcut");
                Assert(ui.Plans.Execute(id,SwitchSource.Phrase)=="beta","Updated rule not used");
                Assert(Equals(ui.Plans.List().Single(x=>Equals(x["id"],b["id"]))["used"],1),"Wrong target updated");
            });
            Check("Quick launch uses the current executable and a verified code change", () =>
            {
                var wind=new FakeWind();
                var profile=Path.Combine(root,"launch-phrase");
                var exe=Path.Combine(root,"清风 {测试} $WTM Preview.exe");
                File.WriteAllText(exe,"Test placeholder");
                using var mgr=new Manager(profile,false,wind,programFile:exe);
                var p=mgr.Phrase;
                var rows=wind.Phrases.Rows;
                wind.Phrases.Seed("wtm","同码私人短语");
                wind.Phrases.Seed("wtm",GroupPhrase.Command("原生",["a","b"]));
                var kept=Json.Serialize(rows);
                string Id()=> (string)((List<Row>)p.LaunchPhrases()["items"]!).Single()["id"]!;
                var add=(string)p.LaunchPhrases()["add"]!;
                foreach(var code in new[]{"","wt-m","a1","wtm\"","中文",new string('z',65)})
                    AssertThrows(()=>p.ChangeLaunchPhrase(add,"add",code),"Invalid launch code accepted");
                AssertThrows(()=>p.ChangeLaunchPhrase(add,"remove",""),"Missing target accepted");
                Assert(Json.Serialize(rows)==kept,"Wrote during preview");
                p.ChangeLaunchPhrase(add,"add"," wtm ");
                var phrase=rows.Last();
                var text="$CC(\"打开 WTM\", proc.run("+GroupPhrase.Quote(exe)+", \"--open-wtm\"))";
                Assert(Equals(phrase["text"],text)&&Equals(phrase["code"],"wtm")&&phrase["enabled"] is true,"Incorrect launcher");
                AssertThrows(()=>p.ChangeLaunchPhrase(add,"add","more"),"Replayed handle");
                Assert(p.LaunchPhrases()["add"]==null&&p.ListThemes().Count==1&&p.ListThemes(true).Count==0,"Misclassified launcher");
                var summary=p.ThemeCounts();
                Assert(Equals(summary["phrases"],1)&&Equals(summary["paths"],0)&&Equals(((Row)summary["launch"]!)["code"],"wtm"),"Launch summary");
                phrase["weight"]=243L;phrase["position"]=3L;
                var before=Json.Serialize(phrase);
                var change=Id();
                wind.Phrases.FailAdd=true;
                AssertThrows(()=>p.ChangeLaunchPhrase(change,"save","qw"),"Add failure ignored");
                Assert(Json.Serialize(rows.Last())==before,"Old code retired early");
                wind.Phrases.FailAdd=false;
                p.ChangeLaunchPhrase(Id(),"save","qw");
                Assert(rows.Count==3&&Equals(rows.Last()["code"],"qw")&&Equals(rows.Last()["weight"],243L)
                    &&Equals(rows.Last()["position"],3L)&&Equals(rows.Last()["text"],text),"Move changed fields");
                Assert(Directory.GetFiles(Path.Combine(profile,"Backups","Phrases")).Any(f=>File.ReadAllText(f)==before),"Missing backup");
                rows.Last()["enabled"]=false;
                p.ChangeLaunchPhrase(Id(),"save","qw");
                Assert(rows.Last()["enabled"] is true,"Did not re-enable");
                p.ChangeLaunchPhrase(Id(),"remove","");
                Assert(Json.Serialize(rows)==kept&&!p.ThemeCounts().ContainsKey("launch"),"Removed another phrase");
            });
            Check("Quick launch protects hand-written commands, other builds and external edits", () =>
            {
                var wind=new FakeWind();
                var exe=System.Reflection.Assembly.GetEntryAssembly()!.Location;
                using var mgr=new Manager(Path.Combine(root,"launch-versions"),false,wind,programFile:exe);
                var p=mgr.Phrase;
                var rows=wind.Phrases.Rows;
                var old=GroupPhrase.Quote(Path.Combine(root,"旧 版","WTM.exe"));
                var marked="$CC(\"打开 WTM\", proc.run("+old+", \"--open-wtm\"))";
                wind.Phrases.Seed("wtm","$CC(\"打开 WTM\", proc.run("+old+"))");
                wind.Phrases.Seed("wtm",marked+" ");
                wind.Phrases.Seed("other",marked.Replace("--open-wtm","--run-plan"));
                wind.Phrases.Seed("system",marked);rows.Last()["isSystem"]=true;
                wind.Phrases.Seed("override",marked);rows.Last()["overridesSystem"]=true;
                var kept=Json.Serialize(rows);
                var add=(string)p.LaunchPhrases()["add"]!;
                AssertThrows(()=>p.ChangeLaunchPhrase(add,"add","wtm"),"Collided with hand-written command");
                wind.Phrases.Seed("old",marked);
                var foreign=rows.Last();
                Row Launch()=>((List<Row>)p.LaunchPhrases()["items"]!).Single();
                var initial=Launch();
                Assert(initial["current"] is false&&Equals(initial["code"],"old"),"Incorrect path classification");
                var id=(string)initial["id"]!;
                AssertThrows(()=>p.ChangeLaunchPhrase(id,"save","new"),"Implicitly rebound another program");
                foreign["weight"]=651L;
                AssertThrows(()=>p.ChangeLaunchPhrase(id,"rebind","old"),"Overwrote external edit");
                AssertThrows(()=>p.ChangeLaunchPhrase(id,"remove",""),"Deleted external edit");
                var extra=(string)p.LaunchPhrases()["add"]!;
                p.ChangeLaunchPhrase(extra,"add","new");
                var page=p.LaunchPhrases();
                var choices=(List<Row>)page["items"]!;
                Assert(choices.Count==2&&choices.First()["current"] is true&&Equals(foreign["text"],marked),"Redirected older version");
                p.ChangeLaunchPhrase((string)choices.First()["id"]!,"remove","");
                var stale=(string)p.LaunchPhrases()["add"]!;
                var current=marked.Replace(old,GroupPhrase.Quote(exe));
                wind.Phrases.Seed("external",current);
                AssertThrows(()=>p.ChangeLaunchPhrase(stale,"add","again"),"Concurrent addition ignored");
                rows.RemoveAt(rows.Count-1);
                p.ChangeLaunchPhrase((string)Launch()["id"]!,"rebind","old");
                Assert(Equals(foreign["text"],current)&&Equals(foreign["weight"],651L),"Explicit rebind");
                Assert(Json.Serialize(rows.Take(5).ToList())==kept,"Edited unrelated phrases");
            });
            Check("Native and plan phrases sharing a code stay separate and counts preserve edit handles", () =>
            {
                var wind=new PlanWind();
                using var mgr=new Manager(Path.Combine(root,"separate-phrases"),false,wind,programFile:System.Reflection.Assembly.GetEntryAssembly()!.Location);
                var p=mgr.Phrase;
                Assert(p.ThemeCounts().Values.All(v=>Equals(v,0)),"Wrong empty counts");
                var plan=mgr.Plans.Save(new(){["name"]="作品",["scope"]="all",["mode"]="round"});
                mgr.Plans.Save(new(){["name"]="未绑定",["scope"]="all",["mode"]="cycle"});
                wind.Phrases.Seed("wtmss",GroupPhrase.Command("原生",["a","b"],"random"));
                wind.Phrases.Seed("other","ordinary");
                wind.Phrases.Seed("system",GroupPhrase.Command("系统",["a","b"]));
                wind.Phrases.Rows.Last()["isSystem"]=true;
                foreach(var title in new[]{"一","二","三"})
                    p.LinkPlan((string)plan["id"]!,"wtmss",(string)plan["revision"]!,title);
                var native=p.ListThemes().Single();
                Assert(Equals(native["name"],"原生"),"Plan leaked into native list");
                var links=p.ListThemes(true);
                Assert(links.Count==3 && links.All(l=>Equals(l["mode"],"plan")),"Native leaked into links");
                var edit=p.PreviewEdit((string)links.First()["id"]!,"改名","wtmss","plan",[],false,75,3);
                var counts=p.ThemeCounts();
                Assert(Equals(counts["phrases"],1)&&Equals(counts["plans"],2)&&Equals(counts["paths"],0),"Counted links as plans");
                p.SaveEdit((string)edit["token"]!);
                Assert(Equals(p.ListThemes().Single()["text"],native["text"]),"Changed native sibling");
                Assert(p.ListThemes(true).Any(l=>Equals(l["name"],"改名")&&l["enabled"] is false&&Equals(l["weight"],75L)&&Equals(l["position"],3L)),"Plan properties lost");
            });
            Check("Linked plan phrases rename only the title and safely move or delete one entry", () =>
            {
                var wind=new PlanWind();
                using var mgr=new Manager(Path.Combine(root,"plan-links"),false,wind,programFile:System.Reflection.Assembly.GetEntryAssembly()!.Location);
                var plan=mgr.Plans.Save(new(){["name"]="日常",["scope"]="all",["mode"]="round"});
                string id=(string)plan["id"]!,rev=(string)plan["revision"]!;
                var p=mgr.Phrase;
                p.LinkPlan(id,"wtmss",rev,"我的作品全随机");
                p.LinkPlan(id,"wtmss",rev,"另一条");
                var source=wind.Phrases.Rows[0];
                source["enabled"]=false; source["position"]=3L; source["weight"]=900L;
                string original=((string)source["text"]!).Replace(GroupPhrase.Quote(System.Reflection.Assembly.GetEntryAssembly()!.Location),
                    GroupPhrase.Quote(@"D:\旧目录\WTM.exe"));
                source["text"]=original;
                var link=p.ListThemes(plansOnly:true).Single(r=>Equals(r["name"],"我的作品全随机"));
                var handle=(string)link["id"]!;
                Assert(Equals(link["planId"],id)&&link["outdated"] is true, "Wrong plan or path");
                AssertThrows(()=>p.PreviewEdit(handle," ","wtmss","plan",[],false,900,3),"Empty name accepted");
                var conflict=p.PreviewEdit(handle,"另一条","wtmss","plan",[],false,900,3);
                AssertThrows(()=>p.SaveEdit((string)conflict["token"]!),"Same name overwritten");
                const string name="〔我的作品全随机〕";
                var edit=p.PreviewEdit(handle,name,"wtmss","plan",[],false,900,3);
                var backup=p.SaveEdit((string)edit["token"]!);
                Assert(File.Exists(backup)&&Equals(Json.AsDict(Json.Deserialize(File.ReadAllText(backup!)))!["text"],original),"No original saved");
                Assert(Equals(source["text"],original.Replace("我的作品全随机",name)),"Renamed more than the caption");
                var renamed=p.ListThemes(true).Single(r=>Equals(r["name"],name));
                var move=p.PreviewEdit((string)renamed["id"]!,name,"newcode","plan",[],false,900,3);
                p.SaveEdit((string)move["token"]!);
                var moved=p.ListThemes(plansOnly:true).Single(r=>Equals(r["code"],"newcode"));
                Assert(Equals(moved["planId"],id)&&moved["enabled"] is false&&Equals(moved["position"],3L)&&Equals(moved["weight"],900L),"Metadata lost");
                var stale=(string)moved["id"]!;
                wind.Phrases.Rows.Last()["enabled"]=true;
                AssertThrows(()=>p.Delete(stale),"Concurrent change ignored");
                moved=p.ListThemes(plansOnly:true).Single(r=>Equals(r["code"],"newcode"));
                Assert(File.Exists(p.Delete((string)moved["id"]!))&&Equals(p.ListThemes(true).Single()["name"],"另一条"),"Wrong sibling deleted");
                Assert(Equals(mgr.Plans.List().Single()["name"],"日常"),"Plan renamed");
            });
            Check("Plan path migration only updates selected local links, preserving metadata and progress", () =>
            {
                var wind=new PlanWind();
                using var mgr=new Manager(Path.Combine(root,"paths"),false,wind,programFile:System.Reflection.Assembly.GetEntryAssembly()!.Location);
                mgr.Refresh();
                var plan=mgr.Plans.Save(new(){["name"]="轮换",["scope"]="all",["mode"]="round"});
                string id=(string)plan["id"]!,rev=(string)plan["revision"]!;
                var p=mgr.Phrase;
                p.LinkPlan(id,"wtmss",rev,"〔轮换〕$\"{一}");
                p.LinkPlan(id,"wtmss",rev,"相同编码");
                p.LinkPlan(id,"old",rev,"保留原版");
                p.LinkPlan(id,"now",rev,"本机");
                mgr.Plans.Execute(id,SwitchSource.Phrase);
                var progress=Json.Serialize(mgr.Plans.List());
                var rows=wind.Phrases.Rows;
                rows[0]["enabled"]=false;rows[0]["weight"]=754L;rows[0]["position"]=5L;
                var expected=Json.Serialize(rows.Take(4).ToList());
                var exe=GroupPhrase.Quote(System.Reflection.Assembly.GetEntryAssembly()!.Location);
                string At(int i,string path)=>((string)rows[i]["text"]!).Replace(exe,GroupPhrase.Quote(path));
                var old=Path.Combine(mgr.Profile,"旧版.exe");
                File.WriteAllText(old,"test");
                var missing=Path.Combine(mgr.Profile,"移动前 {a}$","旧版.exe");
                rows[0]["text"]=At(0,missing);rows[1]["text"]=At(1,missing);rows[2]["text"]=At(2,old);
                wind.Phrases.Seed("foreign",At(3,missing).Replace(id,id=="00000000"?"00000001":"00000000"));
                wind.Phrases.Seed("longid",At(3,missing).Replace(id,Guid.NewGuid().ToString("N")));
                wind.Phrases.Seed("override",At(3,missing));rows.Last()["overridesSystem"]=true;
                wind.Phrases.Seed("system",At(3,missing));rows.Last()["isSystem"]=true;
                wind.Phrases.Seed("native",GroupPhrase.Command("原生",["a","b"]));
                wind.Phrases.Seed("changed",At(3,missing)+" ");
                wind.Phrases.Seed("net",At(3,@"\\offline.invalid\test\WTM.exe"));
                var untouched=Json.Serialize(rows.Skip(4).ToList());
                var before=Json.Serialize(rows);
                var links=p.ListThemes(true);
                Assert(!links.Any(l=>Equals(l["code"],"longid")),"Long ID classified as plan link");
                List<string> Select(string state)=>links.Where(l=>Equals(Json.GetString(l,"pathState"),state))
                    .Select(l=>(string)l["id"]!).ToList();
                Assert((int)p.ThemeCounts()["paths"]! == 4&&Select("missing").Count==2&&Select("exists").Count==1&&Select("unknown").Count==1,"Path classification");
                Assert(Json.Serialize(rows)==before,"Detection wrote phrases");
                AssertThrows(()=>p.RepairPlanPaths([(string)links.Single(l=>Equals(l["code"],"foreign"))["id"]!]),"Foreign plan allowed");
                var selection=Select("missing");
                AssertThrows(()=>p.RepairPlanPaths([selection[0],selection[0]]),"Duplicate handle accepted");
                var result=p.RepairPlanPaths(selection);
                var backups=Directory.GetFiles((string)result["backupDir"]!,"*.json");
                Assert(Equals(result["updated"],2)&&backups.Length==2&&backups.Any(f=>Equals(Json.AsDict(Json.Deserialize(File.ReadAllText(f)))!["text"],At(0,missing))),"Missing backups");
                Assert((int)p.ThemeCounts()["paths"]! == 2&&((string)rows[2]["text"]!).Contains(GroupPhrase.Quote(old)),"Existing version redirected");
                AssertThrows(()=>p.RepairPlanPaths(selection),"Replayed batch");
                p.RepairPlanPaths(Select("exists"));
                Assert(Json.Serialize(rows.Take(4).ToList())==expected&&Json.Serialize(rows.Skip(4).ToList())==untouched,"Unexpected fields changed");
                Assert(Json.Serialize(mgr.Plans.List())==progress,"Round changed");
            });
            Check("Plan path repair rechecks originals, rejects a revived path and reports partial writes", () =>
            {
                var wind=new PlanWind();
                using var mgr=new Manager(Path.Combine(root,"path-stale"),false,wind,programFile:System.Reflection.Assembly.GetEntryAssembly()!.Location);
                var plan=mgr.Plans.Save(new(){["name"]="日常",["scope"]="all",["mode"]="cycle"});
                var p=mgr.Phrase;
                var old=Path.Combine(mgr.Profile,"移动.exe");
                var exe=GroupPhrase.Quote(System.Reflection.Assembly.GetEntryAssembly()!.Location);
                foreach(var code in new[]{"first","second"}){
                    p.LinkPlan((string)plan["id"]!,code,(string)plan["revision"]!);
                    var row=wind.Phrases.Rows.Last();
                    row["text"]=((string)row["text"]!).Replace(exe,GroupPhrase.Quote(old));
                }
                List<string> Scan()=>p.ListThemes(true).Where(r=>r.ContainsKey("pathState")).Select(r=>(string)r["id"]!).ToList();
                var ids=Scan();
                var second=wind.Phrases.Rows.Last();
                second["weight"]=999L;
                AssertThrows(()=>p.RepairPlanPaths(ids),"External edit overwritten");
                Assert((int)p.ThemeCounts()["paths"]! == 2,"Wrote before checking all rows");
                ids=Scan();
                File.WriteAllText(old,"revived");
                AssertThrows(()=>p.RepairPlanPaths(ids),"Revived path ignored");
                wind.Phrases.RejectUpdateCode="first";
                var outcome=p.RepairPlanPaths(Scan());
                Assert(Equals(outcome["updated"],1)&&((List<string>)outcome["errors"]!).Single().Contains("first")
                    &&Directory.GetFiles((string)outcome["backupDir"]!,"*.json").Length==2,"Partial result or backup missing");
                Assert(Scan().Count==1&&((string)second["text"]!).Contains(exe),"Retry scope incorrect");
                wind.Phrases.RejectUpdateCode=null;
                p.RepairPlanPaths(Scan());
                Assert((int)p.ThemeCounts()["paths"]! == 0,"Retry failed");
            });
            Check("Plan respects trial lease and headless disposal never restores another window", () =>
            {
                var dir=Path.Combine(root,"plan-lease");
                var wind=new PlanWind();
                using var ui=new Manager(dir,false,wind);
                ui.Refresh();
                var id=(string)ui.Plans.Save(new(){["name"]="日常",["scope"]="all",["mode"]="cycle"})["id"]!;
                ui.Room.Start();
                using(var cli=new Manager(dir,true,wind,headless:true))
                {
                    AssertThrows(()=>cli.Plans.Execute(id,SwitchSource.Phrase),"Switched before trial made a journal");
                    ui.Room.Operate("roomUpdate",new(){["field"]="theme",["value"]="beta"});
                    AssertThrows(()=>cli.Plans.Execute(id,SwitchSource.Extension),"Switched in trial");
                }
                Assert(Equals(wind.Config["ui.theme.name"],"beta")&&ui.GetPref(TrialRoom.JournalKey)!=null,"CLI recovered foreground trial");
                ui.Room.Close();
                Assert(ui.Plans.Execute(id,SwitchSource.Page)=="beta","Trial lease stuck");
            });

            Check("Direct targets and confirmed reverse references fail closed until repaired", () =>
            {
                var dir=Path.Combine(root,"condition-sources");
                var wind=new PlanWind();
                using var ui=new Manager(dir,false,wind);
                ui.Refresh();
                var g=new GroupFolders(ui).Create("夜间",null);
                ui.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)",g,"beta");
                ui.Db.Execute("INSERT INTO favorites VALUES(?)","alpha");
                Dictionary<string,object?> Direct(string scope,string value="") =>
                    new(){["scope"]=scope,["value"]=value,["mode"]="round"};
                var ordinary=ui.Plans.Save(new(){["name"]="普通",["scope"]="all",["mode"]="random"});
                var id=(string)ordinary["id"]!;
                var rule=new Dictionary<string,object?> {["allDay"]=true,["days"]="1234567",["target"]=Direct("group",g.ToString())};
                var input=new Dictionary<string,object?> {["name"]="按日期",["mode"]="conditional",["rules"]=new[]{rule},["fallback"]=id};
                var entry=ui.Plans.Save(input);
                var eid=(string)entry["id"]!;
                string Token(Dictionary<string,object?> p)=>p["id"]+":"+p["revision"];
                Assert(ui.Plans.List().Count==2 && Json.AsArray(ui.Plans.List().Single(p=>Equals(p["id"],id))["referencedBy"])!.Length==1,"Missing reverse link or created an extra plan");
                using(var cli=new Manager(dir,true,wind,headless:true))
                    Assert(cli.Plans.Execute(eid,SwitchSource.Phrase)=="beta","Direct group target failed");
                var saved=Json.AsDict(ui.GetPref("themePlan.v1."+eid))!;
                Assert(Equals(saved["mode"],"conditional")&&Json.AsDict(saved["rounds"])!.Count==1,"Direct progress overwrote plan");
                input["id"]=eid;input["revision"]=entry["revision"];
                var updated=ui.Plans.Save(input);
                Assert(Json.AsDict(Json.AsDict(ui.GetPref("themePlan.v1."+eid))!["rounds"])!.Count==1,"Dropped direct progress");
                AssertThrows(()=>ui.Plans.Delete(id,(string)ordinary["revision"]!,[Token(entry)]),"Stale confirmation accepted");
                var other=ui.Plans.Save(new(){["name"]="第二条",["mode"]="conditional",["rules"]=new[]{new Dictionary<string,object?> {["allDay"]=true,["days"]="1234567",["target"]=id}}});
                AssertThrows(()=>ui.Plans.Delete(id,(string)ordinary["revision"]!,[Token(updated)]),"Partial confirmation accepted");
                ui.Plans.Delete(id,(string)ordinary["revision"]!,[Token(updated),Token(other)]);
                Assert(ui.Plans.List().All(p=>p.ContainsKey("broken")&&Json.GetString(p,"broken")!.Contains("普通")),"Did not flag every reference");
                var broken=ui.Plans.List().Single(p=>Equals(p["id"],eid));
                wind.Config["ui.theme.name"]="alpha";
                AssertThrows(()=>ui.Plans.Execute(eid,SwitchSource.Phrase),"Missing fallback permitted valid primary");
                Assert(Equals(wind.Config["ui.theme.name"],"alpha"),"Broken plan switched");
                wind.Config["ui.theme.name"]="beta";
                AssertThrows(()=>ui.Phrase.LinkPlan(eid,"bad",(string)broken["revision"]!),"Broken plan linked");
                input["revision"]=broken["revision"];input["fallback"]="";
                rule["target"]=Direct("fav");
                var fixedPlan=ui.Plans.Save(input);
                Assert(!fixedPlan.ContainsKey("broken")&&ui.Plans.Execute(eid,SwitchSource.Phrase)=="alpha","Repair or favorite failed");
                rule["target"]=Direct("author","me");
                Assert(Json.AsArray(ui.Plans.Preview(input)["keys"])!.Length==2,"Author source");
                rule["target"]=Direct("series","不存在");
                var empty=ui.Plans.Preview(input);
                Assert(!empty.ContainsKey("broken")&&Json.AsArray(empty["keys"])!.Length==0,"Empty series marked invalid");
                rule["target"]=Direct("group",g.ToString());
                input["revision"]=fixedPlan["revision"];
                ui.Plans.Save(input);
                ui.Db.Execute("DELETE FROM groups WHERE id=?",g);
                Assert(ui.Plans.List().Single(p=>Equals(p["id"],eid)).ContainsKey("broken"),"Deleted group not flagged");
                AssertThrows(()=>ui.Plans.Execute(eid,SwitchSource.Page),"Deleted group executed");
            });
            Check("Empty author and series preserve progress, skip without fallback and resume on reinstall", () =>
            {
                var wind=new PlanWind();
                using var ui=new Manager(Path.Combine(root,"empty-source"),false,wind);
                ui.Refresh();
                var author=ui.Plans.Save(new(){["name"]="作者",["scope"]="author",["value"]="another",["mode"]="round"});
                var direct=new Row{["scope"]="series",["value"]="春",["mode"]="round"};
                var route=ui.Plans.Save(new(){["name"]="按时段",["mode"]="conditional",["rules"]=new[]{
                    new Row{["start"]="07:00",["end"]="08:00",["target"]=author["id"]},
                    new Row{["start"]="08:00",["end"]="09:00",["target"]=direct}},
                    ["fallback"]=new Row{["scope"]="all",["mode"]="cycle"}});
                var id=(string)route["id"]!;
                var at=new DateTimeOffset(2030,1,7,7,0,0,TimeSpan.Zero);
                string State()=>Json.Serialize(new[]{ui.Plans.Load(id),ui.Plans.Load((string)author["id"]!)});
                string Run(int h)=>ui.Plans.ExecuteAt(id,SwitchSource.Phrase,at.AddHours(h));
                var before=State();
                foreach(int h in new[]{0,1})
                {
                    AssertThrows(()=>Run(h),"Used fallback in an empty matching window");
                    var log=Activity(ui)[0];
                    Assert(Equals(log["status"],"skipped")&&Equals(log["number"],(long)(h+1))&&
                        ((string)log["reason"]!).Contains("保持原主题")&&before==State(),"Empty trigger changed progress or reason");
                }
                Assert(Equals(wind.Config["ui.theme.name"],"alpha")&&Run(2)=="beta","Empty filters blocked a valid time");
                wind.ExtraSeries=true;
                Assert(Run(0)=="spring","Referenced empty filter did not recover");
                wind.Config["ui.theme.name"]="alpha";
                Assert(Run(1)=="spring","Direct empty filter did not recover");
                wind.ExtraSeries=false;
                wind.Config["ui.theme.name"]="beta";
                before=State();
                AssertThrows(()=>Run(1),"Removed member ran");
                Assert(State()==before&&!ui.Plans.Preview(route).ContainsKey("broken"),"Removal erased progress");
            });
            Check("Round boundaries reflect available alternatives, shared targets and successful draws only", () =>
            {
                var wind=new PlanWind();
                using var ui=new Manager(Path.Combine(root,"round-edge"),false,wind);
                ui.Refresh();
                var basic=ui.Plans.Save(new(){["name"]="两款",["scope"]="all",["mode"]="round"});
                var id=(string)basic["id"]!;
                var rule=new Row{["target"]=id,["allDay"]=true};
                var entry=ui.Plans.Save(new(){["name"]="引用",["mode"]="conditional",["rules"]=new[]{rule}});
                Row Probe(Row p,int samples=0)=>ui.Plans.Preview(new(p){["drawCount"]=samples});
                Assert(ui.Plans.Execute(id,SwitchSource.Page)=="beta" && Equals(Probe(basic)["newRound"],false),"Too early");
                wind.Config["ui.theme.name"]="alpha";
                Assert(Equals(Probe(entry,-1)["newRound"],true)&&Equals(Probe(entry)["used"],1),"Only current unseen");
                wind.Config["ui.theme.name"]="beta";
                Assert(ui.Plans.Execute(id,SwitchSource.Page)=="alpha","Unseen alternative missed");
                var before=Json.Serialize(ui.Plans.Load(id));
                var r=Probe(basic,10);
                Assert(Equals(r["newRound"],true)&&Equals(r["used"],2)&&Equals(Json.AsArray(r["sequence"])![0],"beta"),"Round rollover disagrees with next draw");
                wind.NewTheme=true;
                Assert(Equals(Probe(basic)["newRound"],false),"Newly installed member ignored");
                wind.NewTheme=false;
                wind.Fail=true;
                AssertThrows(()=>ui.Plans.Execute(id,SwitchSource.Page),"Expected write failure");
                Assert(before==Json.Serialize(ui.Plans.Load(id)),"Preview or failed switch reset a round");
                wind.Fail=false;
                Assert(ui.Plans.Execute(id,SwitchSource.Page)=="beta"&&Equals(Probe(basic)["used"],1),"Wrong reset");
                var direct=ui.Plans.Save(new(){["name"]="直接",["mode"]="conditional",["rules"]=new[]{
                    new Row{["allDay"]=true,["target"]=new Row{["scope"]="all",["mode"]="round"}}}});
                string did=(string)direct["id"]!;
                ui.Plans.Execute(did,SwitchSource.Page);ui.Plans.Execute(did,SwitchSource.Phrase);
                Assert(Equals(Probe(direct)["used"],2)&&Equals(Probe(direct)["newRound"],true),"Direct boundary");
                ui.Db.Execute("INSERT INTO favorites VALUES(?)","beta");
                var only=ui.Plans.Save(new(){["name"]="仅当前",["scope"]="fav",["mode"]="round"});
                wind.Config["ui.theme.name"]="alpha";
                ui.Plans.Execute((string)only["id"]!,SwitchSource.Page);
                Assert(Equals(Probe(only)["newRound"],false),"No legal next draw");
            });
            Check("Fallback daily period advances at the next trigger after midnight", () =>
            {
                using var ui=new Manager(Path.Combine(root,"fallback-midnight"),false,new PlanWind());
                ui.Refresh();
                var target=new Row{["scope"]="all",["mode"]="cycle"};
                var p=ui.Plans.Save(new(){["name"]="备用",["mode"]="conditional",
                    ["rules"]=new[]{new Row{["start"]="08:00",["end"]="09:00",["target"]=target}},
                    ["fallback"]=target,["fallbackPeriod"]=new Row{["unit"]="day"}});
                var id=(string)p["id"]!;
                var at=new DateTimeOffset(2028,12,31,23,59,0,TimeSpan.Zero);
                string first=ui.Plans.ExecuteAt(id,SwitchSource.Phrase,at);
                var view=ui.Plans.Preview(new(p){["previewAt"]="2029-01-01T00:00"});
                Assert(!view.ContainsKey("startDay")&&view["held"]==null&&Activity(ui).Length==1,"Fallback treated as overnight");
                Assert(ui.Plans.ExecuteAt(id,SwitchSource.Phrase,at.AddMinutes(1))!=first,"Missed midnight boundary");
            });
            Check("Plan coverage sweeps actual date boundaries, overnight overlaps, gaps and combined shadow", () =>
            {
                Row Span(string start,string end,string days="1234567",string date="") =>
                    new(){["start"]=start,["end"]=end,["days"]=days,["from"]=date,["to"]=date};
                var mon=new DateTime(2030,1,7);
                Row Map(params Row[] rules)=>ThemePlans.Coverage(new Row{["rules"]=rules,["fallback"]="12345678"},mon,mon);
                var night=Span("22:00","06:00","7","2030-01-06");
                var map=Map(night,Span("05:30","08:00","1"));
                Assert((int)map["free"]! == 7*1440-480 && (int)map["overlap"]! == 30,"Spill or overlap duration");
                Assert(Json.Serialize(map["notices"]).Contains("部分")&&!Json.Serialize(map["notices"]).Contains("过期"),"Night incorrectly expired");
                var notices=Json.Serialize(Map(Span("00:00","12:00"),Span("12:00","00:00"),Span("",""),Span("","","3","2031-01-06"))["notices"]);
                Assert(notices.Contains("完全被条件 1、2")&&notices.Contains("备用目标")&&notices.Contains("没有所选星期"),"Missed joint shadow or impossible weekday");
                notices=Json.Serialize(Map(Span("","","1","2030-01-07"),Span("","","1"),Span("","","3","2029-01-03"))["notices"]);
                Assert(notices.Contains("部分")&&!notices.Contains("完全")&&notices.Contains("过期"),"Mistook one week for all dates");
            });
            Check("Plan overnight periods retain the starting day across Monday, month and year", () =>
            {
                var wind=new PlanWind{NewTheme=true};
                using var ui=new Manager(Path.Combine(root,"plan-overnight"),false,wind);
                ui.Refresh();
                foreach(string unit in new[]{"day","week","month","custom"})
                {
                    var target=new Row{["scope"]="all",["mode"]=unit=="day"?"round":"cycle"};
                    var period=new Row{["unit"]=unit,["days"]=3,["anchor"]="2029-01-01"};
                    var rule=new Row{["start"]="22:00",["end"]="06:00",["target"]=target,["period"]=period};
                    var p=ui.Plans.Save(new(){["name"]=unit,["mode"]="conditional",["rules"]=new[]{rule}});
                    var id=(string)p["id"]!;
                    var at=new DateTimeOffset(2028,12,31,23,0,0,TimeSpan.Zero);
                    var first=ui.Plans.ExecuteAt(id,SwitchSource.Phrase,at);
                    string State()=>Json.Serialize(ui.Plans.Load(id));
                    var before=State();
                    var preview=ui.Plans.Preview(new(p){["previewAt"]="2029-01-01T04:00",["drawCount"]=10});
                    Assert(Equals(preview["held"],first)&&Equals(preview["startDay"],"2028-12-31"),unit+" preview drift");
                    if(unit=="day") Assert(Equals(Json.AsArray(preview["sequence"])![0],first),"First sample missed hold");
                    Assert(ui.Plans.ExecuteAt(id,SwitchSource.Page,at.AddHours(5))==first&&State()==before,unit+" midnight draw");
                    Assert(Equals(Activity(ui)[0]["status"],"kept"),"Hold not recorded");
                    AssertThrows(()=>ui.Plans.ExecuteAt(id,SwitchSource.Page,at.AddHours(7)),"Exclusive end");
                    Assert(Equals(Activity(ui)[0]["status"],"skipped"),"Missing gap log");
                    Assert(ui.Plans.ExecuteAt(id,SwitchSource.Page,at.AddDays(1))!=first,unit+" period did not advance");
                }
            });
            Check("Plan preview resyncs installed, current and headless progress without changing trial or history", () =>
            {
                var dir=Path.Combine(root,"live-preview");
                var wind=new PlanWind();
                using var ui=new Manager(dir,false,wind);
                ui.Refresh();
                var plan=ui.Plans.Save(new(){["name"]="轮换",["scope"]="all",["mode"]="round"});
                var id=(string)plan["id"]!;
                using(var cli=new Manager(dir,true,wind,headless:true))
                    cli.Plans.Execute(id,SwitchSource.Phrase);
                wind.NewTheme=true;
                ui.PutPref(TrialRoom.JournalKey,new Row{["test"]=true});
                var preview=ui.Plans.Preview(new(plan){["drawCount"]=0});
                Assert((int)preview["used"]! == 1&&Json.AsArray(preview["keys"])!.Length==3,"Stale candidates");
                var current=Json.AsArray(preview["chances"])!.Cast<Row>().Single(r=>Equals(r["reason"],"当前主题"));
                Assert(Equals(current["key"],"beta")&&ui.Current=="alpha"&&ui.GetPref(TrialRoom.JournalKey)!=null,"Stale current or trial recovery");
                Assert(Activity(ui).Length==1&&Equals(Activity(ui)[0]["source"],"Phrase"),"Preview logged a switch");
                ui.PutPref(TrialRoom.JournalKey,null);
                var saved=Json.Serialize(ui.Plans.Load(id));
                wind.Fail=true;
                AssertThrows(()=>ui.Plans.Execute(id,SwitchSource.Page),"Expected rejection");
                Assert(Json.Serialize(ui.Plans.Load(id))==saved&&Equals(Activity(ui)[0]["reason"],"模拟切换失败"),"Lost failure reason or changed progress");
                for(int i=0;i<101;i++) AssertThrows(()=>ui.Plans.Execute("ffffffff",SwitchSource.Phrase),"Missing plan");
                Assert(Activity(ui).Length==100&&Activity(ui).All(r=>Equals(r["status"],"failed")),"Activity length");
            });
            Check("Phrase failures notify once per cause for five minutes, independently of activity retention", () =>
            {
                string dir=Path.Combine(root,"plan-notice");
                var wind=new PlanWind{Fail=true};
                using var ui=new Manager(dir,false,wind);
                var plan=ui.Plans.Save(new(){["name"]="私人名称",["mode"]="round",["scope"]="all"});
                string id=(string)plan["id"]!;
                var at=new DateTimeOffset(2032,1,1,12,0,0,TimeSpan.Zero);
                var notices=new List<string>();
                void Fail(string target,int seconds=0,SwitchSource source=SwitchSource.Phrase)
                {
                    using var cli=new Manager(dir,true,wind,headless:true);
                    AssertThrows(()=>cli.Plans.ExecuteAt(target,source,at.AddSeconds(seconds),notices.Add),"Failure became a success");
                }
                Assert(ui.Plans.NoticesEnabled,"Default disabled");
                Fail(id,0,SwitchSource.Page);
                Fail(id,0,SwitchSource.Extension);
                Assert(notices.Count==0,"Foreground or automation displayed a notice");
                Fail(id);Fail(id,299);
                Assert(notices.Count==1&&notices[0].Contains("执行记录")&&!notices[0].Contains("私人名称"),"Unbounded or sensitive message");
                Fail("12345678",299);Fail("11223344",299);
                Assert(notices.Count==2&&notices.Last().Contains("关联短语"),"Did not distinguish a missing plan");
                Fail(id,300);
                Assert(notices.Count==3&&Activity(ui).Length==7,"Wrong cooldown or dropped logs");
                ui.Request("settings",new(){["quantity"]=5L,["creator"]=false,["planNotices"]=false});
                Fail(id,601);
                Assert(notices.Count==3&&Equals(ui.Settings()["planNotices"],false)&&Equals(Activity(ui)[0]["status"],"failed"),"Disabled notices hid failures");
                ui.Request("settings",new(){["quantity"]=5L,["creator"]=false,["planNotices"]=true});
                Fail(id,602);
                Assert(notices.Count==4,"Re-enabled notice suppressed");
                wind.Fail=false;
                Assert(ui.Plans.ExecutePhrase(id,notices.Add)=="beta"&&notices.Count==4,"Successful switch notified");
            });
            Check("Skipped phrases remain silent, unfinished trial recovery still explains the failure", () =>
            {
                var wind=new PlanWind();
                using var ui=new Manager(Path.Combine(root,"silent-skip"),false,wind);
                var notices=new List<string>();
                var saved=ui.Plans.Save(new(){["name"]="空",["scope"]="fav",["mode"]="round"});
                var id=(string)saved["id"]!;
                void Skip()=>AssertThrows(()=>ui.Plans.ExecutePhrase(id,notices.Add),"Unexpected switch");
                Skip();
                ui.Db.Execute("INSERT INTO favorites VALUES(?)","alpha");
                Skip();
                using(var lease=SwitchGate.StartTrial())Skip();
                var gap=ui.Plans.Save(new(){["name"]="未命中",["mode"]="conditional",["rules"]=new[]{
                    new Row{["start"]="10:00",["end"]="11:00",["target"]=id}}});
                AssertThrows(()=>ui.Plans.ExecuteAt((string)gap["id"]!,SwitchSource.Phrase,new DateTimeOffset(2030,1,1,12,0,0,TimeSpan.Zero),notices.Add),"Missed window");
                Assert(notices.Count==0&&Activity(ui).Length==4&&Activity(ui).All(r=>Equals(r["status"],"skipped")),"Skip reported as failure");
                var kept=Json.AsDict(ui.Request("executePlan",new(){["id"]=id}));
                Assert(kept!=null&&kept.ContainsKey("skipped")&&Equals(Activity(ui)[0]["status"],"skipped"),"Skipped manual action treated as an error");
                ui.PutPref(TrialRoom.JournalKey,new Row{["test"]=true});
                Skip();Skip();
                Assert(notices.Count==1&&notices[0].Contains("恢复")&&ui.GetPref(TrialRoom.JournalKey)!=null,"Unrestored trial not distinguished");
                ui.PutPref(TrialRoom.JournalKey,null);
            });
            Check("Activity settings preserve prior history, paginate across concurrent writes and reject unsafe limits", () =>
            {
                string dir=Path.Combine(root,"activity-pages");
                using var ui=new Manager(dir,false,new PlanWind());
                var p=ui.Plans;
                Row Sample(int i)=>new(){["id"]=i%2==0?"10000000":"20000000",["name"]="测试"+i,["status"]=i%3==0?"failed":"switched"};
                ui.PutPref("planActivity.v1",Enumerable.Range(0,30).Reverse().Select(Sample).ToArray());
                Assert((long)p.ActivityStorage()["count"]! == 30&&ui.Db.QueryOne("SELECT 1 FROM sqlite_master WHERE name='plan_activity'")==null,"Read mutated storage");
                Assert(Json.GetLong(p.ActivityPolicy(),"limit")==100,"Wrong default");
                void Save(Row policy)=>ui.Request("settings",new(){["creator"]=false,["quantity"]=5,["activityPolicy"]=policy});
                Save(new(){["mode"]="forever"});
                ui.Db.RunInTransaction(()=>{for(int i=30;i<123;i++)p.AppendActivity(Sample(i));});
                var page=p.ActivityPage(new());
                Assert(Equals(Activity(ui)[0]["name"],"测试122")&&Json.GetLong(page,"next")==-6,"Old/new page boundary");
                using(var other=new Manager(dir,true,new PlanWind(),headless:true))
                {
                    Assert(Equals(other.Plans.ActivityPolicy()["mode"],"forever"),"Policy did not persist");
                    other.Db.RunInTransaction(()=>other.Plans.AppendActivity(Sample(123)),immediate:true);
                }
                var remaining=(Row[])p.ActivityPage(new(){["before"]=page["next"]})["items"]!;
                Assert(remaining.Length==23&&Equals(remaining[0]["name"],"测试22"),"Pagination drifted");
                Assert(((Row[])p.ActivityPage(new(){["filter"]="local",["id"]="10000000"})["items"]!).Length==62,"Plan filter");
                Assert(((Row[])p.ActivityPage(new(){["filter"]="failed"})["items"]!).Length==42,"Failure filter");
                AssertThrows(()=>Save(new(){["mode"]="count",["limit"]=1}),"Unconfirmed trim");
                foreach(var bad in new object[]{0,-1,1.2,"5",long.MaxValue})
                    AssertThrows(()=>Save(new(){["mode"]="size",["limit"]=bad,["confirmed"]=true}),"Bad size");
                AssertThrows(()=>Save(new(){["mode"]="wrong"}),"Invalid mode");
                Assert((long)p.ActivityStorage()["count"]! == 124&&Equals(p.ActivityPolicy()["mode"],"forever"),"Rejected setting changed history");
                Save(new(){["mode"]="count",["limit"]=101,["confirmed"]=true});
                Assert((long)p.ActivityStorage()["count"]! == 101&&Equals(((Row[])p.ActivityPage(new(){["before"]=p.ActivityPage(new())["next"]})["items"]!)[0]["name"],"测试23"),"Lost old tail");
                Save(new(){["mode"]="count",["limit"]=3,["confirmed"]=true});
                ui.Db.RunInTransaction(()=>p.AppendActivity(Sample(124)));
                Assert(Activity(ui).Length==3&&Equals(Activity(ui)[2]["name"],"测试122"),"Count retention");
                Assert((long)p.ActivityStorage()["bytes"]! == Activity(ui).Sum(r=>Encoding.UTF8.GetByteCount(Json.Serialize(r))),"Wrong byte count");
            });
            Check("Activity storage counts actual records and keeps the newest rows across sequence gaps", () =>
            {
                using var ui=new Manager(Path.Combine(root,"activity-gaps"),false,new PlanWind());
                var plans=ui.Plans;
                for(int i=1;i<=5;i++)plans.AppendActivity(new(){["id"]="10000000",["status"]="ok",["name"]="记录"+i});
                ui.Db.Exec("DELETE FROM plan_activity WHERE seq=2; UPDATE plan_activity SET seq=50 WHERE seq=5");
                var usage=plans.ActivityStorage();
                Assert(Json.GetLong(usage,"count")==4&&Json.GetLong(usage,"bytes")==Activity(ui).Sum(r=>Encoding.UTF8.GetByteCount(Json.Serialize(r))),"Gaps counted as records");
                ui.Db.RunInTransaction(()=>plans.ConfigureActivity(new(){["mode"]="count",["limit"]=3,["confirmed"]=true}));
                Assert(Activity(ui).Select(r=>r["name"]).SequenceEqual(new[]{"记录5","记录4","记录3"}),"Gap caused excess deletion");
                ui.Db.Exec("DELETE FROM plan_activity");
                ui.Db.RunInTransaction(()=>{
                    plans.ConfigureActivity(new(){["mode"]="forever"});
                    for(int i=1;i<=5;i++)plans.AppendActivity(new(){["id"]="10000000",["status"]="ok",["name"]="大记录"+i,["reason"]=new string('a',300000)});
                    ui.Db.Exec("DELETE FROM plan_activity WHERE seq=3");
                    plans.ConfigureActivity(new(){["mode"]="size",["limit"]=1,["confirmed"]=true});
                });
                Assert(Activity(ui).Select(r=>r["name"]).SequenceEqual(new[]{"大记录5","大记录4","大记录2"}),"A byte gap counted against the limit");
            });
            Check("Activity capacity keeps the newest complete UTF-8 records after count and permanent policies", () =>
            {
                using var ui=new Manager(Path.Combine(root,"activity-capacity"),false,new PlanWind());
                var p=ui.Plans;
                void Set(string mode)=>ui.Db.RunInTransaction(()=>p.ConfigureActivity(new(){["mode"]=mode,["limit"]=1,["confirmed"]=true}));
                var sizes=new Queue<int>();
                int total=0;
                void Add(int i)
                {
                    Row row=new(){["id"]="abcde012",["status"]="failed",["name"]="记录"+i,["reason"]=new string('题',100+i%120)};
                    p.AppendActivity(row);
                    int bytes=Encoding.UTF8.GetByteCount(Json.Serialize(row));
                    sizes.Enqueue(bytes);total+=bytes;
                    while(total>1048576) total-=sizes.Dequeue();
                }
                Set("forever");
                ui.Db.RunInTransaction(()=>{for(int i=0;i<2500;i++)Add(i);});
                Assert((long)p.ActivityStorage()["bytes"]!>1048576,"Permanent limit");
                Set("size");
                Assert((long)p.ActivityStorage()["count"]! == sizes.Count,"Did not trim on save");
                ui.Db.RunInTransaction(()=>{for(int i=2500;i<2650;i++)Add(i);});
                var usage=p.ActivityStorage();
                Assert((long)usage["count"]! == sizes.Count&&(long)usage["bytes"]! == total,"Wrong byte trim");
                Assert(Equals(Activity(ui)[0]["name"],"记录2649"),"Newest lost");
                Set("count");Set("forever");
                ui.Db.RunInTransaction(()=>Add(2650));
                Assert((long)p.ActivityStorage()["count"]! == 2,"Wrong policy after reopening limit");
            });
            Check("Plan group deletion checks inbound references and stale confirmation before promoting children", () =>
            {
                using var ui=new Manager(Path.Combine(root,"group-protection"),false,new PlanWind());
                ui.Refresh();
                var parent=new GroupFolders(ui).Create("父",null);
                var gid=new GroupFolders(ui).Create("中",parent);
                var child=new GroupFolders(ui).Create("子",gid);
                Row Direct(long g)=>new(){["name"]="集合"+g,["mode"]="round",["scope"]="group",["value"]=g.ToString(),["recursive"]=true};
                var basic=ui.Plans.Save(Direct(gid));
                ui.Plans.Save(Direct(parent));
                ui.Plans.Save(Direct(child));
                var rule=new Row{["target"]=basic["id"],["allDay"]=true};
                var route=ui.Plans.Save(new(){["name"]="引用",["mode"]="conditional",["rules"]=new[]{rule},["fallback"]=Direct(gid)});
                string[] Tokens()=>ui.Plans.GroupImpact(gid).Select(r=>(string)r["token"]!).ToArray();
                var stale=Tokens();
                Assert(stale.Length==3&&ui.Plans.GroupImpact(gid).Count(r=>Equals(r["broken"],true))==2,"Deletion scope");
                AssertThrows(()=>ui.Request("remove",new(){["gid"]=gid}),"Missing confirmation");
                ui.Plans.Save(new(route){["name"]="更新"});
                AssertThrows(()=>ui.Request("remove",new(){["gid"]=gid,["confirmed"]=stale}),"Stale confirmation");
                ui.Request("remove",new(){["gid"]=gid,["confirmed"]=Tokens()});
                Assert(ui.Plans.List().Count(p=>p.ContainsKey("broken"))==2&&new GroupFolders(ui).Require(child).Parent==parent,"Missing broken markers or promotion");
                AssertThrows(()=>ui.Plans.Execute((string)route["id"]!,SwitchSource.Phrase),"Broken dependency executed");
                AssertThrows(()=>ui.Plans.CheckBindings(basic),"Broken ordinary plan accepts a new link");
            });
            Check("Plan filtering and missing group never widen the pool", () =>
            {
                var dir=Path.Combine(root,"plan-scope");
                var wind=new PlanWind{NewTheme=true};
                using var ui=new Manager(dir,false,wind);
                ui.Refresh();
                var g=new GroupFolders(ui).Create("父组",null);
                var child=new GroupFolders(ui).Create("子组",g);
                ui.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)",child,"beta");
                var save=ui.Plans.Save(new(){["name"]="目录",["scope"]="group",["value"]=g.ToString(),["recursive"]=true,["mode"]="round"});
                Assert(Json.AsArray(save["keys"])!.SequenceEqual(new[]{"beta"}),"Wrong group");
                ui.Db.Execute("DELETE FROM groups WHERE id=?",g);
                AssertThrows(()=>ui.Plans.Execute((string)save["id"]!,SwitchSource.Page),"Missing group widened pool");
                var only=ui.Plans.Save(new(){["name"]="作者",["scope"]="author",["value"]="me",["mode"]="cycle",["tags"]=new[]{"夜间"}});
                Assert(ui.Plans.Execute((string)only["id"]!,SwitchSource.Page)=="yyy","Tag intersection");
                wind.NewTheme=false;
                AssertThrows(()=>ui.Plans.Execute((string)only["id"]!,SwitchSource.Phrase),"Removed member switched");
            });

            Check("Automatic entry retries transient skips on fresh input without a clock retry or stale switch", () =>
            {
                using var ui=new Manager(Path.Combine(root,"deferred-entry"),false,new PlanWind());
                var p=ui.Plans.Save(new(){["name"]="夜间",["scope"]="all",["mode"]="cycle"});
                var id=(string)p["id"]!;
                var noon=TimeSpan.FromHours(12);
                var night=TimeSpan.FromHours(22);
                var clock=new DateTimeOffset(2026,12,18,22,0,0,TimeSpan.FromHours(8));
                int calls=0;
                var rules=new AutomaticSwitches([new("night",id,null,1320,360,0,true)],plan=>{
                    calls++; ui.Plans.ExecuteAt(plan,SwitchSource.Extension,clock);
                });
                rules.Accept(1,"py",noon,0);
                ui.PutPref("lastManualSwitch",clock.ToUnixTimeMilliseconds());
                Assert(rules.Accept(2,"py",night,1)==null&&calls==1,"Cooldown was not a neutral skip");
                clock=clock.AddSeconds(6);
                Assert(rules.Accept(3,"py",night,0)==null&&calls==1,"Replayed on a clock tick");
                Assert(rules.Accept(3,"py",night,1)==null&&calls==1,"Replayed an old sequence");
                Assert(rules.Accept(4,"py",night,1)==id&&calls==2,"Entry disappeared after cooldown");
                Assert(rules.Accept(5,"py",night,1)==null&&calls==2,"Entry repeated after success");
                rules.Accept(6,"py",noon,0);
                using(SwitchGate.StartTrial())Assert(rules.Accept(7,"py",night,1)==null&&calls==3,"Trial escaped");
                Assert(rules.Accept(8,"py",noon,5)==null&&calls==3,"Stale request survived a rule change");
                Assert(rules.Accept(9,"py",night,0)==id&&calls==4,"Fresh transition suppressed");
            });
            Check("Busy switch gate defers entry and a normal empty scope does not retry at every input", () =>
            {
                const string plan="1234abcd";
                var noon=TimeSpan.FromHours(12);
                var night=TimeSpan.FromHours(22);
                int attempts=0;
                var rules=new AutomaticSwitches([new("n",plan,null,1320,360,0,true)],_=>{
                    attempts++;SwitchGate.Enter(()=>true);
                });
                rules.Accept(1,"py",noon,0);
                using var entered=new System.Threading.ManualResetEventSlim();
                using var release=new System.Threading.ManualResetEventSlim();
                var holder=System.Threading.Tasks.Task.Run(()=>SwitchGate.Enter(()=>{
                    entered.Set();return release.Wait(TimeSpan.FromSeconds(10));
                }));
                try
                {
                    Assert(entered.Wait(TimeSpan.FromSeconds(5)),"Test mutex was not acquired");
                    Assert(rules.Accept(2,"py",night,0)==null&&attempts==1,"Busy gate escaped to adapter");
                    Assert(rules.Accept(3,"py",night,1)==null&&attempts==2,"Still busy entry was lost");
                }
                finally {release.Set();holder.GetAwaiter().GetResult();}
                Assert(rules.Accept(4,"py",night,0)==null&&attempts==2,"Clock retried the blocked entry");
                Assert(rules.Accept(5,"py",night,1)==plan&&attempts==3,"Rule did not recover after unlock");
                using var ui=new Manager(Path.Combine(root,"no-op-entry"),false,new PlanWind());
                string empty=(string)ui.Plans.Save(new(){["name"]="空",["scope"]="fav",["mode"]="round"})["id"]!;
                var skip=new AutomaticSwitches([new("n",empty,null,1320,360,0,true)],id=>ui.Plans.Execute(id,SwitchSource.Extension));
                skip.Accept(1,"py",noon,0);
                Assert(skip.Accept(2,"py",night,0)==null&&skip.Accept(3,"py",night,1)==null&&Activity(ui).Length==1,
                    "Completed skip retried on every input");
                var counted=new AutomaticSwitches([new("count",empty,null,null,null,10,false)],id=>ui.Plans.Execute(id,SwitchSource.Extension));
                counted.Accept(1,"py",noon,13);
                counted.Accept(2,"py",noon,6);
                Assert(counted.Count("count")==9&&Activity(ui).Length==2,"Empty scope retried before next threshold");
                counted.Accept(3,"py",noon,1);
                Assert(counted.Count("count")==0&&Activity(ui).Length==3,"Missed next threshold after an empty scope");
            });
            Check("An entry starts a new character interval and a failed transition retains the previous credit", () =>
            {
                const string plan="1234abcd";
                var noon=TimeSpan.FromHours(12);
                var night=TimeSpan.FromHours(22);
                bool fail=true;
                int calls=0;
                var rules=new AutomaticSwitches([new("n",plan,null,1320,360,1000,true)],_=>{
                    calls++;if(fail)throw new InvalidOperationException("offline");
                });
                rules.Accept(1,"py",night,950);
                rules.Accept(2,"py",noon,0);
                AssertThrows(()=>rules.Accept(3,"py",night,0),"Execution failure hidden");
                Assert(rules.Count("n")==950&&rules.Accept(4,"py",night,0)==null&&calls==1,"Lost credit or replayed on timer");
                fail=false;
                Assert(rules.Accept(5,"py",night,1)==plan&&rules.Count("n")==0,"Lost entry or retained old progress");
                Assert(rules.Accept(6,"py",night,50)==null&&calls==2,"Entry caused an early second switch");
                Assert(rules.Accept(7,"py",night,2025)==plan&&rules.Count("n")==75,"Ordinary threshold lost remainder");
                rules.Accept(8,"py",noon,0);
                Assert(rules.Accept(9,"py",night,0)==plan&&rules.Count("n")==0,"Successful entry kept previous period");
            });
            Check("Automatic switches combine schema, local overnight windows and character counts", () =>
            {
                const string a="1234abcd", b="0abc1234", c="00112233";
                var rules=new AutomaticSwitches(new SwitchRule[]{
                    new("default",a,null,null,null,5,false),
                    new("night",b,null,1320,360,0,true),
                    new("wubi",c,"wubi86",1320,360,10,true)
                },_=>{});
                var night=TimeSpan.FromHours(22);
                Assert(rules.Accept(1,"py",night,0)==null,"Startup caused switch");
                Assert(rules.Accept(2,"wubi86",night,23)==c&&rules.Count("wubi")==3,"Threshold and mode double-fired");
                Assert(rules.Accept(2,"wubi86",night,10)==null&&rules.Count("wubi")==3,"Duplicate counted");
                Assert(rules.Accept(3,"wubi86",TimeSpan.Zero,7)==c,"Cross-midnight counter");
                Assert(rules.Accept(4,"py",TimeSpan.FromHours(1),0)==b,"Wrong precedence");
                Assert(rules.Accept(5,"py",TimeSpan.FromHours(6),5,true)==null&&rules.Count("default")==0,"Trial pause failed");
                Assert(rules.Accept(6,"py",TimeSpan.FromHours(6),5)==a,"Exclusive end");
                Assert(rules.Accept(7,"py",night,0,true)==null && rules.Accept(8,"py",night,0)==b,"Paused entry swallowed");
                bool busy=true;
                var counted=new AutomaticSwitches([new("x",a,null,null,null,10,false)],_=>{
                    if(busy) throw new InvalidOperationException("busy");
                });
                AssertThrows(()=>counted.Accept(1,"py",night,23),"Suppressed failure");
                Assert(counted.Count("x")==23 && counted.Accept(2,"py",night,0)==null,"Failed request consumed or retried");
                busy=false;
                Assert(counted.Accept(3,"py",night,1)==a && counted.Count("x")==4,"Wrong retained count");
            });
            Check("Main menu ignores the retired recent entry and preserves custom order", () =>
            {
                using var mgr = new Manager(Path.Combine(root, "nav-phrases"), false, new FakeWind());
                string[] oldOrder = ["fav", "recent", "all", "shelf", "mine", "local", "allPhotos", "openRoom"];
                mgr.PutPref("nav.main", oldOrder);
                var current = Json.AsArray(mgr.Settings()["mainOrder"])!.Cast<string>();
                Assert(current.SequenceEqual(oldOrder.Where(k => k != "recent").Concat(["themePhrases","themePlans"])), "Changed the old order");
                Assert(Json.AsArray(mgr.GetPref("nav.main"))!.Cast<string>().SequenceEqual(oldOrder), "Read rewrote saved settings");
            });

            Check("GroupPhrase recursive subfolder include, dedupe & branch-change guard", () =>
            {
                var prof = Path.Combine(root, "prof-phrase-rec");
                var wind = new FakeWind();
                using var mgr = new Manager(prof, false, wind);
                mgr.Refresh();
                long parent = 0, child = 0;
                mgr.Db.RunInTransaction(() =>
                {
                    parent = new GroupFolders(mgr).Create("父组", null);
                    child = new GroupFolders(mgr).Create("子组", parent);
                    mgr.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)", parent, "alpha");
                    mgr.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)", child, "beta");
                    mgr.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)", child, "alpha"); // duplicate across folders
                });

                // Non-recursive rejects beta
                AssertThrows(() => mgr.Phrase.Prepare(parent, ["alpha", "beta"], "父组", "wtm", 1000, 0, "current", recursive: false),
                    "Non-recursive prepare must reject child-only member");

                // Recursive accepts deduplicated alpha + beta
                var plan = mgr.Phrase.Prepare(parent, ["alpha", "beta"], "父组", "wtm", 1000, 0, "current", recursive: true);
                Assert(plan["action"]!.ToString() == "add", "Expected add action");

                // Changing hierarchy invalidates prepared token on commit
                mgr.Db.RunInTransaction(() => new GroupFolders(mgr).Move(child, null));
                AssertThrows(() => mgr.Phrase.Commit(plan["token"]!.ToString()!, false),
                    "Commit must fail when folder hierarchy changed");
            });

            Check("Group member stable insertion order (25 members)", () =>
            {
                var prof = Path.Combine(root, "prof-stable");
                using var mgr = new Manager(prof, false, new FakeWind());
                long gid = 0;
                var expected = Enumerable.Range(1, 25).Select(i => $"theme-{i:D2}").ToList();
                mgr.Db.RunInTransaction(() =>
                {
                    gid = new GroupFolders(mgr).Create("顺序测试", null);
                    foreach (var k in expected)
                        mgr.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)", gid, k);
                });
                var snap = mgr.Snapshot();
                var groups = (List<Dictionary<string, object?>>)snap["groups"]!;
                var actual = (List<string>)groups.First(g => (long)g["id"]! == gid)["members"]!;
                Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                    $"Order drifted: {string.Join(",", actual.Take(10))}");
            });

            Check("TrialRoom accepts float (24.0) and decimal (24.0m) font size", () =>
            {
                var prof = Path.Combine(root, "prof-decimal");
                var wind = new FakeWind();
                var parsed = Json.AsDict(Json.Deserialize("{\"value\": 24.0}"))!;
                Assert(parsed["value"] is double or long, "System.Text.Json returns double for 24.0");
                wind.Config["ui.candidate.font_size"] = parsed["value"];

                using var mgr = new Manager(prof, false, wind);
                mgr.Refresh();
                var state = mgr.Room.Start();
                Assert(state["original"] != null, "TrialRoom should start with JSON 24.0");
                mgr.Room.Operate("roomUpdate", new() { ["field"] = "theme", ["value"] = "beta" });
                mgr.Room.Close();
                Assert(Convert.ToDouble(wind.Config["ui.candidate.font_size"]) == 24.0, "Float font size restored");

                // Also verify explicit System.Decimal still works
                wind.Config["ui.candidate.font_size"] = 24.0m;
                mgr.Room.Start();
                mgr.Room.Close();
                Assert(Convert.ToDouble(wind.Config["ui.candidate.font_size"]) == 24.0, "Decimal font size restored");
            });

            Check("Json preserves HTML/Unicode verbatim and ProjectMeta keeps special chars", () =>
            {
                var rawJson = Json.Serialize(new Dictionary<string, object?> { ["text"] = "晨光 <A&B> '测试'" });
                Assert(rawJson == "{\"text\":\"晨光 <A&B> '测试'\"}", $"Unexpected escaping: {rawJson}");

                var wsDir = Path.Combine(root, "ws-html");
                var projDir = Path.Combine(wsDir, "special");
                var profile = Path.Combine(root, "prof-html");
                Directory.CreateDirectory(projDir);
                var tomlPath = Path.Combine(projDir, "theme.toml");
                File.WriteAllText(tomlPath, "[meta]\nname = \"special\"\nversion = \"1.0.0\"\ndescription = \"old\"\ntags = \"a\"\n", Encoding.UTF8);

                var ws = new Workspace(new() { ["projects"] = wsDir });
                var item = new Dictionary<string, object?>
                {
                    ["id"] = "special",
                    ["project"] = new Dictionary<string, object?> { ["path"] = ws.Relative(projDir), ["version"] = "1.0.0" }
                };
                var (_, _, info) = ProjectMeta.Read(ws, item);
                ProjectMeta.Save(profile, ws, item, info["revision"]!.ToString()!, "明暗 <A&B> '风'", "浅色");
                var updated = File.ReadAllText(tomlPath, Encoding.UTF8);
                Assert(updated.Contains("description = \"明暗 <A&B> '风'\""), $"Escaped HTML chars leaked: {updated}");
            });

            Check("TrialRoom crash-journal recovery preserves external edits", () =>
            {
                var prof = Path.Combine(root, "prof-crash");
                var wind = new FakeWind();
                // Simulate crash left journal behind: theme switched to beta, user later changed font_size to 30 externally
                wind.Config["ui.theme.name"] = "beta";
                wind.Config["ui.candidate.font_size"] = 30L;
                using var mgr = new Manager(prof, false, wind);
                mgr.Db.RunInTransaction(() => mgr.PutPref(TrialRoom.JournalKey, new Dictionary<string, object?>
                {
                    ["original"] = new Dictionary<string, object?>
                    {
                        ["theme"] = "alpha", ["style"] = "light", ["preedit"] = "candidate_top",
                        ["layout"] = "horizontal", ["count"] = 5L, ["extended"] = 9L, ["size"] = 24L
                    },
                    ["before"] = new Dictionary<string, object?>
                    {
                        ["theme"] = "alpha", ["style"] = "light", ["preedit"] = "candidate_top",
                        ["layout"] = "horizontal", ["count"] = 5L, ["extended"] = 9L, ["size"] = 24L
                    },
                    ["target"] = new Dictionary<string, object?>
                    {
                        ["theme"] = "beta", ["style"] = "light", ["preedit"] = "candidate_top",
                        ["layout"] = "horizontal", ["count"] = 5L, ["extended"] = 9L, ["size"] = 24L
                    }
                }));

                var snap = mgr.Refresh();
                Assert(wind.Config["ui.theme.name"]!.ToString() == "alpha", "Theme should recover to alpha");
                Assert(Convert.ToInt64(wind.Config["ui.candidate.font_size"]) == 30L, "External font_size must be kept");
                Assert(mgr.GetPref(TrialRoom.JournalKey) == null, "Journal should be cleared");
                Assert((snap["notice"]?.ToString() ?? "").Contains("外部更改"), "Expected external-change notice");
            });

            Check("Settings preserve an injected client and reject program changes before writing", () =>
            {
                var wind = new FakeWind();
                using var mgr = new Manager(Path.Combine(root, "prof-client"), false, wind);
                const string saved = @"C:\nonexistent\wind_input.exe";
                mgr.PutPref("program", saved);
                Dictionary<string, object?> args = new() { ["creator"] = false, ["quantity"] = 5L, ["program"] = saved };
                mgr.Request("settings", args);
                args["program"] = "";
                args["quantity"] = 6L;
                AssertThrows(() => mgr.Request("settings", args), "Resetting the program must be blocked");
                Assert(ReferenceEquals(mgr.Wind, wind), "Settings replaced the injected client");
                Assert((string?)mgr.GetPref("program") == saved && Convert.ToInt64(mgr.GetPref("quantity")) == 5,
                    "Rejected settings were partially committed");
            });

            Check("Manager searchHistory, sidebar narrowWidth & Works.Compare", () =>
            {
                var prof = Path.Combine(root, "prof-mgr");
                using var mgr = new Manager(prof, false, new FakeWind());
                mgr.Request("searchHistory", new() { ["scope"] = "themes", ["term"] = "Nord" });
                mgr.Request("searchHistory", new() { ["scope"] = "themes", ["term"] = "Gruvbox" });
                var hist = (Dictionary<string, object?>)mgr.Request("searchHistory", new() { ["scope"] = "themes", ["term"] = "nord" })!;
                var terms = Json.AsArray(hist["themes"])!.OfType<string>().ToList();
                Assert(terms.SequenceEqual(["nord", "Gruvbox"]), $"Search history dedupe mismatch: {string.Join(",", terms)}");
                mgr.Request("removeSearchTerm", new() { ["scope"] = "themes", ["term"] = "Gruvbox" });
                var settings = mgr.Settings();
                var sh = (Dictionary<string, object?>)settings["searchHistory"]!;
                Assert(Json.AsArray(sh["themes"])!.Length == 1, "Search term remove failed");

                // 0.5.0 sidebar narrowWidth compatibility
                mgr.Request("sidebar", new() { ["width"] = 100L, ["collapsed"] = false });
                var rawSidebar = (Dictionary<string, object?>)mgr.GetPref("sidebar")!;
                Assert(Convert.ToInt64(rawSidebar["width"]) == 156 && Convert.ToInt64(rawSidebar["narrowWidth"]) == 100,
                    "Sidebar narrowWidth compatibility broken");

                // Works.Compare detects comment-only vs config diff
                var baseCmp = Path.Combine(root, "cmp");
                var projDir = Path.Combine(baseCmp, "src", "demo");
                var userRoot = Path.Combine(baseCmp, "installed");
                var instDir = Path.Combine(userRoot, "demo");
                Directory.CreateDirectory(projDir);
                Directory.CreateDirectory(instDir);
                File.WriteAllText(Path.Combine(projDir, "theme.toml"), "# a\n[meta]\nname = \"demo\"\nversion = \"1.0.0\"\n");
                File.WriteAllText(Path.Combine(instDir, "theme.toml"), "# b\n[meta]\nname = \"demo\"\nversion = \"1.0.0\"\n");
                var ws = new Workspace(new() { ["projects"] = Path.Combine(baseCmp, "src") });
                var cmpItem = new Dictionary<string, object?>
                {
                    ["id"] = "demo", ["installed"] = true, ["builtin"] = false,
                    ["project"] = new Dictionary<string, object?> { ["path"] = ws.Relative(projDir) }
                };
                var diffs = Works.Compare(cmpItem, userRoot, ws)!;
                Assert(diffs.Count == 1 && diffs[0].Contains("配置项一致"), $"Unexpected compare result: {string.Join(";", diffs)}");
                File.Copy(Path.Combine(projDir,"theme.toml"),Path.Combine(instDir,"theme.toml"),true);
                File.WriteAllText(Path.Combine(projDir,"README.md"),"design notes");
                var projectAssets=Directory.CreateDirectory(Path.Combine(projDir,"assets","dark")).FullName;
                var installedAssets=Directory.CreateDirectory(Path.Combine(instDir,"assets","dark")).FullName;
                File.WriteAllText(Path.Combine(projectAssets,"icon.png"),"a");
                File.WriteAllText(Path.Combine(installedAssets,"icon.png"),"b");
                File.WriteAllText(Path.Combine(projectAssets,"new.png"),"new");
                File.WriteAllText(Path.Combine(installedAssets,"old.png"),"old");
                diffs=Works.Compare(cmpItem,userRoot,ws)!;
                Assert(diffs.SequenceEqual(new[]{"【内容不同】 assets/dark/icon.png","【仅工程】 assets/dark/new.png","【仅安装版】 assets/dark/old.png"}),
                    "Same-version assets should be checked while README and preview files are ignored");
                var ignored=new Workspace(new(){["projects"]=Path.Combine(baseCmp,"src"),["exclude"]=new[]{projectAssets}});
                AssertThrows(()=>Works.Compare(cmpItem,userRoot,ignored),"Compared excluded assets");
            });

            Check("Preview persistence, version, redraw and clear", () =>
            {
                var path=Path.Combine(root,"preview");
                var wind=new PreviewWind();
                Row args=new(){["key"]="alpha",["count"]=5L,["layout"]="horizontal",["style"]="light"};
                using(var first=new Manager(path,false,wind))
                {
                    first.Refresh();
                    first.Request("native",args);
                    Assert(first.Request("preview",args,binaryGallery:true) is byte[] bytes && bytes.SequenceEqual(Pixel),"Fresh gallery PNG lost");
                    Assert(wind.Calls==2,"separate gallery");
                }
                using var ui=new Manager(path,true,wind);
                ui.Refresh();
                ui.Items["alpha"]["revision"]="changed";
                ui.Request("native",args);
                Assert(ui.Request("preview",args,binaryGallery:true) is byte[] hit && hit.SequenceEqual(Pixel),"Cached gallery PNG lost");
                Assert(Equals(ui.Request("preview",args),PreviewCache.Prefix+Convert.ToBase64String(Pixel)),"Default gallery format changed");
                Assert(wind.Calls==2,"disk reuse across restarts and same-version changes");
                ui.Request("native",new(args){["force"]=true});
                ui.Request("native",new(args){["style"]="dark"});
                ui.Request("native",new(args){["layout"]="vertical"});
                ui.Request("native",new(args){["count"]=4L});
                ui.Items["alpha"]["version"]="1.0.1";
                ui.Request("native",args);
                ui.Font["points"]=42L;
                ui.Request("native",args);
                Assert(wind.Calls==8,"force or settings missed");
                ui.Request("native",new(args){["key"]="beta"});
                ui.Request("resetPreview",args);
                ui.Request("native",new(args){["key"]="beta"});
                ui.Request("native",args);
                Assert(wind.Calls==10,"single theme invalidation");
                AssertThrows(()=>ui.Request("clearPreviews",new()),"clear should be confirmed");
                ui.Request("clearPreviews",new(){["confirmed"]=true});
                ui.Request("native",args);
                Assert(wind.Calls==11,"clear missed");
            });

            Check("Preview limit persists and only trims after confirmed settings commit", () =>
            {
                var path=Path.Combine(root,"preview-limit");
                using(var ui=new Manager(path,false,new PreviewWind()))
                {
                    Assert(Json.GetLong(ui.Settings(),"previewLimitMB")==500,"wrong default");
                    var cache=ui.Previews;
                    var item=new Row {["id"]="sample",["version"]="1"};
                    var old=cache.Key(item,"engine","path",new("candidate","horizontal","light"));
                    var recent=cache.Key(item,"engine","path",new("candidate","vertical","light"));
                    var data=new byte[600*1024];
                    Pixel.CopyTo(data,0);
                    var frame=PreviewCache.Prefix+Convert.ToBase64String(data);
                    cache.Write(old,[frame]);
                    using(var db=SqliteDb.Open(Path.Combine(path,PreviewCache.DatabaseFile),false))
                        db.Execute("UPDATE previews SET last_used=1 WHERE cache_key=?",old.Key);
                    cache.Write(recent,[frame]);
                    Row Save(object n,bool confirm=false)=>new(){["quantity"]=5,["creator"]=false,
                        ["previewLimitMB"]=n,["confirmPreviewTrim"]=confirm};
                    foreach(var bad in new object[]{0,-1,1.2,"5",long.MaxValue})
                        AssertThrows(()=>ui.Request("settings",Save(bad,true)),"invalid preview limit");
                    ui.Request("settings",Save(1024));
                    AssertThrows(()=>ui.Request("settings",Save(1)),"unconfirmed shrink");
                    var invalid=Save(1,true);
                    invalid["activityPolicy"]=new Row{["mode"]="bad"};
                    AssertThrows(()=>ui.Request("settings",invalid),"invalid settings");
                    Assert(cache.LimitMB==1024 && Equals(ui.GetPref("previewLimitMB"),1024L) &&
                        cache.Read(old,1)!=null && cache.Read(recent,1)!=null,"trimmed without commit");
                    using(var db=SqliteDb.Open(Path.Combine(path,PreviewCache.DatabaseFile),false))
                        db.Execute("UPDATE previews SET last_used=1 WHERE cache_key=?",old.Key);
                    string cachePath=Path.Combine(path,PreviewCache.DatabaseFile);
                    var before=new FileInfo(cachePath).Length;
                    ui.Request("settings",Save(1,true));
                    Assert(new FileInfo(cachePath).Length<before,"disk space not reclaimed");
                    Assert(cache.Read(old,1)==null && cache.Read(recent,1)!=null,"immediate trim order");
                    cache.Write(old,[frame,frame]);
                    Assert(cache.Read(old,2)==null && cache.Read(recent,1)!=null,"oversize entry");
                    ui.Request("settings",new(){["quantity"]=5,["creator"]=false});
                }
                using var reopened=new Manager(path,true,new PreviewWind());
                Assert(reopened.Previews.LimitMB==1 && Json.GetLong(reopened.Settings(),"previewLimitMB")==1,"limit lost");
            });

            Check("Preview SQLite groups, access order, integrity, stale writes and eviction", () =>
            {
                var path=Path.Combine(root,"preview-evict");
                using var cache=new PreviewCache(path,4*Pixel.Length);
                var item=new Row{["id"]="甲",["version"]="1"};
                var one=cache.Key(item,"engine","path",new("examples","horizontal","light",5,Parts:ExternalPreview.Modes));
                var two=cache.Key(item,"engine","path",new("candidate","vertical","light",5));
                var frame=PreviewCache.Prefix+Convert.ToBase64String(Pixel);
                cache.Write(one,[frame,frame,frame]);
                Assert(cache.Read(one,3)?.Length==3 && cache.Read(one,2)==null,"partial group");
                Assert(!Directory.Exists(Path.Combine(path,"PreviewCache")),"created legacy folder");
                using var db=SqliteDb.Open(Path.Combine(path,PreviewCache.DatabaseFile),false);
                Assert(db.QueryScalar<long>("PRAGMA auto_vacuum")==1,"space recovery disabled");
                Assert(db.QueryScalar<long>("SELECT count(*) FROM frames WHERE png=?",Pixel)==3,"native PNG BLOB");
                Assert(db.QueryScalar<long>("SELECT count(*) FROM previews WHERE theme_id='甲' AND version='1' AND scene='examples' AND candidate_count=5")==1,"metadata lost");
                db.Execute("UPDATE previews SET last_used=1");
                var version=db.QueryScalar<long>("PRAGMA data_version");
                for(int i=0;i<100;i++)Assert(cache.Read(one,3)?[0]==frame,"lost preview");
                Assert(db.QueryScalar<long>("PRAGMA data_version")==version,"each hit wrote to disk");
                cache.Write(two,[frame,frame]);
                Assert(cache.Read(one,3)==null && cache.Read(two,2)!=null,"oldest first");
                Assert(db.QueryScalar<long>("SELECT count(*) FROM frames")==2,"orphaned images");
                db.Execute("UPDATE frames SET sha256=zeroblob(32) WHERE position=1");
                Assert(cache.Read(two,2)==null,"corrupt image reused");
                cache.Write(two,[frame,frame]);
                Assert(cache.Read(two,2)!=null,"corrupt group not restored");
                cache.Clear();
                cache.Write(one,[frame,frame,frame]);
                Assert(db.QueryScalar<long>("SELECT count(*) FROM previews")==0 &&
                    db.QueryScalar<long>("SELECT count(*) FROM frames")==0,"stale write");
                Assert(db.QueryScalar<string>("PRAGMA integrity_check")=="ok","database integrity");
            });

            Check("Preview touches survive close, refresh eviction order and respect newer writers", () =>
            {
                var path=Path.Combine(root,"preview-touch");
                var item=new Row{["id"]="甲",["version"]="1"};
                using var cache=new PreviewCache(path,7*Pixel.Length/2);
                var a=cache.Key(item,"engine","path",new("candidate","horizontal","light"));
                var b=cache.Key(item,"engine","path",new("candidate","vertical","light"));
                var c=cache.Key(item,"engine","path",new("candidate","horizontal","dark"));
                cache.WritePng(a,[Pixel]);
                cache.WritePng(b,[Pixel]);
                using var db=SqliteDb.Open(Path.Combine(path,PreviewCache.DatabaseFile),false);
                db.Execute("UPDATE previews SET last_used=id");
                Assert(cache.Read(a,1)!=null,"missing first");
                cache.WritePng(c,[Pixel,Pixel]);
                Assert(cache.Read(a,1)!=null && cache.Read(b,1)==null,"read access lost during trim");
                Assert(cache.Read(c,2)!=null,"new group lost");
                db.Execute("UPDATE previews SET last_used=1 WHERE cache_key=?",a.Key);
                db.Execute("UPDATE previews SET last_used=? WHERE cache_key=?",long.MaxValue,c.Key);
                cache.Dispose();
                Assert(db.QueryScalar<long>("SELECT last_used FROM previews WHERE cache_key=?",a.Key)>1,"close did not flush");
                Assert(db.QueryScalar<long>("SELECT last_used FROM previews WHERE cache_key=?",c.Key)==long.MaxValue,"newer age overwritten");
            });

            Check("Preview database is disposable, isolated, and rewrites groups atomically", () =>
            {
                var path=Path.Combine(root,"independent-cache");
                var file=Path.Combine(path,PreviewCache.DatabaseFile);
                var item=new Row{["id"]="alpha",["version"]="1.0"};
                var frame=PreviewCache.Prefix+Convert.ToBase64String(Pixel);
                var other=PreviewCache.Prefix+Convert.ToBase64String(Pixel.Concat(new byte[]{1}).ToArray());
                using(var manager=new Manager(path,false,new PreviewWind()))
                {
                    manager.PutPref("personal","keep");
                    Assert(!File.Exists(file),"eager creation");
                    var cache=manager.Previews;
                    var entry=cache.Key(item,"engine",null,new("examples","horizontal","light",5,Parts:ExternalPreview.Modes));
                    cache.Write(entry,[frame,frame,frame]);
                    using var db=SqliteDb.Open(file,false);
                    db.Exec("CREATE TRIGGER fail_second BEFORE INSERT ON frames WHEN NEW.position=1 BEGIN SELECT RAISE(ABORT,'interrupted'); END;");
                    cache.Write(entry,[other,other,other]);
                    Assert(cache.Read(entry,3)?.All(x=>x==frame)==true,"torn group");
                    Assert(manager.Db.QueryScalar<long>("SELECT count(*) FROM sqlite_master WHERE name IN ('frames','previews')")==0,"cache in library");
                    Assert(db.QueryScalar<long>("SELECT count(*) FROM sqlite_master WHERE name='prefs'")==0,"prefs in cache");
                }
                File.Delete(file);
                var wind=new PreviewWind();
                using(var reopened=new Manager(path,true,wind))
                {
                    reopened.Refresh();
                    reopened.Request("preview",new(){["key"]="alpha"});
                    Assert(Equals(reopened.GetPref("personal"),"keep") && wind.Calls==1 && File.Exists(file),"missing cache");
                }
                var unrelated=Encoding.UTF8.GetBytes("unrecognized file");
                File.WriteAllBytes(file,unrelated);
                using var clear=new Manager(path,true,wind);
                clear.Refresh();
                Assert(clear.Request("preview",new(){["key"]="alpha"}) is string && File.ReadAllBytes(file).SequenceEqual(unrelated),"invalid database blocked rendering or overwritten");
            });

            Check("ExternalPreview validates revision, layout and scenes before launching", () =>
            {
                using var ep = new ExternalPreview();
                var item = new Dictionary<string, object?> { ["id"] = "alpha", ["revision"] = "rev1", ["builtin"] = false };
                void Submit(string revision, string layout, string scene, long count=5) =>
                    ep.Submit(1, item, new() { ["revision"]=revision, ["layout"]=layout, ["style"]="light", ["count"]=count },
                        _ => { }, null, scene, new());
                AssertThrows(() => Submit("stale","horizontal","windows"),
                    "Should reject mismatched revision");
                AssertThrows(() => Submit("rev1","diagonal","examples"),
                    "Should reject invalid layout");
                AssertThrows(() => Submit("rev1","vertical","expanded"), "Expanded mode is horizontal only");
                AssertThrows(() => Submit("rev1","vertical","mode_label"), "Mode label uses horizontal test mode");
                AssertThrows(() => Submit("rev1","horizontal","expanded",11), "Invalid grid count");
                AssertThrows(() => Submit("rev1","horizontal","unknown"), "Unknown scene");
            });

            Check("Photo reads release the workspace file and reject incorrect byte counts", () =>
            {
                var file=Path.Combine(root,"direct-image.png");
                File.WriteAllBytes(file,Pixel);
                Assert(PathUtil.ReadDirectBytes(file).SequenceEqual(Pixel),"Image changed");
                using(var handle=File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                    Assert(handle.Length==Pixel.Length,"Open handle kept by the gallery");
                using var shortData=new MemoryStream(Pixel);
                AssertThrows(()=>PathUtil.ReadContent(shortData,Pixel.Length+1),"Truncation accepted");
                using var longData=new MemoryStream(Pixel);
                AssertThrows(()=>PathUtil.ReadContent(longData,Pixel.Length-1),"Trailing bytes accepted");
            });
            Check("ZIP integrity rejects oversized directories, short names, and duplicate Windows paths", () =>
            {
                string path=Path.Combine(root,"non-utf8.wtheme");
                using(var z=ZipFile.Open(path,ZipArchiveMode.Create,Encoding.Default))
                {
                    using(var writer=new StreamWriter(z.CreateEntry("theme.toml").Open()))writer.Write("[meta]\nname='正常'\n");
                    using(var writer=new StreamWriter(z.CreateEntry("assets/中文.png").Open()))writer.Write("image");
                    z.CreateEntry("assets/icon.png");
                }
                ThemeActions.VerifyZipIntegrity(path);
                Assert(ThemeActions.PackageMeta(path).Name=="正常","Non-UTF8 archive rejected");
                var good=File.ReadAllBytes(path);
                int eocd=good.Length-22,central=BitConverter.ToInt32(good,eocd+16);
                void Bad(int offset,byte[] data)
                {
                    var copy=good.ToArray();
                    data.CopyTo(copy,offset);
                    File.WriteAllBytes(path,copy);
                    try { ThemeActions.VerifyZipIntegrity(path); }
                    catch(InvalidDataException) { return; }
                    throw new Exception("Bad ZIP accepted at "+offset);
                }
                Bad(eocd+16,BitConverter.GetBytes(0xFFFFFFFEu));
                Bad(eocd+12,BitConverter.GetBytes(0xFFFFFFFEu));
                Bad(central+28,BitConverter.GetBytes(ushort.MaxValue));
                Bad(central+32,BitConverter.GetBytes(ushort.MaxValue));
                Bad(central+24,BitConverter.GetBytes(2));
                AssertThrows(()=>Works.ReadPackageMeta(path),"Workspace accepted a short declared size");
                File.WriteAllBytes(path,good);
                using(var z=ZipFile.Open(path,ZipArchiveMode.Update))
                    z.CreateEntry("ASSETS\\icon.png");
                AssertThrows(()=>ThemeActions.VerifyZipIntegrity(path),"Ambiguous backup accepted");
                AssertThrows(()=>ThemeActions.PackageMeta(path),"Ambiguous import accepted");
                AssertThrows(()=>Works.ReadPackageMeta(path),"Ambiguous workspace package accepted");
            });
            Check("ThemeActions VerifyZipIntegrity catches CRC32 corruption", () =>
            {
                var goodZip = Path.Combine(root, "crc-good.wtheme");
                using (var z = ZipFile.Open(goodZip, ZipArchiveMode.Create))
                {
                    var entry = z.CreateEntry("assets/data.bin", CompressionLevel.NoCompression);
                    using var s = entry.Open();
                    var payload = Encoding.ASCII.GetBytes("HELLO-WINDINPUT-CRC-TEST");
                    s.Write(payload, 0, payload.Length);
                }
                ThemeActions.VerifyZipIntegrity(goodZip);
                var malformed=Path.Combine(root,"bad-comment.zip");
                File.WriteAllBytes(malformed, File.ReadAllBytes(goodZip).Concat(new byte[]{1}).ToArray());
                AssertThrows(()=>ThemeActions.VerifyZipIntegrity(malformed),"Invalid comment length accepted");

                var badZip = Path.Combine(root, "crc-bad.wtheme");
                File.Copy(goodZip, badZip, overwrite: true);
                var bytes = File.ReadAllBytes(badZip);
                var marker = Encoding.ASCII.GetBytes("HELLO-WINDINPUT-CRC-TEST");
                int pos = -1;
                for (int i = 0; i <= bytes.Length - marker.Length; i++)
                {
                    bool match = true;
                    for (int j = 0; j < marker.Length; j++)
                        if (bytes[i + j] != marker[j]) { match = false; break; }
                    if (match) { pos = i; break; }
                }
                Assert(pos >= 0, "Could not locate stored payload in test zip");
                bytes[pos] ^= 0xFF; // corrupt 1 byte without altering ZIP structure
                File.WriteAllBytes(badZip, bytes);
                AssertThrows(() => ThemeActions.VerifyZipIntegrity(badZip), "Corrupted ZIP must fail CRC32 check");
            });

            Check("ThemeActions.Plan skips invalid TOML package instead of aborting batch", () =>
            {
                var goodPkg = Path.Combine(root, "good.wtheme");
                using (var z = ZipFile.Open(goodPkg, ZipArchiveMode.Create))
                {
                    using var sw = new StreamWriter(z.CreateEntry("theme.toml").Open(), Encoding.UTF8);
                    sw.Write("[meta]\nname = \"gamma\"\nversion = \"1.0.0\"\n");
                }
                var badPkg = Path.Combine(root, "bad.wtheme");
                using (var z = ZipFile.Open(badPkg, ZipArchiveMode.Create))
                {
                    using var sw = new StreamWriter(z.CreateEntry("theme.toml").Open(), Encoding.UTF8);
                    sw.Write("[meta]\nname = \"unterminated\nversion = \"1.0.0\"\n");
                }

                using var mgr = new Manager(Path.Combine(root, "prof-batch-toml"), false, new FakeWind());
                mgr.Refresh();
                var plan = mgr.Batch.Plan("install", files: [goodPkg, badPkg]);
                var entries = (List<Dictionary<string, object?>>)plan["entries"]!;
                var skipped = (List<Dictionary<string, object?>>)plan["skipped"]!;
                Assert(entries.Count == 1 && entries[0]["key"]!.ToString() == "gamma", "Expected gamma in entries");
                Assert(skipped.Count == 1 && skipped[0]["key"]!.ToString() == "bad.wtheme", "Expected bad.wtheme in skipped");
            });

            Check("Manager preparePhrase strictly validates Int32 weight & position", () =>
            {
                using var mgr = new Manager(Path.Combine(root, "prof-phrase-int"), false, new FakeWind());
                mgr.Refresh();
                long gid = mgr.Db.RunInTransaction(() =>
                {
                    var id = new GroupFolders(mgr).Create("整数校验", null);
                    mgr.Db.Execute("INSERT INTO members(gid,theme) VALUES(?,?)", id, "alpha");
                    return id;
                });

                object?[] badValues = [4294967297L, 2147483648L, 1.5, null, "100"];
                foreach (var bad in badValues)
                {
                    AssertThrows(() => mgr.Request("preparePhrase", new()
                    {
                        ["gid"] = gid, ["keys"] = new[] { "alpha" }, ["name"] = "测试",
                        ["code"] = "wtm", ["weight"] = bad, ["position"] = 0L, ["sequence"] = "current"
                    }), $"weight={bad ?? "null"} must be rejected");
                    AssertThrows(() => mgr.Request("preparePhrase", new()
                    {
                        ["gid"] = gid, ["keys"] = new[] { "alpha" }, ["name"] = "测试",
                        ["code"] = "wtm", ["weight"] = 1000L, ["position"] = bad, ["sequence"] = "current"
                    }), $"position={bad ?? "null"} must be rejected");
                }
            });

            Check("ProjectMeta supports Emoji and rare CJK Ext-B (valid TOML UTF-8)", () =>
            {
                var wsDir = Path.Combine(root, "ws-emoji");
                var projDir = Path.Combine(wsDir, "wave");
                var profile = Path.Combine(root, "prof-emoji");
                Directory.CreateDirectory(projDir);
                var tomlPath = Path.Combine(projDir, "theme.toml");
                File.WriteAllText(tomlPath, "[meta]\nname = \"wave\"\nversion = \"1.0.0\"\ndescription = \"old\"\ntags = \"a\"\n", Encoding.UTF8);

                var ws = new Workspace(new() { ["projects"] = wsDir });
                var item = new Dictionary<string, object?>
                {
                    ["id"] = "wave",
                    ["project"] = new Dictionary<string, object?> { ["path"] = ws.Relative(projDir), ["version"] = "1.0.0" }
                };
                var (_, _, info) = ProjectMeta.Read(ws, item);
                const string desc = "海浪 🌊 𠀀 <A&B> '风'";
                ProjectMeta.Save(profile, ws, item, info["revision"]!.ToString()!, desc, "海浪,🌊");
                var updated = File.ReadAllText(tomlPath, Encoding.UTF8);
                Assert(updated.Contains("🌊") && updated.Contains("𠀀") && !updated.Contains("\\uD83C"),
                    $"Expected raw UTF-8 emoji/CJK, got: {updated}");
                var reparsed = TomlMini.Parse(updated);
                Assert(TomlMini.GetString(TomlMini.GetTable(reparsed, "meta"), "description") == desc,
                    "Emoji description did not round-trip");
            });

            Check("Detail reader resolves local documents and images without changing the album or accepting paths outside the workspace", () =>
            {
                using var ui=new Manager(Path.Combine(root,"doc-library"),false,new FakeWind());
                var themes=Path.Combine(root,"doc-projects");
                string Seed(string rel,string content="text"){
                    var path=Path.GetFullPath(Path.Combine(themes,rel));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path,content);
                    return path;
                }
                Seed("series/a/theme.toml","[meta]\nname = \"alpha\"\nversion=\"1.0.0\"");
                Seed("series/a/README.md","# 示例");
                Seed("series/a/CHANGELOG.md","## 1.0.0");
                Seed("series/说明.md","返回 a/README.md");
                Seed("series/a/assets/素材.png");
                Seed("series/a/tools/test.ps1");
                Seed("series/a/tools/inline.webp");
                Seed("../outside.md");
                var excluded=Path.GetDirectoryName(Seed("series/a/private/草稿.md"));
                object? Read(string name) => ui.Request("record",new(){["key"]="alpha",["name"]=name});
                Row?[] Links(string name,params string[] paths) =>
                    Json.AsArray(Json.Deserialize(Json.Serialize(ui.Request("recordLinks",
                        new(){["key"]="alpha",["name"]=name,["links"]=paths}))))!.Select(Json.AsDict).ToArray();
                AssertThrows(()=>Read("README.md"),"Browser mode should not read project files");
                ui.Request("settings",new(){["creator"]=true,["quantity"]=5,["directories"]=new Row{
                    ["projects"]=themes,["previewName"]="previews",["exclude"]=new[]{excluded}
                }});
                Assert(Equals(Read("README.md"),"# 示例"),"Root document not loaded");
                var refs=Links("README.md","CHANGELOG.md","../"+Uri.EscapeDataString("说明.md"),
                    "assets/素材.png","assets/","tools/test.ps1","tools/inline.webp");
                string Value(int i,string key)=>refs[i]![key]!.ToString()!;
                Assert(Value(0,"name")=="CHANGELOG.md" && Value(1,"kind")=="document" &&
                    Equals(Read(Value(1,"name")),"返回 a/README.md"),"In-workspace Markdown link failed");
                Assert(Equals(Links(Value(1,"name"),"a/README.md")[0]!["name"],"README.md"),"Wrong nested document base");
                Assert(Value(2,"kind")=="image" && Value(2,"url")==Works.MediaUrl+Value(2,"id") &&
                    Value(3,"kind")=="folder" && Value(4,"kind")=="file" && Value(4,"path").EndsWith("/tools"),
                    "Wrong resource actions");
                var photos=(List<Row>)((Row)ui.Request("photoIndex",new(){["key"]="alpha"})!)["images"]!;
                Assert(photos.Count==1 && Equals(photos[0]["id"],Value(2,"id")) && Value(5,"kind")=="image",
                    "Inline images changed the photo library or lost the original image id");
                var blocked=Links("README.md","../../../outside.md","%2e%2e/%2e%2e/../outside.md","//example.invalid/x",
                    @"\\example.invalid\x","C:/windows","private/草稿.md","gone.png","file:///tmp","https://example.invalid",
                    "tools/test.ps1%3astream","%5c%5cserver","%00","/","./private/");
                Assert(blocked.All(x=>x==null),"Unavailable and excluded references should stay inert");
                AssertThrows(()=>Read(Value(3,"path")+"/../README.md"),"Non-canonical path accepted");
                AssertThrows(()=>Read(Value(4,"path")+"/test.ps1"),"Read an arbitrary file as Markdown");
                AssertThrows(()=>Read(Value(3,"path")+"/../../../outside.md"),"Escaped workspace");
                AssertThrows(()=>ui.Request("recordFolder",new(){["key"]="alpha",["path"]=Value(4,"path")+"/../private"}),"Invalid directory opened");
            });

            Check("Theme assets stay distinct, scoped, refreshable and protected in the photo library", () =>
            {
                using var ui=new Manager(Path.Combine(root,"asset-library"),false,new FakeWind());
                var themes=Path.Combine(root,"asset-projects");
                string Seed(string rel,string content="same"){
                    var path=Path.GetFullPath(Path.Combine(themes,rel));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path,content);
                    return path;
                }
                Seed("series/a/theme.toml","[meta]\nname = \"alpha\"");
                Seed("series/b/theme.toml","[meta]\nname = \"beta\"");
                Seed("series/a/preview.png");
                var png=Seed("series/a/assets/light/icon.png");
                Seed("series/a/assets/dark/icon.png");
                Seed("series/a/assets/dark/data.txt");
                Seed("series/a/assets-hidden/skip.webp");
                Seed("series/a/previews/design/assets/shape.svg","<svg/>");
                Seed("series/b/assets/bg.webp");
                var excluded=Path.GetDirectoryName(Seed("series/a/assets/private/hide.webp"));
                ui.Request("settings",new(){["creator"]=true,["quantity"]=5,["directories"]=new Row{
                    ["projects"]=themes,["previewName"]="previews",["exclude"]=new[]{excluded}
                }});
                List<Row> Pictures(string? key=null,bool reload=false) =>
                    (List<Row>)((Row)ui.Request("photoIndex",new(){["key"]=key,["reload"]=reload})!)["images"]!;
                var images=Pictures();
                Assert(images.Count==5 && images.Count(x=>Equals(x["category"],"工程素材"))==4,"Wrong project assets");
                var single=Pictures("alpha");
                Assert(single.Count==4&&single.All(x=>Equals(x["owner"],"alpha"))&&Equals(single[0]["category"],"预览")
                    && single[0]["canRecycle"] is true,"Owner, preview priority or normal controls changed");
                var photo=single.Single(x=>x["path"]!.ToString()!.EndsWith("/assets/light/icon.png"));
                Assert(photo["saved"] is false && photo["canRecycle"] is false,"Asset treated as a saved preview");
                Assert(Equals(ui.Request("dragPhoto",photo),png),"Wrong asset drag path");
                AssertThrows(()=>ui.Request("recyclePhoto",photo),"Allowed recycling a theme asset");
                Assert(File.Exists(png),"Removed project asset");
                photo["favorite"]=true;
                ui.Request("favoritePhoto",photo);
                Seed("series/a/assets/other.webp");
                var refreshed=Pictures("alpha",true);
                Assert(refreshed.Count==5&&refreshed.Any(x=>Equals(x["path"],photo["path"])&&x["favorite"] is true),"Asset refresh or favorite lost");
            });

            Check("Works ParseChangelog, PreviewInfo, Merge & Identify", () =>
            {
                var logPath = Path.Combine(root, "CHANGELOG.md");
                File.WriteAllText(logPath, "## 1.0.0 · 2026-12-01 首发\n- 修复了若干显示细节。\n\n## 0.9.0\n2026-11-20 试作阶段完成。\n");
                var entries = Works.ParseChangelog(logPath);
                Assert(entries.Count == 2 && entries[0]["date"]!.ToString() == "2026-12-01", "Changelog parse mismatch");
                Assert(Works.ChangeSummary(new string('清', 91)) == new string('清', 88) + "……", "Summary exceeds 90 characters");
                Assert(Works.ChangeSummary(new string('风', 87) + "🌙月色") == new string('风', 87) + "……", "Summary split a surrogate pair");
                Assert(Works.PreviewInfo("1.0.0/过程-展开.png") == ("过程", "1.0.0", "展开"), "PreviewInfo mismatch");
            });
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }

        Console.WriteLine($"\nSummary: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
