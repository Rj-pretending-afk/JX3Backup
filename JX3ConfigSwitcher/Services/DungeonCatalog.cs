using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace JX3ConfigSwitcher.Services;

/// <summary>
/// 一张副本地图的权威信息：茗伊 progress_info 里的 MapId 对应的资料片 / 副本名 / 难度 / boss 名单。
/// 数据来自 jx3box 官方开源数据（fb_map.json），mapId、难度、boss 数都跟茗伊导出的编号严丝合缝
/// （用真实数据对齐过 boss 数量），所以不用再让用户手动给每个编号命名。
/// </summary>
public sealed record DungeonMapInfo(int MapId, string Expansion, string Raid, string Mode, IReadOnlyList<string> Bosses)
{
    /// <summary>副本+难度的显示/存储标签，例如 "阆风悬城·25人英雄"。10 人普通也带上难度，保持一致可区分。</summary>
    public string Label => string.IsNullOrWhiteSpace(Mode) ? Raid : $"{Raid}·{Mode}";
}

/// <summary>一个赛季（资料片）下的一个团队副本+难度：用于"按赛季列出全部团队副本"的 CD 总览。</summary>
public sealed record DungeonRaidMode(string Raid, string Mode, string Label, IReadOnlyList<string> Bosses);

/// <summary>资料片目录。Order 是版本顺序，不是角色等级；数值压缩后的等级不可用于判断新旧。</summary>
public sealed record DungeonSeason(string Name, int Order, IReadOnlyList<DungeonRaidMode> TeamRaids)
{
    public int Level { get; init; }
}

/// <summary>
/// 副本地图目录：mapId → <see cref="DungeonMapInfo"/>。本地缓存与内嵌快照合并，
/// 避免旧缓存遮住新版地图。格式跟 jx3box fb_map.json 完全一致，所以
/// 内嵌快照和联网下载的是同一种结构、可以直接替换。
/// </summary>
public sealed class DungeonCatalog
{
    public const string CurrentSeasonName = "苍生铸世";
    public static readonly DateTime CurrentSeasonStartedAt = new(2026, 10, 29);
    // jx3box 官方开源数据仓库里的副本地图表（资料片→副本→maps[{map_id,mode}]+boss[]）。
    private const string SourceUrl = "https://raw.githubusercontent.com/JX3BOX/jx3box-data/master/data/fb/fb_map.json";

    private readonly Dictionary<int, DungeonMapInfo> _byMapId;
    private readonly Dictionary<string, IReadOnlyList<string>> _bossesByLabel;
    private readonly IReadOnlyList<DungeonSeason> _seasons;

    private DungeonCatalog(Dictionary<int, DungeonMapInfo> byMapId, IReadOnlyList<DungeonSeason> seasons)
    {
        _byMapId = byMapId;
        _seasons = seasons;
        _bossesByLabel = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in byMapId.Values)
        {
            // 同一 label（副本+难度）可能对应多个 mapId（不同大区/客户端），boss 名单一致，后者覆盖无妨。
            _bossesByLabel[info.Label] = info.Bosses;
        }
    }

    public int Count => _byMapId.Count;
    public IReadOnlyCollection<DungeonMapInfo> Maps => _byMapId.Values;

    /// <summary>按赛季（资料片）分好的团队副本(10/25人)列表，越新的赛季排越前，用于"按赛季"CD 总览。</summary>
    public IReadOnlyList<DungeonSeason> Seasons => _seasons;

    public bool TryGet(int mapId, out DungeonMapInfo info) => _byMapId.TryGetValue(mapId, out info!);

    /// <summary>是不是有每周 CD 的团队副本难度（含 10 人 / 25 人各档），5 人/3 人/1 人秘境和试炼不算。</summary>
    public static bool IsTeamMode(string mode) =>
        mode.Contains("10人", StringComparison.Ordinal) || mode.Contains("25人", StringComparison.Ordinal);

    /// <summary>
    /// 苍生铸世正式服已开放的团队秘境。旧团本仍保留在全部视角与历史记录中。
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultViewLabels = new[]
    {
        "洛阳之战·10人普通",
        "洛阳之战·25人普通",
        "洛阳之战·25人英雄",
    };

    private static readonly HashSet<string> DefaultViewLabelSet = new(DefaultViewLabels, StringComparer.Ordinal);

    /// <summary>这个副本+难度在不在"默认视角"的清单里。</summary>
    public static bool IsDefaultViewMode(string raid, string mode) =>
        DefaultViewLabelSet.Contains(string.IsNullOrWhiteSpace(mode) ? raid : $"{raid}·{mode}");

    // 副本 → 单字简称（横轴列头用）。缚罪之渊=弓月城的挑战(独立本)；元心殿=阆风的挑战(独立本)。
    private static readonly Dictionary<string, string> RaidAbbrev = new(StringComparer.Ordinal)
    {
        ["洛阳之战"] = "洛",
        ["阆风悬城"] = "阆",
        ["阆风悬城·元心殿"] = "阆",
        ["会战弓月城"] = "弓",
        ["缚罪之渊"] = "缚",
        ["空城殿"] = "空",
        ["太极宫"] = "太",
        ["一之窟"] = "一",
        ["冷龙峰"] = "冷",
        ["九老洞"] = "九",
        ["武狱黑牢"] = "武",
        ["西津渡"] = "西",
        ["河阳之战"] = "河",
        ["雷域大泽"] = "雷",
        ["达摩洞"] = "达",
        ["白帝江关"] = "白",
    };

    /// <summary>副本简称：已知的用固定单字，未知的退回副本名首字。</summary>
    public static string AbbreviateRaid(string raid) =>
        RaidAbbrev.TryGetValue(raid, out var abbrev) ? abbrev
        : string.IsNullOrEmpty(raid) ? "?" : raid[..1];

    /// <summary>难度后缀：10 人不写后缀，25 人普通=n，英雄=h，挑战=m。</summary>
    public static string ModeSuffix(string mode)
    {
        if (mode.Contains("挑战", StringComparison.Ordinal))
        {
            return "m";
        }

        if (mode.Contains("英雄", StringComparison.Ordinal))
        {
            return "h";
        }

        if (mode.Contains("25人", StringComparison.Ordinal))
        {
            return "n";
        }

        return string.Empty; // 10 人普通
    }

    /// <summary>横轴列头的短标签，如 阆 / 阆n / 阆h / 阆m / 弓h / 冷。</summary>
    public static string ColumnLabel(string raid, string mode) => AbbreviateRaid(raid) + ModeSuffix(mode);

    /// <summary>按 label（副本·难度）找团队副本档；找不到返回 null。</summary>
    public DungeonRaidMode? FindTeamRaid(string label)
    {
        foreach (var season in _seasons)
        {
            foreach (var raid in season.TeamRaids)
            {
                if (string.Equals(raid.Label, label, StringComparison.Ordinal))
                {
                    return raid;
                }
            }
        }

        return null;
    }

    /// <summary>按副本+难度标签拿完整 boss 名单（用于渲染包含"未打"在内的全部圆点）。未收录返回 null。</summary>
    public IReadOnlyList<string>? BossesForLabel(string label) =>
        _bossesByLabel.TryGetValue(label, out var bosses) ? bosses : null;

    /// <summary>联网更新写入的本地缓存路径。</summary>
    public static string CachePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Couchpotato",
        "fb_map.json");

    /// <summary>缓存覆盖同编号数据，新内嵌地图不会丢失；缓存损坏时退回内嵌快照。</summary>
    public static DungeonCatalog Load()
    {
        var embedded = LoadEmbedded();
        try
        {
            if (File.Exists(CachePath))
            {
                var cached = Parse(File.ReadAllText(CachePath));
                if (cached.Count > 0)
                {
                    return Merge(embedded, cached);
                }
            }
        }
        catch
        {
            // 缓存坏了就当没有，用内嵌快照。
        }

        return embedded;
    }

    /// <summary>缓存覆盖同编号数据，但不能让旧缓存抹掉新版内嵌的地图与赛季。</summary>
    public static DungeonCatalog Merge(DungeonCatalog embedded, DungeonCatalog cached)
    {
        var maps = new Dictionary<int, DungeonMapInfo>(embedded._byMapId);
        foreach (var entry in cached._byMapId)
        {
            maps[entry.Key] = entry.Value;
        }

        var seasons = embedded.Seasons.Concat(cached.Seasons)
            .GroupBy(season => season.Name, StringComparer.Ordinal)
            .Select(group => new DungeonSeason(group.Key, group.Max(season => season.Order),
                group.SelectMany(season => season.TeamRaids)
                    .GroupBy(raid => raid.Label, StringComparer.Ordinal)
                    .Select(raids => raids.Last()).ToList())
                { Level = group.Last().Level })
            .OrderByDescending(season => season.Order)
            .ToList();
        return new DungeonCatalog(maps, seasons);
    }

    private static DungeonCatalog LoadEmbedded()
    {
        try
        {
            var assembly = typeof(DungeonCatalog).Assembly;
            var resourceName = assembly.GetManifestResourceNames()
                .FirstOrDefault(name => name.EndsWith("fb_map.json", StringComparison.OrdinalIgnoreCase));
            if (resourceName is null)
            {
                return Empty();
            }

            using var stream = assembly.GetManifestResourceStream(resourceName)!;
            using var readerStream = new StreamReader(stream);
            return Parse(readerStream.ReadToEnd());
        }
        catch
        {
            return Empty();
        }
    }

    private static DungeonCatalog Empty() =>
        new(new Dictionary<int, DungeonMapInfo>(), Array.Empty<DungeonSeason>());

    /// <summary>解析 jx3box fb_map.json：{ 资料片: { name, level, dungeon: { 副本: { name, maps:[{map_id,mode}], boss:[...] } } } }。</summary>
    public static DungeonCatalog Parse(string json)
    {
        var byMapId = new Dictionary<int, DungeonMapInfo>();
        var seasons = new List<DungeonSeason>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return Empty();
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return Empty();
        }

        foreach (var expansion in document.RootElement.EnumerateObject())
        {
            var expansionElement = expansion.Value;
            if (expansionElement.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var expansionName = expansionElement.TryGetProperty("name", out var expName) && expName.ValueKind == JsonValueKind.String
                ? expName.GetString() ?? expansion.Name
                : expansion.Name;

            var level = 0;
            if (expansionElement.TryGetProperty("level", out var levelElement))
            {
                var levelText = levelElement.ValueKind == JsonValueKind.String ? levelElement.GetString() : levelElement.GetRawText();
                int.TryParse(levelText, out level);
            }

            if (!expansionElement.TryGetProperty("dungeon", out var dungeons) || dungeons.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            // 本赛季的团队副本(10/25人)按 json 顺序收集，同一 label（副本+难度）只留一次。
            var teamRaids = new List<DungeonRaidMode>();
            var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var dungeon in dungeons.EnumerateObject())
            {
                var dungeonElement = dungeon.Value;
                if (dungeonElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var raidName = dungeonElement.TryGetProperty("name", out var rn) && rn.ValueKind == JsonValueKind.String
                    ? rn.GetString() ?? dungeon.Name
                    : dungeon.Name;

                var bosses = new List<string>();
                if (dungeonElement.TryGetProperty("boss", out var bossList) && bossList.ValueKind == JsonValueKind.Array)
                {
                    foreach (var boss in bossList.EnumerateArray())
                    {
                        if (boss.ValueKind == JsonValueKind.String)
                        {
                            bosses.Add(boss.GetString()!);
                        }
                    }
                }

                if (!dungeonElement.TryGetProperty("maps", out var maps) || maps.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var map in maps.EnumerateArray())
                {
                    if (map.ValueKind != JsonValueKind.Object || !map.TryGetProperty("map_id", out var mapIdElement))
                    {
                        continue;
                    }

                    var mapIdText = mapIdElement.ValueKind == JsonValueKind.String
                        ? mapIdElement.GetString()
                        : mapIdElement.GetRawText();
                    if (!int.TryParse(mapIdText, out var mapId))
                    {
                        continue;
                    }

                    var mode = map.TryGetProperty("mode", out var modeElement) && modeElement.ValueKind == JsonValueKind.String
                        ? modeElement.GetString() ?? string.Empty
                        : string.Empty;

                    var info = new DungeonMapInfo(mapId, expansionName, raidName, mode, bosses);
                    byMapId[mapId] = info;

                    if (IsTeamMode(mode) && seenLabels.Add(info.Label))
                    {
                        teamRaids.Add(new DungeonRaidMode(raidName, mode, info.Label, bosses));
                    }
                }
            }

            if (teamRaids.Count > 0)
            {
                // 50级重构后比130级更新；兼容未带版本排序字段的旧缓存与上游数据。
                var order = expansionName == "苍生铸世" ? 20261029 : level;
                if (expansionElement.TryGetProperty("release_order", out var releaseOrder)
                    && releaseOrder.ValueKind == JsonValueKind.Number
                    && releaseOrder.TryGetInt32(out var explicitOrder))
                {
                    order = explicitOrder;
                }
                seasons.Add(new DungeonSeason(expansionName, order, teamRaids) { Level = level });
            }
        }

        // 资料片顺序与角色等级独立，避免等级压缩后新版本沉底。
        seasons.Sort((a, b) => b.Order.CompareTo(a.Order));
        return new DungeonCatalog(byMapId, seasons);
    }

    /// <summary>联网从 jx3box 拉最新副本数据写入本地缓存。下载/解析失败不动原有数据，返回失败原因。</summary>
    public static async Task<(bool Ok, int Count, string Message)> UpdateFromNetworkAsync()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.Add("User-Agent", "Couchpotato-Ledger");
            var json = await client.GetStringAsync(SourceUrl).ConfigureAwait(false);

            var parsed = Parse(json);
            if (parsed.Count == 0)
            {
                return (false, 0, "下载到的副本数据为空或格式不对，已保留原有数据。");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            File.WriteAllText(CachePath, json);
            return (true, parsed.Count, $"已联网更新副本数据：{parsed.Count} 个副本地图（来自 jx3box）。");
        }
        catch (Exception ex)
        {
            return (false, 0, $"联网更新副本数据失败：{ex.Message}");
        }
    }
}
