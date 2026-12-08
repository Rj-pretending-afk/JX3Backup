using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using JX3ConfigSwitcher.Models;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Profiles;

public sealed record ShellProfileRecord(long Id, string Name, string SectName, string AccentHex, DateTime CreatedAt);

public sealed record ShellRoleAssignment(
    string CharacterKey,
    long? ProfileId,
    string Account,
    string Server,
    string CharacterName,
    string? Sect,
    string? Kungfu,
    int? EquipmentScore,
    bool IsArchived,
    bool HasProfileOverride,
    DateTime UpdatedAt);

public sealed record ShellAccountAssignment(
    string Account,
    long? ProfileId,
    int RoleCount,
    int ArchivedCount,
    DateTime UpdatedAt);

public sealed class ShellProfileStore
{
    private readonly string _databasePath;

    public ShellProfileStore(string? baseDirectory = null)
    {
        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        var dataDirectory = Path.Combine(root, "data");
        Directory.CreateDirectory(dataDirectory);
        _databasePath = Path.Combine(dataDirectory, "couchpotato.db");
        Initialize();
    }

    public IReadOnlyList<ShellProfileRecord> GetProfiles()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, sect_name, accent_hex, created_at
            FROM shell_profiles
            ORDER BY id;
            """;
        using var reader = command.ExecuteReader();
        var result = new List<ShellProfileRecord>();
        while (reader.Read())
        {
            result.Add(new ShellProfileRecord(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                ParseDate(reader.GetString(4))));
        }

        return result;
    }

    public ShellProfileRecord CreateProfile(string name, string? sectName = null, string? accentHex = null)
    {
        var cleanName = string.IsNullOrWhiteSpace(name) ? "新用户" : name.Trim();
        var menpai = MenpaiPalette.All.FirstOrDefault(item => item.Name == sectName) ?? MenpaiPalette.All[0];
        var hex = string.IsNullOrWhiteSpace(accentHex) ? menpai.Hex : accentHex.Trim();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO shell_profiles(name, sect_name, accent_hex, created_at)
            VALUES($name, $sect, $hex, $createdAt);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$name", cleanName);
        command.Parameters.AddWithValue("$sect", menpai.Name);
        command.Parameters.AddWithValue("$hex", hex);
        command.Parameters.AddWithValue("$createdAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
        var id = (long)command.ExecuteScalar()!;
        return new ShellProfileRecord(id, cleanName, menpai.Name, hex, DateTime.Now);
    }

    public void UpdateProfileTheme(long profileId, string sectName, string accentHex)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE shell_profiles
            SET sect_name = $sect, accent_hex = $hex
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$sect", sectName);
        command.Parameters.AddWithValue("$hex", accentHex);
        command.Parameters.AddWithValue("$id", profileId);
        command.ExecuteNonQuery();
    }

    public void DeleteProfile(long profileId)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var unassign = connection.CreateCommand())
        {
            unassign.Transaction = transaction;
            unassign.CommandText = """
                UPDATE shell_role_assignments
                SET profile_id = NULL,
                    updated_at = $updatedAt
                WHERE profile_id = $id;
                """;
            unassign.Parameters.AddWithValue("$updatedAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            unassign.Parameters.AddWithValue("$id", profileId);
            unassign.ExecuteNonQuery();
        }

        using (var unassignAccounts = connection.CreateCommand())
        {
            unassignAccounts.Transaction = transaction;
            unassignAccounts.CommandText = """
                UPDATE shell_account_assignments
                SET profile_id = NULL,
                    updated_at = $updatedAt
                WHERE profile_id = $id;
                """;
            unassignAccounts.Parameters.AddWithValue("$updatedAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            unassignAccounts.Parameters.AddWithValue("$id", profileId);
            unassignAccounts.ExecuteNonQuery();
        }

        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM shell_profiles WHERE id = $id;";
            delete.Parameters.AddWithValue("$id", profileId);
            delete.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void UpsertRole(CharacterConfig character)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO shell_role_assignments(
                character_key, profile_id, account, server, character_name, sect, kungfu, equipment_score, is_archived, profile_override, updated_at)
            VALUES($key, (SELECT profile_id FROM shell_account_assignments WHERE account = $account), $account, $server, $characterName, $sect, $kungfu, $score, 0, 0, $updatedAt)
            ON CONFLICT(character_key) DO UPDATE SET
                profile_id = CASE
                    WHEN shell_role_assignments.profile_override = 1 THEN shell_role_assignments.profile_id
                    ELSE (SELECT profile_id FROM shell_account_assignments WHERE account = $account)
                END,
                account = excluded.account,
                server = excluded.server,
                character_name = excluded.character_name,
                sect = excluded.sect,
                kungfu = excluded.kungfu,
                equipment_score = excluded.equipment_score,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("$key", character.Key);
        command.Parameters.AddWithValue("$account", character.Account);
        command.Parameters.AddWithValue("$server", character.Server);
        command.Parameters.AddWithValue("$characterName", character.CharacterName);
        command.Parameters.AddWithValue("$sect", (object?)character.Sect ?? DBNull.Value);
        command.Parameters.AddWithValue("$kungfu", (object?)character.Kungfu ?? DBNull.Value);
        command.Parameters.AddWithValue("$score", (object?)character.EquipmentScore ?? DBNull.Value);
        command.Parameters.AddWithValue("$updatedAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    public void DeleteRole(string characterKey)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM shell_role_assignments WHERE character_key = $key;";
        command.Parameters.AddWithValue("$key", characterKey);
        command.ExecuteNonQuery();
    }

    public void SetRoleArchived(string characterKey, bool isArchived)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE shell_role_assignments
            SET is_archived = $archived,
                updated_at = $updatedAt
            WHERE character_key = $key;
            """;
        command.Parameters.AddWithValue("$archived", isArchived ? 1 : 0);
        command.Parameters.AddWithValue("$updatedAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$key", characterKey);
        command.ExecuteNonQuery();
    }

    public void AssignRole(string characterKey, long? profileId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE shell_role_assignments
            SET profile_id = $profileId,
                profile_override = 1,
                updated_at = $updatedAt
            WHERE character_key = $key;
            """;
        command.Parameters.AddWithValue("$profileId", (object?)profileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$updatedAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$key", characterKey);
        command.ExecuteNonQuery();
    }

    public void ResetRoleToAccount(string characterKey)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE shell_role_assignments
            SET profile_id = (SELECT profile_id FROM shell_account_assignments WHERE account = shell_role_assignments.account),
                profile_override = 0,
                updated_at = $updatedAt
            WHERE character_key = $key;
            """;
        command.Parameters.AddWithValue("$updatedAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$key", characterKey);
        command.ExecuteNonQuery();
    }

    public void AssignAccount(string account, long? profileId)
    {
        var cleanAccount = account.Trim();
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO shell_account_assignments(account, profile_id, updated_at)
                VALUES($account, $profileId, $updatedAt)
                ON CONFLICT(account) DO UPDATE SET
                    profile_id = excluded.profile_id,
                    updated_at = excluded.updated_at;
                """;
            command.Parameters.AddWithValue("$account", cleanAccount);
            command.Parameters.AddWithValue("$profileId", (object?)profileId ?? DBNull.Value);
            command.Parameters.AddWithValue("$updatedAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
        }

        using (var updateRoles = connection.CreateCommand())
        {
            updateRoles.Transaction = transaction;
            updateRoles.CommandText = """
                UPDATE shell_role_assignments
                SET profile_id = $profileId,
                    profile_override = 0,
                    updated_at = $updatedAt
                WHERE account = $account AND is_archived = 0;
                """;
            updateRoles.Parameters.AddWithValue("$account", cleanAccount);
            updateRoles.Parameters.AddWithValue("$profileId", (object?)profileId ?? DBNull.Value);
            updateRoles.Parameters.AddWithValue("$updatedAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            updateRoles.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public IReadOnlyList<ShellRoleAssignment> GetAssignments()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT character_key, profile_id, account, server, character_name, sect, kungfu, equipment_score, is_archived, profile_override, updated_at
            FROM shell_role_assignments
            ORDER BY account, server, character_name;
            """;
        using var reader = command.ExecuteReader();
        var result = new List<ShellRoleAssignment>();
        while (reader.Read())
        {
            result.Add(ReadAssignment(reader));
        }

        return result;
    }

    public IReadOnlyList<ShellAccountAssignment> GetAccountAssignments()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                r.account,
                a.profile_id,
                COUNT(r.character_key) AS role_count,
                SUM(CASE WHEN r.is_archived = 1 THEN 1 ELSE 0 END) AS archived_count,
                COALESCE(a.updated_at, MAX(r.updated_at)) AS updated_at
            FROM shell_role_assignments r
            LEFT JOIN shell_account_assignments a ON a.account = r.account
            GROUP BY r.account, a.profile_id, a.updated_at
            ORDER BY r.account;
            """;
        using var reader = command.ExecuteReader();
        var result = new List<ShellAccountAssignment>();
        while (reader.Read())
        {
            result.Add(new ShellAccountAssignment(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetInt64(1),
                Convert.ToInt32(reader.GetInt64(2)),
                reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetInt64(3)),
                ParseDate(reader.GetString(4))));
        }

        return result;
    }

    public IReadOnlySet<string> GetCharacterKeysForProfileName(string profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.character_key
            FROM shell_role_assignments r
            JOIN shell_profiles p ON p.id = r.profile_id
            WHERE p.name = $name AND r.is_archived = 0;
            """;
        command.Parameters.AddWithValue("$name", profileName.Trim());
        using var reader = command.ExecuteReader();
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    private static ShellRoleAssignment ReadAssignment(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetInt64(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetInt32(7),
            !reader.IsDBNull(8) && reader.GetInt32(8) != 0,
            !reader.IsDBNull(9) && reader.GetInt32(9) != 0,
            ParseDate(reader.GetString(10)));

    private void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS shell_profiles (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL UNIQUE,
                sect_name TEXT NOT NULL,
                accent_hex TEXT NOT NULL,
                created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS shell_role_assignments (
                character_key TEXT PRIMARY KEY,
                profile_id INTEGER NULL REFERENCES shell_profiles(id) ON DELETE SET NULL,
                account TEXT NOT NULL,
                server TEXT NOT NULL,
                character_name TEXT NOT NULL,
                sect TEXT NULL,
                kungfu TEXT NULL,
                equipment_score INTEGER NULL,
                is_archived INTEGER NOT NULL DEFAULT 0,
                profile_override INTEGER NOT NULL DEFAULT 0,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS shell_account_assignments (
                account TEXT PRIMARY KEY,
                profile_id INTEGER NULL REFERENCES shell_profiles(id) ON DELETE SET NULL,
                updated_at TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
        EnsureColumn(connection, "shell_role_assignments", "is_archived", "INTEGER NOT NULL DEFAULT 0");
        EnsureRoleProfileOverrideColumn(connection);

        if (GetProfileCount(connection) == 0)
        {
            var defaultMenpai = MenpaiPalette.All[0];
            using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO shell_profiles(name, sect_name, accent_hex, created_at)
                VALUES($name, $sect, $hex, $createdAt);
                """;
            insert.Parameters.AddWithValue("$name", "默认用户");
            insert.Parameters.AddWithValue("$sect", defaultMenpai.Name);
            insert.Parameters.AddWithValue("$hex", defaultMenpai.Hex);
            insert.Parameters.AddWithValue("$createdAt", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            insert.ExecuteNonQuery();
        }
    }

    private static void EnsureRoleProfileOverrideColumn(SqliteConnection connection)
    {
        if (HasColumn(connection, "shell_role_assignments", "profile_override"))
        {
            return;
        }

        using (var alter = connection.CreateCommand())
        {
            alter.CommandText = "ALTER TABLE shell_role_assignments ADD COLUMN profile_override INTEGER NOT NULL DEFAULT 0;";
            alter.ExecuteNonQuery();
        }

        // Preserve assignments that were already intentionally different from the account default.
        using var migrate = connection.CreateCommand();
        migrate.CommandText = """
            UPDATE shell_role_assignments
            SET profile_override = 1
            WHERE profile_id IS NOT NULL
              AND (NOT EXISTS (
                    SELECT 1 FROM shell_account_assignments a
                    WHERE a.account = shell_role_assignments.account)
                   OR profile_id IS NOT (
                    SELECT a.profile_id FROM shell_account_assignments a
                    WHERE a.account = shell_role_assignments.account));
            """;
        migrate.ExecuteNonQuery();
    }

    private static bool HasColumn(SqliteConnection connection, string table, string column)
    {
        using var read = connection.CreateCommand();
        read.CommandText = $"PRAGMA table_info({table});";
        using var reader = read.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath};Pooling=False");
        connection.Open();
        return connection;
    }

    private static long GetProfileCount(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM shell_profiles;";
        return (long)command.ExecuteScalar()!;
    }

    private static void EnsureColumn(SqliteConnection connection, string table, string column, string definition)
    {
        if (HasColumn(connection, table, column)) return;

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }

    private static DateTime ParseDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var result)
            ? result
            : DateTime.Now;
}
