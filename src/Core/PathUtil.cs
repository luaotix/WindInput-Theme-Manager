using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Wtm.Core;

public static class PathUtil
{
    private static readonly Regex ReservedNameRegex =
        new(@"^(con|prn|aux|nul|com\d|lpt\d)[ ]*(\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly char[] InvalidFileChars =
        Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?']).Distinct().ToArray();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(
        SafeFileHandle hFile, StringBuilder lpszFilePath, uint cchFilePath, uint dwFlags);

    private const uint FILE_READ_ATTRIBUTES = 0x80;
    private const uint FILE_SHARE_ALL = 0x07;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long Created, Accessed, Written, Changed;
        public uint Attributes;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out FileBasicInfo info, int size);

    // ChangeTime also catches overwrites that preserve LastWriteTime and file size.
    internal static (long Created, long Written, long Changed)? ScanStamp(string path)
    {
        using var file = CreateFileW(path, FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (file.IsInvalid || !GetFileInformationByHandleEx(file, 0 /* FileBasicInfo */, out var info, Marshal.SizeOf<FileBasicInfo>())
            || info.Changed <= 0) return null;
        return (info.Created, info.Written, info.Changed);
    }

    public static string FullPath(string path) => Path.GetFullPath(path);

    // Explorer's Copy as path encloses the full path in a single pair of quotes.
    public static string InputPath(string? value)
    {
        var path = value?.Trim() ?? "";
        return path.Length >= 2 && path[0] == '"' && path[path.Length - 1] == '"'
            ? path.Substring(1, path.Length - 2) : path;
    }

    public static bool IsAbsolute(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        // On Windows Path.IsPathRooted returns true for "\foo" or "C:foo", so check properly.
        if (path!.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        return path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/');
    }

    public static string TrimEndSep(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return full;
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static string? FileName(string path)
    {
        var trimmed = TrimEndSep(path);
        var root = Path.GetPathRoot(trimmed) ?? "";
        if (string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFileName(trimmed);
    }

    public static bool HasDotDotSegment(string path)
    {
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => p == "..");
    }

    public static bool IsRelativeTo(string path, string baseDir)
    {
        var p = TrimEndSep(path);
        var b = TrimEndSep(baseDir);
        if (string.Equals(p, b, StringComparison.OrdinalIgnoreCase)) return true;
        if (!b.EndsWith("\\", StringComparison.Ordinal)) b += "\\";
        return p.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    public static string RelativePath(string baseDir, string path)
    {
        var b = TrimEndSep(baseDir);
        var p = TrimEndSep(path);
        if (string.Equals(p, b, StringComparison.OrdinalIgnoreCase)) return ".";
        if (!b.EndsWith("\\", StringComparison.Ordinal)) b += "\\";
        if (!p.StartsWith(b, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"路径不在基目录下：{path}");
        return p.Substring(b.Length).Replace('\\', '/');
    }

    public static int SegmentCount(string path)
    {
        var parts = TrimEndSep(path).Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length;
    }

    public static bool IsReparsePoint(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return false;
        }
    }

    // For a file about to be created, check the closest existing ancestor.
    // Do not treat a permission error (or an inaccessible drive) as a missing file.
    public static bool IsDirectPath(string path)
    {
        try
        {
            string full = TrimEndSep(path);
            while (true)
            {
                try
                {
                    if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) return false;
                    break;
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    var parent = Path.GetDirectoryName(full);
                    if (string.IsNullOrEmpty(parent)) return false;
                    full = parent;
                }
            }
            return MatchesPath(full,FinalPath(full));
        }
        catch { return false; }
    }

    private static bool MatchesPath(string full,string? resolved)
    {
        if (resolved == null) return false;
        if (string.Equals(resolved, full, StringComparison.OrdinalIgnoreCase)) return true;
        // A substituted drive can have a different physical root. Only allow
        // that substitution; redirects anywhere below the root still fail.
        var root = Path.GetPathRoot(full)!;
        if (root.Length != 3 || root[1] != ':') return false;
        var physical = FinalPath(root);
        return physical != null && !string.Equals(physical, root, StringComparison.OrdinalIgnoreCase)
            && string.Equals(TrimEndSep(Path.Combine(physical, full.Substring(root.Length))),
                resolved, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? FinalPath(string full)
    {
        try
        {
            using var handle = CreateFileW(full, FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, IntPtr.Zero,
                OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
            return handle.IsInvalid ? null : FinalPath(handle);
        }
        catch { return null; }
    }

    private static string? FinalPath(SafeFileHandle handle)
    {
        var sb = new StringBuilder(1024);
        var len = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, 0 /* VOLUME_NAME_DOS */);
        if (len == 0) return null;
        if (len >= sb.Capacity)
        {
            sb = new StringBuilder((int)len + 2);
            len = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, 0);
            if (len == 0 || len >= sb.Capacity) return null;
        }
        var finalPath = sb.ToString();
        if (finalPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            finalPath = @"\\" + finalPath.Substring(8);
        else if (finalPath.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            finalPath = finalPath.Substring(4);
        return TrimEndSep(finalPath);
    }

    // The gallery can retain a token long after scanning the workspace. Check
    // the handle used for this read so a replaced ancestor cannot redirect it.
    public static byte[] ReadDirectBytes(string path)
    {
        var full = TrimEndSep(path);
        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("图片路径已变化，请刷新后重试。");
        using var stream = File.Open(full,FileMode.Open,FileAccess.Read,FileShare.Read);
        if (!MatchesPath(full,FinalPath(stream.SafeFileHandle)))
            throw new IOException("图片路径已变化，请刷新后重试。");
        return ReadContent(stream,stream.Length);
    }

    internal static byte[] ReadContent(Stream stream,long length)
    {
        if (length is < 0 or > int.MaxValue) throw new InvalidDataException("文件长度无效。");
        var raw = new byte[(int)length];
        for (int offset=0; offset<raw.Length;)
        {
            int read = stream.Read(raw,offset,raw.Length-offset);
            if (read == 0) throw new InvalidDataException("文件内容不完整。");
            offset += read;
        }
        if (stream.ReadByte() != -1) throw new InvalidDataException("文件大小与声明不符。");
        return raw;
    }

    public static bool IsReservedName(string name) => ReservedNameRegex.IsMatch(name);

    public static string SafePart(string text)
    {
        if (string.IsNullOrEmpty(text)
            || text is "." or ".."
            || text != Path.GetFileName(text)
            || text[text.Length - 1] is '.' or ' '
            || text.IndexOfAny(InvalidFileChars) >= 0
            || text.Any(c => c is < '\x20' or '\x7f')
            || IsReservedName(text))
        {
            throw new ArgumentException("无效的作品目录名");
        }
        return text;
    }

    public static bool IsSafeFile(string path, string root) =>
        File.Exists(path) && IsDirectPath(path) && IsRelativeTo(path, root);

    public static string ToPosix(string path) => path.Replace('\\', '/');

    public static byte[] Sha256Bytes(byte[] data)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(data);
    }

    public static byte[] Sha256File(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sha = SHA256.Create();
        return sha.ComputeHash(stream);
    }

    public static byte[] Sha256Stream(Stream stream)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(stream);
    }

    public static string ToHex(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    public static string Sha256Hex(string utf8Text) => ToHex(Sha256Bytes(Encoding.UTF8.GetBytes(utf8Text)));

    public static string Sha256Hex(byte[] data) => ToHex(Sha256Bytes(data));

    public static long MtimeMs(string path)
    {
        var utc = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : Directory.GetLastWriteTimeUtc(path);
        return new DateTimeOffset(utc).ToUnixTimeMilliseconds();
    }

    public static long MtimeTicks(string path) =>
        (File.Exists(path) ? File.GetLastWriteTimeUtc(path) : Directory.GetLastWriteTimeUtc(path)).Ticks;

    public static long FileSize(string path) => new FileInfo(path).Length;

    public static string ReadUtf8Lenient(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return new UTF8Encoding(false, throwOnInvalidBytes: false).GetString(bytes, start, bytes.Length - start);
    }

    public static string DecodeUtf8Strict(byte[] bytes)
    {
        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, start, bytes.Length - start);
    }

    public static bool BytesEqual(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    public static void OpenWithShell(string target)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
    }
}
