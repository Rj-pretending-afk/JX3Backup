using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;
using System.Windows;
using MessageBox = JX3ConfigSwitcher.Views.AppDialog;

namespace JX3ConfigSwitcher.ViewModels;

public enum MacroPresetBrowserMode
{
    Sect,
    Account
}

/// <summary>左侧筛选状态：全部 / 通用宏库 / 某个门派。门派卡是筛选，不是文件夹。</summary>
public enum MacroBankFilterKind
{
    All,
    General,
    Sect
}

/// <summary>
/// 宏库（宏 Bank）：一个大库存，跟备份包里的"存档宏"不是一个东西。
/// 左边门派卡 + 通用宏库做筛选，标签做另一维度的可叠加筛选；右边是库里的宏（扁平列表，可 ctrl/shift
/// 多选批量操作），双击进编辑器；导入 = 从任意角色的 custom.dat 解出宏、按角色门派自动归类入库。
/// 编辑器保存写回宏库，不再有"预设 apply"。
/// </summary>
public sealed partial class MacroPresetManagerViewModel : ObservableObject
{
    private const string MacroManualPath = @"C:\Users\R\Downloads\剑三宏命令完整参考手册.pdf";
    private static readonly string[] TagPalette =
    {
        "#CC785C", "#7FB685", "#6E9ECC", "#D9B25C", "#B57EDC", "#4FC2D6", "#D45B57", "#9B9B96"
    };

    private readonly MacroBankStore _bankStore;
    private readonly GameMacroService _macroService;
    private readonly ProfileRepository _repository;
    private readonly BackupService _backupService;
    private readonly GameProcessGuard _processGuard;
    private ProfileRecord? _profile;
    private MacroBankDocument _document = MacroBankDocument.Empty();
    private IReadOnlyList<MacroBankItemViewModel> _selectedBankItems = Array.Empty<MacroBankItemViewModel>();
    private BackupVersionRecord? _lastMacroApplySnapshot;
    private CharacterConfig? _lastMacroApplyTarget;

    public MacroPresetManagerViewModel(
        MacroBankStore bankStore,
        GameMacroService macroService,
        ProfileRepository repository,
        BackupService backupService,
        GameProcessGuard processGuard)
    {
        _bankStore = bankStore;
        _macroService = macroService;
        _repository = repository;
        _backupService = backupService;
        _processGuard = processGuard;
    }

    /// <summary>请求切到编辑器 tab（双击宏 / 新建宏时由视图订阅处理）。</summary>
    public event Action? EditRequested;

    public ObservableCollection<CharacterConfig> Characters { get; } = new();
    public ObservableCollection<SectDashboardCardViewModel> BankSectCards { get; } = new();
    public ObservableCollection<MacroBankItemViewModel> FilteredBankItems { get; } = new();
    public ObservableCollection<MacroBankFolderViewModel> ApplyBankFolders { get; } = new();
    public ObservableCollection<MacroBankFolderViewModel> EditorBankFolders { get; } = new();
    public ObservableCollection<MacroBankItemViewModel> ApplyBankItems { get; } = new();
    public ObservableCollection<MacroBankItemViewModel> EditorBankItems { get; } = new();
    public ObservableCollection<TagChoiceViewModel> TagFilterChoices { get; } = new();
    public ObservableCollection<SectDashboardCardViewModel> MacroSectCards { get; } = new();
    public ObservableCollection<AccountDashboardCardViewModel> MacroAccountCards { get; } = new();
    public ObservableCollection<CharacterDashboardCardViewModel> MacroCharacterCards { get; } = new();

    public IReadOnlyList<MacroRuleSection> MacroRules { get; } = new[]
    {
        new MacroRuleSection("基础格式", "格式为 /动作指令 [条件] 参数。多个条件可用 | 或 & 连接，| 表示或者，& 表示并且；两者本身没有优先级，按从右到左判定。2026-04-23 后中括号可省略。", "/cast [条件1&条件2|条件3] 技能名"),
        new MacroRuleSection("比较符", "条件比较支持 =、>、<、>=、<=、~=。PDF 说明里每个宏限制 128 个字符，宏与宏之间有 1 秒公共调息。", "/cast [life<0.3] 啸如虎"),
        new MacroRuleSection("/cast", "条件成功后释放技能；没有条件时直接释放技能。技能仍受距离、资源、公共调息、目标和游戏本身限制。", "/cast [buff:梦悠] 振翅图南\n/cast 四象轮回"),
        new MacroRuleSection("/fcast", "用于运功状态中施放其他招式；可释放允许运功中施展的技能，也可能打断逆向运功技能。", "/fcast [条件1&条件2|条件3] 技能名"),
        new MacroRuleSection("自身 Buff", "buff 判断自身存在某增益/减益，nobuff 判断不存在，bufftime 判断剩余时间；buff:名称=层数 可判断层数。", "/cast [buff:牧云=4] 疾如风\n/cast [nobuff:太极] 太极无极\n/cast [bufftime:太极<4.1] 太极无极"),
        new MacroRuleSection("自身血蓝", "life 和 mana 使用小数百分比判断当前生命/内力占最大值的比例。", "/cast [life<0.3] 啸如虎\n/cast [mana<0.4] 碧水滔天"),
        new MacroRuleSection("门派资源", "rage、qidian、energy、sun、moon 等用于判断门派特殊资源；sun 和 moon 还可互相比较大小。", "/cast [qidian>7] 两仪化形\n/cast [energy<50] 惊鸿游龙\n/cast [sun>moon] 赤日轮"),
        new MacroRuleSection("满日月资源", "sun_power 判断明教日灵充盈，moon_power 判断月魂充盈；PDF 也提到部分门派资源在不同门派/体态下含义不同。", "/cast [sun_power] 生死劫\n/cast [moon_power] 净世破魔击"),
        new MacroRuleSection("技能/奇穴", "skill 和 noskill 只支持技能数字 ID；last_skill 只能判定宏中最后一次可成功释放的技能逻辑，不判断手动打出的技能，PDF 不推荐常用。", "/cast [skill:17054] 西楚悲歌\n/cast [noskill:5955] 云飞玉皇\n/cast [last_skill~=钟灵毓秀] 钟灵毓秀"),
        new MacroRuleSection("充能与 CD", "skill_energy 判断充能技能当前层数，max 表示最大能量数；skill_notin_cd 判断技能是否不在调息中。", "/cast [skill_energy:盾飞>=2] 盾飞\n/cast [skill_notin_cd:战八方] 撼如雷"),
        new MacroRuleSection("目标 Buff", "tbuff、tnobuff、tbufftime 对目标生效，但只能判断自己加到目标上的增益或减益。", "/cast [tbuff:流血] 龙牙\n/cast [tnobuff:流血] 龙吟\n/cast [tbufftime:流血<2] 龙吟"),
        new MacroRuleSection("目标与环境", "npclevel 可判断目标 NPC 强度等级，6 为 boss；nearby_enemy 判断自身 3 尺内敌人数量；yaoxing 判断药性点数。", "/cast [npclevel=6] 闹须弥\n/cast [nearby_enemy>2] 风来吴山\n/cast [yaoxing<-2] 川乌射罔"),
        new MacroRuleSection("本工具边界", "宏库是本地库存：导入/手写/编辑都只动库文件，不碰游戏。要把宏用到角色上，用右键复制宏文本后进游戏粘贴，或用备份器的覆盖流程。", "右键宏 → 复制宏文本")
    };

    // ===== 左侧筛选（门派 + 标签叠加，AND 关系） =====

    [ObservableProperty]
    private MacroBankFilterKind filterKind = MacroBankFilterKind.All;

    [ObservableProperty]
    private SectDashboardCardViewModel? selectedBankSectCard;

    public int TotalMacroCount => _document.Items.Count;
    public int GeneralMacroCount => _document.Items.Count(item => string.IsNullOrWhiteSpace(item.SectTag));

    // ===== 右侧：库 / 导入 切换 =====

    [ObservableProperty]
    private bool isImportMode;

    public Visibility BankListVisibility => IsImportMode ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ImportVisibility => IsImportMode ? Visibility.Visible : Visibility.Collapsed;

    // ===== 导入浏览（账号/门派视角 + 角色卡） =====

    [ObservableProperty]
    private MacroPresetBrowserMode browserMode = MacroPresetBrowserMode.Sect;

    [ObservableProperty]
    private SectDashboardCardViewModel? selectedMacroSectCard;

    [ObservableProperty]
    private AccountDashboardCardViewModel? selectedMacroAccountCard;

    [ObservableProperty]
    private CharacterDashboardCardViewModel? selectedMacroSourceCard;

    public Visibility MacroSectCardsVisibility => BrowserMode == MacroPresetBrowserMode.Sect ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MacroAccountCardsVisibility => BrowserMode == MacroPresetBrowserMode.Account ? Visibility.Visible : Visibility.Collapsed;

    // ===== 编辑器 =====

    [ObservableProperty]
    private MacroBankItemViewModel? selectedBankItem;

    [ObservableProperty]
    private MacroBankFolderViewModel? selectedApplyBankFolder;

    [ObservableProperty]
    private MacroBankFolderViewModel? selectedEditorBankFolder;

    [ObservableProperty]
    private MacroBankItemViewModel? selectedEditorBankItem;

    [ObservableProperty]
    private MacroEditorEntryViewModel? editorEntry;

    public ObservableCollection<SectChoiceViewModel> EditorSectChoices { get; } = new();

    /// <summary>编辑器里的标签勾选面板：全部标签都在这，勾上表示"这条宏挂这个标签"，可以多选。</summary>
    public ObservableCollection<TagChoiceViewModel> EditorTagChoices { get; } = new();

    [ObservableProperty]
    private SectChoiceViewModel? selectedEditorSect;

    private Guid? _editingItemId;

    [ObservableProperty]
    private string macroEditorStatus = "在宏库里双击一个宏开始编辑，或点 + 新建。";

    [ObservableProperty]
    private string statusMessage = "宏库：左边选门派/标签筛选，右边管理宏（可 Ctrl/Shift 多选）；导入可从任意角色抓宏入库。";

    public void SetContext(ProfileRecord? profile, IEnumerable<CharacterConfig> characters)
    {
        _profile = profile;
        Characters.Clear();
        foreach (var character in characters)
        {
            Characters.Add(character);
        }

        _document = profile is null ? MacroBankDocument.Empty() : _bankStore.Load(profile.Id);
        BuildEditorChoices();
        RebuildBankView();
        RebuildWorkspaceFolders();
        RebuildBrowserCards();
    }

    /// <summary>由视图的 ListBox.SelectionChanged 调用，同步当前 Ctrl/Shift 多选到的宏卡集合，
    /// 供右键菜单判断"批量操作"还是"单条操作"。</summary>
    public void SetSelectedBankItems(IReadOnlyList<MacroBankItemViewModel> items)
    {
        _selectedBankItems = items;
    }

    public IReadOnlyList<MacroBankItemViewModel> CurrentSelectedBankItems => _selectedBankItems;

    // ===== 筛选/视图重建 =====

    partial void OnFilterKindChanged(MacroBankFilterKind value)
    {
        if (value != MacroBankFilterKind.Sect)
        {
            SelectedBankSectCard = null;
        }

        RebuildFilteredItems();
    }

    partial void OnSelectedBankSectCardChanged(SectDashboardCardViewModel? value)
    {
        if (value is not null && FilterKind != MacroBankFilterKind.Sect)
        {
            FilterKind = MacroBankFilterKind.Sect;
        }

        RebuildFilteredItems();
    }

    partial void OnSelectedApplyBankFolderChanged(MacroBankFolderViewModel? value) =>
        RebuildWorkspaceItems(ApplyBankItems, value, null);

    partial void OnSelectedEditorBankFolderChanged(MacroBankFolderViewModel? value) =>
        RebuildWorkspaceItems(EditorBankItems, value, _editingItemId);

    partial void OnSelectedEditorBankItemChanged(MacroBankItemViewModel? value)
    {
        if (value is not null && value.Item.Id != _editingItemId)
        {
            LoadEditor(value.Item);
        }
    }

    [RelayCommand]
    private void ShowAllMacros() => FilterKind = MacroBankFilterKind.All;

    [RelayCommand]
    private void ShowGeneralMacros() => FilterKind = MacroBankFilterKind.General;

    private void RebuildBankView()
    {
        var selectedSect = SelectedBankSectCard?.Name;
        BankSectCards.Clear();
        foreach (var sectName in SectCatalog.DisplaySectOrder)
        {
            var family = SectCatalog.AllFamilies.FirstOrDefault(f => f.Name == sectName);
            if (family is null)
            {
                continue;
            }

            var card = new SectDashboardCardViewModel(family);
            card.Refresh(
                Characters.Count(character => CharacterBelongsToFamily(character, family)),
                _document.Items.Count(item => SectMatches(item.SectTag, family.Name)));
            BankSectCards.Add(card);
        }

        if (selectedSect is not null)
        {
            SelectedBankSectCard = BankSectCards.FirstOrDefault(card => string.Equals(card.Name, selectedSect, StringComparison.OrdinalIgnoreCase));
        }

        OnPropertyChanged(nameof(TotalMacroCount));
        OnPropertyChanged(nameof(GeneralMacroCount));
        RebuildTagFilterChoices();
        RebuildFilteredItems();
        RebuildWorkspaceFolders();
    }

    private void RebuildWorkspaceFolders()
    {
        var applyKey = FolderKey(SelectedApplyBankFolder);
        var editorKey = FolderKey(SelectedEditorBankFolder);
        var folders = BuildWorkspaceFolders();

        ApplyBankFolders.Clear();
        EditorBankFolders.Clear();
        foreach (var folder in folders)
        {
            ApplyBankFolders.Add(folder);
            EditorBankFolders.Add(folder);
        }

        SelectedApplyBankFolder = ApplyBankFolders.FirstOrDefault(item => FolderKey(item) == applyKey)
            ?? ApplyBankFolders.FirstOrDefault();
        SelectedEditorBankFolder = EditorBankFolders.FirstOrDefault(item => FolderKey(item) == editorKey)
            ?? EditorBankFolders.FirstOrDefault();
        RebuildWorkspaceItems(ApplyBankItems, SelectedApplyBankFolder, null);
        RebuildWorkspaceItems(EditorBankItems, SelectedEditorBankFolder, _editingItemId);
    }

    private IReadOnlyList<MacroBankFolderViewModel> BuildWorkspaceFolders()
    {
        var folders = new List<MacroBankFolderViewModel>
        {
            new(MacroBankFolderKind.All, "全部宏", null, "#9B9B96", _document.Items.Count),
            new(MacroBankFolderKind.General, "通用", null, "#9B9B96",
                _document.Items.Count(item => string.IsNullOrWhiteSpace(item.SectTag)))
        };
        foreach (var sectName in SectCatalog.DisplaySectOrder)
        {
            var family = SectCatalog.AllFamilies.FirstOrDefault(item => item.Name == sectName);
            if (family is null) continue;
            var count = _document.Items.Count(item => SectMatches(item.SectTag, family.Name));
            folders.Add(new MacroBankFolderViewModel(
                MacroBankFolderKind.Sect, family.Name, family.Name,
                SectColorScheme.Readable(family.Color), count));
        }
        return folders;
    }

    private void RebuildWorkspaceItems(
        ObservableCollection<MacroBankItemViewModel> target,
        MacroBankFolderViewModel? folder,
        Guid? selectedId)
    {
        target.Clear();
        IEnumerable<MacroBankItem> items = _document.Items;
        items = folder?.Kind switch
        {
            MacroBankFolderKind.General => items.Where(item => string.IsNullOrWhiteSpace(item.SectTag)),
            MacroBankFolderKind.Sect => items.Where(item => SectMatches(item.SectTag, folder.SectName)),
            _ => items
        };
        foreach (var item in items.OrderBy(item => item.SortOrder).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            target.Add(new MacroBankItemViewModel(item, TagsOf(item)));
        }

        if (ReferenceEquals(target, EditorBankItems))
        {
            SelectedEditorBankItem = target.FirstOrDefault(item => item.Item.Id == selectedId);
        }
    }

    private static string FolderKey(MacroBankFolderViewModel? folder) =>
        folder is null ? string.Empty : $"{folder.Kind}:{folder.SectName}";

    private void RebuildTagFilterChoices()
    {
        var selectedIds = TagFilterChoices.Where(choice => choice.IsSelected).Select(choice => choice.Id).ToHashSet();
        foreach (var choice in TagFilterChoices)
        {
            choice.PropertyChanged -= OnTagFilterChoiceChanged;
        }

        TagFilterChoices.Clear();
        foreach (var tag in _document.Tags)
        {
            var choice = new TagChoiceViewModel(tag.Id, tag.Name, tag.Color, selectedIds.Contains(tag.Id));
            choice.PropertyChanged += OnTagFilterChoiceChanged;
            TagFilterChoices.Add(choice);
        }
    }

    private void OnTagFilterChoiceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TagChoiceViewModel.IsSelected))
        {
            RebuildFilteredItems();
        }
    }

    private void RebuildFilteredItems()
    {
        var selectedId = SelectedBankItem?.Item.Id;
        FilteredBankItems.Clear();
        IEnumerable<MacroBankItem> items = _document.Items;
        items = FilterKind switch
        {
            MacroBankFilterKind.General => items.Where(item => string.IsNullOrWhiteSpace(item.SectTag)),
            MacroBankFilterKind.Sect when SelectedBankSectCard is not null =>
                items.Where(item => SectMatches(item.SectTag, SelectedBankSectCard.Name)),
            _ => items
        };

        var selectedTagIds = TagFilterChoices.Where(choice => choice.IsSelected).Select(choice => choice.Id).ToHashSet();
        if (selectedTagIds.Count > 0)
        {
            items = items.Where(item => item.TagIds.Any(selectedTagIds.Contains));
        }

        foreach (var item in items.OrderBy(item => item.SortOrder).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            FilteredBankItems.Add(new MacroBankItemViewModel(item, TagsOf(item)));
        }

        SelectedBankItem = FilteredBankItems.FirstOrDefault(vm => vm.Item.Id == selectedId);
        _selectedBankItems = Array.Empty<MacroBankItemViewModel>();
    }

    private IReadOnlyList<MacroBankTag> TagsOf(MacroBankItem item)
        => item.TagIds.Count == 0
            ? Array.Empty<MacroBankTag>()
            : _document.Tags.Where(tag => item.TagIds.Contains(tag.Id)).ToList();

    private int NextSortOrder()
        => _document.Items.Count == 0 ? 0 : _document.Items.Max(item => item.SortOrder) + 1;

    /// <summary>拖一张宏卡放到另一张上：把它从原位置挪走、插到目标那条现在所在的位置，
    /// 其余条目保持相对顺序，重新按新排列连续编号写回 SortOrder。</summary>
    public void ReorderItem(Guid draggedId, Guid targetId)
    {
        if (draggedId == targetId)
        {
            return;
        }

        var draggedIndex = _document.Items.FindIndex(item => item.Id == draggedId);
        if (draggedIndex < 0)
        {
            return;
        }

        var dragged = _document.Items[draggedIndex];
        _document.Items.RemoveAt(draggedIndex);
        var insertAt = _document.Items.FindIndex(item => item.Id == targetId);
        _document.Items.Insert(insertAt < 0 ? _document.Items.Count : insertAt, dragged);

        for (var i = 0; i < _document.Items.Count; i++)
        {
            _document.Items[i] = _document.Items[i] with { SortOrder = i };
        }

        SaveDocument();
        RebuildBankView();
    }

    /// <summary>拖一个标签 chip 放到另一个上：直接重排 `_document.Tags` 这个 List 本身的顺序——
    /// 筛选行/编辑器面板都是按这个 List 的顺序原样展示，不需要额外的 SortOrder 字段。</summary>
    public void ReorderTag(Guid draggedId, Guid targetId)
    {
        if (draggedId == targetId)
        {
            return;
        }

        var draggedIndex = _document.Tags.FindIndex(tag => tag.Id == draggedId);
        if (draggedIndex < 0)
        {
            return;
        }

        var dragged = _document.Tags[draggedIndex];
        _document.Tags.RemoveAt(draggedIndex);
        var insertAt = _document.Tags.FindIndex(tag => tag.Id == targetId);
        _document.Tags.Insert(insertAt < 0 ? _document.Tags.Count : insertAt, dragged);

        SaveDocument();
        BuildEditorChoices();
        RebuildBankView();
    }

    /// <summary>标签筛选 chip 点击：不按 Ctrl = 单选（点已经是唯一选中的那个会清空筛选，其余点击都
    /// 变成"只选它"）；按住 Ctrl = 累加/去掉这一个，其它保持不动。跟编辑器里"一条宏可以挂多个标签"
    /// 是不同的交互场景，那边始终自由多选，不受这条规则影响。</summary>
    public void SetTagFilterSelection(Guid tagId, bool additive)
    {
        if (additive)
        {
            var target = TagFilterChoices.FirstOrDefault(choice => choice.Id == tagId);
            if (target is not null)
            {
                target.IsSelected = !target.IsSelected;
            }

            return;
        }

        var wasSoleSelection = TagFilterChoices.Count(choice => choice.IsSelected) == 1
            && TagFilterChoices.FirstOrDefault(choice => choice.IsSelected)?.Id == tagId;
        foreach (var choice in TagFilterChoices)
        {
            choice.IsSelected = !wasSoleSelection && choice.Id == tagId;
        }
    }

    // ===== 导入 =====

    [RelayCommand]
    private void BeginImport()
    {
        IsImportMode = true;
        StatusMessage = "选择一个角色，把它 custom.dat 里的宏导入宏库（自动按角色门派归类）。";
    }

    [RelayCommand]
    private void CancelImport() => IsImportMode = false;

    partial void OnIsImportModeChanged(bool value)
    {
        OnPropertyChanged(nameof(BankListVisibility));
        OnPropertyChanged(nameof(ImportVisibility));
    }

    [RelayCommand]
    private void ShowMacroSectView() => BrowserMode = MacroPresetBrowserMode.Sect;

    [RelayCommand]
    private void ShowMacroAccountView() => BrowserMode = MacroPresetBrowserMode.Account;

    partial void OnBrowserModeChanged(MacroPresetBrowserMode value)
    {
        OnPropertyChanged(nameof(MacroSectCardsVisibility));
        OnPropertyChanged(nameof(MacroAccountCardsVisibility));
        RebuildMacroCharacterCards();
    }

    partial void OnSelectedMacroSectCardChanged(SectDashboardCardViewModel? value)
    {
        if (BrowserMode == MacroPresetBrowserMode.Sect)
        {
            RebuildMacroCharacterCards();
        }
    }

    partial void OnSelectedMacroAccountCardChanged(AccountDashboardCardViewModel? value)
    {
        if (BrowserMode == MacroPresetBrowserMode.Account)
        {
            RebuildMacroCharacterCards();
        }
    }

    [RelayCommand]
    private void ImportSelectedCharacter()
    {
        if (_profile is null || SelectedMacroSourceCard is null)
        {
            MessageBox.Show("请先选择一个来源角色。", "无法导入", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var character = SelectedMacroSourceCard.Character;
        if (!_macroService.CanExtractFromCharacter(character.CharacterPath))
        {
            MessageBox.Show("这个角色没有可读的宏（缺少 custom.dat，可能开了服务器同步）。", "无法导入", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var snapshot = _macroService.ExtractFromCharacter(character.CharacterPath);
            var entries = _macroService.ParseEntries(snapshot);
            var family = SectCatalog.GetFamilyForCharacter(character.Sect, character.Kungfu, character.SectTag);
            var added = 0;
            var skipped = 0;
            foreach (var entry in entries)
            {
                var duplicate = IsDuplicateMacro(_document.Items, entry, family.Name);
                if (duplicate)
                {
                    skipped++;
                    continue;
                }

                _document.Items.Add(new MacroBankItem(
                    2, Guid.NewGuid(), _profile.Id,
                    string.IsNullOrWhiteSpace(entry.Name) ? $"{character.CharacterName} #{entry.Index}" : entry.Name,
                    entry.Description, entry.Command, entry.Icon,
                    family.Name, family.Color, Array.Empty<Guid>(), character.Key,
                    DateTime.Now, DateTime.Now, NextSortOrder()));
                added++;
            }

            SaveDocument();
            _repository.AddLog("Info", $"宏库导入：{character.DisplayName} → 新增 {added} 个（跳过重复 {skipped}）");
            StatusMessage = $"已从 {character.CharacterName} 导入 {added} 个宏（跳过重复 {skipped} 个），归入门派：{family.Name}。";
            IsImportMode = false;
            RebuildBankView();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "导入失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal static bool IsDuplicateMacro(
        IEnumerable<MacroBankItem> existingItems,
        GameMacroEntry incoming,
        string? sectTag) =>
        existingItems.Any(item =>
            string.Equals(item.SectTag, sectTag, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.Name, incoming.Name, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.Command, incoming.Command, StringComparison.Ordinal));

    // ===== 应用到角色（从宏库拖宏到角色卡上，写进 custom.dat） =====

    /// <summary>
    /// 把宏库里的一个或多个宏应用到目标角色：**合并进**目标已有宏，不清空目标其它宏
    /// （同名覆盖、异名追加）。写 custom.dat 前先关游戏检查 + 自动完整快照，可回滚。
    /// </summary>
    public void ApplyMacrosToCharacter(IReadOnlyList<MacroBankItemViewModel> macros, CharacterConfig target)
    {
        if (macros.Count == 0)
        {
            return;
        }

        if (_processGuard.IsGameRunning())
        {
            MessageBox.Show("检测到剑网3正在运行。请关闭游戏后再写入宏。", "禁止写入", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!_macroService.CanExtractFromCharacter(target.CharacterPath))
        {
            MessageBox.Show("目标角色缺少可读的 custom.dat（可能还没登录生成，或开了服务器同步），无法写入宏。", "无法应用", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var names = string.Join("、", macros.Select(macro => macro.Item.Name));
        var answer = MessageBox.Show(
            $"把 {macros.Count} 个宏应用到角色：\n{target.DisplayName}\n\n宏：{names}\n\n会合并进该角色已有的宏（同名覆盖、其它保留）。写入前自动完整备份目标角色，可回滚。继续？",
            "应用宏到角色",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var existing = _macroService.ParseEntries(_macroService.ExtractFromCharacter(target.CharacterPath)).ToList();
            foreach (var macro in macros)
            {
                var incoming = new GameMacroEntry(0, macro.Item.Name, macro.Item.Description, macro.Item.Command, macro.Item.Icon, "{}");
                var index = string.IsNullOrWhiteSpace(macro.Item.Name)
                    ? -1
                    : existing.FindIndex(entry => string.Equals(entry.Name, macro.Item.Name, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    // 同名覆盖：保留目标那条的 RawEntry（含技能栏绑定等额外字段），只换名字/命令/说明/图标。
                    existing[index] = existing[index] with
                    {
                        Name = incoming.Name,
                        Description = incoming.Description,
                        Command = incoming.Command,
                        Icon = incoming.Icon
                    };
                }
                else
                {
                    existing.Add(incoming);
                }
            }

            var snapshot = _macroService.CreateSnapshotFromEntries(existing);

            if (_profile is not null)
            {
                _lastMacroApplySnapshot = _backupService.CreateAutoSnapshot(
                    _profile, target, $"应用宏到角色前自动快照（{macros.Count} 个宏）");
                _lastMacroApplyTarget = target;
                RollbackLastMacroApplyCommand.NotifyCanExecuteChanged();
            }

            _macroService.RestoreToCharacter(target.CharacterPath, snapshot);
            _repository.AddLog("Info", $"应用宏到角色：{names} -> {target.DisplayName}");
            StatusMessage = $"已把 {macros.Count} 个宏应用到 {target.CharacterName}（已合并、可从备份回滚）。";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"{ex.Message}\n\n如果操作前已生成快照，可在备份器里回滚目标角色。", "应用失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "应用宏到角色失败。";
        }
    }

    private bool CanRollbackLastMacroApply() =>
        _lastMacroApplySnapshot is not null && _lastMacroApplyTarget is not null
        && File.Exists(_lastMacroApplySnapshot.PackagePath);

    [RelayCommand(CanExecute = nameof(CanRollbackLastMacroApply))]
    private void RollbackLastMacroApply()
    {
        if (_profile is null || _lastMacroApplySnapshot is null || _lastMacroApplyTarget is null) return;
        if (_processGuard.IsGameRunning())
        {
            MessageBox.Show("检测到剑网3正在运行。请关闭游戏后再回滚宏。", "禁止写入", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var answer = MessageBox.Show(
            $"把 {_lastMacroApplyTarget.CharacterName} 的宏回滚到最近一次应用前状态？",
            "回滚宏应用", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            _backupService.CreateAutoSnapshot(_profile, _lastMacroApplyTarget, "宏应用回滚前自动快照");
            _backupService.RestoreBackup(
                _lastMacroApplySnapshot.PackagePath,
                _lastMacroApplyTarget,
                [ConfigModule.Macros]);
            StatusMessage = $"已回滚 {_lastMacroApplyTarget.CharacterName} 的宏。";
            _lastMacroApplySnapshot = null;
            _lastMacroApplyTarget = null;
            RollbackLastMacroApplyCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "回滚失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ===== 库操作：单条（编辑/复制/删除/改门派/改标签） =====

    [RelayCommand]
    private void AddNewMacro()
    {
        BeginNewMacro();
        EditRequested?.Invoke();
    }

    [RelayCommand]
    private void BeginNewMacro()
    {
        if (_profile is null) return;
        _editingItemId = null;
        SelectedEditorBankItem = null;
        var familyName = SelectedEditorBankFolder?.Kind == MacroBankFolderKind.Sect
            ? SelectedEditorBankFolder.SectName : null;
        var family = SectCatalog.AllFamilies.FirstOrDefault(item => item.Name == familyName);
        EditorEntry = new MacroEditorEntryViewModel(new GameMacroEntry(
            1, family is null ? "新宏" : $"{family.Name} 新宏", string.Empty, "/cast 技能名", 0, "{}"));
        SelectedEditorSect = EditorSectChoices.FirstOrDefault(item => item.FamilyName == family?.Name)
            ?? EditorSectChoices.FirstOrDefault();
        EditorTagChoices.Clear();
        foreach (var tag in _document.Tags)
        {
            EditorTagChoices.Add(new TagChoiceViewModel(tag.Id, tag.Name, tag.Color, false));
        }
        MacroEditorStatus = "正在新建宏；保存前不会写入宏库。";
    }

    public void EditItem(MacroBankItemViewModel item)
    {
        SelectedEditorBankItem = EditorBankItems.FirstOrDefault(vm => vm.Item.Id == item.Item.Id) ?? item;
        LoadEditor(item.Item);
        EditRequested?.Invoke();
    }

    public void DuplicateItem(MacroBankItemViewModel item)
    {
        var copy = item.Item with
        {
            Id = Guid.NewGuid(),
            Name = item.Item.Name + " 副本",
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now,
            SortOrder = NextSortOrder()
        };
        _document.Items.Add(copy);
        SaveDocument();
        RebuildBankView();
        StatusMessage = $"已创建副本：{copy.Name}";
    }

    public void DeleteItem(MacroBankItemViewModel item)
    {
        if (MessageBox.Show($"删除宏“{item.Item.Name}”？", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        DeleteItemCore(item.Item.Id);
        SaveDocument();
        RebuildBankView();
        StatusMessage = $"已删除宏：{item.Item.Name}";
    }

    public void CopyItemText(MacroBankItemViewModel item)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetText(item.Item.Command);
                StatusMessage = $"已复制宏文本：{item.Item.Name}";
                return;
            }
            catch
            {
                Thread.Sleep(30);
            }
        }

        StatusMessage = "复制失败：剪贴板被其它程序占用。";
    }

    public void SetItemSect(MacroBankItemViewModel item, string? familyName)
    {
        var family = familyName is null ? null : SectCatalog.AllFamilies.FirstOrDefault(f => f.Name == familyName);
        UpdateItem(item.Item.Id, record => record with
        {
            SectTag = family?.Name,
            SectColor = family?.Color,
            UpdatedAt = DateTime.Now
        });
        StatusMessage = family is null ? $"已把“{item.Item.Name}”改为通用宏。" : $"已把“{item.Item.Name}”归入 {family.Name}。";
    }

    public void ToggleItemTag(MacroBankItemViewModel item, Guid tagId, bool assign)
    {
        UpdateItem(item.Item.Id, record =>
        {
            var tagIds = record.TagIds.ToList();
            if (assign && !tagIds.Contains(tagId))
            {
                tagIds.Add(tagId);
            }
            else if (!assign)
            {
                tagIds.Remove(tagId);
            }

            return record with { TagIds = tagIds, UpdatedAt = DateTime.Now };
        });
    }

    // ===== 库操作：批量（Ctrl/Shift 多选后对右键菜单里选到的宏一次性生效） =====

    public void BatchDeleteItems(IReadOnlyList<MacroBankItemViewModel> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        if (MessageBox.Show($"删除选中的 {items.Count} 个宏？", "批量删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        foreach (var item in items)
        {
            DeleteItemCore(item.Item.Id);
        }

        SaveDocument();
        RebuildBankView();
        StatusMessage = $"已批量删除 {items.Count} 个宏。";
    }

    public void BatchSetSect(IReadOnlyList<MacroBankItemViewModel> items, string? familyName)
    {
        if (items.Count == 0)
        {
            return;
        }

        var family = familyName is null ? null : SectCatalog.AllFamilies.FirstOrDefault(f => f.Name == familyName);
        foreach (var item in items)
        {
            var index = _document.Items.FindIndex(candidate => candidate.Id == item.Item.Id);
            if (index >= 0)
            {
                _document.Items[index] = _document.Items[index] with
                {
                    SectTag = family?.Name,
                    SectColor = family?.Color,
                    UpdatedAt = DateTime.Now
                };
            }
        }

        SaveDocument();
        RebuildBankView();
        StatusMessage = family is null
            ? $"已把 {items.Count} 个宏改为通用宏。"
            : $"已把 {items.Count} 个宏归入 {family.Name}。";
    }

    public void BatchToggleTag(IReadOnlyList<MacroBankItemViewModel> items, Guid tagId, bool assign)
    {
        if (items.Count == 0)
        {
            return;
        }

        foreach (var item in items)
        {
            var index = _document.Items.FindIndex(candidate => candidate.Id == item.Item.Id);
            if (index < 0)
            {
                continue;
            }

            var tagIds = _document.Items[index].TagIds.ToList();
            if (assign && !tagIds.Contains(tagId))
            {
                tagIds.Add(tagId);
            }
            else if (!assign)
            {
                tagIds.Remove(tagId);
            }

            _document.Items[index] = _document.Items[index] with { TagIds = tagIds, UpdatedAt = DateTime.Now };
        }

        SaveDocument();
        RebuildBankView();
        var tagName = _document.Tags.FirstOrDefault(t => t.Id == tagId)?.Name ?? "标签";
        StatusMessage = assign
            ? $"已给 {items.Count} 个宏加上标签「{tagName}」。"
            : $"已从 {items.Count} 个宏移除标签「{tagName}」。";
    }

    private void DeleteItemCore(Guid id)
    {
        _document.Items.RemoveAll(candidate => candidate.Id == id);
        if (_editingItemId == id)
        {
            _editingItemId = null;
            EditorEntry = null;
            MacroEditorStatus = "该宏已删除。";
        }
    }

    private void UpdateItem(Guid id, Func<MacroBankItem, MacroBankItem> update)
    {
        var index = _document.Items.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            return;
        }

        _document.Items[index] = update(_document.Items[index]);
        SaveDocument();
        RebuildBankView();
    }

    // ===== 标签管理 =====

    public IReadOnlyList<MacroBankTag> Tags => _document.Tags;

    [RelayCommand]
    private void CreateTag()
    {
        var name = Views.InputDialog.Ask("新建标签", "输入标签名称", "");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var color = TagPalette[_document.Tags.Count % TagPalette.Length];
        _document.Tags.Add(new MacroBankTag(Guid.NewGuid(), name.Trim(), color));
        SaveDocument();
        BuildEditorChoices();
        RebuildBankView();
        StatusMessage = $"已新建标签：{name.Trim()}";
    }

    public void RenameTag(Guid tagId)
    {
        var index = _document.Tags.FindIndex(t => t.Id == tagId);
        if (index < 0)
        {
            return;
        }

        var name = Views.InputDialog.Ask("重命名标签", "输入新名称", _document.Tags[index].Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _document.Tags[index] = _document.Tags[index] with { Name = name.Trim() };
        SaveDocument();
        BuildEditorChoices();
        RebuildBankView();
    }

    public void SetTagColor(Guid tagId, string color)
    {
        var index = _document.Tags.FindIndex(t => t.Id == tagId);
        if (index < 0)
        {
            return;
        }

        _document.Tags[index] = _document.Tags[index] with { Color = color };
        SaveDocument();
        BuildEditorChoices();
        RebuildBankView();
    }

    public void DeleteTag(Guid tagId)
    {
        var tag = _document.Tags.FirstOrDefault(t => t.Id == tagId);
        if (tag is null)
        {
            return;
        }

        if (MessageBox.Show($"删除标签“{tag.Name}”？已经打了这个标签的宏不会被删除，只是摘掉这个标签。", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        for (var i = 0; i < _document.Items.Count; i++)
        {
            if (_document.Items[i].TagIds.Contains(tag.Id))
            {
                _document.Items[i] = _document.Items[i] with { TagIds = _document.Items[i].TagIds.Where(id => id != tag.Id).ToList() };
            }
        }

        _document.Tags.Remove(tag);
        SaveDocument();
        BuildEditorChoices();
        RebuildBankView();
    }

    public static IReadOnlyList<string> TagColors => TagPalette;

    // ===== 编辑器 =====

    private void LoadEditor(MacroBankItem item)
    {
        _editingItemId = item.Id;
        EditorEntry = new MacroEditorEntryViewModel(new GameMacroEntry(1, item.Name, item.Description, item.Command, item.Icon, "{}"));
        SelectedEditorSect = EditorSectChoices.FirstOrDefault(choice => string.Equals(choice.FamilyName, item.SectTag, StringComparison.OrdinalIgnoreCase))
            ?? EditorSectChoices.FirstOrDefault();

        EditorTagChoices.Clear();
        foreach (var tag in _document.Tags)
        {
            EditorTagChoices.Add(new TagChoiceViewModel(tag.Id, tag.Name, tag.Color, item.TagIds.Contains(tag.Id)));
        }

        MacroEditorStatus = $"正在编辑：{item.Name}（保存写回宏库）";
    }

    [RelayCommand]
    private void SaveBankEdit()
    {
        if (_profile is null || EditorEntry is null)
        {
            MacroEditorStatus = "没有正在编辑的宏；先在宏库里双击一个，或点 + 新建。";
            return;
        }

        var family = SelectedEditorSect?.FamilyName is null
            ? null
            : SectCatalog.AllFamilies.FirstOrDefault(f => f.Name == SelectedEditorSect.FamilyName);
        var tagIds = EditorTagChoices.Where(choice => choice.IsSelected).Select(choice => choice.Id).ToList();
        if (_editingItemId is null)
        {
            var item = new MacroBankItem(
                2, Guid.NewGuid(), _profile.Id,
                string.IsNullOrWhiteSpace(EditorEntry.Name) ? "新宏" : EditorEntry.Name.Trim(),
                EditorEntry.Description.Trim(), EditorEntry.Command.Trim(), EditorEntry.Icon,
                family?.Name, family?.Color, tagIds, null,
                DateTime.Now, DateTime.Now, NextSortOrder());
            _document.Items.Add(item);
            _editingItemId = item.Id;
            SaveDocument();
            RebuildBankView();
        }
        else
        {
            UpdateItem(_editingItemId.Value, record => record with
            {
                Name = string.IsNullOrWhiteSpace(EditorEntry.Name) ? record.Name : EditorEntry.Name.Trim(),
                Description = EditorEntry.Description.Trim(),
                Command = EditorEntry.Command.Trim(),
                Icon = EditorEntry.Icon,
                SectTag = family?.Name,
                SectColor = family?.Color,
                TagIds = tagIds,
                UpdatedAt = DateTime.Now
            });
        }
        _repository.AddLog("Info", $"宏库编辑：{EditorEntry.Name}");
        MacroEditorStatus = $"已保存到宏库：{EditorEntry.Name}";
    }

    private void BuildEditorChoices()
    {
        var currentSect = SelectedEditorSect?.FamilyName;
        EditorSectChoices.Clear();
        EditorSectChoices.Add(new SectChoiceViewModel("通用（不属于门派）", null, "#9B9B96"));
        foreach (var sectName in SectCatalog.DisplaySectOrder)
        {
            var family = SectCatalog.AllFamilies.FirstOrDefault(f => f.Name == sectName);
            if (family is not null)
            {
                EditorSectChoices.Add(new SectChoiceViewModel(family.Name, family.Name, family.Color));
            }
        }

        SelectedEditorSect = EditorSectChoices.FirstOrDefault(choice => string.Equals(choice.FamilyName, currentSect, StringComparison.OrdinalIgnoreCase))
            ?? EditorSectChoices.FirstOrDefault();

        // 编辑器里的标签勾选面板随标签目录变化而重建；如果当前正在编辑一条宏，重新按它的 TagIds 勾选。
        var editingId = _editingItemId;
        var editingRecord = editingId is null ? null : _document.Items.FirstOrDefault(item => item.Id == editingId);
        EditorTagChoices.Clear();
        foreach (var tag in _document.Tags)
        {
            EditorTagChoices.Add(new TagChoiceViewModel(tag.Id, tag.Name, tag.Color, editingRecord?.TagIds.Contains(tag.Id) ?? false));
        }
    }

    // ===== 杂项 =====

    [RelayCommand]
    private void OpenMacroManual()
    {
        if (!File.Exists(MacroManualPath))
        {
            MessageBox.Show($"没有找到手册：\n{MacroManualPath}", "无法打开手册", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Process.Start(new ProcessStartInfo(MacroManualPath) { UseShellExecute = true });
    }

    private void SaveDocument()
    {
        if (_profile is not null)
        {
            _bankStore.Save(_profile.Id, _document);
        }
    }

    private void RebuildBrowserCards()
    {
        var selectedSect = SelectedMacroSectCard?.Name;
        var selectedAccount = SelectedMacroAccountCard?.Account;

        MacroSectCards.Clear();
        foreach (var sectName in SectCatalog.DisplaySectOrder)
        {
            var family = SectCatalog.AllFamilies.FirstOrDefault(f => f.Name == sectName);
            if (family is null)
            {
                continue;
            }

            var card = new SectDashboardCardViewModel(family);
            card.Refresh(
                Characters.Count(character => CharacterBelongsToFamily(character, family)),
                _document.Items.Count(item => SectMatches(item.SectTag, family.Name)));
            MacroSectCards.Add(card);
        }

        MacroAccountCards.Clear();
        foreach (var account in Characters
                     .Select(character => character.Account)
                     .Where(account => !string.IsNullOrWhiteSpace(account))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(account => account))
        {
            var accountCharacters = Characters.Where(character => string.Equals(character.Account, account, StringComparison.OrdinalIgnoreCase)).ToList();
            var card = new AccountDashboardCardViewModel(account);
            card.Refresh(accountCharacters.Select(character => character.Server).Distinct(StringComparer.OrdinalIgnoreCase).Count(), accountCharacters.Count);
            MacroAccountCards.Add(card);
        }

        SelectedMacroSectCard = MacroSectCards.FirstOrDefault(card => string.Equals(card.Name, selectedSect, StringComparison.OrdinalIgnoreCase))
            ?? MacroSectCards.FirstOrDefault(card => card.CharacterCount > 0)
            ?? MacroSectCards.FirstOrDefault();
        SelectedMacroAccountCard = MacroAccountCards.FirstOrDefault(card => string.Equals(card.Account, selectedAccount, StringComparison.OrdinalIgnoreCase))
            ?? MacroAccountCards.FirstOrDefault();
        RebuildMacroCharacterCards();
    }

    private void RebuildMacroCharacterCards()
    {
        var selectedSource = SelectedMacroSourceCard?.Character.Key;
        IEnumerable<CharacterConfig> characters = Characters;
        if (BrowserMode == MacroPresetBrowserMode.Sect && SelectedMacroSectCard is not null)
        {
            characters = characters.Where(character => CharacterBelongsToFamily(character, SelectedMacroSectCard.Family));
        }
        else if (BrowserMode == MacroPresetBrowserMode.Account && SelectedMacroAccountCard is not null)
        {
            characters = characters.Where(character => string.Equals(character.Account, SelectedMacroAccountCard.Account, StringComparison.OrdinalIgnoreCase));
        }

        MacroCharacterCards.Clear();
        foreach (var character in characters.OrderBy(character => character.Server).ThenBy(character => character.CharacterName))
        {
            MacroCharacterCards.Add(new CharacterDashboardCardViewModel(character));
        }

        SelectedMacroSourceCard = MacroCharacterCards.FirstOrDefault(card => string.Equals(card.Character.Key, selectedSource, StringComparison.OrdinalIgnoreCase))
            ?? MacroCharacterCards.FirstOrDefault();
    }

    private static bool CharacterBelongsToFamily(CharacterConfig character, SectFamily family)
    {
        var current = SectCatalog.GetFamilyForCharacter(character.Sect, character.Kungfu, character.SectTag);
        return string.Equals(current.Name, family.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SectMatches(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left)
        && !string.IsNullOrWhiteSpace(right)
        && (left.Contains(right, StringComparison.OrdinalIgnoreCase)
            || right.Contains(left, StringComparison.OrdinalIgnoreCase));
}
