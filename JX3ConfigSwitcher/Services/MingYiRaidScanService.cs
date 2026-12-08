using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JX3ConfigSwitcher.Services;

/// <summary>把 JCL Boss 证据与现有聊天账目合并为一场副本候选。</summary>
public sealed class MingYiRaidScanService
{
    private static readonly TimeSpan SessionGap = TimeSpan.FromHours(2);
    private static readonly TimeSpan ChatBeforeRaid = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan ChatAfterRaid = TimeSpan.FromHours(2);
    private readonly MingYiGkpLedgerReader _chatReader;
    private readonly MingYiCombatLogReader _combatReader;
    private readonly DungeonMapNameStore _mapNameStore;

    public MingYiRaidScanService(
        MingYiGkpLedgerReader? chatReader = null,
        MingYiCombatLogReader? combatReader = null,
        DungeonMapNameStore? mapNameStore = null)
    {
        _chatReader = chatReader ?? new MingYiGkpLedgerReader();
        _combatReader = combatReader ?? new MingYiCombatLogReader();
        _mapNameStore = mapNameStore ?? new DungeonMapNameStore();
    }

    public static bool HasFinancialActivity(MingYiGkpLedgerRecord record) =>
        decimal.Truncate(record.IncomeGold) > 0 || decimal.Truncate(record.ExpenseGold) > 0;

    public IReadOnlyList<MingYiGkpLedgerRecord> ReadAll(
        string gameRoot,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> accountCharacterNames,
        DungeonCatalog catalog,
        DateTime since,
        int maximumRecords = 200)
    {
        var chatRecords = _chatReader.ReadAll(gameRoot, accountCharacterNames, Math.Max(maximumRecords, 80), includeGkpHints: true)
            .ToList();
        var sessions = new List<CombatSession>();
        var manualMapNames = _mapNameStore.Load();
        foreach (var myData in FindDirectories(gameRoot, "my#data", 6))
        {
            foreach (var accountDirectory in SafeDirectories(myData).Where(IsAccountDirectory))
            {
                var identity = MingYiGkpLedgerReader.ReadAccountIdentity(accountDirectory);
                var folderAccount = MingYiGkpLedgerReader.NormalizeAccount(Path.GetFileName(accountDirectory));
                var aliases = new[] { folderAccount, identity.GlobalId, identity.LoginAccount }
                    .Where(value => !string.IsNullOrWhiteSpace(value)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var knownCharacters = accountCharacterNames
                    .Where(pair => aliases.Contains(MingYiGkpLedgerReader.NormalizeAccount(pair.Key)))
                    .SelectMany(pair => pair.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (knownCharacters.Count == 0) continue;

                var account = string.IsNullOrWhiteSpace(identity.LoginAccount) ? folderAccount : identity.LoginAccount;
                var logs = _combatReader.ReadRange(accountDirectory, since, catalog);
                sessions.AddRange(Cluster(account, identity, knownCharacters, logs, catalog, manualMapNames));
            }
        }

        var consumedChat = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<MingYiGkpLedgerRecord>();
        foreach (var session in sessions.OrderBy(item => item.StartedAt))
        {
            var chat = chatRecords.Where(item => !consumedChat.Contains(item.SourceId)
                    && item.IncomeSource != "其他收入"
                    && !item.SourceId.Contains(":chat-money:", StringComparison.Ordinal)
                    && AccountsMatch(item.Account, session.Account)
                    && (string.IsNullOrWhiteSpace(item.CharacterName) || string.IsNullOrWhiteSpace(session.CharacterName)
                        || item.CharacterName.Equals(session.CharacterName, StringComparison.OrdinalIgnoreCase))
                    && item.RecordTime >= session.StartedAt - ChatBeforeRaid
                    && item.RecordTime <= session.EndedAt + ChatAfterRaid)
                .OrderBy(item => RaidSimilarity(item.RaidName, session.RaidName))
                .ThenBy(item => Math.Abs((item.RecordTime - session.EndedAt).TotalSeconds))
                .FirstOrDefault();
            if (chat is not null)
            {
                consumedChat.Add(chat.SourceId);
                result.Add(chat with
                {
                    RaidName = session.RaidName,
                    BossNames = session.Kills.Select(item => item.BossName).Distinct().ToList(),
                    CharacterName = ResolveCharacter(chat.CharacterName, session.CharacterName),
                    Server = string.IsNullOrWhiteSpace(chat.Server) ? session.Server : chat.Server,
                    Summary = $"{chat.Summary}；JCL 确认 {session.Kills.Count} 个 Boss",
                    ScanSource = "JCL+聊天",
                    Evidence = (chat.Evidence ?? []).Concat(ToEvidence(session)).ToList(),
                    MapId = session.MapId
                });
                continue;
            }

            result.Add(new MingYiGkpLedgerRecord(
                session.SourceId,
                session.Account,
                session.RaidName,
                session.EndedAt,
                0,
                0,
                0,
                0,
                [],
                session.Kills.Select(item => item.BossName).Distinct().ToList(),
                session.CharacterName,
                session.Server,
                $"JCL 确认 {session.Kills.Count} 个 Boss；未匹配到聊天结算，可编辑后确认",
                "副本收入",
                "JCL",
                ToEvidence(session),
                session.MapId));
        }

        result.AddRange(chatRecords.Where(item => !consumedChat.Contains(item.SourceId)));
        return result.GroupBy(item => item.SourceId, StringComparer.OrdinalIgnoreCase).Select(group => group.First())
            .OrderByDescending(item => item.RecordTime).Take(Math.Max(1, maximumRecords)).ToList();
    }

    private static IReadOnlyList<CombatSession> Cluster(
        string account,
        MingYiAccountIdentity identity,
        IReadOnlyList<string> knownCharacters,
        IReadOnlyList<MingYiCombatLogEvidence> logs,
        DungeonCatalog catalog,
        IReadOnlyDictionary<int, string> manualMapNames)
    {
        var result = new List<CombatSession>();
        var current = new List<MingYiCombatLogEvidence>();
        foreach (var log in logs.OrderBy(item => item.StartedAt))
        {
            if (current.Count > 0 && (log.MapId != current[^1].MapId || log.StartedAt - current[^1].StartedAt > SessionGap))
            {
                AddCurrent();
                current.Clear();
            }
            current.Add(log);
        }
        AddCurrent();
        return result;

        void AddCurrent()
        {
            if (current.Count == 0) return;
            var first = current[0];
            var mapInfo = catalog.TryGet(first.MapId, out var resolvedMap) ? resolvedMap : null;
            var directlyConfirmed = current.Where(item => item.Verdict == CombatLogVerdict.Kill).ToList();
            var kills = InferSequentialKills(current, mapInfo?.Bosses);
            if (kills.Count == 0) return;
            var raidName = mapInfo is not null ? mapInfo.Label
                : manualMapNames.TryGetValue(first.MapId, out var manualName) ? manualName : first.RaidName;
            var characterName = !string.IsNullOrWhiteSpace(identity.CharacterName)
                && knownCharacters.Contains(identity.CharacterName, StringComparer.OrdinalIgnoreCase)
                    ? identity.CharacterName : knownCharacters.Count == 1 ? knownCharacters[0] : string.Empty;
            // 推断补齐不能改变 SourceId，否则同一场会留下修复前后的两张候选卡。
            var fingerprint = string.Join('|', directlyConfirmed.Select(item => Path.GetFileName(item.FilePath)));
            result.Add(new CombatSession(
                $"{account}:jcl-session:{StableHash(fingerprint)}", account, raidName, first.MapId,
                current.Min(item => item.FightStartedAt ?? item.StartedAt),
                current.Max(item => item.FightEndedAt ?? item.StartedAt), characterName, identity.Server, kills));
        }
    }

    /// <summary>
    /// 团队副本 Boss 按目录顺序线性推进。若后续 Boss 已有可靠击杀证据，则此前缺失的 Boss
    /// 必然已经通过；这种缺口通常来自掉线期间没有 JCL，或单个 JCL 缺少可识别的死亡事件。
    /// </summary>
    internal static IReadOnlyList<MingYiCombatLogEvidence> InferSequentialKills(
        IReadOnlyList<MingYiCombatLogEvidence> logs,
        IReadOnlyList<string>? orderedBosses)
    {
        var confirmed = logs.Where(item => item.Verdict == CombatLogVerdict.Kill).ToList();
        if (orderedBosses is null || orderedBosses.Count == 0 || confirmed.Count == 0) return confirmed;

        var furthestIndex = confirmed
            .Select(item => IndexOfBoss(orderedBosses, item.BossName))
            .Where(index => index >= 0)
            .DefaultIfEmpty(-1)
            .Max();
        if (furthestIndex < 0) return confirmed;

        var result = new List<MingYiCombatLogEvidence>(furthestIndex + 1);
        for (var index = 0; index <= furthestIndex; index++)
        {
            var bossName = orderedBosses[index];
            var existingKill = confirmed.FirstOrDefault(item => BossMatches(item, bossName));
            if (existingKill is not null)
            {
                result.Add(existingKill);
                continue;
            }

            var source = logs.LastOrDefault(item => BossMatches(item, bossName))
                ?? confirmed.OrderBy(item => item.StartedAt).Last();
            result.Add(source with
            {
                SourceId = $"{source.SourceId}:inferred:{index}",
                FileBossName = bossName,
                BossName = bossName,
                Verdict = CombatLogVerdict.Kill,
                VerdictReason = "后续 Boss 已击杀，按线性副本进度补齐（可能为掉线期间缺失）"
            });
        }

        return result;
    }

    private static int IndexOfBoss(IReadOnlyList<string> bosses, string bossName)
    {
        for (var index = 0; index < bosses.Count; index++)
        {
            if (string.Equals(bosses[index], bossName, StringComparison.OrdinalIgnoreCase)) return index;
        }
        return -1;
    }

    private static bool BossMatches(MingYiCombatLogEvidence evidence, string bossName) =>
        string.Equals(evidence.BossName, bossName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(evidence.FileBossName, bossName, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<MingYiLedgerEvidence> ToEvidence(CombatSession session) => session.Kills.Select(item =>
        new MingYiLedgerEvidence(item.FightEndedAt ?? item.StartedAt, "JCL", item.BossName,
            $"{Path.GetFileName(item.FilePath)}：{item.VerdictReason}")).ToList();

    private static string ResolveCharacter(string chatCharacter, string combatCharacter) =>
        string.IsNullOrWhiteSpace(chatCharacter) || chatCharacter == "未匹配" ? combatCharacter : chatCharacter;

    private static bool AccountsMatch(string left, string right) => string.Equals(
        MingYiGkpLedgerReader.NormalizeAccount(left), MingYiGkpLedgerReader.NormalizeAccount(right), StringComparison.OrdinalIgnoreCase);

    private static int RaidSimilarity(string chatRaid, string combatRaid)
    {
        if (string.Equals(chatRaid, combatRaid, StringComparison.OrdinalIgnoreCase)) return 0;
        if (combatRaid.Contains(chatRaid, StringComparison.OrdinalIgnoreCase)
            || chatRaid.Contains(combatRaid, StringComparison.OrdinalIgnoreCase)) return 1;
        return chatRaid is "其他" or "其他收入" ? 2 : 3;
    }

    private static string StableHash(string value)
    {
        unchecked
        {
            ulong hash = 14695981039346656037;
            foreach (var character in value) { hash ^= character; hash *= 1099511628211; }
            return hash.ToString("x16");
        }
    }

    private static bool IsAccountDirectory(string path)
    {
        var name = Path.GetFileName(path);
        return name.Contains('@', StringComparison.Ordinal) && !name.StartsWith('!') && !name.StartsWith('#');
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

    private sealed record CombatSession(string SourceId, string Account, string RaidName, int MapId,
        DateTime StartedAt, DateTime EndedAt, string CharacterName, string Server, IReadOnlyList<MingYiCombatLogEvidence> Kills);
}
