using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using JX3ConfigSwitcher.Models;

namespace JX3ConfigSwitcher.Services;

public sealed class MacroPresetStore
{
    private readonly PortablePaths _paths;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public MacroPresetStore(PortablePaths paths)
    {
        _paths = paths;
    }

    public IReadOnlyList<MacroPresetRecord> Load(long profileId)
    {
        var directory = GetProfileDirectory(profileId);
        if (!Directory.Exists(directory))
        {
            return Array.Empty<MacroPresetRecord>();
        }

        return Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
            .Select(TryRead)
            .Where(record => record is not null && record.ProfileId == profileId)
            .Cast<MacroPresetRecord>()
            .OrderBy(record => record.SectTag)
            .ThenBy(record => record.Name)
            .ToList();
    }

    public MacroPresetRecord Save(MacroPresetRecord record)
    {
        var directory = GetProfileDirectory(record.ProfileId);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{record.Id:N}.json");
        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(record, _jsonOptions));
        File.Move(tempPath, path, true);
        return record;
    }

    public void Delete(MacroPresetRecord record)
    {
        var path = Path.Combine(GetProfileDirectory(record.ProfileId), $"{record.Id:N}.json");
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string GetProfileDirectory(long profileId) => Path.Combine(_paths.MacroPresetDirectory, profileId.ToString());

    private MacroPresetRecord? TryRead(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<MacroPresetRecord>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }
}
