using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;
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
    public const string Release = "0.11.0";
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
                MainWindow.DetectWind();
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
                MainWindow.DetectWind();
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

sealed partial class MainWindow : Form
{
    private const string PageUrl = Works.LocalOrigin + "/index.html";
    private const string ScriptUrl = Works.LocalOrigin + "/desktop/app.js";
    private byte[] _page = Array.Empty<byte>();
    private byte[] _script = Array.Empty<byte>();
    private const string ImageHost = Works.MediaUrl;
    private const string PreviewHost = Works.LocalOrigin + "/previews/";
    // Only immutable gallery PNGs are exposed, by per-window opaque URLs.
    // The UI thread owns both the byte budget and all WebView2 lookups.
    private readonly Dictionary<string,byte[]> _thumbnails = new(StringComparer.Ordinal);
    private readonly Queue<string> _thumbnailOrder = new();
    private long _thumbnailBytes;
    // 只作用于 WTM 的本地渲染器。即使运行时忽略启动参数，页面仍受本地资源白名单和 CSP 限制。
    private const string OfflineArguments =
        "--disable-background-networking --disable-component-update --host-resolver-rules=\"MAP * ~NOTFOUND\"";
    private const string CaptionText = WtmInfo.Name + " · " + WtmInfo.ShortName + "  " + WtmInfo.Version;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private readonly string root = AppDomain.CurrentDomain.BaseDirectory;
    private readonly Dictionary<string, string> _photos = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _photoReads = new(3);
    private readonly WebView2 web = new();
    private readonly BlockingCollection<(int Id, string Op, Dictionary<string, object?> Args, TaskCompletionSource<string?>? Shutdown)> _queue = new();
    private bool _accepting = true;
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 450 };

    private Manager? _manager;
    private Thread? _worker;
    private volatile bool closing;
    private bool _navigating;
    private bool _fitted;
    private bool ready;
    private bool allowClose, checkingDraft;
    private bool _roomWindow;
    private bool _reloading;
    private string _styleStamp = "";
    private string _pageStamp = "";
    private TaskCompletionSource<string?>? _shutdown;

    public MainWindow()
    {
        Text = CaptionText;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.Manual;
        Opacity = 0;
        BackColor = Color.FromArgb(229, 233, 240);
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        Bounds = new Rectangle(work.Left + work.Width / 4, work.Top + work.Height / 4, work.Width / 2, work.Height / 2);
        web.Dock = DockStyle.Fill;
        web.DefaultBackgroundColor = BackColor;
        Controls.Add(web);
        InitializeTitleBar();
        InitializeDictionary();

        Shown += OnOpen;
        FormClosing += OnClose;
        Deactivate += (_, _) => RoomFocus(false);
        Activated += (_, _) => RoomFocus(true);
        FormClosed += (_, _) =>
        {
            closing = true;
            _watch.Dispose();
            StopQueue();
            if (_worker == null) _queue.Dispose();
            else if (!_worker.Join(3000)) Trace.WriteLine("后台操作尚未结束，资源由后台线程释放。");
        };
    }

    private void Reveal()
    {
        if (!_fitted || !ready || closing || Opacity == 1) return;
        Opacity = 1;
    }

    private void DragPhoto(int id, string path)
    {
        try
        {
            if (!File.Exists(path)) throw new IOException("图片已移除，请刷新。");
            var data = new DataObject();
            data.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
            if (GetAsyncKeyState(0x01) < 0)
                DoDragDrop(data, DragDropEffects.Copy);
            PostJson(new { id, data = true });
        }
        catch (Exception ex)
        {
            PostJson(new { id, error = ex.Message });
        }
    }

    private void PostThumbnail(int id,byte[] png)
    {
        const long limit = 24 * PreviewCache.MB;
        if (png.LongLength > limit)
        {
            PostJson(new { id, error = "画廊预览图过大。" });
            return;
        }
        var expired = new List<string>();
        while (_thumbnailOrder.Count > 0 && (_thumbnailOrder.Count >= 128 || _thumbnailBytes + png.Length > limit))
        {
            string old = _thumbnailOrder.Dequeue();
            _thumbnailBytes -= _thumbnails[old].Length;
            _thumbnails.Remove(old);
            expired.Add(old);
        }
        var url = PreviewHost + Guid.NewGuid().ToString("N");
        _thumbnails.Add(url,png);
        _thumbnailOrder.Enqueue(url);
        _thumbnailBytes += png.Length;
        PostJson(new { id, data = url, expiredPreviews = expired });
    }

    private void ClearThumbnails()
    {
        _thumbnails.Clear();
        _thumbnailOrder.Clear();
        _thumbnailBytes = 0;
    }

    private async void OnResource(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try { await ServeResource(e); }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            DenyResource(e);
        }
    }

    private void DenyResource(CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (closing || web.IsDisposed) return;
        try { e.Response = web.CoreWebView2.Environment.CreateWebResourceResponse(null, 500, "Offline", "Cache-Control: no-store"); }
        catch (Exception ex) { Trace.WriteLine(ex.Message); }
    }

    private async Task ServeResource(CoreWebView2WebResourceRequestedEventArgs e)
    {
        var env = web.CoreWebView2.Environment;
        var uri = e.Request.Uri;
        if (e.Request.Method == "GET" && e.ResourceContext == CoreWebView2WebResourceContext.Image
            && _thumbnails.TryGetValue(uri,out var thumbnail))
        {
            e.Response = env.CreateWebResourceResponse(new MemoryStream(thumbnail,writable:false),200,"OK",
                "Content-Type: image/png\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
            return;
        }
        if (e.Request.Method != "GET" || (uri != PageUrl && uri != ScriptUrl && !uri.StartsWith(ImageHost, StringComparison.Ordinal)))
        {
            e.Response = env.CreateWebResourceResponse(null, 403, "Offline", "Cache-Control: no-store");
            return;
        }
        if (uri == PageUrl && e.ResourceContext == CoreWebView2WebResourceContext.Document)
        {
            e.Response = env.CreateWebResourceResponse(new MemoryStream(_page, writable:false), 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nX-DNS-Prefetch-Control: off\r\nReferrer-Policy: no-referrer");
            return;
        }
        if (uri == ScriptUrl && e.ResourceContext == CoreWebView2WebResourceContext.Script)
        {
            e.Response = env.CreateWebResourceResponse(new MemoryStream(_script, writable:false), 200, "OK",
                "Content-Type: application/javascript; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
            return;
        }
        if (e.ResourceContext != CoreWebView2WebResourceContext.Image || !_photos.TryGetValue(uri, out var path))
        {
            e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store");
            return;
        }
        var extension = Path.GetExtension(path).ToLowerInvariant().TrimStart('.');
        var suffix = extension switch
        {
            "jpg" => "jpeg", "svg" => "svg+xml", "ico" => "x-icon",
            "png" or "webp" or "jpeg" or "gif" or "avif" or "bmp" => extension,
            _ => null
        };
        if (suffix == null)
        {
            e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store");
            return;
        }

        // WebView2 may retain a response stream beyond the request. Give it a
        // snapshot, never an open handle to a file in the creator's workspace.
        var deferral = e.GetDeferral();
        try
        {
            byte[]? bytes = null;
            await _photoReads.WaitAsync();
            try
            {
                if (closing || web.IsDisposed) return;
                if (_photos.TryGetValue(uri,out var listed) && listed == path)
                    bytes = await Task.Run(() => PathUtil.ReadDirectBytes(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Trace.WriteLine(ex.Message);
            }
            finally { _photoReads.Release(); }
            if (closing || web.IsDisposed) return;
            e.Response = bytes == null || !_photos.TryGetValue(uri,out var current) || current != path
                ? env.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store")
                : env.CreateWebResourceResponse(new MemoryStream(bytes, writable:false), 200, "OK",
                    $"Content-Type: image/{suffix}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:");
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            DenyResource(e);
        }
        finally
        {
            try { deferral.Complete(); }
            catch (Exception ex) { Trace.WriteLine(ex.Message); }
        }
    }

    private void StopQueue()
    {
        lock (_queue)
        {
            if (!_accepting) return;
            _accepting = false;
            _queue.CompleteAdding();
        }
    }

    private bool Enqueue(int id, string op, Dictionary<string, object?> args, TaskCompletionSource<string?>? shutdown = null)
    {
        lock (_queue)
        {
            if (!_accepting || closing) return false;
            _queue.Add((id, op, args, shutdown));
            return true;
        }
    }

    private void RoomFocus(bool active)
    {
        if (!_roomWindow || closing || _shutdown != null) return;
        Enqueue(-2, "roomFocus", new Dictionary<string, object?> { ["active"] = active });
    }

    private void PostJson(object payload)
    {
        if (closing || IsDisposed) return;
        var json = Json.Serialize(payload);
        RunUi(() =>
        {
            try { web.CoreWebView2?.PostWebMessageAsJson(json); }
            catch (Exception ex) when (ex is COMException or InvalidOperationException) { Trace.WriteLine(ex.Message); }
        });
    }

    private void RunUi(Action action)
    {
        if (closing || IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke((Action)(() => { if (!closing && !IsDisposed) action(); })); }
            catch (InvalidOperationException ex) { Trace.WriteLine(ex.Message); }
        }
        else action();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int processId);

    private static string? ProcessImage(int id)
    {
        // Reading the executable path does not require module enumeration or VM read access.
        const uint queryLimitedInformation = 0x1000;
        using var handle = OpenProcess(queryLimitedInformation, false, id);
        if (handle.IsInvalid) return null;
        int size = 32768;
        var path = new StringBuilder(size);
        return QueryFullProcessImageName(handle, 0, path, ref size) ? path.ToString() : null;
    }

    private static int? PipeServerId(string name)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.None,
                System.Security.Principal.TokenImpersonationLevel.Identification);
            client.Connect(50);
            return GetNamedPipeServerProcessId(client.SafePipeHandle, out int id) ? id : null;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static void DetectWind()
    {
        var candidates = Process.GetProcessesByName("wind_input");
        try
        {
            // A portable test installation and the daily one can be running together.
            // Only in that case inspect the local control pipe, without sending a command.
            int? server = candidates.Length > 1 ? PipeServerId(WindClient.PipeName) : null;
            foreach (var proc in candidates)
            {
                if (server.HasValue && proc.Id != server.Value) continue;
                try
                {
                    var exe = ProcessImage(proc.Id) ?? proc.MainModule?.FileName;
                    if (string.Equals(Path.GetFileName(exe), "wind_input.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe))
                    {
                        Environment.SetEnvironmentVariable("WTM_WIND", exe);
                        return;
                    }
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
                {
                    // The process may already have exited. Keep the default or user-specified path.
                }
            }
        }
        finally { foreach (var proc in candidates) proc.Dispose(); }
    }

    private static void TraceRequestError(Exception error)
    {
        Trace.WriteLine(error);
        if (error is System.Net.WebException network)
        {
            try { network.Response?.Dispose(); }
            catch (Exception closeError) { Trace.WriteLine(closeError.Message); }
        }
    }

    private void StartBackend()
    {
        var worker = new Thread(() =>
        {
            bool checkingMarket = false;
            try
            {
                DetectWind();
                var (profile, existing) = MachineConfig.CurrentLocation;
                _manager = new Manager(profile, existing, new WindClient(), programFile: Application.ExecutablePath);
                foreach (var (id, op, args, shutdown) in _queue.GetConsumingEnumerable())
                {
                    if (closing) break;
                    var reply = new Dictionary<string, object?> { ["id"] = id };
                    try
                    {
                        if (op == "checkThemeUpdates")
                        {
                            if (checkingMarket) throw new InvalidOperationException("正在检查主题更新。");
                            checkingMarket = true;
                            // Fetch without blocking the manager. Return to its queue for all SQLite access.
                            ThreadPool.QueueUserWorkItem(_ =>
                            {
                                MarketCatalog? catalog = null;
                                try
                                {
                                    catalog = MarketCatalog.Fetch();
                                }
                                catch (Exception ex) { TraceRequestError(ex); }
                                RunUi(() =>
                                {
                                    if (!closing && _shutdown == null)
                                        Enqueue(id, "marketFetched", new() { ["catalog"] = catalog });
                                });
                            });
                            continue;
                        }
                        if (op == "marketFetched" && args.TryGetValue("catalog",out var resultCatalog)
                            && (resultCatalog == null || resultCatalog is MarketCatalog))
                        {
                            checkingMarket = false;
                            if (resultCatalog is not MarketCatalog catalog)
                                throw new InvalidOperationException("未能获取完整的主题市场目录，请稍后重试。");
                            try { PostJson(new { id, data = _manager.SaveMarket(catalog) }); }
                            catch (Exception ex)
                            {
                                TraceRequestError(ex);
                                PostJson(new { id, error = "未能保存主题目录，请检查本地存储后重试。" });
                            }
                            continue;
                        }
                        if (op == "checkUpdate")
                        {
                            var ver = Json.GetString(args, "version") ?? WtmInfo.Version;
                            ThreadPool.QueueUserWorkItem(_ =>
                            {
                                try
                                {
                                    var result = Manager.ReleaseFetcher(ver);
                                    PostJson(new { id, data = result });
                                }
                                catch (Exception ex)
                                {
                                    TraceRequestError(ex);
                                    PostJson(new { id, error = "暂时无法获取版本信息，请稍后重试，或打开版本记录查看。" });
                                }
                            });
                            continue;
                        }

                        if (op is "examples" or "sampleWindows")
                        {
                            if (!ExternalPreview.Available || (op == "examples" && _manager.Settings()["tools"] is not true))
                                throw new InvalidOperationException("当前工程没有配置隔离预览工具。");
                            if (_manager.Room.Original != null)
                                throw new InvalidOperationException("请先退出临时试打。");
                            var key = Json.GetString(args, "key") ?? "";
                            if (!_manager.Items.TryGetValue(key, out var item))
                                throw new InvalidOperationException("请刷新主题库后重试。");
                            string? source = null;
                            if (!_manager.IsInstalled(key))
                            {
                                if (!_manager.Creator || op == "examples" || Json.AsDict(item["project"]) is not { } project)
                                    throw new InvalidOperationException("请先安装主题。");
                                source = _manager.Layout.Resolve(Json.GetString(project, "path") ?? "");
                            }
                            else if (item["builtin"] is not true)
                                source = WindClient.InstalledPath(_manager.Wind.UserThemesDir, key);
                            var scene = op == "examples" ? "examples" : Json.GetString(args,"scene") ?? "";
                            _manager.Examples.Submit(id, item, args, PostJson, source, scene, _manager.Wind.FontPrefs,
                                _manager.Previews, _manager.Wind.EngineStamp);
                            continue;
                        }

                        var data = _manager.Request(op, args, binaryGallery:true);
                        if (op is "savePhraseEdit" or "deleteThemePhrase" or "importPhrase" or "changeLaunchPhrase"
                            or "linkPlan" or "deletePlan" or "repairPlanPaths")
                            RunUi(() => _dictionary?.NotifyPhrasesChanged());
                        if (op == "openDictionary" && data is string profilePath)
                        {
                            var install = Path.GetDirectoryName(_manager.Wind.ProgramPath);
                            var user = Path.GetDirectoryName(_manager.Wind.UserThemesDir.TrimEnd('\\'));
                            RunUi(() => OpenDictionary(id, profilePath, install, user));
                            continue;
                        }
                        if (op == "preview" && data is byte[] png)
                        {
                            RunUi(() => PostThumbnail(id,png));
                            continue;
                        }
                        if (op is "settings" or "clearPreviews") RunUi(ClearThumbnails);

                        if (op == "dragPhoto" && data is string dragPath)
                        {
                            RunUi(() =>
                            {
                                if (!closing && _shutdown == null) DragPhoto(id, dragPath);
                            });
                            continue;
                        }

                        if (op is "refresh" or "settings")
                            RunUi(() => _photos.Clear());

                        if (op is "sourceIndex" or "photoIndex" && data is Dictionary<string, object?> indexDict
                            && indexDict.TryGetValue("files", out var filesObj) && filesObj is Dictionary<string, string> fileMap)
                        {
                            var copy = new Dictionary<string, string>(fileMap, StringComparer.Ordinal);
                            indexDict.Remove("files");
                            RunUi(() =>
                            {
                                foreach (var kv in copy) _photos[ImageHost + kv.Key] = kv.Value;
                            });
                        }

                        if (op is "album" or "preview" or "recordLinks")
                        {
                            var albFiles = _manager.GetAlbumFiles(Json.GetString(args, "key"));
                            if (albFiles != null)
                            {
                                var copy = new Dictionary<string, string>(albFiles, StringComparer.Ordinal);
                                RunUi(() =>
                                {
                                    foreach (var kv in copy) _photos[ImageHost + kv.Key] = kv.Value;
                                });
                            }
                        }

                        reply["data"] = data;
                    }
                    catch (Exception ex)
                    {
                        reply["error"] = Manager.FriendlyError(ex);
                        if (ex is ProjectConflictException) reply["code"] = "projectConflict";
                        else if (ex is PackageSyncException) reply["code"] = "packageSync";
                    }

                    if (shutdown != null)
                    {
                        var err = reply.TryGetValue("error", out var eo) ? eo as string : null;
                        shutdown.TrySetResult(err);
                        continue;
                    }

                    PostJson(reply);
                }
            }
            catch (Exception ex)
            {
                RunUi(() => ReportError("主题库后台意外退出，请重新打开。\n" + ex.Message));
            }
            finally
            {
                // Only the consumer may release the manager: a timed-out UI
                // join does not mean its SQLite or trial operations have ended.
                StopQueue();
                try { _manager?.Dispose(); }
                catch (Exception ex) { Trace.WriteLine(ex); }
                _queue.Dispose();
            }
        })
        {
            IsBackground = true,
            Name = "WTM-Backend"
        };
        // Recycle.SendToRecycleBin uses the shell's apartment-threaded IFileOperation.
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        _worker = worker;
    }

    private async void OnClose(object? sender, FormClosingEventArgs e)
    {
        // 系统结束会话时不能先取消再异步 Close，否则 Windows 会收到关机否决。
        // 后台退出时 Manager.Dispose 仍会恢复试打。正在写入的词库须等写入结束。
        if (_dictionary?.Saving == true) { e.Cancel = true; return; }
        if (e.CloseReason != CloseReason.UserClosing) return;
        if (allowClose || _worker == null || !_worker.IsAlive) return;
        e.Cancel = true;
        if (_shutdown != null || checkingDraft) return;
        if (_dictionaryVisible && _dictionary != null)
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
                    var check = core.ExecuteScriptAsync("typeof guardWindowClose==='function' && guardWindowClose()");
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
            _shutdown = null;
            allowClose = false;
            Enabled = true;
            PostJson(new { shutdownError = "退出未完成，请重试。" });
        }
    }

    private async Task ConfirmShutdown()
    {
        _shutdown = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enabled = false;
        string? failure = null;
        try
        {
            if (!Enqueue(-1, "shutdown", new(), _shutdown))
                throw new InvalidOperationException("主题库后台已退出。");
            var response = _shutdown.Task;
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
                _shutdown = null;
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

    private string ReadAsset(string file) =>
        File.ReadAllText(Path.Combine(root, "desktop", file), Encoding.UTF8);

    private string Stamp(params string[] files)
    {
        var sb = new StringBuilder();
        foreach (var name in files)
        {
            var fi = new FileInfo(Path.Combine(root, "desktop", name));
            sb.Append(fi.LastWriteTimeUtc.Ticks).Append(':').Append(fi.Length).Append(',');
        }
        return sb.ToString();
    }

    private string StyleStamp() => Stamp(UiPalette.FileName, "design.css", "style.css", "works.css", "reader.css", "config.css", "mode.css", "batch.css", "navigation.css", "group.css", "room.css", "cartridge.css");
    private string PageStamp() => Stamp("index.html", "typography.js", "app.js", "works.js", "markdown-it.min.js", "reader.js", "config.js", "mode.js", "preferences.js", "batch.js", "navigation.js", "group.js", "phrases.js", "plans.js", "plan-insights.js", "room.js", "brand.png");
    private string Styles()
    {
        var palettes = UiPalette.Read();
        var css = string.Concat(palettes.Values.Select(p => p.Css)) +
            ReadAsset("design.css") + ReadAsset("style.css") + ReadAsset("works.css") + ReadAsset("reader.css") + ReadAsset("config.css") + ReadAsset("mode.css") +
            ReadAsset("batch.css") + ReadAsset("navigation.css") + ReadAsset("group.css") + ReadAsset("room.css") + ReadAsset("cartridge.css");
        _palettes = palettes;
        if (_windowTheme != null) SetWindowTheme(_windowTheme);
        return css;
    }

    // Match only the original template. Text from a script or an asset must
    // never be interpreted as another placeholder or as part of the HTML.
    private static string Expand(string template, Dictionary<string,string> fields) =>
        Regex.Replace(template, string.Join("|", fields.Keys.Select(Regex.Escape)), m => fields[m.Value]);

    private void RefreshUI(string state)
    {
        var mark = PageStamp();
        var sheet = StyleStamp();
        var logo = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(root, "desktop", "brand.png")));
        var product = new Dictionary<string,string>
        {
            ["{{WTM_NAME}}"] = WtmInfo.Name,
            ["{{WTM_EN}}"] = WtmInfo.EnglishName,
            ["{{WTM_SHORT}}"] = WtmInfo.ShortName,
            ["{{WTM_VERSION}}"] = WtmInfo.Version,
            ["{{WTM_SUMMARY}}"] = WtmInfo.Tagline + "<br>" + WtmInfo.Features
        };
        var script = "'use strict';\n" + ReadAsset("typography.js") + "\n" + Expand(ReadAsset("app.js"), new()
        {
            ["/*ROOM_JS*/"] = ReadAsset("room.js"),
            ["/*GROUP_JS*/"] = ReadAsset("group.js"),
            ["/*PHRASES_JS*/"] = ReadAsset("phrases.js"),
            ["/*PLANS_JS*/"] = ReadAsset("plan-insights.js") + "\n" + ReadAsset("plans.js"),
            ["/*NAVIGATION_JS*/"] = ReadAsset("navigation.js"),
            ["/*BATCH_JS*/"] = ReadAsset("batch.js"),
            ["/*WORKS_JS*/"] = ReadAsset("works.js") + "\n" + ReadAsset("markdown-it.min.js") + "\n" + ReadAsset("reader.js") + "\n" + ReadAsset("config.js"),
            ["/*MODE_JS*/"] = Expand(ReadAsset("mode.js"), new() { ["/*PREFERENCES*/"] = Expand(ReadAsset("preferences.js"), product) })
        });
        var page = Expand(ReadAsset("index.html"), new Dictionary<string,string>(product)
        {
            ["APP_LOGO"] = logo,
            ["/*APP_CSS*/"] = Styles(),
            ["RESTORE_STATE"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(state))
        });
        _navigating = false;
        _page = Encoding.UTF8.GetBytes(page);
        _script = Encoding.UTF8.GetBytes(script);
        web.CoreWebView2.Navigate(PageUrl);
        ClearThumbnails();
        _pageStamp = mark;
        _styleStamp = sheet;
    }

    private async void CheckFiles(object? sender, EventArgs e)
    {
        if (closing || _reloading || _shutdown != null || !ready || _dictionaryVisible) return;
        _reloading = true;
        try
        {
            var mark = StyleStamp();
            if (mark != _styleStamp)
            {
                await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('style').textContent=" + Json.Serialize(Styles()));
                _styleStamp = mark;
            }
            if (PageStamp() != _pageStamp)
            {
                var state = await web.CoreWebView2.ExecuteScriptAsync("typeof previewState==='function'?previewState():{}");
                if (state != "null" && !closing) RefreshUI(state);
            }
        }
        catch (Exception ex) { Trace.WriteLine(ex.Message); }
        finally { _reloading = false; }
    }

    private async void OnOpen(object? sender, EventArgs e)
    {
        try
        {
            var browser = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                WtmInfo.ShortName, WtmInfo.Channel, "WebView2");
            StartBackend();
            // 仅注册到此 WebView2 环境。使用专用地址避免浏览器对虚拟 HTTPS 站点预连接。
            var local = new CoreWebView2CustomSchemeRegistration(new Uri(PageUrl).Scheme)
            {
                HasAuthorityComponent = true,
                TreatAsSecure = true,
                AllowedOrigins = new List<string> { Works.LocalOrigin }
            };
            var options = new CoreWebView2EnvironmentOptions(customSchemeRegistrations: new() { local })
            {
                AdditionalBrowserArguments = OfflineArguments,
                IsCustomCrashReportingEnabled = true
            };
            var env = await CoreWebView2Environment.CreateAsync(null, browser, options);
            if (closing) return;
            await web.EnsureCoreWebView2Async(env);
            if (closing || web.IsDisposed) return;
            web.AllowExternalDrop = true;
            var core = web.CoreWebView2;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnResource;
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
            core.NavigationStarting += (_, a) => { a.Cancel = _navigating || a.Uri != PageUrl; if (!a.Cancel) _navigating = true; };
            core.WebMessageReceived += OnMessage;
            core.ProcessFailed += (_, _) =>
            {
                if (_roomWindow && !closing && _shutdown == null)
                {
                    _roomWindow = false;
                    Enqueue(-2, "roomExit", new());
                }
            };
            core.NavigationCompleted += async (_, a) =>
            {
                try
                {
                    if (closing) return;
                    if (!a.IsSuccess) { ReportError("界面加载失败 " + a.WebErrorStatus); return; }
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
            };
            RefreshUI("{}");
#if WTM_PREVIEW
            _watch.Tick += CheckFiles;
            _watch.Start();
#endif
        }
        catch (Exception ex) { ReportError("无法打开主题库。\n" + ex.Message); }
    }

    private async Task PickPathAsync(int id, string op, Dictionary<string, object?> args)
    {
        try
        {
            // 先退出 WebView2 消息回调。检查已断开的磁盘等耗时操作不占用界面线程。
            await Task.Yield();
            if (closing || IsDisposed || _shutdown != null) return;
            if (op is "pickPackages" or "addImages")
            {
                bool images = op == "addImages";
                using var dialog = new OpenFileDialog
                {
                    Title = images ? "保存图片至主题工程的预览目录" : "导入清风主题包（可多选）",
                    Filter = images ? "图片|*.png;*.webp;*.jpg;*.jpeg;*.gif;*.avif" : "清风主题包|*.wtheme",
                    CheckFileExists = true, Multiselect = true, RestoreDirectory = true
                };
                var files = dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileNames : null;
                if (closing || IsDisposed || _shutdown != null) return;
                if (!images || files == null) PostJson(new { id, data = files });
                else
                {
                    args["files"] = files;
                    Enqueue(id, op, args);
                }
                return;
            }
            var current = Json.GetString(args, "current");
            var folder = await Task.Run(() => PathPicker.InitialDirectory(current));
            if (closing || IsDisposed || _shutdown != null) return;
            PostJson(new { id, data = PathPicker.Show(Handle, op, folder) });
        }
        catch (Exception ex) { PostJson(new { id, error = ex.Message }); }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closing || _shutdown != null) return;
        try
        {
            if (e.Source != PageUrl) return;
            var req = Json.AsDict(Json.Deserialize(e.WebMessageAsJson));
            if (req == null) return;
            int id = (int)(Json.GetLong(req, "id") ?? 0);
            var op = Json.GetString(req, "op") ?? "";
            var args = req.TryGetValue("args", out var ao) ? (Json.AsDict(ao) ?? new()) : new();

            if (op == "captionMask") { SetCaptionMask(Json.GetLong(args,"dpi"), Json.GetString(args,"mask")); return; }
            if (op == "captionSettings")
            {
                UpdateSettingsButton(Json.GetBool(args,"open")==true, Json.GetBool(args,"enabled")==true,
                    Json.GetString(args,"tip") ?? "设置");
                return;
            }
            if (op == "windowTheme")
            {
                SetWindowTheme(Json.GetString(args, "theme") ?? Manager.UiThemes[0]);
                PostJson(new { captionDpi = _customFrame ? _frameDpi : 0 });
                return;
            }
            if (op == "ready") { ready = true; Reveal(); return; }
            if (op == "dictionaryLayout") { LayoutDictionary(args); return; }
            if (op == "showDictionary") { ShowDictionary(id,args); return; }
            if (op == "hideDictionary") { HideDictionary(id); return; }
            if (op == "releaseDictionary") { if (!_dictionaryVisible) ReleaseDictionary(); return; }
            if (op == "closeEditor") { _ = ShutdownWindow(); return; }
            if (op is "droppedPackages" or "droppedPath")
            {
                try
                {
                    var paths = new List<string>();
                    foreach (object item in e.AdditionalObjects)
                    {
                        if (item is CoreWebView2File file && PathUtil.IsAbsolute(file.Path))
                            paths.Add(file.Path);
                    }
                    if (op == "droppedPath")
                    {
                        var target = Json.GetString(args, "target");
                        if (paths.Count != 1 || target is not ("pickProgram" or "pickManager" or "pickWorkspace"))
                            throw new ArgumentException("请拖入一个本机文件夹或程序，也可以点击选择按钮。");
                        PostJson(new { id, data = PathPicker.Validate(target, paths[0]) });
                        return;
                    }
                    if (paths.Count == 0) throw new InvalidOperationException("未取得文件路径，请用「导入主题」选择本机主题包。");
                    PostJson(new { id, data = paths });
                }
                catch (Exception ex) { PostJson(new { id, error = ex.Message }); }
                return;
            }
            if (op is "pickWorkspace" or "pickBackup" or "pickProgram" or "pickManager" or "pickPackages" or "addImages")
            {
                _ = PickPathAsync(id, op, args);
                return;
            }
            if (op is "editor" or "market")
            {
                try
                {
                    var url = op == "editor" ? "https://theme.windinput.com/" : "https://market.windinput.com/";
                    PathUtil.OpenWithShell(url);
                    PostJson(new { id, data = true });
                }
                catch (Exception ex) { PostJson(new { id, error = ex.Message }); }
                return;
            }
            if (op is "roomOpen" or "roomRetry") _roomWindow = true;
            if (op is "roomExit" or "refresh") _roomWindow = false;
            Enqueue(id, op, args);
        }
        catch (Exception ex) { ReportError(ex.Message); }
    }
}
