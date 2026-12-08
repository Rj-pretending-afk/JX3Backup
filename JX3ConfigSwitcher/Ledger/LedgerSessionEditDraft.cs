using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Ledger;

public enum LedgerEditField { RaidName, Income, Expense, OwnItems, SpecialDrops, TeamName, Note }

public sealed class LedgerAmountEditRow
{
    public string Name { get; set; } = "";
    public string Amount { get; set; } = "0";
    public string Note { get; set; } = "";
    public StructuredLedgerTransaction? Transaction { get; init; }
    public StructuredLedgerDrop? Drop { get; init; }
}

public sealed class LedgerSessionEditDraft
{
    private readonly StructuredLedgerSession _original;
    public LedgerEditField Field { get; }
    public string Text { get; set; }
    public ObservableCollection<LedgerAmountEditRow> Rows { get; } = new();
    public bool IsAmountList => Field is LedgerEditField.Income or LedgerEditField.Expense
        or LedgerEditField.OwnItems or LedgerEditField.SpecialDrops;
    public string Title => Field switch
    {
        LedgerEditField.RaidName => "修改副本",
        LedgerEditField.Income => "修改收入明细",
        LedgerEditField.Expense => "修改支出明细",
        LedgerEditField.OwnItems => "修改获得物品",
        LedgerEditField.SpecialDrops => "修改特殊掉落",
        LedgerEditField.TeamName => "修改团牌",
        _ => "修改备注"
    };

    public LedgerSessionEditDraft(StructuredLedgerSession session, LedgerEditField field)
    {
        _original = session;
        Field = field;
        Text = field switch
        {
            LedgerEditField.RaidName => session.RaidName,
            LedgerEditField.TeamName => session.TeamName,
            LedgerEditField.Note => session.Note,
            _ => ""
        };
        if (field is LedgerEditField.Income or LedgerEditField.Expense)
        {
            var direction = field == LedgerEditField.Income ? LedgerFlowDirection.Income : LedgerFlowDirection.Expense;
            foreach (var item in session.Transactions.Where(item => item.Direction == direction))
                Rows.Add(new LedgerAmountEditRow
                {
                    Name = item.ItemName, Amount = item.Amount.ToString(CultureInfo.CurrentCulture),
                    Note = item.Note, Transaction = item
                });
        }
        else if (field is LedgerEditField.OwnItems or LedgerEditField.SpecialDrops)
        {
            var category = field == LedgerEditField.OwnItems ? LedgerDropCategory.OwnEquipment : LedgerDropCategory.Special;
            foreach (var item in session.Drops.Where(item => item.Category == category))
                Rows.Add(new LedgerAmountEditRow
                {
                    Name = item.Name, Amount = item.Price.ToString(CultureInfo.CurrentCulture),
                    Note = item.Note, Drop = item
                });
        }
    }

    public bool TryBuild(out StructuredLedgerSession result, out string error)
    {
        result = _original;
        error = "";
        var amounts = new decimal[Rows.Count];
        for (var i = 0; i < Rows.Count; i++)
        {
            if (!decimal.TryParse(Rows[i].Amount, NumberStyles.Number, CultureInfo.CurrentCulture, out amounts[i])
                || amounts[i] < 0)
            {
                error = $"第 {i + 1} 行金额必须是大于或等于0的数字。";
                return false;
            }
            if (Field is LedgerEditField.OwnItems or LedgerEditField.SpecialDrops
                && string.IsNullOrWhiteSpace(Rows[i].Name))
            {
                error = $"第 {i + 1} 行需要填写物品名称。";
                return false;
            }
        }
        result = _original with { IsManual = true };
        if (Field == LedgerEditField.RaidName)
        {
            var input = LedgerRaidName.Normalize(Text);
            var name = new DungeonNameResolver(DungeonCatalog.Load()).Resolve(input) ?? input;
            result = result with { RaidName = name, Difficulty = DungeonNameResolver.DifficultyFor(name) };
        }
        else if (Field == LedgerEditField.TeamName) result = result with { TeamName = Text.Trim() };
        else if (Field == LedgerEditField.Note) result = result with { Note = Text };
        else if (Field is LedgerEditField.Income or LedgerEditField.Expense)
        {
            var direction = Field == LedgerEditField.Income ? LedgerFlowDirection.Income : LedgerFlowDirection.Expense;
            var rows = Rows.Select((row, i) => new StructuredLedgerTransaction(
                row.Transaction?.Id ?? 0, direction, row.Transaction?.Category ??
                    (direction == LedgerFlowDirection.Income ? LedgerTransactionCategory.Wage : LedgerTransactionCategory.OtherExpense),
                amounts[i], row.Name.Trim(), row.Note, LedgerValueOrigin.User));
            result = result with { Transactions = _original.Transactions.Where(item => item.Direction != direction).Concat(rows).ToList() };
        }
        else
        {
            var category = Field == LedgerEditField.OwnItems ? LedgerDropCategory.OwnEquipment : LedgerDropCategory.Special;
            result = result with { Drops = _original.Drops.Where(item => item.Category != category).Concat(
                Rows.Select((row, i) => new StructuredLedgerDrop(row.Drop?.Id ?? 0, category, row.Name.Trim(),
                    amounts[i], row.Note, LedgerValueOrigin.User))).ToList() };
        }
        return true;
    }
}
