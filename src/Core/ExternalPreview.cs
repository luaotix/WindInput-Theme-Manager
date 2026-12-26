using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Wtm.Core;

/// <summary>
/// One isolated desktop serves both the candidate view and the auxiliary windows.
/// The two views cancel their own stale requests independently.
/// </summary>
public sealed class ExternalPreview : IDisposable
{
    public static readonly string[] Modes = ["candidate_top", "candidate_inline", "app_inline"];

    public static bool Available => File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"preview-tools.txt"))
        && File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sample_windows.py"))
        && File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"desktop","SceneEncoder.exe"));
    private sealed record TaskItem(int RequestId, Dictionary<string, object?> Job, Action<object> Reply,
        string[] Scenes, int Channel, PreviewCache? Cache, PreviewCache.Entry? Entry);

    private readonly BlockingCollection<TaskItem> _queue = new();
    private readonly TaskCompletionSource<bool> _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Thread? _worker;
    // The badge is cached separately so existing four/five-window groups stay reusable.
    private const int Candidate = 0, Windows = 1, ModeLabel = 2;
    private readonly int[] _latestRequest = new int[3];
    private readonly object _workerLock = new();
    private readonly Func<PreviewSession> _start;

    public ExternalPreview() : this(StartSession) { }
    internal ExternalPreview(Func<PreviewSession> start) => _start = start;

    public void Submit(int requestId, Dictionary<string, object?>? item, Dictionary<string, object?> args, Action<object> reply,
        string? source, string scene, Dictionary<string, object?> font,
        PreviewCache? cache=null, string engine="")
    {
        // Existing callers use the dictionary projection. Desktop supplies its single indexed item.
        if (item != null && (!item.ContainsKey("id") || Json.GetString(item, "revision") == null))
            throw new InvalidOperationException("主题版本已变化，请刷新后重试。");
        SubmitTheme(requestId, item == null ? null : ThemeRows.Read(item), args, reply, source, scene, font, cache, engine);
    }

    internal void SubmitTheme(int requestId, ThemeItem? item, Dictionary<string, object?> args, Action<object> reply,
        string? source, string scene, Dictionary<string, object?> font, PreviewCache? cache, string engine)
    {
        if (_stop.Task.IsCompleted) throw new ObjectDisposedException(nameof(ExternalPreview));
        var reqRev = Json.GetString(args, "revision");
        if (item == null || item.Revision != reqRev)
            throw new InvalidOperationException("主题版本已变化，请刷新后重试。");

        var layout = Json.GetString(args, "layout");
        var style = Json.GetString(args, "style");
        if (layout is not ("horizontal" or "vertical") || style is not ("light" or "dark"))
            throw new ArgumentException("无效的预览布局");

        string[] scenes = scene switch
        {
            "examples" => Modes,
            "expanded" when layout == "horizontal" => ["expanded"],
            "candidate" => ["candidate_top"],
            "mode_label" when layout == "horizontal" => ["mode_label"],
            "windows" when Json.GetBool(args,"toolbar")==true => ["menu","status","tooltip","toast","toolbar"],
            "windows" => ["menu","status","tooltip","toast"],
            _ => throw new ArgumentException("无效的预览场景")
        };
        int channel = scene switch { "windows" => Windows, "mode_label" => ModeLabel, _ => Candidate };
        var count = Json.GetLong(args, "count") ?? 5;
        if (count is < 2 or > 10) throw new ArgumentException("无效的候选数");
        if (source != null && !PathUtil.IsDirectPath(source)) throw new ArgumentException("主题目录不可用。");
        var job = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["source"] = source,
            ["count"] = scene is "examples" or "windows" or "mode_label" ? 5 : count,
            ["size"] = scene != "examples" && Json.GetLong(font,"points") is long size && size is >= 10 and <= 72 ? size : 28,
            ["family"] = scene == "examples" ? "" : Json.GetString(font,"candidate") ?? "",
            ["weight"] = scene == "examples" ? 0 : Json.GetLong(font,"weight") ?? 0,
            ["key"] = item.Id,
            // A warm helper may still hold an older copy. Import once per uncached group.
            ["revision"] = Guid.NewGuid().ToString("N").Substring(0,24),
            ["builtin"] = item.Builtin,
            ["layout"] = layout,
            ["style"] = style
        };

        Volatile.Write(ref _latestRequest[channel], requestId);
        var entry = cache?.KeyFor(item, engine, source, new(scene, layout, style, Json.GetLong(job, "count"),
            Json.GetString(job,"family"),Json.GetLong(job,"size"),Json.GetLong(job,"weight"),scenes));
        if(entry!=null && Json.GetBool(args,"force")!=true && cache!.Read(entry,scenes.Length) is { } frames)
        {
            for(int i=0;i<frames.Length;i++)reply(new { id=requestId,index=i,frame=frames[i] });
            reply(new { id=requestId,data=true });
            return;
        }
        lock (_workerLock)
        {
            if (_stop.Task.IsCompleted) throw new ObjectDisposedException(nameof(ExternalPreview));
            if (_worker == null || !_worker.IsAlive)
            {
                _worker = new Thread(RenderLoop) { IsBackground = true, Name = "WTM-Examples" };
                _worker.Start();
            }
            _queue.Add(new TaskItem(requestId, job, reply, scenes, channel, cache, entry));
        }
    }

    public void CancelChannel(bool windows)
    {
        Volatile.Write(ref _latestRequest[windows ? Windows : Candidate], -1);
        if (windows) Volatile.Write(ref _latestRequest[ModeLabel], -1);
    }
    public void Cancel() { CancelChannel(false); CancelChannel(true); }

    public void Dispose()
    {
        Thread? w;
        lock (_workerLock)
        {
            if (!_stop.TrySetResult(true)) return;
            Cancel();
            _queue.CompleteAdding();
            w = _worker;
            if (w == null || !w.IsAlive) _queue.Dispose();
        }
        if (w != null && w != Thread.CurrentThread && w.IsAlive && !w.Join(2500))
            Trace.WriteLine("隔离预览仍在清理，将由渲染线程释放资源。");
    }

    private void RenderLoop()
    {
        PreviewSession? proc = null;
        try
        {
            while (!_stop.Task.IsCompleted)
            {
                if (!_queue.TryTake(out var task, proc != null ? 4000 : Timeout.Infinite))
                {
                    CloseSession(ref proc);
                    continue;
                }

                try
                {
                    var frames=new string[task.Scenes.Length];
                    bool Current() => !_stop.Task.IsCompleted && Volatile.Read(ref _latestRequest[task.Channel]) == task.RequestId;
                    string? error = null;
                    for (int index = 0; index < task.Scenes.Length; index++)
                    {
                        if (!Current()) break;
                        proc ??= _start();
                        string frame;
                        try { frame = RenderOne(proc, task.Job, task.Scenes[index]); }
                        catch (InvalidDataException ex) when (task.Channel == Windows)
                        {
                            error ??= ex.Message;
                            continue;
                        }
                        if (!Current()) break;
                        frames[index]=frame;
                        if (task.Scenes[index] == "app_inline" && frames[0] == frame)
                            throw new InvalidOperationException("未确认应用内和顶部编码的区别，请重试。");
                        task.Reply(new { id = task.RequestId, index, frame });
                    }
                    if(error != null && Current()) throw new InvalidOperationException(error);
                    if(Current() && task.Entry!=null)task.Cache!.Write(task.Entry,frames);
                    if (!_stop.Task.IsCompleted) task.Reply(new { id = task.RequestId, data = Current() });
                }
                catch (Exception ex)
                {
                    CloseSession(ref proc);
                    if (!_stop.Task.IsCompleted)
                    {
                        try { task.Reply(new { id = task.RequestId, error = ex.Message }); }
                        catch (Exception replyError) { Trace.WriteLine(replyError); }
                    }
                }
            }
        }
        finally
        {
            CloseSession(ref proc);
            lock (_workerLock)
            {
                _worker = null;
                if (_stop.Task.IsCompleted) _queue.Dispose();
            }
        }
    }

    private static PreviewSession StartSession()
    {
        var python = Environment.GetEnvironmentVariable("WTM_PYTHON") ?? "python.exe";
        var root = AppDomain.CurrentDomain.BaseDirectory;
        var script = Path.Combine(root, "sample_windows.py");
        if (!File.Exists(script))
            throw new InvalidOperationException("当前版本不包含隔离预览脚本。");
        return new PreviewSession(new ProcessStartInfo
        {
            FileName = python,
            Arguments = "-B -X utf8 -u sample_windows.py",
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        });
    }

    private string RenderOne(PreviewSession proc, Dictionary<string, object?> job, string mode)
    {
        var payload = new Dictionary<string, object?>(job, StringComparer.Ordinal) { ["mode"] = mode };
        var bytes = new UTF8Encoding(false).GetBytes(Json.Serialize(payload) + "\n");
        var readTask = proc.ExchangeAsync(bytes);
        if (Task.WaitAny([readTask, _stop.Task], 35000) != 0)
        {
            if (_stop.Task.IsCompleted) throw new OperationCanceledException();
            throw new TimeoutException("隔离清风渲染超时，请稍后重试。");
        }
        var raw = readTask.GetAwaiter().GetResult();
        if (raw is null or "")
            throw new InvalidOperationException("隔离预览未能启动，请检查清风和项目工具。");
        var resp = Json.AsDict(Json.Deserialize(raw));
        if (resp != null && resp.TryGetValue("error", out var err) && err != null)
            throw new InvalidDataException(string.IsNullOrWhiteSpace(err.ToString()) ? "隔离清风渲染失败，请重试。" : err.ToString());
        return Json.GetString(resp, "frame") ?? throw new InvalidOperationException("隔离清风未返回预览帧。");
    }

    private static void CloseSession(ref PreviewSession? proc)
    {
        proc?.Dispose();
        proc = null;
    }
}
