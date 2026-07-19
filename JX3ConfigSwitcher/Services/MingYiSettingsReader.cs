using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Services;

public sealed record MingYiSetting(string Key, MingYiLuaValue Value, string? Version);

public sealed class MingYiSettingsReader
{
    private readonly MingYiLuaValueReader _valueReader;

    public MingYiSettingsReader(MingYiLuaValueReader? valueReader = null)
    {
        _valueReader = valueReader ?? new MingYiLuaValueReader();
    }

    public IReadOnlyList<MingYiSetting> ReadDatabase(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath))
        {
            return Array.Empty<MingYiSetting>();
        }

        var settings = new List<MingYiSetting>();
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };

        using var connection = new SqliteConnection(builder.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, value FROM data ORDER BY key";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var key = reader.GetString(0);
            var encoded = (byte[])reader.GetValue(1);
            var root = _valueReader.Read(encoded);
            if (root is MingYiLuaTable wrapper && wrapper.FindStringKey("d") is { } value)
            {
                var version = (wrapper.FindStringKey("v") as MingYiLuaString)?.Value;
                settings.Add(new MingYiSetting(key, value, version));
            }
            else
            {
                settings.Add(new MingYiSetting(key, root, null));
            }
        }

        return settings;
    }
}
