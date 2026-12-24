using System;
using System.IO;
using System.Runtime.InteropServices;
using Wtm.Core;

// .NET Framework 的 FolderBrowserDialog 只提供树形目录。使用系统文件对话框的文件夹模式。
internal static class PathPicker
{
    private const uint PickFolders = 0x20, ForceFileSystem = 0x40, PathMustExist = 0x800,
        FileMustExist = 0x1000, NoChangeDir = 0x8, FileSystemPath = 0x80058000;
    private const int Cancelled = unchecked((int)0x800704C7);

    internal static string? InitialDirectory(string? current)
    {
        string? path = PathUtil.InputPath(current);
        if (!PathUtil.IsAbsolute(path)) return null;
        try
        {
            path = PathUtil.TrimEndSep(path!);
            while (!string.IsNullOrEmpty(path) && !Directory.Exists(path))
                path = Path.GetDirectoryName(path);
            return path;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null; // 输入框中的路径可能还没填完。
        }
    }

    internal static string Validate(string op, string path)
    {
        if (op is "pickWorkspace" or "pickBackup")
        {
            if (!PathUtil.IsAbsolute(path) || !Directory.Exists(path))
                throw new ArgumentException("请选择一个已有的文件夹。");
            if (op == "pickWorkspace" && PathUtil.FileName(path) == null)
                throw new ArgumentException("请选择具体文件夹，不能使用盘符根目录。");
        }
        else
        {
            bool wind = op == "pickProgram";
            if (!PathUtil.IsAbsolute(path) || !File.Exists(path) ||
                !(wind ? string.Equals(Path.GetFileName(path), "wind_input.exe", StringComparison.OrdinalIgnoreCase)
                       : path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException(wind ? "请选择清风输入法的 wind_input.exe。" : "请选择文件管理器的 .exe 程序。");
        }
        return path;
    }

    internal static string? Show(IntPtr owner, string op, string? folder)
    {
        // 各用途独立保留系统浏览位置，当前输入框有路径时优先定位到该路径。
        var (title, client, pattern) = op switch
        {
            "pickWorkspace" => ("选择工作区目录", "dbbce5b3-44a7-4f66-971d-5bdfffb9aa29", ""),
            "pickBackup" => ("选择主题备份目录", "4f39d2e1-dab9-4b04-aac4-58d9e6cb47be", ""),
            "pickManager" => ("选择文件管理器", "78489940-3852-4501-ad25-8e1fbf6c741d", "*.exe"),
            "pickProgram" => ("选择清风输入法", "e71f7bfa-a501-43cd-a80e-889fc04cc380", "wind_input.exe"),
            _ => throw new ArgumentException("未知的路径用途。")
        };
        var dialog = (IFileDialog)new FileOpenDialog();
        try
        {
            var guid = new Guid(client);
            dialog.SetClientGuid(ref guid);
            dialog.SetTitle(title);
            dialog.GetOptions(out var options);
            dialog.SetOptions(options | ForceFileSystem | PathMustExist | NoChangeDir |
                (pattern.Length == 0 ? PickFolders : FileMustExist));
            if (pattern.Length != 0)
            {
                var filter = new Filter { Name = op == "pickManager" ? "应用程序" : "清风输入法", Pattern = pattern };
                dialog.SetFileTypes(1, ref filter);
            }
            if (!string.IsNullOrEmpty(folder))
            {
                var iid = typeof(IShellItem).GUID;
                if (SHCreateItemFromParsingName(folder!, IntPtr.Zero, ref iid, out var item) >= 0)
                {
                    try { dialog.SetFolder(item); }
                    finally { Marshal.ReleaseComObject(item); }
                }
            }
            int result = dialog.Show(owner);
            if (result == Cancelled) return null;
            Marshal.ThrowExceptionForHR(result);
            dialog.GetResult(out var selected);
            try
            {
                selected.GetDisplayName(FileSystemPath, out var path);
                return Validate(op, path);
            }
            finally { Marshal.ReleaseComObject(selected); }
        }
        finally { Marshal.ReleaseComObject(dialog); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Filter { public string Name, Pattern; }

    [ComImport, Guid("dc1c5a9c-e88a-4dde-a5a1-60f82a20aef7")]
    private class FileOpenDialog { }

    // 按 shobjidl_core.h 的虚表顺序声明，未调用的方法只保留槽位。
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        void GetDisplayName(uint type, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count, ref Filter filter);
        void SetFileTypeIndex();
        void GetFileTypeIndex();
        void Advise();
        void Unadvise();
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder();
        void SetFolder(IShellItem item);
        void GetFolder();
        void GetCurrentSelection();
        void SetFileName();
        void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel();
        void SetFileNameLabel();
        void GetResult(out IShellItem item);
        void AddPlace();
        void SetDefaultExtension();
        void Close();
        void SetClientGuid(ref Guid guid);
    }
}
