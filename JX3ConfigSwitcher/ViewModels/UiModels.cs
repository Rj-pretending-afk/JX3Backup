using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.ViewModels;

public enum DashboardBrowserMode
{
    Account,
    Sect
}

public enum DashboardBrowserStage
{
    Accounts,
    Servers,
    Sects,
    Characters
}

public sealed partial class SlotViewModel : ObservableObject
{
    public SlotViewModel(int number)
    {
        Number = number;
        Name = $"保存档 {number:00}";
    }

    public int Number { get; }

    [ObservableProperty]
    private string name;

    [ObservableProperty]
    private SaveKind kind = SaveKind.CharacterSpecific;

    [ObservableProperty]
    private string? characterKey;

    [ObservableProperty]
    private string? sectTag;

    [ObservableProperty]
    private string sectColor = "#4CC9F0";

    [ObservableProperty]
    private bool hasData;

    [ObservableProperty]
    private bool isFavorite;

    [ObservableProperty]
    private bool isMatched;

    [ObservableProperty]
    private bool isAddSlot;

    public string NumberText => Number.ToString("00");
    public string KindText => Kind is SaveKind.AutoSnapshot ? "自动快照" : "手动保存";
    public string FavoriteText => IsFavorite ? "★" : "☆";
    public string MatchText => IsMatched ? "匹配" : string.Empty;
    public string SlotStatusText => IsAddSlot ? "+ 新增预设" : HasData ? "已保存" : "空预设";

    public void Apply(SaveSlotRecord record)
    {
        Name = record.Name;
        Kind = record.Kind;
        CharacterKey = record.CharacterKey;
        SectTag = record.SectTag;
        SectColor = string.IsNullOrWhiteSpace(record.SectColor) ? "#4CC9F0" : record.SectColor;
        IsFavorite = record.IsFavorite;
        HasData = true;
        IsAddSlot = false;
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(FavoriteText));
        OnPropertyChanged(nameof(SlotStatusText));
    }

    public void SetMatched(bool value)
    {
        IsMatched = value;
        OnPropertyChanged(nameof(MatchText));
    }

    partial void OnIsFavoriteChanged(bool value)
    {
        OnPropertyChanged(nameof(FavoriteText));
    }

    partial void OnHasDataChanged(bool value)
    {
        OnPropertyChanged(nameof(SlotStatusText));
    }

    partial void OnIsAddSlotChanged(bool value)
    {
        OnPropertyChanged(nameof(SlotStatusText));
    }
}

/// <summary>「未分类回滚」列表里的一张备份卡：包一层 BackupVersionRecord，给出可直接显示/拖拽的字段。</summary>
public sealed class BackupLibraryItemViewModel
{
    public BackupLibraryItemViewModel(BackupVersionRecord record)
    {
        Id = record.Id;
        SlotNumber = record.SlotNumber;
        CreatedAt = record.CreatedAt;
        Modules = record.ModuleSummary;
        Note = record.Note;
        CharacterName = ExtractCharacterName(record.SourcePath);
    }

    public long Id { get; }
    public int SlotNumber { get; }
    public DateTime CreatedAt { get; }
    public string Modules { get; }
    public string Note { get; }
    public string CharacterName { get; }

    public string DateText => CreatedAt.ToString("yyyy-MM-dd HH:mm");
    public string Title => string.IsNullOrWhiteSpace(CharacterName) ? $"保存档 {SlotNumber:00}" : CharacterName;
    public string Subtitle => string.IsNullOrWhiteSpace(Modules) ? DateText : $"{DateText} · {Modules}";

    private static string ExtractCharacterName(string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return string.Empty;
        }

        return sourcePath
            .Replace('/', '\\')
            .TrimEnd('\\')
            .Split('\\')
            .LastOrDefault(segment => !string.IsNullOrWhiteSpace(segment)) ?? string.Empty;
    }
}

public sealed partial class ModuleChoiceViewModel : ObservableObject
{
    public ModuleChoiceViewModel(ModuleChoice choice)
    {
        Module = choice.Module;
        Name = choice.Name;
        Description = choice.Description;
        IsSelected = choice.IsSelected;
        IsHighRisk = choice.IsHighRisk;
    }

    public ConfigModule Module { get; }
    public string Name { get; }
    public string Description { get; }
    public bool IsHighRisk { get; }

    [ObservableProperty]
    private bool isSelected;
}

public sealed partial class SectDashboardCardViewModel : ObservableObject
{
    public SectDashboardCardViewModel(SectFamily family)
    {
        Family = family;
    }

    public SectFamily Family { get; }
    public string Name => Family.Name;
    public string Color => Family.Color;
    public string Glyph => Family.Glyph;
    public string IconPathData => SectIconStore.GetPathData(Name);
    public string ContrastText => Family.ContrastText;
    public string ReadableColor => Family.ReadableColor;

    [ObservableProperty]
    private int characterCount;

    [ObservableProperty]
    private int presetCount;

    public string CountText => $"{CharacterCount} 角色 · {PresetCount} 预设";

    public void Refresh(int characterCount, int presetCount)
    {
        CharacterCount = characterCount;
        PresetCount = presetCount;
        OnPropertyChanged(nameof(CountText));
    }
}

public sealed partial class AccountDashboardCardViewModel : ObservableObject
{
    public AccountDashboardCardViewModel(string account)
    {
        Account = account;
    }

    public string Account { get; }

    [ObservableProperty]
    private int serverCount;

    [ObservableProperty]
    private int characterCount;

    public string Summary => $"{ServerCount} 区服 · {CharacterCount} 角色";

    public void Refresh(int serverCount, int characterCount)
    {
        ServerCount = serverCount;
        CharacterCount = characterCount;
        OnPropertyChanged(nameof(Summary));
    }
}

public sealed partial class ServerDashboardCardViewModel : ObservableObject
{
    public ServerDashboardCardViewModel(string account, string server)
    {
        Account = account;
        Server = server;
    }

    public string Account { get; }
    public string Server { get; }

    [ObservableProperty]
    private int characterCount;

    public string Summary => $"{CharacterCount} 角色";

    public void Refresh(int characterCount)
    {
        CharacterCount = characterCount;
        OnPropertyChanged(nameof(Summary));
    }
}

public sealed partial class CharacterDashboardCardViewModel : ObservableObject
{
    public CharacterDashboardCardViewModel(CharacterConfig character)
    {
        Character = character;
        Family = SectCatalog.GetFamilyForCharacter(character.Sect, character.Kungfu, character.SectTag);
    }

    // 多选：勾上后可以跟同样勾上的角色一起批量删除/归档/恢复。Changed 时通知外面重算"选中了几个"。
    [ObservableProperty]
    private bool isChecked;

    public event System.Action? CheckedChanged;

    partial void OnIsCheckedChanged(bool value) => CheckedChanged?.Invoke();

    public CharacterConfig Character { get; }
    public SectFamily Family { get; }
    public string CharacterName => Character.CharacterName;
    public string Account => Character.Account;
    public string Server => Character.Server;
    public string SectTag => string.IsNullOrWhiteSpace(Character.SectTag) ? Family.Name : Character.SectTag;
    public string Color => Family.Color;

    /// <summary>门派对比色：近黑门派(苍云)抬亮到看得清、仍保留门派身份；卡片文字/描边用它，
    /// 这样门派视角下苍云卡不再是一团黑。见 <see cref="SectFamily.ReadableColor"/>。</summary>
    public string ReadableColor => Family.ReadableColor;
    public string ContrastText => Family.ContrastText;
    public string Glyph => Family.Glyph;
    public string IconPathData => SectIconStore.GetPathData(Family.Name);
    public string EquipmentText => Character.EquipmentScore is null ? "装分未知" : $"装分 {Character.EquipmentScore}";
}

public sealed partial class HostAccountViewModel : ObservableObject
{
    public HostAccountViewModel(BackupHostAccountRecord record)
    {
        Account = record.Account;
        ProfileName = record.ProfileName ?? "未分配";
        RoleCount = record.RoleCount;
        ArchivedCount = record.ArchivedCount;
    }

    public string Account { get; }
    public string ProfileName { get; }
    public int RoleCount { get; }
    public int ArchivedCount { get; }
    public string Summary => $"{RoleCount} 角色 · {ArchivedCount} 归档";
}

public sealed partial class HostRoleViewModel : ObservableObject
{
    public HostRoleViewModel(BackupHostRoleRecord record)
    {
        CharacterKey = record.CharacterKey;
        Account = record.Account;
        Server = record.Server;
        CharacterName = record.CharacterName;
        Sect = string.IsNullOrWhiteSpace(record.Sect) ? "未知" : record.Sect;
        Kungfu = string.IsNullOrWhiteSpace(record.Kungfu) ? "手动标记" : record.Kungfu;
        EquipmentScore = record.EquipmentScore?.ToString() ?? "-";
        ProfileName = record.ProfileName ?? "未分配";
        IsArchived = record.IsArchived;
        HasProfileOverride = record.HasProfileOverride;
    }

    public string CharacterKey { get; }
    public string Account { get; }
    public string Server { get; }
    public string CharacterName { get; }
    public string Sect { get; }
    public string Kungfu { get; }
    public string EquipmentScore { get; }
    public string ProfileName { get; }
    public bool HasProfileOverride { get; }
    public string AssignmentModeText => HasProfileOverride ? "角色独立" : "跟随账号";

    [ObservableProperty]
    private bool isArchived;

    public string ArchiveActionText => IsArchived ? "恢复" : "归档";

    partial void OnIsArchivedChanged(bool value)
    {
        OnPropertyChanged(nameof(ArchiveActionText));
    }
}
