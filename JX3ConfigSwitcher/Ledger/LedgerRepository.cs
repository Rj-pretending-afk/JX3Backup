using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Ledger;

public sealed class LedgerRepository
{
    private readonly string _databasePath;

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
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ledger_entries(
                date, gameplay, raid_name, boss_name, character_key, character_name, server,
                profile_id, entry_type, gold, rare_drop, note)
            VALUES($date, $gameplay, $raid, $boss, $key, $characterName, $server,
                $profileId, $entryType, $gold, $rareDrop, $note);
            """;
        command.Parameters.AddWithValue("$date", entry.Date.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$gameplay", entry.Gameplay);
        command.Parameters.AddWithValue("$raid", entry.RaidName);
        command.Parameters.AddWithValue("$boss", entry.BossName);
        command.Parameters.AddWithValue("$key", entry.CharacterKey);
        command.Parameters.AddWithValue("$characterName", entry.CharacterName);
        command.Parameters.AddWithValue("$server", entry.Server);
        command.Parameters.AddWithValue("$profileId", (object?)entry.ProfileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$entryType", entry.EntryType.ToString());
        command.Parameters.AddWithValue("$gold", entry.Gold);
        command.Parameters.AddWithValue("$rareDrop", entry.RareDrop);
        command.Parameters.AddWithValue("$note", entry.Note);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<LedgerEntryRecord> GetEntries(long? profileId = null, int limit = 200)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = profileId is null
            ? """
              SELECT id, date, gameplay, raid_name, boss_name, character_key, character_name, server,
                     profile_id, entry_type, gold, rare_drop, note
              FROM ledger_entries
              ORDER BY date DESC, id DESC
              LIMIT $limit;
              """
            : """
              SELECT id, date, gameplay, raid_name, boss_name, character_key, character_name, server,
                     profile_id, entry_type, gold, rare_drop, note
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
            entries.Count(entry => !string.IsNullOrWhiteSpace(entry.RareDrop)),
            topCharacter,
            topRaid);
    }

    public BossLockoutRecord MarkBossCleared(string characterKey, string raidName, string bossName, DateTime clearedAt)
    {
        var resetAt = RaidBossCatalog.GetWeeklyReset(clearedAt);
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
              ORDER BY reset_at, raid_name, boss_name;
              """
            : """
              SELECT id, character_key, raid_name, boss_name, cleared_at, reset_at
              FROM boss_lockouts
              WHERE character_key = $key
              ORDER BY reset_at, raid_name, boss_name;
              """;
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
                rare_drop TEXT NOT NULL,
                note TEXT NOT NULL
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
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath}");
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
            reader.GetString(11),
            reader.GetString(12));

    private static DateTime ParseDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result)
            ? result
            : DateTime.Now;
}
