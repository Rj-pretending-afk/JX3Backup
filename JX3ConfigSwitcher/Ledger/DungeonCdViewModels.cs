using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace JX3ConfigSwitcher.Ledger;

/// <summary>Boss CD 总览的显示视角：默认（当前版本值得打的清单）/ 全部团队副本 / 只看本周打过的。</summary>
public enum ProfileCdScope
{
    Default,
    All,
    ClearedOnly
}

/// <summary>
/// 茗伊数据里出现了一个还没人工命名过的副本编号（MapId）。展示给用户在"记录击杀"旁边选一个
/// 真实副本名字确认一次；确认后永久记住（DungeonMapNameStore），不用再选第二次。
/// </summary>
public sealed partial class UnnamedDungeonMapViewModel : ObservableObject
{
    public UnnamedDungeonMapViewModel(int mapId, int bossCount, IReadOnlyList<string> sampleCharacters)
    {
        MapId = mapId;
        BossCount = bossCount;
        SampleCharacters = string.Join("、", sampleCharacters.Take(3));
    }

    public int MapId { get; }
    public int BossCount { get; }
    public string SampleCharacters { get; }
    public string Summary => $"编号 {MapId} · {BossCount} 个目标 · 角色示例：{SampleCharacters}";

    [ObservableProperty]
    private string? selectedRaidName;
}

/// <summary>Boss CD 矩阵的一列（横轴）：一个角色。列头显示角色名 + "服务器 门派"，门派用门派色染色。</summary>
public sealed class ProfileCdCharColumnViewModel
{
    public ProfileCdCharColumnViewModel(string characterName, string server, string sect, Brush sectBrush)
    {
        CharacterName = characterName;
        Server = server;
        Sect = sect;
        SectBrush = sectBrush;
    }

    public string CharacterName { get; }
    public string Server { get; }
    public string Sect { get; }

    /// <summary>门派色（找不到门派时是中性回退色）。列头里门派文字用它染色。</summary>
    public Brush SectBrush { get; }
}

/// <summary>矩阵里一个可 Ctrl+点击手动改的 boss 圆点：自带角色/副本/boss，点一下就能翻已打/未打。</summary>
public sealed class ProfileCdDotViewModel
{
    public ProfileCdDotViewModel(string bossName, bool isCleared, string characterKey, string raidLabel, string tooltip)
    {
        BossName = bossName;
        IsCleared = isCleared;
        CharacterKey = characterKey;
        RaidLabel = raidLabel;
        Tooltip = tooltip;
    }

    public string BossName { get; }
    public bool IsCleared { get; }
    public string CharacterKey { get; }
    public string RaidLabel { get; }
    public string Tooltip { get; }
}

/// <summary>矩阵里的一个格子：某副本档 × 某角色的 boss 圆点。全清时给个淡底色方便一眼看谁搞定了。</summary>
public sealed class ProfileCdCellViewModel
{
    public ProfileCdCellViewModel(IReadOnlyList<ProfileCdDotViewModel> dots, int clearedCount, int totalCount, string tooltip)
    {
        Dots = dots;
        ClearedCount = clearedCount;
        TotalCount = totalCount;
        Tooltip = tooltip;
    }

    public IReadOnlyList<ProfileCdDotViewModel> Dots { get; }
    public int ClearedCount { get; }
    public int TotalCount { get; }
    public string Tooltip { get; }
    public bool AllCleared => TotalCount > 0 && ClearedCount >= TotalCount;
}

/// <summary>矩阵的一行（竖轴）：一个副本+难度（显示全名，长了换行），横向排开每个角色的格子。</summary>
public sealed class ProfileCdRaidRowViewModel
{
    public ProfileCdRaidRowViewModel(string fullName, IReadOnlyList<ProfileCdCellViewModel> cells)
    {
        FullName = fullName;
        Cells = cells;
    }

    public string FullName { get; }
    public IReadOnlyList<ProfileCdCellViewModel> Cells { get; }
}
