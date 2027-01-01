using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Wtm.Core;

[assembly: AssemblyVersion(WtmInfo.Release + ".0")]
[assembly: AssemblyFileVersion(WtmInfo.Release + ".0")]
[assembly: AssemblyInformationalVersion(WtmInfo.Version)]
[assembly: AssemblyTitle(WtmInfo.Name)]
[assembly: AssemblyProduct(WtmInfo.EnglishName)]
[assembly: AssemblyDescription(WtmInfo.Summary)]

static class WtmInfo
{
    public const string Name = "清风输入法主题管理器";
    public const string EnglishName = "WindInput Theme Manager";
    public const string ShortName = "WTM";
    public const string Release = "0.14.0";
#if WTM_PREVIEW
    public const string Version = Release + "-preview";
    public const string Channel = "Preview";
#else
    public const string Version = Release;
    public const string Channel = "Stable";
#endif
    public const string Tagline = "为清风输入法打造的主题画廊与管理工具。";
    public const string Features = "集主题浏览、预览、试打与收藏管理于一体，支持批量安装、备份与卸载。制作模式支持工程管理、素材浏览、版本对照，以及 TOML、字体与文案编辑。";
    public const string Summary = Tagline + Features;
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int mode);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    internal static RegisteredWaitHandle WatchActivation(WaitHandle signal,Control window,Action activate)
    {
        Action restore = () =>
        {
            if (!window.IsDisposed && window.IsHandleCreated) activate();
        };
        return ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
        {
            try { window.BeginInvoke(restore); }
            catch (InvalidOperationException ex) { Trace.WriteLine(ex.Message); } // Window closed in the meantime.
        }, null, Timeout.Infinite, executeOnlyOnce:false);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        // Answer even without a profile or WebView2. Pipe bytes directly so a
        // WinExe launched by an agent does not depend on the console code page.
        if (args.Length > 0 && args[0] == "--ai")
        {
            Manager Open(bool write)
            {
                WindProgram.DetectForCurrentProcess();
                var (profile,existing) = MachineConfig.CurrentLocation;
                return new Manager(profile,existing,new WindClient(),headless:true,
                    programFile:Application.ExecutablePath, readOnlyProfile:!write);
            }
            using var input = new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false,true),false);
            using var output = new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false));
            return PlanCli.Run(args.Skip(1).ToArray(),WtmInfo.Version,Open,input,output);
        }
        // --open-wtm deliberately shares ordinary startup and window activation.
        if (args.Length > 0 && args[0] == "--run-plan")
        {
            if (args.Length != 2 || !ThemePlans.IsPlanId(args[1])) return 2;
            string? notice = null;
            string? noticeTheme = null;
            try
            {
                WindProgram.DetectForCurrentProcess();
                using var manager = new Manager(MachineConfig.CurrentLocation.Profile, true, new WindClient(), headless:true);
                manager.Plans.ExecutePhrase(args[1], text => {
                    notice = text;
                    try { noticeTheme = manager.GetPref("uiTheme") as string; }
                    catch (Exception e) { Trace.WriteLine(e.Message); }
                });
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                // Release the database and switch gate before briefly displaying the failure.
                if (notice != null && Environment.UserInteractive)
                {
                    try
                    {
                        SetProcessDpiAwarenessContext(new IntPtr(-4));
                        Application.EnableVisualStyles();
                        using var tip = new PlanNotice(notice, noticeTheme);
                        using var loop = new ApplicationContext();
                        tip.FormClosed += (_, _) => loop.ExitThread();
                        tip.ShowNotice();
                        Application.Run(loop);
                    }
                    catch (Exception display) { Trace.WriteLine(display.Message); }
                }
                return 1;
            }
        }
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string key;
        try { key = WtmData.WindowKey(MachineConfig.CurrentLocation.Profile); }
        catch (Exception ex)
        {
            MessageBox.Show(ex.GetBaseException().Message, WtmInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, key + ".Activate");
        using var gate = new Mutex(true, key, out bool first);
        if (!first)
        {
            activate.Set();
            return 0;
        }
        using var window = new MainWindow();
        RegisteredWaitHandle? listener = null;
        window.Shown += (_, _) => listener = WatchActivation(activate,window,() =>
        {
            if (IsIconic(window.Handle)) ShowWindow(window.Handle, 9);
            SetForegroundWindow(window.Handle);
        });
        try { Application.Run(window); }
        finally { listener?.Unregister(null); }
        return Environment.ExitCode;
    }
}

sealed partial class MainWindow : Form, IBackendEvents, IDictionaryHost
{
    // 只作用于 WTM 的本地渲染器。即使运行时忽略启动参数，页面仍受本地资源白名单和 CSP 限制。
    private const string OfflineArguments =
        "--disable-background-networking --disable-component-update --host-resolver-rules=\"MAP * ~NOTFOUND\"";
    private const string CaptionText = WtmInfo.Name + " · " + WtmInfo.ShortName + "  " + WtmInfo.Version;

    private readonly string root = AppDomain.CurrentDomain.BaseDirectory;
    private readonly WebView2 web = new();
    private readonly PageAssets _files;
    private readonly LocalAssetServer _assets;
    private readonly BackendDispatcher _backend;
    private readonly DictionaryController _dictionary;
    private volatile bool closing;
    private bool _navigating;
    private bool _fitted;
    private bool ready;
    private bool allowClose, checkingDraft;
    private bool _roomWindow;
    private bool _roomEndedDuringShutdown;
    private TaskCompletionSource<string?>? _shutdown;

    public MainWindow()
    {
        Text = CaptionText;
        var windowIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon = windowIcon;
        Disposed += (_, _) => windowIcon?.Dispose();
        StartPosition = FormStartPosition.Manual;
        Opacity = 0;
        BackColor = Color.FromArgb(229, 233, 240);
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        Bounds = new Rectangle(work.Left + work.Width / 4, work.Top + work.Height / 4, work.Width / 2, work.Height / 2);
        web.Dock = DockStyle.Fill;
        web.DefaultBackgroundColor = BackColor;
        Controls.Add(web);
        InitializeTitleBar();
        _files = new PageAssets(root);
        _assets = new LocalAssetServer(web);
        _backend = new BackendDispatcher(this);
        _dictionary = new DictionaryController(this, web, _files);
        Disposed += (_, _) => _dictionary.Dispose();

        Shown += OnOpen;
        FormClosing += OnClose;
        Deactivate += (_, _) => RoomFocus(false);
        Activated += (_, _) => RoomFocus(true);
        FormClosed += (_, _) =>
        {
            PostJson(new { backendStopped = true });
            closing = true;
            _watch.Dispose();
            _assets.Close();
            _backend.Stop();
        };
    }

    private bool _roomFocused = true;

    private void RoomFocus(bool active)
    {
        _roomFocused = active;
        if (!_roomWindow || closing || _shutdown != null) return;
        _backend.Request(-2, "roomFocus", new Dictionary<string, object?> { ["active"] = active });
    }

    // Called on the UI thread before the corresponding request's reply.
    private void SetRoomActive(bool active)
    {
        // roomOpen can already be queued when shutdown starts. Observe the
        // actual transition, including replies delivered inside the timeout prompt.
        if (_shutdown != null && _roomWindow && !active) _roomEndedDuringShutdown = true;
        bool opened = active && !_roomWindow;
        _roomWindow = active;
        if (opened && !_roomFocused) RoomFocus(false);
    }

    private void Reveal()
    {
        if (!_fitted || !ready || closing || Opacity == 1) return;
        Opacity = 1;
    }

    private async void OnClose(object? sender, FormClosingEventArgs e)
    {
        // 系统结束会话时不能先取消再异步 Close，否则 Windows 会收到关机否决。
        // 后台退出时 Manager.Dispose 仍会恢复试打。正在写入的词库须等写入结束。
        if (_dictionary.Saving) { e.Cancel = true; return; }
        if (e.CloseReason != CloseReason.UserClosing) return;
        if (allowClose || !_backend.IsRunning) return;
        e.Cancel = true;
        if (_shutdown != null || checkingDraft) return;
        if (_dictionary.Visible)
        {
            checkingDraft = true;
            try { if (!await _dictionary.CanClose()) return; }
            finally { checkingDraft = false; }
        }
        if (ready)
        {
            checkingDraft = true;
            try
            {
                if (web.CoreWebView2 is { } core)
                {
                    var check = core.ExecuteScriptAsync("window.wtmWindow?.guardWindowClose()");
                    if (await Task.WhenAny(check, Task.Delay(3000)) == check)
                    {
                        if (await check == "true") return;
                    }
                    else _ = check.ContinueWith(t => Trace.WriteLine(t.Exception), TaskContinuationOptions.OnlyOnFaulted);
                }
            }
            catch (Exception ex)
            {
                // An unavailable renderer must not prevent trial restoration and shutdown.
                Trace.WriteLine(ex.Message);
            }
            finally { checkingDraft = false; }
        }
        await ShutdownWindow();
    }

    private async Task ShutdownWindow()
    {
        if (_shutdown != null || closing) return;
        try { await ConfirmShutdown(); }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            if (closing || IsDisposed) return;
            CancelShutdown("退出未完成，请重试。");
        }
    }

    private void CancelShutdown(string failure)
    {
        _shutdown = null;
        allowClose = false;
        Enabled = true;
        if (_roomEndedDuringShutdown && !_roomWindow) PostJson(new { roomEnded = true });
        else PostJson(new { shutdownError = failure });
    }

    private async Task ConfirmShutdown()
    {
        _roomEndedDuringShutdown = false;
        _shutdown = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enabled = false;
        string? failure = null;
        try
        {
            var shutdown = _shutdown;
            if (!_backend.RequestShutdown(shutdown))
                throw new InvalidOperationException("主题库后台已退出。");
            var response = shutdown.Task;
            var done = await Task.WhenAny(response, Task.Delay(35000));
            failure = done == response ? response.Result : "清风长时间未响应。";
        }
        catch (Exception ex) { failure = ex.Message; }
        if (closing) return;
        if (failure != null)
        {
            Enabled = true;
            if (MessageBox.Show(this,
                    $"未能确认试打恢复结果。\n{failure}\n\n仍然退出？下次启动会保留未完成的试打记录。",
                    CaptionText, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes)
            {
                CancelShutdown(failure);
                return;
            }
        }
        allowClose = true;
        BeginInvoke((Action)Close);
    }

    private void FitWindow(double scale)
    {
        var work = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(work.Width, (int)(830 * scale)), Math.Min(work.Height, (int)(560 * scale)));
        Size = new Size(Math.Min((int)(work.Width * 0.93), (int)(1340 * scale)), Math.Min((int)(work.Height * 0.92), (int)(865 * scale)));
        Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
    }

    private void ReportError(string text)
    {
        if (closing) return;
        Opacity = 1;
        allowClose = true;
        MessageBox.Show(this, text, CaptionText, MessageBoxButtons.OK, MessageBoxIcon.Error);
        Close();
    }

    private async void OnOpen(object? sender, EventArgs e)
    {
        try
        {
            var browser = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                WtmInfo.ShortName, WtmInfo.Channel, "WebView2");
            _backend.Start();
            // 仅注册到此 WebView2 环境。使用专用地址避免浏览器对虚拟 HTTPS 站点预连接。
            static CoreWebView2CustomSchemeRegistration Register(string origin) => new(new Uri(origin).Scheme)
            {
                HasAuthorityComponent = true,
                TreatAsSecure = true,
                AllowedOrigins = new List<string> { origin }
            };
            // 环境创建后不能再追加协议。这里只登记来源，词库组件仍在启用时加载。
            var options = new CoreWebView2EnvironmentOptions(customSchemeRegistrations: new()
                { Register(Works.LocalOrigin), Register(DictionaryController.Origin) })
            {
                AdditionalBrowserArguments = OfflineArguments,
                IsCustomCrashReportingEnabled = true
            };
            var env = await CoreWebView2Environment.CreateAsync(null, browser, options);
            if (closing) return;
            await web.EnsureCoreWebView2Async(env);
            if (closing || web.IsDisposed) return;
            ConfigureBrowser(web.CoreWebView2);
            RefreshUI("{}");
#if WTM_PREVIEW
            _watch.Tick += CheckFiles;
            _watch.Start();
#endif
        }
        catch (Exception ex) { ReportError("无法打开主题库。\n" + ex.Message); }
    }

    private void ConfigureBrowser(CoreWebView2 core)
    {
        web.AllowExternalDrop = true;
        _assets.Attach(core);
        // 仅渲染内存中的界面和登记过的本机图片。实际网站交给默认浏览器。
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.DownloadStarting += (_, a) => a.Cancel = true;
        core.FrameNavigationStarting += (_, a) => a.Cancel = true;
        web.ZoomFactor = 1.0;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.NewWindowRequested += (_, a) => a.Handled = true;
        core.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
        core.NavigationStarting += (_, a) => { a.Cancel = _navigating || a.Uri != LocalAssetServer.PageUrl; if (!a.Cancel) _navigating = true; };
        core.WebMessageReceived += OnMessage;
        core.ProcessFailed += (_, _) =>
        {
            // A roomOpen already in the queue may not have replied yet.
            if (!closing && _shutdown == null) _backend.Request(-2, "roomExit", new());
        };
        core.NavigationCompleted += (_, args) => OnPageReady(core, args);
    }

    private async void OnPageReady(CoreWebView2 core, CoreWebView2NavigationCompletedEventArgs a)
    {
        try
        {
            if (closing) return;
            if (!a.IsSuccess) { ReportError("界面加载失败 " + a.WebErrorStatus); return; }
            _pageLoaded = true;
            if (_fitted) return;
            var raw = await core.ExecuteScriptAsync("window.devicePixelRatio");
            if (closing) return;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio) || ratio < 0.5 || ratio > 5)
                using (var g = CreateGraphics()) ratio = g.DpiX / 96.0;
            if (WindowState == FormWindowState.Normal) FitWindow(ratio);
            _fitted = true;
            Reveal();
            await Task.Delay(1800);
            ready = true;
            Reveal();
        }
        catch (Exception ex) { if (!closing) ReportError("界面初始化失败。\n" + ex.Message); }
    }

    bool IDictionaryHost.Closing => closing;
    bool IDictionaryHost.ShutdownPending => _shutdown != null;
    bool IDictionaryHost.CheckingDraft => checkingDraft;
    bool IDictionaryHost.RoomActive => _roomWindow;
    UiPalette IDictionaryHost.Palette => _palettes[_windowTheme ?? Manager.UiThemes[0]];
    void IDictionaryHost.RequestShutdown(Func<bool> stillCurrent) =>
        RunUi(() => { if (stillCurrent()) _ = ShutdownWindow(); }, defer: true);

    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 450 };
    private bool _reloading;
    private bool _pageLoaded;
    private string _restoreState = "{}";
    private string _styleStamp = "";
    private string _pageStamp = "";

    private string Styles()
    {
        var palettes = UiPalette.Read();
        var css = _files.Styles(palettes);
        _palettes = palettes;
        if (_windowTheme != null) SetWindowTheme(_windowTheme);
        return css;
    }

    private void RefreshUI(string state)
    {
        var mark = _files.PageStamp();
        var sheet = _files.StyleStamp();
        var content = _files.Build(state, Styles());
        _navigating = false;
        _assets.SetPage(content.Html, content.Modules, content.Backgrounds);
        _restoreState = state;
        _pageLoaded = false;
        ready = false;
        web.CoreWebView2.Navigate(LocalAssetServer.PageUrl);
        _assets.ClearThumbnails();
        _pageStamp = mark;
        _styleStamp = sheet;
    }

    private async void CheckFiles(object? sender, EventArgs e)
    {
        if (closing || _reloading || _shutdown != null || !_pageLoaded || _dictionary.Visible || _roomWindow) return;
        _reloading = true;
        try
        {
            var mark = _files.StyleStamp();
            if (mark != _styleStamp)
            {
                await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('style').textContent=" + Json.Serialize(Styles()));
                _styleStamp = mark;
            }
            if (_files.PageStamp() != _pageStamp)
            {
                // HTML 已加载但模块语法错误时没有窗口接口。沿用上次位置，等脚本改动后重试。
                // 有接口的页面仍须等初始化完成，且尊重编辑、试打等操作返回的 null。
                var state = await web.CoreWebView2.ExecuteScriptAsync("window.wtmWindow ? window.wtmWindow.previewState() : false");
                if (state == "false") state = _restoreState;
                else if (!ready || state == "null") return;
                if (!closing && _shutdown == null && !_dictionary.Visible && !_roomWindow) RefreshUI(state);
            }
        }
        catch (Exception ex) { Trace.WriteLine(ex.Message); }
        finally { _reloading = false; }
    }
}
