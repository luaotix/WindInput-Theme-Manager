using System;
using System.IO;

namespace Wtm.Core;

internal static class ThemeBackup
{
    internal static string Export(WindClient wind, string key, string folder, ThemeBackupPolicy policy, bool market = false)
    {
        PathUtil.SafePart(key);
        if (policy.Managed && !PathUtil.IsDirectPath(folder)) throw new InvalidOperationException("备份目录无效，已保留原版。");
        var tempDir = Path.Combine(folder, $".wtm-exp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            if (policy.Managed && !PathUtil.IsDirectPath(tempDir)) throw new InvalidOperationException("备份目录已变化，已保留原版。");
            var path = Path.Combine(tempDir, "export.wtheme");
            if (market)
            {
                var result = Json.AsDict(wind.Exchange("theme.exportPackage",new() { ["slug"]=key,["path"]=path }));
                if (Json.GetBool(result,"ok") != true) throw new InvalidOperationException("清风未确认备份，已保留原版。");
            }
            else wind.Cli("theme", "export", key, path);
            var (packageName, version) = ThemeArchive.Identity(path);
            ThemeArchive.VerifyZipIntegrity(path);
            if (policy.Managed && !market) wind.Cli("theme", "preview", path);
            var stem = ThemeBackupPolicy.ExportStem(policy.Managed || market ? packageName : key, version);
            var dest = Path.Combine(folder, stem + ".wtheme");
            int i = 1;
            while (File.Exists(dest))
            {
                i++;
                dest = Path.Combine(folder, $"{stem} ({i}).wtheme");
            }
            if (policy.Managed && !PathUtil.IsDirectPath(folder)) throw new InvalidOperationException("备份目录已变化，已保留原版。");
            File.Move(path, dest);
            return dest;
        }
        finally
        {
            try
            {
                if (PathUtil.IsDirectPath(tempDir))
                {
                    var temp = Path.Combine(tempDir, "export.wtheme");
                    if (PathUtil.IsSafeFile(temp, tempDir)) File.Delete(temp);
                    Directory.Delete(tempDir, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
