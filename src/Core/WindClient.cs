using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Wtm.Core;

/// <summary>WindInput operations and the fallback rules between its online and CLI interfaces.</summary>
public class WindClient
{
    public const string PipeName = "wind_input_ctrl";
    public const string PipePath = @"\\.\pipe\wind_input_ctrl";

    private readonly WindPipeTransport _transport = new();
    private readonly WindCliRunner _cli;
    private readonly bool _customScan;
    private readonly bool _useExplicitCli;

    public string ProgramPath { get; }
    public string DataDir { get; }
    public string UserThemesDir { get; set; }
    public PinyinIndex Pinyin { get; }
    public string Pipe { get; set; } = PipePath;
    public string EngineStamp { get; }
    public Dictionary<string, object?> FontPrefs { get; set; } = new(StringComparer.Ordinal);

    private static string DefaultProgramPath =>
        Environment.GetEnvironmentVariable("WTM_WIND") is { Length: > 0 } path ? path :
        Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "WindInput", "wind_input.exe");

    public WindClient(string? program = null, string? userThemesDir = null)
    {
        var defaultProg = DefaultProgramPath;
        ProgramPath = string.IsNullOrEmpty(program) ? defaultProg : program!;
        _cli = new WindCliRunner(ProgramPath);
        // Only adapters overriding the legacy public scan need its dictionary representation.
        _customScan = GetType().GetMethod(nameof(Scan), new[] { typeof(bool) })?.DeclaringType != typeof(WindClient);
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

    public virtual string Cli(params string[] args) => _cli.Run(args);

    public virtual object? Exchange(string method, Dictionary<string, object?> paramsDict, bool trackTimeout = false) =>
        _transport.Exchange(Pipe, method, paramsDict, trackTimeout);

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
        _transport.RequireIdleWriter();
        return Exchange(method, paramsDict, trackTimeout: method == "config.setItems");
    }

    public virtual Dictionary<string, object?> Phrase(string method, Dictionary<string, object?> paramsDict)
    {
        if (method == "phraseLibs.list")
        {
            // Older clients only expose the main user phrase dictionary.
            try { return new() { ["items"] = Exchange(method, paramsDict) }; }
            catch (InvalidOperationException ex) when (ex.Message == "unknown method: phraseLibs.list")
            { return new() { ["items"] = Array.Empty<object>() }; }
        }
        if (method is not ("phrase.listUser" or "phrase.add" or "phrase.update" or "phrase.setEnabled" or "phrase.remove"
            or "phraseLibs.entries" or "phraseLibs.add" or "phraseLibs.update" or "phraseLibs.remove"))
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

    public virtual (List<Dictionary<string, object?>> Items, string Current) Scan(bool planOnly = false)
    {
        var scan = ScanInstalled(planOnly);
        return (scan.Rows(planOnly), scan.Current);
    }

    internal ThemeScan ReadThemes(bool planOnly = false, LibraryScanCache? cache = null)
    {
        if (!_customScan) return ScanInstalled(planOnly, cache);
        var (rows, current) = Scan(planOnly);
        return ThemeScan.FromClient(rows, current, UserThemesDir);
    }

    private ThemeScan ScanInstalled(bool planOnly, LibraryScanCache? cache = null)
    {
        var (rows, current) = ScanRows(planOnly);
        return ThemeScanner.Scan(rows.Values, current, DataDir, UserThemesDir, Pinyin, EngineStamp, planOnly, cache);
    }

    public virtual byte[] Render(string key, string layout, string style, int? count = null)
        => RenderPreview(key, layout, style, count, "candidate");

    internal byte[] RenderCandidate(string target, string layout, string style, int? count, bool package, string? preedit = null)
        => !package && preedit == null ? Render(target, layout, style, count)
            : RenderPreview(target, layout, style, count, "candidate", package, preedit);

    public byte[] RenderToolbar(string key, string style) => RenderToolbar(key, style, package: false);

    internal byte[] RenderToolbar(string target, string style, bool package)
        => RenderPreview(target, "horizontal", style, null, "toolbar", package);

    private byte[] RenderPreview(string key, string layout, string style, int? count, string kind, bool package = false, string? preedit = null)
    {
        var points = Json.GetLong(FontPrefs, "points") ?? 28;
        var candidate = new Dictionary<string, object?> { ["font_size"] = points };
        if (count.HasValue) candidate["per_page"] = count.Value;
        if (preedit != null) candidate["preedit_display"] = preedit;
        var ui = new Dictionary<string, object?> { ["candidate"] = candidate };
        var font = new Dictionary<string, object?>();
        var family = Json.GetString(FontPrefs, "candidate");
        var weight = Json.GetLong(FontPrefs, "weight") ?? 0;
        if (!string.IsNullOrEmpty(family)) font["family"] = family;
        if (weight != 0) font["weight"] = weight;
        if (font.Count > 0) ui["font"] = font;

        var request = new Dictionary<string,object?>
        {
            [package ? "package" : "name"] = key,
            ["style"] = style,
            ["layout"] = layout,
            ["kind"] = kind,
            ["inline"] = true,
            ["ui"] = ui
        };
        if (kind == "toolbar") request["scale"] = 4;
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

    // Preserve the public helpers and the nested PinyinIndex type for Wtm.Core consumers.
    public static (Dictionary<string, Dictionary<string, object?>> Items, string Selected) ParseList(string output) =>
        ThemeScanner.ParseList(output);

    public static string InstalledPath(string root, string key) => ThemeScanner.InstalledPath(root, key);
    public static (string Series, string Title) ThemeName(string label, string author) => ThemeScanner.ThemeName(label, author);

    public static Dictionary<string, Dictionary<string, object?>> ProjectIndex(Workspace layout) =>
        ThemeScanner.ReadProjects(layout).ToDictionary(p => p.Key, p => ThemeRows.Project(p.Value, includePackages: false), StringComparer.Ordinal);

    public static Dictionary<string, object?> Describe(
        Dictionary<string, object?> row,
        string root,
        PinyinIndex pinyin,
        string engine,
        string? folder = null,
        Dictionary<string, object?>? metadata = null, bool planOnly = false) =>
        ThemeRows.Describe(ThemeScanner.DescribeItem(row, root, pinyin, engine, folder, metadata, planOnly), planOnly);

    public static string Slug(string text)
    {
        var normalized = text.ToLowerInvariant().Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
            if (char.IsLetterOrDigit(c)) sb.Append(c);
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
