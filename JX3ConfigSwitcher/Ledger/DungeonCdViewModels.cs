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
    public ProfileCdCharColumnViewModel(string characterKey, string account, string characterName, string server,
        string sect, Brush sectBrush, bool isFavorite, bool isPinned)
    {
        CharacterKey = characterKey;
        Account = account;
        CharacterName = characterName;
        Server = server;
        Sect = sect;
        SectBrush = sectBrush;
        IsFavorite = isFavorite;
        IsPinned = isPinned;
    }

    public string CharacterKey { get; }
    public string Account { get; }
    public string CharacterName { get; }
    public string Server { get; }
    public string Sect { get; }

    /// <summary>门派色（找不到门派时是中性回退色）。列头里门派文字用它染色。</summary>
    public Brush SectBrush { get; }
    public bool IsFavorite { get; }
    public bool IsPinned { get; }
}

/// <summary>矩阵里一个可 Ctrl+点击手动改的 boss 圆点：自带角色/副本/boss，点一下就能翻已打/未打。</summary>
public sealed class ProfileCdDotViewModel
{
    public ProfileCdDotViewModel(string bossName, bool isCleared, bool isPending, string characterKey, string raidLabel, string tooltip)
    {
        BossName = bossName;
        IsCleared = isCleared;
        IsPending = isPending;
        CharacterKey = characterKey;
        RaidLabel = raidLabel;
        Tooltip = tooltip;
    }

    public string BossName { get; }
    public bool IsCleared { get; }
    public bool IsPending { get; }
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
public interface IProfileCdRaidItem
{
    string FullName { get; }
    bool IsFavorite { get; }
    bool IsPinned { get; }
    bool IsHidden { get; }
}

public sealed class ProfileCdRaidRowViewModel : IProfileCdRaidItem
{
    public ProfileCdRaidRowViewModel(string fullName, IReadOnlyList<ProfileCdCellViewModel> cells,
        bool isFavorite, bool isPinned, bool isHidden)
    {
        FullName = fullName;
        Cells = cells;
        IsFavorite = isFavorite;
        IsPinned = isPinned;
        IsHidden = isHidden;
    }

    public string FullName { get; }
    public IReadOnlyList<ProfileCdCellViewModel> Cells { get; }
    public bool IsFavorite { get; }
    public bool IsPinned { get; }
    public bool IsHidden { get; }
}

public sealed class WeeklyCdCellViewModel
{
    public WeeklyCdCellViewModel(string raidName, int cleared, int total)
    {
        RaidName = raidName;
        Cleared = cleared;
        Total = total;
    }

    public string RaidName { get; }
    public int Cleared { get; }
    public int Total { get; }
    public bool IsComplete => Total > 0 && Cleared >= Total;
    public bool IsPartial => Cleared > 0 && !IsComplete;
    public string Status => IsComplete ? "✓" : $"{Cleared}/{Total}";
    public Brush StatusBrush => IsComplete
        ? new SolidColorBrush(Color.FromRgb(0x7F, 0xB6, 0x85))
        : IsPartial
            ? new SolidColorBrush(Color.FromRgb(0xD9, 0xB2, 0x5C))
            : new SolidColorBrush(Color.FromRgb(0x9B, 0x9B, 0x96));
}

/// <summary>月报「六个月净结算趋势」的一根柱：高度已按最大绝对值归一到像素，正红负绿。</summary>
public sealed class MonthlyTrendBarViewModel
{
    private static readonly Brush Income = Frozen("#E06B62");
    private static readonly Brush Expense = Frozen("#7FB685");

    public MonthlyTrendBarViewModel(string label, decimal net, double barHeight)
    {
        Label = label;
        Net = net;
        BarHeight = barHeight;
    }

    public string Label { get; }
    public decimal Net { get; }
    public double BarHeight { get; }
    public string NetText => $"{(Net >= 0 ? "+" : "-")}{decimal.Truncate(System.Math.Abs(Net)):0}";
    public Brush BarBrush => Net >= 0 ? Income : Expense;

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

/// <summary>月报「支出分类」的一根条：宽度已按最大金额归一到像素。</summary>
public sealed class MonthlyExpenseBarViewModel
{
    public MonthlyExpenseBarViewModel(string category, decimal amount, double barWidth)
    {
        Category = category;
        Amount = amount;
        BarWidth = barWidth;
    }

    public string Category { get; }
    public decimal Amount { get; }
    public double BarWidth { get; }
}

/// <summary>本周目标（转置后）的一行：一个副本档，横向排开每个角色的完成状态格。
/// 跟 Boss 详情同向——角色在上（列），副本在侧（行）。</summary>
public sealed class WeeklyCdRaidStatusRowViewModel : IProfileCdRaidItem
{
    public WeeklyCdRaidStatusRowViewModel(string fullName, IReadOnlyList<WeeklyCdCellViewModel> cells,
        bool isFavorite, bool isPinned, bool isHidden)
    {
        FullName = fullName;
        Cells = cells;
        IsFavorite = isFavorite;
        IsPinned = isPinned;
        IsHidden = isHidden;
    }

    public string FullName { get; }
    public IReadOnlyList<WeeklyCdCellViewModel> Cells { get; }
    public bool IsFavorite { get; }
    public bool IsPinned { get; }
    public bool IsHidden { get; }
}

public sealed class WeeklyCdRoleRowViewModel
{
    public WeeklyCdRoleRowViewModel(string characterName, string server, string sect, string equipmentScore,
        Brush sectBrush, IReadOnlyList<WeeklyCdCellViewModel> cells)
    {
        CharacterName = characterName;
        Server = server;
        Sect = sect;
        EquipmentScore = equipmentScore;
        SectBrush = sectBrush;
        Cells = cells;
    }

    public string CharacterName { get; }
    public string Server { get; }
    public string Sect { get; }
    public string EquipmentScore { get; }
    public Brush SectBrush { get; }
    public IReadOnlyList<WeeklyCdCellViewModel> Cells { get; }
    public int RemainingCount => Cells.Count(item => !item.IsComplete);
    public string RemainingText => RemainingCount == 0 ? "全清" : RemainingCount.ToString();
}
