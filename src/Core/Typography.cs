using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Wtm.Core;

/// <summary>
/// Port of typography.py. Reads only name and fvar tables of local OpenType/TrueType fonts.
/// </summary>
public static class Typography
{
    public sealed class AxisInfo
    {
        public string tag { get; set; } = "";
        public string name { get; set; } = "";
        public double min { get; set; }
        public double @default { get; set; }
        public double max { get; set; }
    }

    public sealed class FontSettings
    {
        public string ui { get; set; } = "";
        public int size { get; set; } = 14;
        public Dictionary<string, double> axes { get; set; } = new(StringComparer.Ordinal);
        public string candidate { get; set; } = "";
        public int points { get; set; } = 28;
        public int weight { get; set; } = 0;
    }

    private static readonly Regex AxisTagRegex = new(@"^[a-zA-Z0-9 ]{4}$", RegexOptions.Compiled);
    private static readonly HashSet<string> FontExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".ttf", ".otf", ".ttc", ".otc" };

    private static readonly object CacheLock = new();
    private sealed record Face(string Family, string RenderName, List<AxisInfo> Axes, HashSet<string> Aliases);
    private sealed record FontFile(long Size, long Modified, List<Face> Faces);
    private static Dictionary<string,FontFile> _fontFiles = new(StringComparer.OrdinalIgnoreCase);
    private sealed record Catalog(Dictionary<string,List<AxisInfo>> Families, Dictionary<string,List<AxisInfo>> Accepted,
        Dictionary<string,string> RenderNames);
    private static Catalog? _inventoryCache;

    public static IEnumerable<(string Family, List<AxisInfo> Axes)> ReadFaces(string path) =>
        ReadFont(path).Select(face => (face.Family,face.Axes));

    private static List<Face> ReadFont(string path)
    {
        using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs);

        byte[] ReadAt(long offset, int count)
        {
            if (offset < 0 || count < 0 || count > fs.Length - offset) throw new EndOfStreamException();
            fs.Seek(offset, SeekOrigin.Begin);
            var data = br.ReadBytes(count);
            if (data.Length != count) throw new EndOfStreamException();
            return data;
        }

        ushort ReadU16BE(byte[] b, int o) => (ushort)((b[o] << 8) | b[o + 1]);
        uint ReadU32BE(byte[] b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
        int ReadI32BE(byte[] b, int o) => (int)ReadU32BE(b, o);

        uint[] offsets = [0u];
        var magic = ReadAt(0, 4);
        if (magic[0] == (byte)'t' && magic[1] == (byte)'t' && magic[2] == (byte)'c' && magic[3] == (byte)'f')
        {
            var countBuf = ReadAt(8, 4);
            uint count = Math.Min(ReadU32BE(countBuf, 0), 128u);
            var offBuf = ReadAt(12, (int)(count * 4));
            offsets = new uint[count];
            for (int i = 0; i < count; i++) offsets[i] = ReadU32BE(offBuf, i * 4);
        }

        var results = new List<Face>();
        foreach (var start in offsets)
        {
            var nTables = ReadU16BE(ReadAt(start + 4L, 2), 0);
            var tables = new Dictionary<string, (long Offset,int Size)>(StringComparer.Ordinal);
            var limit = Math.Min((int)nTables, 256);
            var dirBuf = ReadAt(start + 12L, limit * 16);
            for (int i = 0; i < limit; i++)
            {
                int o = i * 16;
                var tag = Encoding.ASCII.GetString(dirBuf, o, 4);
                var offset = ReadU32BE(dirBuf, o + 8);
                var size = ReadU32BE(dirBuf, o + 12);
                if ((tag == "name" || tag == "fvar") && size <= 1048576 && size <= fs.Length - offset)
                    tables[tag] = (offset,(int)size);
            }
            if (!tables.TryGetValue("name", out var name) || name.Size < 6) continue;

            // Read each table once. All subsequent offsets must stay in that
            // table, even when the following table contains plausible names.
            var recBuf = ReadAt(name.Offset, name.Size);
            ushort total = ReadU16BE(recBuf, 2);
            ushort stringsOffset = ReadU16BE(recBuf, 4);
            if (stringsOffset < 6 + total * 12 || stringsOffset > recBuf.Length) continue;
            var names = new Dictionary<int, (int Rank, string Value)>();
            var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? english=null, typographic=null;
            int recLimit = Math.Min((int)total, 4096);
            for (int i = 0; i < recLimit; i++)
            {
                int o = 6 + i * 12;
                ushort platform = ReadU16BE(recBuf, o);
                ushort lang = ReadU16BE(recBuf, o + 4);
                ushort nameId = ReadU16BE(recBuf, o + 6);
                ushort length = ReadU16BE(recBuf, o + 8);
                ushort pos = ReadU16BE(recBuf, o + 10);
                if ((platform != 0 && platform != 3) || length > 256 || (nameId != 1 && nameId != 16 && nameId < 256))
                    continue;
                int rank = lang switch { 0x0804 => 3, 0x0409 => 2, 0 => 1, _ => 0 };
                if (length % 2 != 0 || stringsOffset + pos + length > recBuf.Length) continue;
                var value = Encoding.BigEndianUnicode.GetString(recBuf, stringsOffset + pos, length).Trim();
                if (value.Length == 0 || value.Any(char.IsControl)) continue;
                if (nameId is 1 or 16)
                {
                    if (value.StartsWith("@", StringComparison.Ordinal)) continue;
                    aliases.Add(value);
                    if (lang==0x0409)
                    {
                        if (nameId==16) typographic=value;
                        else english=value;
                    }
                }
                if (!names.TryGetValue(nameId, out var existing) || rank > existing.Rank)
                    names[nameId] = (rank, value);
            }

            string family = names.TryGetValue(16, out var typ) ? typ.Value
                : names.TryGetValue(1, out var fam) ? fam.Value : "";
            if (family.Length == 0 || family.StartsWith("@", StringComparison.Ordinal)) continue;

            var axes = new List<AxisInfo>();
            if (tables.TryGetValue("fvar", out var fvar) && fvar.Size >= 16)
            {
                var ab = ReadAt(fvar.Offset, fvar.Size);
                ushort startAxes = ReadU16BE(ab, 4);
                ushort axisCount = ReadU16BE(ab, 8);
                ushort stride = ReadU16BE(ab, 10);
                int aLimit = startAxes >= 16 && stride >= 20 ? Math.Min((int)axisCount, 32) : 0;
                for (int i = 0; i < aLimit; i++)
                {
                    var pos = startAxes + i * stride;
                    if (pos + 20 > ab.Length) break;
                    var tagBytes = Encoding.ASCII.GetString(ab, pos, 4);
                    int lo = ReadI32BE(ab, pos + 4);
                    int def = ReadI32BE(ab, pos + 8);
                    int hi = ReadI32BE(ab, pos + 12);
                    ushort flags = ReadU16BE(ab, pos + 16);
                    ushort labelId = ReadU16BE(ab, pos + 18);
                    if ((flags & 1) != 0 || lo > def || def > hi || lo == hi || !AxisTagRegex.IsMatch(tagBytes)
                        || axes.Any(axis => axis.tag == tagBytes))
                        continue;
                    var axisName = names.TryGetValue(labelId, out var nm) ? nm.Value : tagBytes;
                    axes.Add(new AxisInfo
                    {
                        tag = tagBytes,
                        name = axisName,
                        min = lo / 65536.0,
                        @default = def / 65536.0,
                        max = hi / 65536.0
                    });
                }
            }
            // Keep the localised label for preferences. DirectWrite/Chromium
            // may match only the English Windows family of a variable font.
            results.Add(new Face(family, typographic ?? english ?? family, axes, aliases));
        }
        return results;
    }

    public static Dictionary<string, List<AxisInfo>> Inventory(bool refresh=false) => ReadCatalog(refresh).Families;

    // An empty list is a static family. A missing family on this machine uses the
    // system stack, without overwriting the choice in the portable profile.
    internal static List<AxisInfo>? UiAxes(Dictionary<string,object?> settings)
    {
        var family = Json.GetString(settings, "ui");
        if (family == null || family.Length == 0) return new();
        return ReadCatalog().Accepted.TryGetValue(family, out var axes) ? axes : null;
    }

    internal static string? UiRenderName(Dictionary<string,object?> settings)
    {
        var name = Json.GetString(settings,"ui");
        return name is { Length: >0 } && ReadCatalog().RenderNames.TryGetValue(name,out var match) ? match : null;
    }

    // A saved alias remains editable with the axes of its own face. It need not
    // turn into another permanent choice in either of the two family selectors.
    internal static object EditorInventory(Dictionary<string,object?> settings)
    {
        var catalog=ReadCatalog(refresh:true);
        var saved=new Dictionary<string,List<AxisInfo>>(StringComparer.Ordinal);
        foreach (var field in new[] { "ui", "candidate" })
            if (Json.GetString(settings,field) is string name && catalog.Accepted.TryGetValue(name,out var axes))
                saved[name]=axes;
        return new { families=catalog.Families, saved, renderNames=catalog.RenderNames };
    }

    private static Catalog ReadCatalog(bool refresh=false)
    {
        lock (CacheLock)
        {
            if (!refresh && _inventoryCache != null) return _inventoryCache;
            var files = new Dictionary<string,FontFile>(StringComparer.OrdinalIgnoreCase);
            var fonts = new Dictionary<string, List<AxisInfo>>(StringComparer.OrdinalIgnoreCase);
            var accepted = new Dictionary<string, List<AxisInfo>>(StringComparer.OrdinalIgnoreCase);
            var renderNames = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            static void Add(Dictionary<string,List<AxisInfo>> map,string name,List<AxisInfo> axes)
            {
                if (!map.TryGetValue(name,out var prior) || axes.Count>prior.Count) map[name]=axes;
            }
            foreach (var envName in new[] { "WINDIR", "LOCALAPPDATA" })
            {
                var parent = Environment.GetEnvironmentVariable(envName);
                if (string.IsNullOrEmpty(parent)) continue;
                var folder = envName == "WINDIR"
                    ? Path.Combine(parent, "Fonts")
                    : Path.Combine(parent, "Microsoft", "Windows", "Fonts");
                if (!Directory.Exists(folder)) continue;
                FileInfo[] entries;
                try { entries = new DirectoryInfo(folder).GetFiles(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                foreach (var file in entries)
                {
                    if (!FontExtensions.Contains(file.Extension)) continue;
                    try
                    {
                        var path = file.FullName;
                        var size = file.Length;
                        var modified = file.LastWriteTimeUtc.Ticks;
                        if (!_fontFiles.TryGetValue(path,out var cached) || cached.Size != size || cached.Modified != modified)
                            cached = new FontFile(size,modified,ReadFont(path));
                        files[path] = cached;
                        foreach (var face in cached.Faces)
                        {
                            Add(fonts,face.Family,face.Axes);
                            if (ReferenceEquals(fonts[face.Family],face.Axes))
                            {
                                if (face.Family!=face.RenderName) renderNames[face.Family]=face.RenderName;
                                else renderNames.Remove(face.Family);
                            }
                            foreach (var alias in face.Aliases) Add(accepted,alias,face.Axes);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is IndexOutOfRangeException)
                    {
                    }
                }
            }
            // Publish the picker choices and validation names together after a refresh.
            _fontFiles = files;
            return _inventoryCache = new Catalog(fonts,accepted,renderNames);
        }
    }

    public static Dictionary<string, object?> Validate(Dictionary<string, object?>? values,
        Dictionary<string,object?>? previous = null)
    {
        values ??= new();
        int ReadInt(string field, int fallback) =>
            values.TryGetValue(field, out var raw)
                ? (raw is int i ? i : raw is long l && l is >= int.MinValue and <= int.MaxValue ? (int)l : throw new ArgumentException("字号或字重超出范围。"))
                : fallback;

        int size = ReadInt("size", 14);
        int points = ReadInt("points", 28);
        int weight = ReadInt("weight", 0);
        if (size is < 12 or > 18 || points is < 10 or > 72 || weight is < 0 or > 950)
            throw new ArgumentException("字号或字重超出范围。");

        var inv = ReadCatalog().Accepted;
        string ReadFont(string field)
        {
            if (!values.TryGetValue(field, out var raw) || raw == null) return "";
            if (raw is not string s) throw new ArgumentException("所选字体未安装，请重新选择。");
            if (s.Length > 0 && !inv.ContainsKey(s) && s != Json.GetString(previous, field))
                throw new ArgumentException("所选字体未安装，请重新选择。");
            return s;
        }

        string ui = ReadFont("ui");
        string candidate = ReadFont("candidate");

        var limits = ui.Length > 0 && inv.TryGetValue(ui, out var list)
            ? list.ToDictionary(a => a.tag, StringComparer.Ordinal)
            : new Dictionary<string, AxisInfo>(StringComparer.Ordinal);

        var outAxes = new Dictionary<string, object?>(StringComparer.Ordinal);
        var priorAxes = previous != null && ui.Length > 0 && ui == Json.GetString(previous,"ui") &&
            previous.TryGetValue("axes", out var saved) ? Json.AsDict(saved) : null;
        if (values.TryGetValue("axes", out var rawAxes) && rawAxes != null)
        {
            var dict = Json.AsDict(rawAxes) ?? throw new ArgumentException("字体参数错误。");
            foreach (var kv in dict)
            {
                var num = kv.Value switch
                {
                    int i => (double)i,
                    long l => l,
                    float f => f,
                    double d => d,
                    decimal m => (double)m,
                    _ => throw new ArgumentException("可变轴超出了字体支持的范围。")
                };
                // A moved profile or a replaced font may have old coordinates.
                // Allow only values already saved for that same face to round-trip.
                bool unchanged = Json.GetDouble(priorAxes,kv.Key) == num;
                if (double.IsNaN(num) || double.IsInfinity(num) ||
                    (!unchanged && (!limits.TryGetValue(kv.Key, out var lim) || num < lim.min || num > lim.max)))
                    throw new ArgumentException("可变轴超出了字体支持的范围。");
                outAxes[kv.Key] = num;
            }
        }

        return new Dictionary<string, object?>
        {
            ["ui"] = ui,
            ["size"] = size,
            ["axes"] = outAxes,
            ["candidate"] = candidate,
            ["points"] = points,
            ["weight"] = weight
        };
    }
}
