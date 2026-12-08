using System.IO.Compression;
using JX3ConfigSwitcher.Ledger;
using JX3ConfigSwitcher.Services;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Tests;

public sealed class LedgerBackendTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n　")]
    public void BlankRaidNames_UseDefaultForSaveUpdateAndEdit(string? name)
    {
        using var temp = new TempWorkspace();
        var repository = new StructuredLedgerRepository(temp.Root);
        var source = CreateSession(1, "blank-name") with { RaidName = name! };
        var saved = repository.SaveSession(source);
        Assert.Equal(LedgerRaidName.DefaultName, saved.RaidName);
        Assert.Equal(source.Income, saved.Income);
        Assert.Equal(source.Expense, saved.Expense);
        Assert.Equal(source.SourceId, saved.SourceId);
        Assert.Equal(source.Evidence.Select(item => item.Text), saved.Evidence.Select(item => item.Text));
        var updated = repository.SaveSession(saved with { RaidName = name! });
        Assert.Equal(saved.Id, updated.Id);
        Assert.Equal(LedgerRaidName.DefaultName, updated.RaidName);
        var draft = new LedgerSessionEditDraft(saved, LedgerEditField.RaidName) { Text = name! };
        Assert.True(draft.TryBuild(out var edited, out var error));
        Assert.Empty(error);
        Assert.Equal(LedgerRaidName.DefaultName, edited.RaidName);
    }

    [Fact]
    public void LegacyMigration_BlankOldNamesDoNotBlockStartup_AndPreserveMoneyAndLinks()
    {
        using var temp = new TempWorkspace();
        var legacy = new LedgerRepository(temp.Root);
        legacy.AddEntry(new LedgerEntryRecord(0, DateTime.Today, "团队副本", "", "", "role", "角色", "服务器", 7,
            LedgerEntryType.Income, 100, 0, "", "", "聊天结算扫描：blank-source", "工资", "聊天"));
        legacy.AddEntry(new LedgerEntryRecord(0, DateTime.Today, "团队副本", "　", "", "role", "角色", "服务器", 7,
            LedgerEntryType.Expense, 30, 0, "", "", "聊天结算扫描：blank-source", "", "聊天"));
        Assert.All(legacy.GetEntries(7), row => Assert.Equal(LedgerRaidName.DefaultName, row.RaidName));
        // Reproduce pre-fix rows written by an older executable, bypassing the new write guard.
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(temp.Root, "data", "couchpotato.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE ledger_entries SET raid_name='   ';";
            command.ExecuteNonQuery();
        }
        var repository = new StructuredLedgerRepository(temp.Root);
        Assert.Equal(2, repository.MigrateLegacyEntries());
        Assert.Equal(0, repository.MigrateLegacyEntries());
        var migrated = Assert.Single(repository.GetSessions(7));
        Assert.Equal(LedgerRaidName.DefaultName, migrated.RaidName);
        Assert.Equal(100, migrated.Income);
        Assert.Equal(30, migrated.Expense);
        Assert.Equal("blank-source", migrated.SourceId);
        Assert.Equal(2, migrated.Evidence.Count);
    }

    [Fact]
    public void LedgerRepository_Persists_And_Replaces_Pending_Candidate_Edits()
    {
        using var temp = new TempWorkspace();
        var repository = new LedgerRepository(temp.Root);
        var source = new MingYiGkpLedgerRecord("chat:one", "account", "原副本", DateTime.Now,
            100, 20, 25, 1, [new MingYiOwnDrop("装备甲", 20, "聊天")], [], "角色", "服务器", "摘要");
        repository.UpsertPendingCandidate(new PendingLedgerCandidateRecord(7, source, "修改副本", 120, 30, "玄晶"));

        var restored = Assert.Single(repository.GetPendingCandidates(7));
        Assert.Equal("chat:one", restored.Record.SourceId);
        Assert.Equal("修改副本", restored.RaidName);
        Assert.Equal(120, restored.IncomeGold);
        Assert.Equal("玄晶", restored.SpecialDrop);

        repository.ReplacePendingCandidates(7, []);
        Assert.Empty(repository.GetPendingCandidates(7));
    }

    [Fact]
    public void StructuredRepository_Saves_Updates_And_Isolates_Profile()
    {
        using var temp = new TempWorkspace();
        var repository = new StructuredLedgerRepository(temp.Root);
        var saved = repository.SaveSession(CreateSession(1, "chat:one"));

        Assert.True(saved.Id > 0);
        Assert.Equal(1280, saved.Income);
        Assert.Equal(340, saved.Expense);
        Assert.Equal(2, saved.Transactions.Count);
        Assert.Single(saved.Drops);
        Assert.Single(saved.Evidence);

        var updated = repository.SaveSession(saved with
        {
            TeamName = "固定团",
            SniperName = "黑手甲",
            Transactions = [new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 1500, "", "已校正", LedgerValueOrigin.User)],
            Drops = []
        });

        Assert.Equal(saved.Id, updated.Id);
        Assert.Equal("固定团", updated.TeamName);
        Assert.Equal("黑手甲", updated.SniperName);
        Assert.Equal(1500, updated.Net);
        Assert.Single(updated.Transactions);
        Assert.Empty(updated.Drops);
        Assert.Single(repository.GetSessions(1));
        Assert.Empty(repository.GetSessions(2));
        Assert.True(repository.ContainsSource(1, "chat:one"));

        repository.DeleteSessions(2, [saved.Id]);
        Assert.NotNull(repository.GetSession(saved.Id));
        repository.DeleteSessions(1, [saved.Id]);
        Assert.Null(repository.GetSession(saved.Id));
    }

    [Fact]
    public void StructuredRepository_Migrates_Legacy_Income_And_Expense_Once()
    {
        using var temp = new TempWorkspace();
        var legacy = new LedgerRepository(temp.Root);
        var time = new DateTime(2026, 7, 18, 21, 40, 0);
        legacy.AddEntry(new LedgerEntryRecord(0, time, "团队副本", "25人英雄阆风悬城", "", "acc/server/role", "角色", "服务器", 7,
            LedgerEntryType.Income, 2800, 1, "装备甲（1000 金）", "玄晶", "聊天结算扫描：account:chat:123", "工资", "聊天"));
        legacy.AddEntry(new LedgerEntryRecord(0, time, "团队副本", "25人英雄阆风悬城", "", "acc/server/role", "角色", "服务器", 7,
            LedgerEntryType.Expense, 1000, 0, "", "", "聊天结算扫描：account:chat:123", "", "聊天"));

        var repository = new StructuredLedgerRepository(temp.Root);
        Assert.Equal(2, repository.MigrateLegacyEntries());
        Assert.Equal(0, repository.MigrateLegacyEntries());

        var session = Assert.Single(repository.GetSessions(7));
        Assert.Equal(2800, session.Income);
        Assert.Equal(1000, session.Expense);
        Assert.Contains(session.Transactions, item => item.Category == LedgerTransactionCategory.Wage);
        Assert.Contains(session.Transactions, item => item.Category == LedgerTransactionCategory.Purchase);
        Assert.Contains(session.Drops, item => item.Category == LedgerDropCategory.OwnEquipment);
        Assert.Contains(session.Drops, item => item.Category == LedgerDropCategory.Special && item.Name == "玄晶");
    }

    [Fact]
    public void StructuredRepository_Persists_Weekly_Cd_Cadence()
    {
        using var temp = new TempWorkspace();
        var repository = new StructuredLedgerRepository(temp.Root);
        repository.ReplaceWeeklyTargets(4, "role",
        [
            new WeeklyCdTarget(4, "role", "特殊十人本", DateTime.Now, RaidCdCadence.TwiceWeekly),
            new WeeklyCdTarget(4, "role", "普通周常", DateTime.Now, RaidCdCadence.Weekly)
        ]);

        var targets = repository.GetWeeklyTargets(4);
        Assert.Equal(2, targets.Count);
        Assert.Contains(targets, item => item.RaidName == "特殊十人本" && item.Cadence == RaidCdCadence.TwiceWeekly);
        Assert.Contains(targets, item => item.RaidName == "普通周常" && item.Cadence == RaidCdCadence.Weekly);
    }

    [Fact]
    public void StructuredRepository_RepairScan_Replaces_StaleScanValues_And_Preserves_UserValues()
    {
        using var temp = new TempWorkspace();
        var repository = new StructuredLedgerRepository(temp.Root);
        var saved = repository.SaveSession(CreateSession(1, "chat:repair") with
        {
            TeamName = "固定团",
            Note = "用户备注",
            Transactions =
            [
                new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 11187.87m, "", "", LedgerValueOrigin.Scan),
                new StructuredLedgerTransaction(0, LedgerFlowDirection.Expense, LedgerTransactionCategory.Fine, 100, "", "", LedgerValueOrigin.User)
            ],
            Drops = [new StructuredLedgerDrop(0, LedgerDropCategory.Special, "玄晶", 0, "", LedgerValueOrigin.User)]
        });
        var rescanned = CreateSession(1, "chat:repair") with
        {
            Transactions = [new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 440, "", "", LedgerValueOrigin.Scan)],
            Drops = []
        };

        Assert.True(repository.RepairScannedSession(rescanned));
        Assert.False(repository.RepairScannedSession(rescanned));

        var repaired = repository.GetSession(saved.Id)!;
        Assert.Equal("固定团", repaired.TeamName);
        Assert.Equal("用户备注", repaired.Note);
        Assert.Equal(440, repaired.Transactions.Single(item => item.Origin == LedgerValueOrigin.Scan).Amount);
        Assert.Contains(repaired.Transactions, item => item.Origin == LedgerValueOrigin.User && item.Category == LedgerTransactionCategory.Fine);
        Assert.Contains(repaired.Drops, item => item.Origin == LedgerValueOrigin.User && item.Name == "玄晶");
    }

    [Fact]
    public void StartupMaintenance_Skips_When_Nothing_Changed_And_Reruns_After_Any_Edit()
    {
        using var temp = new TempWorkspace();
        var legacy = new LedgerRepository(temp.Root);
        var time = new DateTime(2026, 7, 1, 22, 50, 0);
        legacy.AddEntry(new LedgerEntryRecord(0, time, "团队副本", "25人普通阆风悬城", "", "role", "断宿", "斗转星移", 2,
            LedgerEntryType.Income, 4130, 0, "", "", "聊天结算扫描：old:chat:1", "工资", "聊天"));
        var repository = new StructuredLedgerRepository(temp.Root);
        var catalog = JX3ConfigSwitcher.Services.DungeonCatalog.Load();
        repository.MigrateLegacyEntries();
        var session = Assert.Single(repository.GetSessions(2));
        var stale = new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 0.3m, "", "", LedgerValueOrigin.Scan);
        repository.SaveSession(session with { Transactions = [stale] });

        // 第一次：有活要干，不能跳过。
        var first = repository.RunStartupMaintenance(catalog);
        Assert.False(first.Skipped);
        Assert.Equal(1, first.Repaired);
        Assert.Equal(4130, repository.GetSession(session.Id)!.Income);

        // 第二次：什么都没变，直接跳过。
        Assert.True(repository.RunStartupMaintenance(catalog).Skipped);

        // 数据又被改坏：必须重新执行并修好，不能因为“上次跑过”就跳过。
        repository.SaveSession(repository.GetSession(session.Id)! with { Transactions = [stale] });
        var third = repository.RunStartupMaintenance(catalog);
        Assert.False(third.Skipped);
        Assert.Equal(1, third.Repaired);
        Assert.Equal(4130, repository.GetSession(session.Id)!.Income);
        Assert.True(repository.RunStartupMaintenance(catalog).Skipped);

        // 副本目录变了（联网更新后）：也要重跑。
        var otherCatalog = JX3ConfigSwitcher.Services.DungeonCatalog.Parse("{}");
        Assert.False(repository.RunStartupMaintenance(otherCatalog).Skipped);
    }

    [Fact]
    public void StructuredRepository_Repairs_Linked_History_Outside_The_Rescan_Window()
    {
        using var temp = new TempWorkspace();
        var legacy = new LedgerRepository(temp.Root);
        var time = new DateTime(2026, 7, 1, 22, 50, 0);
        legacy.AddEntry(new LedgerEntryRecord(0, time, "团队副本", "25人普通阆风悬城", "", "role", "断宿", "斗转星移", 2,
            LedgerEntryType.Income, 4130, 0, "", "", "聊天结算扫描：old:chat:1", "工资", "聊天"));
        var repository = new StructuredLedgerRepository(temp.Root);
        repository.MigrateLegacyEntries();
        var session = Assert.Single(repository.GetSessions(2));
        repository.SaveSession(session with
        {
            TeamName = "固定团",
            Transactions = [new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 0.3m, "", "", LedgerValueOrigin.Scan)]
        });

        Assert.Equal(1, repository.RepairLinkedScannedSessionsFromLegacy());
        Assert.Equal(0, repository.RepairLinkedScannedSessionsFromLegacy());
        var repaired = repository.GetSession(session.Id)!;
        Assert.Equal(4130, repaired.Income);
        Assert.Equal("固定团", repaired.TeamName);
    }

    [Fact]
    public void StructuredRepository_Migrates_Old_ChatMoney_Units_Once()
    {
        using var temp = new TempWorkspace();
        var legacy = new LedgerRepository(temp.Root);
        legacy.AddEntry(new LedgerEntryRecord(0, DateTime.Today, "其他", "其他收入", "", "role", "角色", "服务器", 2,
            LedgerEntryType.Income, 312047.15m, 0, "", "", "聊天结算扫描：account:chat-money:1", "其他", "聊天"));
        var repository = new StructuredLedgerRepository(temp.Root);
        repository.MigrateLegacyEntries();

        Assert.Equal(2, repository.MigrateChatMoneyUnits());
        Assert.Equal(0, repository.MigrateChatMoneyUnits());
        Assert.Equal(3120m, Assert.Single(legacy.GetEntries(2)).Gold);
        Assert.Equal(3120m, Assert.Single(repository.GetSessions(2)).Income);
    }

    [Fact]
    public void StructuredRepository_TeamTags_Are_ProfileScoped_And_Replaceable()
    {
        using var temp = new TempWorkspace();
        var repository = new StructuredLedgerRepository(temp.Root);
        var first = repository.SaveTeamTag(new LedgerTeamTag(0, 1, "固定一团", "团长甲", "周六", default, default));
        repository.SaveTeamTag(new LedgerTeamTag(0, 2, "固定二团", "团长乙", "周日", default, default));

        Assert.Equal("固定一团", Assert.Single(repository.GetTeamTags(1)).Name);
        Assert.Equal("固定二团", Assert.Single(repository.GetTeamTags(2)).Name);

        repository.ReplaceProfileTeamTags(1, [first with { Leader = "新团长" }]);
        Assert.Equal("新团长", Assert.Single(repository.GetTeamTags(1)).Leader);
        Assert.Equal("固定二团", Assert.Single(repository.GetTeamTags(2)).Name);
    }

    [Fact]
    public void Analytics_Builds_Overview_Blackbook_And_Monthly_Report()
    {
        var july = CreateSession(1, "one") with { SniperName = "黑手甲" };
        var second = CreateSession(1, "two") with
        {
            OccurredAt = new DateTime(2026, 7, 19, 20, 0, 0),
            CharacterName = "角色乙",
            RaidName = "25人普通阆风悬城",
            SniperName = "黑手乙",
            Transactions =
            [
                new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 800, "", "", LedgerValueOrigin.Scan),
                new StructuredLedgerTransaction(0, LedgerFlowDirection.Expense, LedgerTransactionCategory.Fine, 100, "", "", LedgerValueOrigin.User)
            ]
        };
        var june = CreateSession(1, "old") with { OccurredAt = new DateTime(2026, 6, 20), Transactions = [new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 500, "", "", LedgerValueOrigin.Scan)] };
        var service = new LedgerAnalyticsService();

        var overview = service.BuildOverview([july, second, june], new DateTime(2026, 7, 1), new DateTime(2026, 8, 1), new DateTime(2026, 7, 1));
        Assert.Equal(2, overview.SessionCount);
        Assert.Equal(2080, overview.Income);
        Assert.Equal(440, overview.Expense);
        Assert.Equal(31, overview.CurrentMonthActivity.Count);
        Assert.Equal(2, overview.Snipers.Count);
        Assert.Contains(overview.ExpenseCategories, item => item.Category == LedgerTransactionCategory.Fine && item.Amount == 100);

        var report = service.BuildMonthly([july, second, june], 2026, 7);
        Assert.Equal(2, report.SessionCount);
        Assert.Equal(1640, report.Net);
        Assert.NotNull(report.NetMonthOverMonth);
        Assert.Equal(6, report.SixMonthTrend.Count);
        Assert.Equal(2, report.DropCount);
        Assert.Contains(report.MostActiveCharacter, new[] { "角色甲", "角色乙" });
    }

    [Fact]
    public void Analytics_Separates_Dungeon_And_Other_Income()
    {
        var dungeon = CreateSession(1, "dungeon");
        var other = CreateSession(1, "other") with
        {
            RaidName = "其他收入",
            Transactions = [new StructuredLedgerTransaction(0, LedgerFlowDirection.Income,
                LedgerTransactionCategory.OtherIncome, 417, "", "", LedgerValueOrigin.Scan)]
        };
        var service = new LedgerAnalyticsService();

        var overview = service.BuildOverview([dungeon, other], new DateTime(2026, 7, 1), new DateTime(2026, 8, 1));
        Assert.Equal(1, overview.SessionCount);
        Assert.Equal(1280, overview.DungeonIncome);
        Assert.Equal(417, overview.OtherIncome);
        Assert.DoesNotContain(overview.Raids, item => item.Name == "其他收入");

        var monthly = service.BuildMonthly([dungeon, other], 2026, 7);
        Assert.Equal(1, monthly.SessionCount);
        Assert.Equal(1280, monthly.DungeonIncome);
        Assert.Equal(417, monthly.OtherIncome);
    }

    [Fact]
    public void WeeklyCdService_Uses_Monday_Seven_Am_And_Builds_Six_Week_Statuses()
    {
        var reference = new DateTime(2026, 7, 20, 6, 30, 0); // Monday before reset still belongs to prior week.
        var weekStart = WeeklyCdService.GetWeekStart(reference);
        Assert.Equal(new DateTime(2026, 7, 13, 7, 0, 0), weekStart);
        var targets = new[] { new WeeklyCdTarget(1, "role", "阆普通", DateTime.Now) };
        var lockouts = new[]
        {
            new BossLockoutRecord(1, "role", "阆普通", "笑妆娘", weekStart.AddDays(1), weekStart.AddDays(7)),
            new BossLockoutRecord(2, "role", "阆普通", "唐醉", weekStart.AddDays(1), weekStart.AddDays(7))
        };

        var statuses = new WeeklyCdService().BuildStatuses(1, targets, lockouts, reference, 6);
        Assert.Equal(6, statuses.Count);
        Assert.Equal(WeeklyCdCompletion.Partial, statuses[0].Completion);
        Assert.Equal(2, statuses[0].ClearedBosses);
        Assert.All(statuses.Skip(1), item => Assert.Equal(WeeklyCdCompletion.NotStarted, item.Completion));
    }

    [Fact]
    public void WeeklyCdService_Splits_Ten_Player_Raids_At_Friday_Seven_Am()
    {
        var weekStart = new DateTime(2026, 7, 13, 7, 0, 0);
        var target = new WeeklyCdTarget(1, "role", "阆风悬城·10人普通", weekStart);
        var lockouts = new[]
        {
            new BossLockoutRecord(1, "role", target.RaidName, "笑妆娘", weekStart.AddHours(2), weekStart.AddDays(4)),
            new BossLockoutRecord(2, "role", target.RaidName, "笑妆娘", weekStart.AddDays(4).AddHours(2), weekStart.AddDays(7))
        };

        var statuses = new WeeklyCdService().BuildStatuses(1, [target], lockouts, weekStart.AddDays(5), 1);

        Assert.Equal(2, statuses.Count);
        Assert.Equal((weekStart, weekStart.AddDays(4)), (statuses[0].PeriodStart, statuses[0].PeriodEnd));
        Assert.Equal((weekStart.AddDays(4), weekStart.AddDays(7)), (statuses[1].PeriodStart, statuses[1].PeriodEnd));
        Assert.All(statuses, item => Assert.Equal(1, item.ClearedBosses));
        Assert.Equal([1, 2], statuses.Select(item => item.PeriodIndex));
        Assert.All(statuses, item => Assert.Equal(2, item.PeriodCount));
    }

    [Fact]
    public void DungeonCdReader_Matches_New_ServerSuffixed_Character_Names()
    {
        var row = new DungeonCdRow("account-a", "电信区", "斗转星移", "戍月·斗转星移", 794,
            [true, true, true, true, true], DateTime.Now);

        Assert.True(MingYiDungeonCdReader.MatchesCharacter(row, "account-a", "戍月"));
        Assert.False(MingYiDungeonCdReader.MatchesCharacter(row, "account-b", "戍月"));
        Assert.False(MingYiDungeonCdReader.MatchesCharacter(row, "account-a", "断宿"));
    }

    [Theory]
    [InlineData("阆风悬城·10人普通", 2026, 7, 17, 7)]
    [InlineData("阆风悬城·25人英雄", 2026, 7, 20, 7)]
    public void BossCd_Next_Reset_Depends_On_Raid_Size(string raidName, int year, int month, int day, int hour)
    {
        var clearedAt = new DateTime(2026, 7, 14, 20, 0, 0);
        Assert.Equal(new DateTime(year, month, day, hour, 0, 0), RaidBossCatalog.GetNextReset(clearedAt, raidName));
    }

    [Fact]
    public void ScannedSessionFactory_Preserves_Categories_Drops_And_Chat_Evidence()
    {
        var time = new DateTime(2026, 7, 18, 21, 40, 0);
        var scanned = new MingYiGkpLedgerRecord(
            "account:chat:1", "account", "25人英雄阆风悬城", time, 1280, 340, 25, 1,
            [new MingYiOwnDrop("装备甲", 340, "购买")], [], "角色甲", "服务器", "结算摘要", "工资", "聊天",
            [new MingYiLedgerEvidence(time, "MSG_ROOM", "团长", "每人底薪：1280金")]);

        var session = ScannedLedgerSessionFactory.Create(scanned, 3, "account/server/role");

        Assert.Equal(3, session.ProfileId);
        Assert.Equal("25人英雄", session.Difficulty);
        Assert.Contains(session.Transactions, item => item.Category == LedgerTransactionCategory.Wage && item.Amount == 1280);
        Assert.Contains(session.Transactions, item => item.Category == LedgerTransactionCategory.Purchase && item.Amount == 340);
        Assert.Equal("装备甲", Assert.Single(session.Drops).Name);
        Assert.Equal("每人底薪：1280金", Assert.Single(session.Evidence).Text);
    }

    [Fact]
    public void TotalDataBackup_Exports_Validates_Stages_And_Applies_On_Restart()
    {
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        paths.EnsureCreated();
        CreateDatabase(paths.DatabasePath, "app-value");
        CreateDatabase(Path.Combine(paths.DataDirectory, "couchpotato.db"), "ledger-value");
        File.WriteAllText(paths.SettingsPath, "original-settings");
        Directory.CreateDirectory(paths.MacroPresetDirectory);
        File.WriteAllText(Path.Combine(paths.MacroPresetDirectory, "preset.json"), "{}");
        Directory.CreateDirectory(paths.LogDirectory);
        File.WriteAllText(Path.Combine(paths.LogDirectory, "ignored.log"), "secret log");

        var package = Path.Combine(temp.Root, "all-data.jx3backup");
        var service = new TotalDataBackupService(paths);
        var manifest = service.Export(package);
        var inspection = service.Inspect(package);

        Assert.True(inspection.IsValid, string.Join("; ", inspection.Errors));
        Assert.Contains(manifest.Files, item => item.Path == "data/app.db");
        Assert.Contains(manifest.Files, item => item.Path == "data/couchpotato.db");
        Assert.DoesNotContain(manifest.Files, item => item.Path.Contains("logs", StringComparison.OrdinalIgnoreCase));

        File.WriteAllText(paths.SettingsPath, "local-newer-settings");
        service.StageImport(package);
        var rollback = TotalDataBackupService.ApplyPendingImportIfPresent(temp.Root);

        Assert.NotNull(rollback);
        Assert.Equal("original-settings", File.ReadAllText(paths.SettingsPath));
        Assert.Equal("local-newer-settings", File.ReadAllText(Path.Combine(rollback!, "appsettings.json")));
        Assert.Null(TotalDataBackupService.ApplyPendingImportIfPresent(temp.Root));
    }

    [Fact]
    public void TotalDataBackup_Rejects_Tampered_Payload()
    {
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        paths.EnsureCreated();
        CreateDatabase(paths.DatabasePath, "value");
        CreateDatabase(Path.Combine(paths.DataDirectory, "couchpotato.db"), "ledger-value");
        File.WriteAllText(paths.SettingsPath, "settings");
        var package = Path.Combine(temp.Root, "tampered.jx3backup");
        var service = new TotalDataBackupService(paths);
        service.Export(package);

        using (var archive = ZipFile.Open(package, ZipArchiveMode.Update))
        {
            archive.GetEntry("data/appsettings.json")!.Delete();
            var entry = archive.CreateEntry("data/appsettings.json");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("tampered");
        }

        var inspection = service.Inspect(package);
        Assert.False(inspection.IsValid);
        Assert.Contains(inspection.Errors, error => error.Contains("校验失败", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => service.StageImport(package));
    }

    [Fact]
    public void PendingTotalImport_Is_Revalidated_Before_Startup_Replacement()
    {
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        paths.EnsureCreated();
        CreateDatabase(paths.DatabasePath, "app");
        CreateDatabase(Path.Combine(paths.DataDirectory, "couchpotato.db"), "ledger");
        File.WriteAllText(paths.SettingsPath, "original");
        var service = new TotalDataBackupService(paths);
        var package = Path.Combine(temp.Root, "valid.jx3backup");
        service.Export(package);
        var pending = service.StageImport(package);
        File.WriteAllText(Path.Combine(pending.StagingDirectory, "data", "appsettings.json"), "changed-after-validation");

        Assert.Throws<InvalidDataException>(() => TotalDataBackupService.ApplyPendingImportIfPresent(temp.Root));
        Assert.Equal("original", File.ReadAllText(paths.SettingsPath));
    }

    private static StructuredLedgerSession CreateSession(long profileId, string sourceId) => new(
        0,
        profileId,
        new DateTime(2026, 7, 18, 21, 40, 0),
        "account/server/role",
        "角色甲",
        "服务器",
        "25人英雄阆风悬城",
        "25人英雄",
        "",
        "",
        "",
        sourceId,
        false,
        default,
        default,
        [
            new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage, 1280, "", "", LedgerValueOrigin.Scan),
            new StructuredLedgerTransaction(0, LedgerFlowDirection.Expense, LedgerTransactionCategory.Purchase, 340, "装备甲", "", LedgerValueOrigin.Scan)
        ],
        [new StructuredLedgerDrop(0, LedgerDropCategory.OwnEquipment, "装备甲", 340, "", LedgerValueOrigin.Scan)],
        [new LedgerChatEvidence(0, new DateTime(2026, 7, 18, 21, 40, 0), "MSG_ROOM", "", "每人底薪：1280金")]);

    private static void CreateDatabase(string path, string value)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE sample(value TEXT NOT NULL); INSERT INTO sample VALUES($value);";
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "JX3ConfigSwitcherLedgerBackendTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
    }
}
