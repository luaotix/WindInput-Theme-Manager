#if UITEST
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Wtm.Core;

partial class MainWindow
{
    private string? _testTempDir;
    private static bool _mockReleaseOnline;
    private readonly List<string> _testLinks = new();
    private static volatile bool _restorePlanSource;

    internal static Manager TestCommandManager()
    {
        if(!Guid.TryParseExact(Environment.GetEnvironmentVariable("WTM_TEST_COMMAND"),"N",out var token))
            throw new InvalidOperationException("测试命令只允许使用本轮临时库。");
        SwitchGate.InitializeTestScope(token);
        var dir=Path.Combine(Path.GetTempPath(),"wtm-uitest-"+token.ToString("N"));
        return new Manager(dir,true,new ReadOnlyWind(),headless:true);
    }

    internal static void HideTestNotice(PlanNotice tip)
    {
        tip.Location=new Point(System.Windows.Forms.SystemInformation.VirtualScreen.Left-tip.Width-30,0);
        tip.Opacity=0;
    }

    private static class serializer
    {
        public static string Serialize(object? value) => Json.Serialize(value);
        public static T Deserialize<T>(string raw) => Json.Deserialize<T>(raw);
    }

    private sealed class ReadOnlyWind : WindClient
    {
        private Dictionary<string, object?>? _roomValues;
        public volatile bool RoomOffline;
        public string? ExternalPreedit;

        public override object? RoomRpc(string method, Dictionary<string, object?> paramsDict)
        {
            if (RoomOffline) throw new TimeoutException("清风连接中断");
            if (_roomValues == null)
            {
                _roomValues = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["ui.theme.name"] = Listing().Selected,
                    ["ui.theme.style"] = "system",
                    ["ui.candidate.layout"] = "horizontal",
                    ["ui.candidate.preedit_display"] = "app_inline",
                    ["ui.candidate.per_page"] = 5L,
                    ["ui.candidate.per_page_extended"] = 0L,
                    ["ui.candidate.font_size"] = 0L
                };
            }
            if (method == "config.getItem")
            {
                var preedit = System.Threading.Interlocked.Exchange(ref ExternalPreedit, null);
                if (preedit != null) _roomValues["ui.candidate.preedit_display"] = preedit;
                var k = paramsDict["key"]!.ToString()!;
                return new Dictionary<string, object?> { ["key"] = k, ["value"] = _roomValues[k] };
            }
            if (method == "config.setItems")
            {
                var items = (IEnumerable<Dictionary<string, object?>>)paramsDict["items"]!;
                int count = 0;
                foreach (var it in items)
                {
                    _roomValues[it["key"]!.ToString()!] = it["value"];
                    count++;
                }
                return new Dictionary<string, object?>
                {
                    ["applied"] = (long)count,
                    ["skipped"] = Array.Empty<object>(),
                    ["needsRestart"] = false
                };
            }
            throw new InvalidOperationException("界面测试禁止未知试打操作");
        }

        private readonly PhraseFixture _phrases = new();
        public void SeedPaths(Manager manager)
        {
            var plan=manager.Plans.Save(new(){["name"]="我的作品",["scope"]="all",["mode"]="round"});
            var old=Path.Combine(manager.Profile,"旧版 WTM.exe");
            File.WriteAllText(old,"Fixture only");
            var missing=Path.Combine(manager.Profile,"已移动","清风输入法主题管理器 Preview.exe");
            foreach(var (code,title,path) in new[]{("wtmss","〔我的作品全随机〕",missing),("wtmrr","作品轮换",missing),("wtmold","保留旧版",old)})
            {
                manager.Phrase.LinkPlan((string)plan["id"]!,code,(string)plan["revision"]!,title);
                var row=_phrases.Rows.Last();
                row["text"]=((string)row["text"]!).Replace(GroupPhrase.Quote(System.Windows.Forms.Application.ExecutablePath),GroupPhrase.Quote(path));
            }
        }
        private string? _simulatedTheme;
        public override (List<Dictionary<string,object?>> Items,string Current) Scan(bool planOnly=false)
        {
            var scan = base.Scan(planOnly);
            if (planOnly && _restorePlanSource)
                scan.Items.Add(new() { ["id"]="test-reinstall",["installed"]=true,["author"]="重装作者",["series"]="重装系列" });
            return (scan.Items,_simulatedTheme ?? scan.Current);
        }
        public override string Switch(string key,string expected,bool plan=false)
        {
            var (items,current)=Scan();
            if ((Environment.GetEnvironmentVariable("WTM_TEST_PLANS")!="1" && Environment.GetEnvironmentVariable("WTM_TEST_EDGES")!="1" &&
                 Environment.GetEnvironmentVariable("WTM_TEST_RECHECK")!="1") ||
                expected!=current ||
                !items.Any(t=>Equals(t["id"],key))) throw new InvalidOperationException("界面测试禁止真实切换");
            _simulatedTheme=key;
            return current;
        }

        public ReadOnlyWind()
        {
            _phrases.Seed("demo", GroupPhrase.Command("常用浅色", ["default", "jade"]));
            _phrases.Seed("demo", GroupPhrase.Command("深色随机", ["violet", "amber"], "random"));
            _phrases.Seed("menu", "$SS(\"【主题集】\", $CC(\"蓝\", ime.theme(\"default\")), $CC(\"绿\", ime.theme(\"jade\")))");
            _phrases.Seed("custom", "$CC(\"上一款\", ime.theme_cycle(\"prev\"))");
        }

        public override Dictionary<string, object?> Phrase(string method, Dictionary<string, object?> paramsDict) =>
            _phrases.Call(method, paramsDict);

        public override void RemoveTheme(string key) =>
            throw new InvalidOperationException("界面测试禁止卸载");

        public override string Cli(params string[] args)
        {
            if (args.Length != 2 || args[0] != "theme" || args[1] != "list")
                throw new InvalidOperationException("界面测试禁止日用写操作");
            return base.Cli(args);
        }
    }

    private Manager CreateUiTestManager()
    {
        _mockReleaseOnline = false;
        Manager.ReleaseFetcher = _ =>
        {
            if (!_mockReleaseOnline)
            {
                _mockReleaseOnline = true;
                throw new TimeoutException();
            }
            return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["version"] = "0.7.0",
                ["state"] = "new",
                ["notes"] = "测试版本说明 <strong>纯文本</strong>"
            };
        };

        var run=Guid.NewGuid();
        SwitchGate.InitializeTestScope(run);
        _testTempDir = Path.Combine(Path.GetTempPath(), $"wtm-uitest-{run:N}");
        Directory.CreateDirectory(_testTempDir);
        var manager = new Manager(_testTempDir, existingProfile: false, new ReadOnlyWind(), programFile: System.Windows.Forms.Application.ExecutablePath);

        try
        {
            var (rows, _) = manager.Wind.Listing();
            var sample = rows.FirstOrDefault(kv => kv.Value["builtin"] is false).Key;
            if (Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE") == "1" && !string.IsNullOrEmpty(sample))
            {
                var fixRoot = Path.Combine(manager.Profile, "fixture");
                var src = Path.Combine(fixRoot, "themes", "sample");
                Directory.CreateDirectory(src);
                File.WriteAllText(Path.Combine(src, "theme.toml"),
                    $"[meta]\nname={TomlMini.FormatString(sample)}\nversion=\"0.0.3\"\nauthor=\"WTM\"\ndescription=\"临时工程描述\"\ntags=\"测试,颜色\"\n",
                    new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(src, "CHANGELOG.md"),
                    "## 0.0.3 · 2026-12-12 · 调整选中项\n- 选中项改用浅青色。核对实窗。\n## 0.0.2 · 2026-12-10 · 优化间距\n- 调整上下边距至 12px。\n",
                    new UTF8Encoding(false));
                var brandBytes = File.ReadAllBytes(Path.Combine(root, "desktop", "brand.png"));
                File.WriteAllBytes(Path.Combine(src, "preview.png"), brandBytes);
                var assets = Path.Combine(fixRoot, "source", "sample", "图稿");
                Directory.CreateDirectory(assets);
                File.WriteAllBytes(Path.Combine(assets, "示意.png"), brandBytes);

                var ws = new Workspace(new()
                {
                    ["projects"] = Path.Combine(fixRoot, "themes"),
                    ["originals"] = Path.Combine(fixRoot, "source"),
                    ["previewName"] = "previews"
                });
                manager.SetWorkspaceForTest(ws, fixRoot);
            }

            if (Directory.Exists(output))
            {
                foreach (var (name, key) in new[] { ("new", "WTM·拖入测试"), ("existing", sample) })
                {
                    if (string.IsNullOrEmpty(key)) continue;
                    var pkg = Path.Combine(output, name + ".wtheme");
                    if (File.Exists(pkg)) File.Delete(pkg);
                    using var z = ZipFile.Open(pkg, ZipArchiveMode.Create);
                    using var sw = new StreamWriter(z.CreateEntry("theme.toml").Open(), new UTF8Encoding(false));
                    sw.Write($"[meta]\nname={TomlMini.FormatString(key)}\nversion=\"2.3.4\"\n");
                }
            }
        }
        catch { }
        if(Environment.GetEnvironmentVariable("WTM_TEST_STORAGE")=="1" || Environment.GetEnvironmentVariable("WTM_TEST_PLANS")=="1")
        {
            manager.PutPref("planActivity.v1",Enumerable.Range(1,100).Select(i=>new {
                id="1111abcd",name="隔离测试",source="Phrase",status="switched",before="甲",after="乙",at="2026-12-01 08:30:00"
            }).ToArray());
            if(Environment.GetEnvironmentVariable("WTM_TEST_PLANS")=="1")
                manager.PutPref("planActivity.policy",new{mode="forever"});
        }
        if(Environment.GetEnvironmentVariable("WTM_TEST_STORAGE")=="1")
        {
            string Folder(string name) => Directory.CreateDirectory(Path.Combine(manager.Profile,"Backups",name)).FullName;
            for(int i=0;i<102;i++)
                File.WriteAllText(Path.Combine(Folder("Phrases"),$"20261219-110100-{i:D6}-{Guid.NewGuid():N}.json"),
                    "{\"code\":\"wtm\",\"text\":\"测试\",\"enabled\":true}");
            File.WriteAllText(Path.Combine(Folder("Workspace"),"library-copy.sqlite3"),"test");
            var batch = Path.Combine("Uninstalled",DateTime.Now.ToString("yyyyMMdd-HHmmss-ffffff"));
            using var archive = ZipFile.Open(Path.Combine(Folder(batch),"示例.wtheme"),ZipArchiveMode.Create);
            using var writer = new StreamWriter(archive.CreateEntry("theme.toml").Open());
            writer.Write("[meta]\nname=\"示例\"\n");
        }
        if(Environment.GetEnvironmentVariable("WTM_TEST_RECHECK")=="1")
        {
            var installed=Typography.Inventory();
            if(installed.ContainsKey("微软雅黑") && installed.ContainsKey("宋体"))
            {
                manager.Font["ui"]="Microsoft YaHei";
                manager.Font["candidate"]="SimSun";
            }
        }
        if(Environment.GetEnvironmentVariable("WTM_TEST_EDGES")=="1")
        {
            foreach(var key in manager.Wind.Listing().Items.Keys.Take(2))
                manager.Db.Execute("INSERT INTO favorites VALUES(?)",key);
            manager.Plans.Save(new(){["name"]="两款轮换",["scope"]="fav",["mode"]="round"});
            manager.Plans.Save(new(){["name"]="作者范围",["scope"]="author",["value"]="重装作者",["mode"]="cycle"});
            var series=new Dictionary<string,object?>{["scope"]="series",["value"]="重装系列",["mode"]="round"};
            var rule=new Dictionary<string,object?>{["target"]=series,["allDay"]=true};
            manager.Plans.Save(new(){["name"]="系列条件",["mode"]="conditional",["rules"]=new[]{rule}});
        }
        if(Environment.GetEnvironmentVariable("WTM_TEST_REPAIR")=="1")
            ((ReadOnlyWind)manager.Wind).SeedPaths(manager);
        return manager;
    }

    private void CleanupUiTestDir()
    {
        if (_testTempDir != null && Directory.Exists(_testTempDir))
        {
            try { Directory.Delete(_testTempDir, recursive: true); } catch { }
            _testTempDir = null;
        }
    }
}
#endif
