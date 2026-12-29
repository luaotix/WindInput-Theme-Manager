using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;
using static Wtm.Core.PhraseCommands;

namespace Wtm.Core;

internal sealed class PlanPaths(string? program)
{
    internal string CurrentProgram => program ??
        throw new InvalidOperationException("未指定 WTM 主程序路径，无法管理关联短语。");

    internal bool IsCurrent(string path) =>
        string.Equals(path, program, StringComparison.OrdinalIgnoreCase);

    internal string CheckProgram()
    {
        var target = CurrentProgram;
        if (!File.Exists(target)) throw new InvalidOperationException("当前程序已移动，请从新位置重新打开 WTM。");
        return target;
    }

    internal bool IsPathCandidate(Row row, Match command, HashSet<string> local)
    {
        if (!command.Success || Protected(row) || !local.Contains(command.Groups[3].Value)) return false;
        var literal = command.Groups[2].Value;
        var path = Unquote(literal);
        return !string.Equals(path, CurrentProgram, StringComparison.OrdinalIgnoreCase)
            && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !path.Any(char.IsControl) && Quote(path) == literal
            && Regex.IsMatch(path, @"\A(?:[a-zA-Z]:\\|\\\\)[^:*?""<>|]+\.exe\z", RegexOptions.IgnoreCase);
    }

    internal static string PathState(string path)
    {
        // Do not follow UNC paths or treat offline drives / access errors as missing files.
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return "unknown";
        try
        {
            var drive = new DriveInfo(path.Substring(0,3));
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) return "unknown";
            return (File.GetAttributes(path) & FileAttributes.Directory) == 0 ? "exists" : "unknown";
        }
        catch (FileNotFoundException) { return "missing"; }
        catch (DirectoryNotFoundException) { return "missing"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException) { return "unknown"; }
    }

    private static void CheckPath(PhraseEntry entry, ThemePlans plans)
    {
        var command = PlanCommand.Match(Value(entry.Original,"text"));
        if (entry.PathState == null || !command.Success || PathState(Unquote(command.Groups[2].Value)) != entry.PathState)
            throw new InvalidOperationException("原程序路径状态已变化，请刷新后重新选择。");
        plans.Load(command.Groups[3].Value);
    }

    internal static Row Repair(List<PhraseEntry> selected, string target, ThemePlans plans, PhraseStore store)
    {
        foreach (var entry in selected)
        {
            CheckPath(entry, plans);
            store.CheckOriginal(entry.Original, entry.Library);
        }

        // Finish and verify all backups before the first write, including disabled phrases.
        var backups = selected.Select(e => store.Backup(e.Original, e.Library)).ToList();
        var errors = new List<string>();
        for (int i = 0; i < selected.Count; ++i)
        {
            var entry = selected[i];
            var old = entry.Original;
            try
            {
                CheckPath(entry, plans);
                var text = Value(old,"text");
                var path = PlanCommand.Match(text).Groups[2];
                var updated = new Row
                {
                    ["text"] = text.Remove(path.Index, path.Length).Insert(path.Index, Quote(target)),
                    ["code"] = old["code"], ["enabled"] = old["enabled"],
                    ["weight"] = old["weight"], ["position"] = old["position"]
                };
                store.WriteChange(old, updated, backups[i], entry.Library, entry.Library);
            }
            catch (Exception ex)
            {
                var location = entry.Library switch { "" => "主词库", "主词库" => "主词库（分库）", _ => entry.Library };
                errors.Add($"{location} · {Value(old,"code")} · {entry.Parsed.Name}　{ex.Message}");
            }
        }
        return new Row { ["updated"] = selected.Count - errors.Count, ["errors"] = errors,
            ["backupDir"] = Path.GetDirectoryName(backups[0]) };
    }
}
