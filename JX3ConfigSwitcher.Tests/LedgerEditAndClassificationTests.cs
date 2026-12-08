using System.Text.Json;
using JX3ConfigSwitcher.Ledger;
using JX3ConfigSwitcher.Services;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Tests;

public sealed class LedgerEditAndClassificationTests
{
    [Theory]
    [InlineData("25人普通洛阳之战", "洛阳之战·25人普通")]
    [InlineData("英雄玄元观", "玄元观·5人英雄")]
    [InlineData("大战！英雄南山马场", "南山马场·5人英雄")]
    [InlineData("英雄昊渊极(842)-火鸢兽", "昊渊极·5人英雄")]
    [InlineData("英雄大阳津", "大阳津·5人英雄")]
    [InlineData("洛阳之战", "洛阳之战")]
    [InlineData("普通洛阳之战", "洛阳之战")]
    [InlineData("25人洛阳", "洛阳之战·25人普通")]
    [InlineData("25人普通洛阳", "洛阳之战·25人普通")]
    [InlineData("25人英雄洛阳", "洛阳之战·25人英雄")]
    public void DungeonNames_UseRealModeAndCanonicalName(string text, string expected) =>
        Assert.Equal(expected, new DungeonNameResolver(DungeonCatalog.Load()).Resolve(text));

    [Fact]
    public void Resolver_DoesNotGuessWhenEvidenceIsAmbiguousOrOnlyOrdinaryMoney()
    {
        var names = new DungeonNameResolver(DungeonCatalog.Load());
        Assert.Null(names.Resolve("洛阳之战和玄元观"));
        Assert.Equal("其他收入", names.ResolveEvidence("其他收入", ["普通金钱变化4笔，共260金"]));
    }

    [Fact]
    public void Resolver_UsesJclMapIdToCompleteDifficultyButNeverInfersFromPayoutHeadcount()
    {
        var names = new DungeonNameResolver(DungeonCatalog.Load());
        Assert.Equal("洛阳之战·25人普通", names.ResolveEvidence("洛阳之战",
            ["2026-11-10-12-00-00-洛阳之战(835)-突利和顺(12345).jcl", "获得秘境宝藏·洛阳之战"]));
        Assert.Equal("洛阳之战", names.ResolveEvidence("洛阳之",
            ["获得秘境宝藏·洛阳之战", "分配人数：25，每人底薪：1100金"]));
        Assert.Equal("洛阳之战·25人英雄", names.Resolve("25人洛阳", 836));
    }

    [Fact]
    public void ManualRows_NormalizeOnlyKnownEquivalentNamesWithoutOverwritingCorrections()
    {
        using var temp = new TemporaryDirectory();
        var repository = new StructuredLedgerRepository(temp.Path);
        var known = repository.SaveSession(Session() with { SourceId = "known", RaidName = "25人普通洛阳之战", IsManual = true });
        var custom = repository.SaveSession(Session() with { SourceId = "custom", RaidName = "我的自定义记录", IsManual = true });
        var metadata = repository.SaveSession(Session() with
        {
            SourceId = "metadata", RaidName = "洛阳之战·25人普通", Difficulty = "", IsManual = true
        });
        repository.ReclassifyImportedRaidNames(DungeonCatalog.Load());
        var normalized = repository.GetSession(known.Id)!;
        Assert.Equal("洛阳之战·25人普通", normalized.RaidName);
        Assert.Equal(known.Income, normalized.Income);
        Assert.Equal(known.Expense, normalized.Expense);
        Assert.Equal("我的自定义记录", repository.GetSession(custom.Id)!.RaidName);
        Assert.Equal("25人普通", repository.GetSession(metadata.Id)!.Difficulty);
    }

    [Fact]
    public void IncomeEdit_PreservesOtherDirectionDropsIdentityAndEvidence()
    {
        var source = Session();
        var draft = new LedgerSessionEditDraft(source, LedgerEditField.Income);
        draft.Rows[0].Amount = "1234.56";
        Assert.True(draft.TryBuild(out var edited, out _));
        Assert.Equal(1234.56m, edited.Income);
        Assert.Equal(source.Expense, edited.Expense);
        Assert.Equal(source.SourceId, edited.SourceId);
        Assert.Equal(source.Evidence, edited.Evidence);
        Assert.Equal(source.Drops, edited.Drops);
        Assert.True(edited.IsManual);
        Assert.Equal(100, source.Income);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("not-a-number")]
    public void InvalidAmount_IsRejectedWithoutChangingOriginal(string value)
    {
        var source = Session();
        var draft = new LedgerSessionEditDraft(source, LedgerEditField.Expense);
        draft.Rows[0].Amount = value;
        Assert.False(draft.TryBuild(out var edited, out var error));
        Assert.Same(source, edited);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void ItemEdit_ChangesOnlyItemsNotMoneyOrSpecialDrops()
    {
        var source = Session();
        var draft = new LedgerSessionEditDraft(source, LedgerEditField.OwnItems);
        draft.Rows.Clear();
        draft.Rows.Add(new LedgerAmountEditRow { Name = "新物品", Amount = "20" });
        Assert.True(draft.TryBuild(out var edited, out _));
        Assert.Equal("新物品", Assert.Single(edited.Drops, item => item.Category == LedgerDropCategory.OwnEquipment).Name);
        Assert.Contains(edited.Drops, item => item.Category == LedgerDropCategory.Special && item.Name == "玄晶");
        Assert.Equal(source.Income, edited.Income);
        Assert.Equal(source.Expense, edited.Expense);
    }

    [Fact]
    public void Reclassification_BacksUpNamesAndDoesNotModifyMoneyOrManualCorrections()
    {
        using var temp = new TemporaryDirectory();
        var repository = new StructuredLedgerRepository(temp.Path);
        var original = repository.SaveSession(Session());
        var manual = repository.SaveSession(Session() with { SourceId = "manual", IsManual = true });
        Assert.Equal(1, repository.ReclassifyImportedRaidNames(DungeonCatalog.Load()));
        var corrected = repository.GetSession(original.Id)!;
        Assert.Equal("玄元观·5人英雄", corrected.RaidName);
        Assert.Equal(original.Income, corrected.Income);
        Assert.Equal(original.Expense, corrected.Expense);
        Assert.Equal("其他", repository.GetSession(manual.Id)!.RaidName);
        Assert.Equal(0, repository.ReclassifyImportedRaidNames(DungeonCatalog.Load()));
        var backup = Assert.Single(Directory.GetFiles(System.IO.Path.Combine(temp.Path, "data", "backups"), "*.db"));
        using var connection = new SqliteConnection($"Data Source={backup};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT raid_name FROM ledger_sessions_v2 WHERE id=$id";
        command.Parameters.AddWithValue("$id", original.Id);
        Assert.Equal("其他", command.ExecuteScalar());

        var draft = new LedgerSessionEditDraft(corrected, LedgerEditField.RaidName) { Text = "我的手动分类" };
        Assert.True(draft.TryBuild(out var edited, out _));
        repository.SaveSession(edited);
        Assert.False(repository.RepairScannedSession(corrected));
        Assert.Equal("我的手动分类", repository.GetSession(original.Id)!.RaidName);
    }

    [Fact]
    public void OldCustomizedCdList_AddsCurrentSeasonAndKeepsUserChoicesOnce()
    {
        using var temp = new TemporaryDirectory();
        var data = System.IO.Path.Combine(temp.Path, "data");
        Directory.CreateDirectory(data);
        var path = System.IO.Path.Combine(data, "boss-cd-preferences.json");
        var old = new BossCdProfilePreferences
        {
            HasCustomizedDefaultRaids = true,
            DefaultRaidLabels = ["阆风悬城·25人普通"],
            RoleOrder = ["my-role"],
            FavoriteRoleKeys = ["my-role"]
        };
        File.WriteAllText(path, JsonSerializer.Serialize(new { Profiles = new Dictionary<string, BossCdProfilePreferences> { ["2"] = old } }));
        var migrated = new BossCdPreferenceStore(temp.Path).Get(2);
        Assert.Equal(DungeonCatalog.DefaultViewLabels, migrated.DefaultRaidLabels.Take(3));
        Assert.Contains("阆风悬城·25人普通", migrated.DefaultRaidLabels);
        Assert.Equal(["my-role"], migrated.RoleOrder);
        Assert.Equal(["my-role"], migrated.FavoriteRoleKeys);
        Assert.True(File.Exists(path + ".before-cangsheng"));
        var again = new BossCdPreferenceStore(temp.Path).Get(2);
        Assert.Equal(migrated.DefaultRaidLabels, again.DefaultRaidLabels);
    }

    [Fact]
    public void DailyCalendar_UsesChinaSevenAmResetInsteadOfComputerDate()
    {
        var calendar = new DailyDungeonCalendar("""
            {"Days":[{"date":"2026-11-13","war":"大战！英雄大阳津"},{"date":"2026-11-14","war":"大战！英雄玄元观"}]}
            """);
        Assert.Equal("大战！英雄大阳津", calendar.ForTime(new DateTimeOffset(2026, 11, 14, 6, 59, 0, TimeSpan.FromHours(8))));
        Assert.Equal("大战！英雄玄元观", calendar.ForTime(new DateTimeOffset(2026, 11, 14, 7, 0, 0, TimeSpan.FromHours(8))));
        Assert.Null(calendar.ForTime(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.FromHours(8))));
    }

    private static StructuredLedgerSession Session() => new(
        0, 1, DateTime.Today, "role", "角色", "服务器", "其他", "", "", "", "", "scan:one", false,
        default, default,
        [new(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 100, "", "", LedgerValueOrigin.Scan),
         new(0, LedgerFlowDirection.Expense, LedgerTransactionCategory.Purchase, 20, "物品", "", LedgerValueOrigin.Scan)],
        [new(0, LedgerDropCategory.OwnEquipment, "物品", 20, "", LedgerValueOrigin.Scan),
         new(0, LedgerDropCategory.Special, "玄晶", 0, "", LedgerValueOrigin.Scan)],
        [new(0, DateTime.Today, "JCL", "", "2026-11-14-12-00-00-英雄玄元观(843)-应天尺(1).jcl")]);

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "jx3-ledger-edit-" + Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, true);
    }
}
