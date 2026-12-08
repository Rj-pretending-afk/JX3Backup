using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JX3ConfigSwitcher.Services;

public enum CombatLogVerdict
{
    Unknown,
    Wipe,
    Kill
}

public sealed record MingYiCombatLogEvidence(
    string SourceId,
    string Account,
    string FilePath,
    DateTime StartedAt,
    string RaidName,
    int MapId,
    string FileBossName,
    int BossTemplateId,
    string BossName,
    DateTime? FightStartedAt,
    DateTime? FightEndedAt,
    CombatLogVerdict Verdict,
    string VerdictReason);

internal sealed record MingYiCombatLogCacheEntry(
    long LastWriteTicks,
    long Length,
    string BossConfigurationKey,
    MingYiCombatLogEvidence Evidence);

/// <summary>只读解析茗伊 JCL。文件名元数据始终可用；只有正文出现可靠死亡信号才判定击杀。</summary>
public sealed class MingYiCombatLogReader
{
    private static readonly ConcurrentDictionary<string, MingYiCombatLogCacheEntry> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> LoadedCachePaths = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheFileGate = new();
    private readonly string _cachePath;
    private bool _cacheDirty;
    private static readonly Regex FileNamePattern = new(
        @"^(?<date>\d{4}-\d{2}-\d{2}-\d{2}-\d{2}-\d{2})-(?<raid>.+)\((?<map>\d+)\)-(?<boss>.*)\((?<bossId>\d+)\)\.jcl$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public MingYiCombatLogReader(string? baseDirectory = null)
    {
        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        _cachePath = Path.Combine(root, "data", "cache", "jcl-evidence-v1.json");
        LoadPersistentCache();
    }

    public MingYiCombatLogEvidence? Read(string filePath, IReadOnlyCollection<string>? configuredBosses = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;

        var fileInfo = new FileInfo(filePath);
        var cacheKey = configuredBosses is null
            ? string.Empty
            : string.Join('|', configuredBosses.OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
        if (Cache.TryGetValue(filePath, out var cached)
            && cached.LastWriteTicks == fileInfo.LastWriteTimeUtc.Ticks
            && cached.Length == fileInfo.Length
            && cached.BossConfigurationKey == cacheKey)
        {
            return cached.Evidence;
        }

        var match = FileNamePattern.Match(Path.GetFileName(filePath));
        if (!match.Success
            || !DateTime.TryParseExact(match.Groups["date"].Value, "yyyy-MM-dd-HH-mm-ss",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var startedAt)
            || !int.TryParse(match.Groups["map"].Value, out var mapId)
            || !int.TryParse(match.Groups["bossId"].Value, out var bossTemplateId))
        {
            return null;
        }

        var accountDirectory = Directory.GetParent(Directory.GetParent(Path.GetDirectoryName(filePath)!)!.FullName)!.Name;
        var account = MingYiGkpLedgerReader.NormalizeAccount(accountDirectory);
        var raidName = match.Groups["raid"].Value.Trim();
        var fileBossName = match.Groups["boss"].Value.Trim();
        var bosses = configuredBosses?.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct().ToList() ?? [];
        var body = AnalyzeBody(filePath, fileBossName, bossTemplateId, bosses);
        var evidence = new MingYiCombatLogEvidence(
            $"{account}:jcl:{Path.GetFileName(filePath)}", account, filePath, startedAt, raidName, mapId,
            fileBossName, bossTemplateId, body.BossName, body.FightStartedAt, body.FightEndedAt, body.Verdict, body.Reason);
        Cache[filePath] = new MingYiCombatLogCacheEntry(fileInfo.LastWriteTimeUtc.Ticks, fileInfo.Length, cacheKey, evidence);
        _cacheDirty = true;
        return evidence;
    }

    public IReadOnlyList<MingYiCombatLogEvidence> ReadRange(
        string accountDirectory, DateTime since, DungeonCatalog catalog, int maximumFiles = 2000)
    {
        var directory = Path.Combine(accountDirectory, "userdata", "combat_logs");
        if (!Directory.Exists(directory)) return [];
        var result = new List<MingYiCombatLogEvidence>();
        foreach (var file in SafeFiles(directory, "*.jcl")
                     .Where(file => File.GetLastWriteTime(file) >= since)
                     .OrderByDescending(File.GetLastWriteTime)
                     .Take(Math.Max(1, maximumFiles)))
        {
            var match = FileNamePattern.Match(Path.GetFileName(file));
            IReadOnlyCollection<string> bosses = [];
            if (match.Success && int.TryParse(match.Groups["map"].Value, out var mapId)
                && catalog.TryGet(mapId, out var mapInfo)) bosses = mapInfo.Bosses;
            var evidence = Read(file, bosses);
            if (evidence is not null) result.Add(evidence);
        }
        FlushPersistentCache();
        return result.OrderBy(item => item.StartedAt).ToList();
    }

    public void FlushPersistentCache()
    {
        if (!_cacheDirty) return;
        lock (CacheFileGate)
        {
            try
            {
                var directory = Path.GetDirectoryName(_cachePath)!;
                Directory.CreateDirectory(directory);
                var entries = Cache.Where(pair => File.Exists(pair.Key))
                    .OrderByDescending(pair => pair.Value.LastWriteTicks)
                    .Take(5000)
                    .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
                var tempPath = _cachePath + ".tmp";
                File.WriteAllText(tempPath, JsonSerializer.Serialize(entries));
                File.Move(tempPath, _cachePath, true);
                _cacheDirty = false;
            }
            catch
            {
                // Cache failure must never block ledger scanning.
            }
        }
    }

    private void LoadPersistentCache()
    {
        lock (CacheFileGate)
        {
            if (!LoadedCachePaths.Add(_cachePath) || !File.Exists(_cachePath)) return;
            try
            {
                var entries = JsonSerializer.Deserialize<Dictionary<string, MingYiCombatLogCacheEntry>>(
                    File.ReadAllText(_cachePath));
                if (entries is null) return;
                foreach (var pair in entries) Cache[pair.Key] = pair.Value;
            }
            catch
            {
                // A damaged cache is disposable; source JCL files remain authoritative.
            }
        }
    }

    private static BodyAnalysis AnalyzeBody(
        string filePath, string fileBossName, int bossTemplateId, IReadOnlyCollection<string> configuredBosses)
    {
        var fileBossConfigured = configuredBosses.Count == 0
            || configuredBosses.Contains(fileBossName, StringComparer.OrdinalIgnoreCase);
        long bossRuntimeId = 0, realBossRuntimeId = 0;
        var realBossName = string.Empty;
        var bossEnteredFight = false;
        var bossLeftFight = false;
        var bossLeftScene = false;
        var bossHpZero = false;
        var realBossEnteredFight = false;
        var realBossLeftFight = false;
        var realBossLeftScene = false;
        var realBossHpZero = false;
        var realBossDeadState = false;
        var realBossRespawned = false;
        var treasureBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sameNameIds = new HashSet<long>();
        var cloneLeaveTimes = new List<long>();
        DateTime? fightStartedAt = null, fightEndedAt = null;

        foreach (var line in File.ReadLines(filePath, ChineseTextEncoding.Gbk))
        {
            var columns = line.Split('\t', 6);
            if (columns.Length < 6 || !int.TryParse(columns[4], out var eventType)
                || eventType is not (1 or 5 or 7 or 8 or 9) || !long.TryParse(columns[2], out var unixSeconds)) continue;
            var timestamp = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime;
            var fields = SplitLuaFields(columns[5]);
            switch (eventType)
            {
                case 1 when fields.Count > 0:
                    if (IsTrue(fields[0]) && fightStartedAt is null) fightStartedAt = timestamp;
                    if (!IsTrue(fields[0])) fightEndedAt = timestamp;
                    if (configuredBosses.Count == 0 && IsTrue(fields[0])) bossEnteredFight = true;
                    break;
                case 8 when fields.Count >= 3:
                {
                    var runtimeId = ParseLong(fields[0]);
                    var name = fields[1].Trim().Trim('"');
                    var templateId = ParseLong(fields[2]);
                    if (bossRuntimeId == 0 && templateId == bossTemplateId) bossRuntimeId = runtimeId;
                    if (fileBossConfigured && name.Equals(fileBossName, StringComparison.OrdinalIgnoreCase)) sameNameIds.Add(runtimeId);
                    if (!fileBossConfigured && realBossRuntimeId == 0)
                    {
                        var configured = configuredBosses.FirstOrDefault(candidate => name.Equals(candidate, StringComparison.OrdinalIgnoreCase));
                        if (!string.IsNullOrWhiteSpace(configured)) { realBossRuntimeId = runtimeId; realBossName = configured; }
                    }
                    if (name.EndsWith("宝箱", StringComparison.Ordinal))
                    {
                        var prefix = name[..^2];
                        var configured = configuredBosses.FirstOrDefault(candidate => prefix.Equals(candidate, StringComparison.OrdinalIgnoreCase));
                        if (!string.IsNullOrWhiteSpace(configured)) treasureBosses.Add(configured);
                        if (configuredBosses.Count == 0 && prefix.Contains(fileBossName, StringComparison.OrdinalIgnoreCase)) treasureBosses.Add(fileBossName);
                    }
                    if (!fileBossConfigured && fields.Count >= 8 && runtimeId == realBossRuntimeId)
                    {
                        var state = ParseLong(fields[7]);
                        if (state == 192) realBossDeadState = true;
                        else if (state == 0 && realBossDeadState) realBossRespawned = true;
                    }
                    break;
                }
                case 9 when fields.Count >= 2:
                {
                    var runtimeId = ParseLong(fields[0]);
                    var fighting = IsTrue(fields[1]);
                    if (runtimeId == bossRuntimeId || (configuredBosses.Count == 0 && sameNameIds.Contains(runtimeId)))
                    { if (fighting) bossEnteredFight = true; else bossLeftFight = true; }
                    if (!fileBossConfigured && runtimeId == realBossRuntimeId)
                    { if (fighting) realBossEnteredFight = true; else realBossLeftFight = true; }
                    break;
                }
                case 7 when fields.Count > 0:
                {
                    var runtimeId = ParseLong(fields[0]);
                    if (runtimeId == bossRuntimeId) bossLeftScene = true;
                    if (!fileBossConfigured && runtimeId == realBossRuntimeId) realBossLeftScene = true;
                    if (fileBossConfigured && sameNameIds.Contains(runtimeId) && runtimeId != bossRuntimeId) cloneLeaveTimes.Add(unixSeconds);
                    break;
                }
                case 5 when fields.Count >= 4:
                {
                    var runtimeId = ParseLong(fields[0]);
                    var dead = !IsTrue(fields[1]) && ParseLong(fields[2]) == 0 && ParseLong(fields[3]) == 0;
                    if (dead && runtimeId == bossRuntimeId) bossHpZero = true;
                    if (dead && !fileBossConfigured && runtimeId == realBossRuntimeId) realBossHpZero = true;
                    break;
                }
            }
        }

        var cloneDeath = cloneLeaveTimes.Count > 0 && cloneLeaveTimes.Max() - cloneLeaveTimes.Min() >= 120;
        bool isKill;
        string reason;
        if (fileBossConfigured)
        {
            var treasure = treasureBosses.Contains(fileBossName);
            var death = bossRuntimeId != 0 && bossEnteredFight
                && ((bossLeftFight && !bossLeftScene) || bossHpZero || cloneDeath
                    || (configuredBosses.Count == 0 && bossLeftScene && !bossLeftFight));
            isKill = treasure || death;
            reason = treasure ? "检测到对应 Boss 宝箱" : bossHpZero ? "检测到 Boss 生命值归零"
                : cloneDeath ? "检测到分身持续离场的击杀序列" : death ? "检测到 Boss 战斗结束信号"
                : bossEnteredFight ? "检测到战斗但没有可靠击杀信号" : "没有检测到 Boss 进入战斗";
        }
        else
        {
            var treasure = !string.IsNullOrWhiteSpace(realBossName) && treasureBosses.Contains(realBossName);
            var fileBossDied = bossRuntimeId != 0 && bossEnteredFight && (bossLeftFight || bossLeftScene || bossHpZero);
            var realBossDied = realBossRuntimeId != 0 && realBossEnteredFight && !realBossRespawned
                && (realBossLeftFight || realBossLeftScene || realBossHpZero);
            isKill = treasure || (fileBossDied && realBossDied);
            reason = treasure ? "检测到真实 Boss 宝箱" : realBossRespawned ? "检测到真实 Boss 死亡后重生，判定拉脱"
                : isKill ? "小怪与真实 Boss 均出现死亡信号" : realBossEnteredFight ? "检测到真实 Boss 战斗但没有可靠击杀信号"
                : "文件记录的是小怪或未识别 Boss";
        }

        var entered = bossEnteredFight || realBossEnteredFight || fightStartedAt is not null;
        return new BodyAnalysis(string.IsNullOrWhiteSpace(realBossName) ? fileBossName : realBossName,
            fightStartedAt, fightEndedAt, isKill ? CombatLogVerdict.Kill : entered ? CombatLogVerdict.Wipe : CombatLogVerdict.Unknown, reason);
    }

    private static IReadOnlyList<string> SplitLuaFields(string lua)
    {
        var value = lua.Trim();
        if (value.StartsWith('{') && value.EndsWith('}')) value = value[1..^1];
        var result = new List<string>();
        var start = 0;
        var quoted = false;
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '"') quoted = !quoted;
            else if (value[index] == ',' && !quoted) { result.Add(value[start..index].Trim()); start = index + 1; }
        }
        result.Add(value[start..].Trim());
        return result;
    }

    private static bool IsTrue(string value) => value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
    private static long ParseLong(string value) => long.TryParse(value.Trim(), out var result) ? result : 0;
    private static IEnumerable<string> SafeFiles(string directory, string pattern)
    { try { return Directory.EnumerateFiles(directory, pattern).ToArray(); } catch { return []; } }

    private sealed record BodyAnalysis(string BossName, DateTime? FightStartedAt, DateTime? FightEndedAt,
        CombatLogVerdict Verdict, string Reason);
}
