using System;
using System.Collections.Generic;

namespace JX3ConfigSwitcher.Models;

/// <summary>宏库标签：纯组织用，可改名/改色，一条宏能挂多个。跟宏的门派归属是另一维度（筛选），互不影响。</summary>
public sealed record MacroBankTag(Guid Id, string Name, string Color);

/// <summary>
/// 宏库条目 = 一条独立的宏（名字 + 命令文本）。
/// 跟备份包里的"存档宏"不是一个东西：宏库是大库存，导入/手写/编辑都落这里；
/// SectTag 为 null 表示通用宏（不属于任何门派）。TagIds 可以是多个（不再是单一文件夹归属）。
/// </summary>
public sealed record MacroBankItem(
    int Version,
    Guid Id,
    long ProfileId,
    string Name,
    string Description,
    string Command,
    int Icon,
    string? SectTag,
    string? SectColor,
    IReadOnlyList<Guid> TagIds,
    string? SourceCharacterKey,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int SortOrder = 0);

/// <summary>整个宏库的落盘文档（每个 profile 一份 json）。Version 2 = 标签模型（取代 Version 1 的文件夹模型）。</summary>
public sealed record MacroBankDocument(
    int Version,
    List<MacroBankTag> Tags,
    List<MacroBankItem> Items)
{
    public static MacroBankDocument Empty() => new(2, new List<MacroBankTag>(), new List<MacroBankItem>());
}
