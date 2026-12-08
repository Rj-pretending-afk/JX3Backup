using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using JX3ConfigSwitcher.Ledger;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Services;

public sealed record MingYiGkpLedgerRecord(
    string SourceId,
    string Account,
    string RaidName,
    DateTime RecordTime,
    decimal IncomeGold,
    decimal ExpenseGold,
    int ParticipantCount,
    int DropCount,
    IReadOnlyList<MingYiOwnDrop> OwnDrops,
    IReadOnlyList<string> BossNames,
    string CharacterName,
    string Server,
    string Summary,
    string IncomeSource = "副本收入",
    string ScanSource = "聊天",
    IReadOnlyList<MingYiLedgerEvidence>? Evidence = null,
    int? MapId = null);

public sealed record MingYiOwnDrop(string ItemName, decimal Gold, string Source);
public sealed record MingYiLedgerEvidence(DateTime Time, string MessageType, string Talker, string Text);
public sealed record MingYiAccountIdentity(string GlobalId, string LoginAccount, string CharacterName, string Server);

public sealed class MingYiGkpLedgerReader
{
    private static readonly Lazy<DungeonCatalog> Catalog = new(DungeonCatalog.Load);
    private static readonly Lazy<DungeonNameResolver> Names = new(() => new DungeonNameResolver(Catalog.Value));
    private static readonly Regex GkpFilePattern = new(
        @"^(?<date>\d{4}-\d{2}-\d{2}-\d{2}-\d{2}-\d{2})_(?<raid>.+)\.gkp\.jx3dat$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SummaryPattern = new(
        @"总收入为：(?<total>\d+)金，补贴总费用：(?<subsidy>\d+)金，\s*实际可用分配金额：(?<net>\d+)金，\s*分配人数：(?<count>\d+)，\s*每人底薪：(?<pay>\d+)金",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex MoneyPattern = new(
        @"你获得：(?<amount>\d+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PurchasePattern = new(
        @"\[(?<buyer>[^\]]+)\]花费\[(?:(?<brick>\d+)金砖)?(?<gold>\d+)金\](?:帮\[[^\]]+\])?购买了\[(?<item>[^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RecordPattern = new(
        @"将\[(?<item>[^\]]+)\]以\[(?:(?<brick>\d+)金砖)?(?<gold>\d+)金\]记录给了\[(?<buyer>[^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LeaderRecordPattern = new(
        @"\[(?<recorder>[^\]]+)\]将\[(?<item>[^\]]+)\]以\[(?:(?<brick>\d+)金砖)?(?<gold>\d+)金\]记录给了\[(?<buyer>[^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex MoneyDisplayPattern = new(
        "text=\\\"(?<amount>\\d+)\\\"[^>]*name=\\\"Text_(?<unit>Gold|Silver|Copper)\\\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AuctionPattern = new(
        @"\[(?<item>[^\]]+)\]开始拍卖",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex DistributedPattern = new(
        @"分配者将：\[(?<item>[^\]]+)\]分配给(?<buyer>[^。\r\n]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RaidAppendPattern = new(
        @"于\s*(?<raid>[^\r\n]+?)\s*向团队里追加了\[",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex RaidEntryPattern = new(
        @"进入了(?<raid>[^\r\n]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public IReadOnlyList<MingYiGkpLedgerRecord> ReadAll(
        string gameRoot,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>>? accountCharacterNames = null,
        int maxRecords = 40,
        bool includeGkpHints = false)
    {
        if (string.IsNullOrWhiteSpace(gameRoot) || !Directory.Exists(gameRoot))
        {
            return Array.Empty<MingYiGkpLedgerRecord>();
        }

        var records = new List<MingYiGkpLedgerRecord>();
        foreach (var myDataRoot in FindMyDataDirectories(gameRoot, maxDepth: 5))
        {
            foreach (var accountDirectory in SafeDirectories(myDataRoot)
                         .Where(path => Path.GetFileName(path).Contains('@', StringComparison.Ordinal)))
            {
                records.AddRange(ReadAccount(accountDirectory, accountCharacterNames, includeGkpHints));
            }
        }

        return records
            .GroupBy(item => item.SourceId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .GroupBy(item => $"{item.Account}|{item.RecordTime:yyyyMMddHHmm}|{item.IncomeGold:0.##}|{item.ExpenseGold:0.##}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(item => !string.IsNullOrWhiteSpace(item.RaidName) && item.RaidName != "其他")
                .ThenByDescending(item => item.DropCount)
                .First())
            .OrderByDescending(item => item.RecordTime)
            .Take(Math.Max(1, maxRecords))
            .ToList();
    }

    public static string NormalizeAccount(string accountDirectoryName)
    {
        var index = accountDirectoryName.IndexOf('@', StringComparison.Ordinal);
        return index <= 0 ? accountDirectoryName : accountDirectoryName[..index];
    }

    public static MingYiAccountIdentity ReadAccountIdentity(string accountDirectory)
    {
        var folderAccount = NormalizeAccount(Path.GetFileName(accountDirectory));
        var metadata = ReadAccountMetadata(accountDirectory, folderAccount);
        return new MingYiAccountIdentity(metadata.GlobalId, metadata.LoginAccount, metadata.CharacterName, metadata.Server);
    }

    private static IReadOnlyList<MingYiGkpLedgerRecord> ReadAccount(
        string accountDirectory,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>>? accountCharacterNames,
        bool includeGkpHints)
    {
        var restrictToAssignedCharacters = accountCharacterNames is not null;
        var accountName = Path.GetFileName(accountDirectory);
        var account = NormalizeAccount(accountName);
        var metadata = ReadAccountMetadata(accountDirectory, account);
        var ownerAccount = string.IsNullOrWhiteSpace(metadata.LoginAccount) ? account : metadata.LoginAccount;
        accountCharacterNames ??= new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);
        var characterNames = ResolveCharacterNames(account, accountName, metadata, accountCharacterNames);
        if (!restrictToAssignedCharacters && !string.IsNullOrWhiteSpace(metadata.CharacterName))
        {
            characterNames = characterNames
                .Append(metadata.CharacterName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        if (restrictToAssignedCharacters && characterNames.Count == 0)
        {
            return Array.Empty<MingYiGkpLedgerRecord>();
        }

        var metadataCharacter = NormalizeCharacterName(metadata.CharacterName);
        if (restrictToAssignedCharacters
            && !string.IsNullOrWhiteSpace(metadataCharacter)
            && !MatchesOwnCharacter(metadataCharacter, characterNames))
        {
            return Array.Empty<MingYiGkpLedgerRecord>();
        }

        var chatRows = ReadChatRows(Path.Combine(accountDirectory, "userdata", "chat_log"));
        var hints = includeGkpHints
            ? ReadGkpHints(Path.Combine(accountDirectory, "userdata", "gkp"))
            : Array.Empty<GkpHint>();
        var chatSettlements = ReadChatSettlements(
            account,
            metadata,
            characterNames,
            chatRows,
            hints)
            .Where(record => !restrictToAssignedCharacters || MatchesOwnCharacter(record.CharacterName, characterNames))
            .Select(record => record with { Account = ownerAccount })
            .ToList();
        var raidActivityWindows = FindRaidActivityWindows(chatRows);
        var openRaidRecords = ReadOpenRaidActivities(
                account, metadata, characterNames, chatRows, raidActivityWindows)
            .Where(record => !restrictToAssignedCharacters || MatchesOwnCharacter(record.CharacterName, characterNames))
            .Select(record => record with { Account = ownerAccount })
            .ToList();
        var canAttributeAccountMoney = !restrictToAssignedCharacters
            || !string.IsNullOrWhiteSpace(metadataCharacter)
            || characterNames.Count == 1;
        var otherIncome = canAttributeAccountMoney
            ? ReadOtherIncome(account, metadata, characterNames, chatRows, raidActivityWindows)
                .Where(record => !restrictToAssignedCharacters || MatchesOwnCharacter(record.CharacterName, characterNames))
                .Select(record => record with { Account = ownerAccount })
                .ToList()
            : [];
        if (!includeGkpHints)
        {
            return chatSettlements.Concat(openRaidRecords).Concat(otherIncome).ToList();
        }

        // GKP 文件名只用于给已确认的聊天结算补充副本名。单独按 GKP 时间窗生成记录会让同一段
        // 聊天金额被多个旧 GKP 文件重复认领，不能作为可靠账目来源。
        return chatSettlements.Concat(openRaidRecords).Concat(otherIncome).ToList();
    }

    private static IReadOnlyList<MingYiGkpLedgerRecord> ReadOtherIncome(
        string account,
        GkpAccountMetadata metadata,
        IReadOnlyCollection<string> characterNames,
        IReadOnlyList<ChatRow> chatRows,
        IReadOnlyList<RaidActivityWindow> raidActivityWindows)
    {
        var summaries = chatRows
            .Where(row => SummaryPattern.IsMatch(row.Text))
            .Select(row => new
            {
                row.Time,
                Pay = ReadGold(SummaryPattern.Match(row.Text), "pay")
            })
            .ToList();
        var changes = chatRows
            .Where(row => row.Type == "MSG_MONEY")
            .SelectMany(row => MoneyPattern.Matches(row.Text).Select(match => new
            {
                row.Time,
                Gold = ReadMoneyGold(row, match)
            }))
            .Where(change => change.Gold > 0)
            // 拍团进行中会连续产生 Boss 基础金钱和临时分配款。这些不是角色的“其他收入”，
            // 必须等最终结算摘要；否则用户会先看到一小部分收入，结算后又多出一车。
            .Where(change => !raidActivityWindows.Any(window =>
                change.Time >= window.StartedAt && change.Time <= window.EndedAt))
            // 结算可能即时到账，也可能叠加补贴或稍后邮寄；摘要后的金钱消息不能用于推导工资或其他收入。
            .Where(change => !summaries.Any(summary =>
                (change.Time >= summary.Time && change.Time <= summary.Time.AddMinutes(5))
                || change.Gold == summary.Pay))
            .OrderBy(change => change.Time)
            .ToList();

        var groups = changes
            .GroupBy(change => change.Time.Date)
            .Select(group => group.Select(change => (change.Time, change.Gold)).ToList())
            .OrderBy(group => group[0].Time)
            .ToList();

        var roleName = NormalizeCharacterName(metadata.CharacterName);
        if (string.IsNullOrWhiteSpace(roleName))
        {
            roleName = characterNames.FirstOrDefault() ?? string.Empty;
        }

        return groups.Select(group =>
        {
            var incomeGold = decimal.Truncate(group.Sum(item => item.Gold));
            return new MingYiGkpLedgerRecord(
            $"{account}:chat-money:{group[0].Time.Date.Ticks}",
            account,
            "其他收入",
            group[^1].Time,
            incomeGold,
            0,
            0,
            0,
            Array.Empty<MingYiOwnDrop>(),
            Array.Empty<string>(),
            roleName,
            metadata.Server,
            $"普通金钱变化 {group.Count} 笔",
            "其他收入",
            "聊天",
            [new MingYiLedgerEvidence(group[^1].Time, "MSG_MONEY", string.Empty,
                $"普通金钱变化 {group.Count} 笔，共 {incomeGold:0} 金")]);
        }).Where(record => record.IncomeGold > 0).ToList();
    }

    private static IReadOnlyList<RaidActivityWindow> FindRaidActivityWindows(IReadOnlyList<ChatRow> chatRows)
    {
        var markers = chatRows
            .SelectMany(row =>
            {
                var append = RaidAppendPattern.Match(row.Text);
                var entry = RaidEntryPattern.Match(row.Text);
                if (append.Success)
                {
                    return new[] { new RaidActivityMarker(row.Time, append.Groups["raid"].Value.Trim(), false) };
                }
                if (entry.Success)
                {
                    return new[] { new RaidActivityMarker(row.Time, entry.Groups["raid"].Value.Trim(), true) };
                }
                return Array.Empty<RaidActivityMarker>();
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.RaidName))
            .OrderBy(item => item.Time)
            .ToList();
        if (markers.Count == 0)
        {
            return [];
        }

        var summaries = chatRows.Where(row => SummaryPattern.IsMatch(row.Text)).OrderBy(row => row.Time).ToList();
        var latestChat = chatRows.Count == 0 ? DateTime.MinValue : chatRows.Max(row => row.Time);
        var clusters = new List<List<RaidActivityMarker>>();
        foreach (var marker in markers)
        {
            var current = clusters.LastOrDefault();
            if (current is not null
                && string.Equals(current[^1].RaidName, marker.RaidName, StringComparison.OrdinalIgnoreCase)
                && marker.Time <= current[^1].Time.AddHours(6))
            {
                current.Add(marker);
            }
            else
            {
                clusters.Add([marker]);
            }
        }

        var windows = new List<RaidActivityWindow>();
        for (var index = 0; index < clusters.Count; index++)
        {
            var cluster = clusters[index];
            var anchor = cluster[0];
            var startedAt = anchor.IsEntry ? anchor.Time : anchor.Time.AddHours(-4);
            var endedAtLimit = latestChat < anchor.Time.AddHours(6) ? latestChat : anchor.Time.AddHours(6);

            // Different raids can be recorded less than an hour apart. Split their activity windows at the
            // midpoint so purchases from the next raid are not reused by the previous open raid.
            if (index > 0)
            {
                var previousMarker = clusters[index - 1][^1];
                var boundary = anchor.IsEntry
                    ? anchor.Time
                    : previousMarker.Time.AddTicks((anchor.Time - previousMarker.Time).Ticks / 2);
                if (boundary > startedAt)
                {
                    startedAt = boundary;
                }
            }
            if (index + 1 < clusters.Count)
            {
                var nextMarker = clusters[index + 1][0];
                var boundary = nextMarker.IsEntry
                    ? nextMarker.Time.AddSeconds(-1)
                    : cluster[^1].Time.AddTicks((nextMarker.Time - cluster[^1].Time).Ticks / 2);
                if (boundary < endedAtLimit)
                {
                    endedAtLimit = boundary;
                }
            }

            // 有些团长在结算摘要之后才用“追加团队资金”修正尾款，所以摘要需要在标记前后双向匹配。
            // 优先使用标记后的摘要；没有时再接受两小时内最接近的前置摘要。
            var settlement = summaries
                .Where(row => row.Time >= startedAt
                    && row.Time <= endedAtLimit
                    && row.Time >= anchor.Time.AddHours(-2))
                .OrderBy(row => row.Time < anchor.Time ? 1 : 0)
                .ThenBy(row => Math.Abs((row.Time - anchor.Time).TotalSeconds))
                .FirstOrDefault();
            var previousSummary = summaries.LastOrDefault(row => row.Time < anchor.Time
                && !ReferenceEquals(row, settlement));
            if (previousSummary is not null && previousSummary.Time >= startedAt)
            {
                startedAt = previousSummary.Time.AddSeconds(1);
            }

            var endedAt = settlement is null
                ? endedAtLimit
                : (settlement.Time > cluster[^1].Time ? settlement.Time : cluster[^1].Time).AddMinutes(5);
            if (endedAt > endedAtLimit)
            {
                endedAt = endedAtLimit;
            }
            if (endedAt < startedAt)
            {
                endedAt = startedAt;
            }
            windows.Add(new RaidActivityWindow(anchor.Time, startedAt, endedAt, anchor.RaidName, settlement is not null));
        }

        return windows;
    }

    private static IReadOnlyList<MingYiGkpLedgerRecord> ReadOpenRaidActivities(
        string account,
        GkpAccountMetadata metadata,
        IReadOnlyCollection<string> characterNames,
        IReadOnlyList<ChatRow> chatRows,
        IReadOnlyList<RaidActivityWindow> raidActivityWindows)
    {
        var result = new List<MingYiGkpLedgerRecord>();
        foreach (var activity in raidActivityWindows.Where(item => !item.IsSettled))
        {
            var window = chatRows
                .Where(row => row.Time >= activity.StartedAt && row.Time <= activity.EndedAt)
                .OrderBy(row => row.Time)
                .ToList();
            var analysis = AnalyzeChatWindow(window, characterNames, activity.EndedAt);
            if (analysis.IncomeGold <= 0 && analysis.ExpenseGold <= 0)
            {
                continue;
            }

            result.Add(new MingYiGkpLedgerRecord(
                $"{account}:chat-open:{activity.AnchorTime.Ticks}",
                account,
                activity.RaidName,
                activity.AnchorTime,
                analysis.IncomeGold,
                analysis.ExpenseGold,
                0,
                analysis.DropCount,
                analysis.OwnDrops,
                ResolveBossNames(activity.RaidName),
                ResolveRecordCharacterName(analysis.CharacterName, metadata.CharacterName, characterNames),
                string.IsNullOrWhiteSpace(analysis.Server) ? metadata.Server : analysis.Server,
                analysis.IncomeGold > 0
                    ? analysis.DropCount > 0
                        ? $"已识别团长实际到账 {analysis.IncomeGold:0} 金和本人获得物品；尚未检测到最终结算摘要"
                        : $"已识别团长实际到账 {analysis.IncomeGold:0} 金；尚未检测到最终结算摘要"
                    : "已识别拍团和本人购买；尚未检测到最终结算摘要",
                "副本收入",
                "聊天",
                window.Where(row => IsLedgerEvidence(row)
                    || RaidAppendPattern.IsMatch(row.Text)
                    || RaidEntryPattern.IsMatch(row.Text))
                    .Select(row => new MingYiLedgerEvidence(row.Time, row.Type, row.Talker, row.Text))
                    .ToList()));
        }

        return result;
    }

    private static IReadOnlyList<MingYiGkpLedgerRecord> ReadChatSettlements(
        string account,
        GkpAccountMetadata metadata,
        IReadOnlyCollection<string> characterNames,
        IReadOnlyList<ChatRow> chatRows,
        IReadOnlyList<GkpHint> hints)
    {
        var allSummaries = chatRows
            .Where(row => SummaryPattern.IsMatch(row.Text))
            .OrderBy(row => row.Time)
            .ToList();
        var summaries = allSummaries
            .Where((row, index) => index + 1 >= allSummaries.Count || allSummaries[index + 1].Time > row.Time.AddMinutes(5))
            .ToList();
        var result = new List<MingYiGkpLedgerRecord>();
        for (var index = 0; index < summaries.Count; index++)
        {
            var summaryRow = summaries[index];
            var hint = hints
                .Where(candidate => candidate.RecordTime <= summaryRow.Time.AddMinutes(30)
                    && candidate.RecordTime >= summaryRow.Time.AddHours(-6))
                .OrderBy(candidate => Math.Abs((summaryRow.Time - candidate.RecordTime).TotalSeconds))
                .FirstOrDefault();
            var start = summaryRow.Time.AddHours(-4);
            if (hint is not null && hint.RecordTime.AddMinutes(-30) > start)
            {
                start = hint.RecordTime.AddMinutes(-30);
            }
            if (index > 0 && summaries[index - 1].Time > start)
            {
                start = summaries[index - 1].Time.AddSeconds(1);
            }

            var window = chatRows
                .Where(row => row.Time >= start && row.Time <= summaryRow.Time.AddMinutes(2))
                .OrderBy(row => row.Time)
                .ToList();
            var analysis = AnalyzeChatWindow(window, characterNames, summaryRow.Time);
            if (analysis.IncomeGold <= 0 && analysis.ExpenseGold <= 0 && analysis.DropCount == 0)
            {
                continue;
            }

            var raidName = hint?.RaidName ?? InferRaidName(window);
            var recordTime = summaryRow.Time;
            result.Add(new MingYiGkpLedgerRecord(
                $"{account}:chat:{summaryRow.Time.Ticks}",
                account,
                raidName,
                recordTime,
                analysis.IncomeGold,
                analysis.ExpenseGold,
                analysis.ParticipantCount,
                analysis.DropCount,
                analysis.OwnDrops,
                ResolveBossNames(raidName),
                ResolveRecordCharacterName(analysis.CharacterName, metadata.CharacterName, characterNames),
                string.IsNullOrWhiteSpace(analysis.Server) ? metadata.Server : analysis.Server,
                analysis.Summary + (hint is null ? "；纯聊天结算识别" : "；聊天结算 + GKP 副本线索"),
                "副本收入",
                "聊天",
                window.Where(row => IsLedgerEvidence(row) || Names.Value.Resolve(row.Text) is not null)
                    .Select(row => new MingYiLedgerEvidence(row.Time, row.Type, row.Talker, row.Text))
                    .ToList()));
        }

        return result;
    }

    private static bool IsLedgerEvidence(ChatRow row) =>
        SummaryPattern.IsMatch(row.Text)
        || PurchasePattern.IsMatch(row.Text)
        || RecordPattern.IsMatch(row.Text)
        || DistributedPattern.IsMatch(row.Text)
        || AuctionPattern.IsMatch(row.Text);

    private static IReadOnlyList<GkpHint> ReadGkpHints(string directory)
    {
        var result = new List<GkpHint>();
        foreach (var file in SafeFiles(directory, "*.gkp.jx3dat"))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("current.gkp.jx3dat", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var match = GkpFilePattern.Match(name);
            if (!match.Success
                || !DateTime.TryParseExact(match.Groups["date"].Value, "yyyy-MM-dd-HH-mm-ss",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time))
            {
                continue;
            }

            var raidName = match.Groups["raid"].Value.Trim();
            if (!string.IsNullOrWhiteSpace(raidName))
            {
                result.Add(new GkpHint(file, time, raidName));
            }
        }

        return result.OrderBy(item => item.RecordTime).ToList();
    }

    private static string InferRaidName(IReadOnlyList<ChatRow> rows)
    {
        var text = string.Join('\n', rows.Select(row => row.Text));
        return Names.Value.Resolve(text) ?? "其他";
    }

    private static IReadOnlyCollection<string> ResolveCharacterNames(
        string account,
        string accountDirectoryName,
        GkpAccountMetadata metadata,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> accountCharacterNames)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddKnownNames(account);
        AddKnownNames(accountDirectoryName);
        AddKnownNames(metadata.GlobalId);
        AddKnownNames(metadata.LoginAccount);

        return names.ToList();

        void AddKnownNames(string key)
        {
            if (string.IsNullOrWhiteSpace(key) || !accountCharacterNames.TryGetValue(key, out var values))
            {
                return;
            }

            foreach (var value in values.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                names.Add(value);
            }
        }
    }

    private static GkpAccountMetadata ReadAccountMetadata(string accountDirectory, string fallbackGlobalId)
    {
        var dbPath = Path.Combine(accountDirectory, "userdata", "userdata.db");
        if (!File.Exists(dbPath))
        {
            return new GkpAccountMetadata(fallbackGlobalId, string.Empty, string.Empty, string.Empty);
        }

        var tempPath = Path.Combine(Path.GetTempPath(), $"couchpotato-userdata-{Guid.NewGuid():N}.db");
        try
        {
            File.Copy(dbPath, tempPath, overwrite: true);
            CopySqliteSidecar(dbPath, tempPath, "-wal");
            CopySqliteSidecar(dbPath, tempPath, "-shm");
        }
        catch
        {
            return new GkpAccountMetadata(fallbackGlobalId, string.Empty, string.Empty, string.Empty);
        }

        try
        {
            using var connection = new SqliteConnection($"Data Source={tempPath};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT value
                FROM data
                WHERE key = 'MY_RoleStatistics_RoleStat.tAlertTodayVal'
                LIMIT 1;
                """;

            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return new GkpAccountMetadata(fallbackGlobalId, string.Empty, string.Empty, string.Empty);
            }

            var payload = ReadPayload(reader, 0);
            if (payload.Length == 0)
            {
                return new GkpAccountMetadata(fallbackGlobalId, string.Empty, string.Empty, string.Empty);
            }

            return new GkpAccountMetadata(
                ReadLuaStringValue(payload, "guid", fallbackGlobalId),
                ReadLuaStringValue(payload, "account", string.Empty),
                ReadLuaStringValue(payload, "name", string.Empty),
                ReadLuaStringValue(payload, "server", string.Empty));
        }
        catch
        {
            return new GkpAccountMetadata(fallbackGlobalId, string.Empty, string.Empty, string.Empty);
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
                File.Delete(tempPath + "-wal");
                File.Delete(tempPath + "-shm");
            }
            catch
            {
                // Ignore temp cleanup failures; they do not affect scanned data.
            }
        }
    }

    private static byte[] ReadPayload(SqliteDataReader reader, int ordinal)
    {
        var value = reader.GetValue(ordinal);
        return value switch
        {
            byte[] bytes => bytes,
            string text => ChineseTextEncoding.Encode(text),
            _ => Array.Empty<byte>()
        };
    }

    private static string ReadLuaStringValue(byte[] payload, string key, string fallback)
    {
        var strings = ReadLuaBinaryStrings(payload);
        for (var index = 0; index < strings.Count - 1; index++)
        {
            if (string.Equals(strings[index], key, StringComparison.Ordinal))
            {
                return string.IsNullOrWhiteSpace(strings[index + 1]) ? fallback : strings[index + 1];
            }
        }

        return fallback;
    }

    private static IReadOnlyList<string> ReadLuaBinaryStrings(byte[] payload)
    {
        var values = new List<string>();
        for (var index = 0; index < payload.Length - 3; index++)
        {
            if (payload[index] != (byte)'s')
            {
                continue;
            }

            var length = payload[index + 1] | (payload[index + 2] << 8);
            var valueStart = index + 3;
            if (length <= 0 || length > 512 || valueStart + length > payload.Length)
            {
                continue;
            }

            var text = ChineseTextEncoding.Decode(payload.Skip(valueStart).Take(length).ToArray())
                .Trim('\0', ' ', '\r', '\n', '\t');
            if (!string.IsNullOrWhiteSpace(text))
            {
                values.Add(text);
            }
        }

        return values;
    }

    private static ChatAnalysis AnalyzeChatWindow(
        IReadOnlyList<ChatRow> rows,
        IReadOnlyCollection<string> characterNames,
        DateTime summaryTime)
    {
        decimal summaryPay = 0;
        decimal summarySubsidy = 0;
        var participantCount = 0;
        var totalIncome = 0m;
        var purchaseExpense = 0m;
        var recordedExpense = 0m;
        var firstMatchedCharacter = string.Empty;
        var firstMatchedServer = string.Empty;
        var purchaseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var recordKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ownPurchaseDrops = new List<MingYiOwnDrop>();
        var ownDistributedDrops = new List<MingYiOwnDrop>();
        var leaderRecordsForOthers = 0;
        DateTime? latestPositivePurchaseAt = null;
        var teamPurchaseTotal = 0m;

        foreach (var row in rows)
        {
            var text = row.Text;
            var summary = SummaryPattern.Match(text);
            if (summary.Success)
            {
                totalIncome = ReadGold(summary, "total");
                summarySubsidy = ReadGold(summary, "subsidy");
                participantCount = ReadInt(summary, "count");
                summaryPay = ReadGold(summary, "pay");
            }

            if (row.Time > summaryTime)
            {
                continue;
            }

            foreach (Match match in PurchasePattern.Matches(text))
            {
                var buyer = match.Groups["buyer"].Value;
                var gold = ReadAuctionGold(match);
                var item = match.Groups["item"].Value;
                if (gold > 0)
                {
                    teamPurchaseTotal += gold;
                    latestPositivePurchaseAt = row.Time;
                }
                var key = BuildDropKey(item, buyer, gold);
                if (MatchesOwnCharacter(buyer, characterNames))
                {
                    if (purchaseKeys.Add(key))
                    {
                        purchaseExpense += gold;
                        ownPurchaseDrops.Add(new MingYiOwnDrop(item.Trim(), gold, "购买"));
                    }

                    CaptureCharacter(buyer, ref firstMatchedCharacter, ref firstMatchedServer);
                }

            }

            foreach (Match match in LeaderRecordPattern.Matches(text))
            {
                if (MatchesOwnCharacter(match.Groups["recorder"].Value, characterNames)
                    && !MatchesOwnCharacter(match.Groups["buyer"].Value, characterNames))
                {
                    leaderRecordsForOthers++;
                }
            }

            foreach (Match match in RecordPattern.Matches(text))
            {
                var buyer = match.Groups["buyer"].Value;
                var gold = ReadAuctionGold(match);
                var item = match.Groups["item"].Value;
                var key = BuildDropKey(item, buyer, gold);
                if (MatchesOwnCharacter(buyer, characterNames))
                {
                    if (recordKeys.Add(key))
                    {
                        recordedExpense += gold;
                    }

                    CaptureCharacter(buyer, ref firstMatchedCharacter, ref firstMatchedServer);
                }

            }

            foreach (Match match in DistributedPattern.Matches(text))
            {
                var buyer = match.Groups["buyer"].Value.Trim();
                if (buyer.Equals("你", StringComparison.OrdinalIgnoreCase) || MatchesOwnCharacter(buyer, characterNames))
                {
                    ownDistributedDrops.Add(new MingYiOwnDrop(match.Groups["item"].Value.Trim(), 0, "分配"));
                }
            }
        }

        var leaderIncome = 0m;
        if (summaryPay <= 0 && leaderRecordsForOthers >= 2 && latestPositivePurchaseAt is not null)
        {
            leaderIncome = rows
                .Where(row => row.Type == "MSG_MONEY"
                    && row.Time >= latestPositivePurchaseAt.Value
                    && row.Time <= latestPositivePurchaseAt.Value.AddMinutes(30))
                .SelectMany(row => MoneyPattern.Matches(row.Text)
                    .Select(match => ReadMoneyGold(row, match)))
                .Where(gold => gold >= 100)
                .DefaultIfEmpty(0)
                .First();
        }

        var incomeGold = summaryPay > 0 ? summaryPay : decimal.Truncate(leaderIncome);
        var expenseGold = purchaseExpense > 0 ? purchaseExpense : recordedExpense;
        var ownDrops = MergeOwnDrops(ownPurchaseDrops, ownDistributedDrops);
        var summaryText = totalIncome > 0
            ? $"总收入 {totalIncome:0.##} 金，补贴 {summarySubsidy:0.##} 金，人数 {participantCount}，底薪 {summaryPay:0.##} 金"
            : leaderIncome > 0
                ? $"团长实际到账 {decimal.Truncate(leaderIncome):0} 金；聊天可见成交 {teamPurchaseTotal:0} 金；尚未有最终结算摘要"
                : "来自茗伊 GKP 文件和聊天日志扫描";

        return new ChatAnalysis(
            incomeGold,
            expenseGold,
            participantCount,
            ownDrops.Count,
            ownDrops,
            firstMatchedCharacter,
            firstMatchedServer,
            summaryText);
    }

    private static IReadOnlyList<MingYiOwnDrop> MergeOwnDrops(
        IReadOnlyList<MingYiOwnDrop> purchases,
        IReadOnlyList<MingYiOwnDrop> distributions)
    {
        var result = purchases.ToList();
        var purchaseCounts = purchases
            .GroupBy(item => item.ItemName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var group in distributions.GroupBy(item => item.ItemName, StringComparer.OrdinalIgnoreCase))
        {
            var alreadyCounted = purchaseCounts.GetValueOrDefault(group.Key);
            result.AddRange(group.Skip(alreadyCounted));
        }
        return result;
    }

    private static IReadOnlyList<ChatRow> ReadChatRows(string chatDirectory)
    {
        if (!Directory.Exists(chatDirectory))
        {
            return Array.Empty<ChatRow>();
        }

        var rows = new List<ChatRow>();
        foreach (var dbPath in SafeFiles(chatDirectory, "chatlog_*.v2.db"))
        {
            rows.AddRange(ReadChatDatabase(dbPath));
        }

        return rows;
    }

    private static IReadOnlyList<ChatRow> ReadChatDatabase(string dbPath)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"couchpotato-chat-{Guid.NewGuid():N}.db");
        try
        {
            File.Copy(dbPath, tempPath, overwrite: true);
            CopySqliteSidecar(dbPath, tempPath, "-wal");
            CopySqliteSidecar(dbPath, tempPath, "-shm");
        }
        catch
        {
            return Array.Empty<ChatRow>();
        }

        try
        {
            using var connection = new SqliteConnection($"Data Source={tempPath};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT time, type, talker, text, msg
                FROM ChatLog
                WHERE type IN ('MSG_ROOM', 'MSG_MONEY', 'MSG_ITEM')
                   OR text LIKE '%花费[%'
                   OR text LIKE '%记录给了%'
                   OR text LIKE '%收入统计%'
                   OR text LIKE '%进入了%'
                ORDER BY time;
                """;
            using var reader = command.ExecuteReader();
            var rows = new List<ChatRow>();
            while (reader.Read())
            {
                rows.Add(new ChatRow(
                    DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)).LocalDateTime,
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4)));
            }

            return rows;
        }
        catch
        {
            return Array.Empty<ChatRow>();
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
                File.Delete(tempPath + "-wal");
                File.Delete(tempPath + "-shm");
            }
            catch
            {
                // Ignore temp cleanup failures; they do not affect scanned data.
            }
        }
    }

    private static IReadOnlyList<string> FindMyDataDirectories(string root, int maxDepth)
    {
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "userdata", "#cache", "Pakv4", "Temp", "ScreenShot"
        };

        var results = new List<string>();
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (current, depth) = queue.Dequeue();
            foreach (var child in SafeDirectories(current))
            {
                var name = Path.GetFileName(child);
                if (name.Equals("my#data", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(child);
                    continue;
                }

                if (depth < maxDepth && !skip.Contains(name))
                {
                    queue.Enqueue((child, depth + 1));
                }
            }
        }

        return results
            .OrderByDescending(path =>
                string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), "interface", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static IReadOnlyList<string> ResolveBossNames(string raidName)
    {
        var label = Names.Value.Resolve(raidName);
        var map = Catalog.Value.Maps.FirstOrDefault(map => map.Label == label || map.Raid == label);
        if (map is not null) return map.Bosses;
        foreach (var (catalogName, bosses) in RaidBossCatalog.Bosses)
        {
            if (raidName.Contains(catalogName, StringComparison.OrdinalIgnoreCase)
                || catalogName.Contains(raidName, StringComparison.OrdinalIgnoreCase))
            {
                return bosses;
            }
        }

        return Array.Empty<string>();
    }

    private static bool MatchesOwnCharacter(string buyer, IReadOnlyCollection<string> characterNames)
    {
        if (characterNames.Count == 0)
        {
            return false;
        }

        var shortName = buyer.Split('·')[0].Trim();
        return characterNames.Any(name =>
        {
            var normalizedName = name.Trim();
            var normalizedShortName = normalizedName.Split('·')[0].Trim();
            return string.Equals(normalizedName, buyer, StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedName, shortName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedShortName, shortName, StringComparison.OrdinalIgnoreCase)
                || buyer.StartsWith(normalizedName + "·", StringComparison.OrdinalIgnoreCase);
        });
    }

    private static void CaptureCharacter(string buyer, ref string characterName, ref string server)
    {
        if (!string.IsNullOrWhiteSpace(characterName))
        {
            return;
        }

        var parts = buyer.Split('·', 2);
        characterName = parts[0].Trim();
        server = parts.Length > 1 ? parts[1].Trim() : string.Empty;
    }

    private static string NormalizeCharacterName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return value.Split('·', '@')[0].Trim();
    }

    private static string ResolveRecordCharacterName(
        string analyzedCharacter,
        string metadataCharacter,
        IReadOnlyCollection<string> assignedCharacterNames)
    {
        var analyzed = NormalizeCharacterName(analyzedCharacter);
        if (!string.IsNullOrWhiteSpace(analyzed) && MatchesOwnCharacter(analyzed, assignedCharacterNames))
        {
            return analyzed;
        }

        var metadata = NormalizeCharacterName(metadataCharacter);
        if (!string.IsNullOrWhiteSpace(metadata) && MatchesOwnCharacter(metadata, assignedCharacterNames))
        {
            return metadata;
        }

        return assignedCharacterNames.Count == 1
            ? NormalizeCharacterName(assignedCharacterNames.First())
            : string.Empty;
    }

    private static void AddDrop(HashSet<string> dropKeys, DateTime time, string item, string buyer, decimal gold)
    {
        if (string.IsNullOrWhiteSpace(item))
        {
            return;
        }

        dropKeys.Add(BuildTimedDropKey(time, item, buyer, gold));
    }

    private static string BuildDropKey(string item, string buyer, decimal gold) =>
        $"{item.Trim()}|{buyer.Trim()}|{gold:0.##}";

    private static string BuildTimedDropKey(DateTime time, string item, string buyer, decimal gold) =>
        $"{time.Ticks}|{BuildDropKey(item, buyer, gold)}";

    private static decimal ReadGold(Match match, string name) =>
        decimal.TryParse(match.Groups[name].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;

    private static decimal ReadAuctionGold(Match match)
    {
        var brick = ReadGold(match, "brick");
        var gold = ReadGold(match, "gold");
        return brick * 10000m + gold;
    }

    private static decimal ReadMoneyGold(ChatRow row, Match fallbackMatch)
    {
        var displayed = MoneyDisplayPattern.Matches(row.Message)
            .ToDictionary(match => match.Groups["unit"].Value,
                match => ReadGold(match, "amount"), StringComparer.OrdinalIgnoreCase);
        if (displayed.Count > 0)
        {
            return displayed.GetValueOrDefault("Gold")
                + displayed.GetValueOrDefault("Silver") / 100m
                + displayed.GetValueOrDefault("Copper") / 10000m;
        }

        // Current chat DB text stores the money amount in 1/100 gold units. The formatted msg column is
        // authoritative, but old/minimal databases may not contain it.
        return decimal.TryParse(fallbackMatch.Groups["amount"].Value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var value) ? value / 100m : 0;
    }

    private static int ReadInt(Match match, string name) =>
        int.TryParse(match.Groups[name].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;

    private static IEnumerable<string> SafeDirectories(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static void CopySqliteSidecar(string sourceDatabase, string targetDatabase, string suffix)
    {
        var source = sourceDatabase + suffix;
        if (File.Exists(source))
        {
            File.Copy(source, targetDatabase + suffix, overwrite: true);
        }
    }

    private static IEnumerable<string> SafeFiles(string path, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(path, pattern);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private sealed record ChatRow(DateTime Time, string Type, string Talker, string Text, string Message);

    private sealed record RaidActivityMarker(DateTime Time, string RaidName, bool IsEntry);

    private sealed record RaidActivityWindow(
        DateTime AnchorTime,
        DateTime StartedAt,
        DateTime EndedAt,
        string RaidName,
        bool IsSettled);

    private sealed record GkpHint(string File, DateTime RecordTime, string RaidName);

    private sealed record GkpAccountMetadata(
        string GlobalId,
        string LoginAccount,
        string CharacterName,
        string Server);

    private sealed record ChatAnalysis(
        decimal IncomeGold,
        decimal ExpenseGold,
        int ParticipantCount,
        int DropCount,
        IReadOnlyList<MingYiOwnDrop> OwnDrops,
        string CharacterName,
        string Server,
        string Summary);
}
