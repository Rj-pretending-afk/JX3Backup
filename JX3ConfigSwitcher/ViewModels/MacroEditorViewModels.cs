using CommunityToolkit.Mvvm.ComponentModel;
using JX3ConfigSwitcher.Models;

namespace JX3ConfigSwitcher.ViewModels;

public sealed partial class MacroEditorEntryViewModel : ObservableObject
{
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

    public GameMacroEntry ToEntry(int index) =>
        new(index, Name.Trim(), Description.Trim(), Command.Trim(), Icon, RawEntry);
}

public sealed record MacroRuleSection(string Title, string Body, string Example);
