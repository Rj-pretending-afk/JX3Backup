using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Threading;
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
    public PendingLedgerRecordViewModel(MingYiGkpLedgerRecord record, string? sect = null)
    {
        Record = record;
        SourceId = record.SourceId;
        Account = record.Account;
        RaidName = record.RaidName;
        RecordTime = record.RecordTime;
        IncomeGold = decimal.Truncate(record.IncomeGold);
        ExpenseGold = decimal.Truncate(record.ExpenseGold);
        ParticipantCount = record.ParticipantCount;
        DropCount = record.DropCount;
        DropDetails = FormatDropDetails(record.OwnDrops);
        CharacterName = string.IsNullOrWhiteSpace(record.CharacterName) ? "未匹配" : record.CharacterName;
        Server = record.Server;
        Sect = string.IsNullOrWhiteSpace(sect) ? "未知门派" : sect;
        SectBrush = MenpaiPalette.Resolve(Sect)?.Brush ?? Brushes.Gray;
        NameBrush = LedgerViewModel.NameBrushForSect(sect);
        BossSummary = record.BossNames.Count == 0 ? "-" : string.Join("、", record.BossNames);
        Summary = record.Summary;
        IncomeSource = record.IncomeSource switch
        {
            "工资" => "副本收入",
            "其他" => "其他收入",
            _ => record.IncomeSource
        };
        ScanSource = record.ScanSource;
        EvidenceText = record.Evidence is null || record.Evidence.Count == 0
            ? "没有附加原始证据。"
            : string.Join('\n', record.Evidence.Select(item =>
                $"{item.Time:MM-dd HH:mm:ss} [{item.MessageType}] {item.Talker} {item.Text}".Trim()));
        ConfidenceLabel = ScanSource.Contains("JCL", StringComparison.OrdinalIgnoreCase)
            ? record.BossNames.Count > 0 ? "JCL 已确认 Boss" : "JCL 未确认 Boss"
            : "仅聊天账目";
        SpecialDrop = SuggestSpecialDrop(record.OwnDrops);
    }

    public MingYiGkpLedgerRecord Record { get; }
    public string SourceId { get; }
    public string Account { get; }
    public DateTime RecordTime { get; }
    public int ParticipantCount { get; }
    public string CharacterName { get; }
    public string Server { get; }
    public string Sect { get; }
    public Brush SectBrush { get; }
    public Brush NameBrush { get; }
    public string BossSummary { get; }
    public string Summary { get; }
    public string IncomeSource { get; }
    public string ScanSource { get; }
    public int? MapId => Record.MapId;
    public string EvidenceText { get; }
    public string ConfidenceLabel { get; }
    public bool HasCombatEvidence => ScanSource.Contains("JCL", StringComparison.OrdinalIgnoreCase);

    public string DropDetails { get; }
    public IReadOnlyList<MingYiOwnDrop> OwnDrops => Record.OwnDrops;
    public string OwnDropSummary => string.IsNullOrWhiteSpace(DropDetails) ? "-" : DropDetails.Replace("\n", "、", StringComparison.Ordinal);
    public int PurchaseCount => OwnDrops.Count;
    public string PurchaseCountText => PurchaseCount == 0 ? "无" : PurchaseCount.ToString();
    public string PurchaseTooltip => PurchaseCount == 0 ? "没有购买或物品获得记录" : DropDetails;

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

    [ObservableProperty]
    private bool isEditing;

    public static string FormatDropDetails(IReadOnlyList<MingYiOwnDrop> drops) => string.Join('\n', drops.Select(drop =>
        drop.Gold > 0 ? $"{drop.ItemName}（-{decimal.Truncate(drop.Gold):0} 金）" : drop.ItemName));

    private static string SuggestSpecialDrop(IReadOnlyList<MingYiOwnDrop> drops)
    {
        var keywords = new[] { "玄晶", "马具", "宠物", "挂件", "坐骑", "外观", "称号", "秘籍" };
        return string.Join("、", drops.Select(drop => keywords.FirstOrDefault(keyword =>
                drop.ItemName.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            .Where(value => value is not null).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    public PendingLedgerRecordViewModel Clone() => new(Record, Sect)
    {
        RaidName = RaidName,
        IncomeGold = IncomeGold,
        ExpenseGold = ExpenseGold,
        DropCount = DropCount,
        SpecialDrop = SpecialDrop,
        IsSelected = IsSelected,
        IsEditing = IsEditing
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
        IncomeSource = NormalizeIncomeSource(entries.Select(entry => entry.IncomeSource).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)));
        ScanSource = entries.Select(entry => entry.ScanSource).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "-";
        EntryIds = entries.Select(entry => entry.Id).Where(id => id > 0).ToList();
        SourceId = entries.Select(entry => ExtractSourceId(entry.Note)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
    }

    public LedgerSessionViewModel(StructuredLedgerSession session)
    {
        Date = session.OccurredAt;
        CharacterName = session.CharacterName;
        RaidName = session.RaidName;
        Income = session.Income;
        Expense = session.Expense;
        DropDetails = string.Join("、", session.Drops
            .Where(item => item.Category == LedgerDropCategory.OwnEquipment)
            .Select(item => item.Name));
        SpecialDrop = string.Join("、", session.Drops
            .Where(item => item.Category == LedgerDropCategory.Special)
            .Select(item => item.Name));
        Note = session.Note;
        var hasDungeonIncome = session.Transactions.Any(item =>
            item.Direction == LedgerFlowDirection.Income && item.Category == LedgerTransactionCategory.Wage);
        var hasOtherIncome = session.Transactions.Any(item =>
            item.Direction == LedgerFlowDirection.Income && item.Category == LedgerTransactionCategory.OtherIncome);
        IncomeSource = hasDungeonIncome && hasOtherIncome ? "副本收入、其他收入"
            : hasDungeonIncome ? "副本收入"
            : hasOtherIncome ? "其他收入"
            : "-";
        ScanSource = session.IsManual ? "手动" : "聊天";
        EntryIds = [];
        StructuredId = session.Id;
        SourceId = session.SourceId;
    }

    public DateTime Date { get; }
    public string CharacterName { get; }
    public string RaidName { get; }
    public decimal Income { get; }
    public decimal Expense { get; }
    public decimal Net => Income - Expense;
    public string IncomeText => $"+{decimal.Truncate(Income):0} 金";
    public string ExpenseText => $"-{decimal.Truncate(Expense):0} 金";
    public string NetText => $"{(Net >= 0 ? "+" : "-")}{decimal.Truncate(Math.Abs(Net)):0} 金";
    public Brush NetBrush => Net >= 0 ? Brushes.IndianRed : Brushes.MediumSeaGreen;
    public string DropDetails { get; }
    public string DropDetailsText => string.IsNullOrWhiteSpace(DropDetails) ? "没有识别到物品获得" : DropDetails;
    public string SpecialDrop { get; }
    public string Note { get; }
    public string IncomeSource { get; }
    public string ScanSource { get; }
    public IReadOnlyList<long> EntryIds { get; }
    public long StructuredId { get; }
    public string SourceId { get; }

    // 角色名染色（按门派）。由构建方按角色名从名册解析后赋值；默认不染色。
    public Brush CharacterSectBrush { get; set; } = LedgerViewModel.NameBrushForSect(null);

    [ObservableProperty]
    private bool isSelected;

    // 概览卡片双击展开明细（物品获得/特殊掉落/备注）用。
    [ObservableProperty]
    private bool isExpanded;

    private static string ExtractSourceId(string note)
    {
        const string marker = "聊天结算扫描：";
        var start = note.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return string.Empty;
        var value = note[(start + marker.Length)..];
        var end = value.IndexOfAny(['；', ';', '\r', '\n']);
        return (end < 0 ? value : value[..end]).Trim();
    }

    private static string NormalizeIncomeSource(string? value) => value switch
    {
        "工资" => "副本收入",
        "其他" => "其他收入",
        null or "" => "-",
        _ => value
    };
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
    public string Summary => $"{Sessions.Count} 场    +{decimal.Truncate(Income):0}    -{decimal.Truncate(Expense):0}    结算 {(Net >= 0 ? "+" : "-")}{decimal.Truncate(Math.Abs(Net)):0} 金";
}

public sealed partial class LedgerTeamTagViewModel : ObservableObject
{
    private readonly LedgerTeamTag _tag;

    public LedgerTeamTagViewModel(LedgerTeamTag tag)
    {
        _tag = tag;
        Name = tag.Name;
        Leader = tag.Leader;
        Note = tag.Note;
    }

    public long Id => _tag.Id;
    [ObservableProperty] private string name;
    [ObservableProperty] private string leader;
    [ObservableProperty] private string note;
    [ObservableProperty] private bool isSelected;

    public LedgerTeamTag ToRecord() => _tag with
    {
        Name = Name?.Trim() ?? string.Empty,
        Leader = Leader?.Trim() ?? string.Empty,
        Note = Note?.Trim() ?? string.Empty
    };
}

public sealed class MingYiDataSourceStatusViewModel
{
    public MingYiDataSourceStatusViewModel(MingYiDataSourceStatus status)
    {
        Account = status.Account;
        ChatStatus = status.HasChat
            ? $"聊天 {status.ChatDatabaseCount} 个 · {FormatTime(status.LatestChatWrite)}"
            : "没有聊天数据库";
        CombatStatus = status.HasCombatLog
            ? $"JCL {status.CombatLogCount} 个 · {FormatTime(status.LatestCombatLogWrite)}"
            : status.CombatLogEnabled == true ? "JCL 已开启，等待产生文件" : "没有 JCL";
        SettingStatus = status.CombatLogEnabled switch
        {
            true => "副本战斗记录：已开启",
            false => "副本战斗记录：未开启",
            _ => "副本战斗记录：未能读取设置"
        };
        Summary = status.Summary;
    }

    public string Account { get; }
    public string ChatStatus { get; }
    public string CombatStatus { get; }
    public string SettingStatus { get; }
    public string Summary { get; }

    private static string FormatTime(DateTime? value) => value is null ? "-" : value.Value.ToString("MM-dd HH:mm");
}

public sealed partial class LedgerViewModel : ObservableObject
{
    private const bool IncludeGkpHints = true;
    private const string AllFilter = "全部";
    public string AutoLedgerModeLabel => "聊天自动记账";
    public string AutoLedgerModeDescription => "副本收入按聊天结算价记录；普通金钱变化按日汇总为其他收入。GKP 文件只补充副本名称。";

    private readonly ShellProfileStore _profileStore;
    private readonly LedgerRepository _ledgerRepository;
    private readonly BossCdPreferenceStore _bossCdPreferenceStore;
    private readonly StructuredLedgerRepository _structuredLedgerRepository;
    private bool _settingDetailedSelection;
    private readonly LedgerAnalyticsService _analyticsService = new();
    private readonly GameScanner _scanner = new();
    private readonly BackupMainViewModel? _backupViewModel;
    private readonly MingYiDungeonCdReader _dungeonReader = new();
    private readonly MingYiGkpLedgerReader _gkpLedgerReader = new();
    private readonly MingYiRaidScanService _raidScanService = new();
    private readonly MingYiDataSourceDiagnosticService _dataSourceDiagnosticService = new();
    private readonly GameProcessGuard _gameProcessGuard = new();
    private readonly DispatcherTimer _automaticScanTimer;
    private bool _automaticScanBusy;
    private readonly DungeonMapNameStore _mapNameStore = new();
    private DungeonCatalog _dungeonCatalog = DungeonCatalog.Load();
    private IReadOnlyList<DungeonCdRow> _lastDungeonRows = Array.Empty<DungeonCdRow>();
    private bool _allowAutomaticScan;
    private readonly System.Threading.SemaphoreSlim _scanGate = new(1, 1);
    private int _profileScanRevision;
    private bool _allowPreferenceSave;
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

    // 角色名不染色时用的正常文字色。
    private static readonly Brush UncoloredNameBrush = CreateFrozenBrush(
        (Color)ColorConverter.ConvertFromString("#ECECEC"));

    /// <summary>角色名染色：认得出门派 -> 门派 UI 强调色；认不出门派 -> 正常白字（不染色）。
    /// 全站角色名统一走这个（用户要求：跟门派染色，未知门派不染色）。</summary>
    public static Brush NameBrushForSect(string? sect)
    {
        var menpai = MenpaiPalette.Resolve(sect);
        return menpai is null ? UncoloredNameBrush : CreateFrozenBrush(Theme.AccentTheme.ResolveUiAccent(menpai.Name));
    }

    /// <summary>从名册建「角色名 -> 门派」映射，给账目按角色名染色用（账目本身不带门派）。</summary>
    private Dictionary<string, string> BuildSectByCharacterName()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in Roles)
        {
            if (string.IsNullOrWhiteSpace(role.CharacterName)) continue;
            // 同名取第一个；门派染色只是提示，不用纠结跨账号同名的极少数情况。
            map.TryAdd(role.CharacterName, role.Sect);
        }
        return map;
    }

    public LedgerViewModel(ShellProfileStore profileStore, LedgerRepository ledgerRepository,
        BackupMainViewModel? backupViewModel = null, BossCdPreferenceStore? bossCdPreferenceStore = null,
        StructuredLedgerRepository? structuredLedgerRepository = null)
    {
        _structuredLedgerRepository = structuredLedgerRepository ?? new StructuredLedgerRepository();
        _profileStore = profileStore;
        _ledgerRepository = ledgerRepository;
        _bossCdPreferenceStore = bossCdPreferenceStore ?? new BossCdPreferenceStore();
        _ledgerRepository.RepairMissingProfileAssignments();
        _structuredLedgerRepository.MigrateLegacyEntries();
        _structuredLedgerRepository.MigrateChatMoneyUnits();
        // 修复扫描场次 + 按副本目录重新归类：数据、目录、程序版本都没变时直接跳过。
        _structuredLedgerRepository.RunStartupMaintenance(_dungeonCatalog);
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
        _automaticScanTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _automaticScanTimer.Tick += async (_, _) => await RunAutomaticScanAsync();
        if (_backupViewModel is not null)
        {
            var preferences = _backupViewModel.GetLedgerScanPreferences();
            AutomaticScanEnabled = preferences.Enabled;
            AutomaticScanIntervalSeconds = preferences.IntervalSeconds;
        }
        _allowPreferenceSave = true;
        SaveAutomaticScanPreferences();
        _automaticScanTimer.Start();
    }

    public ObservableCollection<ShellProfileRecord> Profiles { get; } = new();
    public ObservableCollection<LedgerRoleViewModel> Roles { get; } = new();
    public ObservableCollection<LedgerEntryRowViewModel> Entries { get; } = new();
    public ObservableCollection<LedgerDayViewModel> OverviewDays { get; } = new();
    public ObservableCollection<BossLockoutRecord> Lockouts { get; } = new();
    public ObservableCollection<BossDotViewModel> BossDots { get; } = new();
    public ObservableCollection<UnnamedDungeonMapViewModel> UnnamedDungeonMaps { get; } = new();
    public ObservableCollection<PendingLedgerRecordViewModel> PendingLedgerRecords { get; } = new();
    public ObservableCollection<PendingLedgerRecordViewModel> RejectedLedgerRecords { get; } = new();
    public ObservableCollection<StructuredLedgerSessionViewModel> DetailedSessions { get; } = new();
    public ObservableCollection<LedgerTeamTagViewModel> TeamTags { get; } = new();
    public ObservableCollection<MingYiDataSourceStatusViewModel> DataSourceStatuses { get; } = new();
    public int DetailedSessionCount => DetailedSessions.Count;
    public string CurrentDailyDungeon => DailyDungeonCalendar.Default.ForTime(DateTimeOffset.Now) ?? "日历快照未覆盖今天";
    public int SelectedDetailedSessionCount => DetailedSessions.Count(item => item.IsSelected);
    public bool? AllDetailedSessionsSelected
    {
        get => SelectedDetailedSessionCount == 0 ? false
            : SelectedDetailedSessionCount == DetailedSessions.Count ? true : null;
        set
        {
            if (value is not null) SetDetailedSelection(value.Value);
        }
    }
    public decimal DetailedIncome => DetailedSessions.Sum(item => item.Income);
    public decimal DetailedExpense => DetailedSessions.Sum(item => item.Expense);
    public decimal DetailedNet => DetailedIncome - DetailedExpense;
    public ICollectionView PendingLedgerView { get; }
    public ObservableCollection<string> PendingCharacterFilters { get; } = new([AllFilter]);
    public ObservableCollection<string> PendingRaidFilters { get; } = new([AllFilter]);
    public ObservableCollection<string> PendingIncomeSourceFilters { get; } = new([AllFilter]);
    public ObservableCollection<string> PendingScanSourceFilters { get; } = new([AllFilter]);
    public IReadOnlyList<string> PendingTransactionFilters { get; } = [AllFilter, "仅收入", "仅支出", "同时有收支"];
    public IReadOnlyList<string> PendingDropFilters { get; } = [AllFilter, "有物品获得", "有特殊掉落", "无掉落"];

    /// <summary>Boss CD 矩阵：横轴=角色(列)，竖轴=副本档(行)，一次看多个角色是否搞定。</summary>
    public ObservableCollection<ProfileCdCharColumnViewModel> ProfileCdCharColumns { get; } = new();
    public ObservableCollection<ProfileCdRaidRowViewModel> ProfileCdRaidRows { get; } = new();
    public ObservableCollection<string> WeeklyCdRaidHeaders { get; } = new();
    public ObservableCollection<WeeklyCdRoleRowViewModel> WeeklyCdRoleRows { get; } = new();
    // 转置版（角色列 / 副本行，跟 Boss 详情同向）。
    public ObservableCollection<ProfileCdCharColumnViewModel> WeeklyCdCharColumns { get; } = new();
    public ObservableCollection<WeeklyCdRaidStatusRowViewModel> WeeklyCdRaidRows { get; } = new();

    [ObservableProperty]
    private bool isBossDetailView;

    [ObservableProperty]
    private bool isCdEditMode;

    [RelayCommand]
    private void ShowWeeklyCd() => IsBossDetailView = false;

    [RelayCommand]
    private void ShowBossDetail() => IsBossDetailView = true;

    [RelayCommand]
    private void ToggleCdEditMode() => IsCdEditMode = !IsCdEditMode;

    /// <summary>
    /// Boss CD 总览的视角。默认清单由 DungeonCatalog 提供，用户自定义设置优先。
    /// 全部=所有团队副本；只看打过的=只列进过的。
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfileCdScopeLabel))]
    private ProfileCdScope profileCdScope = ProfileCdScope.Default;

    public string ProfileCdScopeLabel => ProfileCdScope switch
    {
        ProfileCdScope.Default => "视角：打过的＋本赛季",
        ProfileCdScope.All => "视角：全部副本",
        _ => "视角：只看打过的"
    };

    partial void OnProfileCdScopeChanged(ProfileCdScope value) => RefreshProfileCd();

    public IReadOnlyList<string> RaidNames => RaidBossCatalog.QuickEntryRaids;
    public IReadOnlyList<string> RareDropOptions { get; } = ["", "玄晶", "马具", "宠物", "挂件", "坐骑", "外观", "称号", "秘籍", "其他"];
    public IReadOnlyList<string> IncomeSourceOptions { get; } = ["副本收入", "其他收入"];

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
    private string dataSourceSummary = "尚未检查自动扫描数据源。";

    [ObservableProperty]
    private bool automaticScanEnabled = true;

    [ObservableProperty]
    private int automaticScanIntervalSeconds = 30;

    [ObservableProperty]
    private string automaticScanStatus = "等待游戏运行。";

    partial void OnAutomaticScanIntervalSecondsChanged(int value)
    {
        var seconds = Math.Clamp(value, 15, 300);
        if (seconds != value) AutomaticScanIntervalSeconds = seconds;
        _automaticScanTimer.Interval = TimeSpan.FromSeconds(seconds);
        SaveAutomaticScanPreferences();
    }

    partial void OnAutomaticScanEnabledChanged(bool value) => SaveAutomaticScanPreferences();

    private void SaveAutomaticScanPreferences()
    {
        if (_allowPreferenceSave)
        {
            _backupViewModel?.SaveLedgerScanPreferences(AutomaticScanEnabled, AutomaticScanIntervalSeconds);
        }
    }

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
    private string selectedManualIncomeSource = "其他收入";

    [ObservableProperty]
    private string newTeamTagName = string.Empty;

    [ObservableProperty]
    private string newTeamTagLeader = string.Empty;

    [ObservableProperty]
    private string newTeamTagNote = string.Empty;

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
    private LedgerOverviewReport analyticsOverview = EmptyOverviewReport();

    [ObservableProperty]
    private MonthlyLedgerReport monthlyReport = EmptyMonthlyReport();

    [ObservableProperty]
    private DateTime selectedReportMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public string SelectedReportMonthText => $"{SelectedReportMonth:yyyy 年 M 月}";

    [RelayCommand]
    private void PreviousReportMonth() => SelectedReportMonth = SelectedReportMonth.AddMonths(-1);

    [RelayCommand]
    private void NextReportMonth() => SelectedReportMonth = SelectedReportMonth.AddMonths(1);

    partial void OnSelectedReportMonthChanged(DateTime value)
    {
        OnPropertyChanged(nameof(SelectedReportMonthText));
        RefreshAnalytics();
    }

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
        _profileScanRevision++;
        ResetLedgerHistory();
        ClearPendingRecords();
        RejectedLedgerRecords.Clear();
        RefreshRoles();
        LoadPendingCandidates();
        RefreshEntries();
        if (_allowAutomaticScan && _backupViewModel?.HasValidGamePath == true)
        {
            _ = ScanGkpLedgerCoreAsync(silent: true);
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
                "有物品获得" => !string.IsNullOrWhiteSpace(item.DropDetails),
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

        ExecuteLedgerAction("手动记账", () =>
        {
            _ledgerRepository.AddEntry(new LedgerEntryRecord(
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
                "手动"));

            var direction = entryType == LedgerEntryType.Income ? LedgerFlowDirection.Income : LedgerFlowDirection.Expense;
            var category = entryType == LedgerEntryType.Income
                ? (SelectedManualIncomeSource == "副本收入" ? LedgerTransactionCategory.Wage : LedgerTransactionCategory.OtherIncome)
                : LedgerTransactionCategory.OtherExpense;
            var drops = (ManualDropDetails ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(value => new StructuredLedgerDrop(0, LedgerDropCategory.OwnEquipment, value, 0, string.Empty, LedgerValueOrigin.User))
                .ToList();
            if (!string.IsNullOrWhiteSpace(SelectedRareDrop))
                drops.Add(new StructuredLedgerDrop(0, LedgerDropCategory.Special, SelectedRareDrop.Trim(), 0, string.Empty, LedgerValueOrigin.User));
            _structuredLedgerRepository.SaveSession(new StructuredLedgerSession(
                0, SelectedProfile!.Id, EntryDate, SelectedRole.CharacterKey, SelectedRole.CharacterName, SelectedRole.Server,
                SelectedRaidName, string.Empty, string.Empty, string.Empty, Note ?? string.Empty, string.Empty, true,
                default, default,
                [new StructuredLedgerTransaction(0, direction, category, Math.Abs(GoldAmount), string.Empty, string.Empty, LedgerValueOrigin.User)],
                drops, []));
        });
        GoldAmount = 0;
        ManualDropCount = 0;
        ManualDropDetails = string.Empty;
        Note = string.Empty;
        RefreshEntries();
        SelectedLedgerTabIndex = 2;
        StatusMessage = $"已写入当前 Profile「{SelectedProfile?.Name}」的正式账本。";
    }

    [RelayCommand]
    private Task ScanGkpLedger() => ScanGkpLedgerCoreAsync(silent: false);

    private async Task ScanGkpLedgerCoreAsync(bool silent)
    {
        var revision = _profileScanRevision;
        var profileId = SelectedProfile?.Id;
        // 先让构造/显示窗口完成；日志遍历与解析在后台进行。
        await Task.Yield();
        await _scanGate.WaitAsync();
        try
        {
            if (revision != _profileScanRevision || profileId != SelectedProfile?.Id) return;
            if (silent) ImportBackupScan(silent: true);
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

            AutomaticScanStatus = "正在后台扫描聊天与 JCL，界面可以继续使用…";
            var scan = await Task.Run(() => (
                Statuses: ReadDataSourceStatuses(roots, accountCharacters.Keys.ToList()),
                Records: ReadScannedRecords(roots, accountCharacters)));
            while (IsLedgerEditorOpen() && revision == _profileScanRevision)
                await Task.Delay(150);
            if (revision != _profileScanRevision || profileId != SelectedProfile?.Id) return;
            ApplyDataSourceStatuses(scan.Statuses);
            if (silent) ApplyScannedRecords(scan.Records, silent: true);
            else ExecuteLedgerAction("重新扫描聊天记录", () => ApplyScannedRecords(scan.Records, silent: false));
            AutomaticScanStatus = $"上次扫描 {DateTime.Now:HH:mm:ss} · 候选 {PendingLedgerRecords.Count} 条";
        }
        catch (Exception ex)
        {
            if (revision == _profileScanRevision)
            {
                AutomaticScanStatus = $"扫描失败：{ex.Message}";
                StatusMessage = "扫描失败，已保留原有账目；可以稍后重新扫描。";
            }
        }
        finally
        {
            _scanGate.Release();
        }
    }

    private List<MingYiGkpLedgerRecord> ReadScannedRecords(
        IReadOnlyList<string> roots,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> accountCharacters) => roots
            .SelectMany(root => _raidScanService.ReadAll(root, accountCharacters, _dungeonCatalog,
                DungeonCatalog.CurrentSeasonStartedAt, maximumRecords: 120))
            .GroupBy(record => record.SourceId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(record => record.RecordTime)
            .Take(80)
            .ToList();

    private void ApplyScannedRecords(IReadOnlyList<MingYiGkpLedgerRecord> records, bool silent)
    {
        var profile = SelectedProfile;
        if (profile is null) return;
        records = records.Where(IsRecordAssignedToCurrentProfile)
            .Where(MingYiRaidScanService.HasFinancialActivity)
            .ToList();
        foreach (var empty in PendingLedgerRecords.Where(item => item.IncomeGold <= 0 && item.ExpenseGold <= 0).ToList())
        {
            RemovePendingRecord(empty);
        }
        var manualMapNames = _mapNameStore.Load();
        foreach (var group in records.Where(item => item.MapId is not null && !_dungeonCatalog.TryGet(item.MapId.Value, out _)
                         && !manualMapNames.ContainsKey(item.MapId.Value)).GroupBy(item => item.MapId!.Value))
        {
            if (UnnamedDungeonMaps.All(item => item.MapId != group.Key))
            {
                UnnamedDungeonMaps.Add(new UnnamedDungeonMapViewModel(group.Key,
                    group.SelectMany(item => item.BossNames).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                    group.Select(item => item.CharacterName).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct().ToList()));
            }
        }
        foreach (var stale in PendingLedgerRecords.Where(item => FindRoleForPendingRecord(item) is null).ToList())
        {
            RemovePendingRecord(stale);
        }
        // 拍团尚未发工资时先显示 expense-only 的 chat-open 候选。最终摘要出现后，用正式工资
        // 原地替换这张卡，继续沿用同一 SourceId，避免一车同时留下“未结算”和“已结算”两条。
        records = records.Select(PromoteSettledChatRecord).ToList();
        var activeOpenSources = records
            .Where(item => item.SourceId.Contains(":chat-open:", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.SourceId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var obsolete in PendingLedgerRecords.Where(item =>
                     item.SourceId.Contains(":chat-open:", StringComparison.OrdinalIgnoreCase)
                     && !activeOpenSources.Contains(item.SourceId)).ToList())
        {
            RemovePendingRecord(obsolete);
        }
        var existing = PendingLedgerRecords.Select(item => item.SourceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ignored = _ledgerRepository.GetIgnoredSources(profile.Id);
        RejectedLedgerRecords.Clear();
        var added = 0;
        var repaired = 0;
        foreach (var record in records)
        {
            if (ignored.Contains(record.SourceId))
            {
                RejectedLedgerRecords.Add(CreatePendingRecord(record));
                continue;
            }
            var existingItem = PendingLedgerRecords.FirstOrDefault(item =>
                item.SourceId.Equals(record.SourceId, StringComparison.OrdinalIgnoreCase));
            if (existingItem is not null)
            {
                if (record.SourceId.Contains(":chat-open:", StringComparison.OrdinalIgnoreCase)
                    || record.SourceId.Contains(":chat-money:", StringComparison.OrdinalIgnoreCase))
                {
                    RefreshScannedPendingRecord(existingItem, record);
                    repaired++;
                }
                continue;
            }

            if (_ledgerRepository.ContainsSourceMarker(record.SourceId))
            {
                var oldItem = CreatePendingRecord(record);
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

                    var refreshed = ScannedLedgerSessionFactory.Create(
                        record with { CharacterName = oldRole.CharacterName, Server = oldRole.Server },
                        profileId,
                        oldRole.CharacterKey);
                    if (_structuredLedgerRepository.RepairScannedSession(refreshed))
                    {
                        repaired++;
                    }
                }
                continue;
            }

            AddPendingRecord(CreatePendingRecord(record));
            added++;
        }

        if (added > 0 || repaired > 0)
        {
            RefreshEntries();
            RefreshProfileCd();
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

    private void RefreshScannedPendingRecord(PendingLedgerRecordViewModel existing, MingYiGkpLedgerRecord freshRecord)
    {
        var raidName = string.Equals(existing.RaidName, existing.Record.RaidName, StringComparison.Ordinal)
            ? freshRecord.RaidName
            : existing.RaidName;
        var incomeGold = existing.IncomeGold == decimal.Truncate(existing.Record.IncomeGold)
            ? decimal.Truncate(freshRecord.IncomeGold)
            : existing.IncomeGold;
        var expenseGold = existing.ExpenseGold == decimal.Truncate(existing.Record.ExpenseGold)
            ? decimal.Truncate(freshRecord.ExpenseGold)
            : existing.ExpenseGold;
        var specialDrop = existing.SpecialDrop;
        var isSelected = existing.IsSelected;
        var isEditing = existing.IsEditing;

        RemovePendingRecord(existing);
        var refreshed = CreatePendingRecord(freshRecord);
        refreshed.RaidName = raidName;
        refreshed.IncomeGold = incomeGold;
        refreshed.ExpenseGold = expenseGold;
        refreshed.SpecialDrop = specialDrop;
        refreshed.IsSelected = isSelected;
        refreshed.IsEditing = isEditing;
        AddPendingRecord(refreshed);
    }

    private MingYiGkpLedgerRecord PromoteSettledChatRecord(MingYiGkpLedgerRecord record)
    {
        if (record.IncomeSource != "副本收入" || record.IncomeGold <= 0
            || record.SourceId.Contains(":chat-open:", StringComparison.OrdinalIgnoreCase))
        {
            return record;
        }

        var resolver = new DungeonNameResolver(_dungeonCatalog);
        var normalizedRaid = resolver.Resolve(record.RaidName) ?? record.RaidName;
        var open = PendingLedgerRecords.FirstOrDefault(item =>
            item.SourceId.Contains(":chat-open:", StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.Record.Account, record.Account, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.CharacterName, record.CharacterName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(resolver.Resolve(item.RaidName) ?? item.RaidName, normalizedRaid, StringComparison.OrdinalIgnoreCase)
            && record.RecordTime >= item.RecordTime
            && record.RecordTime <= item.RecordTime.AddHours(8));
        if (open is null)
        {
            return record;
        }

        var sourceId = open.SourceId;
        RemovePendingRecord(open);
        return record with { SourceId = sourceId };
    }

    private async Task RunAutomaticScanAsync()
    {
        if (IsLedgerEditorOpen()) return;
        if (!AutomaticScanEnabled || _automaticScanBusy || SelectedProfile is null)
        {
            return;
        }

        if (!_gameProcessGuard.IsGameRunning())
        {
            AutomaticScanStatus = "等待游戏运行。";
            return;
        }

        var roots = _scanner.FindGameRoots(GamePath);
        var profileId = SelectedProfile.Id;
        var revision = _profileScanRevision;
        var accountCharacters = Roles.Where(role => role.AssignedProfileId == profileId && !role.IsArchived)
            .GroupBy(role => role.Account, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => MingYiGkpLedgerReader.NormalizeAccount(group.Key),
                group => (IReadOnlyCollection<string>)group.Select(role => role.CharacterName).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                StringComparer.OrdinalIgnoreCase);
        if (roots.Count == 0 || accountCharacters.Count == 0) return;

        _automaticScanBusy = true;
        AutomaticScanStatus = "正在增量扫描…";
        await _scanGate.WaitAsync();
        try
        {
            if (revision != _profileScanRevision) return;
            var scan = await Task.Run(() =>
            {
                var activeAccounts = ResolveActiveAccounts(roots, accountCharacters);
                return (ActiveCount: activeAccounts.Count,
                    Records: activeAccounts.Count == 0 ? [] : ReadScannedRecords(roots, activeAccounts));
            });
            if (SelectedProfile?.Id == profileId && revision == _profileScanRevision && !IsLedgerEditorOpen())
            {
                if (scan.ActiveCount == 0)
                {
                    AutomaticScanStatus = "游戏运行中，等待当前 Profile 账号产生聊天或 JCL。";
                }
                else
                {
                    ApplyScannedRecords(scan.Records, silent: true);
                    AutomaticScanStatus = $"上次扫描 {DateTime.Now:HH:mm:ss} · 活跃账号 {scan.ActiveCount} · 候选 {PendingLedgerRecords.Count} 条";
                }
            }
        }
        catch (Exception ex)
        {
            AutomaticScanStatus = $"自动扫描失败：{ex.Message}";
        }
        finally
        {
            _scanGate.Release();
            _automaticScanBusy = false;
        }
    }

    private Dictionary<string, IReadOnlyCollection<string>> ResolveActiveAccounts(
        IReadOnlyList<string> roots,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> accountCharacters)
    {
        // The game may stop flushing chat as soon as the raid ends. Keep recently played accounts eligible
        // long enough for users who open the backup tool after leaving the instance or closing the game UI.
        var cutoff = DateTime.Now.Subtract(TimeSpan.FromHours(2));
        var aliases = roots.SelectMany(root => _dataSourceDiagnosticService.Inspect(root, accountCharacters.Keys.ToList()))
            .Where(item => (item.LatestChatWrite ?? DateTime.MinValue) >= cutoff
                || (item.LatestCombatLogWrite ?? DateTime.MinValue) >= cutoff)
            .SelectMany(item => item.Aliases ?? [item.Account])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(MingYiGkpLedgerReader.NormalizeAccount)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return accountCharacters.Where(pair => aliases.Contains(MingYiGkpLedgerReader.NormalizeAccount(pair.Key)))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsLedgerEditorOpen() => System.Windows.Application.Current?.Windows
        .OfType<LedgerFieldEditorDialog>().Any(window => window.IsVisible) == true;

    [RelayCommand]
    private void RefreshDataSourceStatus()
    {
        var roots = _scanner.FindGameRoots(GamePath);
        if (roots.Count == 0)
        {
            DataSourceStatuses.Clear();
            DataSourceSummary = "没有有效游戏路径，无法检查聊天与 JCL。";
            return;
        }

        RefreshDataSourceStatusCore(roots);
        StatusMessage = DataSourceSummary;
    }

    private void RefreshDataSourceStatusCore(IReadOnlyList<string> roots)
    {
        var accounts = Roles.Where(role => role.AssignedProfileId == SelectedProfile?.Id && !role.IsArchived)
            .Select(role => role.Account).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ApplyDataSourceStatuses(ReadDataSourceStatuses(roots, accounts));
    }

    private List<MingYiDataSourceStatus> ReadDataSourceStatuses(
        IReadOnlyList<string> roots, IReadOnlyCollection<string> accounts) =>
        roots.SelectMany(root => _dataSourceDiagnosticService.Inspect(root, accounts))
            .GroupBy(item => item.Account, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.LatestCombatLogWrite ?? item.LatestChatWrite).First())
            .OrderBy(item => item.Account).ToList();

    private void ApplyDataSourceStatuses(IReadOnlyList<MingYiDataSourceStatus> statuses)
    {
        DataSourceStatuses.Clear();
        foreach (var status in statuses) DataSourceStatuses.Add(new MingYiDataSourceStatusViewModel(status));
        var ready = statuses.Count(item => item.HasChat && item.HasCombatLog && item.CombatLogEnabled != false);
        var chatOnly = statuses.Count(item => item.HasChat && !item.HasCombatLog);
        DataSourceSummary = statuses.Count == 0
            ? "当前 Profile 没有匹配到茗伊账号数据目录。"
            : $"已检查 {statuses.Count} 个账号：完整扫描 {ready} 个，只有聊天 {chatOnly} 个。";
    }

    [RelayCommand]
    private void ConfirmPendingLedger(PendingLedgerRecordViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var role = FindRoleForPendingRecord(item);
        if (role is not null && item.HasCombatEvidence)
        {
            var conflicts = _ledgerRepository.GetLockouts(role.CharacterKey)
                .Where(lockout => string.Equals(lockout.RaidName, item.RaidName, StringComparison.OrdinalIgnoreCase)
                    && item.Record.BossNames.Contains(lockout.BossName, StringComparer.OrdinalIgnoreCase))
                .Select(lockout => lockout.BossName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (conflicts.Count > 0 && MessageBox.Show(
                    $"以下 Boss 已存在本 CD 记录：{string.Join("、", conflicts)}\n\n继续确认会保留同一份 CD，并导入本次账目。",
                    "Boss CD 冲突", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }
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
            RemovePendingRecord(item);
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

        var adjustedRecord = item.Record with
        {
            RaidName = item.RaidName,
            IncomeGold = item.IncomeGold,
            ExpenseGold = item.ExpenseGold,
            CharacterName = role.CharacterName,
            Server = role.Server
        };
        var structured = ScannedLedgerSessionFactory.Create(adjustedRecord, profileId, role.CharacterKey);
        if (!string.IsNullOrWhiteSpace(item.SpecialDrop))
        {
            structured = structured with
            {
                Drops = structured.Drops.Concat(
                [new StructuredLedgerDrop(0, LedgerDropCategory.Special, item.SpecialDrop.Trim(), 0, string.Empty, LedgerValueOrigin.User)]).ToList()
            };
        }
        _structuredLedgerRepository.SaveSession(structured);

        if (item.HasCombatEvidence)
        {
            foreach (var bossName in item.Record.BossNames.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                _ledgerRepository.MarkBossCleared(role.CharacterKey, item.RaidName, bossName, item.RecordTime);
            }
        }

        RemovePendingRecord(item);
        RefreshLockouts();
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
                RemovePendingRecord(item);
                item.IsSelected = false;
                RejectedLedgerRecords.Add(item);
            }
        });
        RefreshProfileCd();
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
        var structuredIds = sessions.Select(session => session.StructuredId).Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0 && structuredIds.Count == 0)
        {
            StatusMessage = "请先勾选要删除的已入账记录。";
            return;
        }

        ExecuteLedgerAction("删除已入账记录", () =>
        {
            if (SelectedProfile is null) return;
            structuredIds.AddRange(sessions
                .Where(item => !string.IsNullOrWhiteSpace(item.SourceId))
                .Select(item => _structuredLedgerRepository.GetSessionBySource(SelectedProfile.Id, item.SourceId)?.Id ?? 0)
                .Where(id => id > 0));
            _ledgerRepository.IgnoreSources(SelectedProfile.Id,
                sessions.Select(item => item.SourceId).Where(source => !string.IsNullOrWhiteSpace(source)));
            ids.AddRange(_structuredLedgerRepository.GetLinkedLegacyEntryIds(structuredIds));
            _ledgerRepository.DeleteEntries(ids.Distinct());
            _structuredLedgerRepository.DeleteSessions(SelectedProfile.Id, structuredIds.Distinct());
        });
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
            RemovePendingRecord(item);
            RejectedLedgerRecords.Add(item);
        });
        RefreshProfileCd();
        StatusMessage = $"已忽略记录：{item.RaidName}，可使用撤销恢复。";
    }

    [RelayCommand]
    private void RestoreRejectedLedger(PendingLedgerRecordViewModel? item)
    {
        if (item is null || SelectedProfile is null) return;
        ExecuteLedgerAction("恢复已拒绝记录", () =>
        {
            _ledgerRepository.RestoreIgnoredSources(SelectedProfile.Id, [item.SourceId]);
            RejectedLedgerRecords.Remove(item);
            if (FindRoleForPendingRecord(item) is not null) AddPendingRecord(item);
        });
        RefreshProfileCd();
        StatusMessage = $"已恢复待确认记录：{item.RaidName}。";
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
        _structuredLedgerRepository.GetSessions(profileId, limit: 100000).ToList(),
        _structuredLedgerRepository.GetTeamTags(profileId).ToList(),
        PendingLedgerRecords.Select(item => item.Clone()).ToList(),
        RejectedLedgerRecords.Select(item => item.Clone()).ToList(),
        _ledgerRepository.GetIgnoredSources(profileId).ToList());

    private void RestoreLedgerState(LedgerStateSnapshot state)
    {
        _ledgerRepository.ReplaceProfileEntries(state.ProfileId, state.Entries);
        _structuredLedgerRepository.ReplaceProfileSessions(state.ProfileId, state.StructuredSessions);
        _structuredLedgerRepository.ReplaceProfileTeamTags(state.ProfileId, state.TeamTags);
        _ledgerRepository.ReplaceIgnoredSources(state.ProfileId, state.IgnoredSources);
        ClearPendingRecords();
        foreach (var item in state.PendingRecords.Select(item => item.Clone()))
        {
            AddPendingRecord(item, persist: false);
        }
        _ledgerRepository.ReplacePendingCandidates(state.ProfileId,
            PendingLedgerRecords.Select(item => ToPendingCandidate(state.ProfileId, item)).ToList());
        RejectedLedgerRecords.Clear();
        foreach (var item in state.RejectedRecords.Select(item => item.Clone())) RejectedLedgerRecords.Add(item);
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
        IReadOnlyList<StructuredLedgerSession> StructuredSessions,
        IReadOnlyList<LedgerTeamTag> TeamTags,
        IReadOnlyList<PendingLedgerRecordViewModel> PendingRecords,
        IReadOnlyList<PendingLedgerRecordViewModel> RejectedRecords,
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
        _ = ScanGkpLedgerCoreAsync(silent: true);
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
                MingYiDungeonCdReader.MatchesCharacter(row, candidate.Account, candidate.CharacterName));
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
        return Roles.FirstOrDefault(role =>
            role.AssignedProfileId == SelectedProfile?.Id
            && !role.IsArchived
            && string.Equals(MingYiGkpLedgerReader.NormalizeAccount(role.Account), account, StringComparison.OrdinalIgnoreCase)
            && string.Equals(role.CharacterName, item.CharacterName, StringComparison.OrdinalIgnoreCase));
    }

    private PendingLedgerRecordViewModel CreatePendingRecord(MingYiGkpLedgerRecord record)
    {
        var account = MingYiGkpLedgerReader.NormalizeAccount(record.Account);
        var role = Roles.FirstOrDefault(item =>
            item.AssignedProfileId == SelectedProfile?.Id
            && !item.IsArchived
            && string.Equals(MingYiGkpLedgerReader.NormalizeAccount(item.Account), account, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.CharacterName, record.CharacterName, StringComparison.OrdinalIgnoreCase));
        return new PendingLedgerRecordViewModel(record, role?.Sect);
    }

    private void LoadPendingCandidates()
    {
        if (SelectedProfile is null) return;
        foreach (var draft in _ledgerRepository.GetPendingCandidates(SelectedProfile.Id))
        {
            if (!MingYiRaidScanService.HasFinancialActivity(draft.Record)
                || !IsRecordAssignedToCurrentProfile(draft.Record))
            {
                _ledgerRepository.DeletePendingCandidate(SelectedProfile.Id, draft.Record.SourceId);
                continue;
            }
            var item = CreatePendingRecord(draft.Record);
            item.RaidName = draft.RaidName;
            item.IncomeGold = decimal.Truncate(draft.IncomeGold);
            item.ExpenseGold = decimal.Truncate(draft.ExpenseGold);
            item.SpecialDrop = draft.SpecialDrop;
            AddPendingRecord(item, persist: false);
        }
    }

    private void AddPendingRecord(PendingLedgerRecordViewModel item, bool persist = true)
    {
        if (PendingLedgerRecords.Any(existing => existing.SourceId.Equals(item.SourceId, StringComparison.OrdinalIgnoreCase))) return;
        item.PropertyChanged -= PendingRecord_PropertyChanged;
        item.PropertyChanged += PendingRecord_PropertyChanged;
        PendingLedgerRecords.Add(item);
        if (persist && SelectedProfile is not null)
        {
            _ledgerRepository.UpsertPendingCandidate(ToPendingCandidate(SelectedProfile.Id, item));
        }
    }

    private void RemovePendingRecord(PendingLedgerRecordViewModel item)
    {
        item.PropertyChanged -= PendingRecord_PropertyChanged;
        PendingLedgerRecords.Remove(item);
        if (SelectedProfile is not null)
        {
            _ledgerRepository.DeletePendingCandidate(SelectedProfile.Id, item.SourceId);
        }
    }

    private void ClearPendingRecords()
    {
        foreach (var item in PendingLedgerRecords) item.PropertyChanged -= PendingRecord_PropertyChanged;
        PendingLedgerRecords.Clear();
    }

    private void PendingRecord_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not PendingLedgerRecordViewModel item || SelectedProfile is null
            || args.PropertyName is not (nameof(PendingLedgerRecordViewModel.RaidName)
                or nameof(PendingLedgerRecordViewModel.IncomeGold)
                or nameof(PendingLedgerRecordViewModel.ExpenseGold)
                or nameof(PendingLedgerRecordViewModel.SpecialDrop))) return;
        _ledgerRepository.UpsertPendingCandidate(ToPendingCandidate(SelectedProfile.Id, item));
    }

    private static PendingLedgerCandidateRecord ToPendingCandidate(long profileId, PendingLedgerRecordViewModel item) =>
        new(profileId, item.Record, item.RaidName, item.IncomeGold, item.ExpenseGold, item.SpecialDrop);

    private bool IsRecordAssignedToCurrentProfile(MingYiGkpLedgerRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.CharacterName)) return false;
        var account = MingYiGkpLedgerReader.NormalizeAccount(record.Account);
        return Roles.Any(role =>
            role.AssignedProfileId == SelectedProfile?.Id
            && !role.IsArchived
            && string.Equals(MingYiGkpLedgerReader.NormalizeAccount(role.Account), account, StringComparison.OrdinalIgnoreCase)
            && string.Equals(role.CharacterName, record.CharacterName, StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshEntries()
    {
        var selectedSessionIds = OverviewDays.SelectMany(day => day.Sessions)
            .Where(session => session.IsSelected).Select(session => session.StructuredId).ToHashSet();
        var records = _ledgerRepository.GetEntries(SelectedProfile?.Id, 5000)
            .Where(entry => entry.Date >= OverviewStartDate.Date && entry.Date < OverviewEndDate.Date.AddDays(1))
            .ToList();
        Entries.Clear();
        foreach (var entry in records)
        {
            Entries.Add(new LedgerEntryRowViewModel(entry));
        }

        var sessions = (SelectedProfile is null
                ? []
                : _structuredLedgerRepository.GetSessions(
                    SelectedProfile.Id,
                    OverviewStartDate.Date,
                    OverviewEndDate.Date.AddDays(1),
                    100000))
            .Select(session => new LedgerSessionViewModel(session))
            .OrderByDescending(session => session.Date)
            .ToList();
        // 角色名按门派染色：从名册按角色名查门派（认不出的保持不染色）。
        var sectByName = BuildSectByCharacterName();
        foreach (var session in sessions)
        {
            session.IsSelected = selectedSessionIds.Contains(session.StructuredId);
            session.CharacterSectBrush = NameBrushForSect(
                sectByName.GetValueOrDefault(session.CharacterName));
        }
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
        RefreshDetailedSessions();
        RefreshTeamTags();
        RefreshLockouts();
    }

    private void RefreshTeamTags()
    {
        TeamTags.Clear();
        if (SelectedProfile is null) return;
        foreach (var tag in _structuredLedgerRepository.GetTeamTags(SelectedProfile.Id))
            TeamTags.Add(new LedgerTeamTagViewModel(tag));
    }

    [RelayCommand]
    private void AddTeamTag()
    {
        if (SelectedProfile is null || string.IsNullOrWhiteSpace(NewTeamTagName))
        {
            StatusMessage = "请填写团牌名称。";
            return;
        }
        ExecuteLedgerAction("新增团牌", () => _structuredLedgerRepository.SaveTeamTag(new LedgerTeamTag(
            0, SelectedProfile.Id, NewTeamTagName, NewTeamTagLeader, NewTeamTagNote, default, default)));
        NewTeamTagName = string.Empty;
        NewTeamTagLeader = string.Empty;
        NewTeamTagNote = string.Empty;
        RefreshTeamTags();
        StatusMessage = "团牌已保存，可使用撤销恢复。";
    }

    [RelayCommand]
    private void SaveTeamTag(LedgerTeamTagViewModel? item)
    {
        if (item is null || SelectedProfile is null || string.IsNullOrWhiteSpace(item.Name)) return;
        ExecuteLedgerAction("修改团牌", () => _structuredLedgerRepository.SaveTeamTag(item.ToRecord()));
        RefreshTeamTags();
        StatusMessage = "团牌修改已保存，可使用撤销恢复。";
    }

    [RelayCommand]
    private void DeleteTeamTag(LedgerTeamTagViewModel? item)
    {
        if (item is null || SelectedProfile is null) return;
        ExecuteLedgerAction("删除团牌", () => _structuredLedgerRepository.DeleteTeamTags(SelectedProfile.Id, [item.Id]));
        RefreshTeamTags();
        StatusMessage = "团牌已删除，可使用撤销恢复。";
    }

    [RelayCommand]
    private void DeleteSelectedTeamTags()
    {
        if (SelectedProfile is null) return;
        var ids = TeamTags.Where(item => item.IsSelected).Select(item => item.Id).ToList();
        if (ids.Count == 0)
        {
            StatusMessage = "请先选择要删除的团牌。";
            return;
        }
        ExecuteLedgerAction("批量删除团牌", () => _structuredLedgerRepository.DeleteTeamTags(SelectedProfile.Id, ids));
        RefreshTeamTags();
        StatusMessage = $"已删除 {ids.Count} 条团牌，可使用撤销恢复。";
    }

    private void RefreshDetailedSessions()
    {
        var selectedIds = DetailedSessions.Where(item => item.IsSelected).Select(item => item.Id).ToHashSet();
        var expandedIds = DetailedSessions.Where(item => item.IsExpanded).Select(item => item.Id).ToHashSet();
        foreach (var item in DetailedSessions) item.PropertyChanged -= DetailedSelectionChanged;
        DetailedSessions.Clear();
        if (SelectedProfile is null)
        {
            NotifyDetailedSelection();
            return;
        }
        var sectByName = BuildSectByCharacterName();
        foreach (var session in _structuredLedgerRepository.GetSessions(SelectedProfile.Id, limit: 100000))
        {
            var item = new StructuredLedgerSessionViewModel(session)
            {
                CharacterSectBrush = NameBrushForSect(sectByName.GetValueOrDefault(session.CharacterName)),
                IsSelected = selectedIds.Contains(session.Id),
                IsExpanded = expandedIds.Contains(session.Id),
            };
            item.PropertyChanged += DetailedSelectionChanged;
            DetailedSessions.Add(item);
        }
        NotifyDetailedSelection();
        OnPropertyChanged(nameof(DetailedSessionCount));
        OnPropertyChanged(nameof(DetailedIncome));
        OnPropertyChanged(nameof(DetailedExpense));
        OnPropertyChanged(nameof(DetailedNet));
        RefreshAnalytics();
    }

    private void RefreshAnalytics()
    {
        if (SelectedProfile is null)
        {
            AnalyticsOverview = EmptyOverviewReport();
            MonthlyReport = EmptyMonthlyReport();
            return;
        }

        var sessions = _structuredLedgerRepository.GetSessions(SelectedProfile.Id);
        AnalyticsOverview = _analyticsService.BuildOverview(
            sessions,
            OverviewStartDate.Date,
            OverviewEndDate.Date.AddDays(1),
            SelectedReportMonth);
        MonthlyReport = _analyticsService.BuildMonthly(sessions, SelectedReportMonth.Year, SelectedReportMonth.Month);
        RebuildMonthlyCharts();
    }

    // 月报的两个紧凑图表：柱高/条宽在这里按最大值归一成像素，XAML 直接绑 double。
    public ObservableCollection<MonthlyTrendBarViewModel> MonthlyTrendBars { get; } = new();
    public ObservableCollection<MonthlyExpenseBarViewModel> MonthlyExpenseBars { get; } = new();

    private void RebuildMonthlyCharts()
    {
        MonthlyTrendBars.Clear();
        MonthlyExpenseBars.Clear();

        const double trendMaxPx = 120;
        var trend = MonthlyReport.SixMonthTrend;
        var maxAbs = trend.Count == 0 ? 0m : trend.Max(item => Math.Abs(item.Net));
        foreach (var day in trend)
        {
            var h = maxAbs <= 0 ? 2.0 : Math.Max(3.0, (double)(Math.Abs(day.Net) / maxAbs) * trendMaxPx);
            MonthlyTrendBars.Add(new MonthlyTrendBarViewModel($"{day.Date:yyyy-MM}", day.Net, h));
        }

        const double barTrackPx = 240;
        var cats = MonthlyReport.ExpenseCategories;
        var maxAmount = cats.Count == 0 ? 0m : cats.Max(item => item.Amount);
        foreach (var cat in cats)
        {
            var wpx = maxAmount <= 0 ? 2.0 : Math.Max(4.0, (double)(cat.Amount / maxAmount) * barTrackPx);
            MonthlyExpenseBars.Add(new MonthlyExpenseBarViewModel(
                LedgerAnalyticsService.CategoryLabel(cat.Category), cat.Amount, wpx));
        }
    }

    private static LedgerOverviewReport EmptyOverviewReport() => new(
        DateTime.Today, DateTime.Today.AddDays(1), 0, 0, 0, 0, 0, "暂无", [], [], [], [], []);

    private static MonthlyLedgerReport EmptyMonthlyReport() => new(
        DateTime.Today.Year, DateTime.Today.Month, 0, 0, 0, 0, 0, 0, 0, null,
        "暂无", "暂无", "暂无", "暂无", 0, 0, 0, 0, [], []);

    [RelayCommand]
    private void SaveDetailedSession(StructuredLedgerSessionViewModel? item)
    {
        if (item is null || SelectedProfile is null) return;
        ExecuteLedgerAction("保存正式账目", () => _structuredLedgerRepository.SaveSession(item.ToSession() with { IsManual = true }));
        RefreshDetailedSessions();
        StatusMessage = $"已保存：{item.CharacterName} / {item.RaidName}。";
    }

    public void EditDetailedSession(StructuredLedgerSessionViewModel item, LedgerEditField field)
    {
        if (SelectedProfile is null || item.ToSession().ProfileId != SelectedProfile.Id) return;
        var dialog = new LedgerFieldEditorDialog(item.ToSession(), field)
        {
            Owner = System.Windows.Application.Current.MainWindow
        };
        if (dialog.ShowDialog() == true && dialog.Result is not null)
            ApplyDetailedSessionEdit(dialog.Result);
    }

    public void ApplyDetailedSessionEdit(StructuredLedgerSession edited)
    {
        if (SelectedProfile is null || edited.ProfileId != SelectedProfile.Id
            || _structuredLedgerRepository.GetSession(edited.Id)?.ProfileId != SelectedProfile.Id) return;
        ExecuteLedgerAction("修改正式账目", () => _structuredLedgerRepository.SaveSession(edited with { IsManual = true }));
        RefreshEntries();
        StatusMessage = "已保存修改，可使用撤销恢复；自动扫描不会覆盖手动校正。";
    }

    [RelayCommand]
    private void DeleteDetailedSession(StructuredLedgerSessionViewModel? item)
    {
        if (item is null || SelectedProfile is null) return;
        DeleteDetailedSessions([item]);
    }

    [RelayCommand]
    private void DeleteSelectedDetailedSessions()
    {
        if (SelectedProfile is null) return;
        var selected = DetailedSessions.Where(item => item.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusMessage = "请先选择要删除的正式账目。";
            return;
        }
        DeleteDetailedSessions(selected);
    }

    private void DeleteDetailedSessions(IReadOnlyList<StructuredLedgerSessionViewModel> selected)
    {
        if (SelectedProfile is null) return;
        ExecuteLedgerAction("删除所选正式账目", () =>
        {
            _ledgerRepository.IgnoreSources(SelectedProfile.Id,
                selected.Select(item => item.SourceId).Where(source => !string.IsNullOrWhiteSpace(source)));
            _structuredLedgerRepository.DeleteSessions(SelectedProfile.Id, selected.Select(item => item.Id));
        });
        RefreshEntries();
        StatusMessage = $"已删除 {selected.Count} 场正式账目，可使用撤销恢复。";
    }

    [RelayCommand]
    private void SelectAllDetailedSessions() => SetDetailedSelection(true);

    [RelayCommand]
    private void ClearDetailedSelection() => SetDetailedSelection(false);

    private void SetDetailedSelection(bool selected)
    {
        _settingDetailedSelection = true;
        try
        {
            foreach (var item in DetailedSessions) item.IsSelected = selected;
        }
        finally
        {
            _settingDetailedSelection = false;
            NotifyDetailedSelection();
        }
    }

    private void DetailedSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_settingDetailedSelection && e.PropertyName == nameof(StructuredLedgerSessionViewModel.IsSelected))
            NotifyDetailedSelection();
    }

    private void NotifyDetailedSelection()
    {
        OnPropertyChanged(nameof(SelectedDetailedSessionCount));
        OnPropertyChanged(nameof(AllDetailedSessionsSelected));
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
    /// (<see cref="ProfileCdScope"/>)决定行(副本)：默认=当前版本清单（支持用户自定义）；
    /// 全部=有进度赛季+最新赛季的所有团队副本；只看打过的=只留有人进过的副本 + 只留有进度的角色列。
    /// </summary>
    private void RefreshProfileCd()
    {
        ProfileCdCharColumns.Clear();
        ProfileCdRaidRows.Clear();
        WeeklyCdRaidHeaders.Clear();
        WeeklyCdRoleRows.Clear();
        WeeklyCdCharColumns.Clear();
        WeeklyCdRaidRows.Clear();

        var profileId = SelectedProfile?.Id;
        if (profileId is null)
        {
            return;
        }

        var preferences = _bossCdPreferenceStore.Get(profileId.Value);
        var profileRoles = Roles.Where(role => role.AssignedProfileId == profileId && !role.IsArchived).ToList();
        var profileRoleKeys = profileRoles.Select(role => role.CharacterKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // charKey -> (raidLabel -> 已打 boss 名集合)
        var clearedByRole = _ledgerRepository.GetLockouts()
            .Where(lockout => profileRoleKeys.Contains(lockout.CharacterKey))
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

        var pendingByRole = PendingLedgerRecords.Where(item => item.HasCombatEvidence)
            .Select(item => (Item: item, Role: FindRoleForPendingRecord(item)))
            .Where(pair => pair.Role is not null)
            .GroupBy(pair => pair.Role!.CharacterKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key,
                group => group.GroupBy(pair => pair.Item.RaidName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(raid => raid.Key,
                        raid => raid.SelectMany(pair => pair.Item.Record.BossNames).ToHashSet(StringComparer.OrdinalIgnoreCase),
                        StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

        var raids = BuildProfileCdRaids(clearedByRole, preferences);

        // 列 = 角色。只看打过的视角只留在这些副本里有进度的角色。
        var columnRoles = (ProfileCdScope == ProfileCdScope.ClearedOnly
            ? profileRoles.Where(role => RoleHasProgressInRaids(role, raids, clearedByRole))
            : profileRoles)
            .OrderByDescending(role => Contains(preferences.PinnedRoleKeys, role.CharacterKey))
            .ThenBy(role => OrderIndex(preferences.RoleOrder, role.CharacterKey))
            .ThenBy(role => role.Account, StringComparer.OrdinalIgnoreCase)
            .ThenBy(role => role.CharacterName, StringComparer.CurrentCulture)
            .ToList();

        if (raids.Count == 0 || columnRoles.Count == 0)
        {
            return;
        }

        foreach (var role in columnRoles)
        {
            ProfileCdCharColumns.Add(new ProfileCdCharColumnViewModel(
                role.CharacterKey, role.Account, role.CharacterName, role.Server, role.Sect, ResolveSectBrush(role.Sect),
                Contains(preferences.FavoriteRoleKeys, role.CharacterKey),
                Contains(preferences.PinnedRoleKeys, role.CharacterKey)));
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
                    .Select(boss =>
                    {
                        var pending = pendingByRole.TryGetValue(role.CharacterKey, out var pendingRaids)
                            && pendingRaids.TryGetValue(raid.Label, out var pendingBosses)
                            && pendingBosses.Contains(boss);
                        return new ProfileCdDotViewModel(
                            boss,
                            cleared is not null && cleared.Contains(boss),
                            pending,
                            role.CharacterKey,
                            raid.Label,
                            $"{role.CharacterName}　{raid.Label}　{boss}　"
                            + (pending ? "待确认扫描证据；确认后写入 CD" : "Ctrl+点击 手动标记/取消"));
                    })
                    .ToList();
                var clearedCount = dots.Count(dot => dot.IsCleared);
                cells.Add(new ProfileCdCellViewModel(
                    dots, clearedCount, raid.Bosses.Count,
                    $"{role.CharacterName}　{raid.Label}　{clearedCount}/{raid.Bosses.Count}"));
            }

            ProfileCdRaidRows.Add(new ProfileCdRaidRowViewModel(raid.Label, cells,
                Contains(preferences.FavoriteRaidLabels, raid.Label),
                Contains(preferences.PinnedRaidLabels, raid.Label),
                Contains(preferences.HiddenRaidLabels, raid.Label)));
        }

        foreach (var raid in raids) WeeklyCdRaidHeaders.Add(raid.Label);
        foreach (var role in columnRoles)
        {
            var cells = raids.Select(raid =>
            {
                var cleared = CountKnownBossProgress(role.CharacterKey, raid, clearedByRole, pendingByRole);
                return new WeeklyCdCellViewModel(raid.Label, cleared, raid.Bosses.Count);
            }).ToList();
            WeeklyCdRoleRows.Add(new WeeklyCdRoleRowViewModel(role.CharacterName, role.Server, role.Sect,
                role.EquipmentScore, ResolveSectBrush(role.Sect), cells));
        }

        // 转置版：角色列 / 副本行（跟 Boss 详情同向）。
        foreach (var role in columnRoles)
        {
            WeeklyCdCharColumns.Add(new ProfileCdCharColumnViewModel(
                role.CharacterKey, role.Account, role.CharacterName, role.Server, role.Sect, ResolveSectBrush(role.Sect),
                Contains(preferences.FavoriteRoleKeys, role.CharacterKey),
                Contains(preferences.PinnedRoleKeys, role.CharacterKey)));
        }
        foreach (var raid in raids)
        {
            var cells = columnRoles.Select(role =>
            {
                var cleared = CountKnownBossProgress(role.CharacterKey, raid, clearedByRole, pendingByRole);
                return new WeeklyCdCellViewModel(raid.Label, cleared, raid.Bosses.Count);
            }).ToList();
            WeeklyCdRaidRows.Add(new WeeklyCdRaidStatusRowViewModel(raid.Label, cells,
                Contains(preferences.FavoriteRaidLabels, raid.Label),
                Contains(preferences.PinnedRaidLabels, raid.Label),
                Contains(preferences.HiddenRaidLabels, raid.Label)));
        }
    }

    private static int CountKnownBossProgress(
        string characterKey,
        DungeonRaidMode raid,
        IReadOnlyDictionary<string, Dictionary<string, HashSet<string>>> confirmedByRole,
        IReadOnlyDictionary<string, Dictionary<string, HashSet<string>>> pendingByRole)
    {
        HashSet<string>? confirmed = null;
        if (confirmedByRole.TryGetValue(characterKey, out var confirmedRaids))
        {
            confirmedRaids.TryGetValue(raid.Label, out confirmed);
        }

        HashSet<string>? pending = null;
        if (pendingByRole.TryGetValue(characterKey, out var pendingRaids))
        {
            pendingRaids.TryGetValue(raid.Label, out pending);
        }

        return raid.Bosses.Count(boss =>
            confirmed?.Contains(boss) == true || pending?.Contains(boss) == true);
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
        Dictionary<string, Dictionary<string, HashSet<string>>> clearedByRole,
        BossCdProfilePreferences preferences)
    {
        List<DungeonRaidMode> result;
        if (ProfileCdScope == ProfileCdScope.Default)
        {
            var labels = GetDefaultRaidLabels(preferences, clearedByRole);
            result = labels
                .Select(label => _dungeonCatalog.FindTeamRaid(label))
                .Where(raid => raid is not null)
                .Select(raid => raid!)
                .ToList();
            return SortRaids(result, preferences);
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
            result = _dungeonCatalog.Seasons
                .SelectMany(season => season.TeamRaids)
                .Where(raid => progressedLabels.Contains(raid.Label))
                .Where(raid => !Contains(preferences.HiddenRaidLabels, raid.Label))
                .ToList();
            return SortRaids(result, preferences);
        }

        // 全部：所有赛季/资料片的团队副本全列出来（越新的赛季排越前），包括没进度的老赛季。
        result = _dungeonCatalog.Seasons.SelectMany(season => season.TeamRaids).ToList();
        return SortRaids(result, preferences);
    }

    public void ReorderProfileCdRole(ProfileCdCharColumnViewModel dragged, ProfileCdCharColumnViewModel target)
    {
        if (SelectedProfile is null || string.Equals(dragged.CharacterKey, target.CharacterKey, StringComparison.OrdinalIgnoreCase)) return;
        var preferences = _bossCdPreferenceStore.Get(SelectedProfile.Id);
        BossCdOrdering.MoveToTargetPosition(preferences.RoleOrder, ProfileCdCharColumns.Select(item => item.CharacterKey),
            dragged.CharacterKey, target.CharacterKey);
        SaveBossCdPreferences(preferences);
    }

    public void ReorderProfileCdRaid(IProfileCdRaidItem dragged, IProfileCdRaidItem target)
    {
        if (SelectedProfile is null || string.Equals(dragged.FullName, target.FullName, StringComparison.OrdinalIgnoreCase)) return;
        var preferences = _bossCdPreferenceStore.Get(SelectedProfile.Id);
        BossCdOrdering.MoveToTargetPosition(preferences.RaidOrder, ProfileCdRaidRows.Select(item => item.FullName),
            dragged.FullName, target.FullName);
        SaveBossCdPreferences(preferences);
    }

    public void ToggleFavoriteProfileCdRole(ProfileCdCharColumnViewModel role) =>
        UpdateRolePreference(role.CharacterKey, preferences => Toggle(preferences.FavoriteRoleKeys, role.CharacterKey));

    public void TogglePinnedProfileCdRole(ProfileCdCharColumnViewModel role) =>
        UpdateRolePreference(role.CharacterKey, preferences => Toggle(preferences.PinnedRoleKeys, role.CharacterKey));

    public void ArchiveProfileCdRole(ProfileCdCharColumnViewModel role)
    {
        _profileStore.SetRoleArchived(role.CharacterKey, true);
        StatusMessage = $"已归档：{role.CharacterName}。可在账号归属页恢复。";
        RefreshRoles();
        RefreshEntries();
    }

    public void ToggleFavoriteProfileCdRaid(IProfileCdRaidItem raid) =>
        UpdateRaidPreference(preferences => Toggle(preferences.FavoriteRaidLabels, raid.FullName));

    public void TogglePinnedProfileCdRaid(IProfileCdRaidItem raid) =>
        UpdateRaidPreference(preferences => Toggle(preferences.PinnedRaidLabels, raid.FullName));

    public void ToggleHiddenProfileCdRaid(IProfileCdRaidItem raid) =>
        UpdateRaidPreference(preferences => Toggle(preferences.HiddenRaidLabels, raid.FullName));

    private void UpdateRolePreference(string characterKey, Action<BossCdProfilePreferences> update)
    {
        if (SelectedProfile is null) return;
        var preferences = _bossCdPreferenceStore.Get(SelectedProfile.Id);
        update(preferences);
        SaveBossCdPreferences(preferences);
    }

    private void UpdateRaidPreference(Action<BossCdProfilePreferences> update)
    {
        if (SelectedProfile is null) return;
        var preferences = _bossCdPreferenceStore.Get(SelectedProfile.Id);
        update(preferences);
        SaveBossCdPreferences(preferences);
    }

    private void SaveBossCdPreferences(BossCdProfilePreferences preferences)
    {
        if (SelectedProfile is null) return;
        try
        {
            _bossCdPreferenceStore.Save(SelectedProfile.Id, preferences);
            RefreshProfileCd();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Boss CD 排序保存失败：{ex.Message}";
        }
    }

    private static List<DungeonRaidMode> SortRaids(IEnumerable<DungeonRaidMode> raids, BossCdProfilePreferences preferences) => raids
        .OrderByDescending(raid => Contains(preferences.PinnedRaidLabels, raid.Label))
        .ThenBy(raid => OrderIndex(preferences.RaidOrder, raid.Label))
        .ToList();

    private static IReadOnlyList<string> GetDefaultRaidLabels(
        BossCdProfilePreferences preferences,
        Dictionary<string, Dictionary<string, HashSet<string>>> clearedByRole)
    {
        // Legacy allowlists must not suppress newly discovered progress in this profile's active CD.
        var labels = DungeonCatalog.DefaultViewLabels.Concat(clearedByRole.Values
            .SelectMany(raids => raids.Where(raid => raid.Value.Count > 0).Select(raid => raid.Key)));
        return labels.Where(label => !Contains(preferences.HiddenRaidLabels, label))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool Contains(IEnumerable<string> values, string value) =>
        values.Contains(value, StringComparer.OrdinalIgnoreCase);

    private static int OrderIndex(IReadOnlyList<string> values, string value)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (string.Equals(values[index], value, StringComparison.OrdinalIgnoreCase)) return index;
        }
        return int.MaxValue;
    }

    private static void Toggle(List<string> values, string value)
    {
        var index = values.FindIndex(item => string.Equals(item, value, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) values.RemoveAt(index); else values.Add(value);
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
