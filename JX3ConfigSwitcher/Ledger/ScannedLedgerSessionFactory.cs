using System;
using System.Collections.Generic;
using System.Linq;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Ledger;

public static class ScannedLedgerSessionFactory
{
    private static readonly Lazy<DungeonNameResolver> Names = new(() => new DungeonNameResolver(DungeonCatalog.Load()));
    public static StructuredLedgerSession Create(MingYiGkpLedgerRecord record, long profileId, string characterKey)
    {
        var transactions = new List<StructuredLedgerTransaction>();
        if (record.IncomeGold > 0)
        {
            transactions.Add(new StructuredLedgerTransaction(
                0,
                LedgerFlowDirection.Income,
                record.IncomeSource is "工资" or "副本收入"
                    ? LedgerTransactionCategory.Wage
                    : LedgerTransactionCategory.OtherIncome,
                record.IncomeGold,
                string.Empty,
                string.Empty,
                LedgerValueOrigin.Scan));
        }
        if (record.ExpenseGold > 0)
        {
            transactions.Add(new StructuredLedgerTransaction(
                0,
                LedgerFlowDirection.Expense,
                record.OwnDrops.Any(item => item.Gold > 0)
                    ? LedgerTransactionCategory.Purchase
                    : LedgerTransactionCategory.OtherExpense,
                record.ExpenseGold,
                string.Join("、", record.OwnDrops.Where(item => item.Gold > 0).Select(item => item.ItemName)),
                string.Empty,
                LedgerValueOrigin.Scan));
        }

        var drops = record.OwnDrops
            .Where(item => !string.IsNullOrWhiteSpace(item.ItemName))
            .Select(item => new StructuredLedgerDrop(
                0,
                LedgerDropCategory.OwnEquipment,
                item.ItemName.Trim(),
                Math.Max(0, item.Gold),
                item.Source,
                LedgerValueOrigin.Scan))
            .ToList();
        var evidence = (record.Evidence ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item.Text))
            .Select(item => new LedgerChatEvidence(0, item.Time, item.MessageType, item.Talker, item.Text))
            .ToList();

        return new StructuredLedgerSession(
            0,
            profileId,
            record.RecordTime,
            characterKey,
            record.CharacterName,
            record.Server,
            Names.Value.Resolve(record.RaidName, record.MapId) ?? record.RaidName,
            DungeonNameResolver.DifficultyFor(Names.Value.Resolve(record.RaidName, record.MapId) ?? record.RaidName),
            string.Empty,
            string.Empty,
            record.Summary,
            record.SourceId,
            false,
            default,
            default,
            transactions,
            drops,
            evidence);
    }

    private static string ReadDifficulty(string raidName)
    {
        foreach (var value in new[] { "25人挑战", "25人英雄", "25人普通", "10人普通", "10人" })
        {
            if (raidName.Contains(value, StringComparison.OrdinalIgnoreCase)) return value;
        }
        return string.Empty;
    }
}
