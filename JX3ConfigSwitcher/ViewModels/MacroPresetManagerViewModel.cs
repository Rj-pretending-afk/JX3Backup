using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;
using System.Windows;

namespace JX3ConfigSwitcher.ViewModels;

public sealed partial class MacroPresetManagerViewModel : ObservableObject
{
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
    public IReadOnlyList<SectOption> SectOptions => SectCatalog.All;

    [ObservableProperty]
    private CharacterConfig? sourceCharacter;

    [ObservableProperty]
    private CharacterConfig? targetCharacter;

    [ObservableProperty]
    private MacroPresetRecord? selectedPreset;

    [ObservableProperty]
    private SectOption? selectedSectOption;

    [ObservableProperty]
    private string presetName = string.Empty;

    [ObservableProperty]
    private bool includeMacros = true;

    [ObservableProperty]
    private bool includeActionButtons = true;

    [ObservableProperty]
    private string statusMessage = "选择来源角色创建门派宏/动作栏预设。";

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
    }

    partial void OnSelectedPresetChanged(MacroPresetRecord? value)
    {
        if (value is null)
        {
            return;
        }

        var matchingTarget = Characters.FirstOrDefault(character =>
            !string.Equals(character.Key, value.SourceCharacterKey, StringComparison.OrdinalIgnoreCase)
            && SectMatches(value.SectTag, character.SectTag));
        TargetCharacter = matchingTarget ?? TargetCharacter;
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
            MessageBox.Show("至少选择宏或技能/动作栏。", "无法保存", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var macros = IncludeMacros ? _macroService.ExtractFromCharacter(SourceCharacter.CharacterPath) : null;
            var actionButtons = IncludeActionButtons ? _skillPlacementService.ExtractFromCharacter(SourceCharacter.CharacterPath) : null;
            var preset = new MacroPresetRecord(
                1,
                Guid.NewGuid(),
                _profile.Id,
                string.IsNullOrWhiteSpace(PresetName) ? $"预设 {DateTime.Now:MM-dd HHmm}" : PresetName.Trim(),
                SelectedSectOption?.Tag,
                SelectedSectOption?.Color,
                SourceCharacter.Key,
                IncludeMacros,
                IncludeActionButtons,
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

    private static bool SectMatches(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left)
        && !string.IsNullOrWhiteSpace(right)
        && (left.Contains(right, StringComparison.OrdinalIgnoreCase)
            || right.Contains(left, StringComparison.OrdinalIgnoreCase));
}
