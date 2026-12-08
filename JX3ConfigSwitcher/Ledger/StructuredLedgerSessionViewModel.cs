using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Ledger;

public sealed record LedgerAmountLine(string Label, decimal Amount, bool HasAmount = true);

public sealed partial class StructuredLedgerSessionViewModel : ObservableObject
{
    private static readonly Lazy<HashSet<string>> KnownRaids = new(() =>
        DungeonCatalog.Load().Maps.Select(map => map.Raid).ToHashSet(StringComparer.Ordinal));
    private readonly StructuredLedgerSession _session;

    public StructuredLedgerSessionViewModel(StructuredLedgerSession session)
    {
        _session = session;
        TeamName = session.TeamName;
        SniperName = session.SniperName;
        Note = session.Note;
    }

    public long Id => _session.Id;
    public string SourceId => _session.SourceId;
    public DateTime OccurredAt => _session.OccurredAt;
    public string CharacterName => _session.CharacterName;
    public string Server => _session.Server;
    public string RaidName => _session.RaidName;
    public string RaidNameTooltip => string.IsNullOrWhiteSpace(Difficulty) && KnownRaids.Value.Contains(RaidName)
        ? RaidName + " · 难度待核实" : RaidName;
    public string Difficulty => _session.Difficulty;
    public decimal Income => _session.Income;
    public decimal Expense => _session.Expense;
    public decimal Net => _session.Net;
    public string IncomeText => $"+{decimal.Truncate(Income):0}";
    public string ExpenseText => Expense == 0 ? "0" : $"-{decimal.Truncate(Expense):0}";
    public string NetText => $"{(Net >= 0 ? "+" : "-")}{decimal.Truncate(Math.Abs(Net)):0}";
    public Brush NetBrush => Net >= 0 ? Brushes.IndianRed : Brushes.MediumSeaGreen;
    public int EquipmentCount => _session.Drops.Count(item => item.Category == LedgerDropCategory.OwnEquipment);
    public string SpecialDropSummary => JoinDrops(LedgerDropCategory.Special);
    public string OwnEquipmentSummary => JoinDrops(LedgerDropCategory.OwnEquipment);
    public string IncomeDetails => JoinTransactions(LedgerFlowDirection.Income);
    public string ExpenseDetails => JoinTransactions(LedgerFlowDirection.Expense);
    public IReadOnlyList<LedgerAmountLine> IncomeLines => TransactionLines(LedgerFlowDirection.Income);
    public IReadOnlyList<LedgerAmountLine> ExpenseLines => TransactionLines(LedgerFlowDirection.Expense);
    public IReadOnlyList<LedgerAmountLine> OwnEquipmentLines => _session.Drops
        .Where(item => item.Category == LedgerDropCategory.OwnEquipment)
        .Select(item => new LedgerAmountLine(item.Name, item.Price, item.Price > 0))
        .ToList();
    public string EvidenceText => _session.Evidence.Count == 0
        ? "没有保留聊天证据"
        : string.Join(Environment.NewLine, _session.Evidence.Select(item => $"[{item.Time:HH:mm:ss}] {item.Text}"));

    // 角色名按门派染色；构建方按角色名从名册解析后赋值，默认不染色。
    public Brush CharacterSectBrush { get; set; } = LedgerViewModel.NameBrushForSect(null);

    [ObservableProperty] private string teamName;
    [ObservableProperty] private string sniperName;
    [ObservableProperty] private string note;
    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private bool isExpanded;

    public StructuredLedgerSession ToSession() => _session with
    {
        TeamName = TeamName?.Trim() ?? string.Empty,
        SniperName = SniperName?.Trim() ?? string.Empty,
        Note = Note ?? string.Empty
    };

    private string JoinDrops(LedgerDropCategory category)
    {
        var values = _session.Drops.Where(item => item.Category == category)
            .Select(item => item.Price > 0 ? $"{item.Name} ({decimal.Truncate(item.Price):0} 金)" : item.Name)
            .ToArray();
        return values.Length == 0 ? "-" : string.Join("、", values);
    }

    private string JoinTransactions(LedgerFlowDirection direction)
    {
        var values = _session.Transactions.Where(item => item.Direction == direction)
            .Select(item => $"{CategoryLabel(item.Category)} {(direction == LedgerFlowDirection.Income ? "+" : "-")}{decimal.Truncate(item.Amount):0} 金")
            .ToArray();
        return values.Length == 0 ? "-" : string.Join(Environment.NewLine, values);
    }

    private IReadOnlyList<LedgerAmountLine> TransactionLines(LedgerFlowDirection direction) => _session.Transactions
        .Where(item => item.Direction == direction)
        .Select(item => new LedgerAmountLine(CategoryLabel(item.Category), item.Amount))
        .ToList();

    private static string CategoryLabel(LedgerTransactionCategory category) => category switch
    {
        LedgerTransactionCategory.Wage => "副本收入（结算价）",
        LedgerTransactionCategory.OtherIncome => "其他收入",
        LedgerTransactionCategory.Purchase => "购买装备/物品",
        LedgerTransactionCategory.Fine => "罚款",
        LedgerTransactionCategory.Consumable => "小药/消耗品",
        LedgerTransactionCategory.Subsidy => "补贴",
        _ => "其他支出"
    };
}
