using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Wtm.Core;

// Only the sampler and the children it starts after receiving its first
// request belong to this unnamed job. Never look up processes by name or PID.
internal sealed class PreviewSession : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public UIntPtr MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcesses;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public Limits Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits info, int length);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    private readonly SafeFileHandle _job = CreateJobObject(IntPtr.Zero, null);
    private readonly Task? _drainError;
    private Task<string?>? _response;
    private volatile bool _writing;
    internal Process Process { get; }

    internal PreviewSession(ProcessStartInfo start)
    {
        try
        {
            var limits = new ExtendedLimits { Basic = new Limits { Flags = KillOnJobClose } };
            if (_job.IsInvalid || !SetInformationJobObject(_job, JobObjectExtendedLimitInformation,
                ref limits, Marshal.SizeOf<ExtendedLimits>()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Process = Process.Start(start) ?? throw new InvalidOperationException("隔离预览未能启动。");
            if (!AssignProcessToJobObject(_job, Process.SafeHandle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            _drainError = Process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal Task<string?> ExchangeAsync(byte[] request)
    {
        var input = Process.StandardInput.BaseStream;
        var output = Process.StandardOutput;
        _writing = true;
        async Task<string?> Exchange()
        {
            try
            {
                await input.WriteAsync(request,0,request.Length).ConfigureAwait(false);
                await input.FlushAsync().ConfigureAwait(false);
            }
            finally { _writing = false; }
            return await output.ReadLineAsync().ConfigureAwait(false);
        }
        return _response = Exchange();
    }

    private static void CloseAfter(Task? task, params IDisposable[] streams)
    {
        void Close(Task? completed)
        {
            if (completed?.Exception is { } error) Trace.WriteLine(error);
            foreach (var stream in streams)
                try { stream.Dispose(); }
                catch (Exception ex) when (ex is IOException or InvalidOperationException) { Trace.WriteLine(ex.Message); }
        }
        if (task == null || task.IsCompleted) Close(task);
        else _ = task.ContinueWith(Close,TaskScheduler.Default);
    }

    public void Dispose()
    {
        if (_job.IsClosed) return;
        try
        {
            if (Process == null) return;
            // EOF normally lets Python release the desktop. If it has stopped
            // reading, closing the writer can itself block behind a full pipe.
            if (_writing) _job.Dispose();
            else CloseAfter(null,Process.StandardInput);
            if (!Process.WaitForExit(1500))
            {
                _job.Dispose();
                // Also covers a process that could not be assigned to the job.
                if (!Process.WaitForExit(250)) Process.Kill();
                Process.WaitForExit(500);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { Trace.WriteLine(e.Message); }
        finally
        {
            _job.Dispose();
            if (Process != null)
            {
                CloseAfter(_response,Process.StandardInput,Process.StandardOutput);
                CloseAfter(_drainError,Process.StandardError);
                Process.Dispose();
            }
        }
    }
}
