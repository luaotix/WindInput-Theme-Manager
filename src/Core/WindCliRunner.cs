using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Wtm.Core;

// Owns the child process, pipes, command-line escaping and the command deadline.
internal sealed class WindCliRunner(string programPath)
{
    internal string Run(string[] args)
    {
        if (!File.Exists(programPath) || !string.Equals(Path.GetFileName(programPath), "wind_input.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请启动清风或在设置中选择 wind_input.exe。");

        var psi = new ProcessStartInfo
        {
            FileName = programPath,
            Arguments = string.Join(" ", args.Select(QuoteArg)),
            WorkingDirectory = Path.GetDirectoryName(programPath) ?? "",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var k in psi.EnvironmentVariables.Keys.Cast<string>().ToList())
        {
            if (k.StartsWith("WIND_", StringComparison.OrdinalIgnoreCase))
                psi.EnvironmentVariables.Remove(k);
        }
        psi.EnvironmentVariables["WIND_INPUT_CLI_PIPED"] = "1";

        int timeoutMs = args.Length >= 2 && args[0] == "theme" && args[1] is "import" or "export" ? 35000 : 10000;
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动清风 CLI。");
        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(); } catch { }
            throw new TimeoutException("清风命令行响应超时。");
        }
        var stdout = outTask.Result;
        var stderr = errTask.Result;
        if (proc.ExitCode != 0)
        {
            var msg = string.IsNullOrWhiteSpace(stderr) ? (string.IsNullOrWhiteSpace(stdout) ? "无法连接清风" : stdout) : stderr;
            msg = msg.Trim();
            throw new InvalidOperationException(msg.Length > 500 ? msg.Substring(0, 500) : msg);
        }
        return stdout.Trim();
    }

    internal static string QuoteArg(string arg)
    {
        if (arg.Length == 0) return "\"\"";
        if (!arg.Any(c => c is ' ' or '\t' or '"')) return arg;
        var sb = new StringBuilder("\"");
        int backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { backslashes++; }
            else if (c == '"') { sb.Append('\\', backslashes * 2 + 1).Append('"'); backslashes = 0; }
            else { sb.Append('\\', backslashes).Append(c); backslashes = 0; }
        }
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }
}
