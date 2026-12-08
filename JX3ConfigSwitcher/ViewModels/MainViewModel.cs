using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;
using JX3ConfigSwitcher.Views;
using MessageBox = JX3ConfigSwitcher.Views.AppDialog;

namespace JX3ConfigSwitcher.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly PortablePaths _paths;
    private readonly SettingsService _settingsService;
    private readonly ProfileRepository _repository;
    private readonly GameScanner _scanner;
    private readonly ConfigClassifier _classifier;
    private readonly BackupService _backupService;
    private readonly SyncService _syncService;
    private readonly IBackupProfileHostApi _profileHostApi;
    private readonly List<CharacterConfig> _allCharacters = new();
    private readonly List<HostRoleViewModel> _selectedHostRoles = new();
    private bool _isRefreshingHostRoleAdmin;

    public MainViewModel(
        PortablePaths paths,
        SettingsService settingsService,
        ProfileRepository repository,
        GameScanner scanner,
        ConfigClassifier classifier,
        BackupService backupService,
        SyncService syncService,
        ScreenshotManagerViewModel screenshotManager,
        MacroPresetManagerViewModel macroPresetManager,
        IBackupProfileHostApi? profileHostApi = null)
    {
        _paths = paths;
        _settingsService = settingsService;
        _repository = repository;
        _scanner = scanner;
        _classifier = classifier;
        _backupService = backupService;
        _syncService = syncService;
        ScreenshotManager = screenshotManager;
        MacroPresetManager = macroPresetManager;
        _profileHostApi = profileHostApi ?? new DialogBackupProfileHostApi();
        SelectedSaveKind = SaveKind.CharacterSpecific;
        SelectedSectOption = SectCatalog.Default;
        ResetModuleChoices();
    }

    public ObservableCollection<ProfileRecord> Profiles { get; } = new();
    public ObservableCollection<SlotViewModel> Slots { get; } = new();
    public ObservableCollection<CharacterConfig> Characters { get; } = new();
    public ObservableCollection<BackupVersionRecord> RecentBackups { get; } = new();
    public ObservableCollection<OperationLogRecord> Logs { get; } = new();
    public ObservableCollection<ModuleChoiceViewModel> ModuleChoices { get; } = new();
    public ObservableCollection<SlotViewModel> CoverSourceSlots { get; } = new();
    public ObservableCollection<SlotViewModel> FavoriteSlots { get; } = new();

    /// <summary>「未分类回滚」：当前 profile 下所有备份版本（不含自动快照）的扁平列表，每个都能直接拖到任意角色上覆盖。</summary>
    public ObservableCollection<BackupLibraryItemViewModel> UncategorizedBackups { get; } = new();
    public ObservableCollection<SectDashboardCardViewModel> SectDashboardCards { get; } = new();
    public ObservableCollection<AccountDashboardCardViewModel> AccountDashboardCards { get; } = new();
    public ObservableCollection<ServerDashboardCardViewModel> ServerDashboardCards { get; } = new();
    public ObservableCollection<CharacterDashboardCardViewModel> DashboardCharacters { get; } = new();
    public ObservableCollection<SlotViewModel> SelectedSectPresetSlots { get; } = new();
    public ObservableCollection<BackupVersionRecord> RollbackBackups { get; } = new();
    public ObservableCollection<BackupVersionRecord> SectRollbackBackups { get; } = new();
    public ObservableCollection<HostAccountViewModel> HostAccounts { get; } = new();
    public ObservableCollection<HostRoleViewModel> HostRoles { get; } = new();
    public ObservableCollection<string> HostProfileNames { get; } = new();
    public ObservableCollection<string> ScanRoots { get; } = new();
    public ObservableCollection<string> SyncConflicts { get; } = new();

    public ScreenshotManagerViewModel ScreenshotManager { get; }
    public MacroPresetManagerViewModel MacroPresetManager { get; }
    public int SelectedHostRoleCount => _selectedHostRoles.Count;
    public string SelectedHostRoleSummary => _selectedHostRoles.Count == 0 ? "未选择角色" : $"已选择 {_selectedHostRoles.Count} 个角色";

    [ObservableProperty]
    private ProfileRecord? selectedProfile;

    [ObservableProperty]
    private SlotViewModel? selectedSlot;

    [ObservableProperty]
    private CharacterConfig? selectedCharacter;

    [ObservableProperty]
    private CharacterConfig? crossSourceCharacter;

    [ObservableProperty]
    private BackupVersionRecord? selectedBackup;

    [ObservableProperty]
    private BackupVersionRecord? selectedRollbackBackup;

    [ObservableProperty]
    private BackupVersionRecord? selectedSectRollbackBackup;

    [ObservableProperty]
    private SaveKind selectedSaveKind;

    [ObservableProperty]
    private string gamePath = string.Empty;

    public bool HasValidGamePath => _scanner.IsValidGameRoot(GamePath);
    public Visibility ScanRootsVisibility => HasValidGamePath ? Visibility.Collapsed : Visibility.Visible;

    [ObservableProperty]
    private string syncFolder = string.Empty;

    [ObservableProperty]
    private string slotNameDraft = string.Empty;

    [ObservableProperty]
    private string sectTagDraft = string.Empty;

    [ObservableProperty]
    private SectOption? selectedSectOption;

    [ObservableProperty]
    private string noteDraft = string.Empty;

    [ObservableProperty]
    private string statusMessage = "准备就绪。";

    [ObservableProperty]
    private string riskSummary = "选择备份包和目标角色后会显示恢复风险。";

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string totalDataStatus = "可导出全部本地数据，或从 .jx3backup 数据包恢复。";

    [RelayCommand]
    private async Task ExportTotalDataAsync()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "剑3备份器总数据 (*.jx3backup)|*.jx3backup",
            FileName = $"JX3Backup-{DateTime.Today:yyyy-MM-dd}.jx3backup",
            AddExtension = true,
            DefaultExt = "jx3backup"
        };
        if (dialog.ShowDialog() != DialogResult.OK) return;

        IsBusy = true;
        TotalDataStatus = "正在收集并校验本地数据…";
        try
        {
            var manifest = await Task.Run(() => new TotalDataBackupService(_paths).Export(dialog.FileName));
            TotalDataStatus = $"导出成功：{manifest.Files.Count} 个文件 · {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            TotalDataStatus = $"导出失败：{ex.Message}";
            MessageBox.Show(ex.Message, "总数据导出失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportTotalDataAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "剑3备份器总数据 (*.jx3backup)|*.jx3backup|所有文件 (*.*)|*.*",
            Multiselect = false
        };
        if (dialog.ShowDialog() != DialogResult.OK) return;

        IsBusy = true;
        TotalDataStatus = "正在检查 manifest 与 SHA-256…";
        try
        {
            var service = new TotalDataBackupService(_paths);
            var inspection = await Task.Run(() => service.Inspect(dialog.FileName));
            if (!inspection.IsValid || inspection.Manifest is null)
                throw new InvalidDataException(string.Join(Environment.NewLine, inspection.Errors));

            var manifest = inspection.Manifest;
            var confirm = MessageBox.Show(
                $"数据包校验通过，共 {manifest.Files.Count} 个文件。\n\n导入会在下次启动时替换本机数据，当前数据会保留为回滚目录。继续？",
                "确认导入总数据", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                TotalDataStatus = "已取消导入，现有数据未改动。";
                return;
            }

            await Task.Run(() => service.StageImport(dialog.FileName));
            TotalDataStatus = "导入包已准备完成，应用即将重启并替换数据。";
            MessageBox.Show("校验和暂存已完成。请重新打开应用以应用导入的数据。", "导入已准备", MessageBoxButton.OK, MessageBoxImage.Information);
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            TotalDataStatus = $"导入失败：{ex.Message}";
            MessageBox.Show(ex.Message, "总数据导入失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [ObservableProperty]
    private bool showCurrentProfileOnly;

    [ObservableProperty]
    private bool showArchivedCharacters;

    [ObservableProperty]
    private bool showArchivedHostRoles;

    [ObservableProperty]
    private HostAccountViewModel? selectedHostAccount;

    [ObservableProperty]
    private HostRoleViewModel? selectedHostRole;

    [ObservableProperty]
    private string? selectedHostProfileName;

    [ObservableProperty]
    private SectDashboardCardViewModel? selectedSectDashboardCard;

    [ObservableProperty]
    private AccountDashboardCardViewModel? selectedAccountDashboardCard;

    [ObservableProperty]
    private ServerDashboardCardViewModel? selectedServerDashboardCard;

    [ObservableProperty]
    private SectDashboardCardViewModel? selectedRightSectDashboardCard;

    [ObservableProperty]
    private DashboardBrowserMode dashboardBrowserMode = DashboardBrowserMode.Account;

    [ObservableProperty]
    private DashboardBrowserStage dashboardBrowserStage = DashboardBrowserStage.Accounts;

    [ObservableProperty]
    private string dashboardScopeTitle = "全部角色";

    [ObservableProperty]
    private string dashboardScopeHint = "左侧按门派管理预设；右侧按账号、区服定位角色。";

    public Visibility AccountCardsVisibility => DashboardBrowserMode == DashboardBrowserMode.Account && DashboardBrowserStage == DashboardBrowserStage.Accounts
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility ServerCardsVisibility => DashboardBrowserMode == DashboardBrowserMode.Account && DashboardBrowserStage == DashboardBrowserStage.Servers
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility RightSectCardsVisibility => DashboardBrowserMode == DashboardBrowserMode.Sect && DashboardBrowserStage == DashboardBrowserStage.Sects
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility DashboardCharactersVisibility => DashboardBrowserStage == DashboardBrowserStage.Characters
        ? Visibility.Visible
        : Visibility.Collapsed;

    // "账号列表 / 门派列表"切换按钮的选中态：只有当前视角对应的那个高亮成强调色，另一个走灰底
    // 次级样式（对齐 IMPLEMENTATION_SPEC.md §3.2；之前两个都常亮橙色，看不出当前在哪个视角）。
    public bool IsAccountBrowseActive => DashboardBrowserMode == DashboardBrowserMode.Account;
    public bool IsSectBrowseActive => DashboardBrowserMode == DashboardBrowserMode.Sect;

    public Visibility DashboardBackVisibility => DashboardBrowserStage is DashboardBrowserStage.Servers or DashboardBrowserStage.Characters
        ? Visibility.Visible
        : Visibility.Collapsed;

    public string DashboardBrowserTitle => DashboardBrowserMode == DashboardBrowserMode.Sect
        ? DashboardBrowserStage == DashboardBrowserStage.Characters ? DashboardScopeTitle : "门派列表"
        : DashboardBrowserStage switch
        {
            DashboardBrowserStage.Servers => SelectedAccountDashboardCard?.Account ?? "选择区服",
            DashboardBrowserStage.Characters => DashboardScopeTitle,
            _ => "账号列表"
        };

    public string DashboardBrowserHint => DashboardBrowserMode == DashboardBrowserMode.Sect
        ? DashboardBrowserStage == DashboardBrowserStage.Characters
            ? DashboardScopeHint
            : "点击门派后显示该门派所有角色；也可以把角色拖到左侧预设，或把预设拖回角色。"
        : DashboardBrowserStage switch
        {
            DashboardBrowserStage.Servers => "点击区服后显示该区服角色。",
            DashboardBrowserStage.Characters => DashboardScopeHint,
            _ => "点击账号进入区服，再点击区服进入角色。"
        };

    public string DataDirectory => _paths.DataDirectory;

    public double WindowWidth => _settingsService.Settings.WindowWidth;

    public double WindowHeight => _settingsService.Settings.WindowHeight;

    public (bool Enabled, int IntervalSeconds) GetLedgerScanPreferences() =>
        (_settingsService.Settings.LedgerAutomaticScanEnabled,
            Math.Clamp(_settingsService.Settings.LedgerAutomaticScanIntervalSeconds, 15, 300));

    public void SaveLedgerScanPreferences(bool enabled, int intervalSeconds)
    {
        _settingsService.Settings.LedgerAutomaticScanEnabled = enabled;
        _settingsService.Settings.LedgerAutomaticScanIntervalSeconds = Math.Clamp(intervalSeconds, 15, 300);
        _settingsService.Save();
    }

    public IReadOnlyList<SaveKind> SaveKinds { get; } = new[] { SaveKind.CharacterSpecific };

    public IReadOnlyList<SectOption> SectOptions => SectCatalog.All;

    public void Initialize()
    {
        GamePath = _settingsService.Settings.GamePath ?? string.Empty;
        SyncFolder = _settingsService.Settings.SyncFolder ?? string.Empty;
        LoadProfiles();
        BuildSlotGrid();
        RefreshRecentBackups();
        RefreshLogs();
        ScanGamePaths();
        RefreshHostRoleAdmin();
        ScreenshotManager.Initialize(GamePath);
    }

    partial void OnGamePathChanged(string value)
    {
        OnPropertyChanged(nameof(HasValidGamePath));
        OnPropertyChanged(nameof(ScanRootsVisibility));
    }

    public void SaveAndDispose(double? windowWidth = null, double? windowHeight = null)
    {
        if (windowWidth is > 0)
        {
            _settingsService.Settings.WindowWidth = windowWidth.Value;
        }

        if (windowHeight is > 0)
        {
            _settingsService.Settings.WindowHeight = windowHeight.Value;
        }

        _settingsService.Save();
    }

    partial void OnSelectedProfileChanged(ProfileRecord? value)
    {
        _settingsService.Settings.CurrentProfileId = value?.Id;
        _settingsService.Save();
        ApplyCharacterFilter();
        BuildSlotGrid();
        RefreshRecentBackups();
        RefreshUncategorizedBackups();
        RefreshHostRoleAdmin();
    }

    partial void OnShowCurrentProfileOnlyChanged(bool value)
    {
        ApplyCharacterFilter();
    }

    partial void OnShowArchivedCharactersChanged(bool value)
    {
        ApplyCharacterFilter();
    }

    partial void OnShowArchivedHostRolesChanged(bool value)
    {
        RefreshHostRoleAdmin();
    }

    partial void OnSelectedHostAccountChanged(HostAccountViewModel? value)
    {
        if (value is not null)
        {
            SelectedHostProfileName = value.ProfileName == "未分配" ? null : value.ProfileName;
        }

        if (!_isRefreshingHostRoleAdmin)
        {
            RefreshHostRoleAdmin();
        }
    }

    partial void OnSelectedSectDashboardCardChanged(SectDashboardCardViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        RebuildSelectedSectPresetSlots(value.Family.Name);
    }

    partial void OnSelectedAccountDashboardCardChanged(AccountDashboardCardViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        DashboardBrowserMode = DashboardBrowserMode.Account;
        DashboardBrowserStage = DashboardBrowserStage.Servers;
        SelectedServerDashboardCard = null;
        RebuildServerCards(value.Account);
        DashboardCharacters.Clear();
        NotifyDashboardBrowserChanged();
    }

    partial void OnSelectedServerDashboardCardChanged(ServerDashboardCardViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        DashboardBrowserMode = DashboardBrowserMode.Account;
        DashboardBrowserStage = DashboardBrowserStage.Characters;
        RebuildDashboardCharactersForServer(value.Account, value.Server);
        NotifyDashboardBrowserChanged();
    }

    partial void OnSelectedRightSectDashboardCardChanged(SectDashboardCardViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        DashboardBrowserMode = DashboardBrowserMode.Sect;
        DashboardBrowserStage = DashboardBrowserStage.Characters;
        SelectedSectDashboardCard = value;
        RebuildDashboardCharactersForSect(value);
        RebuildSelectedSectPresetSlots(value.Family.Name);
        NotifyDashboardBrowserChanged();
    }

    partial void OnDashboardBrowserModeChanged(DashboardBrowserMode value)
    {
        NotifyDashboardBrowserChanged();
    }

    partial void OnDashboardBrowserStageChanged(DashboardBrowserStage value)
    {
        NotifyDashboardBrowserChanged();
    }

    partial void OnSelectedSlotChanged(SlotViewModel? value)
    {
        if (value is null)
        {
            RefreshSectRollbackBackups();
            return;
        }

        SlotNameDraft = value.HasData ? value.Name : $"保存档 {value.Number:00}";
        SelectedSaveKind = SaveKind.CharacterSpecific;
        SectTagDraft = value.SectTag ?? string.Empty;
        SelectedSectOption = SectCatalog.Find(value.SectTag)
            ?? SectCatalog.FindByColor(value.SectColor)
            ?? SectCatalog.Default;
        if (!value.HasData)
        {
            ApplyCharacterSect(SelectedCharacter);
        }

        RefreshSectRollbackBackups();
    }

    partial void OnSelectedCharacterChanged(CharacterConfig? value)
    {
        if (SelectedSlot is null || !SelectedSlot.HasData)
        {
            ApplyCharacterSect(value);
        }

        RefreshRecentBackups();
        RefreshCoverSources();
        // 不再重建「覆盖模块」勾选：用户在这里的选择要跨角色/档位/备份切换保持不变，
        // 否则拖拽覆盖时切换目标角色会让勾选随最近备份的门派匹配情况随机重置。只刷新风险摘要。
        UpdateRiskSummary();
    }

    partial void OnSelectedSectOptionChanged(SectOption? value)
    {
        if (value is not null)
        {
            SectTagDraft = value.Tag;
        }
    }

    partial void OnCrossSourceCharacterChanged(CharacterConfig? value)
    {
        UpdateRiskSummary();
    }

    partial void OnSelectedSaveKindChanged(SaveKind value)
    {
        UpdateRiskSummary();
    }

    partial void OnSelectedBackupChanged(BackupVersionRecord? value)
    {
        UpdateRiskSummary();
    }

    [RelayCommand]
    private void ShowAccountDashboard()
    {
        DashboardBrowserMode = DashboardBrowserMode.Account;
        DashboardBrowserStage = DashboardBrowserStage.Accounts;
        SelectedAccountDashboardCard = null;
        SelectedServerDashboardCard = null;
        DashboardCharacters.Clear();
        RebuildServerCards(null);
        NotifyDashboardBrowserChanged();
    }

    [RelayCommand]
    private void ShowSectDashboard()
    {
        DashboardBrowserMode = DashboardBrowserMode.Sect;
        DashboardBrowserStage = DashboardBrowserStage.Sects;
        SelectedRightSectDashboardCard = null;
        DashboardCharacters.Clear();
        NotifyDashboardBrowserChanged();
    }

    [RelayCommand]
    private void BackDashboard()
    {
        if (DashboardBrowserMode == DashboardBrowserMode.Account)
        {
            if (DashboardBrowserStage == DashboardBrowserStage.Characters)
            {
                DashboardBrowserStage = DashboardBrowserStage.Servers;
                SelectedServerDashboardCard = null;
                DashboardCharacters.Clear();
                NotifyDashboardBrowserChanged();
                return;
            }

            if (DashboardBrowserStage == DashboardBrowserStage.Servers)
            {
                ShowAccountDashboard();
                return;
            }
        }

        if (DashboardBrowserMode == DashboardBrowserMode.Sect && DashboardBrowserStage == DashboardBrowserStage.Characters)
        {
            DashboardBrowserStage = DashboardBrowserStage.Sects;
            SelectedRightSectDashboardCard = null;
            DashboardCharacters.Clear();
            NotifyDashboardBrowserChanged();
        }
    }

    [RelayCommand]
    private void CreateProfile()
    {
        var name = _profileHostApi.RequestCreateProfileName(Profiles.ToList());
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var profile = _repository.CreateProfile(name);
            Profiles.Add(profile);
            SelectedProfile = profile;
            _profileHostApi.OnProfileCreated(profile);
            StatusMessage = $"已创建 profile：{profile.Name}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "创建失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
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

        var normalized = _scanner.NormalizeGameRoot(dialog.SelectedPath);
        if (normalized is null)
        {
            MessageBox.Show("所选目录不是有效的剑网3根目录；必须同时包含 bin\\zhcn_hd 和 userdata。", "路径无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        GamePath = normalized;
        _settingsService.Settings.GamePath = GamePath;
        _settingsService.Save();
        ScanCharacters();
        ScreenshotManager.UpdateGamePath(GamePath);
    }

    [RelayCommand]
    private void ChooseSyncFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择 OneDrive/Google Drive 本地同步文件夹",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(SyncFolder) ? SyncFolder : string.Empty
        };
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        SyncFolder = dialog.SelectedPath;
        _settingsService.Settings.SyncFolder = SyncFolder;
        _settingsService.Save();
        RefreshSyncConflicts();
    }

    [RelayCommand]
    private void ScanGamePaths()
    {
        ScanRoots.Clear();
        if (_scanner.NormalizeGameRoot(GamePath) is { } currentRoot)
        {
            GamePath = currentRoot;
            _settingsService.Settings.GamePath = currentRoot;
            _settingsService.Save();
            ScanCharacters();
            ScreenshotManager.UpdateGamePath(GamePath);
            return;
        }

        foreach (var root in _scanner.FindGameRoots(GamePath))
        {
            ScanRoots.Add(root);
        }

        ScanCharacters();
        ScreenshotManager.UpdateGamePath(GamePath);
    }

    /// <summary>设置页"清理恢复残留"：把所有已扫描角色目录里恢复过程留下的 .bak/.tmp 副本移到回收站。</summary>
    [RelayCommand]
    private void CleanRestoreDebris()
    {
        if (_allCharacters.Count == 0)
        {
            MessageBox.Show("还没有扫描到角色。请先在设置里确认游戏路径。", "无法清理", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            $"将扫描 {_allCharacters.Count} 个角色目录，把备份器恢复时留下的 .bak / .tmp 残留副本移到系统回收站（可还原）。\n\n游戏本体文件不受影响。继续？",
            "清理恢复残留",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var cleaned = _allCharacters.Sum(character => _backupService.CleanRestoreDebris(character.CharacterPath));
        _repository.AddLog("Info", $"清理恢复残留：共移除 {cleaned} 个 .bak/.tmp 文件（已入回收站）。");
        StatusMessage = $"清理完成：{cleaned} 个残留文件已移到回收站。";
        RefreshLogs();
    }

    /// <summary>设置页里点"自动搜索到的目录"某一项的"使用"：把它设为游戏路径并重新读取角色。</summary>
    [RelayCommand]
    private void UseScanRoot(string? root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        var normalized = _scanner.NormalizeGameRoot(root);
        if (normalized is null)
        {
            MessageBox.Show("该目录缺少 bin\\zhcn_hd 或 userdata，不能作为游戏路径。", "路径无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        GamePath = normalized;
        ScanRoots.Clear();
        _settingsService.Settings.GamePath = root;
        _settingsService.Save();
        ScanCharacters();
        ScreenshotManager.UpdateGamePath(GamePath);
    }

    [RelayCommand]
    private void ScanCharacters()
    {
        _allCharacters.Clear();
        if (string.IsNullOrWhiteSpace(GamePath))
        {
            Characters.Clear();
            StatusMessage = "未设置游戏路径。";
            return;
        }

        foreach (var character in _scanner.ScanCharacters(GamePath))
        {
            _allCharacters.Add(character);
        }

        _profileHostApi.UpsertScannedCharacters(_allCharacters);
        RefreshHostRoleAdmin();
        ApplyCharacterFilter();
        CrossSourceCharacter = null;
        StatusMessage = $"扫描完成：{Characters.Count} 个角色。";
    }

    private void ApplyCharacterFilter()
    {
        var selectedKey = SelectedCharacter?.Key;
        Characters.Clear();

        IEnumerable<CharacterConfig> source = _allCharacters;
        if (!ShowArchivedCharacters)
        {
            var archived = _profileHostApi.GetArchivedCharacterKeys();
            source = source.Where(character => !archived.Contains(character.Key));
        }

        if (ShowCurrentProfileOnly && SelectedProfile is not null)
        {
            var owned = _profileHostApi.GetOwnedCharacterKeys(SelectedProfile.Name);
            source = source.Where(character => owned.Contains(character.Key));
        }

        foreach (var character in source)
        {
            Characters.Add(character);
        }

        SelectedCharacter = Characters.FirstOrDefault(character => string.Equals(character.Key, selectedKey, StringComparison.OrdinalIgnoreCase))
            ?? Characters.FirstOrDefault();
        CrossSourceCharacter = null;
        MacroPresetManager.SetContext(SelectedProfile, Characters);
        RebuildDashboard();
    }

    [RelayCommand]
    private async Task CreateBackup()
    {
        if (!EnsureCanBackup())
        {
            return;
        }

        IsBusy = true;
        try
        {
            // 备份永远全量保存（多存无害，覆盖时才按勾选过滤）——
            // 否则高风险默认不勾会让手动备份悄悄缺宏/按钮/dump，真要回滚时哭都来不及。
            var modules = _classifier
                .GetDefaultChoices(includeHighRisk: true)
                .Select(choice => choice.Module)
                .ToArray();
            var profile = SelectedProfile!;
            var slot = SelectedSlot!;
            var character = SelectedCharacter!;
            await Task.Run(() => _backupService.CreateBackup(
                profile,
                slot.Number,
                string.IsNullOrWhiteSpace(SlotNameDraft) ? $"保存档 {slot.Number:00}" : SlotNameDraft,
                SelectedSaveKind,
                character,
                modules,
                string.IsNullOrWhiteSpace(SectTagDraft) ? null : SectTagDraft,
                SelectedSectOption?.Color,
                NoteDraft,
                ScreenshotManager.GetBackupFiles()));
            StatusMessage = "备份完成。";
            BuildSlotGrid();
            RefreshRecentBackups();
            RefreshCoverSources();
            RefreshUncategorizedBackups();
            RefreshLogs();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "备份失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "备份失败。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreBackup()
    {
        if (SelectedProfile is null || SelectedBackup is null || SelectedCharacter is null)
        {
            MessageBox.Show("请选择 profile、备份版本和目标角色。", "无法恢复", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var modules = SelectedModules();
        if (modules.Count == 0)
        {
            MessageBox.Show("至少选择一个要恢复的模块。", "无法恢复", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        UpdateRiskSummary();
        var confirm = MessageBox.Show(
            $"恢复前会自动创建目标角色快照。\n\n{RiskSummary}\n\n确认恢复到：{SelectedCharacter.DisplayName}？",
            "确认恢复",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var profile = SelectedProfile;
            var target = SelectedCharacter;
            var backup = SelectedBackup;
            await Task.Run(() =>
            {
                _backupService.CreateAutoSnapshot(profile, target, $"恢复 {Path.GetFileName(backup.PackagePath)} 前自动快照");
                _backupService.RestoreBackup(backup.PackagePath, target, modules);
            });
            StatusMessage = "恢复完成，已先创建自动快照。";
            RefreshRecentBackups();
            RefreshLogs();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "恢复失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "恢复失败。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RollbackSelectedSnapshot()
    {
        if (SelectedProfile is null || SelectedRollbackBackup is null)
        {
            MessageBox.Show("请选择一个覆盖前快照。", "无法回滚", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var snapshot = SelectedRollbackBackup;
        // 回滚到这条快照自己的角色（列表是全角色的，不看当前选中）；用角色池里 SourcePath 对得上的那份。
        var target = Characters.FirstOrDefault(character => SamePath(character.CharacterPath, snapshot.SourcePath));
        if (target is null)
        {
            MessageBox.Show("这条快照对应的角色不在当前角色池，请先在「设置」里扫描角色。",
                "无法回滚", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var confirm = MessageBox.Show(
            $"将把角色回滚到这个快照：\n\n角色：{target.DisplayName}\n快照：{snapshot.CreatedAt:g}\n说明：{snapshot.Note}\n\n回滚前会再创建一个当前状态快照，便于撤销本次回滚。继续？",
            "确认回滚",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var profile = SelectedProfile;
            await Task.Run(() =>
            {
                var manifest = _backupService.ReadManifest(snapshot.PackagePath);
                var modules = manifest.IncludedModules.Distinct().ToArray();
                _backupService.CreateAutoSnapshot(profile, target, $"回滚到 {snapshot.CreatedAt:g} 前自动快照");
                _backupService.RestoreBackup(snapshot.PackagePath, target, modules);
            });

            StatusMessage = $"已回滚 {target.CharacterName} 到 {snapshot.CreatedAt:g} 的快照。";
            RefreshRecentBackups();
            RefreshLogs();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "回滚失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "回滚失败。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RollbackSelectedSectPreset()
    {
        if (SelectedProfile is null || SelectedSectRollbackBackup is null)
        {
            MessageBox.Show("请选择一个门派预设历史版本。", "无法回滚门派预设", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var snapshot = SelectedSectRollbackBackup;
        // 回滚到这条历史版本自己所属的门派预设槽（列表是全部预设的，不看当前选中）。
        var slotNumber = snapshot.SlotNumber;
        if (SectCatalog.FindFamilyBySlotNumber(slotNumber) is null)
        {
            MessageBox.Show("这条历史版本不是门派预设槽。", "无法回滚门派预设", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!File.Exists(snapshot.PackagePath))
        {
            MessageBox.Show("这个历史版本的备份包已经不存在。", "无法回滚门派预设", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            $"将把门派预设 Slot {slotNumber} 恢复为这个历史版本：\n\n版本：{snapshot.CreatedAt:g}\n说明：{snapshot.Note}\n\n会复制旧备份包并写成新的最新版本，原历史仍保留。继续？",
            "确认回滚门派预设",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_paths.BackupDirectory);
            var fileName = $"sect-rollback-p{SelectedProfile.Id}-s{slotNumber}-{DateTime.UtcNow:yyyyMMddHHmmssfff}.zip";
            var destination = Path.Combine(_paths.BackupDirectory, fileName);
            File.Copy(snapshot.PackagePath, destination, overwrite: false);

            var record = new BackupVersionRecord(
                0,
                SelectedProfile.Id,
                slotNumber,
                snapshot.Kind,
                destination,
                snapshot.SourcePath,
                $"门派预设回滚到 {snapshot.CreatedAt:g}",
                snapshot.ModuleSummary,
                snapshot.ContainsDump,
                DateTime.Now);
            _repository.AddBackupVersion(record);
            _repository.PruneBackupVersions(SelectedProfile.Id, slotNumber, 10);
            _repository.AddLog("Info", $"门派预设回滚：Slot {slotNumber} -> {snapshot.CreatedAt:g}");

            StatusMessage = $"已回滚门派预设 Slot {slotNumber}。";
            RefreshRecentBackups();
            RefreshCoverSources();
            RefreshLogs();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "门派预设回滚失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "门派预设回滚失败。";
        }
    }

    [RelayCommand]
    private async Task CopyFromCharacter()
    {
        if (SelectedProfile is null || CrossSourceCharacter is null || SelectedCharacter is null)
        {
            MessageBox.Show("请选择 profile、来源角色和目标角色。", "无法跨角色覆盖", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var modules = SelectedModules();
        if (modules.Count == 0)
        {
            MessageBox.Show("至少选择一个要覆盖的模块。", "无法跨角色覆盖", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            $"会先自动备份目标角色，再从来源角色覆盖所选模块。\n\n来源：{CrossSourceCharacter.DisplayName}\n目标：{SelectedCharacter.DisplayName}\n\n模块：{string.Join(", ", modules.Select(BackupService.GetModuleName))}\n\n确认继续？",
            "确认跨角色覆盖",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var profile = SelectedProfile;
            var source = CrossSourceCharacter;
            var target = SelectedCharacter;
            await Task.Run(() => _backupService.CopyCharacterConfig(
                profile,
                source,
                target,
                modules,
                $"跨角色覆盖 {source.DisplayName} -> {target.DisplayName}"));
            StatusMessage = "跨角色覆盖完成，已自动备份目标角色。";
            RefreshRecentBackups();
            RefreshLogs();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "跨角色覆盖失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "跨角色覆盖失败。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleSlotFavorite(SlotViewModel? slot)
    {
        if (SelectedProfile is null || slot is null || !slot.HasData)
        {
            return;
        }

        var next = !slot.IsFavorite;
        _repository.SetSlotFavorite(SelectedProfile.Id, slot.Number, next);
        slot.IsFavorite = next;
        RefreshCoverSources();
    }

    /// <summary>门派预设网格里的"+"卡：为当前门派开一个空预设槽（问个名字，落库成一个没有备份
    /// 内容的 slot），而不是像以前那样点了+只是选中一个虚的 add-slot、右边什么都没有很懵。
    /// 之后往这个空预设上拖角色 / 手动保存才填内容。</summary>
    [RelayCommand]
    private void CreateEmptySectPreset()
    {
        var sectName = SelectedSectDashboardCard?.Name;
        if (SelectedProfile is null || string.IsNullOrWhiteSpace(sectName))
        {
            MessageBox.Show("先在左边选一个门派，再新增它的预设。", "无法新增预设", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var existing = _repository.GetSlots(SelectedProfile.Id)
            .Select(slot => slot.SlotNumber)
            .ToHashSet();
        int freeIndex = 0;
        for (var index = 2; index <= SectCatalog.MaxSectPresetSlots; index++)
        {
            if (!existing.Contains(SectCatalog.GetSectSlotNumber(sectName, index)))
            {
                freeIndex = index;
                break;
            }
        }
        if (freeIndex == 0)
        {
            MessageBox.Show($"{sectName} 的临时预设槽已经用满（最多 {SectCatalog.MaxSectPresetSlots - 1} 个）。", "无法新增预设", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var name = InputDialog.Ask("新增门派预设", $"给 {sectName} 的新预设起个名字。", $"{sectName} 预设 {freeIndex}");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var slotNumber = SectCatalog.GetSectSlotNumber(sectName, freeIndex);
            _repository.UpsertSlot(SelectedProfile.Id, slotNumber, name.Trim(), SaveKind.CharacterSpecific, null, sectName, SectCatalog.FindFamily(sectName)?.Color);
            BuildSlotGrid();
            RefreshCoverSources();
            RebuildSelectedSectPresetSlots(sectName);
            SelectedSlot = SelectedSectPresetSlots.FirstOrDefault(slot => slot.Number == slotNumber);
            StatusMessage = $"已新增空预设：{name.Trim()}（往上面拖角色或手动保存来填内容）。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "新增预设失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void RenameSlot(SlotViewModel? slot)
    {
        if (SelectedProfile is null || slot is null || !slot.HasData)
        {
            return;
        }

        var name = InputDialog.Ask("重命名保存档", $"输入 {slot.NumberText} 的新名称。", slot.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            _repository.RenameSlot(SelectedProfile.Id, slot.Number, name);
            slot.Name = name.Trim();
            if (SelectedSlot?.Number == slot.Number)
            {
                SlotNameDraft = slot.Name;
            }

            BuildSlotGrid();
            RefreshCoverSources();
            RebuildSelectedSectPresetSlots(SelectedSectDashboardCard?.Name);
            StatusMessage = $"已重命名保存档 {slot.NumberText}。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "重命名失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void AssignSelectedAccount()
    {
        if (SelectedHostAccount is null)
        {
            MessageBox.Show("请选择一个账号。", "无法分配", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var targetProfile = SelectedHostProfileName == "未分配" ? null : SelectedHostProfileName;
        _profileHostApi.AssignAccountToProfile(SelectedHostAccount.Account, targetProfile);
        StatusMessage = string.IsNullOrWhiteSpace(targetProfile)
            ? $"已取消账号归属：{SelectedHostAccount.Account}"
            : $"已把账号 {SelectedHostAccount.Account} 分配给 {targetProfile}";
        RefreshHostRoleAdmin();
        ApplyCharacterFilter();
    }

    [RelayCommand]
    private void AssignSelectedRoles()
    {
        if (_selectedHostRoles.Count == 0)
        {
            MessageBox.Show("请在右侧选择一个或多个角色。可使用 Ctrl / Shift 多选。", "无法分配", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        AssignHostRolesToProfile(_selectedHostRoles, SelectedHostProfileName == "未分配" ? null : SelectedHostProfileName);
    }

    [RelayCommand]
    private void ResetSelectedRolesToAccount()
    {
        if (_selectedHostRoles.Count == 0)
        {
            MessageBox.Show("请在右侧选择一个或多个角色。", "无法恢复", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _profileHostApi.ResetRolesToAccount(_selectedHostRoles.Select(role => role.CharacterKey).ToArray());
        StatusMessage = $"已让 {_selectedHostRoles.Count} 个角色重新跟随账号默认归属。";
        RefreshAfterHostRoleChange();
    }

    [RelayCommand]
    private void ArchiveSelectedHostRoles() => SetHostRolesArchived(_selectedHostRoles, true);

    [RelayCommand]
    private void RestoreSelectedHostRoles() => SetHostRolesArchived(_selectedHostRoles, false);

    public void SetSelectedHostRoles(IEnumerable<HostRoleViewModel> roles)
    {
        _selectedHostRoles.Clear();
        _selectedHostRoles.AddRange(roles.DistinctBy(role => role.CharacterKey));
        SelectedHostRole = _selectedHostRoles.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedHostRoleCount));
        OnPropertyChanged(nameof(SelectedHostRoleSummary));
    }

    public void AssignHostRolesToProfile(IEnumerable<HostRoleViewModel> roles, string? profileName)
    {
        var targets = roles.Where(role => !role.IsArchived).DistinctBy(role => role.CharacterKey).ToArray();
        if (targets.Length == 0)
        {
            MessageBox.Show("所选角色均已归档，请先恢复后再分配。", "无法分配", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _profileHostApi.AssignRolesToProfile(targets.Select(role => role.CharacterKey).ToArray(), profileName);
        StatusMessage = string.IsNullOrWhiteSpace(profileName)
            ? $"已将 {targets.Length} 个角色设为独立未分配。"
            : $"已把 {targets.Length} 个角色独立分配给 {profileName}。";
        RefreshAfterHostRoleChange();
    }

    public void ResetHostRolesToAccount(IEnumerable<HostRoleViewModel> roles)
    {
        var targets = roles.DistinctBy(role => role.CharacterKey).ToArray();
        if (targets.Length == 0) return;
        _profileHostApi.ResetRolesToAccount(targets.Select(role => role.CharacterKey).ToArray());
        StatusMessage = $"已让 {targets.Length} 个角色重新跟随账号默认归属。";
        RefreshAfterHostRoleChange();
    }

    public void SetHostRolesArchived(IEnumerable<HostRoleViewModel> roles, bool archived)
    {
        var targets = roles.Where(role => role.IsArchived != archived).DistinctBy(role => role.CharacterKey).ToArray();
        if (targets.Length == 0) return;
        foreach (var role in targets)
        {
            _profileHostApi.SetRoleArchived(role.CharacterKey, archived);
        }

        StatusMessage = archived ? $"已归档 {targets.Length} 个角色。" : $"已恢复 {targets.Length} 个角色，并保留原归属。";
        RefreshAfterHostRoleChange();
    }

    private void RefreshAfterHostRoleChange()
    {
        RefreshHostRoleAdmin();
        ApplyCharacterFilter();
    }

    [RelayCommand]
    private void ToggleArchiveHostRole(HostRoleViewModel? role)
    {
        if (role is null)
        {
            MessageBox.Show("请选择一个角色。", "无法归档", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var next = !role.IsArchived;
        _profileHostApi.SetRoleArchived(role.CharacterKey, next);
        StatusMessage = next
            ? $"已归档：{role.CharacterName}"
            : $"已恢复：{role.CharacterName}";
        RefreshAfterHostRoleChange();
    }

    [RelayCommand]
    private void DeleteHostRole(HostRoleViewModel? role)
    {
        if (role is null)
        {
            MessageBox.Show("请选择一个角色。", "无法删除", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var config = FindScannedCharacter(role.CharacterKey);
        var confirm = MessageBox.Show(
            $"删除这个角色？\n\n账号：{role.Account}\n区服：{role.Server}\n角色：{role.CharacterName}\n\n会把它的配置目录移到系统回收站（之后可从 Windows 回收站还原），并从列表移除。请先关闭剑网3。",
            "删除角色",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (!RecycleCharacterFilesOrWarn(config))
        {
            return;
        }

        _profileHostApi.DeleteRole(role.CharacterKey);
        _allCharacters.RemoveAll(item => string.Equals(item.Key, role.CharacterKey, StringComparison.OrdinalIgnoreCase));
        StatusMessage = $"已删除角色（配置移到回收站）：{role.CharacterName}";
        RefreshHostRoleAdmin();
        ApplyCharacterFilter();
    }

    [RelayCommand]
    private void ToggleArchiveCharacter(CharacterConfig? character)
    {
        if (character is null)
        {
            return;
        }

        var archived = _profileHostApi.GetArchivedCharacterKeys().Contains(character.Key);
        _profileHostApi.SetRoleArchived(character.Key, !archived);
        StatusMessage = archived ? $"已恢复：{character.DisplayName}" : $"已归档：{character.DisplayName}";
        RefreshHostRoleAdmin();
        ApplyCharacterFilter();
    }

    /// <summary>按角色 key 从已扫描列表里找回带路径的 CharacterConfig（名册里的 HostRole 没有本地路径）。</summary>
    private CharacterConfig? FindScannedCharacter(string characterKey)
        => _allCharacters.FirstOrDefault(item => string.Equals(item.Key, characterKey, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 删除角色时把它的配置目录移到系统回收站（可从 Windows 回收站还原）。
    /// 返回 true=可以继续从名册移除；false=失败（已弹框提示，通常是游戏在跑），调用方应中止。
    /// 目录本就不存在（config 为 null 或路径已不在）时也返回 true——名册里的残留条目照常清掉。
    /// </summary>
    private bool RecycleCharacterFilesOrWarn(CharacterConfig? character)
    {
        if (character is null
            || string.IsNullOrWhiteSpace(character.CharacterPath)
            || !Directory.Exists(character.CharacterPath))
        {
            return true;
        }

        try
        {
            _backupService.RecycleCharacterConfig(character);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "删除失败", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    [RelayCommand]
    private void DeleteCharacter(CharacterConfig? character)
    {
        if (character is null)
        {
            return;
        }

        var confirm = MessageBox.Show(
            $"删除这个角色？\n\n{character.DisplayName}\n\n会把它的配置目录移到系统回收站（之后可从 Windows 回收站还原），并从列表移除。请先关闭剑网3。",
            "删除角色",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (!RecycleCharacterFilesOrWarn(character))
        {
            return;
        }

        _profileHostApi.DeleteRole(character.Key);
        _allCharacters.RemoveAll(item => string.Equals(item.Key, character.Key, StringComparison.OrdinalIgnoreCase));
        StatusMessage = $"已删除角色（配置移到回收站）：{character.DisplayName}";
        RefreshHostRoleAdmin();
        ApplyCharacterFilter();
    }

    public async Task CoverSlotToCharacterAsync(int slotNumber, CharacterConfig target)
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var slot = FindSlotViewModel(slotNumber);
        if (slot is null)
        {
            MessageBox.Show("这个保存档还没有手动保存内容。", "无法覆盖", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var backup = _repository
            .GetRecentBackups(SelectedProfile.Id, 500)
            .Where(record => record.SlotNumber == slotNumber && record.Kind != SaveKind.AutoSnapshot)
            .OrderByDescending(record => record.CreatedAt)
            .FirstOrDefault();
        if (backup is null)
        {
            MessageBox.Show("没有找到这个保存档对应的备份版本。", "无法覆盖", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await CoverBackupCoreAsync(backup, target, $"保存档 {slot.NumberText}");
    }

    /// <summary>「未分类回滚」把某个具体备份版本直接拖到任意角色上覆盖（版本级，不是 slot 级）。</summary>
    public async Task CoverBackupToCharacterAsync(long backupId, CharacterConfig target)
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var backup = _repository
            .GetRecentBackups(SelectedProfile.Id, 1000)
            .FirstOrDefault(record => record.Id == backupId && record.Kind != SaveKind.AutoSnapshot);
        if (backup is null)
        {
            MessageBox.Show("找不到这个备份版本。", "无法覆盖", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var label = $"备份 {backup.CreatedAt:MM-dd HH:mm}";
        await CoverBackupCoreAsync(backup, target, label);
    }

    /// <summary>拖拽覆盖的共享核心：读 manifest、按「覆盖模块」勾选取交集、确认、先自动快照再恢复。</summary>
    private async Task CoverBackupCoreAsync(BackupVersionRecord backup, CharacterConfig target, string sourceLabel)
    {
        BackupManifest manifest;
        try
        {
            manifest = _backupService.ReadManifest(backup.PackagePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"读不到这个备份包：{ex.Message}", "无法覆盖", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var available = manifest.IncludedModules.Distinct().ToList();
        var isMatch = SectTagMatchesCharacter(manifest.SectTag, target);
        if (available.Count == 0)
        {
            MessageBox.Show("这个备份没有可覆盖的模块。", "无法覆盖", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 只覆盖「覆盖模块」里勾选、且备份里确实存在的模块（两者的交集）。
        // 这样取消勾选宏 / 快捷键就真的不会被覆盖，而不是无视勾选写回备份里的全部内容。
        var selected = SelectedModules();
        var modules = available.Where(module => selected.Contains(module)).ToList();
        if (modules.Count == 0)
        {
            MessageBox.Show(
                "「覆盖模块」里勾选的模块，在这个备份里都没有内容。\n请勾选至少一个该备份包含的模块后再拖拽。",
                "无法覆盖",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var coverNames = string.Join("、", modules.Select(BackupService.GetModuleName));
        var skipped = available.Where(module => !modules.Contains(module)).ToList();
        var skippedNote = skipped.Count > 0
            ? $"\n\n备份里的这些模块未勾选、不会覆盖：{string.Join("、", skipped.Select(BackupService.GetModuleName))}"
            : string.Empty;

        var confirm = MessageBox.Show(
            $"把 {sourceLabel} 覆盖到角色：\n{target.DisplayName}\n\n将覆盖这些模块：{coverNames}{skippedNote}\n\n{(isMatch ? "门派/心法匹配。" : "注意：门派/心法不匹配，但仍会按上面勾选的模块覆盖。")}\n\n覆盖前会自动备份目标角色。继续？",
            "确认拖拽覆盖",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var profile = SelectedProfile!;
            await Task.Run(() =>
            {
                _backupService.CreateAutoSnapshot(profile, target, $"{sourceLabel} → {target.CharacterName}（覆盖前）");
                _backupService.RestoreBackup(backup.PackagePath, target, modules);
            });
            SelectedCharacter = target;
            StatusMessage = $"已用 {sourceLabel} 覆盖 {target.CharacterName}。";
            RefreshRecentBackups();
            RefreshUncategorizedBackups();
            RefreshLogs();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "拖拽覆盖失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "拖拽覆盖失败。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SaveCharacterToSectPresetAsync(int slotNumber, CharacterConfig source)
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var targetFamily = SectCatalog.FindFamilyBySlotNumber(slotNumber);
        if (targetFamily is null)
        {
            MessageBox.Show("这个目标不是门派预设槽。", "无法保存", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var sourceFamily = SectCatalog.GetFamilyForCharacter(source.Sect, source.Kungfu, source.SectTag);
        var slot = FindSlotViewModel(slotNumber);
        var hasExistingData = slot?.HasData == true;
        var mismatch = !string.Equals(sourceFamily.Name, targetFamily.Name, StringComparison.OrdinalIgnoreCase);
        var confirm = MessageBox.Show(
            $"将角色配置保存到门派预设：\n\n来源：{source.DisplayName}\n目标：{targetFamily.Name} / Slot {slotNumber:00}\n\n{(hasExistingData ? "该门派预设已有内容，会写入新版本并只保留最近 10 个回滚版本。\n" : string.Empty)}{(mismatch ? "注意：来源角色门派和目标门派不一致。\n" : string.Empty)}会保存完整默认模块，包括宏、技能/动作按钮和完整 dump。继续？",
            "确认保存门派预设",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var profile = SelectedProfile;
            var modules = _classifier
                .GetDefaultChoices(includeHighRisk: true)
                .Where(choice => choice.IsSelected)
                .Select(choice => choice.Module)
                .ToArray();
            var presetIndex = ((slotNumber - 100) % 10);
            var slotName = presetIndex <= 1
                ? $"{targetFamily.Name} 默认预设"
                : $"{targetFamily.Name} 预设 {presetIndex}";
            var sectTag = string.IsNullOrWhiteSpace(source.SectTag) ? targetFamily.Name : source.SectTag;

            await Task.Run(() => _backupService.CreateBackup(
                profile,
                slotNumber,
                slotName,
                SaveKind.CharacterSpecific,
                source,
                modules,
                sectTag,
                targetFamily.Color,
                $"{source.CharacterName} → {targetFamily.Name}（角色存为门派预设）"));

            SelectedCharacter = source;
            StatusMessage = $"已保存 {source.CharacterName} 到 {targetFamily.Name} 预设。";
            BuildSlotGrid();
            RefreshRecentBackups();
            RefreshCoverSources();
            RefreshLogs();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "保存门派预设失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "保存门派预设失败。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SyncSelectedBackup()
    {
        if (SelectedBackup is null)
        {
            MessageBox.Show("请选择一个备份版本。", "无法同步", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var destination = _syncService.SyncBackupToFolder(SelectedBackup, SyncFolder);
            StatusMessage = $"已同步：{destination}";
            RefreshSyncConflicts();
            RefreshLogs();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "同步失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = _paths.DataDirectory,
            UseShellExecute = true
        });
    }

    /// <summary>由主壳在 Profile 切换/新建/删除时调用，备份器不再有自己的 Profile 选择器，按名称跟随主壳当前 Profile。</summary>
    public void ReloadProfilesFromHost(string? activeProfileName = null)
    {
        LoadProfiles(activeProfileName);
    }

    private void LoadProfiles(string? preferredName = null)
    {
        Profiles.Clear();
        var hostProfileNames = _profileHostApi.GetHostProfileNames()
                     .Where(name => !string.IsNullOrWhiteSpace(name))
                     .Select(name => name.Trim())
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .ToList();
        var existingProfiles = _repository.GetProfiles().ToList();
        foreach (var name in hostProfileNames
                     .Where(name => existingProfiles.All(profile => !string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase))))
        {
            _repository.CreateProfile(name);
        }

        var profiles = _repository.GetProfiles();
        if (hostProfileNames.Count > 0)
        {
            profiles = profiles
                .Where(profile => hostProfileNames.Contains(profile.Name, StringComparer.OrdinalIgnoreCase))
                .ToList();
        }

        foreach (var profile in profiles)
        {
            Profiles.Add(profile);
        }

        HostProfileNames.Clear();
        HostProfileNames.Add("未分配");
        foreach (var name in _profileHostApi.GetHostProfileNames()
                     .Where(name => !string.IsNullOrWhiteSpace(name))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            HostProfileNames.Add(name);
        }

        SelectedProfile = (preferredName is null
                ? null
                : Profiles.FirstOrDefault(profile => string.Equals(profile.Name, preferredName, StringComparison.OrdinalIgnoreCase)))
            ?? Profiles.FirstOrDefault(profile => profile.Id == _settingsService.Settings.CurrentProfileId)
            ?? Profiles.FirstOrDefault();
    }

    private void RefreshHostRoleAdmin()
    {
        if (_isRefreshingHostRoleAdmin)
        {
            return;
        }

        _isRefreshingHostRoleAdmin = true;
        var selectedAccount = SelectedHostAccount?.Account;
        var selectedRole = SelectedHostRole?.CharacterKey;

        try
        {
            HostAccounts.Clear();
            foreach (var account in _profileHostApi.GetHostAccounts(ShowArchivedHostRoles))
            {
                HostAccounts.Add(new HostAccountViewModel(account));
            }

            selectedAccount ??= HostAccounts.FirstOrDefault()?.Account;
            HostRoles.Clear();
            var roles = _profileHostApi.GetHostRoles(ShowArchivedHostRoles);
            if (!string.IsNullOrWhiteSpace(selectedAccount))
            {
                roles = roles
                    .Where(role => string.Equals(role.Account, selectedAccount, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            foreach (var role in roles)
            {
                HostRoles.Add(new HostRoleViewModel(role));
            }

            SelectedHostAccount = HostAccounts.FirstOrDefault(account => string.Equals(account.Account, selectedAccount, StringComparison.OrdinalIgnoreCase))
                ?? HostAccounts.FirstOrDefault();
            SelectedHostRole = HostRoles.FirstOrDefault(role => string.Equals(role.CharacterKey, selectedRole, StringComparison.OrdinalIgnoreCase))
                ?? HostRoles.FirstOrDefault();
            SetSelectedHostRoles(SelectedHostRole is null ? Array.Empty<HostRoleViewModel>() : [SelectedHostRole]);
        }
        finally
        {
            _isRefreshingHostRoleAdmin = false;
        }
    }

    private void BuildSlotGrid()
    {
        Slots.Clear();
        var slots = SelectedProfile is null
            ? Array.Empty<SaveSlotRecord>()
            : _repository.GetSlots(SelectedProfile.Id).ToArray();

        for (var index = 1; index <= 99; index++)
        {
            var viewModel = new SlotViewModel(index);
            var record = slots.FirstOrDefault(slot => slot.SlotNumber == index);
            if (record is not null)
            {
                viewModel.Apply(record);
            }

            Slots.Add(viewModel);
        }

        SelectedSlot = Slots.FirstOrDefault(slot => slot.HasData) ?? Slots.FirstOrDefault();
        RefreshCoverSources();
        RebuildDashboard();
    }

    private void RebuildDashboard()
    {
        var selectedSect = SelectedSectDashboardCard?.Name;
        var selectedRightSect = SelectedRightSectDashboardCard?.Name;
        var selectedAccount = SelectedAccountDashboardCard?.Account;
        var selectedServer = SelectedServerDashboardCard?.Server;
        var slots = SelectedProfile is null
            ? Array.Empty<SaveSlotRecord>()
            : _repository.GetSlots(SelectedProfile.Id).ToArray();

        SectDashboardCards.Clear();
        // 网格展示顺序用 DisplaySectOrder（跟 IMPLEMENTATION_SPEC.md §3.1 一致），跟 AllFamilies 的
        // 底层下标（编码进已持久化的备份槽位号）是两回事，见 SectCatalog.DisplaySectOrder 的注释。
        foreach (var sectName in SectCatalog.DisplaySectOrder)
        {
            var family = SectCatalog.AllFamilies.FirstOrDefault(f => f.Name == sectName);
            if (family is null)
            {
                continue;
            }

            var card = new SectDashboardCardViewModel(family);
            var characterCount = Characters.Count(character => CharacterBelongsToFamily(character, family));
            var presetCount = slots.Count(slot => SlotBelongsToFamily(slot, family));
            card.Refresh(characterCount, presetCount);
            SectDashboardCards.Add(card);
        }

        AccountDashboardCards.Clear();
        foreach (var group in Characters.GroupBy(character => character.Account).OrderBy(group => group.Key))
        {
            var card = new AccountDashboardCardViewModel(group.Key);
            card.Refresh(group.Select(character => character.Server).Distinct(StringComparer.OrdinalIgnoreCase).Count(), group.Count());
            AccountDashboardCards.Add(card);
        }

        SelectedSectDashboardCard = SectDashboardCards.FirstOrDefault(card => string.Equals(card.Name, selectedSect, StringComparison.OrdinalIgnoreCase))
            ?? SectDashboardCards.FirstOrDefault(card => card.CharacterCount > 0)
            ?? SectDashboardCards.FirstOrDefault();
        SelectedAccountDashboardCard = AccountDashboardCards.FirstOrDefault(card => string.Equals(card.Account, selectedAccount, StringComparison.OrdinalIgnoreCase));
        SelectedRightSectDashboardCard = SectDashboardCards.FirstOrDefault(card => string.Equals(card.Name, selectedRightSect, StringComparison.OrdinalIgnoreCase));
        if (SelectedSectDashboardCard is not null)
        {
            RebuildSelectedSectPresetSlots(SelectedSectDashboardCard.Name);
        }
        else
        {
            RebuildSelectedSectPresetSlots(null);
            DashboardCharacters.Clear();
            DashboardBrowserStage = DashboardBrowserMode == DashboardBrowserMode.Sect
                ? DashboardBrowserStage.Sects
                : DashboardBrowserStage.Accounts;
        }

        if (DashboardBrowserMode == DashboardBrowserMode.Account && SelectedAccountDashboardCard is not null)
        {
            RebuildServerCards(SelectedAccountDashboardCard.Account);
            SelectedServerDashboardCard = ServerDashboardCards.FirstOrDefault(card => string.Equals(card.Server, selectedServer, StringComparison.OrdinalIgnoreCase));
            if (DashboardBrowserStage == DashboardBrowserStage.Characters && SelectedServerDashboardCard is not null)
            {
                RebuildDashboardCharactersForServer(SelectedServerDashboardCard.Account, SelectedServerDashboardCard.Server);
            }
            else
            {
                DashboardBrowserStage = DashboardBrowserStage.Servers;
                DashboardCharacters.Clear();
            }
        }
        else if (DashboardBrowserMode == DashboardBrowserMode.Sect && SelectedRightSectDashboardCard is not null && DashboardBrowserStage == DashboardBrowserStage.Characters)
        {
            RebuildServerCards(null);
            RebuildDashboardCharactersForSect(SelectedRightSectDashboardCard);
        }
        else
        {
            RebuildServerCards(null);
            RebuildDashboardCharacters(Characters, "全部角色", "未扫描到角色时，请先确认游戏路径是否指向 JX3 根目录。");
            RebuildSelectedSectPresetSlots(null);
        }

        if (DashboardBrowserMode == DashboardBrowserMode.Account && SelectedAccountDashboardCard is null)
        {
            DashboardBrowserStage = DashboardBrowserStage.Accounts;
        }

        if (DashboardBrowserMode == DashboardBrowserMode.Sect && (DashboardBrowserStage != DashboardBrowserStage.Characters || SelectedRightSectDashboardCard is null))
        {
            DashboardBrowserStage = DashboardBrowserStage.Sects;
        }

        if (DashboardBrowserStage != DashboardBrowserStage.Characters)
        {
            DashboardCharacters.Clear();
        }

        if (SelectedSectDashboardCard is not null)
        {
            RebuildSelectedSectPresetSlots(SelectedSectDashboardCard.Name);
        }

        NotifyDashboardBrowserChanged();
    }

    private void NotifyDashboardBrowserChanged()
    {
        OnPropertyChanged(nameof(AccountCardsVisibility));
        OnPropertyChanged(nameof(ServerCardsVisibility));
        OnPropertyChanged(nameof(RightSectCardsVisibility));
        OnPropertyChanged(nameof(DashboardCharactersVisibility));
        OnPropertyChanged(nameof(DashboardBackVisibility));
        OnPropertyChanged(nameof(DashboardBrowserTitle));
        OnPropertyChanged(nameof(DashboardBrowserHint));
        OnPropertyChanged(nameof(IsAccountBrowseActive));
        OnPropertyChanged(nameof(IsSectBrowseActive));
    }

    private void RebuildServerCards(string? account)
    {
        ServerDashboardCards.Clear();
        if (string.IsNullOrWhiteSpace(account))
        {
            return;
        }

        foreach (var group in Characters
                     .Where(character => string.Equals(character.Account, account, StringComparison.OrdinalIgnoreCase))
                     .GroupBy(character => character.Server)
                     .OrderBy(group => group.Key))
        {
            var card = new ServerDashboardCardViewModel(account, group.Key);
            card.Refresh(group.Count());
            ServerDashboardCards.Add(card);
        }
    }

    private void RebuildDashboardCharactersForSect(SectDashboardCardViewModel card)
    {
        RebuildDashboardCharacters(
            Characters.Where(character => CharacterBelongsToFamily(character, card.Family)),
            $"{card.Name}角色",
            "可从这里选择角色，后续可右键或拖拽复制到门派预设。");
    }

    private void RebuildDashboardCharactersForAccount(string account)
    {
        RebuildDashboardCharacters(
            Characters.Where(character => string.Equals(character.Account, account, StringComparison.OrdinalIgnoreCase)),
            account,
            "选择区服可进一步过滤角色。");
    }

    private void RebuildDashboardCharactersForServer(string account, string server)
    {
        RebuildDashboardCharacters(
            Characters.Where(character =>
                string.Equals(character.Account, account, StringComparison.OrdinalIgnoreCase)
                && string.Equals(character.Server, server, StringComparison.OrdinalIgnoreCase)),
            $"{account} / {server}",
            "这些角色可作为备份来源或覆盖目标。覆盖前会自动快照。");
    }

    private void RebuildDashboardCharacters(IEnumerable<CharacterConfig> source, string title, string hint)
    {
        DashboardCharacters.Clear();
        foreach (var character in source.OrderBy(character => character.Server).ThenBy(character => character.CharacterName))
        {
            var card = new CharacterDashboardCardViewModel(character);
            card.CheckedChanged += OnCharacterCheckChanged;
            DashboardCharacters.Add(card);
        }

        DashboardScopeTitle = title;
        DashboardScopeHint = hint;
        OnCharacterCheckChanged();
    }

    private void OnCharacterCheckChanged()
    {
        OnPropertyChanged(nameof(CheckedCharacterCount));
        OnPropertyChanged(nameof(HasCheckedCharacters));
        OnPropertyChanged(nameof(CheckedCharactersVisibility));
        OnPropertyChanged(nameof(CheckedCharacterSummary));
    }

    public int CheckedCharacterCount => DashboardCharacters.Count(card => card.IsChecked);
    public bool HasCheckedCharacters => CheckedCharacterCount > 0;
    public Visibility CheckedCharactersVisibility => HasCheckedCharacters ? Visibility.Visible : Visibility.Collapsed;
    public string CheckedCharacterSummary => $"已选 {CheckedCharacterCount} 个角色";

    private List<CharacterConfig> TakeCheckedCharacters()
        => DashboardCharacters.Where(card => card.IsChecked).Select(card => card.Character).ToList();

    /// <summary>批量删除勾选角色：一次确认，逐个把配置目录移到回收站再从名册移除。</summary>
    [RelayCommand]
    private void BatchDeleteCheckedCharacters()
    {
        var picked = TakeCheckedCharacters();
        if (picked.Count == 0)
        {
            return;
        }
        var confirm = MessageBox.Show(
            $"删除选中的 {picked.Count} 个角色？\n\n会把它们的配置目录移到系统回收站（之后可从 Windows 回收站还原），并从列表移除。请先关闭剑网3。",
            "批量删除角色",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }
        var deleted = 0;
        foreach (var character in picked)
        {
            // 任一失败（通常是游戏在跑）就中止，避免删一半还继续；已删的保留。
            if (!RecycleCharacterFilesOrWarn(character))
            {
                break;
            }

            _profileHostApi.DeleteRole(character.Key);
            _allCharacters.RemoveAll(item => string.Equals(item.Key, character.Key, StringComparison.OrdinalIgnoreCase));
            deleted++;
        }
        StatusMessage = $"已删除 {deleted} 个角色（配置移到回收站）。";
        RefreshHostRoleAdmin();
        ApplyCharacterFilter();
    }

    [RelayCommand]
    private void BatchArchiveCheckedCharacters() => BatchSetArchived(true);

    [RelayCommand]
    private void BatchRestoreCheckedCharacters() => BatchSetArchived(false);

    private void BatchSetArchived(bool archived)
    {
        var picked = TakeCheckedCharacters();
        if (picked.Count == 0)
        {
            return;
        }
        foreach (var character in picked)
        {
            _profileHostApi.SetRoleArchived(character.Key, archived);
        }
        StatusMessage = archived ? $"已归档 {picked.Count} 个角色。" : $"已恢复 {picked.Count} 个角色。";
        RefreshHostRoleAdmin();
        ApplyCharacterFilter();
    }

    private void RebuildSelectedSectPresetSlots(string? sectName)
    {
        SelectedSectPresetSlots.Clear();
        if (string.IsNullOrWhiteSpace(sectName))
        {
            return;
        }

        var slots = SelectedProfile is null
            ? Array.Empty<SaveSlotRecord>()
            : _repository.GetSlots(SelectedProfile.Id).ToArray();
        var visibleCount = 0;
        for (var index = 1; index <= SectCatalog.MaxSectPresetSlots; index++)
        {
            var slotNumber = SectCatalog.GetSectSlotNumber(sectName, index);
            var record = slots.FirstOrDefault(candidate => candidate.SlotNumber == slotNumber);
            var shouldShow = index == 1 || record is not null;
            if (!shouldShow)
            {
                var existingExtraCount = slots.Count(candidate =>
                    candidate.SlotNumber >= SectCatalog.GetSectSlotNumber(sectName, 2)
                    && candidate.SlotNumber <= SectCatalog.GetSectSlotNumber(sectName, SectCatalog.MaxSectPresetSlots));
                shouldShow = visibleCount == 1 + existingExtraCount;
            }

            if (!shouldShow)
            {
                continue;
            }

            var slot = new SlotViewModel(slotNumber)
            {
                Name = index == 1 ? $"{sectName} 默认预设" : $"{sectName} 预设 {index}",
                SectTag = sectName,
                SectColor = SectCatalog.FindFamily(sectName)?.Color ?? "#4CC9F0",
                IsAddSlot = index > 1 && record is null
            };
            if (record is not null)
            {
                slot.Apply(record);
            }

            SelectedSectPresetSlots.Add(slot);
            visibleCount++;
        }
    }

    private static bool CharacterBelongsToFamily(CharacterConfig character, SectFamily family)
    {
        var characterFamily = SectCatalog.GetFamilyForCharacter(character.Sect, character.Kungfu, character.SectTag);
        return string.Equals(characterFamily.Name, family.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SlotBelongsToFamily(SaveSlotRecord slot, SectFamily family)
    {
        var slotFamily = SectCatalog.FindFamilyBySlotNumber(slot.SlotNumber)
            ?? SectCatalog.FindFamily(slot.SectTag);
        return slotFamily is not null
            && string.Equals(slotFamily.Name, family.Name, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshCoverSources()
    {
        CoverSourceSlots.Clear();
        FavoriteSlots.Clear();

        var saved = Slots
            .Where(slot => slot.HasData)
            .ToList();
        foreach (var slot in saved)
        {
            slot.SetMatched(SelectedCharacter is not null && SlotMatchesCharacter(slot, SelectedCharacter));
        }

        foreach (var slot in saved
                     .OrderByDescending(slot => slot.IsMatched)
                     .ThenByDescending(slot => slot.IsFavorite)
                     .ThenBy(slot => slot.Number))
        {
            CoverSourceSlots.Add(slot);
        }

        foreach (var slot in saved.Where(slot => slot.IsFavorite).OrderBy(slot => slot.Number))
        {
            FavoriteSlots.Add(slot);
        }
    }

    /// <summary>重建「未分类回滚」扁平备份池（当前 profile 全部手动备份版本，最新在前）。仅在 profile 级变化时调用。</summary>
    private void RefreshUncategorizedBackups()
    {
        UncategorizedBackups.Clear();
        if (SelectedProfile is null)
        {
            return;
        }

        foreach (var record in _repository
                     .GetRecentBackups(SelectedProfile.Id, 1000)
                     .Where(record => record.Kind != SaveKind.AutoSnapshot)
                     .OrderByDescending(record => record.CreatedAt)
                     .Take(200))
        {
            UncategorizedBackups.Add(new BackupLibraryItemViewModel(record));
        }
    }

    private void RefreshRecentBackups()
    {
        RecentBackups.Clear();
        var characterPath = SelectedCharacter?.CharacterPath;
        foreach (var backup in _repository
                     .GetRecentBackups(SelectedProfile?.Id, 200)
                     .Where(backup => string.IsNullOrWhiteSpace(characterPath)
                         || SamePath(backup.SourcePath, characterPath))
                     .Take(80))
        {
            RecentBackups.Add(backup);
        }

        SelectedBackup = RecentBackups.FirstOrDefault();
        RefreshRollbackBackups();
        UpdateRiskSummary();
    }

    private void RefreshRollbackBackups()
    {
        RollbackBackups.Clear();
        if (SelectedProfile is null)
        {
            SelectedRollbackBackup = null;
            RefreshSectRollbackBackups();
            return;
        }

        // 回滚历史是全局的：列出当前 profile 下所有角色的覆盖前自动快照（不只当前角色），最近 25 个。
        foreach (var backup in _repository
                     .GetRecentBackups(SelectedProfile.Id, 500)
                     .Where(backup => backup.Kind == SaveKind.AutoSnapshot)
                     .OrderByDescending(backup => backup.CreatedAt)
                     .Take(25))
        {
            RollbackBackups.Add(backup);
        }

        SelectedRollbackBackup = RollbackBackups.FirstOrDefault();
        RefreshSectRollbackBackups();
    }

    private void RefreshSectRollbackBackups()
    {
        SectRollbackBackups.Clear();
        if (SelectedProfile is null)
        {
            SelectedSectRollbackBackup = null;
            return;
        }

        // 全局：列出所有门派预设槽的历史版本（不只当前选中的槽），最近 10 个。
        foreach (var backup in _repository
                     .GetRecentBackups(SelectedProfile.Id, 500)
                     .Where(backup => backup.Kind != SaveKind.AutoSnapshot
                         && SectCatalog.FindFamilyBySlotNumber(backup.SlotNumber) is not null)
                     .OrderByDescending(backup => backup.CreatedAt)
                     .Take(10))
        {
            SectRollbackBackups.Add(backup);
        }

        SelectedSectRollbackBackup = SectRollbackBackups.FirstOrDefault();
    }

    private static bool SamePath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left.TrimEnd('\\', '/'), right.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
    }

    private void RefreshLogs()
    {
        Logs.Clear();
        foreach (var log in _repository.GetLogs())
        {
            Logs.Add(log);
        }
    }

    private void RefreshSyncConflicts()
    {
        SyncConflicts.Clear();
        foreach (var conflict in _syncService.FindPotentialConflicts(SyncFolder))
        {
            SyncConflicts.Add(conflict);
        }
    }

    private void ApplyCharacterSect(CharacterConfig? character)
    {
        var option = SectCatalog.Find(character?.Kungfu)
            ?? SectCatalog.Find(character?.Sect)
            ?? SectCatalog.Default;
        SelectedSectOption = option;
        SectTagDraft = option == SectCatalog.Default && string.IsNullOrWhiteSpace(character?.SectTag)
            ? string.Empty
            : character?.SectTag ?? option.Tag;
    }

    /// <summary>
    /// 只在构造时调用一次，建立「覆盖模块」的固定勾选集合。之后不再随角色/档位/备份切换重建——
    /// 用户的勾选被视为持久意图，切换目标只更新风险摘要。
    /// 语义：备份始终全量保存；这里的勾选只决定"覆盖/恢复时写回什么"。
    /// 高风险项（宏 / 技能按钮 / 完整 dump）默认不勾——想覆盖它们必须显式勾选。
    /// </summary>
    private void ResetModuleChoices()
    {
        foreach (var existing in ModuleChoices)
        {
            existing.PropertyChanged -= OnModuleChoiceChanged;
        }

        ModuleChoices.Clear();
        foreach (var choice in _classifier.GetDefaultChoices(includeHighRisk: false))
        {
            var choiceViewModel = new ModuleChoiceViewModel(choice);
            choiceViewModel.PropertyChanged += OnModuleChoiceChanged;
            ModuleChoices.Add(choiceViewModel);
        }

        UpdateRiskSummary();
    }

    private void OnModuleChoiceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModuleChoiceViewModel.IsSelected))
        {
            UpdateRiskSummary();
        }
    }

    private SlotViewModel? FindSlotViewModel(int slotNumber)
    {
        var slot = Slots
            .Concat(SelectedSectPresetSlots)
            .Concat(CoverSourceSlots)
            .FirstOrDefault(candidate => candidate.Number == slotNumber && candidate.HasData);
        if (slot is not null)
        {
            return slot;
        }

        if (SelectedProfile is null)
        {
            return null;
        }

        var record = _repository.GetSlots(SelectedProfile.Id).FirstOrDefault(candidate => candidate.SlotNumber == slotNumber);
        if (record is null)
        {
            return null;
        }

        slot = new SlotViewModel(slotNumber);
        slot.Apply(record);
        return slot;
    }

    private static bool SlotMatchesCharacter(SlotViewModel slot, CharacterConfig target)
        => SectTagMatchesCharacter(slot.SectTag, target);

    private static bool SectTagMatchesCharacter(string? sectTag, CharacterConfig target)
    {
        if (string.IsNullOrWhiteSpace(sectTag))
        {
            return false;
        }

        var option = SectCatalog.Find(sectTag);
        if (option is null)
        {
            return false;
        }

        return string.Equals(option.Kungfu, target.Kungfu, StringComparison.OrdinalIgnoreCase)
            || string.Equals(option.Sect, target.Sect, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateRiskSummary()
    {
        if (SelectedBackup is null)
        {
            RiskSummary = "选择备份包后会显示恢复风险。";
            return;
        }

        try
        {
            RiskSummary = _backupService.GetRiskSummary(SelectedBackup.PackagePath, SelectedModules());
        }
        catch (Exception ex)
        {
            RiskSummary = $"风险摘要读取失败：{ex.Message}";
        }
    }

    private bool EnsureCanBackup()
    {
        // 备份现在始终全量保存，不再受「覆盖模块」勾选限制，所以只校验目标齐全。
        if (SelectedProfile is null || SelectedSlot is null || SelectedCharacter is null)
        {
            MessageBox.Show("请选择 profile、保存档 slot 和来源角色。", "无法备份", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        return true;
    }

    private IReadOnlyList<ConfigModule> SelectedModules()
    {
        return ModuleChoices
            .Where(choice => choice.IsSelected)
            .Select(choice => choice.Module)
            .Distinct()
            .ToList();
    }
}
