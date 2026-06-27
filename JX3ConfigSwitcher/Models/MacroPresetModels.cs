using System;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Models;

public sealed record GameMacroSnapshot(
    int Version,
    DateTime CreatedAt,
    string LuaValueBase64,
    int MacroCount);

public sealed record GameMacroEntry(
    int Index,
    string Name,
    string Description,
    string Command,
    int Icon,
    string RawEntry);

public sealed record MacroPresetRecord(
    int Version,
    Guid Id,
    long ProfileId,
    string Name,
    string? SectTag,
    string? SectColor,
    string SourceCharacterKey,
    bool IncludesMacros,
    bool IncludesActionButtons,
    GameMacroSnapshot? Macros,
    SkillPlacementSnapshot? ActionButtons,
    DateTime CreatedAt)
{
    public string ModuleSummary => IncludesMacros && IncludesActionButtons
        ? "宏 + 技能/动作栏"
        : IncludesMacros ? "宏" : "技能/动作栏";
}
