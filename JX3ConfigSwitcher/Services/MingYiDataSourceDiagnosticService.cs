using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JX3ConfigSwitcher.Services;

public sealed record MingYiDataSourceStatus(
    string Account, bool? CombatLogEnabled, int ChatDatabaseCount, DateTime? LatestChatWrite,
    int CombatLogCount, DateTime? LatestCombatLogWrite, string Summary, IReadOnlyList<string>? Aliases = null)
{
    public bool HasChat => ChatDatabaseCount > 0;
    public bool HasCombatLog => CombatLogCount > 0;
}

public sealed class MingYiDataSourceDiagnosticService
{
    private static readonly string[] CombatLogSettings =
    [
        "MY_CombatLogs.bEnableInDungeon",
        "MY_CombatLogs.bEnable"
    ];
    private readonly MingYiSettingsReader _settingsReader;

    public MingYiDataSourceDiagnosticService(MingYiSettingsReader? settingsReader = null) =>
        _settingsReader = settingsReader ?? new MingYiSettingsReader();

    public IReadOnlyList<MingYiDataSourceStatus> Inspect(string gameRoot, IReadOnlyCollection<string>? accountFilter = null)
    {
        var wanted = accountFilter?.Select(MingYiGkpLedgerReader.NormalizeAccount).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<MingYiDataSourceStatus>();
        foreach (var myData in FindDirectories(gameRoot, "my#data", 6))
        {
            var globalSetting = ReadCombatLogSetting(Path.Combine(myData, "!all-users@zhcn_hd", "config", "settings.db"));
            foreach (var accountDirectory in SafeDirectories(myData).Where(path =>
                         Path.GetFileName(path).Contains('@', StringComparison.Ordinal)
                         && !Path.GetFileName(path).StartsWith('!') && !Path.GetFileName(path).StartsWith('#')))
            {
                var folderAccount = MingYiGkpLedgerReader.NormalizeAccount(Path.GetFileName(accountDirectory));
                var identity = MingYiGkpLedgerReader.ReadAccountIdentity(accountDirectory);
                var account = string.IsNullOrWhiteSpace(identity.LoginAccount) ? folderAccount : identity.LoginAccount;
                if (wanted is not null && !wanted.Contains(folderAccount) && !wanted.Contains(identity.GlobalId)
                    && !wanted.Contains(identity.LoginAccount)) continue;
                var enabled = ReadCombatLogSetting(Path.Combine(accountDirectory, "config", "settings.db")) ?? globalSetting;
                var chatFiles = SafeFiles(Path.Combine(accountDirectory, "userdata", "chat_log"), "*.v2.db");
                var combatFiles = SafeFiles(Path.Combine(accountDirectory, "userdata", "combat_logs"), "*.jcl");
                var summary = enabled == false ? "战斗记录未开启；聊天记账可用，Boss 击杀不可自动确认"
                    : combatFiles.Count == 0 ? enabled == true ? "战斗记录已开启，但还没有 JCL；进一次副本后再检查"
                        : "没有检测到 JCL，也无法从设置确认战斗记录已开启"
                    : "聊天与 JCL 均可用于自动扫描";
                result.Add(new MingYiDataSourceStatus(account, enabled, chatFiles.Count, LatestWrite(chatFiles),
                    combatFiles.Count, LatestWrite(combatFiles), summary,
                    [folderAccount, identity.GlobalId, identity.LoginAccount]));
            }
        }
        return result.GroupBy(item => item.Account, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var rows = group.ToList();
                bool? enabled = rows.Any(item => item.CombatLogEnabled == true) ? true
                    : rows.All(item => item.CombatLogEnabled == false) ? false : null;
                var chatCount = rows.Sum(item => item.ChatDatabaseCount);
                var combatCount = rows.Sum(item => item.CombatLogCount);
                var summary = enabled == false ? "战斗记录未开启；聊天记账可用，Boss 击杀不可自动确认"
                    : combatCount == 0 ? enabled == true ? "战斗记录已开启，但还没有 JCL；进一次副本后再检查"
                        : "没有检测到 JCL，也无法从设置确认战斗记录已开启"
                    : "聊天与 JCL 均可用于自动扫描";
                return new MingYiDataSourceStatus(group.Key, enabled, chatCount,
                    rows.Where(item => item.LatestChatWrite is not null).Max(item => item.LatestChatWrite),
                    combatCount, rows.Where(item => item.LatestCombatLogWrite is not null).Max(item => item.LatestCombatLogWrite), summary,
                    rows.SelectMany(item => item.Aliases ?? [item.Account]).Where(value => !string.IsNullOrWhiteSpace(value))
                        .Select(MingYiGkpLedgerReader.NormalizeAccount).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            })
            .OrderBy(item => item.Account).ToList();
    }

    private bool? ReadCombatLogSetting(string databasePath)
    {
        try
        {
            var settings = _settingsReader.ReadDatabase(databasePath);
            var value = CombatLogSettings
                .Select(key => settings.FirstOrDefault(item => item.Key.Equals(key, StringComparison.Ordinal))?.Value)
                .FirstOrDefault(item => item is not null);
            return value switch
            {
                MingYiLuaBoolean item => item.Value,
                MingYiLuaNumber item => Math.Abs(item.Value) > double.Epsilon,
                MingYiLuaString item when bool.TryParse(item.Value, out var parsed) => parsed,
                MingYiLuaString item when double.TryParse(item.Value, out var number) => Math.Abs(number) > double.Epsilon,
                _ => null
            };
        }
        catch { return null; }
    }

    private static IReadOnlyList<string> FindDirectories(string root, string name, int maxDepth)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return [];
        var result = new List<string>();
        var pending = new Queue<(string Path, int Depth)>();
        pending.Enqueue((root, 0));
        while (pending.Count > 0)
        {
            var (path, depth) = pending.Dequeue();
            if (depth >= maxDepth) continue;
            foreach (var child in SafeDirectories(path))
            {
                if (Path.GetFileName(child).Equals(name, StringComparison.OrdinalIgnoreCase)) result.Add(child);
                else if (!Path.GetFileName(child).Equals("userdata", StringComparison.OrdinalIgnoreCase)) pending.Enqueue((child, depth + 1));
            }
        }
        return result;
    }

    private static IReadOnlyList<string> SafeDirectories(string path)
    { try { return Directory.Exists(path) ? Directory.EnumerateDirectories(path).ToList() : []; } catch { return []; } }
    private static IReadOnlyList<string> SafeFiles(string path, string pattern)
    { try { return Directory.Exists(path) ? Directory.EnumerateFiles(path, pattern).ToList() : []; } catch { return []; } }
    private static DateTime? LatestWrite(IReadOnlyList<string> paths) => paths.Count == 0 ? null : paths.Max(File.GetLastWriteTime);
}
