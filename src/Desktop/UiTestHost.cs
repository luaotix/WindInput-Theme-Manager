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
    private static bool MarketTest => Environment.GetEnvironmentVariable("WTM_TEST_MARKET")=="1";
    private static bool ConfigTest => Environment.GetEnvironmentVariable("WTM_TEST_CONFIG")=="1";
    private static bool SimulateThemes => MarketTest || ConfigTest;
    private int _marketRequests;
    private MarketCatalog TestMarket()
    {
        if (++_marketRequests != 1) throw new TimeoutException();
        return MarketCatalog.Read(_ => Json.Serialize(new {
            total=2, page=1, size=60, items=new[]{
                new { id="m1", kind="theme", title="示例·春山", version=new {version="1.10",changelog="调整候选间距 <b>纯文本</b>",created_at=1797853538778L} },
                new { id="m2", kind="theme", title="示例·夏雨", version=new {version="2.0",changelog="更新配色",created_at=1797853538778L} }
            }
        }));
    }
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
        public PhraseFixture TestPhrases => _phrases;
        public bool PhraseOffline;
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
        public int Imports;
        private bool _corruptFirst=true;
        private static byte[] Sample(string name,string version) =>
            Encoding.UTF8.GetBytes($"[meta]\nname = \"{name}\"\nversion = \"{version}\"\n");
        public void SeedMarket(Manager manager)
        {
            UserThemesDir=Path.Combine(manager.Profile,"installed");
            foreach(var name in new[]{"示例·春山","示例·夏雨"})
            {
                var dir=Directory.CreateDirectory(Path.Combine(UserThemesDir,name));
                File.WriteAllBytes(Path.Combine(dir.FullName,"theme.toml"),Sample(name,"1.9"));
            }
            manager.Batch.Downloader=new MarketDownload((uri,output,_)=>{
                var first=uri.AbsolutePath.Contains("/m1");
                var id=first?"m1":"m2";
                var title=first?"示例·春山":"示例·夏雨";
                var ver=first?"1.10":"2.0";
                var body=Sample(title,ver);
                if(uri.Host=="api.windinput.com")
                    body=Encoding.UTF8.GetBytes(Json.Serialize(new {id,title,kind="theme",status="published",
                        version=new {version=ver,files=new[]{new {role="main",size=body.Length,sha256=PathUtil.Sha256Hex(body),
                            url="https://res.windinput.com/theme/"+id+"/test.toml"}}}}));
                else if(first && _corruptFirst){body[0]=0;_corruptFirst=false;}
                output.Write(body,0,body.Length);
            });
        }
        public override object? Exchange(string method,Dictionary<string,object?> args,bool trackTimeout=false)
        {
            if (method is not ("theme.exportPackage" or "theme.importPackage" or "theme.previewPackage"))
            {
                if(SimulateThemes)throw new InvalidOperationException("模拟主题禁止访问清风");
                return base.Exchange(method,args,trackTimeout);
            }
            if(!MarketTest)throw new InvalidOperationException("测试窗口禁止导入日用主题");
            var file=(string)args["path"]!;
            var key=Json.GetString(args,"slug")??"";
            if(method=="theme.previewPackage")
            {
                var meta=ThemeActions.PackageMeta(file);
                return new Dictionary<string,object?> {["display_name"]=meta.Name,["version"]=meta.Version};
            }
            if(key is not ("示例·春山" or "示例·夏雨"))throw new InvalidOperationException();
            var dir=Path.Combine(UserThemesDir,key);
            if(method=="theme.exportPackage")ThemeActions.BuildProject(dir,file);
            else
            {
                if(args["force"] is not true||!Json.Serialize(args["origin"]).Contains("market_id"))throw new InvalidOperationException();
                using var zip=ZipFile.OpenRead(file);
                zip.GetEntry("theme.toml")!.ExtractToFile(Path.Combine(dir,"theme.toml"),true);
                Imports++;
            }
            return new Dictionary<string,object?>{["ok"]=true,["slug"]=key};
        }
        public override Dictionary<string,object?>? InstalledInfo(string key) => SimulateThemes
            ? new(){["name"]=key,["builtin"]=false,["dir"]=Path.Combine(UserThemesDir,key)}
            : base.InstalledInfo(key);
        public override byte[] Render(string key,string layout,string style,int? count=null) =>
            SimulateThemes ? File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop","brand.png"))
                       : base.Render(key,layout,style,count);
        public override (List<Dictionary<string,object?>> Items,string Current) Scan(bool planOnly=false)
        {
            if (SimulateThemes)
            {
                var items=new List<Dictionary<string,object?>>();
                foreach(var name in new[]{"示例·春山","示例·夏雨"})
                {
                    var item=Describe(InstalledInfo(name)!,UserThemesDir,Pinyin,EngineStamp,planOnly:planOnly);
                    item["installed"]=true;
                    item["project"]=null;
                    items.Add(item);
                }
                return (items,"示例·春山");
            }
            var scan = base.Scan(planOnly);
            if (planOnly && _restorePlanSource)
                scan.Items.Add(new() { ["id"]="test-reinstall",["installed"]=true,["author"]="重装作者",["series"]="重装系列" });
#if WTM_GALLERY
            return GallerySamples(scan.Items);
#else
            return (scan.Items,_simulatedTheme ?? scan.Current);
#endif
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
            PhraseOffline ? throw new TimeoutException("测试清风离线") : _phrases.Call(method, paramsDict);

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
        if(Environment.GetEnvironmentVariable("WTM_TEST_PREVIEW_CACHE")=="1")
        {
            var tools=File.ReadAllText(Path.Combine(root,"preview-tools.txt")).Trim();
            var project=Directory.GetParent(tools)!.FullName;
            File.WriteAllText(Path.Combine(_testTempDir,"machine.json"),Json.Serialize(new { project,tools=true }));
            using var seed=new Manager(_testTempDir,false,new ReadOnlyWind(),headless:true);
            seed.PutPref("creator",true);
            seed.SetWorkspaceForTest(new Workspace(new(){["projects"]=Path.Combine(project,"themes")}),project);
        }
        var manager = new Manager(_testTempDir, existingProfile: false, new ReadOnlyWind(), programFile: System.Windows.Forms.Application.ExecutablePath);
        if (SimulateThemes)
        {
            ((ReadOnlyWind)manager.Wind).SeedMarket(manager);
            if (ConfigTest)
            {
                var projects = Path.Combine(manager.Profile, "themes");
                var src = Directory.CreateDirectory(Path.Combine(projects, "sample")).FullName;
                File.WriteAllText(Path.Combine(src, "theme.toml"),
                    "# 春山 · 窗框与文字 🌿\nbase = \"_base\"\n\n[meta]\nname = \"示例·春山\"\nversion = \"2.0.0\"\n" +
                    "author = \"示例\"\ndescription = \"山色落在纸上，编码与候选之间留一道浅青色的分隔线。\"\ntags = \"浅色,风景\"\n\n" +
                    "[colors]\nbg = { light = \"#F5FAF8\", dark = \"#182422\" }\nprimary = \"#126550\"\naccent = \"\u0024{primary}\"\n\n" +
                    "[behavior]\nfont_size = 27\n\n[text]\nfont_family = \"宋体\" # 保留正文注释\nfont_weight = 400\n\n" +
                    "[index]\nfont_family = \"宋体\"\nfont_size = -5\nfont_weight = 400\n\n" +
                    "[mode_label]\nfont_family = \"宋体\"\nfont_weight = 600\nfont_size = 3\n\n" +
                    "[[skin.horizontal.decor]]\nx=1\n[[skin.horizontal.decor]]\nx=2\n# <img src=x onerror=window.badConfig=1>\n",
                    new UTF8Encoding(true));
                File.WriteAllText(Path.Combine(src, "CHANGELOG.md"),
                    string.Concat(Enumerable.Range(1,6).Reverse().Select(i=>$"## 0.0.{i} · 2026-12-0{i} · 完成\n说明\n\n")));
                manager.SetWorkspaceForTest(new Workspace(new(){["projects"]=projects}),manager.Profile);
            }
            return manager;
        }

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
                if (Environment.GetEnvironmentVariable("WTM_TEST_DETAIL") == "1")
                {
                    var material = Directory.CreateDirectory(Path.Combine(src, "assets"));
                    File.WriteAllBytes(Path.Combine(material.FullName, "工程图.png"), brandBytes);
                    var figures = Directory.CreateDirectory(Path.Combine(src, "tools"));
                    File.WriteAllBytes(Path.Combine(figures.FullName, "配图.png"), brandBytes);
                    File.WriteAllText(Path.Combine(src, "README.md"),
                        "# 示例文档\n\n[章节](#一个章节) · [记录](CHANGELOG.md) · [配置](theme.toml) · [图](preview.png)\n\n" +
                        "[失效](gone.png) · [外部](https://example.invalid/) · [配图](tools/配图.png) · ![远程](https://example.invalid/image.png)\n\n" +
                        "<script>window.badDocument = true;</script>\n\n![封面](preview.png)\n\n" +
                        "## 一个章节\n\n> 引用文字\n\n1. 示例\n2. 成品\n\n|标题|说明|\n|---|---|\n|A|B|\n\n" +
                        "\u0060\u0060\u0060toml\n[meta]\nname=\"test\"\n\u0060\u0060\u0060\n\n" +
                        string.Concat(Enumerable.Repeat("段落用于确认长文滚动后仍能回到原处。\n\n",12)),new UTF8Encoding(false));
                }
                if (Environment.GetEnvironmentVariable("WTM_TEST_WINDOWS") == "1")
                {
                    var demo = Directory.CreateDirectory(Path.Combine(fixRoot,"themes","scene-local"));
                    File.WriteAllText(Path.Combine(demo.FullName,"theme.toml"),
                        "[meta]\nname=\"WTM·窗口样例\"\nauthor=\"WTM\"\nversion=\"1.0.0\"\ndescription=\"隔离窗口测试用的未安装主题\"\n",
                        new UTF8Encoding(false));
                }
                if (Environment.GetEnvironmentVariable("WTM_TEST_PHOTOS") == "1")
                {
                    var material = Directory.CreateDirectory(Path.Combine(src, "assets", "light"));
                    File.WriteAllBytes(Path.Combine(material.FullName, "背景.png"), brandBytes);
                }
                var assets = Path.Combine(fixRoot, "source", "sample", "图稿");
                Directory.CreateDirectory(assets);
                File.WriteAllBytes(Path.Combine(assets, "示意.png"), brandBytes);

                var example = Environment.GetEnvironmentVariable("WTM_TEST_DETAIL_ROOT");
                if (Environment.GetEnvironmentVariable("WTM_TEST_DETAIL") == "1" && !string.IsNullOrEmpty(example))
                    fixRoot = example;
                var ws = new Workspace(new()
                {
                    ["projects"] = Path.Combine(fixRoot, "themes"),
                    ["originals"] = Directory.Exists(Path.Combine(fixRoot, "source")) ? Path.Combine(fixRoot, "source") : "",
                    ["packages"] = Directory.Exists(Path.Combine(fixRoot, "dist")) ? Path.Combine(fixRoot, "dist") : "",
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
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex);
            if (Environment.GetEnvironmentVariable("WTM_TEST_FIXTURE")=="1") throw;
        }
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
            // Keep the trim-confirmation test independent of the installed gallery size.
            var sampleKey=manager.Previews.Key(new(){["id"]="fixture"},"test",null,new("storage","horizontal","light"));
            var samplePng=File.ReadAllBytes(Path.Combine(root,"desktop","brand.png"));
            Array.Resize(ref samplePng,2*1024*1024);
            manager.Previews.Write(sampleKey,[PreviewCache.Prefix+Convert.ToBase64String(samplePng)]);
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
        if(Environment.GetEnvironmentVariable("WTM_TEST_EDGES")=="1" || Environment.GetEnvironmentVariable("WTM_TEST_PALETTE")=="1")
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

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out Rectangle rect,int length);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    private async System.Threading.Tasks.Task CheckTitleFrame(double scale)
    {
        bool audit=Environment.GetEnvironmentVariable("WTM_TEST_PALETTE")=="1";
        var area=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        TopMost=true;
        FitWindow(scale);
        Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
        Activate();
        async System.Threading.Tasks.Task CaptureFrame(string name, int delay=600)
        {
            await System.Threading.Tasks.Task.Delay(delay);
            // 配色巡检由 WebView 直接截图，桌面遮挡不影响页面检查。
            if(audit)return;
            Rectangle r=Rectangle.Empty;
            bool VisibleAt(int x,int y)=>GetAncestor(WindowFromPoint(new Point(x,y)),2)==Handle;
            bool VisibleFrame(){
                if(DwmGetWindowAttribute(Handle,9,out var bounds,16)!=0)return false;
                r=Rectangle.Intersect(area,Rectangle.FromLTRB(bounds.X,bounds.Y,bounds.Width,bounds.Height));
                return r.Contains(RectangleToScreen(ClientRectangle))&&
                    new[]{r.Left+20,r.Left+r.Width/2,r.Right-20}.All(x=>
                    new[]{r.Top+20,r.Top+r.Height/2,r.Bottom-20}.All(y=>VisibleAt(x,y)));
            }
            for(int i=0;!VisibleFrame();i++){
                if(i>=30)throw new Exception(name+" 测试窗口被遮挡 "+r+" / "+RectangleToScreen(ClientRectangle));
                await System.Threading.Tasks.Task.Delay(120);
            }
            using var shot=new Bitmap(r.Width,r.Height);
            using(var g=Graphics.FromImage(shot))
                g.CopyFromScreen(r.Location,Point.Empty,r.Size);
            shot.Save(Path.Combine(output,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
            if(name=="green")
                using(var top=shot.Clone(new Rectangle(0,0,r.Width,Math.Min(Dip(165),r.Height)),shot.PixelFormat))
                    top.Save(Path.Combine(output,"green-top.png"),System.Drawing.Imaging.ImageFormat.Png);
            // GDI+ 和 WebView2 在同一屏幕上的颜色转换略有不同，同时限制通道差和亮度差。
            var origin=PointToScreen(new Point(0,web.Top));
            int seam=origin.Y-r.Top;
            foreach(int percent in new[]{5,22,54,85,96}){
                int x=origin.X-r.Left+ClientSize.Width*percent/100;
                var a=shot.GetPixel(x,seam-3);
                var b=shot.GetPixel(x,seam+2);
                int dr=a.R-b.R, dg=a.G-b.G, db=a.B-b.B;
                if(Math.Abs(dr)>6||Math.Abs(dg)>6||Math.Abs(db)>6||Math.Abs(.2126*dr+.7152*dg+.0722*db)>3)
                    throw new Exception($"{name} 顶部 {percent}% 处颜色不连续 {a} / {b}");
            }
        }
        int Hit(int x,int y)
        {
            var p=PointToScreen(new Point(x,y));
            return (int)SendMessage(Handle,WM_NCHITTEST,IntPtr.Zero,(IntPtr)((p.Y<<16)|(p.X&65535)));
        }
        void CheckHit(string name)
        {
            int w=ClientSize.Width, y=Dip(17);
            var gear=_settingsButton.Bounds;
            if(!_settingsButton.Visible || gear.Right>w-3*Dip(46)-Dip(6) || gear.Bottom>web.Top ||
                Hit(gear.Left+gear.Width/2,y)!=1 || Hit(gear.Left-Dip(5),y)!=HTCAPTION ||
                Hit(gear.Right+Dip(3),y)!=HTCAPTION || (!IsZoomed(Handle)&&Hit(gear.Left+gear.Width/2,1)!=HTTOP))
                throw new Exception(name+" 设置与标题栏区域重叠 "+gear);
            var hits=new[]{Hit(w/2,y),Hit(w/2,2),Hit(w-Dip(115),y),Hit(w-Dip(69),y),Hit(w-Dip(23),y)};
            File.AppendAllText(Path.Combine(output,"frame.txt"),name+" "+Bounds+" "+web.Bounds+" "+string.Join(",",hits)+Environment.NewLine);
            if(!_customFrame || web.Top!=Dip(34) || !hits.SequenceEqual(new[]{2,IsZoomed(Handle)?2:12,8,9,20}))
                throw new Exception(name+" 标题栏命中区域异常 "+string.Join(",",hits));
        }
        async System.Threading.Tasks.Task ClickButton(int index)
        {
            int x=ClientSize.Width-Dip(23+46*index), y=Dip(17);
            var point=PointToScreen(new Point(x,y));
            SendMessage(Handle,WM_NCLBUTTONDOWN,(IntPtr)Hit(x,y),(IntPtr)((point.Y<<16)|(point.X&65535)));
            SendMessage(Handle,0x202,IntPtr.Zero,(IntPtr)((y<<16)|x));
            await System.Threading.Tasks.Task.Delay(400);
        }
        await System.Threading.Tasks.Task.Delay(300);
        CheckHit("normal");
        var originalBounds=Bounds;
        await ClickButton(1);
        if(!IsZoomed(Handle))throw new Exception("最大化未生效");
        await CaptureFrame("max");
        CheckHit("max");
        await ClickButton(1);
        if(IsZoomed(Handle))throw new Exception("还原未生效");
        if(Bounds!=originalBounds)throw new Exception("按钮还原后窗口尺寸变动 "+Bounds);
        await CaptureFrame("nord");
        foreach (var id in Manager.UiThemes.Where(id => id != "nord" && id != "green"))
        {
            await Script("applyUiTheme('"+id+"')");
            await CaptureFrame(id);
            if (_windowTheme != id) throw new Exception(id+" 标题栏未同步");
            CheckHit(id);
        }
        await Script("applyUiTheme('green')");
        await Wait("document.documentElement.dataset.uiTheme==='green'&&getComputedStyle(aside).backgroundColor==='rgba(0, 0, 0, 0)'");
        await System.Threading.Tasks.Task.Delay(350);
        if(_windowTheme!="green")throw new Exception("青绿标题栏未同步");
        CheckHit("green");
        var middle=PointToScreen(new Point(ClientSize.Width/2,Dip(17)));
        async System.Threading.Tasks.Task DoubleClickTitle()
        {
            SendMessage(Handle,WM_NCLBUTTONDBLCLK,(IntPtr)HTCAPTION,(IntPtr)((middle.Y<<16)|(middle.X&65535)));
            await System.Threading.Tasks.Task.Delay(400);
        }
        await DoubleClickTitle();
        if(!IsZoomed(Handle))throw new Exception("双击未最大化");
        CheckHit("green-max");
        await CaptureFrame("green-max");
        await DoubleClickTitle();
        if(IsZoomed(Handle))throw new Exception("双击未还原");
        CheckHit("green-restored");
        if(Bounds!=originalBounds)throw new Exception("双击还原后窗口尺寸变动 "+Bounds);
        await CaptureFrame("green");
        var point=PointToScreen(new Point(_settingsButton.Left+_settingsButton.Width/2,Dip(17)));
        if(WindowFromPoint(point)!=_settingsButton.Handle)throw new Exception("设置按钮未收到命中");
        SendMessage(_settingsButton.Handle,0xf5,IntPtr.Zero,IntPtr.Zero); // BM_CLICK
        await Wait("!settingsPane.hidden&&$('#settings').hidden&&$('#generalTab')");
        await CaptureFrame("settings-active");
        if(!_settingsOpen)throw new Exception("标题栏未标记设置选中状态");
        _settingsButton.PerformClick();
        await Wait("settingsPane.hidden&&document.activeElement===q");
        await ClickButton(2);
        if(WindowState!=System.Windows.Forms.FormWindowState.Minimized)throw new Exception("最小化未生效");
        WindowState=System.Windows.Forms.FormWindowState.Normal;
        await Script("applyUiTheme('nord');document.documentElement.style.fontSize='17px'");
        Size=new Size((int)(880*scale),(int)(610*scale));
        await CaptureFrame("small");
        CheckHit("small");
        await Script("applyUiTheme('nord-dark');$('#settings').click();$('#themeTab').click();$('#themeChoices [value=nord-dark]').click()");
        await Wait("!$('#themePrefs').hidden&&$('#themeChoices').offsetWidth>0");
        await CaptureFrame("nord-dark-small");
        await Script(@"if($$('#themeChoices label').some(el=>el.scrollWidth>el.clientWidth))throw Error('配色选项溢出');
            $('#discard').click()");
        await Wait("!busy&&settingsPane.hidden");
        await Script("applyUiTheme('nord')");
        TopMost=false;
        Location=new Point(-10000,-10000);
        await Wait("!busy&&!rendering&&$('#settings')");
        await Script("styleText(document.documentElement,data.settings.font);$('#settings').click()");
        await Wait("!settingsPane.hidden&&$('#generalTab')");
        await Script("$('#generalTab').click();$('#creator').click();$('#saveOptions').click()");
        await Wait("!busy&&!rendering&&settingsPane.hidden&&creator&&gallery.children.length>0&&$('#toast').hidden");
        CheckHit("creator");
        ClientSize=new Size((int)(1340*scale),(int)(835*scale)+Padding.Top);
        if(!audit){
            Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
            TopMost=true;
        }
        await Script("$('#grid').click();q.focus({preventScroll:true})");
        await Wait("!rendering&&gallery.classList.contains('grid')&&!stage.hidden&&$('#grid').classList.contains('selected')&&$$('#gallery article img').some(img=>img.naturalWidth>0)");
        await CheckGalleryColors("nord");
        if(!audit){
            await CaptureFrame("nord-grid");
            await Script("applyUiTheme('nord-dark')");
            await CaptureFrame("nord-dark-grid");
            CheckHit("grid");
        }
        TopMost=false;
        Location=new Point(-10000,-10000);
        if(audit)await CheckPalette();
    }

    private async System.Threading.Tasks.Task CheckGalleryColors(string theme)
    {
        await Wait("['#refresh','#stage','#sort','.views','.views .selected'].every(s=>!$(s).getAnimations().some(a=>a.playState==='running'))");
        var palette = _palettes[theme];
        string Rgb(string key){
            var c=palette[key];
            return $"rgb({c.R}, {c.G}, {c.B})";
        }
        await Script(@"const surface=s=>getComputedStyle($(s)).backgroundColor;
            if(surface('#gallery article')!=='"+Rgb("card")+@"')throw Error('卡片颜色未同步');
            const search=$('header .search').matches(':focus-within')?'"+Rgb("field-focus")+@"':'"+Rgb("control")+@"';
            if(surface('header .search')!==search)throw Error('搜索框颜色未同步');
            const tools=['#refresh','#stage','#sort','.views'];
            if(tools.some(s=>surface(s)!==(s==='#refresh'&&$(s).matches(':hover')?'"+Rgb("hover")+@"':'"+Rgb("control")+@"'))||
                surface('.views .selected')===surface('.views'))throw Error('工具栏配色或选中状态异常 '+tools.map(surface).join(' '))");
    }

    // 验收不透明底色、渐变色标和常用混色。图像与透明叠层仍需查看实窗。
    private void CheckContrast(string theme)
    {
        var palette = _palettes[theme];
        double Linear(double x) => x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        double Luminance(Color c)
        {
            return .2126 * Linear(c.R / 255d) + .7152 * Linear(c.G / 255d) + .0722 * Linear(c.B / 255d);
        }
        var pairs = new List<(string Text, string Surface, double Ratio)>();
        void Check(string foregrounds, string backgrounds, int tintPercent = 0)
        {
            foreach (var fg in foregrounds.Split(' '))
            foreach (var bg in backgrounds.Split(' '))
            {
                var ink = palette[fg];
                var surface = palette[bg];
                if (tintPercent > 0)
                {
                    int Mix(int x, int y) => (x * tintPercent + y * (100 - tintPercent) + 50) / 100;
                    surface = Color.FromArgb(Mix(ink.R,surface.R), Mix(ink.G,surface.G), Mix(ink.B,surface.B));
                }
                var label = tintPercent == 0 ? bg : $"{bg}+{tintPercent}% {fg}";
                double a = Luminance(ink), b = Luminance(surface);
                double ratio = (Math.Max(a,b) + .05) / (Math.Min(a,b) + .05);
                if (ratio < 4.5) throw new Exception($"{theme} {fg} / {label} 对比度 {ratio:F2} 低于 4.5");
                pairs.Add((fg, label, ratio));
            }
        }
        Check("ink text muted accent", "paper sky-edge sky-soft sky-mid sky-glow sky-floor panel card inset detail-top detail-tint detail-light detail-bottom bar field field-focus control popup chip tab hover pale selected");
        Check("error warn success condition", "paper panel card field detail-top detail-tint detail-light detail-bottom");
        Check("error", "error-soft");
        Check("warn", "warn-soft");
        const string marks = "mark-blue mark-teal mark-purple mark-orange mark-cyan mark-rose";
        Check(marks, "panel card field inset hover");
        Check(marks, "card", 10);             // 图片库选中来源
        Check(marks + " warn", "panel", 11); // 作者首字
        Check("condition", "panel", 16);     // 选中的条件方案
        Check("condition", "card", 11);      // 悬停的条件方案
        Check("on-accent", "accent accent-hover danger danger-hover toast " + marks);
        var min = pairs.OrderBy(p => p.Ratio).First();
        File.AppendAllText(Path.Combine(output,"contrast.txt"),
            $"{theme} {pairs.Count} PASS min {min.Ratio:F2} {min.Text}/{min.Surface}" + Environment.NewLine);
    }

    private async System.Threading.Tasks.Task CheckPalette()
    {
        // 界面颜色在切换后直接读计算样式，作品本身、稿纸和配色缩略图保留各自的颜色。
        async System.Threading.Tasks.Task CheckPage(string name, bool capture=false)
        {
            foreach(var theme in Manager.UiThemes){
                await Script(name=="settings-theme" ? "$('#themeChoices [value="+theme+"]').click()" : "applyUiTheme('"+theme+"')");
                await System.Threading.Tasks.Task.Delay(220);
                if (_windowTheme != theme) throw new Exception(theme+" 标题栏未同步");
                if(name=="gallery"){
                    await CheckGalleryColors(theme);
                    CheckContrast(theme);
                    await Script(@"const css=getComputedStyle(document.documentElement);
                        if(css.colorScheme!==css.getPropertyValue('--scheme').trim())throw Error('原生控件明暗未同步')");
                }
                await CheckSurface(theme=="nord"?name:theme+"-"+name,capture);
            }
            await Script(name=="settings-theme" ? "$('#themeChoices [value=nord]').click()" : "applyUiTheme('nord')");
        }
        async System.Threading.Tasks.Task CheckSurface(string page, bool capture)
        {
            await Script(@"const white=$$('body *').filter(el=>{
                if(el.closest('svg,#roomPaper,#themeChoices,#stageView')||!el.offsetWidth||!el.offsetHeight)return false;
                return getComputedStyle(el).backgroundColor==='rgb(255, 255, 255)';
            });if(white.length)throw Error('"+page+@" 纯白底 '+white.slice(0,6).map(el=>el.id||el.className||el.tagName))");
            if(capture)await CaptureRegion(page,"return {x:0,y:0,width:innerWidth,height:innerHeight,scale:1/devicePixelRatio}");
            File.AppendAllText(Path.Combine(output,"palette.txt"),page+" PASS"+Environment.NewLine);
        }
        File.WriteAllText(Path.Combine(output,"palette.txt"),"");
        File.WriteAllText(Path.Combine(output,"contrast.txt"),"");
        await CheckPage("gallery",true);
        foreach(var mode in new[]{"list","names","compact"}){
            await Script("$('#"+mode+"').click()");
            await Wait("!busy&&!rendering&&view==='"+mode+"'");
            await CheckPage(mode);
        }
        await Script("$('.navSort').click()");
        await Wait("$('.navSortMenu:popover-open')");
        await CheckPage("sort-menu");
        await Script("closeSortMenu();groups(byId.get(data.current));$('#addGroup').click()");
        await Wait("modal.open&&$('#pickerDraft input')");
        await CheckPage("group-dialog");
        await Script("$('#done').click()");
        await Wait("!modal.open");
        await Script("resizeSide(185);$('#themePhrases').click()");
        await Wait("!busy&&$$('.pmRow').length===4");
        await Script("$$('.pmRow').find(r=>r.textContent.includes('常用浅色')).click()");
        await Wait("$('#pmRule').innerText.includes('下一款')");
        await CheckPage("phrases",true);
        await Script("$('.phraseDetails summary').click();$('#pmAdd').click()");
        await Wait("$('.phraseDetails').open&&!$('#pmPicker').hidden");
        await CheckPage("phrase-picker");
        await Script("$('#pmAdd').click()");
        await Script("$('#themePlans').click()");
        await Wait("!busy&&$('#planForm')&&$('.conditionalList .pmRow')");
        await Script("$('.conditionalList .pmRow').click()");
        await Wait("!busy&&$('.planRule')&&$('#planConditional').checked");
        await CheckPage("conditions",true);
        await Script("$$('.planGroup:not(.conditionalList) .pmRow').find(r=>r.textContent.includes('两款轮换')).click()");
        await Wait("!busy&&!$('#planConditional').checked&&$('.drawBox summary')");
        await CheckPage("plans",true);
        await Script("$('.drawBox summary').click()");
        await Wait("$('.drawBox').open");
        await CheckPage("draw-settings");
        await Script(@"const fill=()=>getComputedStyle($('#pmDetail')).backgroundImage;
            const nord=fill();applyUiTheme('green');
            if(fill()===nord)throw Error('方案编辑区未随配色切换');
            applyUiTheme('nord');if(fill()!==nord)throw Error('方案编辑区未恢复配色')");
        await Script("$('#settings').click();$('#generalTab').click()");
        await Wait("!settingsPane.hidden&&$('#creator')");
        foreach(var tab in new[]{"general","theme","workspace","key","storage","about"}){
            await Script("$('#"+tab+"Tab').click()");
            await Wait("$('#"+tab+"Tab').classList.contains('selected')");
            await CheckPage("settings-"+tab,tab=="theme");
        }
        await Script("$('#themeTab').click();$('#themeChoices [value=nord-dark]').click()");
        await Wait("document.documentElement.dataset.uiTheme==='nord-dark'&&data.settings.uiTheme==='nord'");
        await Script("$('#discard').click()");
        await Wait("!busy&&settingsPane.hidden&&creator&&$('#allPhotos')&&document.documentElement.dataset.uiTheme==='nord'");
        foreach(var theme in new[]{"nord-dark","nord"}){
            await Script("$('#settings').click();$('#themeTab').click();$('#themeChoices [value="+theme+"]').click();$('#saveOptions').click()");
            await Wait("!busy&&!rendering&&settingsPane.hidden&&data.settings.uiTheme==='"+theme+"'&&document.documentElement.dataset.uiTheme==='"+theme+"'");
        }
        await Script("$('#allPhotos').click()");
        await Wait("!busy&&!albumView.hidden&&$('#photoWall .photo')");
        await CheckPage("photos",true);
        await Script("leaveAlbum()");
        await Wait("albumView.hidden&&!busy&&!rendering");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
        await Wait("document.hasFocus()&&!busy&&!rendering&&!roomPending&&!$('#openRoom').disabled");
        // 进入试打室时才决定稿纸初始明暗，各套配色分别进入。
        foreach(var theme in Manager.UiThemes){
            await Script("applyUiTheme('"+theme+"');$('#openRoom').click()");
            await Wait("!room.hidden&&!roomPending&&document.activeElement===roomText");
            await CheckSurface(theme=="nord"?"room":theme+"-room",true);
            await Script("$('#roomExit').click()");
            await Wait("room.hidden&&!roomClosing&&!busy&&!rendering");
        }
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
