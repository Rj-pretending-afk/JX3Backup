using System;
using System.Collections.Generic;
using System.Linq;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Ledger;

public enum LedgerEntryType
{
    Income,
    Expense
}

public enum LedgerAccountType
{
    Own,
    Client,
    Friend,
    Temporary
}

public sealed record LedgerEntryRecord(
    long Id,
    DateTime Date,
    string Gameplay,
    string RaidName,
    string BossName,
    string CharacterKey,
    string CharacterName,
    string Server,
    long? ProfileId,
    LedgerEntryType EntryType,
    decimal Gold,
    int DropCount,
    string DropDetails,
    string RareDrop,
    string Note,
    string IncomeSource = "",
    string ScanSource = "");

public sealed record RaidSessionRecord(
    long Id,
    DateTime Date,
    string RaidName,
    string Difficulty,
    decimal TotalIncome,
    decimal TotalExpense,
    decimal Subsidy,
    int ParticipantCount,
    string Note);

public sealed record BossLockoutRecord(
    long Id,
    string CharacterKey,
    string RaidName,
    string BossName,
    DateTime ClearedAt,
    DateTime ResetAt);

public sealed record PendingLedgerCandidateRecord(
    long ProfileId,
    MingYiGkpLedgerRecord Record,
    string RaidName,
    decimal IncomeGold,
    decimal ExpenseGold,
    string SpecialDrop);

public sealed class BossDotViewModel
{
    public BossDotViewModel(string bossName, bool isCleared)
    {
        BossName = bossName;
        IsCleared = isCleared;
    }

    public string BossName { get; }
    public bool IsCleared { get; }
    public string StateText => IsCleared ? "已打" : "未打";
    public string Tooltip => $"{BossName}：{StateText}";
}

public sealed record LedgerOverview(
    decimal Income,
    decimal Expense,
    decimal Net,
    int EntryCount,
    int DropCount,
    int RareDropCount,
    string TopCharacter,
    string TopRaid);

public sealed record SettlementPreview(
    decimal NetPool,
    int ParticipantCount,
    decimal PerCharacterGold,
    string ExportText);

public static class RaidBossCatalog
{
    public static IReadOnlyList<string> QuickEntryRaids { get; } =
    [
        "10人普通洛阳之战",
        "25人普通洛阳之战",
        "25人英雄洛阳之战",
        "南山马场·5人英雄",
        "昊渊极·5人英雄",
        "玄元观·5人英雄",
        "大阳津·5人英雄",
        "25人普通阆风悬城",
        "25人英雄阆风悬城",
        "25人挑战阆风悬城·元心殿",
        "百战异闻录",
        "试炼之地",
        "其他"
    ];

    public static IReadOnlyList<string> CurrentRaids { get; } =
    [
        "洛阳之战",
        "会战弓月城",
        "缚罪之渊",
        "阆风悬城",
        "阆风悬城·元心殿",
        "百战异闻录",
        "试炼之地"
    ];

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Bosses { get; } = new Dictionary<string, IReadOnlyList<string>>
    {
        ["南山马场·5人英雄"] = ["卢敬恒", "阿孜娅", "宓萱"],
        ["昊渊极·5人英雄"] = ["火鸢兽", "疙瘩", "四月初吉"],
        ["玄元观·5人英雄"] = ["应天尺", "玉在香", "韦人杰"],
        ["大阳津·5人英雄"] = ["烛鳞官", "阿史德不赛音", "晏厄 晏灾"],
        ["洛阳之战"] = ["突利和顺", "田承嗣", "伊曼·寂夜、伊曼·逐焰", "阿史那承庆", "史朝义"],
        ["10人普通洛阳之战"] = ["突利和顺", "田承嗣", "伊曼·寂夜、伊曼·逐焰", "阿史那承庆", "史朝义"],
        ["25人普通洛阳之战"] = ["突利和顺", "田承嗣", "伊曼·寂夜、伊曼·逐焰", "阿史那承庆", "史朝义"],
        ["25人英雄洛阳之战"] = ["突利和顺", "田承嗣", "伊曼·寂夜、伊曼·逐焰", "阿史那承庆", "史朝义"],
        ["会战弓月城"] = ["巴图仁钦", "竭勒", "图南子", "叶葵", "尹雪尘"],
        ["缚罪之渊"] = ["阿里曼幻身", "阿萨辛"],
        ["阆风悬城"] = ["笑妆娘", "唐醉", "柳公子", "阿史", "唐怀仁"],
        ["阆风悬城·元心殿"] = ["鲁念雪", "千机源枢"],
        ["百战异闻录"] = ["本周百战"],
        ["试炼之地"] = ["本周试炼"],
        ["阆普通"] = ["笑妆娘", "唐醉", "柳公子", "阿史", "唐怀仁"],
        ["阆英雄"] = ["笑妆娘", "唐醉", "柳公子", "阿史", "唐怀仁"],
        ["阆挑战"] = ["鲁念雪", "千机源枢"],
        ["百战"] = ["本周百战"],
        ["试炼"] = ["本周试炼"],
        ["其他"] = ["整场"]
    };

    public static DateTime GetNextReset(DateTime value, string raidName)
    {
        var weekStart = WeeklyCdService.GetWeekStart(value);
        if (raidName.Contains("10人", StringComparison.OrdinalIgnoreCase))
        {
            var fridayReset = weekStart.AddDays(4);
            return value < fridayReset ? fridayReset : weekStart.AddDays(7);
        }

        return weekStart.AddDays(7);
    }

    public static string FirstBossFor(string raidName) =>
        Bosses.TryGetValue(raidName, out var bosses) ? bosses.FirstOrDefault() ?? string.Empty : string.Empty;
}
