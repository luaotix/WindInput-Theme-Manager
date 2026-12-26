using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Wtm.Core;

// Reply payloads are serialized on the caller's thread. Only delivery uses WebView2.
internal interface IWindowReplies
{
    void PostReply(int id, object payload, bool? roomActive = null);
    void Reply(int id, object? data);
    void Reject(int id, string error, string? code = null);
}

sealed partial class MainWindow
{
    // 只有通知没有回执。所有请求（含分帧预览）用同一条回传路径，
    // 在后台序列化，随后在界面线程依次应用试打状态和交付结果。
    public void PostJson(object notification) => PostReply(0, notification);
    public void Reply(int id, object? data) => PostReply(id, new { id, data });
    public void Reject(int id, string error, string? code = null) =>
        PostReply(id, new { id, error, code });

    public void PostReply(int id, object payload, bool? roomActive = null)
    {
        string json;
        try { json = Json.Serialize(payload); }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            if (id <= 0) return;
            json = DeliveryError(id);
        }
        void Deliver()
        {
            if (IsDisposed || web.IsDisposed) return;
            if (roomActive is bool active) SetRoomActive(active);
            try { web.CoreWebView2?.PostWebMessageAsJson(json); }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
            {
                Trace.WriteLine(ex.Message);
                if (id <= 0) return;
                // A large response may fail while the page can still receive a small error.
                // Never retry the underlying operation.
                try { web.CoreWebView2?.PostWebMessageAsJson(DeliveryError(id)); }
                catch (Exception failed) { Trace.WriteLine(failed.Message); }
            }
        }
        if (InvokeRequired) RunUi(Deliver);
        else Deliver(); // Closing requests can still reach a live page.
    }

    private static string DeliveryError(int id) => Json.Serialize(new {
        id, code = "delivery", error = "无法返回操作结果，请先刷新并核对当前状态。"
    });

    private void RunUi(Action action, bool defer = false)
    {
        if (closing || IsDisposed || Disposing) return;
        if (defer || InvokeRequired)
        {
            if (!IsHandleCreated) return;
            try { BeginInvoke((Action)(() => { if (!closing && !IsDisposed && !Disposing) action(); })); }
            catch (InvalidOperationException ex) { Trace.WriteLine(ex.Message); }
        }
        else action();
    }

    public void CancelRequest(int id)
    {
        if (id > 0) Reject(id, "窗口正在关闭或后台已停止，操作已取消。", "cancelled");
    }

    public bool CancelIfClosing(int id)
    {
        if (!closing && !IsDisposed && _shutdown == null && _backend.Accepting) return false;
        CancelRequest(id);
        return true;
    }

    void IBackendEvents.BackendStopped(string reason) => RunUi(() =>
    {
        _shutdown?.TrySetResult("主题库后台已退出。");
        PostJson(new { backendStopped = true });
        ReportError("主题库后台意外退出，请重新打开。\n" + reason);
    });

    void IBackendEvents.ShutdownCompleted(TaskCompletionSource<string?> request, bool active, string? error) =>
        RunUi(() =>
        {
            bool endedLate = _shutdown == null && _roomWindow && !active;
            SetRoomActive(active);
            if (endedLate) PostJson(new { roomEnded = true });
            request.TrySetResult(error);
        });

    void IBackendEvents.PhrasesChanged() => RunUi(_dictionary.NotifyPhrasesChanged);

    void IBackendEvents.OpenDictionary(int id, string profile, string? install, string? user) =>
        RunUi(() => _dictionary.Open(id, profile, install, user));

    void IBackendEvents.ClearPhotos() => RunUi(_assets.ClearPhotos);
    void IBackendEvents.PublishPhotos(Dictionary<string, string> files) => RunUi(() => _assets.PublishPhotos(files));
    void IBackendEvents.ClearThumbnails() => RunUi(_assets.ClearThumbnails);

    void IBackendEvents.PostThumbnail(int id, byte[] png) => RunUi(() =>
    {
        if (CancelIfClosing(id)) return;
        if (_assets.RegisterThumbnail(id, png) is { } response) PostReply(id, response);
        else Reject(id, "画廊预览图过大。");
    });

    void IBackendEvents.DragPhoto(int id, string path) => RunUi(() =>
    {
        if (!CancelIfClosing(id)) DragPhoto(id, path);
    });

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private void DragPhoto(int id, string path)
    {
        try
        {
            if (!File.Exists(path)) throw new IOException("图片已移除，请刷新。");
            var data = new DataObject();
            data.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
            if (GetAsyncKeyState(0x01) < 0)
                DoDragDrop(data, DragDropEffects.Copy);
            Reply(id, true);
        }
        catch (Exception ex)
        {
            Reject(id, Manager.FriendlyError(ex));
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        int id = 0;
        try
        {
            if (e.Source != LocalAssetServer.PageUrl) return;
            var req = Json.AsDict(Json.Deserialize(e.WebMessageAsJson));
            if (req == null) return;
            id = (int)(Json.GetLong(req, "id") ?? 0);
            if (CancelIfClosing(id)) return;
            var op = Json.GetString(req, "op") ?? "";
            var args = req.TryGetValue("args", out var ao) ? (Json.AsDict(ao) ?? new()) : new();

            if (HandleNotification(op, args))
            {
                if (id > 0) Reply(id, true);
                return;
            }
            if (id <= 0) return;
            if (op == "showDictionary") { _dictionary.Show(id, args); return; }
            if (op == "hideDictionary") { _dictionary.Hide(id); return; }
            if (op is "droppedPackages" or "droppedPath")
            {
                ReadDroppedFiles(e, id, op, args);
                return;
            }
            if (op is "pickWorkspace" or "pickBackup" or "pickProgram" or "pickManager" or "pickPackages" or "addImages")
            {
                _ = PickPathAsync(id, op, args);
                return;
            }
            if (op is "editor" or "market")
            {
                OpenThemeSite(id, op);
                return;
            }
            _backend.Request(id, op, args);
        }
        catch (Exception ex)
        {
            if (id > 0) Reject(id, Manager.FriendlyError(ex));
            else ReportError(ex.Message);
        }
    }

    private bool HandleNotification(string op, Dictionary<string, object?> args)
    {
        if (op == "captionMask") { SetCaptionMask(Json.GetLong(args,"dpi"), Json.GetString(args,"mask")); return true; }
        if (op == "captionSettings")
        {
            UpdateSettingsButton(Json.GetBool(args,"open")==true, Json.GetBool(args,"enabled")==true,
                Json.GetString(args,"tip") ?? "设置");
            return true;
        }
        if (op == "windowTheme")
        {
            SetWindowTheme(Json.GetString(args, "theme") ?? Manager.UiThemes[0]);
            PostJson(new { captionDpi = _customFrame ? _frameDpi : 0 });
            return true;
        }
        if (op == "ready") { ready = true; Reveal(); return true; }
        if (op == "dictionaryLayout") { _dictionary.Layout(args); return true; }
        if (op == "releaseDictionary") { _dictionary.ReleaseIfHidden(); return true; }
        if (op == "closeEditor") { _ = ShutdownWindow(); return true; }
        return false;
    }

    private void ReadDroppedFiles(CoreWebView2WebMessageReceivedEventArgs e,
        int id, string op, Dictionary<string, object?> args)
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
                Reply(id, PathPicker.Validate(target, paths[0]));
                return;
            }
            if (paths.Count == 0) throw new InvalidOperationException("未取得文件路径，请用「导入主题」选择本机主题包。");
            Reply(id, paths);
        }
        catch (Exception ex) { Reject(id, Manager.FriendlyError(ex)); }
    }

    private void OpenThemeSite(int id, string op)
    {
        try
        {
            var url = op == "editor" ? "https://theme.windinput.com/" : "https://market.windinput.com/";
            PathUtil.OpenWithShell(url);
            Reply(id, true);
        }
        catch (Exception ex) { Reject(id, Manager.FriendlyError(ex)); }
    }

    private async Task PickPathAsync(int id, string op, Dictionary<string, object?> args)
    {
        try
        {
            // 先退出 WebView2 消息回调。检查已断开的磁盘等耗时操作不占用界面线程。
            await Task.Yield();
            if (CancelIfClosing(id)) return;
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
                if (CancelIfClosing(id)) return;
                if (!images || files == null) Reply(id, files);
                else
                {
                    args["files"] = files;
                    _backend.Request(id, op, args);
                }
                return;
            }
            var current = Json.GetString(args, "current");
            var folder = await Task.Run(() => PathPicker.InitialDirectory(current));
            if (CancelIfClosing(id)) return;
            var picked = PathPicker.Show(Handle, op, folder);
            if (!CancelIfClosing(id)) Reply(id, picked);
        }
        catch (Exception ex) { Reject(id, Manager.FriendlyError(ex)); }
    }
}
