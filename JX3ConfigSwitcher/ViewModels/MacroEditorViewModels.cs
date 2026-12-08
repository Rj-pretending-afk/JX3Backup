using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using JX3ConfigSwitcher.Models;

namespace JX3ConfigSwitcher.ViewModels;

public sealed partial class MacroEditorEntryViewModel : ObservableObject
{
    public const int CommandMaxLength = 128;

    public MacroEditorEntryViewModel(GameMacroEntry entry)
    {
        Index = entry.Index;
        Name = entry.Name;
        Description = entry.Description;
        Command = entry.Command;
        Icon = entry.Icon;
        RawEntry = entry.RawEntry;
    }

    public int Index { get; set; }

    public string RawEntry { get; }

    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    private string description = string.Empty;

    [ObservableProperty]
    private string command = string.Empty;

    [ObservableProperty]
    private int icon;

    public int CommandLength => CountGameCharacters(Command);

    public int CommandRemainingLength => Math.Max(0, CommandMaxLength - CommandLength);

    public string CommandLengthText => CommandLength <= CommandMaxLength
        ? $"{CommandLength} / {CommandMaxLength} （还可写 {CommandRemainingLength} 字）"
        : $"{CommandLength} / {CommandMaxLength} （超出 {CommandLength - CommandMaxLength} 字）";

    public bool IsCommandOverLimit => CommandLength > CommandMaxLength;

    public static int CountGameCharacters(string? value)
    {
        if (string.IsNullOrEmpty(value)) return 0;
        var length = 0;
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '\r' && index + 1 < value.Length && value[index + 1] == '\n') index++;
            length++;
        }
        return length;
    }

    public GameMacroEntry ToEntry(int index) =>
        new(index, Name.Trim(), Description.Trim(), Command.Trim(), Icon, RawEntry);

    partial void OnCommandChanged(string value)
    {
        OnPropertyChanged(nameof(CommandLength));
        OnPropertyChanged(nameof(CommandRemainingLength));
        OnPropertyChanged(nameof(CommandLengthText));
        OnPropertyChanged(nameof(IsCommandOverLimit));
    }
}

public sealed record MacroRuleSection(string Title, string Body, string Example);

/// <summary>宏库列表里的一张宏卡：包一层 MacroBankItem，附上它当前挂的标签（多个，用于卡片上的小色块列）。</summary>
public sealed class MacroBankItemViewModel
{
    public MacroBankItemViewModel(MacroBankItem item, IReadOnlyList<MacroBankTag> tags)
    {
        Item = item;
        Tags = tags;
    }

    public MacroBankItem Item { get; }
    public IReadOnlyList<MacroBankTag> Tags { get; }

    public string Name => Item.Name;
    public string SectDisplay => string.IsNullOrWhiteSpace(Item.SectTag) ? "通用" : Item.SectTag!;

    /// <summary>门派本色（身份色）：优先用条目存的色；没存就按门派名从门派表补回来（修好凌雪阁等
    /// 早期导入时没写色的宏——不再回退成灰白）。通用宏用中性灰。</summary>
    public string SectAccentColor
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Item.SectColor))
            {
                return Item.SectColor!;
            }

            return Services.SectCatalog.FindFamily(Item.SectTag)?.Color ?? "#9B9B96";
        }
    }

    /// <summary>卡片上文字/描边实际用的"对比色"：门派本色抬亮到深色背景上看得清的版本。
    /// 苍云等近黑门派因此可见，凌雪阁保持血红。跟主题色无关——每个门派的宏跟自己的门派色走。</summary>
    public string SectColor => Services.SectColorScheme.Readable(SectAccentColor);

    public string CommandPreview
    {
        get
        {
            var firstLine = (Item.Command ?? string.Empty)
                .Split('\n')
                .Select(line => line.Trim())
                .FirstOrDefault(line => line.Length > 0) ?? string.Empty;
            return firstLine.Length > 60 ? firstLine[..60] + "…" : firstLine;
        }
    }

    public string UpdatedText => Item.UpdatedAt.ToString("MM-dd HH:mm");
}

public enum MacroBankFolderKind
{
    All,
    General,
    Sect
}

/// <summary>应用页/编辑页左栏的宏库文件夹。两页各自保存选中项，不与宏库管理页同步。</summary>
public sealed record MacroBankFolderViewModel(
    MacroBankFolderKind Kind,
    string Name,
    string? SectName,
    string Color,
    int Count)
{
    public bool HasSectIcon => Kind == MacroBankFolderKind.Sect;
    public string IconPathData => HasSectIcon ? Services.SectIconStore.GetPathData(SectName ?? Name) : string.Empty;
    public string Glyph => Kind == MacroBankFolderKind.All ? "全" : Kind == MacroBankFolderKind.General ? "通" : string.Empty;
    public string ReadableColor => Services.SectColorScheme.Readable(Color);
}

/// <summary>编辑器里"门派归属"下拉的一项：FamilyName 为 null 表示通用。</summary>
public sealed record SectChoiceViewModel(string Display, string? FamilyName, string Color);

/// <summary>编辑器/左侧筛选里"标签"的一个可勾选项——同一个类型两处复用（编辑器里勾表示"这条宏挂这个标签"，
/// 左侧筛选里勾表示"按这个标签筛选"），语义不同但形状一样。</summary>
public sealed partial class TagChoiceViewModel : ObservableObject
{
    public TagChoiceViewModel(Guid id, string name, string color, bool selected)
    {
        Id = id;
        Name = name;
        Color = color;
        IsSelected = selected;
    }

    public Guid Id { get; }
    public string Name { get; }
    public string Color { get; }

    [ObservableProperty]
    private bool isSelected;
}
