using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
[assembly: System.Reflection.AssemblyVersion(Wtm.Release + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(Wtm.Release + ".0")]
[assembly: System.Reflection.AssemblyInformationalVersion(Wtm.Version)]
[assembly: System.Reflection.AssemblyTitle(Wtm.Name)]
[assembly: System.Reflection.AssemblyProduct(Wtm.EnglishName)]
[assembly: System.Reflection.AssemblyDescription(Wtm.Summary)]

static class Wtm {
    public const string Name = "清风输入法主题管理器";
    public const string EnglishName = "WindInput Theme Manager";
    public const string ShortName = "WTM";
    public const string Release = "0.6.1";
#if WTM_PREVIEW || UITEST
    public const string Version = Release + "-preview";
    public const string Channel = "Preview";
#else
    public const string Version = Release;
    public const string Channel = "Stable";
#endif
    public const string Tagline = "为清风输入法打造的主题画廊与管理工具。";
    public const string Features = "集主题浏览、预览、试打与收藏管理于一体，支持批量安装、备份与卸载。内置制作模式，为主题制作者提供工程管理、素材浏览、版本对照与主题信息编辑功能。";
    public const string Summary = Tagline + Features;
}

static class Program {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int mode);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    [STAThread]
    public static void Main() {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var gate = new Mutex(true, @"Local\" + Wtm.ShortName + "-" + Process.GetCurrentProcess().ProcessName, out first)) {
            if (!first) {
                var me = Process.GetCurrentProcess();
                foreach (var other in Process.GetProcessesByName(me.ProcessName)) {
                    var handle = other.MainWindowHandle;
                    if (other.Id != me.Id && handle != IntPtr.Zero) {
                        if (IsIconic(handle)) ShowWindow(handle, 9);
                        SetForegroundWindow(handle);
                        break;
                    }
                }
                return;
            }
            Application.Run(new MainWindow());
        }
    }
}

partial class MainWindow : Form {
    readonly string root = AppDomain.CurrentDomain.BaseDirectory;
    readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
    readonly Dictionary<string,string> photos = new Dictionary<string,string>();
    const string imageHost = "https://photos.invalid/";
    class MediaList { public Dictionary<string,string> galleryFiles {get; set;} }
    class PhotoDrag { public string dragPhoto {get;set;} public int id {get;set;} }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    // 从后台收到已核对的文件后，在 UI 线程启动 Windows 文件拖放。
    void DragPhoto(PhotoDrag request) {
        try {
            if(!File.Exists(request.dragPhoto))throw new IOException("图片已移除，请刷新。");
            var data=new DataObject();
            data.SetFileDropList(new System.Collections.Specialized.StringCollection {request.dragPhoto});
#if UITEST
            CheckPhotoDrop(data);
#else
            // WebView2 在独立线程接收鼠标消息，按键若已松开则放弃迟到的请求。
            if(GetAsyncKeyState(0x01)<0)
                DoDragDrop(data,DragDropEffects.Copy);
#endif
            if(!closing)web.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new {id=request.id,data=true}));
        } catch(Exception ex) {
            if(!closing)web.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new {id=request.id,error=ex.Message}));
        }
    }

    // 路径只来自本机后端。网页只能用索引中登记的标识读取图片。
    void OnPhoto(object sender, CoreWebView2WebResourceRequestedEventArgs e) {
        var env = web.CoreWebView2.Environment;
        string path;
        if (photos.TryGetValue(e.Request.Uri, out path)) {
            try {
                string suffix=Path.GetExtension(path).ToLowerInvariant().TrimStart('.');
                if (suffix=="jpg") suffix="jpeg";
                if (Array.IndexOf(new[]{"png","webp","jpeg","gif","avif","svg","bmp","ico"},suffix)>=0) {
                    if(suffix=="svg") suffix="svg+xml";
                    if(suffix=="ico") suffix="x-icon";
                    var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite|FileShare.Delete);
                    e.Response = env.CreateWebResourceResponse(file,200,"OK",
                        "Content-Type: image/"+suffix+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:");
                    return;
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        e.Response=env.CreateWebResourceResponse(null,404,"Not Found","Cache-Control: no-store");
    }
    readonly WebView2 web = new WebView2();
    Process server;
    bool closing;
    bool navigating;
    bool fitted, ready, allowClose;
    TaskCompletionSource<string> shutdown;
    const string caption = Wtm.Name + " · " + Wtm.ShortName + "  " + Wtm.Version;

    public MainWindow() {
        Text = caption;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.Manual;
        Opacity = 0;
        BackColor = Color.FromArgb(229,233,240);
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        Bounds = new Rectangle(work.Left+work.Width/4, work.Top+work.Height/4, work.Width/2, work.Height/2);
        web.Dock = DockStyle.Fill;
        web.DefaultBackgroundColor = BackColor;
        Controls.Add(web);
        Shown += OnOpen;
        FormClosing += OnClose;
        Deactivate += (s, e) => RoomFocus(false);
        Activated += (s, e) => RoomFocus(true);
        FormClosed += (sender, args) => {
            closing = true;
            if (server != null) {
                try { server.StandardInput.Close(); } catch {}
                server.Dispose();
            }
        };
    }

    void Reveal() {
        if (!fitted || !ready || closing || Opacity == 1) return;
        Opacity = 1;
    }

    void SendLine(string json) {
        var bytes = Encoding.UTF8.GetBytes(json + "\n");
        server.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
        server.StandardInput.BaseStream.Flush();
    }

    // 窗口切换直接通知后台，避免页面在后台被挂起时无法暂停试打。
    bool roomWindow;
    void RoomFocus(bool active) {
        if (!roomWindow || closing || shutdown != null || server.HasExited) return;
        try {
            SendLine(serializer.Serialize(new {id=-2, op="roomFocus", args=new {active}}));
        } catch (IOException ex) { ReportError(ex.Message); }
    }

    // 关闭排在已提交的试打操作之后，等后台核对并恢复日用设置再释放进程。
    async void OnClose(object sender, FormClosingEventArgs e) {
        if (allowClose || server == null || server.HasExited) return;
        e.Cancel = true;
        if (shutdown != null) return;
        shutdown = new TaskCompletionSource<string>();
        Enabled = false;
        string failure = null;
        try {
            SendLine("{\"id\":-1,\"op\":\"shutdown\"}");
            var response = shutdown.Task;
            var done = await Task.WhenAny(response, Task.Delay(35000));
            failure = done == response ? response.Result : "清风长时间未响应。";
        } catch (Exception ex) { failure = ex.Message; }
        if (closing) return;
        if (failure != null) {
            Enabled = true;
#if UITEST
            TestFailure(failure);
            return;
#else
            if (MessageBox.Show(this, "未能确认试打恢复结果。\n" + failure +
                   "\n\n仍然退出？下次启动会保留未完成的试打记录。", caption,
                   MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) {
                shutdown = null;
                return;
            }
#endif
        }
        allowClose = true;
        BeginInvoke(new Action(Close));
    }

    void FitWindow(double scale) {
        var work = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(work.Width, (int)(830*scale)), Math.Min(work.Height, (int)(560*scale)));
        Size = new Size(Math.Min((int)(work.Width*.93), (int)(1340*scale)), Math.Min((int)(work.Height*.92), (int)(865*scale)));
        Location = new Point(work.Left + (work.Width - Width)/2,work.Top + (work.Height - Height)/2);
    }

    void ReportError(string text) {
        if (closing) return;
        Opacity = 1;
        allowClose = true;
#if UITEST
        TestFailure(text);
#else
        MessageBox.Show(this, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
        Close();
#endif
    }

    string Read(string file) {
        return File.ReadAllText(Path.Combine(root, "desktop", file), Encoding.UTF8);
    }

    readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval=450 };
    string styleStamp, pageStamp;
    bool reloading;
    string Stamp(params string[] files) {
        var result=new StringBuilder();
        foreach(var name in files) {
            var file=new FileInfo(Path.Combine(root,"desktop",name));
            result.Append(file.LastWriteTimeUtc.Ticks).Append(':').Append(file.Length).Append(',');
        }
        return result.ToString();
    }
    string StyleStamp() {return Stamp("design.css","style.css","works.css","reader.css","mode.css","batch.css","navigation.css","group.css","room.css");}
    string PageStamp() {return Stamp("index.html","typography.js","app.js","works.js","markdown-it.min.js","reader.js","mode.js","preferences.js","batch.js","navigation.js","group.js","room.js","brand.png");}
    string Styles() {return Read("design.css")+Read("style.css")+Read("works.css")+Read("reader.css")+Read("mode.css")+Read("batch.css")+Read("navigation.css")+Read("group.css")+Read("room.css");}
    void RefreshUI(string state) {
        var mark=PageStamp();
        var sheet=StyleStamp();
        var logo = Convert.ToBase64String(File.ReadAllBytes(Path.Combine(root,"desktop","brand.png")));
        // Legacy uses NavigateToString and has no local resource handler.
        var nonce = Guid.NewGuid().ToString("N");
        var page = Read("index.html").Replace("APP_LOGO",logo)
            .Replace("script-src 'self'", "script-src 'nonce-"+nonce+"'")
            .Replace("<script src=\"/desktop/app.js\"></script>", "<script nonce=\""+nonce+"\">/*APP_JS*/</script>")
            .Replace("/*APP_JS*/",Read("typography.js")+"\n"+Read("app.js").Replace("/*ROOM_JS*/",Read("room.js")).Replace("/*GROUP_JS*/",Read("group.js")).Replace("/*NAVIGATION_JS*/",Read("navigation.js")).Replace("/*BATCH_JS*/",Read("batch.js")).Replace("/*WORKS_JS*/",Read("works.js")+"\n"+Read("markdown-it.min.js")+"\n"+Read("reader.js")).Replace("/*MODE_JS*/",Read("mode.js").Replace("/*PREFERENCES*/",Read("preferences.js"))));
        page = page.Replace("{{WTM_NAME}}", Wtm.Name).Replace("{{WTM_EN}}", Wtm.EnglishName)
            .Replace("{{WTM_SHORT}}", Wtm.ShortName).Replace("{{WTM_VERSION}}", Wtm.Version)
            .Replace("{{WTM_SUMMARY}}", Wtm.Tagline + "<br>" + Wtm.Features);
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(state));
        navigating=false;
        web.CoreWebView2.NavigateToString(page.Replace("/*APP_CSS*/",Styles()).Replace("RESTORE_STATE",encoded));
        pageStamp=mark;
        styleStamp=sheet;
    }
    async void CheckFiles(object sender, EventArgs e) {
        if (closing || reloading || shutdown!=null || !ready) return;
        reloading=true;
        try {
            var mark=StyleStamp();
            if (mark!=styleStamp) {
                await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('style').textContent="+serializer.Serialize(Styles()));
                styleStamp=mark;
            }
            if (PageStamp()!=pageStamp) {
                var state=await web.CoreWebView2.ExecuteScriptAsync("typeof previewState==='function'?previewState():{}");
                if(state!="null" && !closing) RefreshUI(state);
            }
        } catch(IOException) {} catch(InvalidOperationException) {} catch(UnauthorizedAccessException) {}
        finally { reloading=false; }
    }
    async void OnOpen(object sender, EventArgs e) {
        try {
            string python = Environment.GetEnvironmentVariable("WTM_PYTHON");
            string command = "-B -X utf8 -u manager.py serve";
            string browser = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                          Wtm.ShortName, Wtm.Channel, "WebView2");
#if UITEST
            ConfigureTest(ref command, ref browser);
#endif
            server = new Process();
            server.StartInfo = new ProcessStartInfo {
                FileName = File.Exists(python) ? python : "python.exe",
                Arguments = command, WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var proc in Process.GetProcessesByName("wind_input")) {
                using (proc) try {
                    var exe=proc.MainModule.FileName;
                    if (File.Exists(exe)) {server.StartInfo.EnvironmentVariables["WTM_WIND"]=exe;break;}
                } catch(System.ComponentModel.Win32Exception) {} catch(InvalidOperationException) {}
            }
            server.Start();
            server.OutputDataReceived += (s, a) => {
                if (a.Data == null || closing) return;
                try {
                    BeginInvoke(new Action(() => {
                        if (a.Data.StartsWith("{\"clearGallery\":")) {photos.Clear();return;}
                        if (a.Data.StartsWith("{\"dragPhoto\":")) {
                            if(!closing && shutdown==null)DragPhoto(serializer.Deserialize<PhotoDrag>(a.Data));
                            return;
                        }
                        if (a.Data.StartsWith("{\"galleryFiles\":")) {
                            foreach (var item in serializer.Deserialize<MediaList>(a.Data).galleryFiles)
                                photos[imageHost+item.Key]=item.Value;
                            return;
                        }
                        if (a.Data.StartsWith("{\"id\":-1,")) {
                            var answer = serializer.Deserialize<Response>(a.Data);
                            if (shutdown != null) shutdown.TrySetResult(answer.error);
                            return;
                        }
                        if (!closing && web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsJson(a.Data);
                    }));
                } catch (InvalidOperationException) {}
            };
            server.BeginOutputReadLine();
            var errors = server.StandardError.ReadToEndAsync();
            server.Exited += async (s, a) => {
                if (closing) return;
                var detail = await errors;
                if (!closing) BeginInvoke(new Action(() => ReportError("主题库进程意外退出，请重新打开。\n" + detail)));
            };
            server.EnableRaisingEvents = true;
            var env = await CoreWebView2Environment.CreateAsync(null, browser);
            if (closing) return;
            await web.EnsureCoreWebView2Async(env);
            web.AllowExternalDrop = true;
            var core = web.CoreWebView2;
            core.AddWebResourceRequestedFilter(imageHost+"*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnPhoto;
            web.ZoomFactor = 1.0;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.NewWindowRequested += (s,a) => a.Handled = true;
            core.PermissionRequested += (s,a) => a.State = CoreWebView2PermissionState.Deny;
            // 仅宿主主动加载本地界面，禁止页面自行导航。
            core.NavigationStarting += (s,a) => { a.Cancel = navigating; navigating = true; };
            core.WebMessageReceived += OnMessage;
            core.ProcessFailed += (s,a) => {
                if (roomWindow && !closing && shutdown == null && !server.HasExited) {
                    roomWindow = false;
                    SendLine("{\"id\":-2,\"op\":\"roomExit\"}");
                }
            };
            core.NavigationCompleted += async (s,a) => {
                if (!a.IsSuccess) { ReportError("界面加载失败 " + a.WebErrorStatus); return; }
                if (fitted) return;
                // WebView2 的有效像素比可能和 WinForms 返回的系统 DPI 不同。
                double ratio;
                try {
                    var raw = await core.ExecuteScriptAsync("window.devicePixelRatio");
                    if (closing) return;
                    if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out ratio) || ratio < .5 || ratio > 5)
                        using (var g=CreateGraphics()) ratio = g.DpiX / 96.0;
                } catch (ObjectDisposedException) { return; }
                if (WindowState == FormWindowState.Normal) FitWindow(ratio);
                fitted = true;
#if UITEST
                Location = new Point(-10000,-10000);
                ready = true;
                Reveal();
                RunTest(ratio);
#else
                Reveal();
                await Task.Delay(1800);
                ready = true;
                Reveal();
#endif
            };
            RefreshUI("{}");
#if WTM_PREVIEW || UITEST
            watch.Tick+=CheckFiles;
            watch.Start();
#endif
            FormClosed+=(s,a)=>watch.Dispose();
        } catch (Exception ex) { ReportError("无法打开主题库。\n" + ex.Message); }
    }

    class Response {
        public string error { get; set; }
    }

    class Request {
        public int id { get; set; }
        public string op { get; set; }
        public ImageArgs args { get; set; }
    }

    class ImageArgs {
        public string key { get; set; }
        public string category { get; set; }
        public string version { get; set; }
    }

    void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e) {
        if (e.Source != "about:blank" || closing || shutdown != null) return;
        try {
            string json = e.WebMessageAsJson;
            var request = serializer.Deserialize<Request>(json);
            if (request.op == "ready") { ready = true; Reveal(); return; }
            if (request.op=="droppedPackages") {
                try {
                    var paths=new List<string>();
                    foreach (object item in e.AdditionalObjects) {
                        var file=item as CoreWebView2File;
                        if (file!=null && !String.IsNullOrWhiteSpace(file.Path) && Path.IsPathRooted(file.Path))
                            paths.Add(file.Path);
                    }
                    if (paths.Count==0) throw new InvalidOperationException("未取得文件路径，请用「导入主题」选择本机主题包。");
                    web.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new {id=request.id,data=paths}));
                } catch (Exception ex) {
                    web.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new {id=request.id,error=ex.Message}));
                }
                return;
            }
            if (request.op=="pickPackages" || request.op=="pickBackup") {
                object choice=null;
                if (request.op=="pickPackages") {
                    using(var dialog=new OpenFileDialog {Title="导入清风主题包（可多选）",Filter="清风主题包|*.wtheme",CheckFileExists=true,Multiselect=true})
                        if(dialog.ShowDialog(this)==DialogResult.OK)choice=dialog.FileNames;
                } else {
                    using(var dialog=new FolderBrowserDialog {Description="选择主题备份目录，每款保存为独立的 .wtheme 文件",ShowNewFolderButton=true})
                        if(dialog.ShowDialog(this)==DialogResult.OK)choice=dialog.SelectedPath;
                }
                web.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new {id=request.id,data=choice}));
                return;
            }
            if (request.op=="editor" || request.op=="market") {
                try {
                    string url=request.op=="editor"?"https://theme.windinput.com/":"https://market.windinput.com/";
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute=true });
                    web.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new {id=request.id,data=true}));
                } catch (Exception ex) {
                    web.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new {id=request.id,error=ex.Message}));
                }
                return;
            }
            if (request.op=="pickWorkspace" || request.op=="pickProgram" || request.op=="pickManager") {
                string chosen=null;
                if(request.op=="pickWorkspace") {
                    using(var dialog=new FolderBrowserDialog {Description="选择工作区目录",ShowNewFolderButton=false})
                        if(dialog.ShowDialog(this)==DialogResult.OK)chosen=dialog.SelectedPath;
                } else {
                    bool manager = request.op=="pickManager";
                    using(var dialog=new OpenFileDialog {Title=manager?"选择文件管理器":"选择清风输入法",
                            Filter=manager?"应用程序|*.exe":"清风输入法|wind_input.exe",CheckFileExists=true})
                        if(dialog.ShowDialog(this)==DialogResult.OK)chosen=dialog.FileName;
                }
                web.CoreWebView2.PostWebMessageAsJson(serializer.Serialize(new {id=request.id,data=chosen}));
                return;
            }
            if (request.op == "addImages") {
                using (var dialog = new OpenFileDialog {
                    Title="保存图片至主题工程的预览目录", Filter="图片|*.png;*.webp;*.jpg;*.jpeg;*.gif;*.avif",
                    CheckFileExists=true, Multiselect=true
                }) {
                    var files=dialog.ShowDialog(this)==DialogResult.OK ? dialog.FileNames : new string[0];
                    json=serializer.Serialize(new {id=request.id, op=request.op,
                        args=new {key=request.args.key,category=request.args.category,version=request.args.version,files=files}});
                }
            }
            if (request.op == "inspect") {
                using (var dialog = new OpenFileDialog {
                    Title = "选择清风主题包", Filter = "清风主题包 (*.wtheme)|*.wtheme", CheckFileExists = true
                }) {
                    var path = dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
                    json = serializer.Serialize(new { id=request.id, op="inspect", args=new {path=path} });
                }
            }
            // StandardInput 的默认编码受当前 Windows 代码页影响，明确使用无 BOM UTF-8。
            if (request.op == "roomOpen") roomWindow = true;
            if (request.op == "roomExit" || request.op == "refresh") roomWindow = false;
            SendLine(json);
        } catch (Exception ex) { ReportError(ex.Message); }
    }
}
