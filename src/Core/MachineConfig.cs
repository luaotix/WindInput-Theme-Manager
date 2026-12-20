using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Wtm.Core;

public static class MachineConfig
{
    public static (string Profile, bool Existing) CurrentLocation { get; } =
        WtmData.Locate(AppDomain.CurrentDomain.BaseDirectory, WtmData.DefaultLocalRoot(),
            Environment.GetEnvironmentVariable("WTM_DATA_DIR"));

    public static Dictionary<string, object?> Load(string profile)
    {
        try
        {
            var path = Path.Combine(profile, "machine.json");
            if (!File.Exists(path)) return new(StringComparer.Ordinal);
            var raw = PathUtil.ReadUtf8Lenient(path);
            return Json.AsDict(Json.Deserialize(raw)) ?? new(StringComparer.Ordinal);
        }
        catch
        {
            return new(StringComparer.Ordinal);
        }
    }

    public static Dictionary<string, string> GetAliases(Dictionary<string, object?> local)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (local.TryGetValue("aliases", out var raw) && Json.AsDict(raw) is { } dict)
        {
            foreach (var kv in dict)
            {
                if (kv.Value is string s) result[kv.Key] = s;
            }
        }
        return result;
    }

    public static string DefaultProject(Dictionary<string, object?> local, string appDir)
    {
        var p = Json.GetString(local, "project");
        return !string.IsNullOrEmpty(p) ? PathUtil.TrimEndSep(p!) : PathUtil.TrimEndSep(Path.Combine(appDir, "Workspace"));
    }
}
