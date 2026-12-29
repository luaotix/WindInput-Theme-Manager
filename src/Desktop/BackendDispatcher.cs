using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Wtm.Core;

// Calls may originate on any worker. Implementations marshal control access to the UI
// thread. Only paths, snapshots or serialized replies cross the boundary, never Manager.
internal interface IBackendEvents : IWindowReplies
{
    void CancelRequest(int id);
    void BackendStopped(string reason);
    void ShutdownCompleted(TaskCompletionSource<string?> request, bool active, string? error);
    void PhrasesChanged();
    void OpenDictionary(int id, string profile, string? install, string? user);
    void PostThumbnail(int id, byte[] png);
    void ClearThumbnails();
    void DragPhoto(int id, string path);
    void ClearPhotos();
    void PublishPhotos(Dictionary<string, string> files);
}

// The STA consumer exclusively owns Manager, including initialization and disposal.
// A shutdown request may be cancelled by the user. Only Stop closes the queue.
internal sealed partial class BackendDispatcher(IBackendEvents events)
{
    private readonly BlockingCollection<Action<Manager>> _queue = new();
    private volatile bool _accepting = true;
    private Thread? _worker;
    // Only the queue consumer reads or writes this flag, including the fetch completion.
    private bool _checkingMarket;

    // Optional desktop integrations share the backend thread and its lifetime.
    partial void HandleRequest(Manager manager, int id, string op, Dictionary<string, object?> args, ref bool handled);
    partial void ReleaseResources();

    internal bool IsRunning => _worker?.IsAlive == true;
    internal bool Accepting => _accepting;

    internal void Start()
    {
        var worker = new Thread(RunBackend)
        {
            IsBackground = true,
            Name = "WTM-Backend"
        };
        // Recycle.SendToRecycleBin uses the shell's apartment-threaded IFileOperation.
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        _worker = worker;
    }

    internal void Stop()
    {
        StopQueue();
        if (_worker == null) _queue.Dispose();
        else if (!_worker.Join(3000)) Trace.WriteLine("后台操作尚未结束，资源由后台线程释放。");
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

    // Regular requests and completed downloads share one consumer. The page
    // cannot forge a completion by posting a reserved operation name.
    private bool Enqueue(Action<Manager> work)
    {
        lock (_queue)
        {
            if (!_accepting) return false;
            _queue.Add(work);
            return true;
        }
    }

    internal void Request(int id, string op, Dictionary<string, object?> args)
    {
        if (!Enqueue(manager => ProcessRequest(manager, id, op, args))) events.CancelRequest(id);
    }

    internal bool RequestShutdown(TaskCompletionSource<string?> completion) =>
        Enqueue(manager => ProcessRequest(manager, -1, "shutdown", new(), completion));

    private void RunBackend()
    {
        Manager? manager = null;
        try
        {
            WindProgram.DetectForCurrentProcess();
            var (profile, existing) = MachineConfig.CurrentLocation;
            manager = new Manager(profile, existing, new WindClient(), programFile: Application.ExecutablePath);
            foreach (var work in _queue.GetConsumingEnumerable())
            {
                if (!_accepting) break;
                work(manager);
            }
        }
        catch (Exception ex)
        {
            // The consumer can fail before its very first dequeue. Settle even
            // requests already handed to other threads or still waiting in line.
            StopQueue();
            events.BackendStopped(ex.Message);
        }
        finally
        {
            // Only the consumer may release the manager: a timed-out UI
            // join does not mean its SQLite or trial operations have ended.
            StopQueue();
            _checkingMarket = false;
            ReleaseResources();
            try { manager?.Dispose(); }
            catch (Exception ex) { Trace.WriteLine(ex); }
            _queue.Dispose();
        }
    }

    private void ProcessRequest(Manager manager, int id, string op,
        Dictionary<string, object?> args, TaskCompletionSource<string?>? shutdown = null)
    {
        if (id == -2 && op == "roomExit" && manager.Room.Original == null) return;
        var reply = new Dictionary<string, object?> { ["id"] = id };
        try
        {
            bool handled = false;
            HandleRequest(manager, id, op, args, ref handled);
            if (handled) return;
            // These operations send their own replies when their work finishes.
            switch (op)
            {
                case "checkThemeUpdates":
                    FetchMarket(id);
                    return;
                case "checkUpdate":
                    CheckRelease(id, Json.GetString(args, "version") ?? WtmInfo.Version);
                    return;
            }

            var data = manager.Request(op, args, binaryGallery:true);
            if (HandleWindowResult(manager, id, op, data)) return;
            RegisterMedia(manager, op, args, data);
            reply["data"] = data;
        }
        catch (Exception ex)
        {
            if (ex is PhraseWriteException) events.PhrasesChanged();
            reply["error"] = Manager.FriendlyError(ex);
            if (ex is ProjectConflictException conflict)
                reply["code"] = conflict.AfterWrite ? "projectChangedAfterSave" : "projectConflict";
            else if (ex is PackageSyncException) reply["code"] = "packageSync";
        }

        // Capture on the backend, including failures. Apply on the UI thread
        // before notifying either the page or the close continuation.
        bool active = manager.Room.Original != null;
        if (shutdown != null)
        {
            var error = reply.TryGetValue("error", out var value) ? value as string : null;
            events.ShutdownCompleted(shutdown, active, error);
            return;
        }
        events.PostReply(id, reply, active);
    }

    // Return true only when the window takes over the reply for this request.
    private bool HandleWindowResult(Manager manager, int id, string op, object? data)
    {
        if (op is "savePhraseEdit" or "deleteThemePhrase" or "importPhrase" or "changeLaunchPhrase"
            or "linkPlan" or "deletePlan" or "repairPlanPaths")
            events.PhrasesChanged();
        if (op == "openDictionary" && data is string profilePath)
        {
            var install = Path.GetDirectoryName(manager.Wind.ProgramPath);
            var user = Path.GetDirectoryName(manager.Wind.UserThemesDir.TrimEnd('\\'));
            events.OpenDictionary(id, profilePath, install, user);
            return true;
        }
        if (op == "preview" && data is byte[] png)
        {
            events.PostThumbnail(id, png);
            return true;
        }
        // Clearing the disk cache does not unmount the gallery. Its opaque URLs
        // remain valid until normal eviction or a page/settings replacement.
        if (op == "settings") events.ClearThumbnails();

        if (op == "dragPhoto" && data is string dragPath)
        {
            events.DragPhoto(id, dragPath);
            return true;
        }
        return false;
    }

    private void RegisterMedia(Manager manager, string op, Dictionary<string, object?> args, object? data)
    {
        if (op is "refresh" or "settings" || op == "photoIndex" && Json.GetBool(args, "reload") == true && Json.GetString(args, "key") == null)
            events.ClearPhotos();

        if (op is "sourceIndex" or "photoIndex" && data is Dictionary<string, object?> indexDict
            && indexDict.TryGetValue("files", out var filesObj) && filesObj is Dictionary<string, string> fileMap)
        {
            var copy = new Dictionary<string, string>(fileMap, StringComparer.Ordinal);
            indexDict.Remove("files");
            events.PublishPhotos(copy);
        }

        if (op is "album" or "preview" or "recordLinks")
        {
            var albFiles = manager.GetAlbumFiles(Json.GetString(args, "key"));
            if (albFiles != null)
                events.PublishPhotos(new Dictionary<string, string>(albFiles, StringComparer.Ordinal));
        }
    }

    private void FetchMarket(int id)
    {
        if (_checkingMarket) throw new InvalidOperationException("正在检查主题更新。");
        // Only the backend queue reads or writes the flag, including on completion.
        _checkingMarket = ThreadPool.QueueUserWorkItem(_ =>
        {
            MarketCatalog? catalog = null;
            try
            {
                catalog = MarketCatalog.Fetch();
            }
            catch (Exception ex) { TraceRequestError(ex); }
            // Keep the accepted request alive during a cancellable shutdown.
            if (!Enqueue(manager => SaveMarket(manager, id, catalog))) events.CancelRequest(id);
        });
        if (!_checkingMarket) throw new InvalidOperationException("未能开始检查主题更新，请稍后重试。");
    }

    private void SaveMarket(Manager manager, int id, MarketCatalog? catalog)
    {
        try
        {
            if (catalog == null) events.Reject(id, "未能获取完整的主题市场目录，请稍后重试。");
            else events.Reply(id, manager.SaveMarket(catalog));
        }
        catch (Exception ex)
        {
            TraceRequestError(ex);
            events.Reject(id, "未能保存主题目录，请检查本地存储后重试。");
        }
        finally { _checkingMarket = false; }
    }

    private void CheckRelease(int id, string ver)
    {
        const string error = "暂时无法获取版本信息，请稍后重试，或打开版本记录查看。";
        if (!ThreadPool.QueueUserWorkItem(_ =>
        {
            try { events.Reply(id, Manager.ReleaseFetcher(ver)); }
            catch (Exception ex)
            {
                TraceRequestError(ex);
                events.Reject(id, error);
            }
        })) events.Reject(id, error);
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
}
