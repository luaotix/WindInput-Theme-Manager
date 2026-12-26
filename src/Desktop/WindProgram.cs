using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Wtm.Core;

// Resolve the client once for this process. CLI and window startup must pick the same installation.
internal static class WindProgram
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int processId);

    internal static string? ProcessImage(int id)
    {
        // Reading the executable path does not require module enumeration or VM read access.
        const uint queryLimitedInformation = 0x1000;
        using var handle = OpenProcess(queryLimitedInformation, false, id);
        if (handle.IsInvalid) return null;
        int size = 32768;
        var path = new StringBuilder(size);
        return QueryFullProcessImageName(handle, 0, path, ref size) ? path.ToString() : null;
    }

    internal static int? PipeServerId(string name)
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

    internal static void DetectForCurrentProcess()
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
}
