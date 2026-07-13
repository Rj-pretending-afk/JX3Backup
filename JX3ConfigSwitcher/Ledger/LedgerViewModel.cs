using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JX3ConfigSwitcher.Profiles;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;
using BackupMainViewModel = JX3ConfigSwitcher.ViewModels.MainViewModel;
using MessageBox = JX3ConfigSwitcher.Views.AppDialog;

namespace JX3ConfigSwitcher.Ledger;

public sealed partial class LedgerRoleViewModel : ObservableObject
{
    public LedgerRoleViewModel(CharacterConfig character, ShellRoleAssignment? assignment, ShellProfileRecord? assignedProfile)
    {
        Character = character;
        CharacterKey = character.Key;
        Account = character.Account;
        Server = character.Server;
        CharacterName = character.CharacterName;
        Sect = character.Sect ?? "未知";
        Kungfu = character.Kungfu ?? "手动标记";
        EquipmentScore = character.EquipmentScore?.ToString() ?? "-";
        AssignedProfileId = assignment?.ProfileId;
        AssignedProfileName = assignedProfile?.Name ?? "未分配";
        IsArchived = assignment?.IsArchived ?? false;
    }

    public CharacterConfig Character { get; }
    public string CharacterKey { get; }
    public string Account { get; }
    public string Server { get; }
    public string CharacterName { get; }
    public string Sect { get; }
    public string Kungfu { get; }
    public string EquipmentScore { get; }

    [ObservableProperty]
    private bool isArchived;

    [ObservableProperty]
    private long? assignedProfileId;

    [ObservableProperty]
    private string assignedProfileName;
}

public sealed partial class LedgerViewModel : ObservableObject
{
    private readonly ShellProfileStore _profileStore;
    private readonly LedgerRepository _ledgerRepository;
    private readonly GameScanner _scanner = new();
    private readonly BackupMainViewModel? _backupViewModel;
    private readonly MingYiDungeonCdReader _dungeonReader = new();
    private readonly DungeonMapNameStore _mapNameStore = new();
    private DungeonCatalog _dungeonCatalog = DungeonCatalog.Load();
    private IReadOnlyList<DungeonCdRow> _lastDungeonRows = Array.Empty<DungeonCdRow>();

    // 门派解析不出来时列头门派文字的中性回退色。
    private static readonly Brush NeutralSectBrush = CreateFrozenBrush(
        (Color)ColorConverter.ConvertFromString("#9FB0BE"));

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>角色门派 -> 列头门派文字用的画刷：走 UI 强调色（近黑的苍云会自动提亮成可辨认的蓝灰，
    /// 凌雪阁保持识别色 #C01A2E），解析不出门派用中性色。</summary>
    private static Brush ResolveSectBrush(string? sect)
    {
        var menpai = MenpaiPalette.Resolve(sect);
        return menpai is null ? NeutralSectBrush : CreateFrozenBrush(Theme.AccentTheme.ResolveUiAccent(menpai.Name));
    }

    public LedgerViewModel(ShellProfileStore profileStore, LedgerRepository ledgerRepository, BackupMainViewModel? backupViewModel = null)
    {
        _profileStore = profileStore;
        _ledgerRepository = ledgerRepository;
        _backupViewModel = backupViewModel;
        SelectedRaidName = RaidNames.FirstOrDefault() ?? string.Empty;
        SelectedBossName = RaidBossCatalog.FirstBossFor(SelectedRaidName);
        EntryDate = DateTime.Today;
        SettlementParticipants = 25;
        RefreshProfiles();
        RefreshEntries();
        ImportBackupScan(silent: true);
    }

    public ObservableCollection<ShellProfileRecord> Profiles { get; } = new();
    public ObservableCollection<LedgerRoleViewModel> Roles { get; } = new();
    public ObservableCollection<LedgerEntryRecord> Entries { get; } = new();
    public ObservableCollection<BossLockoutRecord> Lockouts { get; } = new();
    public ObservableCollection<BossDotViewModel> BossDots { get; } = new();
    public ObservableCollection<UnnamedDungeonMapViewModel> UnnamedDungeonMaps { get; } = new();

    /// <summary>Boss CD 矩阵：横轴=角色(列)，竖轴=副本档(行)，一次看多个角色是否搞定。</summary>
    public ObservableCollection<ProfileCdCharColumnViewModel> ProfileCdCharColumns { get; } = new();
    public ObservableCollection<ProfileCdRaidRowViewModel> ProfileCdRaidRows { get; } = new();

    /// <summary>
    /// Boss CD 总览的视角。默认=<see cref="ProfileCdScope.Default"/>：每个副本只显示 10 人（只有 10 人掉
    /// 当前版本有用的东西）+ 阆风悬城全难度 + 会战弓月城 25 人英雄。全部=所有团队副本；只看打过的=只列进过的。
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfileCdScopeLabel))]
    private ProfileCdScope profileCdScope = ProfileCdScope.Default;

    public string ProfileCdScopeLabel => ProfileCdScope switch
    {
        ProfileCdScope.Default => "视角：默认（当前版本）",
        ProfileCdScope.All => "视角：全部副本",
        _ => "视角：只看打过的"
    };

    partial void OnProfileCdScopeChanged(ProfileCdScope value) => RefreshProfileCd();

    public IReadOnlyList<string> RaidNames => RaidBossCatalog.CurrentRaids;
    public IReadOnlyList<LedgerEntryType> EntryTypes { get; } = [LedgerEntryType.Income, LedgerEntryType.Expense];
    public IReadOnlyList<string> RareDropOptions { get; } = ["", "玄晶", "马具", "宠物", "挂件", "坐骑", "外观", "称号", "秘籍"];

    [ObservableProperty]
    private ShellProfileRecord? selectedProfile;

    [ObservableProperty]
    private ShellProfileRecord? assignmentTargetProfile;

    [ObservableProperty]
    private LedgerRoleViewModel? selectedRole;

    [ObservableProperty]
    private bool showArchivedRoles;

    [ObservableProperty]
    private string gamePath = string.Empty;

    [ObservableProperty]
    private string statusMessage = "账本准备就绪。";

    [ObservableProperty]
    private DateTime entryDate;

    [ObservableProperty]
    private string selectedRaidName;

    [ObservableProperty]
    private string selectedBossName;

    [ObservableProperty]
    private LedgerEntryType selectedEntryType;

    [ObservableProperty]
    private decimal goldAmount;

    [ObservableProperty]
    private string selectedRareDrop = string.Empty;

    [ObservableProperty]
    private string note = string.Empty;

    [ObservableProperty]
    private LedgerOverview overview = new(0, 0, 0, 0, 0, "暂无", "暂无");

    [ObservableProperty]
    private decimal settlementIncome;

    [ObservableProperty]
    private decimal settlementExpense;

    [ObservableProperty]
    private decimal settlementSubsidy;

    [ObservableProperty]
    private int settlementParticipants;

    [ObservableProperty]
    private SettlementPreview settlementPreview = new(0, 0, 0, "暂无结算。");

    partial void OnSelectedProfileChanged(ShellProfileRecord? value)
    {
        RefreshEntries();
    }

    partial void OnSelectedRoleChanged(LedgerRoleViewModel? value)
    {
        if (value?.AssignedProfileId is long profileId)
        {
            AssignmentTargetProfile = Profiles.FirstOrDefault(profile => profile.Id == profileId);
        }

        RefreshLockouts();
    }

    partial void OnSelectedRaidNameChanged(string value)
    {
        SelectedBossName = RaidBossCatalog.FirstBossFor(value);
        RefreshBossDots();
    }

    partial void OnShowArchivedRolesChanged(bool value)
    {
        RefreshRoles();
    }

    [RelayCommand]
    private void ChooseGamePath()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择剑网3根目录或 userdata 目录",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(GamePath) ? GamePath : string.Empty
        };
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        GamePath = dialog.SelectedPath;
        ScanRoles();
    }

    [RelayCommand]
    private void AutoFindGamePath()
    {
        var first = _scanner.FindGameRoots(GamePath).FirstOrDefault();
        if (first is null)
        {
            StatusMessage = "没有自动找到 JX3/userdata，请手动选择。";
            return;
        }

        GamePath = first;
        ScanRoles();
    }

    [RelayCommand]
    private void ScanRoles()
    {
        if (ImportBackupScan(silent: false))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(GamePath))
        {
            AutoFindGamePath();
            return;
        }

        var characters = _scanner.ScanCharacters(GamePath);
        foreach (var character in characters)
        {
            _profileStore.UpsertRole(character);
        }

        RefreshRoles(characters);
        SelectedRole = Roles.FirstOrDefault();
        StatusMessage = $"已扫描 {Roles.Count} 个角色。角色不会自动认领到当前 profile，需要手动分配。";
    }

    [RelayCommand]
    private void AssignSelectedRole()
    {
        if (SelectedRole is null)
        {
            MessageBox.Show("请先选择一个角色。", "无法分配", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (SelectedRole.IsArchived)
        {
            MessageBox.Show("这个角色已归档。请先取消归档，再分配给 profile。", "无法分配", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _profileStore.AssignRole(SelectedRole.CharacterKey, AssignmentTargetProfile?.Id);
        SelectedRole.AssignedProfileId = AssignmentTargetProfile?.Id;
        SelectedRole.AssignedProfileName = AssignmentTargetProfile?.Name ?? "未分配";
        StatusMessage = AssignmentTargetProfile is null
            ? $"已取消分配：{SelectedRole.CharacterName}"
            : $"已把 {SelectedRole.CharacterName} 分配给 {AssignmentTargetProfile.Name}";
        RefreshEntries();
    }

    [RelayCommand]
    private void ToggleArchiveSelectedRole()
    {
        if (SelectedRole is null)
        {
            MessageBox.Show("请先选择一个角色。", "无法归档", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var next = !SelectedRole.IsArchived;
        _profileStore.SetRoleArchived(SelectedRole.CharacterKey, next);
        StatusMessage = next
            ? $"已归档：{SelectedRole.CharacterName}。角色数据保留，并已移出常用。"
            : $"已取消归档：{SelectedRole.CharacterName}。";
        RefreshRoles();
    }

    [RelayCommand]
    private void AddEntry()
    {
        if (SelectedRole is null)
        {
            MessageBox.Show("请先选择一个角色。", "无法记账", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (GoldAmount <= 0)
        {
            MessageBox.Show("金额必须大于 0。", "无法记账", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _ledgerRepository.AddEntry(new LedgerEntryRecord(
            0,
            EntryDate,
            "团队副本",
            SelectedRaidName,
            SelectedBossName,
            SelectedRole.CharacterKey,
            SelectedRole.CharacterName,
            SelectedRole.Server,
            SelectedRole.AssignedProfileId,
            SelectedEntryType,
            GoldAmount,
            SelectedRareDrop ?? string.Empty,
            Note ?? string.Empty));
        GoldAmount = 0;
        Note = string.Empty;
        RefreshEntries();
        StatusMessage = "已写入账本。";
    }

    [RelayCommand]
    private void MarkBossCleared()
    {
        if (SelectedRole is null)
        {
            MessageBox.Show("请先选择一个角色。", "无法记录 CD", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _ledgerRepository.MarkBossCleared(SelectedRole.CharacterKey, SelectedRaidName, SelectedBossName, DateTime.Now);
        RefreshLockouts();
        StatusMessage = $"已记录 Boss CD：{SelectedRole.CharacterName} / {SelectedBossName}";
    }

    [RelayCommand]
    private void ToggleBoss(BossDotViewModel? dot)
    {
        if (SelectedRole is null || dot is null)
        {
            return;
        }

        SelectedBossName = dot.BossName;
        if (dot.IsCleared)
        {
            _ledgerRepository.DeleteLockout(SelectedRole.CharacterKey, SelectedRaidName, dot.BossName);
            StatusMessage = $"已恢复未打：{SelectedRole.CharacterName} / {dot.BossName}";
        }
        else
        {
            _ledgerRepository.MarkBossCleared(SelectedRole.CharacterKey, SelectedRaidName, dot.BossName, DateTime.Now);
            StatusMessage = $"已标记已打：{SelectedRole.CharacterName} / {dot.BossName}";
        }

        RefreshLockouts();
    }

    // ===== 茗伊"本周CD"自动导入 =====
    //
    // 数据源：interface/my#data/*!all-users@*/userdata/role_statistics/dungeon_stat.v3.db，
    // 记录每个角色在每个副本编号(MapId)下逐 boss 的通关布尔值。茗伊没有公开 MapId↔副本名对照表，
    // 猜错编号会让"已打/未打"这种直接影响用户要不要进本的信息显示错误——所以绝不硬编码猜测，
    // 每个新出现的编号都要用户从已有副本列表里手动选一次确认，之后 DungeonMapNameStore 永久记住。

    [RelayCommand]
    private void ImportDungeonCd()
    {
        var root = _scanner.FindGameRoots(GamePath).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(root))
        {
            StatusMessage = "还没有找到游戏路径，请先在「账号分配」扫描/选择一次游戏路径。";
            return;
        }

        var rows = _dungeonReader.ReadAll(root);
        if (rows.Count == 0)
        {
            StatusMessage = "没有读到茗伊的秘境统计数据（可能没装茗伊插件，或还没进过本周副本）。";
            return;
        }

        _lastDungeonRows = rows;
        ApplyDungeonRows(rows);
    }

    [RelayCommand]
    private async System.Threading.Tasks.Task UpdateDungeonData()
    {
        StatusMessage = "正在联网从 jx3box 更新副本数据…";
        var (ok, count, message) = await DungeonCatalog.UpdateFromNetworkAsync();
        StatusMessage = message;
        if (!ok)
        {
            return;
        }

        // 换用新目录后重放上次同步的数据，让新识别出来的副本/难度立刻生效。
        _dungeonCatalog = DungeonCatalog.Load();
        _ = count;
        if (_lastDungeonRows.Count > 0)
        {
            ApplyDungeonRows(_lastDungeonRows);
        }
    }

    [RelayCommand]
    private void ConfirmDungeonMapName(UnnamedDungeonMapViewModel? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.SelectedRaidName))
        {
            MessageBox.Show("请先给这个副本编号选一个名字。", "无法确认", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _mapNameStore.SetName(item.MapId, item.SelectedRaidName);
        UnnamedDungeonMaps.Remove(item);
        StatusMessage = $"已记住编号 {item.MapId} = {item.SelectedRaidName}，正在应用已同步的数据…";
        ApplyDungeonRows(_lastDungeonRows);
    }

    private void ApplyDungeonRows(IReadOnlyList<DungeonCdRow> rows)
    {
        // 先把每个 MapId 解析成 (副本+难度标签, boss 名单)。优先用 jx3box 目录（含难度、boss 名，
        // 无需人工命名）；目录没收录的编号才回退到用户手动命名（DungeonMapNameStore）；再没有就
        // 挂到"未命名"列表里等用户选一次。这样绝大多数编号一同步就带正确的副本名和难度直接落地。
        var manualNames = _mapNameStore.Load();
        var previousSelections = UnnamedDungeonMaps
            .Where(item => !string.IsNullOrWhiteSpace(item.SelectedRaidName))
            .ToDictionary(item => item.MapId, item => item.SelectedRaidName!);
        UnnamedDungeonMaps.Clear();

        var resolved = new Dictionary<int, (string Label, IReadOnlyList<string>? Bosses)>();
        foreach (var group in rows.GroupBy(row => row.MapId))
        {
            var mapId = group.Key;
            if (_dungeonCatalog.TryGet(mapId, out var info))
            {
                resolved[mapId] = (info.Label, info.Bosses);
            }
            else if (manualNames.TryGetValue(mapId, out var manual))
            {
                resolved[mapId] = (manual, null);
            }
            else
            {
                var sample = group.Select(row => row.CharacterName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var entry = new UnnamedDungeonMapViewModel(mapId, group.First().BossCleared.Count, sample);
                if (previousSelections.TryGetValue(mapId, out var pending))
                {
                    entry.SelectedRaidName = pending;
                }

                UnnamedDungeonMaps.Add(entry);
            }
        }

        var matched = 0;
        var unmatchedCharacters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (!resolved.TryGetValue(row.MapId, out var target))
            {
                continue; // 待用户命名，见上面 UnnamedDungeonMaps。
            }

            var role = Roles.FirstOrDefault(candidate =>
                string.Equals(candidate.Account, row.Account, StringComparison.OrdinalIgnoreCase)
                && string.Equals(candidate.CharacterName, row.CharacterName, StringComparison.OrdinalIgnoreCase));
            if (role is null)
            {
                unmatchedCharacters.Add($"{row.Account}/{row.CharacterName}");
                continue;
            }

            ApplyDungeonRow(row, target.Label, target.Bosses, role.CharacterKey);
            matched++;
        }

        RefreshLockouts();
        StatusMessage = BuildDungeonImportStatus(matched, unmatchedCharacters.Count, UnnamedDungeonMaps.Count);
    }

    private void ApplyDungeonRow(DungeonCdRow row, string raidLabel, IReadOnlyList<string>? catalogBosses, string characterKey)
    {
        // 布尔个数对得上目录里这个副本的 boss 数才用真实 boss 名（次序按茗伊原样，理论上就是
        // 击杀顺序）；对不上就用"第N个目标"这种如实的占位名，不硬凑成某个具体 boss。
        IReadOnlyList<string> labels = catalogBosses is not null && catalogBosses.Count == row.BossCleared.Count
            ? catalogBosses
            : Enumerable.Range(1, row.BossCleared.Count).Select(index => $"第{index}个目标").ToList();

        for (var i = 0; i < row.BossCleared.Count; i++)
        {
            var bossName = labels[i];
            if (row.BossCleared[i])
            {
                _ledgerRepository.MarkBossCleared(characterKey, raidLabel, bossName, row.UpdatedAt);
            }
            else
            {
                // 布尔是 false 说明茗伊这边已经重置/没打过——同步清掉本地可能残留的旧"已打"记录，
                // 不然过了重置时间本地记录也不会自己消失（RefreshBossDots 只看存不存在，不看 reset_at）。
                _ledgerRepository.DeleteLockout(characterKey, raidLabel, bossName);
            }
        }
    }

    private static string BuildDungeonImportStatus(int matched, int unmatchedCount, int unnamedCount)
    {
        var parts = new List<string> { $"已从茗伊同步 {matched} 条角色×副本 CD" };
        if (unmatchedCount > 0)
        {
            parts.Add($"{unmatchedCount} 个角色不在当前角色池，需要先扫描/分配角色");
        }

        if (unnamedCount > 0)
        {
            parts.Add($"{unnamedCount} 个副本编号还没命名，见下方列表选一下");
        }

        return string.Join("；", parts) + "。";
    }

    [RelayCommand]
    private void BuildSettlement()
    {
        var participants = Math.Max(1, SettlementParticipants);
        var net = SettlementIncome - SettlementExpense - SettlementSubsidy;
        var per = Math.Round(net / participants, 2);
        var builder = new StringBuilder();
        builder.AppendLine($"副本：{SelectedRaidName}");
        builder.AppendLine($"总收入：{SettlementIncome:0.##} 金");
        builder.AppendLine($"支出：{SettlementExpense:0.##} 金");
        builder.AppendLine($"补贴/拍卖扣除：{SettlementSubsidy:0.##} 金");
        builder.AppendLine($"参与人数：{participants}");
        builder.AppendLine($"人均工资：{per:0.##} 金");
        if (!string.IsNullOrWhiteSpace(Note))
        {
            builder.AppendLine($"备注：{Note}");
        }

        SettlementPreview = new SettlementPreview(net, participants, per, builder.ToString());
        StatusMessage = "已生成工资结算草案。";
    }

    private void RefreshProfiles(long? preferredId = null)
    {
        var selectedId = preferredId ?? SelectedProfile?.Id;
        Profiles.Clear();
        foreach (var profile in _profileStore.GetProfiles())
        {
            Profiles.Add(profile);
        }

        SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == selectedId) ?? Profiles.FirstOrDefault();
        AssignmentTargetProfile = SelectedProfile;
    }

    /// <summary>由主壳在 Profile 切换/新建/删除时调用，账本不再有自己的 Profile 选择器。</summary>
    public void ReloadProfiles(long? activeProfileId = null)
    {
        RefreshProfiles(activeProfileId);
        RefreshRoles();
    }

    private void RefreshRoles(IReadOnlyList<CharacterConfig>? scanned = null)
    {
        var assignments = _profileStore.GetAssignments();
        var profiles = Profiles.ToDictionary(profile => profile.Id);
        var characters = scanned?.ToDictionary(character => character.Key, StringComparer.OrdinalIgnoreCase)
            ?? assignments.ToDictionary(
                item => item.CharacterKey,
                item => new CharacterConfig(item.Account, item.Server, item.CharacterName, string.Empty, Array.Empty<string>(), item.Sect, item.Kungfu, item.EquipmentScore),
                StringComparer.OrdinalIgnoreCase);

        Roles.Clear();
        foreach (var character in characters.Values.OrderBy(item => item.Account).ThenBy(item => item.Server).ThenBy(item => item.CharacterName))
        {
            var assignment = assignments.FirstOrDefault(item => string.Equals(item.CharacterKey, character.Key, StringComparison.OrdinalIgnoreCase));
            if (assignment?.IsArchived == true && !ShowArchivedRoles)
            {
                continue;
            }

            profiles.TryGetValue(assignment?.ProfileId ?? -1, out var profile);
            Roles.Add(new LedgerRoleViewModel(character, assignment, profile));
        }
    }

    private bool ImportBackupScan(bool silent)
    {
        if (_backupViewModel is null)
        {
            return false;
        }

        if (_backupViewModel.Characters.Count == 0)
        {
            _backupViewModel.ScanGamePathsCommand.Execute(null);
        }

        var characters = _backupViewModel.Characters.ToList();
        if (characters.Count == 0)
        {
            if (!silent)
            {
                StatusMessage = "备份器扫描结果为空，请先确认游戏路径。";
            }

            return false;
        }

        GamePath = _backupViewModel.GamePath;
        foreach (var character in characters)
        {
            _profileStore.UpsertRole(character);
        }

        RefreshRoles(characters);
        SelectedRole = Roles.FirstOrDefault();
        if (!silent)
        {
            StatusMessage = $"已沿用备份器扫描结果：{Roles.Count} 个角色。";
        }

        return true;
    }

    private void RefreshEntries()
    {
        Entries.Clear();
        foreach (var entry in _ledgerRepository.GetEntries(SelectedProfile?.Id, 200))
        {
            Entries.Add(entry);
        }

        Overview = _ledgerRepository.GetOverview(SelectedProfile?.Id, DateTime.Today.AddDays(-30));
        RefreshLockouts();
    }

    private void RefreshLockouts()
    {
        Lockouts.Clear();
        foreach (var lockout in _ledgerRepository.GetLockouts(SelectedRole?.CharacterKey))
        {
            Lockouts.Add(lockout);
        }

        RefreshBossDots();
        RefreshProfileCd();
    }

    /// <summary>在"默认 → 全部副本 → 只看打过的"三个视角之间循环。</summary>
    [RelayCommand]
    private void CycleProfileCdScope() => ProfileCdScope = ProfileCdScope switch
    {
        ProfileCdScope.Default => ProfileCdScope.All,
        ProfileCdScope.All => ProfileCdScope.ClearedOnly,
        _ => ProfileCdScope.Default
    };

    /// <summary>
    /// 重建 Boss CD 矩阵：横轴=角色(列)，竖轴=副本档(行，显示全名)，一次看多个角色是否搞定。视角
    /// (<see cref="ProfileCdScope"/>)决定行(副本)：默认=固定 13 行(阆10/n/h/m、弓h、冷九武西河雷达白 各10人)；
    /// 全部=有进度赛季+最新赛季的所有团队副本；只看打过的=只留有人进过的副本 + 只留有进度的角色列。
    /// </summary>
    private void RefreshProfileCd()
    {
        ProfileCdCharColumns.Clear();
        ProfileCdRaidRows.Clear();

        var profileId = SelectedProfile?.Id;
        var profileRoles = Roles.Where(role => role.AssignedProfileId == profileId && !role.IsArchived).ToList();

        // charKey -> (raidLabel -> 已打 boss 名集合)
        var clearedByRole = _ledgerRepository.GetLockouts()
            .GroupBy(lockout => lockout.CharacterKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group
                    .GroupBy(lockout => lockout.RaidName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        raid => raid.Key,
                        raid => raid.Select(lockout => lockout.BossName).ToHashSet(StringComparer.OrdinalIgnoreCase),
                        StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

        var raids = BuildProfileCdRaids(clearedByRole);

        // 列 = 角色。只看打过的视角只留在这些副本里有进度的角色。
        var columnRoles = (ProfileCdScope == ProfileCdScope.ClearedOnly
            ? profileRoles.Where(role => RoleHasProgressInRaids(role, raids, clearedByRole))
            : profileRoles).ToList();

        if (raids.Count == 0 || columnRoles.Count == 0)
        {
            return;
        }

        foreach (var role in columnRoles)
        {
            ProfileCdCharColumns.Add(new ProfileCdCharColumnViewModel(
                role.CharacterName, role.Server, role.Sect, ResolveSectBrush(role.Sect)));
        }

        // 行 = 副本档。每行横向排开每个角色的格子（顺序跟列头一致）。
        foreach (var raid in raids)
        {
            var cells = new List<ProfileCdCellViewModel>(columnRoles.Count);
            foreach (var role in columnRoles)
            {
                var cleared = clearedByRole.TryGetValue(role.CharacterKey, out var byLabel)
                    && byLabel.TryGetValue(raid.Label, out var names)
                        ? names
                        : null;
                var dots = raid.Bosses
                    .Select(boss => new ProfileCdDotViewModel(
                        boss,
                        cleared is not null && cleared.Contains(boss),
                        role.CharacterKey,
                        raid.Label,
                        $"{role.CharacterName}　{raid.Label}　{boss}　(Ctrl+点击 手动标记/取消)"))
                    .ToList();
                var clearedCount = dots.Count(dot => dot.IsCleared);
                cells.Add(new ProfileCdCellViewModel(
                    dots, clearedCount, raid.Bosses.Count,
                    $"{role.CharacterName}　{raid.Label}　{clearedCount}/{raid.Bosses.Count}"));
            }

            ProfileCdRaidRows.Add(new ProfileCdRaidRowViewModel(raid.Label, cells));
        }
    }

    /// <summary>Ctrl+点击矩阵圆点：手动翻转这个角色×副本×boss 的已打/未打（覆盖茗伊同步的结果）。</summary>
    public void ToggleProfileCdBoss(ProfileCdDotViewModel dot)
    {
        if (dot.IsCleared)
        {
            _ledgerRepository.DeleteLockout(dot.CharacterKey, dot.RaidLabel, dot.BossName);
        }
        else
        {
            _ledgerRepository.MarkBossCleared(dot.CharacterKey, dot.RaidLabel, dot.BossName, DateTime.Now);
        }

        RefreshLockouts();
    }

    /// <summary>按当前视角决定矩阵的行（副本，有序）。</summary>
    private List<DungeonRaidMode> BuildProfileCdRaids(
        Dictionary<string, Dictionary<string, HashSet<string>>> clearedByRole)
    {
        if (ProfileCdScope == ProfileCdScope.Default)
        {
            // 固定 13 列，按用户给的顺序；目录里没有的（数据太旧）跳过。
            return DungeonCatalog.DefaultViewLabels
                .Select(label => _dungeonCatalog.FindTeamRaid(label))
                .Where(raid => raid is not null)
                .Select(raid => raid!)
                .ToList();
        }

        var progressedLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var byLabel in clearedByRole.Values)
        {
            foreach (var (label, names) in byLabel)
            {
                if (names.Count > 0)
                {
                    progressedLabels.Add(label);
                }
            }
        }

        // 只看打过的：只留有人进过的列。
        if (ProfileCdScope == ProfileCdScope.ClearedOnly)
        {
            return _dungeonCatalog.Seasons
                .SelectMany(season => season.TeamRaids)
                .Where(raid => progressedLabels.Contains(raid.Label))
                .ToList();
        }

        // 全部：有进度的赛季 + 最新真实资料片(跳过 level=999)，免得把 9 个资料片全铺成噪音。
        var newestSeason = _dungeonCatalog.Seasons.FirstOrDefault(season => season.Order < 900)?.Name
            ?? _dungeonCatalog.Seasons.FirstOrDefault()?.Name;
        var columns = new List<DungeonRaidMode>();
        foreach (var season in _dungeonCatalog.Seasons)
        {
            var seasonHasProgress = season.TeamRaids.Any(raid => progressedLabels.Contains(raid.Label));
            if (seasonHasProgress || string.Equals(season.Name, newestSeason, StringComparison.Ordinal))
            {
                columns.AddRange(season.TeamRaids);
            }
        }

        return columns;
    }

    private static bool RoleHasProgressInRaids(
        LedgerRoleViewModel role,
        IReadOnlyList<DungeonRaidMode> raids,
        Dictionary<string, Dictionary<string, HashSet<string>>> clearedByRole) =>
        clearedByRole.TryGetValue(role.CharacterKey, out var clearedLabels)
        && raids.Any(raid => clearedLabels.TryGetValue(raid.Label, out var names) && names.Count > 0);

    private void RefreshBossDots()
    {
        BossDots.Clear();
        var cleared = Lockouts
            .Where(item => string.Equals(item.RaidName, SelectedRaidName, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.BossName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!RaidBossCatalog.Bosses.TryGetValue(SelectedRaidName, out var bosses))
        {
            bosses = string.IsNullOrWhiteSpace(SelectedBossName) ? Array.Empty<string>() : [SelectedBossName];
        }

        foreach (var boss in bosses)
        {
            BossDots.Add(new BossDotViewModel(boss, cleared.Contains(boss)));
        }
    }
}
