using System;
using System.IO;
using System.Text.Json;

namespace JX3ConfigSwitcher;

/// <summary>
/// 主壳自己的小偏好存储，写在 <c>data/shell-prefs.json</c>。
///
/// 为什么不复用备份器那套 SettingsService/appsettings.json：那个文件被备份器的 ViewModel 同时
/// 持有并整体序列化回写，两个 SettingsService 实例（壳一个、备份器一个）指向同一个 JSON，谁后
/// 保存谁把对方的字段冲掉——壳刚存的"上次 Profile"会被备份器随后一次保存（它内存里那份还是启动
/// 时读到的旧值）覆盖回去。这正是"关掉重开 Profile 不记得"的根因。壳的偏好独占一个文件就彻底
/// 隔离了，备份器再也碰不到。
/// </summary>
public sealed class ShellPrefs
{
    private sealed class Data
    {
        public string? LastProfileName { get; set; }
    }

    private readonly string _path;
    private Data _data = new();

    public ShellPrefs()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "data");
        _path = Path.Combine(dir, "shell-prefs.json");
        Load();
    }

    public string? LastProfileName
    {
        get => _data.LastProfileName;
        set
        {
            if (_data.LastProfileName == value)
            {
                return;
            }
            _data.LastProfileName = value;
            Save();
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(_path)) ?? new Data();
            }
        }
        catch
        {
            _data = new Data();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 存不下就算了，下次还是回到"选第一个 Profile"，不至于崩。
        }
    }
}
