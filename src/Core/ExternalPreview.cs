using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace Wtm.Core;

/// <summary>
/// Port of examples.py. Optional external bridge for the creator-only "编码对照" view.
/// Release builds ship ZERO Python runtime; this invokes an external Python + sample_windows.py
/// only when explicitly configured on a local creator machine.
/// Matches the exact multi-mode {id, index, frame} + final {id, data} protocol.
/// </summary>
public sealed class ExternalPreview : IDisposable
{
    public static readonly string[] Modes = ["candidate_top", "candidate_inline", "app_inline"];

    private sealed record TaskItem(int RequestId, Dictionary<string, object?> Job, Action<object> Reply);

    private readonly BlockingCollection<TaskItem?> _queue = new();
    private Thread? _worker;
    private int _latestRequest;
    private readonly object _workerLock = new();

    public void Submit(int requestId, Dictionary<string, object?>? item, Dictionary<string, object?> args, Action<object> reply)
    {
        var reqRev = Json.GetString(args, "revision");
        if (item == null || item["revision"]?.ToString() != reqRev)
            throw new InvalidOperationException("主题版本已变化，请刷新后重试。");

        var layout = Json.GetString(args, "layout");
        var style = Json.GetString(args, "style");
        if (layout is not ("horizontal" or "vertical") || style is not ("light" or "dark"))
            throw new ArgumentException("无效的预览布局");

        var job = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["key"] = item["id"],
            ["revision"] = item["revision"],
            ["builtin"] = item.TryGetValue("builtin", out var b) && b is true,
            ["layout"] = layout,
            ["style"] = style
        };

        Volatile.Write(ref _latestRequest, requestId);
        _queue.Add(new TaskItem(requestId, job, reply));

        lock (_workerLock)
        {
            if (_worker == null || !_worker.IsAlive)
            {
                _worker = new Thread(RenderLoop) { IsBackground = true, Name = "WTM-Examples" };
                _worker.Start();
            }
        }
    }

    public void Cancel() => Volatile.Write(ref _latestRequest, -1);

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
                    for (int index = 0; index < Modes.Length; index++)
                    {
                        if (Volatile.Read(ref _latestRequest) != task.RequestId) break;
                        proc ??= StartSession();
                        var frame = RenderOne(proc, task.Job, Modes[index]);
                        if (Volatile.Read(ref _latestRequest) != task.RequestId) break;
                        if (index == 0)
                            first = frame;
                        else if (Modes[index] == "app_inline" && first == frame)
                            throw new InvalidOperationException("未确认应用内和顶部编码的区别，请重试。");
                        task.Reply(new { id = task.RequestId, index, frame });
                    }
                    task.Reply(new { id = task.RequestId, data = Volatile.Read(ref _latestRequest) == task.RequestId });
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
            throw new InvalidOperationException("当前发行版不包含外部编码对照脚本。");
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
        if (!readTask.Wait(20000))
            throw new TimeoutException("隔离清风渲染超时，请稍后重试。");
        var raw = readTask.Result;
        if (string.IsNullOrEmpty(raw))
            throw new InvalidOperationException("隔离预览未能启动，请检查清风和项目工具。");
        var resp = Json.AsDict(Json.Deserialize(raw));
        if (resp != null && resp.TryGetValue("error", out var err) && err != null)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(err.ToString()) ? "隔离清风渲染失败，请重试。" : err.ToString());
        return Json.GetString(resp, "frame") ?? throw new InvalidOperationException("隔离清风未返回预览帧。");
    }

    private static void CloseSession(ref Process? proc)
    {
        if (proc == null) return;
        try { proc.StandardInput.Close(); } catch { }
        try
        {
            if (!proc.WaitForExit(500))
            {
                proc.Kill();
                proc.WaitForExit(500);
            }
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        try { proc.Dispose(); } catch { }
        proc = null;
    }
}
