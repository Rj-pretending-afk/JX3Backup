using System.Runtime.ExceptionServices;
using System.Threading;
using JX3ConfigSwitcher.Ledger;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Profiles;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Tests;

public sealed class LedgerSelectionRegressionTests
{
    [Fact]
    public void BossCdDefault_ShowsCurrentLuoyangAndOwnedProgress_NotOldAllowlistsOrOtherProfiles()
    {
        RunSta(() =>
        {
            using var temp = new TemporaryDirectory();
            var profiles = new ShellProfileStore(temp.Path);
            var profile = Assert.Single(profiles.GetProfiles());
            var other = profiles.CreateProfile("其他用户");
            var played = new CharacterConfig("mine", "服务器", "已打角色", "C:\\game\\one", []);
            var idle = new CharacterConfig("mine", "服务器", "未打角色", "C:\\game\\two", []);
            var foreign = new CharacterConfig("other", "服务器", "其他角色", "C:\\game\\three", []);
            var archived = new CharacterConfig("mine", "服务器", "归档角色", "C:\\game\\four", []);
            foreach (var role in new[] { played, idle, foreign, archived })
            {
                profiles.UpsertRole(role);
                profiles.AssignRole(role.Key, role == foreign ? other.Id : profile.Id);
            }
            profiles.SetRoleArchived(archived.Key, true);
            var catalog = DungeonCatalog.Load();
            var oldRaids = catalog.Seasons.SelectMany(season => season.TeamRaids)
                .Where(raid => !DungeonCatalog.DefaultViewLabels.Contains(raid.Label))
                .DistinctBy(raid => raid.Label).Take(4).ToList();
            Assert.Equal(4, oldRaids.Count);
            var legacy = new LedgerRepository(temp.Path);
            legacy.MarkBossCleared(played.Key, oldRaids[0].Label, oldRaids[0].Bosses[0], DateTime.Now);
            legacy.MarkBossCleared(foreign.Key, oldRaids[1].Label, oldRaids[1].Bosses[0], DateTime.Now);
            legacy.MarkBossCleared(archived.Key, oldRaids[2].Label, oldRaids[2].Bosses[0], DateTime.Now);
            var preferences = new BossCdPreferenceStore(temp.Path);
            preferences.Save(profile.Id, new BossCdProfilePreferences
            {
                HasCustomizedDefaultRaids = true,
                DefaultRaidLabels = [oldRaids[3].Label]
            });
            var vm = new LedgerViewModel(profiles, legacy, bossCdPreferenceStore: preferences,
                structuredLedgerRepository: new StructuredLedgerRepository(temp.Path));
            vm.SelectedProfile = vm.Profiles.Single(item => item.Id == profile.Id);

            Assert.Equal(ProfileCdScope.Default, vm.ProfileCdScope);
            var expected = DungeonCatalog.DefaultViewLabels.Append(oldRaids[0].Label).Order().ToList();
            Assert.Equal(expected, vm.ProfileCdRaidRows.Select(row => row.FullName).Order().ToList());
            Assert.Equal(expected, vm.WeeklyCdRaidRows.Select(row => row.FullName).Order().ToList());
            Assert.Equal(2, vm.ProfileCdCharColumns.Count);
            Assert.Contains(vm.ProfileCdCharColumns, role => role.CharacterKey == idle.Key);

            vm.ToggleHiddenProfileCdRaid(vm.ProfileCdRaidRows.Single(row => row.FullName == oldRaids[0].Label));
            Assert.DoesNotContain(vm.ProfileCdRaidRows, row => row.FullName == oldRaids[0].Label);
            vm.ProfileCdScope = ProfileCdScope.All;
            vm.ToggleHiddenProfileCdRaid(vm.ProfileCdRaidRows.Single(row => row.FullName == oldRaids[0].Label));
            vm.ProfileCdScope = ProfileCdScope.Default;
            Assert.Contains(vm.ProfileCdRaidRows, row => row.FullName == oldRaids[0].Label);

            legacy.DeleteLockout(played.Key, oldRaids[0].Label, oldRaids[0].Bosses[0]);
            vm.ProfileCdScope = ProfileCdScope.All;
            vm.ProfileCdScope = ProfileCdScope.Default;
            Assert.Equal(DungeonCatalog.DefaultViewLabels.Order(), vm.ProfileCdRaidRows.Select(row => row.FullName).Order());
        });
    }

    [Fact]
    public void DetailedSelection_AllCheckboxAndRefreshUseTheSameState()
    {
        RunSta(() =>
        {
            using var temp = new TemporaryDirectory();
            var profiles = new ShellProfileStore(temp.Path);
            var profile = Assert.Single(profiles.GetProfiles());
            var legacy = new LedgerRepository(temp.Path);
            var structured = new StructuredLedgerRepository(temp.Path);
            structured.SaveSession(Session(profile.Id, "one"));
            structured.SaveSession(Session(profile.Id, "two"));
            var vm = new LedgerViewModel(profiles, legacy, bossCdPreferenceStore: new BossCdPreferenceStore(temp.Path),
                structuredLedgerRepository: structured);

            vm.DetailedSessions[0].IsSelected = true;
            vm.DetailedSessions[0].IsExpanded = true;
            Assert.Equal(1, vm.SelectedDetailedSessionCount);
            Assert.Null(vm.AllDetailedSessionsSelected);
            vm.RefreshOverviewRangeCommand.Execute(null);
            Assert.Equal(1, vm.SelectedDetailedSessionCount);
            Assert.Single(vm.DetailedSessions, item => item.IsExpanded);
            vm.SelectAllDetailedSessionsCommand.Execute(null);
            Assert.Equal(2, vm.SelectedDetailedSessionCount);
            Assert.True(vm.AllDetailedSessionsSelected);
            vm.ClearDetailedSelectionCommand.Execute(null);
            Assert.Equal(0, vm.SelectedDetailedSessionCount);
            Assert.False(vm.AllDetailedSessionsSelected);
            vm.AllDetailedSessionsSelected = true;
            Assert.All(vm.DetailedSessions, item => Assert.True(item.IsSelected));
        });
    }

    [Fact]
    public void BatchDelete_RemovesAllSelectedAndLinkedLegacyRows_AndUndoRestoresThem()
    {
        RunSta(() =>
        {
            using var temp = new TemporaryDirectory();
            var profiles = new ShellProfileStore(temp.Path);
            var profile = Assert.Single(profiles.GetProfiles());
            var other = profiles.CreateProfile("另一个用户");
            var legacy = new LedgerRepository(temp.Path);
            legacy.AddEntry(new LedgerEntryRecord(0, DateTime.Today, "副本", "洛阳之战", "整场",
                "role", "角色", "服务器", profile.Id, LedgerEntryType.Income, 100, 0, "", "", ""));
            var structured = new StructuredLedgerRepository(temp.Path);
            structured.MigrateLegacyEntries();
            structured.SaveSession(Session(profile.Id, "second"));
            var untouched = structured.SaveSession(Session(other.Id, "other"));
            var vm = new LedgerViewModel(profiles, legacy, bossCdPreferenceStore: new BossCdPreferenceStore(temp.Path),
                structuredLedgerRepository: structured);
            vm.SelectedProfile = vm.Profiles.Single(item => item.Id == profile.Id);
            Assert.False(vm.CanUndoLedger);
            Assert.False(vm.CanRedoLedger);
            vm.SelectAllDetailedSessionsCommand.Execute(null);
            vm.DeleteSelectedDetailedSessionsCommand.Execute(null);
            Assert.True(vm.CanUndoLedger);
            Assert.False(vm.CanRedoLedger);

            Assert.Empty(structured.GetSessions(profile.Id));
            Assert.Empty(legacy.GetEntries(profile.Id));
            Assert.Empty(vm.DetailedSessions);
            Assert.Empty(vm.OverviewDays);
            Assert.NotNull(structured.GetSession(untouched.Id));
            Assert.Contains("second", legacy.GetIgnoredSources(profile.Id));
            Assert.Equal(0, structured.MigrateLegacyEntries());

            vm.UndoLedgerCommand.Execute(null);
            Assert.False(vm.CanUndoLedger);
            Assert.True(vm.CanRedoLedger);
            Assert.Equal(2, structured.GetSessions(profile.Id).Count);
            Assert.Single(legacy.GetEntries(profile.Id));
            Assert.DoesNotContain("second", legacy.GetIgnoredSources(profile.Id));
            vm.RedoLedgerCommand.Execute(null);
            Assert.True(vm.CanUndoLedger);
            Assert.False(vm.CanRedoLedger);
            Assert.Empty(structured.GetSessions(profile.Id));
            Assert.NotNull(structured.GetSession(untouched.Id));
        });
    }

    [Fact]
    public void SingleInstance_RejectsAnotherThread_AndCanBeReopened()
    {
        using var temp = new TemporaryDirectory();
        var first = new SingleInstanceLease(temp.Path);
        Assert.True(first.IsPrimary);
        SingleInstanceLease? secondaryLease = null;
        var thread = new Thread(() => secondaryLease = new SingleInstanceLease(temp.Path));
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        using var secondary = secondaryLease!;
        Assert.False(secondary.IsPrimary);
        first.Dispose();
        using var reopened = new SingleInstanceLease(temp.Path);
        Assert.True(reopened.IsPrimary);
        using var otherDirectory = new SingleInstanceLease(System.IO.Path.Combine(temp.Path, "other"));
        Assert.True(otherDirectory.IsPrimary);
    }

    private static StructuredLedgerSession Session(long profileId, string source) => new(
        0, profileId, DateTime.Today, "role", "角色", "服务器", "洛阳之战", "25人普通",
        "", "", "", source, true, default, default,
        [new StructuredLedgerTransaction(0, LedgerFlowDirection.Income, LedgerTransactionCategory.Wage,
            100, "", "", LedgerValueOrigin.User)], [], []);

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "账本操作不应阻塞");
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "jx3-ledger-selection-" + Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, true);
    }
}
