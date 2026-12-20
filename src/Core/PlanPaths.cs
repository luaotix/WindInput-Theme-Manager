using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class GroupPhrase
{
    private string CurrentProgram => _lib.ProgramFile ??
        throw new InvalidOperationException("未指定 WTM 主程序路径，无法管理关联短语。");

    private bool IsPathCandidate(Row row, Match command, HashSet<string> local)
    {
        if (!command.Success || Protected(row) || !local.Contains(command.Groups[3].Value)) return false;
        var literal = command.Groups[2].Value;
        var path = Unquote(literal);
        return !string.Equals(path, CurrentProgram, StringComparison.OrdinalIgnoreCase)
            && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && !path.Any(char.IsControl) && Quote(path) == literal
            && Regex.IsMatch(path, @"\A(?:[a-zA-Z]:\\|\\\\)[^:*?""<>|]+\.exe\z", RegexOptions.IgnoreCase);
    }

    private static string PathState(string path)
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

    private void CheckPath(Entry entry)
    {
        var command = PlanCommand.Match(Value(entry.Original,"text"));
        if (entry.PathState == null || !command.Success || PathState(Unquote(command.Groups[2].Value)) != entry.PathState)
            throw new InvalidOperationException("原程序路径状态已变化，请刷新后重新选择。");
        _lib.Plans.Load(command.Groups[3].Value);
    }

    // The view may only select handles from the last plan page. It cannot supply a path or expression.
    public Row RepairPlanPaths(List<string> ids) => SwitchGate.Enter(() =>
    {
        SwitchGate.Check(_lib);
        if (ids.Count == 0 || ids.Distinct().Count() != ids.Count)
            throw new ArgumentException("请选择要更新的关联短语。");
        var target = CurrentProgram;
        if (!File.Exists(target)) throw new InvalidOperationException("当前程序已移动，请从新位置重新打开 WTM。");
        var selected = ids.Select(GetEntry).ToList();
        foreach (var entry in selected)
        {
            CheckPath(entry);
            CheckOriginal(entry.Original);
        }

        // Finish and verify all backups before the first write, including disabled phrases.
        var backups = selected.Select(e => Backup(e.Original)).ToList();
        var errors = new List<string>();
        for (int i = 0; i < selected.Count; ++i)
        {
            var entry = selected[i];
            var old = entry.Original;
            try
            {
                CheckPath(entry);
                var text = Value(old,"text");
                var path = PlanCommand.Match(text).Groups[2];
                var updated = new Row
                {
                    ["text"] = text.Remove(path.Index, path.Length).Insert(path.Index, Quote(target)),
                    ["code"] = old["code"], ["enabled"] = old["enabled"],
                    ["weight"] = old["weight"], ["position"] = old["position"]
                };
                WriteChange(old, updated, backups[i]);
            }
            catch (Exception ex)
            {
                errors.Add($"{Value(old,"code")} · {entry.Parsed.Name}　{ex.Message}");
            }
            _entries.Remove(ids[i]);
        }
        _lib.Storage.Maintain("Phrases");
        return new Row { ["updated"] = selected.Count - errors.Count, ["errors"] = errors,
            ["backupDir"] = Path.GetDirectoryName(backups[0]) };
    });
}
