using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Data;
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

public sealed partial class PendingLedgerRecordViewModel : ObservableObject
{
    public PendingLedgerRecordViewModel(MingYiGkpLedgerRecord record)
    {
        Record = record;
        SourceId = record.SourceId;
        Account = record.Account;
        RaidName = record.RaidName;
        RecordTime = record.RecordTime;
        IncomeGold = record.IncomeGold;
        ExpenseGold = record.ExpenseGold;
        ParticipantCount = record.ParticipantCount;
        DropCount = record.DropCount;
        DropDetails = FormatDropDetails(record.OwnDrops);
        CharacterName = string.IsNullOrWhiteSpace(record.CharacterName) ? "未匹配" : record.CharacterName;
        Server = record.Server;
        BossSummary = record.BossNames.Count == 0 ? "-" : string.Join("、", record.BossNames);
        Summary = record.Summary;
        IncomeSource = record.IncomeSource;
        ScanSource = record.ScanSource;
        SpecialDrop = string.Empty;
    }

    public MingYiGkpLedgerRecord Record { get; }
    public string SourceId { get; }
    public string Account { get; }
    public DateTime RecordTime { get; }
    public int ParticipantCount { get; }
    public string CharacterName { get; }
    public string Server { get; }
    public string BossSummary { get; }
    public string Summary { get; }
    public string IncomeSource { get; }
    public string ScanSource { get; }

    public string DropDetails { get; }
    public string OwnDropSummary => string.IsNullOrWhiteSpace(DropDetails) ? "-" : DropDetails.Replace("\n", "、", StringComparison.Ordinal);

    [ObservableProperty]
    private string raidName;

    [ObservableProperty]
    private decimal incomeGold;

    [ObservableProperty]
    private decimal expenseGold;

    [ObservableProperty]
    private int dropCount;

    [ObservableProperty]
    private string specialDrop;

    [ObservableProperty]
    private bool isSelected;

    public static string FormatDropDetails(IReadOnlyList<MingYiOwnDrop> drops) => string.Join('\n', drops.Select(drop =>
        drop.Gold > 0 ? $"{drop.ItemName}（-{drop.Gold:0.##} 金）" : drop.ItemName));

    public PendingLedgerRecordViewModel Clone() => new(Record)
    {
        RaidName = RaidName,
        IncomeGold = IncomeGold,
        ExpenseGold = ExpenseGold,
        SpecialDrop = SpecialDrop,
        IsSelected = IsSelected
    };
}

public sealed partial class LedgerEntryRowViewModel : ObservableObject
{
    public LedgerEntryRowViewModel(LedgerEntryRecord entry)
    {
        Entry = entry;
        Gold = entry.Gold;
        DropCount = entry.DropCount;
        DropDetails = entry.DropDetails;
        RareDrop = entry.RareDrop;
        Note = entry.Note;
    }

    public LedgerEntryRecord Entry { get; }
    public long Id => Entry.Id;
    public DateTime Date => Entry.Date;
    public string CharacterName => Entry.CharacterName;
    public string RaidName => Entry.RaidName;
    public string BossName => Entry.BossName;
    public LedgerEntryType EntryType => Entry.EntryType;

    [ObservableProperty]
    private decimal gold;

    [ObservableProperty]
    private int dropCount;

    [ObservableProperty]
    private string dropDetails;

    [ObservableProperty]
    private string rareDrop;

    [ObservableProperty]
    private string note;

    public LedgerEntryRecord ToRecord() => Entry with { Gold = Gold, DropCount = DropCount, DropDetails = DropDetails, RareDrop = RareDrop, Note = Note };
}

public sealed partial class LedgerSessionViewModel : ObservableObject
{
    public LedgerSessionViewModel(IReadOnlyList<LedgerEntryRecord> entries)
    {
        var first = entries.OrderBy(entry => entry.Id).First();
        Date = entries.Max(entry => entry.Date);
        CharacterName = first.CharacterName;
        RaidName = first.RaidName;
        Income = entries.Where(entry => entry.EntryType == LedgerEntryType.Income).Sum(entry => entry.Gold);
        Expense = entries.Where(entry => entry.EntryType == LedgerEntryType.Expense).Sum(entry => entry.Gold);
        DropDetails = entries.Select(entry => entry.DropDetails).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
        SpecialDrop = string.Join("、", entries.Select(entry => entry.RareDrop)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase));
        Note = entries.Any(entry => entry.Note.Contains("聊天结算扫描：", StringComparison.Ordinal))
            ? "自动扫描"
            : string.Join("；", entries.Select(entry => entry.Note).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct());
        IncomeSource = entries.Select(entry => entry.IncomeSource).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "-";
        ScanSource = entries.Select(entry => entry.ScanSource).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "-";
        EntryIds = entries.Select(entry => entry.Id).Where(id => id > 0).ToList();
    }

    public DateTime Date { get; }
    public string CharacterName { get; }
    public string RaidName { get; }
    public decimal Income { get; }
    public decimal Expense { get; }
    public decimal Net => Income - Expense;
    public string IncomeText => $"+{Income:0.##} 金";
    public string ExpenseText => $"-{Expense:0.##} 金";
    public string NetText => $"{(Net >= 0 ? "+" : "-")}{Math.Abs(Net):0.##} 金";
    public Brush NetBrush => Net >= 0 ? Brushes.IndianRed : Brushes.MediumSeaGreen;
    public string DropDetails { get; }
    public string DropDetailsText => string.IsNullOrWhiteSpace(DropDetails) ? "没有识别到属于自己的装备" : DropDetails;
    public string SpecialDrop { get; }
    public string Note { get; }
    public string IncomeSource { get; }
    public string ScanSource { get; }
    public IReadOnlyList<long> EntryIds { get; }

    [ObservableProperty]
    private bool isSelected;
}

public sealed class LedgerDayViewModel
{
    public LedgerDayViewModel(DateTime date, IReadOnlyList<LedgerSessionViewModel> sessions)
    {
        Date = date;
        Sessions = sessions;
    }

    public DateTime Date { get; }
    public IReadOnlyList<LedgerSessionViewModel> Sessions { get; }
    public decimal Income => Sessions.Sum(session => session.Income);
    public decimal Expense => Sessions.Sum(session => session.Expense);
    public decimal Net => Income - Expense;
    public string Summary => $"{Sessions.Count} 场    +{Income:0.##}    -{Expense:0.##}    结算 {(Net >= 0 ? "+" : "-")}{Math.Abs(Net):0.##} 金";
}

public sealed partial class LedgerViewModel : ObservableObject
{
    private const bool IncludeGkpHints = true;
    private const string AllFilter = "全部";
    public string AutoLedgerModeLabel => "聊天自动记账";
    public string AutoLedgerModeDescription => "底薪按结算摘要记录；普通金钱变化按日汇总为其他收入。GKP 文件只补充副本名称。";

    private readonly ShellProfileStore _profileStore;
    private readonly LedgerRepository _ledgerRepository;
    private readonly GameScanner _scanner = new();
    private readonly BackupMainViewModel? _backupViewModel;
    private readonly MingYiDungeonCdReader _dungeonReader = new();
    private readonly MingYiGkpLedgerReader _gkpLedgerReader = new();
    private readonly DungeonMapNameStore _mapNameStore = new();
    private DungeonCatalog _dungeonCatalog = DungeonCatalog.Load();
    private IReadOnlyList<DungeonCdRow> _lastDungeonRows = Array.Empty<DungeonCdRow>();
    private bool _allowAutomaticScan;
    private readonly List<LedgerHistoryStep> _undoLedgerSteps = new();
    private readonly List<LedgerHistoryStep> _redoLedgerSteps = new();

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
        _ledgerRepository.RepairMissingProfileAssignments();
        _backupViewModel = backupViewModel;
        SelectedRaidName = RaidNames.FirstOrDefault() ?? string.Empty;
        SelectedBossName = RaidBossCatalog.FirstBossFor(SelectedRaidName);
        SelectedManualIncomeSource = IncomeSourceOptions[1];
        EntryDate = DateTime.Today;
        SettlementParticipants = 25;
        PendingLedgerView = CollectionViewSource.GetDefaultView(PendingLedgerRecords);
        PendingLedgerView.Filter = IsPendingLedgerVisible;
        PendingLedgerView.SortDescriptions.Add(new SortDescription(nameof(PendingLedgerRecordViewModel.RecordTime), ListSortDirection.Descending));
        PendingLedgerRecords.CollectionChanged += (_, _) => RefreshPendingFilterOptions();
        RefreshProfiles();
        RefreshEntries();
        _allowAutomaticScan = true;
    }

    public ObservableCollection<ShellProfileRecord> Profiles { get; } = new();
    public ObservableCollection<LedgerRoleViewModel> Roles { get; } = new();
    public ObservableCollection<LedgerEntryRowViewModel> Entries { get; } = new();
    public ObservableCollection<LedgerDayViewModel> OverviewDays { get; } = new();
    public ObservableCollection<BossLockoutRecord> Lockouts { get; } = new();
    public ObservableCollection<BossDotViewModel> BossDots { get; } = new();
    public ObservableCollection<UnnamedDungeonMapViewModel> UnnamedDungeonMaps { get; } = new();
    public ObservableCollection<PendingLedgerRecordViewModel> PendingLedgerRecords { get; } = new();
    public ICollectionView PendingLedgerView { get; }
    public ObservableCollection<string> PendingCharacterFilters { get; } = new([AllFilter]);
    public ObservableCollection<string> PendingRaidFilters { get; } = new([AllFilter]);
    public ObservableCollection<string> PendingIncomeSourceFilters { get; } = new([AllFilter]);
    public ObservableCollection<string> PendingScanSourceFilters { get; } = new([AllFilter]);
    public IReadOnlyList<string> PendingTransactionFilters { get; } = [AllFilter, "仅收入", "仅支出", "同时有收支"];
    public IReadOnlyList<string> PendingDropFilters { get; } = [AllFilter, "有本人装备", "有特殊掉落", "无掉落"];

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

    public IReadOnlyList<string> RaidNames => RaidBossCatalog.QuickEntryRaids;
    public IReadOnlyList<string> RareDropOptions { get; } = ["", "玄晶", "马具", "宠物", "挂件", "坐骑", "外观", "称号", "秘籍", "其他"];
    public IReadOnlyList<string> IncomeSourceOptions { get; } = ["工资", "其他"];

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
    private int selectedLedgerTabIndex;

    [ObservableProperty]
    private DateTime entryDate;

    [ObservableProperty]
    private string selectedRaidName;

    [ObservableProperty]
    private string selectedBossName;

    [ObservableProperty]
    private decimal goldAmount;

    [ObservableProperty]
    private int manualDropCount;

    [ObservableProperty]
    private string manualDropDetails = string.Empty;

    [ObservableProperty]
    private string selectedRareDrop = string.Empty;

    [ObservableProperty]
    private string selectedManualIncomeSource = "其他";

    [ObservableProperty]
    private DateTime? pendingStartDate;

    [ObservableProperty]
    private DateTime? pendingEndDate;

    [ObservableProperty]
    private string selectedPendingCharacter = AllFilter;

    [ObservableProperty]
    private string selectedPendingRaid = AllFilter;

    [ObservableProperty]
    private string selectedPendingIncomeSource = AllFilter;

    [ObservableProperty]
    private string selectedPendingScanSource = AllFilter;

    [ObservableProperty]
    private string selectedPendingTransaction = AllFilter;

    [ObservableProperty]
    private string selectedPendingDrop = AllFilter;

    [ObservableProperty]
    private int filteredPendingCount;

    [ObservableProperty]
    private string ledgerHistoryStatus = "可撤销最近 5 步";

    [ObservableProperty]
    private bool canUndoLedger;

    [ObservableProperty]
    private bool canRedoLedger;

    [ObservableProperty]
    private string note = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverviewNetText))]
    [NotifyPropertyChangedFor(nameof(OverviewNetBrush))]
    private LedgerOverview overview = new(0, 0, 0, 0, 0, 0, "暂无", "暂无");

    public string OverviewNetText => $"{(Overview.Net >= 0 ? "+" : "-")}{Math.Abs(Overview.Net):0.##} 金";
    public Brush OverviewNetBrush => Overview.Net >= 0 ? Brushes.IndianRed : Brushes.MediumSeaGreen;

    [ObservableProperty]
    private DateTime overviewStartDate = StartOfWeek(DateTime.Today);

    [ObservableProperty]
    private DateTime overviewEndDate = DateTime.Today;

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
        ResetLedgerHistory();
        PendingLedgerRecords.Clear();
        RefreshRoles();
        RefreshEntries();
        if (_allowAutomaticScan && _backupViewModel?.HasValidGamePath == true)
        {
            ImportBackupScan(silent: true);
            ScanGkpLedgerCore(silent: true);
        }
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

    partial void OnPendingStartDateChanged(DateTime? value) => RefreshPendingFilter();
    partial void OnPendingEndDateChanged(DateTime? value) => RefreshPendingFilter();
    partial void OnSelectedPendingCharacterChanged(string value) => RefreshPendingFilter();
    partial void OnSelectedPendingRaidChanged(string value) => RefreshPendingFilter();
    partial void OnSelectedPendingIncomeSourceChanged(string value) => RefreshPendingFilter();
    partial void OnSelectedPendingScanSourceChanged(string value) => RefreshPendingFilter();
    partial void OnSelectedPendingTransactionChanged(string value) => RefreshPendingFilter();
    partial void OnSelectedPendingDropChanged(string value) => RefreshPendingFilter();

    private bool IsPendingLedgerVisible(object value)
    {
        if (value is not PendingLedgerRecordViewModel item)
        {
            return false;
        }

        return (PendingStartDate is null || item.RecordTime >= PendingStartDate.Value.Date)
            && (PendingEndDate is null || item.RecordTime < PendingEndDate.Value.Date.AddDays(1))
            && MatchesFilter(SelectedPendingCharacter, item.CharacterName)
            && MatchesFilter(SelectedPendingRaid, item.RaidName)
            && MatchesFilter(SelectedPendingIncomeSource, item.IncomeSource)
            && MatchesFilter(SelectedPendingScanSource, item.ScanSource)
            && SelectedPendingTransaction switch
            {
                "仅收入" => item.IncomeGold > 0 && item.ExpenseGold <= 0,
                "仅支出" => item.ExpenseGold > 0 && item.IncomeGold <= 0,
                "同时有收支" => item.IncomeGold > 0 && item.ExpenseGold > 0,
                _ => true
            }
            && SelectedPendingDrop switch
            {
                "有本人装备" => !string.IsNullOrWhiteSpace(item.DropDetails),
                "有特殊掉落" => !string.IsNullOrWhiteSpace(item.SpecialDrop),
                "无掉落" => string.IsNullOrWhiteSpace(item.DropDetails) && string.IsNullOrWhiteSpace(item.SpecialDrop),
                _ => true
            };
    }

    private static bool MatchesFilter(string selected, string value) =>
        string.IsNullOrWhiteSpace(selected)
        || selected == AllFilter
        || string.Equals(selected, value, StringComparison.OrdinalIgnoreCase);

    private void RefreshPendingFilter()
    {
        PendingLedgerView.Refresh();
        FilteredPendingCount = PendingLedgerView.Cast<object>().Count();
    }

    private void RefreshPendingFilterOptions()
    {
        SelectedPendingCharacter = ReplaceFilterValues(PendingCharacterFilters, PendingLedgerRecords.Select(item => item.CharacterName), SelectedPendingCharacter);
        SelectedPendingRaid = ReplaceFilterValues(PendingRaidFilters, PendingLedgerRecords.Select(item => item.RaidName), SelectedPendingRaid);
        SelectedPendingIncomeSource = ReplaceFilterValues(PendingIncomeSourceFilters, PendingLedgerRecords.Select(item => item.IncomeSource), SelectedPendingIncomeSource);
        SelectedPendingScanSource = ReplaceFilterValues(PendingScanSourceFilters, PendingLedgerRecords.Select(item => item.ScanSource), SelectedPendingScanSource);
        RefreshPendingFilter();
    }

    private static string ReplaceFilterValues(ObservableCollection<string> target, IEnumerable<string> values, string selected)
    {
        var options = values.Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        target.Clear();
        target.Add(AllFilter);
        foreach (var option in options)
        {
            target.Add(option);
        }
        return target.Contains(selected) ? selected : AllFilter;
    }

    [RelayCommand]
    private void ClearPendingFilters()
    {
        PendingStartDate = null;
        PendingEndDate = null;
        SelectedPendingCharacter = AllFilter;
        SelectedPendingRaid = AllFilter;
        SelectedPendingIncomeSource = AllFilter;
        SelectedPendingScanSource = AllFilter;
        SelectedPendingTransaction = AllFilter;
        SelectedPendingDrop = AllFilter;
    }

    [RelayCommand]
    private void ChooseGamePath()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择包含 bin\\zhcn_hd 和 userdata 的剑网3根目录",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(GamePath) ? GamePath : string.Empty
        };
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        var normalized = _scanner.NormalizeGameRoot(dialog.SelectedPath);
        if (normalized is null)
        {
            MessageBox.Show("所选目录必须同时包含 bin\\zhcn_hd 和 userdata。", "路径无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        GamePath = normalized;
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

        if (GoldAmount == 0)
        {
            MessageBox.Show("金额不能为 0；正数代表收入，负数代表支出。", "无法记账", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (SelectedRole.AssignedProfileId != SelectedProfile?.Id || SelectedRole.IsArchived)
        {
            MessageBox.Show("只能给当前 Profile 的未归档角色记账。", "无法记账", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var entryType = GoldAmount > 0 ? LedgerEntryType.Income : LedgerEntryType.Expense;

        ExecuteLedgerAction("手动记账", () => _ledgerRepository.AddEntry(new LedgerEntryRecord(
                0,
                EntryDate,
                "团队副本",
                SelectedRaidName,
                string.Empty,
                SelectedRole.CharacterKey,
                SelectedRole.CharacterName,
                SelectedRole.Server,
                SelectedRole.AssignedProfileId,
                entryType,
                Math.Abs(GoldAmount),
                ManualDropDetails.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length,
                ManualDropDetails ?? string.Empty,
                SelectedRareDrop ?? string.Empty,
                Note ?? string.Empty,
                entryType == LedgerEntryType.Income ? SelectedManualIncomeSource : string.Empty,
                "手动")));
        GoldAmount = 0;
        ManualDropCount = 0;
        ManualDropDetails = string.Empty;
        Note = string.Empty;
        RefreshEntries();
        SelectedLedgerTabIndex = 3;
        StatusMessage = $"已写入当前 Profile「{SelectedProfile?.Name}」的概览。";
    }

    [RelayCommand]
    private void ScanGkpLedger() => ScanGkpLedgerCore(silent: false);

    private void ScanGkpLedgerCore(bool silent)
    {
        var roots = _scanner.FindGameRoots(GamePath);
        if (roots.Count == 0)
        {
            if (!silent)
            {
                StatusMessage = "还没有找到游戏路径，请先扫描或选择一次游戏目录。";
            }
            return;
        }

        var profileRoles = Roles
            .Where(role => role.AssignedProfileId == SelectedProfile?.Id && !role.IsArchived)
            .ToList();
        if (SelectedProfile is null || profileRoles.Count == 0)
        {
            if (!silent)
            {
                StatusMessage = "当前 Profile 没有可用于自动记账的未归档角色。";
            }
            return;
        }

        var accountCharacters = profileRoles
            .GroupBy(role => role.Account, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => MingYiGkpLedgerReader.NormalizeAccount(group.Key),
                group => (IReadOnlyCollection<string>)group.Select(role => role.CharacterName).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var records = roots
            .SelectMany(root => _gkpLedgerReader.ReadAll(root, accountCharacters, maxRecords: 80, includeGkpHints: IncludeGkpHints))
            .Where(record => accountCharacters.ContainsKey(MingYiGkpLedgerReader.NormalizeAccount(record.Account)))
            .GroupBy(record => record.SourceId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(record => record.RecordTime)
            .Take(80)
            .ToList();
        var existing = PendingLedgerRecords.Select(item => item.SourceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ignored = _ledgerRepository.GetIgnoredSources(SelectedProfile.Id);
        var added = 0;
        var repaired = 0;
        foreach (var record in records)
        {
            if (existing.Contains(record.SourceId) || ignored.Contains(record.SourceId))
            {
                continue;
            }

            if (_ledgerRepository.ContainsSourceMarker(record.SourceId))
            {
                var oldItem = new PendingLedgerRecordViewModel(record);
                var oldRole = FindRoleForPendingRecord(oldItem);
                if (oldRole?.AssignedProfileId is long profileId)
                {
                    repaired += _ledgerRepository.RepairImportedSource(
                        record.SourceId,
                        profileId,
                        oldRole.CharacterKey,
                        oldRole.CharacterName,
                        oldRole.Server,
                        record.IncomeGold,
                        record.ExpenseGold,
                        PendingLedgerRecordViewModel.FormatDropDetails(record.OwnDrops));
                }
                continue;
            }

            PendingLedgerRecords.Add(new PendingLedgerRecordViewModel(record));
            added++;
        }

        if (added > 0 || repaired > 0)
        {
            ResetLedgerHistory();
        }

        if (!silent)
        {
            StatusMessage = added == 0 && repaired == 0
                ? "没有发现新的自动记账待确认记录。"
                : $"新增 {added} 条待确认记录；修复 {repaired} 条旧账目归属。";
        }

        if (repaired > 0)
        {
            RefreshEntries();
        }
    }

    [RelayCommand]
    private void ConfirmPendingLedger(PendingLedgerRecordViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var result = PendingImportResult.Duplicate;
        ExecuteLedgerAction("导入自动账目", () => result = ImportPendingLedger(item));
        if (result == PendingImportResult.InvalidProfile)
        {
            MessageBox.Show("这条记录不属于当前 Profile 的未归档账号，不能导入。", "无法确认", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        RefreshEntries();
        SelectedLedgerTabIndex = 3;
        StatusMessage = result == PendingImportResult.Imported
            ? $"已导入当前 Profile「{SelectedProfile?.Name}」的概览：{item.CharacterName} / {item.RaidName}。"
            : "这条聊天结算已经导入过，已从待确认列表移除。";
    }

    [RelayCommand]
    private void SelectAllPendingLedger()
    {
        foreach (var item in PendingLedgerView.Cast<PendingLedgerRecordViewModel>())
        {
            item.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearPendingLedgerSelection()
    {
        foreach (var item in PendingLedgerRecords)
        {
            item.IsSelected = false;
        }
    }

    [RelayCommand]
    private void ImportSelectedPendingLedger() =>
        ImportPendingLedgerBatch(PendingLedgerView.Cast<PendingLedgerRecordViewModel>().Where(item => item.IsSelected).ToList(), "所选");

    [RelayCommand]
    private void ImportAllPendingLedger() =>
        ImportPendingLedgerBatch(PendingLedgerView.Cast<PendingLedgerRecordViewModel>().ToList(), "筛选结果");

    private void ImportPendingLedgerBatch(IReadOnlyList<PendingLedgerRecordViewModel> items, string scope)
    {
        if (items.Count == 0)
        {
            StatusMessage = scope == "所选" ? "请先勾选要导入的记录。" : "当前没有待导入记录。";
            return;
        }

        var imported = 0;
        var duplicates = 0;
        var invalid = 0;
        ExecuteLedgerAction($"{scope}导入", () =>
        {
            foreach (var item in items)
            {
                switch (ImportPendingLedger(item))
                {
                    case PendingImportResult.Imported:
                        imported++;
                        break;
                    case PendingImportResult.Duplicate:
                        duplicates++;
                        break;
                    case PendingImportResult.InvalidProfile:
                        invalid++;
                        break;
                }
            }
        });

        RefreshEntries();
        if (imported > 0)
        {
            SelectedLedgerTabIndex = 3;
        }
        StatusMessage = $"{scope}导入完成：成功 {imported} 条，重复 {duplicates} 条，归属不符 {invalid} 条。";
    }

    private PendingImportResult ImportPendingLedger(PendingLedgerRecordViewModel item)
    {
        if (_ledgerRepository.ContainsSourceMarker(item.SourceId))
        {
            PendingLedgerRecords.Remove(item);
            return PendingImportResult.Duplicate;
        }

        var role = FindRoleForPendingRecord(item);
        if (role?.AssignedProfileId is not long profileId || profileId != SelectedProfile?.Id)
        {
            return PendingImportResult.InvalidProfile;
        }

        var marker = $"聊天结算扫描：{item.SourceId}";
        if (item.IncomeGold > 0)
        {
            _ledgerRepository.AddEntry(new LedgerEntryRecord(
                0,
                item.RecordTime,
                "团队副本",
                item.RaidName,
                string.Empty,
                role.CharacterKey,
                role.CharacterName,
                role.Server,
                profileId,
                LedgerEntryType.Income,
                item.IncomeGold,
                Math.Max(0, item.DropCount),
                item.DropDetails,
                item.SpecialDrop,
                marker,
                item.IncomeSource,
                item.ScanSource));
        }

        if (item.ExpenseGold > 0)
        {
            _ledgerRepository.AddEntry(new LedgerEntryRecord(
                0,
                item.RecordTime,
                "团队副本",
                item.RaidName,
                string.Empty,
                role.CharacterKey,
                role.CharacterName,
                role.Server,
                profileId,
                LedgerEntryType.Expense,
                item.ExpenseGold,
                0,
                string.Empty,
                string.Empty,
                marker,
                string.Empty,
                item.ScanSource));
        }

        PendingLedgerRecords.Remove(item);
        return PendingImportResult.Imported;
    }

    private enum PendingImportResult
    {
        Imported,
        Duplicate,
        InvalidProfile
    }

    [RelayCommand]
    private void DeleteSelectedPendingLedger()
    {
        var items = PendingLedgerView.Cast<PendingLedgerRecordViewModel>().Where(item => item.IsSelected).ToList();
        if (items.Count == 0)
        {
            StatusMessage = "请先勾选要忽略的记录。";
            return;
        }

        ExecuteLedgerAction("忽略所选待确认记录", () =>
        {
            _ledgerRepository.IgnoreSources(SelectedProfile!.Id, items.Select(item => item.SourceId));
            foreach (var item in items)
            {
                PendingLedgerRecords.Remove(item);
            }
        });
        StatusMessage = $"已忽略 {items.Count} 条记录，可使用撤销恢复。";
    }

    [RelayCommand]
    private void SelectAllOverviewSessions()
    {
        foreach (var session in OverviewDays.SelectMany(day => day.Sessions))
        {
            session.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearOverviewSelection()
    {
        foreach (var session in OverviewDays.SelectMany(day => day.Sessions))
        {
            session.IsSelected = false;
        }
    }

    [RelayCommand]
    private void DeleteSelectedOverviewSessions()
    {
        var sessions = OverviewDays.SelectMany(day => day.Sessions).Where(session => session.IsSelected).ToList();
        var ids = sessions.SelectMany(session => session.EntryIds).Distinct().ToList();
        if (ids.Count == 0)
        {
            StatusMessage = "请先勾选要删除的已入账记录。";
            return;
        }

        ExecuteLedgerAction("删除已入账记录", () => _ledgerRepository.DeleteEntries(ids));
        RefreshEntries();
        StatusMessage = $"已删除 {sessions.Count} 组账目，可使用撤销恢复。";
    }

    [RelayCommand]
    private void SaveLedgerEntry(LedgerEntryRowViewModel? item)
    {
        if (item is null || item.Gold < 0 || item.DropCount < 0)
        {
            return;
        }

        _ledgerRepository.UpdateEntry(item.ToRecord());
        RefreshEntries();
        StatusMessage = "账本金额、掉落件数、特殊掉落和备注已保存。";
    }

    [RelayCommand]
    private void RefreshOverviewRange()
    {
        if (OverviewEndDate.Date < OverviewStartDate.Date)
        {
            StatusMessage = "结束日期不能早于开始日期。";
            return;
        }

        RefreshEntries();
        StatusMessage = $"已显示 {OverviewStartDate:yyyy-MM-dd} 至 {OverviewEndDate:yyyy-MM-dd} 的结算。";
    }

    [RelayCommand]
    private void RejectPendingLedger(PendingLedgerRecordViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        ExecuteLedgerAction("忽略待确认记录", () =>
        {
            _ledgerRepository.IgnoreSources(SelectedProfile!.Id, [item.SourceId]);
            PendingLedgerRecords.Remove(item);
        });
        StatusMessage = $"已忽略记录：{item.RaidName}，可使用撤销恢复。";
    }

    [RelayCommand]
    private void UndoLedger()
    {
        if (_undoLedgerSteps.Count == 0)
        {
            return;
        }

        var step = _undoLedgerSteps[^1];
        _undoLedgerSteps.RemoveAt(_undoLedgerSteps.Count - 1);
        RestoreLedgerState(step.Before);
        _redoLedgerSteps.Add(step);
        UpdateLedgerHistoryState($"已撤销：{step.Name}");
    }

    [RelayCommand]
    private void RedoLedger()
    {
        if (_redoLedgerSteps.Count == 0)
        {
            return;
        }

        var step = _redoLedgerSteps[^1];
        _redoLedgerSteps.RemoveAt(_redoLedgerSteps.Count - 1);
        RestoreLedgerState(step.After);
        _undoLedgerSteps.Add(step);
        UpdateLedgerHistoryState($"已恢复：{step.Name}");
    }

    private void ExecuteLedgerAction(string name, Action action)
    {
        if (SelectedProfile is null)
        {
            action();
            return;
        }

        var before = CaptureLedgerState(SelectedProfile.Id);
        action();
        var after = CaptureLedgerState(SelectedProfile.Id);
        _undoLedgerSteps.Add(new LedgerHistoryStep(name, before, after));
        if (_undoLedgerSteps.Count > 5)
        {
            _undoLedgerSteps.RemoveAt(0);
        }
        _redoLedgerSteps.Clear();
        UpdateLedgerHistoryState($"最近操作：{name}");
    }

    private LedgerStateSnapshot CaptureLedgerState(long profileId) => new(
        profileId,
        _ledgerRepository.GetEntries(profileId, int.MaxValue).ToList(),
        PendingLedgerRecords.Select(item => item.Clone()).ToList(),
        _ledgerRepository.GetIgnoredSources(profileId).ToList());

    private void RestoreLedgerState(LedgerStateSnapshot state)
    {
        _ledgerRepository.ReplaceProfileEntries(state.ProfileId, state.Entries);
        _ledgerRepository.ReplaceIgnoredSources(state.ProfileId, state.IgnoredSources);
        PendingLedgerRecords.Clear();
        foreach (var item in state.PendingRecords.Select(item => item.Clone()))
        {
            PendingLedgerRecords.Add(item);
        }
        RefreshPendingFilterOptions();
        RefreshEntries();
    }

    private void ResetLedgerHistory()
    {
        _undoLedgerSteps.Clear();
        _redoLedgerSteps.Clear();
        UpdateLedgerHistoryState("可撤销最近 5 步");
    }

    private void UpdateLedgerHistoryState(string status)
    {
        LedgerHistoryStatus = status;
        CanUndoLedger = _undoLedgerSteps.Count > 0;
        CanRedoLedger = _redoLedgerSteps.Count > 0;
    }

    private sealed record LedgerStateSnapshot(
        long ProfileId,
        IReadOnlyList<LedgerEntryRecord> Entries,
        IReadOnlyList<PendingLedgerRecordViewModel> PendingRecords,
        IReadOnlyList<string> IgnoredSources);

    private sealed record LedgerHistoryStep(
        string Name,
        LedgerStateSnapshot Before,
        LedgerStateSnapshot After);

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
        var roots = _scanner.FindGameRoots(GamePath);
        if (roots.Count == 0)
        {
            StatusMessage = "还没有找到游戏路径，请先在「账号分配」扫描/选择一次游戏路径。";
            return;
        }

        var databaseRoot = roots.FirstOrDefault(root => MingYiDungeonCdReader.FindDatabasePath(root) is not null);
        if (databaseRoot is null)
        {
            StatusMessage = "没有找到茗伊秘境统计数据库 dungeon_stat.v3.db。";
            return;
        }

        var rows = _dungeonReader.ReadAll(databaseRoot);
        if (rows.Count == 0)
        {
            StatusMessage = $"找到了茗伊秘境统计数据库，但没有读出记录：{MingYiDungeonCdReader.FindDatabasePath(databaseRoot)}";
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
            if (assignment is null
                || assignment.IsArchived
                || assignment.ProfileId != SelectedProfile?.Id)
            {
                continue;
            }

            profiles.TryGetValue(assignment?.ProfileId ?? -1, out var profile);
            Roles.Add(new LedgerRoleViewModel(character, assignment, profile));
        }

        if (SelectedRole is null || !Roles.Contains(SelectedRole))
        {
            SelectedRole = Roles.FirstOrDefault();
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

    private LedgerRoleViewModel? FindRoleForPendingRecord(PendingLedgerRecordViewModel item)
    {
        var account = MingYiGkpLedgerReader.NormalizeAccount(item.Account);
        var exact = Roles.FirstOrDefault(role =>
            string.Equals(MingYiGkpLedgerReader.NormalizeAccount(role.Account), account, StringComparison.OrdinalIgnoreCase)
            && string.Equals(role.CharacterName, item.CharacterName, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        return Roles.FirstOrDefault(role =>
            role.AssignedProfileId == SelectedProfile?.Id
            && !role.IsArchived
            && string.Equals(MingYiGkpLedgerReader.NormalizeAccount(role.Account), account, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshEntries()
    {
        var records = _ledgerRepository.GetEntries(SelectedProfile?.Id, 5000)
            .Where(entry => entry.Date >= OverviewStartDate.Date && entry.Date < OverviewEndDate.Date.AddDays(1))
            .ToList();
        Entries.Clear();
        foreach (var entry in records)
        {
            Entries.Add(new LedgerEntryRowViewModel(entry));
        }

        var sessions = records
            .GroupBy(GetLedgerSessionKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => new LedgerSessionViewModel(group.ToList()))
            .OrderByDescending(session => session.Date)
            .ToList();
        OverviewDays.Clear();
        foreach (var day in sessions.GroupBy(session => session.Date.Date).OrderByDescending(group => group.Key))
        {
            OverviewDays.Add(new LedgerDayViewModel(day.Key, day.ToList()));
        }

        var income = sessions.Sum(session => session.Income);
        var expense = sessions.Sum(session => session.Expense);
        Overview = new LedgerOverview(
            income,
            expense,
            income - expense,
            sessions.Count,
            0,
            sessions.Count(session => !string.IsNullOrWhiteSpace(session.SpecialDrop)),
            sessions.GroupBy(session => session.CharacterName).OrderByDescending(group => group.Sum(item => item.Net)).Select(group => group.Key).FirstOrDefault() ?? "暂无",
            sessions.GroupBy(session => session.RaidName).OrderByDescending(group => group.Count()).Select(group => group.Key).FirstOrDefault() ?? "暂无");
        RefreshLockouts();
    }

    private static string GetLedgerSessionKey(LedgerEntryRecord entry)
    {
        const string marker = "聊天结算扫描：";
        var start = entry.Note.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return $"manual:{entry.Id}";
        }

        start += marker.Length;
        var end = entry.Note.IndexOf('；', start);
        return end < 0 ? entry.Note[start..] : entry.Note[start..end];
    }

    private static DateTime StartOfWeek(DateTime date)
    {
        var days = ((int)date.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        return date.Date.AddDays(-days);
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

        // 全部：所有赛季/资料片的团队副本全列出来（越新的赛季排越前），包括没进度的老赛季。
        return _dungeonCatalog.Seasons.SelectMany(season => season.TeamRaids).ToList();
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
