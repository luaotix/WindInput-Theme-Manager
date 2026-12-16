using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("清风输入法主题管理器")]
[assembly: AssemblyProduct("WindInput Theme Manager")]
[assembly: AssemblyFileVersion("0.5.0.0")]
[assembly: AssemblyVersion("0.5.0.0")]
[assembly: AssemblyInformationalVersion("0.5.0")]

static class Launcher {
    [STAThread]
    static int Main() {
        var root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Modules");
        var host = Path.Combine(root, "清风主题管理器.exe");
        var python = Path.Combine(root, "runtime", "python.exe");
        try {
            foreach (var file in new [] {host, python, Path.Combine(root, "manager.py"),
                    Path.Combine(root, "desktop", "index.html"), Path.Combine(root, "runtime", "python314.zip")})
                if (!File.Exists(file)) throw new FileNotFoundException("缺少文件 " + Path.GetFileName(file));
            var options = new ProcessStartInfo(host) { WorkingDirectory = root, UseShellExecute = false };
            options.EnvironmentVariables["WTM_PYTHON"] = python;
            using (Process.Start(options)) {}
            return 0;
        } catch (Exception ex) {
            MessageBox.Show("无法启动 WTM。请完整解压下载包，保留 Modules 文件夹。\n\n" + ex.Message,
                "清风输入法主题管理器", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
