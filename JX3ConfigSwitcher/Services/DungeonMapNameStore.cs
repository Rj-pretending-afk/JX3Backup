using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace JX3ConfigSwitcher.Services;

/// <summary>
/// 茗伊 dungeon_stat.v3.db 里的数字地图编号(MapId) → 用户确认过的副本名字，全局共用一份、持久化。
/// 这张表刻意不内置任何预设猜测——茗伊没有公开的编号对照表，猜错的后果是"已打/未打"这种直接影响
/// 用户要不要进本的信息显示错误，比不显示更糟。第一次遇到没命名过的编号，由账本 UI 让用户从
/// RaidBossCatalog 的副本列表里选一个确认，之后永久记住、不用再选第二次。
/// </summary>
public sealed class DungeonMapNameStore
{
    private static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Couchpotato", "dungeon_map_names.json");

    private readonly string _path;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public DungeonMapNameStore(string? path = null)
    {
        _path = path ?? DefaultPath;
    }

    public IReadOnlyDictionary<int, string> Load()
    {
        if (!File.Exists(_path))
        {
            return new Dictionary<int, string>();
        }

        try
        {
            var json = File.ReadAllText(_path);
            var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
            var result = new Dictionary<int, string>();
            foreach (var (key, value) in raw)
            {
                if (int.TryParse(key, out var mapId))
                {
                    result[mapId] = value;
                }
            }

            return result;
        }
        catch
        {
            return new Dictionary<int, string>();
        }
    }

    public void SetName(int mapId, string raidName)
    {
        var current = new Dictionary<int, string>(Load()) { [mapId] = raidName };
        Save(current);
    }

    private void Save(IReadOnlyDictionary<int, string> mapping)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var raw = new Dictionary<string, string>();
        foreach (var (mapId, name) in mapping)
        {
            raw[mapId.ToString()] = name;
        }

        var tempPath = _path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(raw, _jsonOptions));
        File.Move(tempPath, _path, overwrite: true);
    }
}
