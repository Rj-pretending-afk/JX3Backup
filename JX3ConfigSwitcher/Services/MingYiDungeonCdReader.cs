using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Services;

/// <summary>
/// 一个角色在茗伊 dungeon_stat.v3.db 里的一行：某个副本地图(MapId)下逐个 boss 的通关状态。
/// MapId 是茗伊内部的数字编号，不直接等于副本名字——需要靠 <see cref="DungeonMapNameStore"/>
/// 做一次性人工命名后才能对应到 <c>RaidBossCatalog</c> 的副本/boss 名称（绝不能凭空猜编号对应
/// 哪个副本：猜错会让"已打/未打"这种直接影响用户是否进本的信息显示错误）。
/// </summary>
public sealed record DungeonCdRow(
    string Account,
    string Region,
    string Server,
    string CharacterName,
    int MapId,
    IReadOnlyList<bool> BossCleared,
    DateTime UpdatedAt);

/// <summary>
/// 读取茗伊插件的"秘境统计"库（interface/my#data/*!all-users@*/userdata/role_statistics/dungeon_stat.v3.db），
/// 拿到每个角色在每个副本地图下逐 boss 的通关状态（用于账本"本周 CD"自动导入）。
/// 只读、不修改茗伊的数据；打开前先拷到临时文件，避免游戏或茗伊正持有文件锁时读取失败。
/// </summary>
public sealed class MingYiDungeonCdReader
{
    // ["mapId"] = { bool, bool, ... } 这种 Lua 风格数组；行内允许出现别的非布尔字段（这里只提取
    // 布尔数组，遇到不认识的格式直接跳过那一条，不强行猜测）。
    private static readonly Regex EntryPattern = new(
        @"\[(?<map>\d+)\]\s*=\s*\{(?<body>[^{}]*)\}",
        RegexOptions.Compiled);

    /// <summary>在给定的 JX3 游戏根目录（GameScanner.FindGameRoots 返回的那种根）下找 dungeon_stat.v3.db。</summary>
    public static string? FindDatabasePath(string gameRoot)
    {
        if (string.IsNullOrWhiteSpace(gameRoot) || !Directory.Exists(gameRoot))
        {
            return null;
        }

        // 茗伊的 interface\my#data 不一定就在传入根目录的正下方——JX3 通常还隔着一层地区/客户端
        // 目录（实际路径形如 …\bin\zhcn_hd\interface\my#data，中间有 zhcn_hd）。所以从根目录做一次
        // 有界的向下搜索找到 my#data，而不是写死 gameRoot\interface\my#data（那样 zhcn_hd 一夹就找不到）。
        foreach (var searchRoot in EnumerateSearchRoots(gameRoot))
        {
            foreach (var myDataRoot in FindMyDataDirectories(searchRoot, maxDepth: 5))
            {
                foreach (var editionDir in SafeDirectories(myDataRoot)
                             .Where(path => Path.GetFileName(path).StartsWith("!all-users@", StringComparison.OrdinalIgnoreCase)))
                {
                    var candidate = Path.Combine(editionDir, "userdata", "role_statistics", "dungeon_stat.v3.db");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> EnumerateSearchRoots(string path)
    {
        var current = new DirectoryInfo(path);
        for (var depth = 0; current is not null && depth < 5; depth++, current = current.Parent)
        {
            if (current.Parent is null)
            {
                yield break; // 不从盘符根开始递归搜索。
            }

            yield return current.FullName;
        }
    }

    // 有界 BFS 找名为 my#data 的目录：可能被 zhcn_hd 之类地区目录夹在中间。为了快，不往那些明显
    // 无关且巨大的目录里钻（userdata 有几百个角色目录、Pakv4/Temp 是资源包），并且找到 my#data 后
    // 不再往它内部继续找。interface\my#data 优先返回。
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
                    continue; // my#data 内部不用再往下找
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

    public IReadOnlyList<DungeonCdRow> ReadAll(string gameRoot)
    {
        var dbPath = FindDatabasePath(gameRoot);
        if (dbPath is null)
        {
            return Array.Empty<DungeonCdRow>();
        }

        return ReadFromDatabase(dbPath);
    }

    public static bool MatchesCharacter(DungeonCdRow row, string account, string characterName)
    {
        if (!string.Equals(row.Account, account, StringComparison.OrdinalIgnoreCase)) return false;
        var scannedName = row.CharacterName.Trim();
        var serverSuffix = $"·{row.Server.Trim()}";
        if (scannedName.EndsWith(serverSuffix, StringComparison.OrdinalIgnoreCase))
            scannedName = scannedName[..^serverSuffix.Length].Trim();
        return string.Equals(scannedName, characterName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<DungeonCdRow> ReadFromDatabase(string dbPath)
    {
        // 游戏/茗伊可能正持有这个文件——先拷到临时文件只读打开，不碰原文件、不因为占用而读取失败。
        var tempPath = Path.Combine(Path.GetTempPath(), $"couchpotato-dungeon-{Guid.NewGuid():N}.db");
        try
        {
            File.Copy(dbPath, tempPath, overwrite: true);
            CopySqliteSidecar(dbPath, tempPath, "-wal");
            CopySqliteSidecar(dbPath, tempPath, "-shm");
        }
        catch
        {
            return Array.Empty<DungeonCdRow>();
        }

        try
        {
            using var connection = new SqliteConnection($"Data Source={tempPath};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT account, region, server, name, progress_info, time FROM DungeonInfo;";
            using var reader = command.ExecuteReader();

            var rows = new List<DungeonCdRow>();
            while (reader.Read())
            {
                var account = reader.GetString(0);
                var region = reader.GetString(1);
                var server = reader.GetString(2);
                var characterName = reader.GetString(3);
                var progressInfo = reader.GetString(4);
                var updatedAt = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(5)).LocalDateTime;

                foreach (var (mapId, cleared) in ParseProgressInfo(progressInfo))
                {
                    rows.Add(new DungeonCdRow(account, region, server, characterName, mapId, cleared, updatedAt));
                }
            }

            return rows;
        }
        catch
        {
            return Array.Empty<DungeonCdRow>();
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
                // 临时文件删不掉不影响功能，忽略。
            }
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

    /// <summary>
    /// 解析形如 <c>{[586]={false,false,true},[793]={false,false}}</c> 的 Lua 风格文本，
    /// 返回 mapId → 逐 boss 是否已通关。无法识别的条目直接跳过（不抛异常、不猜）。
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<bool>> ParseProgressInfo(string text)
    {
        var result = new Dictionary<int, IReadOnlyList<bool>>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        foreach (Match match in EntryPattern.Matches(text))
        {
            if (!int.TryParse(match.Groups["map"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mapId))
            {
                continue;
            }

            var body = match.Groups["body"].Value;
            var tokens = body.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var values = new List<bool>(tokens.Length);
            var allBoolean = true;
            foreach (var token in tokens)
            {
                if (bool.TryParse(token, out var value))
                {
                    values.Add(value);
                }
                else
                {
                    allBoolean = false;
                    break;
                }
            }

            // 只收纯布尔数组（每个数字对应一个 boss 通关状态）；混了别的类型说明这一条不是我们
            // 认识的格式，跳过而不是硬凑。
            if (allBoolean)
            {
                result[mapId] = values;
            }
        }

        return result;
    }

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
}
