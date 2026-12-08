using System;
using System.Collections.Generic;
using System.Linq;

namespace JX3ConfigSwitcher.Ledger;

public enum LedgerFlowDirection
{
    Income,
    Expense
}

public enum LedgerTransactionCategory
{
    Wage,
    OtherIncome,
    Purchase,
    Fine,
    Consumable,
    Subsidy,
    OtherExpense
}

public enum LedgerDropCategory
{
    OwnEquipment,
    Special
}

public enum LedgerValueOrigin
{
    Scan,
    User
}

public sealed record StructuredLedgerTransaction(
    long Id,
    LedgerFlowDirection Direction,
    LedgerTransactionCategory Category,
    decimal Amount,
    string ItemName,
    string Note,
    LedgerValueOrigin Origin);

public sealed record StructuredLedgerDrop(
    long Id,
    LedgerDropCategory Category,
    string Name,
    decimal Price,
    string Note,
    LedgerValueOrigin Origin);

public sealed record LedgerChatEvidence(
    long Id,
    DateTime Time,
    string MessageType,
    string Talker,
    string Text);

public sealed record StructuredLedgerSession(
    long Id,
    long ProfileId,
    DateTime OccurredAt,
    string CharacterKey,
    string CharacterName,
    string Server,
    string RaidName,
    string Difficulty,
    string TeamName,
    string SniperName,
    string Note,
    string SourceId,
    bool IsManual,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<StructuredLedgerTransaction> Transactions,
    IReadOnlyList<StructuredLedgerDrop> Drops,
    IReadOnlyList<LedgerChatEvidence> Evidence)
{
    public decimal Income => Transactions
        .Where(item => item.Direction == LedgerFlowDirection.Income)
        .Sum(item => item.Amount);

    public decimal Expense => Transactions
        .Where(item => item.Direction == LedgerFlowDirection.Expense)
        .Sum(item => item.Amount);

    public decimal Net => Income - Expense;
}

public sealed record LedgerTeamTag(
    long Id,
    long ProfileId,
    string Name,
    string Leader,
    string Note,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public enum RaidCdCadence
{
    Auto,
    Weekly,
    TwiceWeekly
}

public sealed record WeeklyCdTarget(
    long ProfileId,
    string CharacterKey,
    string RaidName,
    DateTime UpdatedAt,
    RaidCdCadence Cadence = RaidCdCadence.Auto);

public enum WeeklyCdCompletion
{
    NotConfigured,
    NotStarted,
    Partial,
    Complete
}

public sealed record WeeklyCdStatus(
    long ProfileId,
    string CharacterKey,
    string RaidName,
    DateTime WeekStart,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    int PeriodIndex,
    int PeriodCount,
    int ClearedBosses,
    int TotalBosses,
    WeeklyCdCompletion Completion);
