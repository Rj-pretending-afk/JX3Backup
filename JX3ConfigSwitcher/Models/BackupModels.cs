using System;
using System.Collections.Generic;

namespace JX3ConfigSwitcher.Models;

public enum SaveKind
{
    Universal,
    CharacterSpecific,
    AutoSnapshot
}

public enum ConfigModule
{
    UiLayout,
    KeyBindings,
    DisplayChatAddon,
    Macros,
    ActionButtons,
    FullDump,

    // 只能往后追加：枚举序号会被写进已有备份包的 manifest.json，重排会错配旧备份。
    /// <summary>茗伊插件配置（interface/my#data 各账户的 config，不含缓存/聊天记录）。</summary>
    MingYiPlugin,

    /// <summary>剑心插件配置（interface/JX#DATA 整个目录）。</summary>
    JianXinPlugin,

    /// <summary>鹿鸣插件配置（interface/lm#data 各账户的 config，不含邮件记录）。</summary>
    LuMingPlugin,

    /// <summary>SG 插件原始数据（当前加密格式无法展开，但可以完整备份恢复）。</summary>
    SgPlugin,

    /// <summary>客户端全局画面/声音设置（config.ini 会排除 Login 段）。</summary>
    LocalGameSettings
}

public sealed record ProfileRecord(
    long Id,
    string Name,
    DateTime CreatedAt);

public sealed record SaveSlotRecord(
    long Id,
    long ProfileId,
    int SlotNumber,
    string Name,
    SaveKind Kind,
    string? CharacterKey,
    string? SectTag,
    string? SectColor,
    bool IsFavorite,
    DateTime UpdatedAt);

public sealed record BackupVersionRecord(
    long Id,
    long ProfileId,
    int SlotNumber,
    SaveKind Kind,
    string PackagePath,
    string SourcePath,
    string Note,
    string ModuleSummary,
    bool ContainsDump,
    DateTime CreatedAt);

public sealed record OperationLogRecord(
    long Id,
    string Level,
    string Message,
    DateTime CreatedAt);

public sealed record CharacterConfig(
    string Account,
    string Server,
    string CharacterName,
    string CharacterPath,
    IReadOnlyList<string> DumpFiles,
    string? Sect = null,
    string? Kungfu = null,
    int? EquipmentScore = null)
{
    public string Key => $"{Account}/{Server}/{CharacterName}";
    public string DisplayName => $"{Account} / {Server} / {CharacterName}";
    public string SectTag => string.IsNullOrWhiteSpace(Kungfu)
        ? Sect ?? string.Empty
        : string.IsNullOrWhiteSpace(Sect)
            ? Kungfu
            : $"{Sect} / {Kungfu}";
}

public sealed record BackupFileEntry(
    string RelativePath,
    long Size,
    string Sha256,
    ConfigModule Module,
    bool IsHighRisk);

public sealed record BackupManifest(
    string AppName,
    string AppVersion,
    SaveKind Kind,
    long ProfileId,
    string ProfileName,
    int SlotNumber,
    string SlotName,
    string SourcePath,
    string? SourceCharacterKey,
    string? SectTag,
    string? SectColor,
    string MachineName,
    DateTime CreatedAt,
    IReadOnlyList<ConfigModule> IncludedModules,
    IReadOnlyList<ConfigModule> ExcludedModules,
    bool ContainsDump,
    IReadOnlyList<BackupFileEntry> Files,
    string Note,
    IReadOnlyList<string>? ScreenshotFiles = null);

public sealed record ModuleChoice(
    ConfigModule Module,
    string Name,
    string Description,
    bool IsSelected,
    bool IsHighRisk);
