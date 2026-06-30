using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;
using System.Windows;

namespace JX3ConfigSwitcher.ViewModels;

public sealed partial class MacroPresetManagerViewModel : ObservableObject
{
    private const string MacroManualPath = @"C:\Users\R\Downloads\剑三宏命令完整参考手册.pdf";
    private readonly MacroPresetStore _store;
    private readonly GameMacroService _macroService;
    private readonly SkillPlacementService _skillPlacementService;
    private readonly BackupService _backupService;
    private readonly GameProcessGuard _processGuard;
    private readonly ProfileRepository _repository;
    private ProfileRecord? _profile;

    public MacroPresetManagerViewModel(
        MacroPresetStore store,
        GameMacroService macroService,
        SkillPlacementService skillPlacementService,
        BackupService backupService,
        GameProcessGuard processGuard,
        ProfileRepository repository)
    {
        _store = store;
        _macroService = macroService;
        _skillPlacementService = skillPlacementService;
        _backupService = backupService;
        _processGuard = processGuard;
        _repository = repository;
        SelectedSectOption = SectCatalog.Default;
    }

    public ObservableCollection<CharacterConfig> Characters { get; } = new();
    public ObservableCollection<MacroPresetRecord> Presets { get; } = new();
    public ObservableCollection<MacroEditorEntryViewModel> MacroEntries { get; } = new();
    public IReadOnlyList<SectOption> SectOptions => SectCatalog.All;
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
        new MacroRuleSection("本工具边界", "宏编辑器只修改已保存预设里的 g_Macro；应用到角色时才写 custom.dat，并且写入前会自动创建完整快照。动作栏仍由 ActionBar 预设单独处理。", "先保存预设，再应用到目标角色。")
    };

    [ObservableProperty]
    private CharacterConfig? sourceCharacter;

    [ObservableProperty]
    private CharacterConfig? targetCharacter;

    [ObservableProperty]
    private MacroPresetRecord? selectedPreset;

    [ObservableProperty]
    private MacroEditorEntryViewModel? selectedMacroEntry;

    [ObservableProperty]
    private SectOption? selectedSectOption;

    [ObservableProperty]
    private string presetName = string.Empty;

    [ObservableProperty]
    private bool includeMacros = true;

    [ObservableProperty]
    private bool canIncludeMacros;

    [ObservableProperty]
    private bool includeActionButtons = true;

    [ObservableProperty]
    private bool canIncludeActionButtons;

    [ObservableProperty]
    private string actionButtonAvailabilityText = "选择来源角色后检测 ActionBar。";

    [ObservableProperty]
    private string sourceBackupCapabilityText = "选择来源角色后检测本地可备份项目。";

    [ObservableProperty]
    private string statusMessage = "选择来源角色创建门派宏/动作栏预设。";

    [ObservableProperty]
    private string macroEditorStatus = "选择一个包含宏的预设后可编辑。";

    public void SetContext(ProfileRecord? profile, IEnumerable<CharacterConfig> characters)
    {
        var profileChanged = _profile?.Id != profile?.Id;
        var sourceKey = SourceCharacter?.Key;
        var targetKey = TargetCharacter?.Key;
        _profile = profile;
        if (profileChanged)
        {
            PresetName = string.Empty;
        }
        Characters.Clear();
        foreach (var character in characters)
        {
            Characters.Add(character);
        }

        SourceCharacter = Characters.FirstOrDefault(character => character.Key == sourceKey) ?? Characters.FirstOrDefault();
        TargetCharacter = Characters.FirstOrDefault(character => character.Key == targetKey)
            ?? Characters.FirstOrDefault(character => character.Key != SourceCharacter?.Key)
            ?? Characters.FirstOrDefault();
        ReloadPresets();
    }

    partial void OnSourceCharacterChanged(CharacterConfig? value)
    {
        if (value is null)
        {
            return;
        }

        SelectedSectOption = SectCatalog.Find(value.SectTag)
            ?? SectCatalog.Find(value.Kungfu)
            ?? SectCatalog.Find(value.Sect)
            ?? SectCatalog.Default;
        if (string.IsNullOrWhiteSpace(PresetName))
        {
            PresetName = string.IsNullOrWhiteSpace(value.SectTag) ? value.CharacterName : value.SectTag;
        }

        CanIncludeMacros = _macroService.CanExtractFromCharacter(value.CharacterPath);
        CanIncludeActionButtons = _skillPlacementService.CanExtractFromCharacter(value.CharacterPath);
        SourceBackupCapabilityText = BuildCapabilityText(CanIncludeMacros, CanIncludeActionButtons);
        ActionButtonAvailabilityText = CanIncludeActionButtons
            ? "技能/动作栏：已检测到 ActionBar，可单独保存摆放。"
            : "技能/动作栏：不可单独备份。通常是开启了服务器同步或该角色还没生成本地技能栏配置；请在游戏里关闭服务器同步后重新登录/调整一次技能栏。";
        if (!CanIncludeMacros)
        {
            IncludeMacros = false;
        }
        if (!CanIncludeActionButtons)
        {
            IncludeActionButtons = false;
        }
    }

    partial void OnSelectedPresetChanged(MacroPresetRecord? value)
    {
        if (value is null)
        {
            MacroEntries.Clear();
            SelectedMacroEntry = null;
            MacroEditorStatus = "选择一个包含宏的预设后可编辑。";
            return;
        }

        var matchingTarget = Characters.FirstOrDefault(character =>
            !string.Equals(character.Key, value.SourceCharacterKey, StringComparison.OrdinalIgnoreCase)
            && SectMatches(value.SectTag, character.SectTag));
        TargetCharacter = matchingTarget ?? TargetCharacter;
        LoadMacroEditor(value);
    }

    [RelayCommand]
    private void SavePreset()
    {
        if (_profile is null || SourceCharacter is null)
        {
            MessageBox.Show("请先选择 profile 和来源角色。", "无法保存", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!IncludeMacros && !IncludeActionButtons)
        {
            MessageBox.Show("当前来源角色没有可单独保存的宏或技能/动作栏。本地配置可能未生成，或相关设置正在使用服务器同步。", "无法保存", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var macros = IncludeMacros && CanIncludeMacros ? _macroService.ExtractFromCharacter(SourceCharacter.CharacterPath) : null;
            var actionButtons = IncludeActionButtons && CanIncludeActionButtons
                ? _skillPlacementService.ExtractFromCharacter(SourceCharacter.CharacterPath)
                : null;
            var preset = new MacroPresetRecord(
                1,
                Guid.NewGuid(),
                _profile.Id,
                string.IsNullOrWhiteSpace(PresetName) ? $"预设 {DateTime.Now:MM-dd HHmm}" : PresetName.Trim(),
                SelectedSectOption?.Tag,
                SelectedSectOption?.Color,
                SourceCharacter.Key,
                macros is not null,
                actionButtons is not null,
                macros,
                actionButtons,
                DateTime.Now);
            _store.Save(preset);
            _repository.AddLog("Info", $"创建宏/动作栏预设：{preset.Name}");
            ReloadPresets();
            SelectedPreset = Presets.FirstOrDefault(item => item.Id == preset.Id);
            StatusMessage = $"已保存：{preset.Name}（{preset.ModuleSummary}）";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "宏/动作栏预设保存失败。";
        }
    }

    [RelayCommand]
    private void ApplyPreset()
    {
        if (_profile is null || SelectedPreset is null || TargetCharacter is null)
        {
            MessageBox.Show("请选择预设和目标角色。", "无法应用", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_processGuard.IsGameRunning())
        {
            MessageBox.Show("检测到剑网3正在运行。请关闭游戏后再写入宏和动作栏。", "禁止写入", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var mismatch = !SectMatches(SelectedPreset.SectTag, TargetCharacter.SectTag);
        var warning = mismatch
            ? "\n\n门派/心法不匹配，仍可继续，但宏中的技能和动作栏位置可能不可用。"
            : string.Empty;
        var answer = MessageBox.Show(
            $"将“{SelectedPreset.Name}”应用到：\n{TargetCharacter.DisplayName}\n内容：{SelectedPreset.ModuleSummary}{warning}\n\n覆盖前会自动完整备份目标角色。继续？",
            "应用宏/动作栏预设",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _backupService.CreateAutoSnapshot(_profile, TargetCharacter, $"应用预设 {SelectedPreset.Name} 前自动快照");
            if (SelectedPreset.IncludesMacros && SelectedPreset.Macros is not null)
            {
                _macroService.RestoreToCharacter(TargetCharacter.CharacterPath, SelectedPreset.Macros);
            }

            if (SelectedPreset.IncludesActionButtons && SelectedPreset.ActionButtons is not null)
            {
                _skillPlacementService.RestoreToCharacter(TargetCharacter.CharacterPath, SelectedPreset.ActionButtons);
            }

            _repository.AddLog("Info", $"应用宏/动作栏预设：{SelectedPreset.Name} -> {TargetCharacter.DisplayName}");
            StatusMessage = $"已应用“{SelectedPreset.Name}”到 {TargetCharacter.CharacterName}。";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"{ex.Message}\n\n操作前快照已保留，可在备份/历史中回滚。", "应用失败", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusMessage = "宏/动作栏预设应用失败。";
        }
    }

    [RelayCommand]
    private void DeletePreset()
    {
        if (SelectedPreset is null)
        {
            return;
        }

        if (MessageBox.Show($"删除预设“{SelectedPreset.Name}”？", "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        _store.Delete(SelectedPreset);
        _repository.AddLog("Info", $"删除宏/动作栏预设：{SelectedPreset.Name}");
        ReloadPresets();
        StatusMessage = "预设已删除。";
    }

    [RelayCommand]
    private void AddMacro()
    {
        if (SelectedPreset is null)
        {
            MacroEditorStatus = "请先选择一个预设。";
            return;
        }

        var entry = new MacroEditorEntryViewModel(new GameMacroEntry(
            MacroEntries.Count + 1,
            $"新宏 {MacroEntries.Count + 1}",
            string.Empty,
            "/cast 技能名",
            0,
            "{}"));
        MacroEntries.Add(entry);
        SelectedMacroEntry = entry;
        MacroEditorStatus = "已新增宏，保存后才会写入预设。";
    }

    [RelayCommand]
    private void DeleteMacro()
    {
        if (SelectedMacroEntry is null)
        {
            return;
        }

        var index = MacroEntries.IndexOf(SelectedMacroEntry);
        MacroEntries.Remove(SelectedMacroEntry);
        RenumberMacroEntries();
        SelectedMacroEntry = MacroEntries.Count == 0
            ? null
            : MacroEntries[Math.Clamp(index, 0, MacroEntries.Count - 1)];
        MacroEditorStatus = "已移除宏，保存后才会写入预设。";
    }

    [RelayCommand]
    private void SaveMacroEdits()
    {
        if (SelectedPreset is null)
        {
            MacroEditorStatus = "请先选择一个预设。";
            return;
        }

        try
        {
            var entries = MacroEntries.Select((entry, index) => entry.ToEntry(index + 1)).ToArray();
            var snapshot = _macroService.CreateSnapshotFromEntries(entries);
            var updated = SelectedPreset with
            {
                IncludesMacros = true,
                Macros = snapshot
            };
            _store.Save(updated);
            _repository.AddLog("Info", $"编辑宏预设：{updated.Name}");
            var selectedId = updated.Id;
            ReloadPresets();
            SelectedPreset = Presets.FirstOrDefault(preset => preset.Id == selectedId);
            MacroEditorStatus = $"已保存 {snapshot.MacroCount} 个宏到“{updated.Name}”。";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "宏保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
            MacroEditorStatus = "宏保存失败，请检查命令文本。";
        }
    }

    [RelayCommand]
    private void ReloadMacroEditor()
    {
        if (SelectedPreset is not null)
        {
            LoadMacroEditor(SelectedPreset);
        }
    }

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

    private void ReloadPresets()
    {
        var selectedId = SelectedPreset?.Id;
        Presets.Clear();
        if (_profile is not null)
        {
            foreach (var preset in _store.Load(_profile.Id))
            {
                Presets.Add(preset);
            }
        }

        SelectedPreset = Presets.FirstOrDefault(preset => preset.Id == selectedId) ?? Presets.FirstOrDefault();
    }

    private void LoadMacroEditor(MacroPresetRecord preset)
    {
        MacroEntries.Clear();
        if (!preset.IncludesMacros || preset.Macros is null)
        {
            SelectedMacroEntry = null;
            MacroEditorStatus = "当前预设没有宏数据；可以新增宏后保存到该预设。";
            return;
        }

        try
        {
            foreach (var entry in _macroService.ParseEntries(preset.Macros))
            {
                MacroEntries.Add(new MacroEditorEntryViewModel(entry));
            }

            SelectedMacroEntry = MacroEntries.FirstOrDefault();
            MacroEditorStatus = $"已加载 {MacroEntries.Count} 个宏。";
        }
        catch (Exception ex)
        {
            SelectedMacroEntry = null;
            MacroEditorStatus = $"宏解析失败：{ex.Message}";
        }
    }

    private void RenumberMacroEntries()
    {
        for (var index = 0; index < MacroEntries.Count; index++)
        {
            MacroEntries[index].Index = index + 1;
        }
    }

    private static string BuildCapabilityText(bool canMacros, bool canActionButtons)
    {
        var available = new List<string>();
        var unavailable = new List<string>();
        if (canMacros)
        {
            available.Add("宏");
        }
        else
        {
            unavailable.Add("宏（缺少可读 custom.dat）");
        }

        if (canActionButtons)
        {
            available.Add("技能/动作栏");
        }
        else
        {
            unavailable.Add("技能/动作栏（缺少 ActionBar 本地数据）");
        }

        var availableText = available.Count == 0 ? "无" : string.Join("、", available);
        var unavailableText = unavailable.Count == 0 ? "无" : string.Join("、", unavailable);
        var suffix = unavailable.Count == 0
            ? "此角色的宏和技能栏数据都可单独保存。"
            : "不可备份项通常是开启了服务器同步、或该角色还没在本机生成本地配置；请进游戏关闭服务器同步后重新登录，并改动/保存一次对应设置。";
        return $"可单独备份：{availableText}\n不可单独备份：{unavailableText}\n{suffix}";
    }

    private static bool SectMatches(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left)
        && !string.IsNullOrWhiteSpace(right)
        && (left.Contains(right, StringComparison.OrdinalIgnoreCase)
            || right.Contains(left, StringComparison.OrdinalIgnoreCase));
}
