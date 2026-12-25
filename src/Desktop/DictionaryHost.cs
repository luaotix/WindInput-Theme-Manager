using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Wdm.Desktop;
using Wtm.Core;

sealed partial class MainWindow
{
    // 工作区不进入主窗口的启动依赖。仅本机固定预览入口跟随相邻的开发工程。
    private string DictionaryHome => Path.Combine(root, "modules", "WDM");
    private string? DictionarySource
    {
        get
        {
#if WTM_PREVIEW
            var project = Path.GetFullPath(Path.Combine(root, @"..\..\..\..\.."));
            if (File.Exists(Path.Combine(project, @"src\Desktop\Wtm.Desktop.csproj")) &&
                Path.Combine(project, @"src\Desktop\bin\Release\net48").Equals(root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
            {
                var source = Path.GetFullPath(Path.Combine(project, @"..\dictionary-manager"));
                if (File.Exists(Path.Combine(source, @"src\Workspace\Wdm.Workspace.csproj"))) return source;
            }
#endif
            return null;
        }
    }

    private IDictionarySession? _dictionary;
    private bool _dictionaryVisible;
    private int _dictionaryLeft, _dictionaryTop, _dictionaryGeneration, _dictionaryRequest;
    private UiPalette DictionaryPalette => _palettes[_windowTheme ?? Manager.UiThemes[0]];
    private string _dictionaryStamp = "";

    private Assembly? ResolveDictionary(object? sender, ResolveEventArgs args)
    {
        string name = new AssemblyName(args.Name).Name;
        if (name != "Wdm.Core" && name != "Wdm.Workspace") return null;
        // 读入内存，不占用 WDM 的开发构建输出。一次进程只使用同一对程序集。
        return _dictionaryAssemblies.Value[name];
    }
    private Lazy<Dictionary<string,Assembly>> _dictionaryAssemblies = null!;

    private void InitializeDictionary()
    {
        _dictionaryAssemblies = new(() => {
            var source = DictionarySource;
            string folder = source == null ? DictionaryHome : Path.Combine(source, @"src\Workspace\bin\Release\net48");
            var pair = new Dictionary<string,Assembly>();
            foreach (var name in new[]{"Wdm.Core","Wdm.Workspace"})
                pair.Add(name, Assembly.Load(File.ReadAllBytes(Path.Combine(folder, name+".dll"))));
            return pair;
        });
        AppDomain.CurrentDomain.AssemblyResolve += ResolveDictionary;
        web.SizeChanged += (_, _) => PositionDictionary();
        web.LocationChanged += (_, _) => PositionDictionary();
        Disposed += (_, _) => {
            AppDomain.CurrentDomain.AssemblyResolve -= ResolveDictionary;
            ReleaseDictionary();
        };
    }

    private void LayoutDictionary(Dictionary<string,object?> args)
    {
        _dictionaryLeft = (int)Math.Max(0,Math.Min(web.Width,Json.GetLong(args,"left") ?? 0));
        _dictionaryTop = (int)Math.Max(0,Math.Min(web.Height,Json.GetLong(args,"top") ?? 0));
        PositionDictionary();
    }

    private void PositionDictionary()
    {
        if (_dictionary == null) return;
        int left = Math.Min(_dictionaryLeft,web.Width);
        int top = Math.Min(_dictionaryTop,web.Height);
        _dictionary.View.Bounds = new Rectangle(web.Left+left,web.Top+top,Math.Max(1,web.Width-left),Math.Max(1,web.Height-top));
    }

    private string DictionaryStamp(string? source)
    {
        // 面板脚本由词库会话持有。再次进入时只重建这一块，保留 WTM 其他页面的草稿。
        var panel = WtmInfo.Channel == "Preview" ? Stamp("dictionary-panel.js") : "";
        if (source == null) return panel;
        var files = new DirectoryInfo(Path.Combine(source,"desktop")).GetFiles();
        Array.Sort(files,(a,b) => StringComparer.Ordinal.Compare(a.Name,b.Name));
        return panel + string.Join("|",Array.ConvertAll(files,f => f.Name+":"+f.LastWriteTimeUtc.Ticks+":"+f.Length));
    }

    private async void OpenDictionary(int id, string profile, string? install, string? user)
    {
        if (closing || _shutdown != null) return;
        if (_roomWindow || checkingDraft) { PostJson(new { id,error="请先结束试打或完成当前操作。" }); return; }
        if (_dictionary != null) { PostJson(new { id,data=true,dictionaryVersions=_dictionary.Versions }); return; }
        int generation = ++_dictionaryGeneration;
        try
        {
            var source = DictionarySource;
            // 文件读取和个人目录校验不占用界面线程。控件仍由 WinForms 线程创建。
            var stamp = await Task.Run(() => {
                PrepareProfile(profile);
                return DictionaryStamp(source);
            });
            if (generation!=_dictionaryGeneration || closing || _shutdown!=null) { PostJson(new {id,data=false}); return; }
            // 预览版只跟随相邻工程的代码，不读取其开发路径或个人配置。
            var session = CreateDictionary(DictionaryHome, profile, install, user,
                source == null ? "" : Path.Combine(source, "desktop"));
            _dictionary = session;
            _dictionaryStamp = stamp;
            session.View.Visible = false;
            session.View.Dock = DockStyle.None;
            Controls.Add(session.View);
            PositionDictionary();
            _ = session.View.Handle;
            await session.Open();
            PostJson(new {id,data=session==_dictionary,dictionaryVersions=session==_dictionary?session.Versions:null});
        }
        catch (Exception ex)
        {
            if (generation==_dictionaryGeneration) ReleaseDictionary();
            PostJson(new {id,error="无法打开词库管理。"+ex.GetBaseException().Message});
        }
    }

    private async void ShowDictionary(int id, Dictionary<string,object?> args)
    {
        var session = _dictionary;
        if (_roomWindow || checkingDraft || session==null)
        {
            PostJson(new { id,error="词库尚未就绪，请稍后重试。" });
            return;
        }
        try
        {
            // 固定预览入口仍支持在 WDM 修改页面源码后重新进入查看。
            if (!_dictionaryVisible && _dictionaryStamp!=DictionaryStamp(DictionarySource))
            {
                ReleaseDictionary();
                PostJson(new {id,data=false});
                return;
            }
            LayoutDictionary(args);
            int request = ++_dictionaryRequest;
            var options = Json.GetBool(args,"options")==true;
            args.TryGetValue("font",out var font);
            // 预加载后宿主可能已换色。词库尚未就绪或暂时忙碌时保持隐藏，切页即取消。
            bool Current() => request==_dictionaryRequest && session==_dictionary && !closing;
            for(int i=0;;i++)
            {
                var palette=DictionaryPalette;
                var result=await session.Configure(palette,options,font,Current);
                if(!Current()) { PostJson(new {id,data=false}); return; }
                if(result=="true" && palette==DictionaryPalette)break;
                if((result!="true" && result!="false") || i>=300)
                    throw new InvalidOperationException("无法加载词库面板，请稍后重试。");
                await Task.Delay(50);
                if(!Current()) { PostJson(new {id,data=false}); return; }
            }
            _dictionaryVisible = true;
            session.View.BringToFront();
            session.View.Show();
            session.View.Focus();
            PostJson(new {id,data=true});
        }
        catch(Exception ex) { PostJson(new {id,error=ex.GetBaseException().Message}); }
    }

    private async void HideDictionary(int id)
    {
        ++_dictionaryRequest;
        var session = _dictionary;
        try
        {
            if (session!=null && _dictionaryVisible)
            {
                if (checkingDraft || !await session.CanHide())
                {
                    if (session==_dictionary) session.View.Focus();
                    PostJson(new {id,data=false});
                    return;
                }
                if (session==_dictionary)
                {
                    _dictionaryVisible=false;
                    session.View.Hide();
                    web.Focus();
                }
            }
            PostJson(new {id,data=true});
        }
        catch (Exception ex) { PostJson(new {id,error=ex.GetBaseException().Message}); }
    }

    private void ReleaseDictionary()
    {
        ++_dictionaryGeneration;
        _dictionaryVisible=false;
        var previous=_dictionary;
        _dictionary=null;
        previous?.Dispose();
    }

    // 不让 JIT 在功能关闭时加载 WDM，也不让缺失的组件阻止 WTM 启动。
    private interface IDictionarySession : IDisposable
    {
        Control View { get; }
        bool Saving { get; }
        object Versions { get; }
        Task Open();
        Task<string> Configure(UiPalette palette, bool options, object? font, Func<bool> current);
        Task<bool> CanHide();
        Task<bool> CanClose();
        void NotifyPhrasesChanged();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void PrepareProfile(string profile) => Wdm.Core.ProfileFormat.Prepare(profile);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private IDictionarySession CreateDictionary(string home, string profile, string? install, string? user, string assets)
        => new DictionarySession(this, home, profile, install, user, assets);

    private sealed class DictionarySession : IDictionarySession
    {
        private readonly DictionaryWorkspace workspace;
        private readonly MainWindow host;
        private readonly string layout;
        private readonly string panel;
        public Control View => workspace.View;
        public bool Saving => workspace.Saving;
        // 预览入口可能复用相邻工程的构建，以本进程实际使用的程序集为准。
        public object Versions => new {
            workspace=typeof(DictionaryWorkspace).Assembly.GetName().Version.ToString(3),
            core=typeof(Wdm.Core.ProfileFormat).Assembly.GetName().Version.ToString(3)
        };
        public DictionarySession(MainWindow host, string home, string profile, string? install, string? user, string assets)
        {
            this.host = host;
            panel = host.ReadAsset("dictionary-panel.js");
            layout = Path.Combine(profile,"window.json");
            workspace = new DictionaryWorkspace(home,profile,assets) {
                UseHostPaths = true, DefaultInstallation = install, DefaultUserDirectory = user
            };
            workspace.WindowTheme += _ => workspace.View.DefaultBackgroundColor=host.DictionaryPalette["paper"];
            try
            {
                var state = Json.AsDict(Json.Deserialize(Wdm.Core.PreferenceFile.Read(layout) ?? "{}"));
                if(Json.GetLong(state,"SidebarWidth") is long width && width is >=0 and <=10000)
                    workspace.SidebarWidth=(int)width;
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { System.Diagnostics.Trace.WriteLine(ex.Message); }
            workspace.CloseRequested += () => host.BeginInvoke((Action)(() => {
                if (host._dictionary==this && host._dictionaryVisible && !workspace.Saving) _ = host.ShutdownWindow();
            }));
            workspace.RendererFailed += async message => {
                while (host._dictionary==this && !host.closing && workspace.Saving) await Task.Delay(100);
                if (host._dictionary!=this || host.closing) return;
                host.ReleaseDictionary();
                host.PostJson(new {dictionaryFailure=message});
            };
        }
        // 词库沿用自己的明暗行为。界面色值始终来自宿主，不改写独立版偏好。
        private static string BaseTheme(UiPalette palette) => palette.IsDark ? "nord-dark" : "nord";
        public async Task Open()
        {
            await workspace.InitializeAsync(BaseTheme(host.DictionaryPalette));
            if(workspace.View.IsDisposed)return;
            workspace.View.CoreWebView2.WebMessageReceived+=(_,e)=>{
                if(e.Source!="wdm-local://app/index.html" || host._dictionary!=this || !host._dictionaryVisible)return;
                try
                {
                    var raw = e.WebMessageAsJson;
                    if(raw.Length>128)return;
                    var request = Json.AsDict(Json.Deserialize(raw));
                    var op = Json.GetString(request,"op");
                    if(op=="wtmDictionarySettings")host.PostJson(new {dictionarySettings=true});
                    if(op=="wtmDictionaryBrowse")host.PostJson(new {dictionaryBrowse=true});
                    if(op=="wtmGeneralSettings")host.PostJson(new {dictionaryGeneral=true});
                    if(op=="sidebar")
                    {
                        // 只记词库分类栏的宽度。窗口位置、大小与缩放均由 WTM 管理。
                        var width = workspace.SidebarWidth;
                        Wdm.Core.PreferenceFile.Write(layout,Json.Serialize(new {SidebarWidth=width}));
                    }
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { System.Diagnostics.Trace.WriteLine(ex.Message); }
            };
        }
        public async Task<string> Configure(UiPalette palette, bool options, object? font, Func<bool> current)
        {
            if(!workspace.Ready)return "false";
            var theme=BaseTheme(palette);
            if(workspace.UiTheme!=theme && !await workspace.TrySetUiThemeAsync(theme))return "false";
            if(!current() || palette!=host.DictionaryPalette)return "false";
            workspace.View.DefaultBackgroundColor=palette["paper"];
            var args=Json.Serialize(new {options,font,colors=palette.Variables});
            return await workspace.View.ExecuteScriptAsync("("+panel+")("+args+")");
        }
        public Task<bool> CanHide() => workspace.CanHideAsync();
        public Task<bool> CanClose() => workspace.CanCloseAsync();
        public void NotifyPhrasesChanged() => workspace.NotifyPhrasesChanged();
        public void Dispose() => workspace.Dispose();
    }
}
