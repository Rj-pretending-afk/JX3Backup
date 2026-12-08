using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Ledger;

public sealed class StructuredLedgerRepository
{
    private const string SourceMarker = "聊天结算扫描：";
    private readonly string _databasePath;

    public StructuredLedgerRepository(string? baseDirectory = null)
    {
        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        var dataDirectory = Path.Combine(root, "data");
        Directory.CreateDirectory(dataDirectory);
        _databasePath = Path.Combine(dataDirectory, "couchpotato.db");
        Initialize();
    }

    public int MigrateChatMoneyUnits()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT EXISTS(SELECT 1 FROM ledger_migrations WHERE name = 'chat-money-copper-v2');";
            if (Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture) != 0) return 0;
        }

        var changed = 0;
        using (var legacy = connection.CreateCommand())
        {
            legacy.Transaction = transaction;
            legacy.CommandText = """
                UPDATE ledger_entries
                SET gold = CAST(gold / 100 AS INTEGER), income_source = '其他收入'
                WHERE entry_type = 'Income' AND instr(note, ':chat-money:') > 0;
                """;
            changed += legacy.ExecuteNonQuery();
        }
        using (var structured = connection.CreateCommand())
        {
            structured.Transaction = transaction;
            structured.CommandText = """
                UPDATE ledger_transactions_v2
                SET amount = CAST(amount / 100 AS INTEGER)
                WHERE direction = 'Income'
                  AND session_id IN (SELECT id FROM ledger_sessions_v2 WHERE instr(source_id, ':chat-money:') > 0);
                """;
            changed += structured.ExecuteNonQuery();
        }
        using (var marker = connection.CreateCommand())
        {
            marker.Transaction = transaction;
            marker.CommandText = "INSERT INTO ledger_migrations(name, applied_at) VALUES('chat-money-copper-v2', $now);";
            marker.Parameters.AddWithValue("$now", FormatDate(DateTime.Now));
            marker.ExecuteNonQuery();
        }
        transaction.Commit();
        return changed;
    }

    public StructuredLedgerSession SaveSession(StructuredLedgerSession session)
    {
        session = session with { RaidName = LedgerRaidName.Normalize(session.RaidName) };
        Validate(session);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var now = DateTime.Now;
        var sessionId = session.Id;
        if (sessionId <= 0 && !string.IsNullOrWhiteSpace(session.SourceId))
        {
            using var find = connection.CreateCommand();
            find.Transaction = transaction;
            find.CommandText = "SELECT id FROM ledger_sessions_v2 WHERE profile_id = $profileId AND source_id = $sourceId LIMIT 1;";
            find.Parameters.AddWithValue("$profileId", session.ProfileId);
            find.Parameters.AddWithValue("$sourceId", session.SourceId);
            sessionId = find.ExecuteScalar() as long? ?? 0;
        }

        if (sessionId <= 0)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO ledger_sessions_v2(
                    profile_id, occurred_at, character_key, character_name, server, raid_name, difficulty,
                    team_name, sniper_name, note, source_id, is_manual, created_at, updated_at)
                VALUES($profileId, $occurredAt, $characterKey, $characterName, $server, $raidName, $difficulty,
                    $teamName, $sniperName, $note, $sourceId, $isManual, $createdAt, $updatedAt);
                SELECT last_insert_rowid();
                """;
            AddSessionParameters(insert, session, session.CreatedAt == default ? now : session.CreatedAt, now);
            sessionId = (long)insert.ExecuteScalar()!;
        }
        else
        {
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE ledger_sessions_v2
                SET occurred_at = $occurredAt, character_key = $characterKey, character_name = $characterName,
                    server = $server, raid_name = $raidName, difficulty = $difficulty, team_name = $teamName,
                    sniper_name = $sniperName, note = $note, source_id = $sourceId, is_manual = $isManual,
                    updated_at = $updatedAt
                WHERE id = $id AND profile_id = $profileId;
                """;
            AddSessionParameters(update, session, session.CreatedAt == default ? now : session.CreatedAt, now);
            update.Parameters.AddWithValue("$id", sessionId);
            if (update.ExecuteNonQuery() == 0)
            {
                throw new InvalidOperationException("要更新的副本场次不存在，或不属于当前 Profile。");
            }

            DeleteChildren(connection, transaction, sessionId);
        }

        InsertChildren(connection, transaction, sessionId, session);
        transaction.Commit();
        return GetSession(sessionId) ?? throw new InvalidOperationException("副本场次保存后无法读取。");
    }

    public StructuredLedgerSession? GetSession(long id)
    {
        using var connection = Open();
        var sessions = ReadSessions(connection, "WHERE id = $id", command => command.Parameters.AddWithValue("$id", id));
        return sessions.SingleOrDefault();
    }

    public StructuredLedgerSession? GetSessionBySource(long profileId, string sourceId)
    {
        if (profileId <= 0 || string.IsNullOrWhiteSpace(sourceId)) return null;
        using var connection = Open();
        var sessions = ReadSessions(connection,
            "WHERE profile_id = $profileId AND source_id = $sourceId LIMIT 1",
            command =>
            {
                command.Parameters.AddWithValue("$profileId", profileId);
                command.Parameters.AddWithValue("$sourceId", sourceId.Trim());
            });
        return sessions.SingleOrDefault();
    }

    public bool RepairScannedSession(StructuredLedgerSession scanned)
    {
        if (scanned.IsManual || string.IsNullOrWhiteSpace(scanned.SourceId)) return false;
        var existing = GetSessionBySource(scanned.ProfileId, scanned.SourceId);
        if (existing is null || existing.IsManual) return false;

        var merged = scanned with
        {
            Id = existing.Id,
            TeamName = existing.TeamName,
            SniperName = existing.SniperName,
            Note = existing.Note,
            CreatedAt = existing.CreatedAt,
            Transactions = scanned.Transactions
                .Concat(existing.Transactions.Where(item => item.Origin == LedgerValueOrigin.User))
                .ToList(),
            Drops = scanned.Drops
                .Concat(existing.Drops.Where(item => item.Origin == LedgerValueOrigin.User))
                .ToList()
        };

        if (SameScannedContent(existing, merged)) return false;
        SaveSession(merged);
        return true;
    }

    private const string MaintenanceFingerprintName = "startup-maintenance-fingerprint";

    /// <summary>
    /// 启动时的两个自检（从旧账修复扫描场次 + 按副本目录重新归类）。两者都是幂等的：输入没变，结果一定是“无改动”。
    /// 所以把它们的全部输入（账本各表、旧账行、副本目录、程序版本）算成一个指纹存下来，
    /// 下次启动指纹一致就直接跳过，不再把所有场次和上万条聊天证据读一遍。
    /// 指纹宁可多变不可少变：任何一项对不上都会照常全量执行。
    /// </summary>
    public (int Repaired, int Reclassified, bool Skipped) RunStartupMaintenance(DungeonCatalog catalog)
    {
        var catalogKey = CatalogFingerprint(catalog);
        if (string.Equals(ReadMaintenanceFingerprint(), ComputeMaintenanceFingerprint(catalogKey), StringComparison.Ordinal))
        {
            return (0, 0, true);
        }

        var repaired = RepairLinkedScannedSessionsFromLegacy();
        var reclassified = ReclassifyImportedRaidNames(catalog);
        // 两个自检自己可能改了数据，所以指纹要在它们跑完之后再算。
        WriteMaintenanceFingerprint(ComputeMaintenanceFingerprint(catalogKey));
        return (repaired, reclassified, false);
    }

    private string? ReadMaintenanceFingerprint()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT applied_at FROM ledger_migrations WHERE name = $name;";
        command.Parameters.AddWithValue("$name", MaintenanceFingerprintName);
        return command.ExecuteScalar() as string;
    }

    private void WriteMaintenanceFingerprint(string fingerprint)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ledger_migrations(name, applied_at) VALUES($name, $value)
            ON CONFLICT(name) DO UPDATE SET applied_at = excluded.applied_at;
            """;
        command.Parameters.AddWithValue("$name", MaintenanceFingerprintName);
        command.Parameters.AddWithValue("$value", fingerprint);
        command.ExecuteNonQuery();
    }

    private string ComputeMaintenanceFingerprint(string catalogKey)
    {
        using var connection = Open();
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        void Add(string? value)
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(value ?? "\u0001"));
            hash.AppendData([0]);
        }

        void AddQuery(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                for (var index = 0; index < reader.FieldCount; index++)
                {
                    Add(reader.IsDBNull(index) ? null : Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture));
                }
            }
        }

        // 程序每次重新编译 MVID 都会变：归类规则写在代码里，换了版本就必须重跑一次。
        Add(typeof(StructuredLedgerRepository).Module.ModuleVersionId.ToString());
        Add(catalogKey);
        // 场次的任何保存都会刷新 updated_at；删除改变行数；新增抬高 max(id)。
        AddQuery("SELECT COUNT(*), MAX(id), MAX(updated_at), TOTAL(is_manual) FROM ledger_sessions_v2;");
        AddQuery("SELECT COUNT(*), MAX(id), TOTAL(amount) FROM ledger_transactions_v2;");
        AddQuery("SELECT COUNT(*), MAX(id), TOTAL(price) FROM ledger_drops_v2;");
        AddQuery("SELECT COUNT(*), MAX(id) FROM ledger_evidence_v2;");
        AddQuery("SELECT COUNT(*), MAX(entry_id), TOTAL(session_id) FROM legacy_ledger_entry_links;");

        using (var table = connection.CreateCommand())
        {
            table.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'ledger_entries');";
            if (Convert.ToInt32(table.ExecuteScalar(), CultureInfo.InvariantCulture) != 0)
            {
                // 旧账行会被原地修改（行数和 id 都不变），所以把修复用到的每一列内容都算进去；只有几百行，很快。
                AddQuery("""
                    SELECT l.session_id, e.id, e.date, e.raid_name, e.character_key, e.character_name, e.server, e.profile_id,
                           e.entry_type, e.gold, e.drop_details, e.rare_drop, e.note, e.income_source, e.scan_source
                    FROM legacy_ledger_entry_links l
                    JOIN ledger_entries e ON e.id = l.entry_id
                    ORDER BY l.session_id, e.id;
                    """);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string CatalogFingerprint(DungeonCatalog catalog)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var map in catalog.Maps.OrderBy(item => item.MapId))
        {
            builder.Append(map.MapId).Append('|').Append(map.Expansion).Append('|').Append(map.Raid).Append('|')
                .Append(map.Mode).Append('|').AppendJoin(',', map.Bosses).Append('\n');
        }

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(builder.ToString())));
    }

    public int ReclassifyImportedRaidNames(DungeonCatalog catalog)
    {
        using var connection = Open();
        var resolver = new DungeonNameResolver(catalog);
        var changes = ReadSessions(connection, "ORDER BY id", _ => { })
            .Select(session => (Session: session, Name: session.IsManual
                ? resolver.Resolve(session.RaidName) ?? session.RaidName
                : resolver.ResolveEvidence(session.RaidName, session.Evidence.Select(item => item.Text).Append(session.Note))))
            .Where(item => !string.Equals(item.Name, item.Session.RaidName, StringComparison.Ordinal)
                || (resolver.Resolve(item.Name) is not null
                    && DungeonNameResolver.DifficultyFor(item.Name).Length > 0
                    && DungeonNameResolver.DifficultyFor(item.Name) != item.Session.Difficulty))
            .ToList();
        if (changes.Count == 0) return 0;

        var directory = Path.Combine(Path.GetDirectoryName(_databasePath)!, "backups");
        Directory.CreateDirectory(directory);
        var backupPath = Path.Combine(directory, $"ledger-before-reclassify-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.db");
        using (var backup = new SqliteConnection($"Data Source={backupPath};Pooling=False"))
        {
            backup.Open();
            connection.BackupDatabase(backup);
        }
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'ledger_entries');";
        var hasLegacy = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
        foreach (var change in changes)
        {
            command.Parameters.Clear();
            command.CommandText = """
                UPDATE ledger_sessions_v2 SET raid_name = $name, difficulty = $difficulty, updated_at = $updated
                WHERE id = $id AND profile_id = $profileId;
                """;
            if (hasLegacy) command.CommandText += """
                UPDATE ledger_entries SET raid_name = $name WHERE profile_id = $profileId
                AND id IN (SELECT entry_id FROM legacy_ledger_entry_links WHERE session_id = $id);
                """;
            command.Parameters.AddWithValue("$id", change.Session.Id);
            command.Parameters.AddWithValue("$profileId", change.Session.ProfileId);
            command.Parameters.AddWithValue("$name", change.Name);
            command.Parameters.AddWithValue("$difficulty", DungeonNameResolver.DifficultyFor(change.Name));
            command.Parameters.AddWithValue("$updated", FormatDate(DateTime.Now));
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        return changes.Count;
    }

    public IReadOnlyList<StructuredLedgerSession> GetSessions(
        long profileId,
        DateTime? from = null,
        DateTime? toExclusive = null,
        int limit = 5000)
    {
        using var connection = Open();
        var clauses = new List<string> { "profile_id = $profileId" };
        if (from is not null) clauses.Add("occurred_at >= $from");
        if (toExclusive is not null) clauses.Add("occurred_at < $to");
        return ReadSessions(connection, $"WHERE {string.Join(" AND ", clauses)} ORDER BY occurred_at DESC, id DESC LIMIT $limit", command =>
        {
            command.Parameters.AddWithValue("$profileId", profileId);
            command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 100000));
            if (from is not null) command.Parameters.AddWithValue("$from", FormatDate(from.Value));
            if (toExclusive is not null) command.Parameters.AddWithValue("$to", FormatDate(toExclusive.Value));
        });
    }

    public void DeleteSessions(long profileId, IEnumerable<long> ids)
    {
        var values = ids.Where(id => id > 0).Distinct().ToArray();
        if (values.Length == 0) return;
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'ledger_entries');";
        var hasLegacyEntries = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
        var names = new List<string>();
        for (var index = 0; index < values.Length; index++)
        {
            var name = $"$id{index}";
            names.Add(name);
            command.Parameters.AddWithValue(name, values[index]);
        }
        command.Parameters.AddWithValue("$profileId", profileId);
        var selectedIds = string.Join(",", names);
        // 只删除当前 Profile 的关联旧行，防止下次启动又从旧账迁移回来。
        command.CommandText = (hasLegacyEntries ? $"""
            DELETE FROM ledger_entries WHERE profile_id = $profileId AND id IN (
                SELECT l.entry_id FROM legacy_ledger_entry_links l
                JOIN ledger_sessions_v2 s ON s.id = l.session_id
                WHERE s.profile_id = $profileId AND s.id IN ({selectedIds}));
            """ : string.Empty)
            + $"DELETE FROM ledger_sessions_v2 WHERE profile_id = $profileId AND id IN ({selectedIds});";
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public IReadOnlyList<long> GetLinkedLegacyEntryIds(IEnumerable<long> sessionIds)
    {
        var values = sessionIds.Where(id => id > 0).Distinct().ToArray();
        if (values.Length == 0) return [];
        using var connection = Open();
        using var command = connection.CreateCommand();
        var names = new List<string>();
        for (var index = 0; index < values.Length; index++)
        {
            var name = $"$id{index}";
            names.Add(name);
            command.Parameters.AddWithValue(name, values[index]);
        }
        command.CommandText = $"SELECT entry_id FROM legacy_ledger_entry_links WHERE session_id IN ({string.Join(",", names)});";
        using var reader = command.ExecuteReader();
        var result = new List<long>();
        while (reader.Read()) result.Add(reader.GetInt64(0));
        return result;
    }

    public void ReplaceProfileSessions(long profileId, IEnumerable<StructuredLedgerSession> sessions)
    {
        if (profileId <= 0) return;
        using (var connection = Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM ledger_sessions_v2 WHERE profile_id = $profileId;";
            command.Parameters.AddWithValue("$profileId", profileId);
            command.ExecuteNonQuery();
        }

        foreach (var session in sessions.Where(item => item.ProfileId == profileId))
        {
            SaveSession(session with
            {
                Id = 0,
                Transactions = session.Transactions.Select(item => item with { Id = 0 }).ToList(),
                Drops = session.Drops.Select(item => item with { Id = 0 }).ToList(),
                Evidence = session.Evidence.Select(item => item with { Id = 0 }).ToList()
            });
        }
    }

    public IReadOnlyList<LedgerTeamTag> GetTeamTags(long profileId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, profile_id, name, leader, note, created_at, updated_at FROM ledger_team_tags WHERE profile_id = $profileId ORDER BY updated_at DESC, name;";
        command.Parameters.AddWithValue("$profileId", profileId);
        using var reader = command.ExecuteReader();
        var result = new List<LedgerTeamTag>();
        while (reader.Read())
        {
            result.Add(new LedgerTeamTag(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), ParseDate(reader.GetString(5)), ParseDate(reader.GetString(6))));
        }
        return result;
    }

    public LedgerTeamTag SaveTeamTag(LedgerTeamTag tag)
    {
        if (tag.ProfileId <= 0 || string.IsNullOrWhiteSpace(tag.Name))
            throw new ArgumentException("团牌名称不能为空。", nameof(tag));
        using var connection = Open();
        using var command = connection.CreateCommand();
        var now = DateTime.Now;
        command.CommandText = tag.Id > 0
            ? "UPDATE ledger_team_tags SET name=$name, leader=$leader, note=$note, updated_at=$updated WHERE id=$id AND profile_id=$profileId; SELECT $id;"
            : "INSERT INTO ledger_team_tags(profile_id,name,leader,note,created_at,updated_at) VALUES($profileId,$name,$leader,$note,$created,$updated) ON CONFLICT(profile_id,name) DO UPDATE SET leader=excluded.leader,note=excluded.note,updated_at=excluded.updated_at; SELECT id FROM ledger_team_tags WHERE profile_id=$profileId AND name=$name;";
        command.Parameters.AddWithValue("$id", tag.Id);
        command.Parameters.AddWithValue("$profileId", tag.ProfileId);
        command.Parameters.AddWithValue("$name", tag.Name.Trim());
        command.Parameters.AddWithValue("$leader", tag.Leader?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("$note", tag.Note?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("$created", FormatDate(tag.CreatedAt == default ? now : tag.CreatedAt));
        command.Parameters.AddWithValue("$updated", FormatDate(now));
        var id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        return GetTeamTags(tag.ProfileId).Single(item => item.Id == id);
    }

    public void DeleteTeamTags(long profileId, IEnumerable<long> ids)
    {
        var values = ids.Where(id => id > 0).Distinct().ToArray();
        if (values.Length == 0) return;
        using var connection = Open();
        using var command = connection.CreateCommand();
        var names = new List<string>();
        for (var index = 0; index < values.Length; index++)
        {
            var name = $"$id{index}";
            names.Add(name);
            command.Parameters.AddWithValue(name, values[index]);
        }
        command.Parameters.AddWithValue("$profileId", profileId);
        command.CommandText = $"DELETE FROM ledger_team_tags WHERE profile_id=$profileId AND id IN ({string.Join(",", names)});";
        command.ExecuteNonQuery();
    }

    public void ReplaceProfileTeamTags(long profileId, IEnumerable<LedgerTeamTag> tags)
    {
        using (var connection = Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "DELETE FROM ledger_team_tags WHERE profile_id=$profileId;";
            command.Parameters.AddWithValue("$profileId", profileId);
            command.ExecuteNonQuery();
        }
        foreach (var tag in tags.Where(item => item.ProfileId == profileId)) SaveTeamTag(tag with { Id = 0 });
    }

    public bool ContainsSource(long profileId, string sourceId)
    {
        if (string.IsNullOrWhiteSpace(sourceId)) return false;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM ledger_sessions_v2 WHERE profile_id = $profileId AND source_id = $sourceId);";
        command.Parameters.AddWithValue("$profileId", profileId);
        command.Parameters.AddWithValue("$sourceId", sourceId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
    }

    public int MigrateLegacyEntries()
    {
        using var connection = Open();
        using (var table = connection.CreateCommand())
        {
            table.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'ledger_entries');";
            if (Convert.ToInt32(table.ExecuteScalar(), CultureInfo.InvariantCulture) == 0) return 0;
        }
        using var read = connection.CreateCommand();
        read.CommandText = """
            SELECT e.id, e.date, e.raid_name, e.character_key, e.character_name, e.server, e.profile_id,
                   e.entry_type, e.gold, e.drop_details, e.rare_drop, e.note, e.income_source, e.scan_source
            FROM ledger_entries e
            LEFT JOIN legacy_ledger_entry_links l ON l.entry_id = e.id
            WHERE l.entry_id IS NULL AND e.profile_id IS NOT NULL
            ORDER BY e.date, e.id;
            """;
        using var reader = read.ExecuteReader();
        var rows = new List<LegacyRow>();
        while (reader.Read())
        {
            rows.Add(new LegacyRow(
                reader.GetInt64(0), ParseDate(reader.GetString(1)), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), reader.GetString(5), reader.GetInt64(6), reader.GetString(7), reader.GetDecimal(8),
                reader.GetString(9), reader.GetString(10), reader.GetString(11), reader.GetString(12), reader.GetString(13)));
        }
        reader.Close();

        var migrated = 0;
        foreach (var group in rows.GroupBy(row => (row.ProfileId, Source: ExtractSource(row.Note) ?? $"legacy:{row.Id}")))
        {
            var first = group.First();
            var transactions = group.Select(row => new StructuredLedgerTransaction(
                0,
                row.EntryType == nameof(LedgerEntryType.Expense) ? LedgerFlowDirection.Expense : LedgerFlowDirection.Income,
                LegacyCategory(row),
                Math.Max(0, row.Gold),
                string.Empty,
                string.Empty,
                LedgerValueOrigin.Scan)).ToList();
            var drops = group.SelectMany(row => ParseLegacyDrops(row)).ToList();
            var evidence = group
                .Where(row => !string.IsNullOrWhiteSpace(row.Note))
                .Select(row => new LedgerChatEvidence(0, row.Date, row.ScanSource, string.Empty, row.Note))
                .ToList();
            var saved = SaveSession(new StructuredLedgerSession(
                0, first.ProfileId, first.Date, first.CharacterKey, first.CharacterName, first.Server,
                group.Select(row => row.RaidName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? string.Empty,
                string.Empty, string.Empty, string.Empty, string.Empty, group.Key.Source,
                !group.Any(row => row.ScanSource == "聊天"), default, default, transactions, drops, evidence));

            using var linkConnection = Open();
            using var transaction = linkConnection.BeginTransaction();
            foreach (var row in group)
            {
                using var link = linkConnection.CreateCommand();
                link.Transaction = transaction;
                link.CommandText = "INSERT OR IGNORE INTO legacy_ledger_entry_links(entry_id, session_id) VALUES($entryId, $sessionId);";
                link.Parameters.AddWithValue("$entryId", row.Id);
                link.Parameters.AddWithValue("$sessionId", saved.Id);
                migrated += link.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        return migrated;
    }

    public int RepairLinkedScannedSessionsFromLegacy()
    {
        using var connection = Open();
        using var read = connection.CreateCommand();
        read.CommandText = """
            SELECT l.session_id, e.id, e.date, e.raid_name, e.character_key, e.character_name, e.server, e.profile_id,
                   e.entry_type, e.gold, e.drop_details, e.rare_drop, e.note, e.income_source, e.scan_source
            FROM legacy_ledger_entry_links l
            JOIN ledger_entries e ON e.id = l.entry_id
            JOIN ledger_sessions_v2 s ON s.id = l.session_id
            WHERE s.is_manual = 0
            ORDER BY l.session_id, e.id;
            """;
        using var reader = read.ExecuteReader();
        var rows = new List<(long SessionId, LegacyRow Row)>();
        while (reader.Read())
        {
            rows.Add((reader.GetInt64(0), new LegacyRow(
                reader.GetInt64(1), ParseDate(reader.GetString(2)), reader.GetString(3), reader.GetString(4),
                reader.GetString(5), reader.GetString(6), reader.GetInt64(7), reader.GetString(8), reader.GetDecimal(9),
                reader.GetString(10), reader.GetString(11), reader.GetString(12), reader.GetString(13), reader.GetString(14))));
        }
        reader.Close();

        // 一次性读出所有相关场次，不再为每个场次单独开一条连接。
        var existingById = ReadSessions(connection,
                "WHERE is_manual = 0 AND id IN (SELECT session_id FROM legacy_ledger_entry_links)", _ => { })
            .ToDictionary(session => session.Id);

        var repaired = 0;
        foreach (var group in rows.GroupBy(item => item.SessionId))
        {
            if (!existingById.TryGetValue(group.Key, out var existing) || existing.IsManual) continue;
            var legacyRows = group.Select(item => item.Row).ToList();
            var first = legacyRows.First();
            var transactions = legacyRows.Select(row => new StructuredLedgerTransaction(
                    0,
                    row.EntryType == nameof(LedgerEntryType.Expense) ? LedgerFlowDirection.Expense : LedgerFlowDirection.Income,
                    LegacyCategory(row),
                    Math.Max(0, row.Gold),
                    string.Empty,
                    string.Empty,
                    LedgerValueOrigin.Scan))
                .Concat(existing.Transactions.Where(item => item.Origin == LedgerValueOrigin.User))
                .ToList();
            var drops = legacyRows.SelectMany(ParseLegacyDrops)
                .Where(item => item.Origin == LedgerValueOrigin.Scan)
                .Concat(existing.Drops.Where(item => item.Origin == LedgerValueOrigin.User))
                .ToList();
            var merged = existing with
            {
                OccurredAt = first.Date,
                CharacterKey = first.CharacterKey,
                CharacterName = first.CharacterName,
                Server = first.Server,
                RaidName = first.RaidName,
                Transactions = transactions,
                Drops = drops
            };
            if (SameScannedContent(existing, merged)) continue;
            SaveSession(merged);
            repaired++;
        }
        return repaired;
    }

    public void ReplaceWeeklyTargets(long profileId, string characterKey, IEnumerable<string> raidNames)
    {
        ReplaceWeeklyTargets(profileId, characterKey, raidNames.Select(raid =>
            new WeeklyCdTarget(profileId, characterKey, raid, DateTime.Now)));
    }

    public void ReplaceWeeklyTargets(long profileId, string characterKey, IEnumerable<WeeklyCdTarget> targets)
    {
        var raids = targets.Where(item => !string.IsNullOrWhiteSpace(item.RaidName))
            .Select(item => item with
            {
                ProfileId = profileId,
                CharacterKey = characterKey,
                RaidName = item.RaidName.Trim()
            })
            .GroupBy(item => item.RaidName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Last())
            .ToArray();
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM weekly_cd_targets WHERE profile_id = $profileId AND character_key = $characterKey;";
            delete.Parameters.AddWithValue("$profileId", profileId);
            delete.Parameters.AddWithValue("$characterKey", characterKey);
            delete.ExecuteNonQuery();
        }
        foreach (var target in raids)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO weekly_cd_targets(profile_id, character_key, raid_name, updated_at, reset_cadence) VALUES($profileId, $characterKey, $raid, $now, $cadence);";
            insert.Parameters.AddWithValue("$profileId", profileId);
            insert.Parameters.AddWithValue("$characterKey", characterKey);
            insert.Parameters.AddWithValue("$raid", target.RaidName);
            insert.Parameters.AddWithValue("$now", FormatDate(DateTime.Now));
            insert.Parameters.AddWithValue("$cadence", (int)target.Cadence);
            insert.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public IReadOnlyList<WeeklyCdTarget> GetWeeklyTargets(long profileId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT profile_id, character_key, raid_name, updated_at, reset_cadence FROM weekly_cd_targets WHERE profile_id = $profileId ORDER BY character_key, raid_name;";
        command.Parameters.AddWithValue("$profileId", profileId);
        using var reader = command.ExecuteReader();
        var result = new List<WeeklyCdTarget>();
        while (reader.Read()) result.Add(new WeeklyCdTarget(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
            ParseDate(reader.GetString(3)), (RaidCdCadence)reader.GetInt32(4)));
        return result;
    }

    private void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS ledger_sessions_v2 (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                profile_id INTEGER NOT NULL,
                occurred_at TEXT NOT NULL,
                character_key TEXT NOT NULL,
                character_name TEXT NOT NULL,
                server TEXT NOT NULL,
                raid_name TEXT NOT NULL,
                difficulty TEXT NOT NULL DEFAULT '',
                team_name TEXT NOT NULL DEFAULT '',
                sniper_name TEXT NOT NULL DEFAULT '',
                note TEXT NOT NULL DEFAULT '',
                source_id TEXT NOT NULL DEFAULT '',
                is_manual INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_ledger_sessions_v2_source
                ON ledger_sessions_v2(profile_id, source_id) WHERE source_id <> '';
            CREATE INDEX IF NOT EXISTS ix_ledger_sessions_v2_profile_date
                ON ledger_sessions_v2(profile_id, occurred_at DESC);

            CREATE TABLE IF NOT EXISTS ledger_transactions_v2 (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id INTEGER NOT NULL REFERENCES ledger_sessions_v2(id) ON DELETE CASCADE,
                direction TEXT NOT NULL,
                category TEXT NOT NULL,
                amount REAL NOT NULL CHECK(amount >= 0),
                item_name TEXT NOT NULL DEFAULT '',
                note TEXT NOT NULL DEFAULT '',
                origin TEXT NOT NULL DEFAULT 'Scan'
            );
            CREATE TABLE IF NOT EXISTS ledger_drops_v2 (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id INTEGER NOT NULL REFERENCES ledger_sessions_v2(id) ON DELETE CASCADE,
                category TEXT NOT NULL,
                name TEXT NOT NULL,
                price REAL NOT NULL DEFAULT 0 CHECK(price >= 0),
                note TEXT NOT NULL DEFAULT '',
                origin TEXT NOT NULL DEFAULT 'Scan'
            );
            CREATE TABLE IF NOT EXISTS ledger_evidence_v2 (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id INTEGER NOT NULL REFERENCES ledger_sessions_v2(id) ON DELETE CASCADE,
                occurred_at TEXT NOT NULL,
                message_type TEXT NOT NULL DEFAULT '',
                talker TEXT NOT NULL DEFAULT '',
                text TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS legacy_ledger_entry_links (
                entry_id INTEGER PRIMARY KEY,
                session_id INTEGER NOT NULL REFERENCES ledger_sessions_v2(id) ON DELETE CASCADE
            );
            CREATE TABLE IF NOT EXISTS weekly_cd_targets (
                profile_id INTEGER NOT NULL,
                character_key TEXT NOT NULL,
                raid_name TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                reset_cadence INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY(profile_id, character_key, raid_name)
            );
            CREATE TABLE IF NOT EXISTS ledger_migrations (
                name TEXT PRIMARY KEY,
                applied_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ledger_team_tags (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                profile_id INTEGER NOT NULL,
                name TEXT NOT NULL,
                leader TEXT NOT NULL DEFAULT '',
                note TEXT NOT NULL DEFAULT '',
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                UNIQUE(profile_id, name)
            );

            -- 子表按 session_id 取数是最热的查询（每个场次读 3 张子表）；没有索引时每次都是全表扫描，
            -- 证据表有上万行，启动时的修复/重分类和每次刷新账本都会被拖到秒级。
            CREATE INDEX IF NOT EXISTS ix_ledger_transactions_v2_session ON ledger_transactions_v2(session_id);
            CREATE INDEX IF NOT EXISTS ix_ledger_drops_v2_session ON ledger_drops_v2(session_id);
            CREATE INDEX IF NOT EXISTS ix_ledger_evidence_v2_session ON ledger_evidence_v2(session_id, occurred_at, id);
            CREATE INDEX IF NOT EXISTS ix_legacy_ledger_entry_links_session ON legacy_ledger_entry_links(session_id);
            """;
        command.ExecuteNonQuery();
        EnsureColumn(connection, "weekly_cd_targets", "reset_cadence", "INTEGER NOT NULL DEFAULT 0");
    }

    private static void EnsureColumn(SqliteConnection connection, string table, string column, string definition)
    {
        using var check = connection.CreateCommand();
        check.CommandText = $"PRAGMA table_info({table});";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return;
        }
        reader.Close();
        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private static IReadOnlyList<StructuredLedgerSession> ReadSessions(SqliteConnection connection, string suffix, Action<SqliteCommand> bind)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT id, profile_id, occurred_at, character_key, character_name, server, raid_name, difficulty,
                   team_name, sniper_name, note, source_id, is_manual, created_at, updated_at
            FROM ledger_sessions_v2 {suffix};
            """;
        bind(command);
        using var reader = command.ExecuteReader();
        var headers = new List<SessionHeader>();
        while (reader.Read())
        {
            headers.Add(new SessionHeader(reader.GetInt64(0), reader.GetInt64(1), ParseDate(reader.GetString(2)),
                reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7),
                reader.GetString(8), reader.GetString(9), reader.GetString(10), reader.GetString(11), reader.GetInt32(12) != 0,
                ParseDate(reader.GetString(13)), ParseDate(reader.GetString(14))));
        }
        reader.Close();
        return headers.Select(header => ReadFullSession(connection, header)).ToList();
    }

    private static StructuredLedgerSession ReadFullSession(SqliteConnection connection, SessionHeader header)
    {
        var transactions = new List<StructuredLedgerTransaction>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, direction, category, amount, item_name, note, origin FROM ledger_transactions_v2 WHERE session_id = $id ORDER BY id;";
            command.Parameters.AddWithValue("$id", header.Id);
            using var reader = command.ExecuteReader();
            while (reader.Read()) transactions.Add(new StructuredLedgerTransaction(reader.GetInt64(0), ParseEnum<LedgerFlowDirection>(reader.GetString(1)), ParseEnum<LedgerTransactionCategory>(reader.GetString(2)), reader.GetDecimal(3), reader.GetString(4), reader.GetString(5), ParseEnum<LedgerValueOrigin>(reader.GetString(6))));
        }
        var drops = new List<StructuredLedgerDrop>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, category, name, price, note, origin FROM ledger_drops_v2 WHERE session_id = $id ORDER BY id;";
            command.Parameters.AddWithValue("$id", header.Id);
            using var reader = command.ExecuteReader();
            while (reader.Read()) drops.Add(new StructuredLedgerDrop(reader.GetInt64(0), ParseEnum<LedgerDropCategory>(reader.GetString(1)), reader.GetString(2), reader.GetDecimal(3), reader.GetString(4), ParseEnum<LedgerValueOrigin>(reader.GetString(5))));
        }
        var evidence = new List<LedgerChatEvidence>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, occurred_at, message_type, talker, text FROM ledger_evidence_v2 WHERE session_id = $id ORDER BY occurred_at, id;";
            command.Parameters.AddWithValue("$id", header.Id);
            using var reader = command.ExecuteReader();
            while (reader.Read()) evidence.Add(new LedgerChatEvidence(reader.GetInt64(0), ParseDate(reader.GetString(1)), reader.GetString(2), reader.GetString(3), reader.GetString(4)));
        }
        return new StructuredLedgerSession(header.Id, header.ProfileId, header.OccurredAt, header.CharacterKey,
            header.CharacterName, header.Server, header.RaidName, header.Difficulty, header.TeamName, header.SniperName,
            header.Note, header.SourceId, header.IsManual, header.CreatedAt, header.UpdatedAt, transactions, drops, evidence);
    }

    private static void AddSessionParameters(SqliteCommand command, StructuredLedgerSession session, DateTime createdAt, DateTime updatedAt)
    {
        command.Parameters.AddWithValue("$profileId", session.ProfileId);
        command.Parameters.AddWithValue("$occurredAt", FormatDate(session.OccurredAt));
        command.Parameters.AddWithValue("$characterKey", session.CharacterKey.Trim());
        command.Parameters.AddWithValue("$characterName", session.CharacterName.Trim());
        command.Parameters.AddWithValue("$server", session.Server?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("$raidName", session.RaidName.Trim());
        command.Parameters.AddWithValue("$difficulty", session.Difficulty?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("$teamName", session.TeamName?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("$sniperName", session.SniperName?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("$note", session.Note ?? string.Empty);
        command.Parameters.AddWithValue("$sourceId", session.SourceId?.Trim() ?? string.Empty);
        command.Parameters.AddWithValue("$isManual", session.IsManual ? 1 : 0);
        command.Parameters.AddWithValue("$createdAt", FormatDate(createdAt));
        command.Parameters.AddWithValue("$updatedAt", FormatDate(updatedAt));
    }

    private static void InsertChildren(SqliteConnection connection, SqliteTransaction transaction, long sessionId, StructuredLedgerSession session)
    {
        foreach (var item in session.Transactions)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO ledger_transactions_v2(session_id,direction,category,amount,item_name,note,origin) VALUES($sessionId,$direction,$category,$amount,$item,$note,$origin);";
            command.Parameters.AddWithValue("$sessionId", sessionId);
            command.Parameters.AddWithValue("$direction", item.Direction.ToString());
            command.Parameters.AddWithValue("$category", item.Category.ToString());
            command.Parameters.AddWithValue("$amount", Math.Max(0, item.Amount));
            command.Parameters.AddWithValue("$item", item.ItemName ?? string.Empty);
            command.Parameters.AddWithValue("$note", item.Note ?? string.Empty);
            command.Parameters.AddWithValue("$origin", item.Origin.ToString());
            command.ExecuteNonQuery();
        }
        foreach (var item in session.Drops.Where(item => !string.IsNullOrWhiteSpace(item.Name)))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO ledger_drops_v2(session_id,category,name,price,note,origin) VALUES($sessionId,$category,$name,$price,$note,$origin);";
            command.Parameters.AddWithValue("$sessionId", sessionId);
            command.Parameters.AddWithValue("$category", item.Category.ToString());
            command.Parameters.AddWithValue("$name", item.Name.Trim());
            command.Parameters.AddWithValue("$price", Math.Max(0, item.Price));
            command.Parameters.AddWithValue("$note", item.Note ?? string.Empty);
            command.Parameters.AddWithValue("$origin", item.Origin.ToString());
            command.ExecuteNonQuery();
        }
        foreach (var item in session.Evidence.Where(item => !string.IsNullOrWhiteSpace(item.Text)))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO ledger_evidence_v2(session_id,occurred_at,message_type,talker,text) VALUES($sessionId,$time,$type,$talker,$text);";
            command.Parameters.AddWithValue("$sessionId", sessionId);
            command.Parameters.AddWithValue("$time", FormatDate(item.Time));
            command.Parameters.AddWithValue("$type", item.MessageType ?? string.Empty);
            command.Parameters.AddWithValue("$talker", item.Talker ?? string.Empty);
            command.Parameters.AddWithValue("$text", item.Text);
            command.ExecuteNonQuery();
        }
    }

    private static void DeleteChildren(SqliteConnection connection, SqliteTransaction transaction, long sessionId)
    {
        foreach (var table in new[] { "ledger_transactions_v2", "ledger_drops_v2", "ledger_evidence_v2" })
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"DELETE FROM {table} WHERE session_id = $id;";
            command.Parameters.AddWithValue("$id", sessionId);
            command.ExecuteNonQuery();
        }
    }

    private static IEnumerable<StructuredLedgerDrop> ParseLegacyDrops(LegacyRow row)
    {
        foreach (var line in row.DropDetails.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            yield return new StructuredLedgerDrop(0, LedgerDropCategory.OwnEquipment, line, 0, string.Empty, LedgerValueOrigin.Scan);
        if (!string.IsNullOrWhiteSpace(row.RareDrop))
            yield return new StructuredLedgerDrop(0, LedgerDropCategory.Special, row.RareDrop.Trim(), 0, string.Empty, LedgerValueOrigin.User);
    }

    private static LedgerTransactionCategory LegacyCategory(LegacyRow row) => row.EntryType == nameof(LedgerEntryType.Expense)
        ? (!string.IsNullOrWhiteSpace(row.DropDetails) || row.ScanSource == "聊天" ? LedgerTransactionCategory.Purchase : LedgerTransactionCategory.OtherExpense)
        : row.IncomeSource is "工资" or "副本收入" ? LedgerTransactionCategory.Wage : LedgerTransactionCategory.OtherIncome;

    private static string? ExtractSource(string note)
    {
        var index = note.IndexOf(SourceMarker, StringComparison.Ordinal);
        if (index < 0) return null;
        var value = note[(index + SourceMarker.Length)..];
        var end = value.IndexOfAny(['；', ';', '\r', '\n']);
        if (end >= 0) value = value[..end];
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static void Validate(StructuredLedgerSession session)
    {
        if (session.ProfileId <= 0) throw new ArgumentException("副本场次必须属于有效 Profile。", nameof(session));
        if (string.IsNullOrWhiteSpace(session.CharacterKey)) throw new ArgumentException("角色标识不能为空。", nameof(session));
        if (string.IsNullOrWhiteSpace(session.CharacterName)) throw new ArgumentException("角色名不能为空。", nameof(session));
        if (string.IsNullOrWhiteSpace(session.RaidName)) throw new ArgumentException("副本名不能为空。", nameof(session));
        if (session.Transactions.Any(item => item.Amount < 0)) throw new ArgumentException("收支金额不能为负数；方向由 Direction 表示。", nameof(session));
    }

    private static bool SameScannedContent(StructuredLedgerSession left, StructuredLedgerSession right) =>
        left.OccurredAt == right.OccurredAt &&
        left.CharacterKey == right.CharacterKey &&
        left.CharacterName == right.CharacterName &&
        left.Server == right.Server &&
        left.RaidName == right.RaidName &&
        left.Difficulty == right.Difficulty &&
        left.Transactions.Select(TransactionValue).SequenceEqual(right.Transactions.Select(TransactionValue)) &&
        left.Drops.Select(DropValue).SequenceEqual(right.Drops.Select(DropValue)) &&
        left.Evidence.Select(EvidenceValue).SequenceEqual(right.Evidence.Select(EvidenceValue));

    private static object TransactionValue(StructuredLedgerTransaction item) =>
        (item.Direction, item.Category, item.Amount, item.ItemName, item.Note, item.Origin);

    private static object DropValue(StructuredLedgerDrop item) =>
        (item.Category, item.Name, item.Price, item.Note, item.Origin);

    private static object EvidenceValue(LedgerChatEvidence item) =>
        (item.Time, item.MessageType, item.Talker, item.Text);

    private static T ParseEnum<T>(string value) where T : struct, Enum => Enum.TryParse<T>(value, out var result) ? result : default;
    private static string FormatDate(DateTime value) => value.ToString("O", CultureInfo.InvariantCulture);
    private static DateTime ParseDate(string value) => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result) ? result : DateTime.MinValue;

    private sealed record SessionHeader(long Id, long ProfileId, DateTime OccurredAt, string CharacterKey, string CharacterName,
        string Server, string RaidName, string Difficulty, string TeamName, string SniperName, string Note, string SourceId,
        bool IsManual, DateTime CreatedAt, DateTime UpdatedAt);

    private sealed record LegacyRow(long Id, DateTime Date, string RaidName, string CharacterKey, string CharacterName,
        string Server, long ProfileId, string EntryType, decimal Gold, string DropDetails, string RareDrop, string Note,
        string IncomeSource, string ScanSource);
}
