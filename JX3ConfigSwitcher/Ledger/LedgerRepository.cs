using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using JX3ConfigSwitcher.Services;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Ledger;

public sealed class LedgerRepository
{
    private readonly string _databasePath;
    private static readonly JsonSerializerOptions JsonOptions = new();

    public LedgerRepository(string? baseDirectory = null)
    {
        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        var dataDirectory = Path.Combine(root, "data");
        Directory.CreateDirectory(dataDirectory);
        _databasePath = Path.Combine(dataDirectory, "couchpotato.db");
        Initialize();
    }

    public void AddEntry(LedgerEntryRecord entry)
    {
        using var connection = Open();
        InsertEntry(connection, entry);
    }

    public void DeleteEntries(IEnumerable<long> entryIds)
    {
        var ids = entryIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        var parameters = new List<string>();
        for (var index = 0; index < ids.Count; index++)
        {
            var name = $"$id{index}";
            parameters.Add(name);
            command.Parameters.AddWithValue(name, ids[index]);
        }
        command.CommandText = $"DELETE FROM ledger_entries WHERE id IN ({string.Join(", ", parameters)});";
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<PendingLedgerCandidateRecord> GetPendingCandidates(long profileId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT record_json, raid_name, income_gold, expense_gold, special_drop
            FROM pending_ledger_candidates
            WHERE profile_id = $profileId
            ORDER BY updated_at DESC;
            """;
        command.Parameters.AddWithValue("$profileId", profileId);
        using var reader = command.ExecuteReader();
        var result = new List<PendingLedgerCandidateRecord>();
        while (reader.Read())
        {
            try
            {
                var record = JsonSerializer.Deserialize<MingYiGkpLedgerRecord>(reader.GetString(0), JsonOptions);
                if (record is null) continue;
                result.Add(new PendingLedgerCandidateRecord(profileId, record, reader.GetString(1),
                    Convert.ToDecimal(reader.GetValue(2), CultureInfo.InvariantCulture),
                    Convert.ToDecimal(reader.GetValue(3), CultureInfo.InvariantCulture), reader.GetString(4)));
            }
            catch (JsonException)
            {
                // Ignore one damaged draft instead of blocking the ledger page.
            }
        }
        return result;
    }

    public void UpsertPendingCandidate(PendingLedgerCandidateRecord candidate)
    {
        using var connection = Open();
        InsertPendingCandidate(connection, candidate);
    }

    public void DeletePendingCandidate(long profileId, string sourceId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM pending_ledger_candidates WHERE profile_id = $profileId AND source_id = $sourceId;";
        command.Parameters.AddWithValue("$profileId", profileId);
        command.Parameters.AddWithValue("$sourceId", sourceId);
        command.ExecuteNonQuery();
    }

    public void ReplacePendingCandidates(long profileId, IReadOnlyList<PendingLedgerCandidateRecord> candidates)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM pending_ledger_candidates WHERE profile_id = $profileId;";
            delete.Parameters.AddWithValue("$profileId", profileId);
            delete.ExecuteNonQuery();
        }
        foreach (var candidate in candidates) InsertPendingCandidate(connection, candidate, transaction);
        transaction.Commit();
    }

    private static void InsertPendingCandidate(SqliteConnection connection, PendingLedgerCandidateRecord candidate,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO pending_ledger_candidates(
                profile_id, source_id, record_json, raid_name, income_gold, expense_gold, special_drop, updated_at)
            VALUES($profileId, $sourceId, $recordJson, $raidName, $income, $expense, $specialDrop, $updatedAt)
            ON CONFLICT(profile_id, source_id) DO UPDATE SET
                record_json = excluded.record_json,
                raid_name = excluded.raid_name,
                income_gold = excluded.income_gold,
                expense_gold = excluded.expense_gold,
                special_drop = excluded.special_drop,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$profileId", candidate.ProfileId);
        command.Parameters.AddWithValue("$sourceId", candidate.Record.SourceId);
        command.Parameters.AddWithValue("$recordJson", JsonSerializer.Serialize(candidate.Record, JsonOptions));
        command.Parameters.AddWithValue("$raidName", candidate.RaidName);
        command.Parameters.AddWithValue("$income", candidate.IncomeGold);
        command.Parameters.AddWithValue("$expense", candidate.ExpenseGold);
        command.Parameters.AddWithValue("$specialDrop", candidate.SpecialDrop ?? string.Empty);
        command.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    public void ReplaceProfileEntries(long profileId, IReadOnlyList<LedgerEntryRecord> entries)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM ledger_entries WHERE profile_id = $profileId;";
            delete.Parameters.AddWithValue("$profileId", profileId);
            delete.ExecuteNonQuery();
        }

        foreach (var entry in entries)
        {
            InsertEntry(connection, entry with { Id = 0, ProfileId = profileId }, transaction);
        }
        transaction.Commit();
    }

    private static void InsertEntry(SqliteConnection connection, LedgerEntryRecord entry, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ledger_entries(
                date, gameplay, raid_name, boss_name, character_key, character_name, server,
                profile_id, entry_type, gold, drop_count, drop_details, rare_drop, note, income_source, scan_source)
            VALUES($date, $gameplay, $raid, $boss, $key, $characterName, $server,
                $profileId, $entryType, $gold, $dropCount, $dropDetails, $rareDrop, $note, $incomeSource, $scanSource);
            """;
        command.Parameters.AddWithValue("$date", entry.Date.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$gameplay", entry.Gameplay);
        command.Parameters.AddWithValue("$raid", LedgerRaidName.Normalize(entry.RaidName));
        command.Parameters.AddWithValue("$boss", entry.BossName);
        command.Parameters.AddWithValue("$key", entry.CharacterKey);
        command.Parameters.AddWithValue("$characterName", entry.CharacterName);
        command.Parameters.AddWithValue("$server", entry.Server);
        command.Parameters.AddWithValue("$profileId", (object?)entry.ProfileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$entryType", entry.EntryType.ToString());
        command.Parameters.AddWithValue("$gold", entry.Gold);
        command.Parameters.AddWithValue("$dropCount", Math.Max(0, entry.DropCount));
        command.Parameters.AddWithValue("$dropDetails", entry.DropDetails ?? string.Empty);
        command.Parameters.AddWithValue("$rareDrop", entry.RareDrop);
        command.Parameters.AddWithValue("$note", entry.Note);
        command.Parameters.AddWithValue("$incomeSource", entry.IncomeSource ?? string.Empty);
        command.Parameters.AddWithValue("$scanSource", entry.ScanSource ?? string.Empty);
        command.ExecuteNonQuery();
    }

    public void UpdateEntry(LedgerEntryRecord entry)
    {
        if (entry.Id <= 0)
        {
            throw new ArgumentException("只能更新已经写入账本的记录。", nameof(entry));
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE ledger_entries
            SET gold = $gold, drop_count = $dropCount, drop_details = $dropDetails, rare_drop = $rareDrop, note = $note
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", entry.Id);
        command.Parameters.AddWithValue("$gold", entry.Gold);
        command.Parameters.AddWithValue("$dropCount", Math.Max(0, entry.DropCount));
        command.Parameters.AddWithValue("$dropDetails", entry.DropDetails ?? string.Empty);
        command.Parameters.AddWithValue("$rareDrop", entry.RareDrop ?? string.Empty);
        command.Parameters.AddWithValue("$note", entry.Note ?? string.Empty);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new InvalidOperationException("要更新的账本记录不存在。");
        }
    }

    public bool ContainsSourceMarker(string sourceId)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
        {
            return false;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EXISTS(
                SELECT 1 FROM ledger_entries
                WHERE instr(note, $sourceId) > 0
            );
            """;
        command.Parameters.AddWithValue("$sourceId", sourceId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
    }

    public IReadOnlySet<string> GetIgnoredSources(long profileId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT source_id FROM ignored_ledger_sources WHERE profile_id = $profileId;";
        command.Parameters.AddWithValue("$profileId", profileId);
        using var reader = command.ExecuteReader();
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            result.Add(reader.GetString(0));
        }
        return result;
    }

    public void IgnoreSources(long profileId, IEnumerable<string> sourceIds)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var sourceId in sourceIds.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT OR IGNORE INTO ignored_ledger_sources(profile_id, source_id) VALUES($profileId, $sourceId);";
            command.Parameters.AddWithValue("$profileId", profileId);
            command.Parameters.AddWithValue("$sourceId", sourceId);
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public void RestoreIgnoredSources(long profileId, IEnumerable<string> sourceIds)
    {
        var ids = sourceIds.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return;
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var sourceId in ids)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM ignored_ledger_sources WHERE profile_id = $profileId AND source_id = $sourceId;";
            command.Parameters.AddWithValue("$profileId", profileId);
            command.Parameters.AddWithValue("$sourceId", sourceId);
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public void ReplaceIgnoredSources(long profileId, IReadOnlyCollection<string> sourceIds)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM ignored_ledger_sources WHERE profile_id = $profileId;";
            delete.Parameters.AddWithValue("$profileId", profileId);
            delete.ExecuteNonQuery();
        }
        foreach (var sourceId in sourceIds)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO ignored_ledger_sources(profile_id, source_id) VALUES($profileId, $sourceId);";
            insert.Parameters.AddWithValue("$profileId", profileId);
            insert.Parameters.AddWithValue("$sourceId", sourceId);
            insert.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public int RepairMissingProfileAssignments()
    {
        using var connection = Open();
        using var tableCheck = connection.CreateCommand();
        tableCheck.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'shell_role_assignments';";
        if (Convert.ToInt32(tableCheck.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            return 0;
        }

        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE ledger_entries
            SET profile_id = COALESCE(
                (SELECT role.profile_id
                 FROM shell_role_assignments role
                 WHERE role.character_key = ledger_entries.character_key
                   AND role.is_archived = 0
                   AND role.profile_id IS NOT NULL
                 LIMIT 1),
                (SELECT role.profile_id
                 FROM shell_role_assignments role
                 WHERE role.is_archived = 0
                   AND role.profile_id IS NOT NULL
                   AND (instr(ledger_entries.note, role.account || ':chat:') > 0
                        OR instr(ledger_entries.note, role.account || ':gkp:') > 0)
                 LIMIT 1))
            WHERE profile_id IS NULL;
            """;
        return command.ExecuteNonQuery();
    }

    public int RepairImportedSource(
        string sourceId,
        long profileId,
        string characterKey,
        string characterName,
        string server,
        decimal incomeGold,
        decimal expenseGold,
        string dropDetails)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE ledger_entries
            SET profile_id = $profileId,
                character_key = $characterKey,
                character_name = $characterName,
                server = $server,
                gold = CASE WHEN entry_type = 'Income' THEN $incomeGold ELSE $expenseGold END,
                drop_count = CASE WHEN entry_type = 'Income' THEN $dropCount ELSE 0 END,
                drop_details = CASE WHEN entry_type = 'Income' THEN $dropDetails ELSE '' END,
                rare_drop = CASE WHEN rare_drop LIKE '聊天推断 %' THEN '' ELSE rare_drop END,
                income_source = CASE WHEN entry_type = 'Income' THEN $incomeSource ELSE '' END,
                scan_source = $scanSource,
                note = $marker
            WHERE instr(note, $sourceId) > 0
              AND (profile_id IS NULL
                   OR character_key <> $characterKey
                   OR character_name <> $characterName
                   OR server <> $server
                   OR gold <> CASE WHEN entry_type = 'Income' THEN $incomeGold ELSE $expenseGold END
                   OR (entry_type = 'Income' AND drop_details <> $dropDetails)
                   OR (entry_type = 'Income' AND income_source <> $incomeSource)
                   OR scan_source <> $scanSource
                   OR rare_drop LIKE '聊天推断 %'
                   OR note <> $marker);
            """;
        command.Parameters.AddWithValue("$sourceId", sourceId);
        command.Parameters.AddWithValue("$profileId", profileId);
        command.Parameters.AddWithValue("$characterKey", characterKey);
        command.Parameters.AddWithValue("$characterName", characterName);
        command.Parameters.AddWithValue("$server", server);
        var detailLines = (dropDetails ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        command.Parameters.AddWithValue("$dropCount", detailLines.Length);
        command.Parameters.AddWithValue("$dropDetails", dropDetails ?? string.Empty);
        command.Parameters.AddWithValue("$incomeGold", Math.Max(0, incomeGold));
        command.Parameters.AddWithValue("$expenseGold", Math.Max(0, expenseGold));
        command.Parameters.AddWithValue("$marker", $"聊天结算扫描：{sourceId}");
        command.Parameters.AddWithValue("$incomeSource", sourceId.Contains(":chat-money:", StringComparison.Ordinal) ? "其他收入" : "副本收入");
        command.Parameters.AddWithValue("$scanSource", "聊天");
        return command.ExecuteNonQuery();
    }

    public IReadOnlyList<LedgerEntryRecord> GetEntries(long? profileId = null, int limit = 200)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = profileId is null
            ? """
              SELECT id, date, gameplay, raid_name, boss_name, character_key, character_name, server,
                     profile_id, entry_type, gold, drop_count, drop_details, rare_drop, note, income_source, scan_source
              FROM ledger_entries
              ORDER BY date DESC, id DESC
              LIMIT $limit;
              """
            : """
              SELECT id, date, gameplay, raid_name, boss_name, character_key, character_name, server,
                     profile_id, entry_type, gold, drop_count, drop_details, rare_drop, note, income_source, scan_source
              FROM ledger_entries
              WHERE profile_id = $profileId
              ORDER BY date DESC, id DESC
              LIMIT $limit;
              """;
        command.Parameters.AddWithValue("$limit", limit);
        if (profileId is not null)
        {
            command.Parameters.AddWithValue("$profileId", profileId.Value);
        }

        using var reader = command.ExecuteReader();
        var result = new List<LedgerEntryRecord>();
        while (reader.Read())
        {
            result.Add(ReadEntry(reader));
        }

        return result;
    }

    public LedgerOverview GetOverview(long? profileId = null, DateTime? since = null)
    {
        var entries = GetEntries(profileId, 5000)
            .Where(entry => since is null || entry.Date >= since.Value)
            .ToList();
        var income = entries.Where(entry => entry.EntryType == LedgerEntryType.Income).Sum(entry => entry.Gold);
        var expense = entries.Where(entry => entry.EntryType == LedgerEntryType.Expense).Sum(entry => entry.Gold);
        var topCharacter = entries
            .GroupBy(entry => entry.CharacterName)
            .OrderByDescending(group => group.Sum(entry => entry.EntryType == LedgerEntryType.Income ? entry.Gold : -entry.Gold))
            .Select(group => group.Key)
            .FirstOrDefault() ?? "暂无";
        var topRaid = entries
            .GroupBy(entry => entry.RaidName)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .FirstOrDefault() ?? "暂无";

        return new LedgerOverview(
            income,
            expense,
            income - expense,
            entries.Count,
            entries.Sum(entry => entry.DropCount),
            entries.Count(entry => !string.IsNullOrWhiteSpace(entry.RareDrop)),
            topCharacter,
            topRaid);
    }

    public BossLockoutRecord MarkBossCleared(string characterKey, string raidName, string bossName, DateTime clearedAt)
    {
        var resetAt = RaidBossCatalog.GetNextReset(clearedAt, raidName);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO boss_lockouts(character_key, raid_name, boss_name, cleared_at, reset_at)
            VALUES($key, $raid, $boss, $clearedAt, $resetAt)
            ON CONFLICT(character_key, raid_name, boss_name) DO UPDATE SET
                cleared_at = excluded.cleared_at,
                reset_at = excluded.reset_at;
            SELECT id FROM boss_lockouts
            WHERE character_key = $key AND raid_name = $raid AND boss_name = $boss;
            """;
        command.Parameters.AddWithValue("$key", characterKey);
        command.Parameters.AddWithValue("$raid", raidName);
        command.Parameters.AddWithValue("$boss", bossName);
        command.Parameters.AddWithValue("$clearedAt", clearedAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$resetAt", resetAt.ToString("O", CultureInfo.InvariantCulture));
        var id = (long)command.ExecuteScalar()!;
        return new BossLockoutRecord(id, characterKey, raidName, bossName, clearedAt, resetAt);
    }

    public IReadOnlyList<BossLockoutRecord> GetLockouts(string? characterKey = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = string.IsNullOrWhiteSpace(characterKey)
            ? """
              SELECT id, character_key, raid_name, boss_name, cleared_at, reset_at
              FROM boss_lockouts
              WHERE reset_at > $now
              ORDER BY reset_at, raid_name, boss_name;
              """
            : """
              SELECT id, character_key, raid_name, boss_name, cleared_at, reset_at
              FROM boss_lockouts
              WHERE character_key = $key AND reset_at > $now
              ORDER BY reset_at, raid_name, boss_name;
              """;
        command.Parameters.AddWithValue("$now", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(characterKey))
        {
            command.Parameters.AddWithValue("$key", characterKey);
        }

        using var reader = command.ExecuteReader();
        var result = new List<BossLockoutRecord>();
        while (reader.Read())
        {
            result.Add(new BossLockoutRecord(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                ParseDate(reader.GetString(4)),
                ParseDate(reader.GetString(5))));
        }

        return result;
    }

    public void DeleteLockout(string characterKey, string raidName, string bossName)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM boss_lockouts
            WHERE character_key = $key AND raid_name = $raid AND boss_name = $boss;
            """;
        command.Parameters.AddWithValue("$key", characterKey);
        command.Parameters.AddWithValue("$raid", raidName);
        command.Parameters.AddWithValue("$boss", bossName);
        command.ExecuteNonQuery();
    }

    private void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS ledger_entries (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                date TEXT NOT NULL,
                gameplay TEXT NOT NULL,
                raid_name TEXT NOT NULL,
                boss_name TEXT NOT NULL,
                character_key TEXT NOT NULL,
                character_name TEXT NOT NULL,
                server TEXT NOT NULL,
                profile_id INTEGER NULL,
                entry_type TEXT NOT NULL,
                gold REAL NOT NULL,
                drop_count INTEGER NOT NULL DEFAULT 0,
                drop_details TEXT NOT NULL DEFAULT '',
                rare_drop TEXT NOT NULL,
                note TEXT NOT NULL,
                income_source TEXT NOT NULL DEFAULT '',
                scan_source TEXT NOT NULL DEFAULT ''
            );

            CREATE TABLE IF NOT EXISTS raid_sessions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                date TEXT NOT NULL,
                raid_name TEXT NOT NULL,
                difficulty TEXT NOT NULL,
                total_income REAL NOT NULL,
                total_expense REAL NOT NULL,
                subsidy REAL NOT NULL,
                participant_count INTEGER NOT NULL,
                note TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS boss_lockouts (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                character_key TEXT NOT NULL,
                raid_name TEXT NOT NULL,
                boss_name TEXT NOT NULL,
                cleared_at TEXT NOT NULL,
                reset_at TEXT NOT NULL,
                UNIQUE(character_key, raid_name, boss_name)
            );

            CREATE TABLE IF NOT EXISTS ignored_ledger_sources (
                profile_id INTEGER NOT NULL,
                source_id TEXT NOT NULL,
                PRIMARY KEY(profile_id, source_id)
            );

            CREATE TABLE IF NOT EXISTS pending_ledger_candidates (
                profile_id INTEGER NOT NULL,
                source_id TEXT NOT NULL,
                record_json TEXT NOT NULL,
                raid_name TEXT NOT NULL,
                income_gold REAL NOT NULL,
                expense_gold REAL NOT NULL,
                special_drop TEXT NOT NULL DEFAULT '',
                updated_at TEXT NOT NULL,
                PRIMARY KEY(profile_id, source_id)
            );
            """;
        command.ExecuteNonQuery();
        EnsureColumn(connection, "ledger_entries", "drop_count", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, "ledger_entries", "drop_details", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "ledger_entries", "income_source", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "ledger_entries", "scan_source", "TEXT NOT NULL DEFAULT ''");
        using var migrateLabels = connection.CreateCommand();
        migrateLabels.CommandText = """
            UPDATE ledger_entries
            SET scan_source = CASE
                    WHEN instr(note, ':chat:') > 0 OR instr(note, ':chat-money:') > 0 THEN '聊天'
                    ELSE '手动'
                END
            WHERE scan_source = '';

            UPDATE ledger_entries
            SET income_source = CASE
                    WHEN instr(note, ':chat-money:') > 0 THEN '其他'
                    WHEN instr(note, ':chat:') > 0 THEN '副本收入'
                    ELSE '其他'
                END
            WHERE entry_type = 'Income' AND income_source = '';
            """;
        migrateLabels.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        connection.Open();
        return connection;
    }

    private static LedgerEntryRecord ReadEntry(SqliteDataReader reader) =>
        new(
            reader.GetInt64(0),
            ParseDate(reader.GetString(1)),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetString(6),
            reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetInt64(8),
            Enum.TryParse<LedgerEntryType>(reader.GetString(9), out var entryType) ? entryType : LedgerEntryType.Income,
            reader.GetDecimal(10),
            reader.GetInt32(11),
            reader.GetString(12),
            reader.GetString(13),
            reader.GetString(14),
            reader.GetString(15),
            reader.GetString(16));

    private static void EnsureColumn(SqliteConnection connection, string table, string column, string definition)
    {
        using var read = connection.CreateCommand();
        read.CommandText = $"PRAGMA table_info({table});";
        using var reader = read.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        reader.Close();
        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }

    private static DateTime ParseDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result)
            ? result
            : DateTime.Now;
}
