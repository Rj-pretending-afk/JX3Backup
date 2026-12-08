using System;
using System.Collections.Generic;
using System.Linq;

namespace JX3ConfigSwitcher.Ledger;

public sealed record LedgerMetric(string Name, int Sessions, decimal Income, decimal Expense, decimal Net);
public sealed record LedgerCategoryMetric(LedgerTransactionCategory Category, decimal Amount);
public sealed record LedgerActivityDay(DateTime Date, int Sessions, decimal Income, decimal Expense, decimal Net);
public sealed record LedgerSniperMetric(string Name, int Sessions, decimal Income, decimal AverageWage, decimal HighestWage, decimal LowestWage);

public sealed record LedgerOverviewReport(
    DateTime From,
    DateTime ToExclusive,
    int SessionCount,
    decimal Income,
    decimal Expense,
    decimal Net,
    decimal AverageWage,
    string TopRaid,
    IReadOnlyList<LedgerActivityDay> CurrentMonthActivity,
    IReadOnlyList<LedgerCategoryMetric> ExpenseCategories,
    IReadOnlyList<LedgerMetric> Raids,
    IReadOnlyList<LedgerMetric> Characters,
    IReadOnlyList<LedgerSniperMetric> Snipers)
{
    public decimal DungeonIncome { get; init; }
    public decimal OtherIncome { get; init; }
}

public sealed record MonthlyLedgerReport(
    int Year,
    int Month,
    int SessionCount,
    decimal Income,
    decimal Expense,
    decimal Net,
    decimal ReturnRate,
    decimal AverageWage,
    decimal AverageNet,
    decimal? NetMonthOverMonth,
    string TopRaid,
    string LossRaid,
    string MostActiveCharacter,
    string TopEarningCharacter,
    decimal HighestSingleWage,
    decimal HighestSingleExpense,
    int DropCount,
    decimal DropValue,
    IReadOnlyList<LedgerCategoryMetric> ExpenseCategories,
    IReadOnlyList<LedgerActivityDay> SixMonthTrend)
{
    public decimal DungeonIncome { get; init; }
    public decimal OtherIncome { get; init; }
}

public sealed class LedgerAnalyticsService
{
    /// <summary>支出/收入分类枚举 -> 中文标签（月报支出分类等处用）。</summary>
    public static string CategoryLabel(LedgerTransactionCategory category) => category switch
    {
        LedgerTransactionCategory.Wage => "工资",
        LedgerTransactionCategory.OtherIncome => "其他收入",
        LedgerTransactionCategory.Purchase => "购买装备/物品",
        LedgerTransactionCategory.Fine => "罚款",
        LedgerTransactionCategory.Consumable => "小药 / 消耗品",
        LedgerTransactionCategory.Subsidy => "补贴 / 返还",
        LedgerTransactionCategory.OtherExpense => "其他",
        _ => category.ToString(),
    };

    public LedgerOverviewReport BuildOverview(
        IEnumerable<StructuredLedgerSession> source,
        DateTime from,
        DateTime toExclusive,
        DateTime? activityMonth = null)
    {
        var sessions = source.Where(item => item.OccurredAt >= from && item.OccurredAt < toExclusive).ToList();
        var dungeonSessions = sessions.Where(HasDungeonIncome).ToList();
        var income = sessions.Sum(item => item.Income);
        var expense = sessions.Sum(item => item.Expense);
        var month = activityMonth ?? DateTime.Today;
        var monthStart = new DateTime(month.Year, month.Month, 1);
        var monthEnd = monthStart.AddMonths(1);

        return new LedgerOverviewReport(
            from,
            toExclusive,
            dungeonSessions.Count,
            income,
            expense,
            income - expense,
            AverageWage(dungeonSessions),
            GroupMetrics(dungeonSessions, item => item.RaidName).FirstOrDefault()?.Name ?? "暂无",
            BuildDaily(source.Where(item => item.OccurredAt >= monthStart && item.OccurredAt < monthEnd), monthStart, monthEnd),
            ExpenseCategories(sessions),
            GroupMetrics(dungeonSessions, item => item.RaidName),
            GroupMetrics(dungeonSessions, item => item.CharacterName),
            BuildSnipers(dungeonSessions))
        {
            DungeonIncome = IncomeByCategory(sessions, LedgerTransactionCategory.Wage),
            OtherIncome = IncomeByCategory(sessions, LedgerTransactionCategory.OtherIncome)
        };
    }

    public MonthlyLedgerReport BuildMonthly(IEnumerable<StructuredLedgerSession> source, int year, int month)
    {
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month));
        var all = source.ToList();
        var start = new DateTime(year, month, 1);
        var end = start.AddMonths(1);
        var previousStart = start.AddMonths(-1);
        var sessions = all.Where(item => item.OccurredAt >= start && item.OccurredAt < end).ToList();
        var dungeonSessions = sessions.Where(HasDungeonIncome).ToList();
        var previous = all.Where(item => item.OccurredAt >= previousStart && item.OccurredAt < start).ToList();
        var income = sessions.Sum(item => item.Income);
        var expense = sessions.Sum(item => item.Expense);
        var net = income - expense;
        var previousNet = previous.Sum(item => item.Net);
        var raids = GroupMetrics(dungeonSessions, item => item.RaidName);
        var characters = GroupMetrics(dungeonSessions, item => item.CharacterName);

        return new MonthlyLedgerReport(
            year,
            month,
            dungeonSessions.Count,
            income,
            expense,
            net,
            income == 0 ? 0 : net / income,
            AverageWage(dungeonSessions),
            dungeonSessions.Count == 0 ? 0 : dungeonSessions.Sum(item => item.Net) / dungeonSessions.Count,
            previous.Count == 0 || previousNet == 0 ? null : (net - previousNet) / Math.Abs(previousNet),
            raids.Where(item => item.Net > 0).OrderByDescending(item => item.Net).FirstOrDefault()?.Name ?? "暂无",
            raids.Where(item => item.Net < 0).OrderBy(item => item.Net).FirstOrDefault()?.Name ?? "暂无",
            characters.OrderByDescending(item => item.Sessions).FirstOrDefault()?.Name ?? "暂无",
            characters.OrderByDescending(item => item.Net).FirstOrDefault()?.Name ?? "暂无",
            dungeonSessions.Select(Wage).DefaultIfEmpty(0).Max(),
            sessions.Select(item => item.Expense).DefaultIfEmpty(0).Max(),
            sessions.Sum(item => item.Drops.Count),
            sessions.Sum(item => item.Drops.Sum(drop => drop.Price)),
            ExpenseCategories(sessions),
            BuildMonthlyTrend(all, start.AddMonths(-5), end))
        {
            DungeonIncome = IncomeByCategory(sessions, LedgerTransactionCategory.Wage),
            OtherIncome = IncomeByCategory(sessions, LedgerTransactionCategory.OtherIncome)
        };
    }

    private static IReadOnlyList<LedgerMetric> GroupMetrics(
        IEnumerable<StructuredLedgerSession> source,
        Func<StructuredLedgerSession, string> keySelector) => source
        .GroupBy(keySelector, StringComparer.OrdinalIgnoreCase)
        .Select(group => new LedgerMetric(
            string.IsNullOrWhiteSpace(group.Key) ? "未填写" : group.Key,
            group.Count(),
            group.Sum(item => item.Income),
            group.Sum(item => item.Expense),
            group.Sum(item => item.Net)))
        .OrderByDescending(item => item.Net)
        .ThenByDescending(item => item.Sessions)
        .ToList();

    private static IReadOnlyList<LedgerCategoryMetric> ExpenseCategories(IEnumerable<StructuredLedgerSession> sessions) => sessions
        .SelectMany(item => item.Transactions)
        .Where(item => item.Direction == LedgerFlowDirection.Expense)
        .GroupBy(item => item.Category)
        .Select(group => new LedgerCategoryMetric(group.Key, group.Sum(item => item.Amount)))
        .OrderByDescending(item => item.Amount)
        .ToList();

    private static IReadOnlyList<LedgerSniperMetric> BuildSnipers(IEnumerable<StructuredLedgerSession> sessions) => sessions
        .Where(item => !string.IsNullOrWhiteSpace(item.SniperName))
        .GroupBy(item => item.SniperName.Trim(), StringComparer.OrdinalIgnoreCase)
        .Select(group => new LedgerSniperMetric(
            group.Key,
            group.Count(),
            group.Sum(item => item.Income),
            group.Average(Wage),
            group.Max(Wage),
            group.Min(Wage)))
        .OrderByDescending(item => item.AverageWage)
        .ToList();

    private static IReadOnlyList<LedgerActivityDay> BuildDaily(
        IEnumerable<StructuredLedgerSession> source,
        DateTime start,
        DateTime end)
    {
        var lookup = source.GroupBy(item => item.OccurredAt.Date).ToDictionary(group => group.Key, group => group.ToList());
        var result = new List<LedgerActivityDay>();
        for (var date = start.Date; date < end.Date; date = date.AddDays(1))
        {
            var sessions = lookup.GetValueOrDefault(date) ?? [];
            result.Add(new LedgerActivityDay(date, sessions.Count, sessions.Sum(item => item.Income),
                sessions.Sum(item => item.Expense), sessions.Sum(item => item.Net)));
        }
        return result;
    }

    private static IReadOnlyList<LedgerActivityDay> BuildMonthlyTrend(
        IEnumerable<StructuredLedgerSession> source,
        DateTime start,
        DateTime end)
    {
        var sessions = source.Where(item => item.OccurredAt >= start && item.OccurredAt < end).ToList();
        var result = new List<LedgerActivityDay>();
        for (var month = start; month < end; month = month.AddMonths(1))
        {
            var monthEnd = month.AddMonths(1);
            var values = sessions.Where(item => item.OccurredAt >= month && item.OccurredAt < monthEnd).ToList();
            result.Add(new LedgerActivityDay(month, values.Count, values.Sum(item => item.Income),
                values.Sum(item => item.Expense), values.Sum(item => item.Net)));
        }
        return result;
    }

    private static decimal AverageWage(IReadOnlyCollection<StructuredLedgerSession> sessions) =>
        sessions.Count == 0 ? 0 : sessions.Sum(Wage) / sessions.Count;

    private static decimal Wage(StructuredLedgerSession session) => session.Transactions
        .Where(item => item.Direction == LedgerFlowDirection.Income && item.Category == LedgerTransactionCategory.Wage)
        .Sum(item => item.Amount);

    private static bool HasDungeonIncome(StructuredLedgerSession session) => session.Transactions.Any(item =>
        item.Direction == LedgerFlowDirection.Income && item.Category == LedgerTransactionCategory.Wage);

    private static decimal IncomeByCategory(IEnumerable<StructuredLedgerSession> sessions, LedgerTransactionCategory category) => sessions
        .SelectMany(item => item.Transactions)
        .Where(item => item.Direction == LedgerFlowDirection.Income && item.Category == category)
        .Sum(item => item.Amount);
}
