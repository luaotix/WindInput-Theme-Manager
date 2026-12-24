using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Wtm.Core;

/// <summary>
/// Port of wind.py. Connects to WindInput via CLI (theme list/import/export/preview/config)
/// and named pipe IPC (theme.list, theme.renderPreview, theme.delete, config.*, phrase.*).
/// </summary>
public class WindClient
{
    public const string PipeName = "wind_input_ctrl";
    public const string PipePath = @"\\.\pipe\wind_input_ctrl";

    private static readonly Regex ListRowRegex = new(@"^\s*(\*?)\s*(.+?)\s+(内置|用户)(?:\s+(.+?))?\s*$", RegexOptions.Compiled);
    private static readonly Regex HexColorRegex = new(@"^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
    private static readonly Regex TagSplitRegex = new(@"[,，、]", RegexOptions.Compiled);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError=true)]
    private static extern bool CancelIoEx(Microsoft.Win32.SafeHandles.SafePipeHandle handle, IntPtr overlapped);

    private volatile Task? _pendingRoomWrite;
    private readonly bool _useExplicitCli;

    public string ProgramPath { get; }
    public string DataDir { get; }
    public string UserThemesDir { get; set; }
    public PinyinIndex Pinyin { get; }
    public string Pipe { get; set; } = PipePath;
    public string EngineStamp { get; }
    public Dictionary<string, object?> FontPrefs { get; set; } = new(StringComparer.Ordinal);

    public WindClient(string? program = null, string? userThemesDir = null)
    {
        var defaultProg = Environment.GetEnvironmentVariable("WTM_WIND");
        if (string.IsNullOrEmpty(defaultProg))
            defaultProg = Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "WindInput", "wind_input.exe");

        ProgramPath = string.IsNullOrEmpty(program) ? defaultProg! : program!;
        // An explicitly selected installation can differ from the process
        // serving the default pipe. Keep the existing CLI checks in that case.
        _useExplicitCli = !string.IsNullOrEmpty(program)
            && !string.Equals(program, defaultProg, StringComparison.OrdinalIgnoreCase);
        DataDir = Path.Combine(Path.GetDirectoryName(ProgramPath) ?? "", "data");
        UserThemesDir = !string.IsNullOrEmpty(userThemesDir)
            ? userThemesDir!
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming", "WindInput", "themes");
        Pinyin = new PinyinIndex(Path.Combine(DataDir, "pinyin_map.txt"));
        EngineStamp = File.Exists(ProgramPath) ? PathUtil.MtimeTicks(ProgramPath).ToString() : "unknown";
    }

    public static (Dictionary<string, Dictionary<string, object?>> Items, string Selected) ParseList(string output)
    {
        var items = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        var selected = new List<string>();
        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.IsNullOrWhiteSpace(rawLine)) continue;
            var match = ListRowRegex.Match(rawLine);
            if (!match.Success)
                throw new InvalidDataException("清风的主题列表格式已变化，请检查客户端版本。");
            var star = match.Groups[1].Value;
            var key = match.Groups[2].Value;
            var source = match.Groups[3].Value;
            var label = match.Groups[4].Value;
            if (items.ContainsKey(key))
                throw new InvalidDataException("清风返回了重复的主题 ID。");
            items[key] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = key,
                ["display_name"] = label,
                ["builtin"] = source == "内置"
            };
            if (star.Length > 0) selected.Add(key);
        }
        if (selected.Count != 1)
            throw new InvalidDataException("未能从清风在线列表确认当前主题。");
        return (items, selected[0]);
    }

    public static string Slug(string text)
    {
        var normalized = text.ToLowerInvariant().Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    public static string InstalledPath(string root, string key)
    {
        if (string.IsNullOrEmpty(key) || Path.GetFileName(key) != key || key is "." or ".." || key.Contains(':'))
            throw new ArgumentException("主题 ID 不能解析为单个目录名");
        var rootFull = PathUtil.TrimEndSep(root);
        var place = PathUtil.TrimEndSep(Path.Combine(rootFull, key));
        var parent = Path.GetDirectoryName(place) ?? "";
        if (!string.Equals(PathUtil.TrimEndSep(parent), rootFull, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("主题路径超出了安装目录");
        return place;
    }

    public static (string Series, string Title) ThemeName(string label, string author)
    {
        var parts = label.Split('·').Select(p => p.Trim()).ToArray();
        if (parts.Length < 2 || parts.Any(string.IsNullOrEmpty))
            return ("", label);
        var byAuthor = string.Equals(parts[0], author.Trim(), StringComparison.OrdinalIgnoreCase);
        if (parts.Length == 2)
            return (byAuthor ? "" : parts[0], parts[1]);
        if (byAuthor)
        {
            var split3 = label.Split(['·'], 3);
            return (parts[1], split3[2].Trim());
        }
        return ("", label);
    }

    public static Dictionary<string, Dictionary<string, object?>> ProjectIndex(Workspace layout)
    {
        var projects = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var role in new[] { "archive", "projects" })
        {
            var skipPrefixes = new List<string>();
            foreach (var (folder, files, _) in layout.Walk(role))
            {
                if (skipPrefixes.Any(p => PathUtil.IsRelativeTo(folder, p))) continue;
                if (!files.Any(f => string.Equals(f, "theme.toml", StringComparison.OrdinalIgnoreCase))) continue;
                var tomlPath = Path.Combine(folder, "theme.toml");
                try
                {
                    if (!PathUtil.IsDirectPath(tomlPath)) continue;
                    var raw = File.ReadAllBytes(tomlPath);
                    string text;
                    bool readable = true;
                    try { text = PathUtil.DecodeUtf8Strict(raw); }
                    catch (DecoderFallbackException)
                    {
                        // Tomlyn 拒绝 U+FFFD。仅供索引识别未损坏的名称，不将代替字符写回工程。
                        readable = false;
                        text = Encoding.UTF8.GetString(raw).Replace('\uFFFD', '\uFFFC');
                    }
                    var config = TomlMini.Parse(text);
                    var meta = TomlMini.GetTable(config, "meta");
                    var key = TomlMini.GetString(meta, "name");
                    if (string.IsNullOrWhiteSpace(key) || (!readable && key!.Contains('\uFFFC'))) continue;
                    string Field(string name)
                    {
                        var value = TomlMini.GetString(meta, name) ?? "";
                        return !readable && value.Contains('\uFFFC') ? "" : value;
                    }
                    projects[key!] = new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["path"] = layout.Relative(folder),
                        ["editable"] = role == "projects",
                        ["tomlCreated"] = CreatedMs(tomlPath),
                        ["tomlModified"] = PathUtil.MtimeMs(tomlPath),
                        ["shelved"] = role == "archive",
                        ["version"] = readable && meta != null && meta.TryGetValue("version", out var v) ? v?.ToString() ?? "" : Field("version"),
                        ["description"] = Field("description"),
                        ["terms"] = readable ? ProjectMeta.Terms(meta!) : null,
                        ["tags"] = Field("tags")
                    };
                    skipPrefixes.Add(folder);
                }
                catch { }
            }
        }
        return projects;
    }

    internal static long CreatedMs(string path)
    {
        var stamp = File.GetCreationTimeUtc(path);
        return stamp.Year > 1601 ? new DateTimeOffset(stamp).ToUnixTimeMilliseconds() : 0;
    }

    public static Dictionary<string, object?> Describe(
        Dictionary<string, object?> row,
        string root,
        PinyinIndex pinyin,
        string engine,
        string? folder = null,
        Dictionary<string, object?>? metadata = null, bool planOnly = false)
    {
        var key = row["name"]?.ToString() ?? "";
        var label = row.TryGetValue("display_name", out var dn) && dn is string dns && dns.Length > 0 ? dns : key;
        var builtin = row.TryGetValue("builtin", out var bi) && bi is true;
        var rowVersion = row.TryGetValue("version", out var rv) ? rv?.ToString() ?? "" : "";

        Dictionary<string, object?> config = new(StringComparer.Ordinal);
        long modifiedMs = 0, created = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes(engine + key + rowVersion));
        try
        {
            var place = folder ?? InstalledPath(root, key);
            if (folder != null && File.Exists(place))
            {
                modifiedMs = PathUtil.MtimeMs(place);
                sha.AppendData(Encoding.UTF8.GetBytes(PathUtil.MtimeTicks(place).ToString()));
            }
            else
            {
                var toml = Path.Combine(place, "theme.toml");
                var raw = File.ReadAllBytes(toml);
                modifiedMs = PathUtil.MtimeMs(toml);
                if (!planOnly) created = CreatedMs(toml);
                sha.AppendData(raw);
                config = TomlMini.Parse(PathUtil.DecodeUtf8Strict(raw));
                var assetsDir = Path.Combine(place, "assets");
                if (!planOnly && Directory.Exists(assetsDir))
                {
                    foreach (var asset in Directory.EnumerateFileSystemEntries(assetsDir, "*", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var info = new FileInfo(asset);
                        long size = info.Exists ? info.Length : 0;
                        var ticks = info.LastWriteTimeUtc.Ticks;
                        sha.AppendData(Encoding.UTF8.GetBytes($"{info.Name}:{size}:{ticks}"));
                        var ms = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                        if (ms > modifiedMs) modifiedMs = ms;
                    }
                }
            }
        }
        catch { }

        var sourceMeta = TomlMini.GetTable(config, "meta") ?? metadata;
        var meta = sourceMeta ?? new Dictionary<string, object?>(StringComparer.Ordinal);
        var author = (row.TryGetValue("author", out var ra) ? ra?.ToString() : null)
                     ?? (meta.TryGetValue("author", out var ma) ? ma?.ToString() : null)
                     ?? "";
        var (series, title) = ThemeName(label, author);

        var tagsList = new List<string>();
        if (meta.TryGetValue("tags", out var rawTags) && rawTags != null)
        {
            if (rawTags is string ts)
                tagsList.AddRange(TagSplitRegex.Split(ts).Select(t => t.Trim()).Where(t => t.Length > 0));
            else if (rawTags is IEnumerable<object?> seq)
                tagsList.AddRange(seq.OfType<string>().Select(t => t.Trim()).Where(t => t.Length > 0));
        }

        if (planOnly) return new() { ["id"]=key, ["title"]=title, ["builtin"]=builtin, ["author"]=author, ["series"]=series, ["tags"]=tagsList };
        string color = "#ccd9e6";
        var colors = TomlMini.GetTable(config, "colors");
        if (colors != null && colors.TryGetValue("bg", out var bgVal))
        {
            var strBg = bgVal is string s ? s
                : bgVal is Dictionary<string, object?> d ? TomlMini.GetString(d, "light") : null;
            if (strBg != null && HexColorRegex.IsMatch(strBg)) color = strBg;
        }

        var version = !string.IsNullOrEmpty(rowVersion)
            ? rowVersion
            : (meta.TryGetValue("version", out var mv) ? mv?.ToString() ?? "" : "");

        long sizeBytes = row.TryGetValue("size_bytes", out var sb) && sb != null ? Convert.ToInt64(sb) : 0L;
        var description = meta.TryGetValue("description", out var md) && md != null ? md.ToString() ?? "" : "";
        var revision = PathUtil.ToHex(sha.GetHashAndReset()).Substring(0, 24);

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = key,
            ["label"] = label,
            ["marketName"] = TomlMini.GetString(meta, "name") ?? label,
            ["title"] = title,
            ["series"] = series,
            ["mine"] = false,
            ["author"] = author,
            ["version"] = version,
            ["stage"] = builtin ? "builtin" : "other",
            ["bytes"] = sizeBytes,
            ["builtin"] = builtin,
            ["description"] = description,
            ["terms"] = sourceMeta != null ? ProjectMeta.Terms(sourceMeta) : null,
            ["tags"] = tagsList,
            ["bg"] = color,
            ["updated"] = modifiedMs,
            ["tomlCreated"] = created,
            ["spelling"] = pinyin.Spell(label),
            ["revision"] = revision
        };
    }

    public virtual string Cli(params string[] args)
    {
        if (!File.Exists(ProgramPath) || !string.Equals(Path.GetFileName(ProgramPath), "wind_input.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请启动清风或在设置中选择 wind_input.exe。");

        var psi = new ProcessStartInfo
        {
            FileName = ProgramPath,
            Arguments = string.Join(" ", args.Select(QuoteArg)),
            WorkingDirectory = Path.GetDirectoryName(ProgramPath) ?? "",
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
                ? "短语请求超过清风单次通信的 16 MiB 上限，请减少主题数量或改用主题方案。"
                : "请求超过清风单次通信的 16 MiB 上限。");
        return payload;
    }

    public virtual object? Exchange(string method, Dictionary<string, object?> paramsDict, bool trackTimeout = false)
    {
        const string prefix = @"\\.\pipe\";
        var reqBytes = EncodeRequest(method, paramsDict);
        var name = Pipe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? Pipe.Substring(prefix.Length) : Pipe;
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

    public virtual object? Query(string method, Dictionary<string, object?> paramsDict)
    {
        if (method is not ("theme.list" or "theme.renderPreview"))
            throw new ArgumentException("不支持的读取请求");
        return Exchange(method, paramsDict);
    }

    public virtual (Dictionary<string, Dictionary<string, object?>> Items, string Selected) Listing() =>
        ParseList(Cli("theme", "list"));

    public virtual Dictionary<string, object?>? InstalledInfo(string key)
    {
        var arr = Json.AsArray(Query("theme.list", new()));
        if (arr == null) return null;
        return arr.Select(Json.AsDict).FirstOrDefault(r => r != null && Json.GetString(r, "name") == key);
    }

    public virtual object? RoomRpc(string method, Dictionary<string, object?> paramsDict)
    {
        if (method is not ("config.getItem" or "config.setItems"))
            throw new ArgumentException("不支持的试打操作。");
        if (_pendingRoomWrite is { IsCompleted: false })
            throw new InvalidOperationException("清风仍在处理上一次试打写入，请稍后重试。");
        _pendingRoomWrite = null;
        return Exchange(method, paramsDict, trackTimeout: method == "config.setItems");
    }

    public virtual Dictionary<string, object?> Phrase(string method, Dictionary<string, object?> paramsDict)
    {
        if (method is not ("phrase.listUser" or "phrase.add" or "phrase.update" or "phrase.setEnabled" or "phrase.remove"))
            throw new ArgumentException("不支持的短语操作。");
        return Json.AsDict(Exchange(method, paramsDict)) ?? new();
    }

    public virtual void RemoveTheme(string key)
    {
        InstalledPath(UserThemesDir, key);
        var res = Json.AsDict(Exchange("theme.delete", new() { ["name"] = key }));
        if (Json.GetBool(res, "ok") != true)
            throw new InvalidOperationException("清风未确认卸载。");
    }

    private static bool IsTruthy(object? v) => v switch
    {
        null => false,
        bool b => b,
        int i => i != 0,
        long l => l != 0,
        string s => s.Length > 0,
        Array a => a.Length > 0,
        System.Collections.ICollection c => c.Count > 0,
        _ => true
    };

    internal static bool ConfigApplied(Dictionary<string,object?>? result, int expected) =>
        result != null && Json.GetLong(result, "applied") == expected &&
        !(result.TryGetValue("skipped", out var skipped) && IsTruthy(skipped)) &&
        !(result.TryGetValue("needsRestart", out var restart) && IsTruthy(restart));

    private string ReadOnlineTheme()
    {
        const string field = "ui.theme.name";
        var reply = Json.AsDict(Exchange("config.getItem", new() { ["key"] = field }));
        if (Json.GetString(reply, "key") != field || string.IsNullOrEmpty(Json.GetString(reply, "value")))
            throw new InvalidDataException("无法确认清风当前主题。");
        return Json.GetString(reply, "value")!;
    }

    // Only a complete, consistent read can replace the CLI's starred theme list.
    private bool TryOnlineList(out Dictionary<string, Dictionary<string, object?>> rows, out string current)
    {
        rows = new(StringComparer.Ordinal);
        current = "";
        try
        {
            var details = Json.AsArray(Query("theme.list", new()));
            if (details == null || details.Length == 0) return false;
            foreach (var obj in details)
            {
                var row = Json.AsDict(obj);
                var id = Json.GetString(row, "name");
                if (string.IsNullOrWhiteSpace(id) || Json.GetBool(row,"builtin")==null || rows.ContainsKey(id!))
                {
                    rows.Clear();
                    return false;
                }
                rows.Add(id!, row!);
            }
            current = ReadOnlineTheme();
            return rows.ContainsKey(current);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or InvalidDataException or TimeoutException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private (Dictionary<string, Dictionary<string, object?>> Items, string Current) ScanRows(bool planOnly)
    {
        Dictionary<string, Dictionary<string, object?>>? online = null;
        if ((planOnly || !_useExplicitCli) && TryOnlineList(out online, out var selected)) return (online, selected);
        var (rows, current) = Listing();
        try
        {
            // Reuse a valid directory even when config.getItem was unavailable.
            var details = online != null ? online.Values.ToArray() : Json.AsArray(Query("theme.list", new()));
            if (details != null)
            {
                foreach (var obj in details)
                {
                    var d = Json.AsDict(obj);
                    var nm = Json.GetString(d, "name");
                    if (nm != null && rows.TryGetValue(nm, out var target)
                        && Json.GetBool(d, "builtin") == Json.GetBool(target, "builtin"))
                    {
                        foreach (var kv in d!) target[kv.Key] = kv.Value;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or InvalidDataException or TimeoutException
            or UnauthorizedAccessException or System.Text.Json.JsonException) { Trace.WriteLine(ex.Message); }
        return (rows, current);
    }

    public virtual (List<Dictionary<string, object?>> Items, string Current) Scan(bool planOnly=false)
    {
        var (rows, current) = ScanRows(planOnly);
        var items = new List<Dictionary<string, object?>>();
        foreach (var row in rows.Values)
        {
            var builtin = row.TryGetValue("builtin", out var b) && b is true;
            var key = row["name"]?.ToString() ?? "";
            var root = builtin ? Path.Combine(DataDir, "themes") : UserThemesDir;
            if (row.TryGetValue("dir", out var dirObj) && dirObj is string dirStr && dirStr.Length > 0
                && string.Equals(PathUtil.FileName(dirStr), key, StringComparison.Ordinal))
            {
                root = Path.GetDirectoryName(PathUtil.TrimEndSep(dirStr)) ?? root;
                if (!builtin) UserThemesDir = root;
            }
            var item = Describe(row, root, Pinyin, EngineStamp, planOnly:planOnly);
            item["installed"] = true;
            item["project"] = null;
            items.Add(item);
        }
        return (items, current);
    }

    public virtual byte[] Render(string key, string layout, string style, int? count = null)
        => RenderPreview(key, layout, style, count, "candidate");

    public byte[] RenderToolbar(string key, string style)
        => RenderPreview(key, "horizontal", style, null, "toolbar");

    private byte[] RenderPreview(string key, string layout, string style, int? count, string kind)
    {
        var points = Json.GetLong(FontPrefs, "points") ?? 28;
        var candidate = new Dictionary<string, object?> { ["font_size"] = points };
        if (count.HasValue) candidate["per_page"] = count.Value;
        var ui = new Dictionary<string, object?> { ["candidate"] = candidate };
        var font = new Dictionary<string, object?>();
        var family = Json.GetString(FontPrefs, "candidate");
        var weight = Json.GetLong(FontPrefs, "weight") ?? 0;
        if (!string.IsNullOrEmpty(family)) font["family"] = family;
        if (weight != 0) font["weight"] = weight;
        if (font.Count > 0) ui["font"] = font;

        var request = new Dictionary<string,object?>
        {
            ["name"] = key,
            ["style"] = style,
            ["layout"] = layout,
            ["kind"] = kind,
            ["inline"] = true,
            ["ui"] = ui
        };
        if(kind=="toolbar")request["scale"]=4;
        var res = Json.AsDict(Query("theme.renderPreview",request));
        var b64 = Json.GetString(res, "png") ?? throw new InvalidDataException("清风未返回有效预览");
        var data = Convert.FromBase64String(b64);
        if (data.Length < 8 || data[0] != 0x89 || data[1] != 0x50 || data[2] != 0x4E || data[3] != 0x47
            || data[4] != 0x0D || data[5] != 0x0A || data[6] != 0x1A || data[7] != 0x0A)
            throw new InvalidDataException("清风未返回有效预览");
        return data;
    }

    public virtual string Switch(string key, string expected, bool plan=false)
    {
        Dictionary<string, Dictionary<string, object?>> rows = null!;
        string before = "";
        bool online = (plan || !_useExplicitCli) && TryOnlineList(out rows, out before);
        if (!online) (rows,before) = Listing();
        if (before != expected)
            throw new InvalidOperationException("当前主题已在其他窗口更改，请重新选择。");
        if (!rows.ContainsKey(key))
            throw new ArgumentException("目标主题已不在清风列表中。");
        if (key == before) return before;
        if (online)
        {
            // Never retry a possibly applied write via the CLI.
            var items = new[] { new Dictionary<string, object?> { ["key"]="ui.theme.name", ["value"]=key } };
            var result = Json.AsDict(Exchange("config.setItems", new() { ["items"]=items }));
            if (!ConfigApplied(result, 1) || ReadOnlineTheme() != key)
                throw new InvalidOperationException("清风未确认切换成功，请检查正在使用的主题。");
            return before;
        }
        var reply = Cli("config", "set", "ui.theme.name", key);
        if (reply.Contains("下次启动") || reply.Contains("未运行"))
            throw new InvalidOperationException("清风在切换时离线，配置可能已写入，未确认生效。");
        if (Listing().Selected != key)
            throw new InvalidOperationException("清风未确认切换成功，请检查正在使用的主题。");
        return before;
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

    public sealed class PinyinIndex
    {
        private readonly Dictionary<char, string> _words = new();

        public PinyinIndex(string path)
        {
            if (!File.Exists(path)) return;
            try
            {
                foreach (var line in PathUtil.ReadUtf8Lenient(path).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!line.StartsWith("U+", StringComparison.Ordinal)) continue;
                    int colon = line.IndexOf(':');
                    if (colon < 0) continue;
                    var code = line.Substring(2, colon - 2);
                    var sounds = line.Substring(colon + 1);
                    if (int.TryParse(code, System.Globalization.NumberStyles.HexNumber, null, out var cp) && cp is >= 0 and <= 0xFFFF)
                    {
                        var first = sounds.Split('#')[0].Split(',')[0];
                        _words[(char)cp] = Slug(first);
                    }
                }
            }
            catch { }
        }

        public List<string> Spell(string text)
        {
            var words = text.Select(c => _words.TryGetValue(c, out var s) ? s : c.ToString()).ToArray();
            var full = Slug(string.Concat(words));
            var initials = Slug(string.Concat(words.Where(w => w.Length > 0).Select(w => w[0])));
            return [full, initials];
        }
    }
}
