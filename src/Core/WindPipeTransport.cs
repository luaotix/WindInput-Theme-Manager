using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Wtm.Core;

// A timed-out native read may still own the stream after the caller has returned.
internal sealed class WindPipeTransport
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError=true)]
    private static extern bool CancelIoEx(Microsoft.Win32.SafeHandles.SafePipeHandle handle, IntPtr overlapped);

    private volatile Task? _pendingRoomWrite;

    internal void RequireIdleWriter()
    {
        if (_pendingRoomWrite is { IsCompleted: false })
            throw new InvalidOperationException("清风仍在处理上一次试打写入，请稍后重试。");
        _pendingRoomWrite = null;
    }

    // WindInput 0.136.0 wind-ipc/rpc.rs: the frame length counts the entire
    // JSON payload, including escaping, but not the four byte length prefix.
    internal const int MaxMessageSize = 16 * 1024 * 1024;
    internal static byte[] EncodeRequest(string method, Dictionary<string, object?> parameters)
    {
        var payload = Json.SerializeUtf8(new Dictionary<string, object?>
        {
            ["version"] = 1, ["id"] = 1, ["method"] = method, ["params"] = parameters
        });
        if (payload.Length > MaxMessageSize)
            throw new InvalidDataException(method.StartsWith("phrase.", StringComparison.Ordinal)
                || method.StartsWith("phraseLibs.", StringComparison.Ordinal)
                ? "短语请求超过清风单次通信的 16 MiB 上限，请减少主题数量或改用主题方案。"
                : "请求超过清风单次通信的 16 MiB 上限。");
        return payload;
    }

    internal object? Exchange(string pipe, string method, Dictionary<string, object?> paramsDict, bool trackTimeout = false)
    {
        const string prefix = @"\\.\pipe\";
        var reqBytes = EncodeRequest(method, paramsDict);
        var name = pipe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? pipe.Substring(prefix.Length) : pipe;
        var stream = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var deadline = new CancellationTokenSource();
        Task? pending = null;
        void Release()
        {
            stream.Dispose();
            deadline.Dispose();
        }
        try
        {
            var timer = Stopwatch.StartNew();
            stream.Connect(4000);
            var task = SendAsync(deadline.Token);
            // Framework 4.8 may ignore token cancellation on an outstanding pipe read.
            // Cancel the native I/O, but let the operation keep its handles until it ends.
            int timeout = method is "theme.importPackage" or "theme.exportPackage" ? 35000 : 6000;
            int remaining = Math.Max(0, timeout - (int)timer.ElapsedMilliseconds);
            if (Task.WaitAny(new Task[]{task}, remaining) >= 0)
                return task.GetAwaiter().GetResult();

            pending = task;
            if (trackTimeout) _pendingRoomWrite = task;
            deadline.Cancel();
            CancelIoEx(stream.SafePipeHandle, IntPtr.Zero);
            throw new TimeoutException("清风服务响应超时");
        }
        finally
        {
            if (pending == null) Release();
            else _ = pending.ContinueWith(t => { _ = t.Exception; Release(); },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        async Task<object?> SendAsync(CancellationToken token)
        {
            var lenBuf = new byte[]
            {
                (byte)(reqBytes.Length >> 24),
                (byte)(reqBytes.Length >> 16),
                (byte)(reqBytes.Length >> 8),
                (byte)reqBytes.Length
            };

            await stream.WriteAsync(lenBuf, 0, 4, token).ConfigureAwait(false);
            await stream.WriteAsync(reqBytes, 0, reqBytes.Length, token).ConfigureAwait(false);

            var hdr = await ReadExact(stream, 4, token).ConfigureAwait(false);
            uint size = ((uint)hdr[0] << 24) | ((uint)hdr[1] << 16) | ((uint)hdr[2] << 8) | hdr[3];
            if (size == 0 || size > MaxMessageSize)
                throw new InvalidDataException("清风响应大小异常");
            var body = await ReadExact(stream, (int)size, token).ConfigureAwait(false);
            var response = Json.AsDict(Json.Deserialize(Encoding.UTF8.GetString(body)));
            if (response == null
                || Json.GetLong(response, "id") != 1
                || (response.TryGetValue("error", out var err) && err != null)
                || !response.TryGetValue("result", out var result))
            {
                var msg = response != null && response.TryGetValue("error", out var e) && e != null ? e.ToString() : "清风响应异常";
                throw new InvalidOperationException(msg);
            }
            return result;
        }
    }

    private static async Task<byte[]> ReadExact(Stream stream, int size, CancellationToken token)
    {
        var buf = new byte[size];
        int offset = 0;
        while (offset < size)
        {
            int read = await stream.ReadAsync(buf, offset, size - offset, token).ConfigureAwait(false);
            if (read <= 0) throw new IOException("清风服务连接中断");
            offset += read;
        }
        return buf;
    }
}
