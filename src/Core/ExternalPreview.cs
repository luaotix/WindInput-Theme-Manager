using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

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
        string[] Scenes, int Channel);

    private readonly BlockingCollection<TaskItem?> _queue = new();
    private Thread? _worker;
    private readonly int[] _latestRequest = new int[2];
    private readonly object _workerLock = new();

    public void Submit(int requestId, Dictionary<string, object?>? item, Dictionary<string, object?> args, Action<object> reply,
        string? source, string scene, Dictionary<string, object?> font)
    {
        var reqRev = Json.GetString(args, "revision");
        if (item == null || item["revision"]?.ToString() != reqRev)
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
            "windows" when Json.GetBool(args,"toolbar")==true => ["menu","status","tooltip","toast","toolbar"],
            "windows" => ["menu","status","tooltip","toast"],
            _ => throw new ArgumentException("无效的预览场景")
        };
        int channel = scene == "windows" ? 1 : 0;
        var count = Json.GetLong(args, "count") ?? 5;
        if (count is < 2 or > 10) throw new ArgumentException("无效的候选数");
        if (source != null && !PathUtil.IsDirectPath(source)) throw new ArgumentException("主题目录不可用。");
        var job = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["source"] = source,
            ["count"] = scene is "examples" or "windows" ? 5 : count,
            ["size"] = scene != "examples" && Json.GetLong(font,"points") is long size && size is >= 10 and <= 72 ? size : 28,
            ["family"] = scene == "examples" ? "" : Json.GetString(font,"candidate") ?? "",
            ["weight"] = scene == "examples" ? 0 : Json.GetLong(font,"weight") ?? 0,
            ["key"] = item["id"],
            ["revision"] = item["revision"],
            ["builtin"] = item.TryGetValue("builtin", out var b) && b is true,
            ["layout"] = layout,
            ["style"] = style
        };

        Volatile.Write(ref _latestRequest[channel], requestId);
        _queue.Add(new TaskItem(requestId, job, reply, scenes, channel));

        lock (_workerLock)
        {
            if (_worker == null || !_worker.IsAlive)
            {
                _worker = new Thread(RenderLoop) { IsBackground = true, Name = "WTM-Examples" };
                _worker.Start();
            }
        }
    }

    public void CancelChannel(bool windows) => Volatile.Write(ref _latestRequest[windows ? 1 : 0], -1);
    public void Cancel() { CancelChannel(false); CancelChannel(true); }

    public void Dispose()
    {
        Cancel();
        Thread? w;
        lock (_workerLock) { w = _worker; }
        if (w != null && w.IsAlive)
        {
            try { _queue.Add(null); } catch { }
            w.Join(1200);
        }
    }

    private void RenderLoop()
    {
        Process? proc = null;
        try
        {
            while (true)
            {
                TaskItem? task;
                if (!_queue.TryTake(out task, proc != null ? 4000 : Timeout.Infinite))
                {
                    CloseSession(ref proc);
                    continue;
                }
                if (task == null) break;

                try
                {
                    string? first = null;
                    bool Current() => Volatile.Read(ref _latestRequest[task.Channel]) == task.RequestId;
                    string? error = null;
                    for (int index = 0; index < task.Scenes.Length; index++)
                    {
                        if (!Current()) break;
                        proc ??= StartSession();
                        string frame;
                        try { frame = RenderOne(proc, task.Job, task.Scenes[index]); }
                        catch (InvalidDataException ex) when (task.Channel == 1)
                        {
                            error ??= ex.Message;
                            continue;
                        }
                        if (!Current()) break;
                        if (index == 0)
                            first = frame;
                        else if (task.Scenes[index] == "app_inline" && first == frame)
                            throw new InvalidOperationException("未确认应用内和顶部编码的区别，请重试。");
                        task.Reply(new { id = task.RequestId, index, frame });
                    }
                    if(error != null && Current()) throw new InvalidOperationException(error);
                    task.Reply(new { id = task.RequestId, data = Current() });
                }
                catch (Exception ex)
                {
                    task.Reply(new { id = task.RequestId, error = ex.Message });
                    CloseSession(ref proc);
                }
            }
        }
        finally
        {
            CloseSession(ref proc);
        }
    }

    private static Process StartSession()
    {
        var python = Environment.GetEnvironmentVariable("WTM_PYTHON") ?? "python.exe";
        var root = AppDomain.CurrentDomain.BaseDirectory;
        var script = Path.Combine(root, "sample_windows.py");
        if (!File.Exists(script))
            throw new InvalidOperationException("当前版本不包含隔离预览脚本。");
        var process = Process.Start(new ProcessStartInfo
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
        }) ?? throw new InvalidOperationException("隔离预览未能启动，请检查清风和项目工具。");
        // Drain continuously. The helper protocol only uses stdout.
        _ = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        return process;
    }

    private static string RenderOne(Process proc, Dictionary<string, object?> job, string mode)
    {
        var payload = new Dictionary<string, object?>(job, StringComparer.Ordinal) { ["mode"] = mode };
        var bytes = new UTF8Encoding(false).GetBytes(Json.Serialize(payload) + "\n");
        proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
        proc.StandardInput.BaseStream.Flush();

        var readTask = proc.StandardOutput.ReadLineAsync();
        if (!readTask.Wait(35000))
            throw new TimeoutException("隔离清风渲染超时，请稍后重试。");
        var raw = readTask.Result;
        if (string.IsNullOrEmpty(raw))
            throw new InvalidOperationException("隔离预览未能启动，请检查清风和项目工具。");
        var resp = Json.AsDict(Json.Deserialize(raw));
        if (resp != null && resp.TryGetValue("error", out var err) && err != null)
            throw new InvalidDataException(string.IsNullOrWhiteSpace(err.ToString()) ? "隔离清风渲染失败，请重试。" : err.ToString());
        return Json.GetString(resp, "frame") ?? throw new InvalidOperationException("隔离清风未返回预览帧。");
    }

    private static void CloseSession(ref Process? proc)
    {
        if (proc == null) return;
        try { proc.StandardInput.Close(); } catch { }
        try
        {
            // EOF lets the helper release its desktop, client and test directories in finally.
            proc.WaitForExit(1500);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        try { proc.Dispose(); } catch { }
        proc = null;
    }
}
