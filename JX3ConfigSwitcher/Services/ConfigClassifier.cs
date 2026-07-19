using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using JX3ConfigSwitcher.Models;

namespace JX3ConfigSwitcher.Services;

public sealed class ConfigClassifier
{
    private static readonly string[] MacroTokens = { "macro", "宏" };
    private static readonly string[] ActionTokens = { "action", "skill", "shortcutbar", "hotbar", "quickslot", "技能", "快捷栏", "动作" };
    private static readonly string[] KeyTokens = { "key", "bind", "hotkey", "快捷键", "键位" };
    private static readonly string[] UiTokens = { "ui", "interface", "layout", "frame", "界面", "布局" };
    private static readonly string[] DisplayChatAddonTokens = { "chat", "display", "graphics", "addon", "plugin", "聊天", "显示", "插件", "画质" };

    public IReadOnlyList<ModuleChoice> GetDefaultChoices(SaveKind kind)
    {
        return GetDefaultChoices(includeHighRisk: kind is SaveKind.CharacterSpecific or SaveKind.AutoSnapshot);
    }

    public IReadOnlyList<ModuleChoice> GetDefaultChoices(bool includeHighRisk)
    {
        return new List<ModuleChoice>
        {
            new(ConfigModule.UiLayout, "界面布局", "窗口位置、界面布局和普通 UI 配置", true, false),
            new(ConfigModule.KeyBindings, "快捷键/键位", "hotkey 键位文件；不含技能栏摆放", true, false),
            new(ConfigModule.DisplayChatAddon, "显示/聊天/插件", "画质、聊天、插件等通用设置", true, false),
            new(ConfigModule.Macros, "宏", "高风险：覆盖宏（custom.dat 及其插件数据）", includeHighRisk, true),
            new(ConfigModule.ActionButtons, "技能/动作按钮", "高风险：ActionBar 技能摆放（合并写入）", includeHighRisk, true),
            new(ConfigModule.FullDump, "完整 dump", "高风险：完整 userpreferences，内含界面/按键/动作栏", includeHighRisk, true),
            new(ConfigModule.MingYiPlugin, "茗伊插件配置", "interface/my#data 各账户 config（不含缓存/聊天记录）", true, false),
            new(ConfigModule.JianXinPlugin, "剑心插件配置", "interface/JX#DATA 整个目录", true, false),
            new(ConfigModule.LuMingPlugin, "鹿鸣插件配置", "interface/lm#data 各账户 config（不含邮件记录）", true, false),
            new(ConfigModule.SgPlugin, "SG 插件数据", "interface/SG#data 原始数据；可完整备份恢复", true, false),
            new(ConfigModule.LocalGameSettings, "客户端画面/声音", "全局画面、窗口和声音设置；不备份登录账号", true, false)
        };
    }

    /// <summary>是不是备份/恢复过程自己产生的残留副本（时间戳 .bak、原子替换 .tmp）。
    /// 这类文件既不该进备份包，也不该在恢复时写回目标——否则宏/dump 的完整副本会
    /// 顶着"显示/聊天/插件"之类低风险分类被偷偷带过去。</summary>
    public static bool IsRestoreDebris(string relativePath)
    {
        var name = Path.GetFileName(relativePath);
        return name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
    }

    public ConfigModule Classify(string relativePath)
    {
        var normalized = StripDebrisSuffixes(relativePath.Replace('\\', '/').ToLowerInvariant());
        var fileName = Path.GetFileName(normalized);
        if (fileName is "userpreferences.jx3dat" or "userpreferencesasync.jx3dat")
        {
            return ConfigModule.FullDump;
        }

        // custom.dat 本体 + custom.dat.addon（插件侧的宏/自定义数据）都算宏——
        // 以前 custom.dat.addon 落到"显示/聊天/插件"，导致不勾宏也会把宏数据带过去。
        if (fileName.StartsWith("custom.dat", StringComparison.OrdinalIgnoreCase))
        {
            return ConfigModule.Macros;
        }

        // userpreferences/ 目录下的一切（.dump 及其它）都是完整 dump 域。
        if (normalized.Contains("/userpreferences/") || normalized.StartsWith("userpreferences/"))
        {
            return ConfigModule.FullDump;
        }

        if (ContainsAny(normalized, MacroTokens))
        {
            return ConfigModule.Macros;
        }

        if (ContainsAny(normalized, ActionTokens))
        {
            return ConfigModule.ActionButtons;
        }

        if (ContainsAny(normalized, KeyTokens))
        {
            return ConfigModule.KeyBindings;
        }

        if (ContainsAny(normalized, UiTokens))
        {
            return ConfigModule.UiLayout;
        }

        return ContainsAny(normalized, DisplayChatAddonTokens)
            ? ConfigModule.DisplayChatAddon
            : ConfigModule.DisplayChatAddon;
    }

    public bool IsHighRisk(ConfigModule module)
    {
        return module is ConfigModule.Macros or ConfigModule.ActionButtons or ConfigModule.FullDump;
    }

    /// <summary>剥掉尾部一层层的 ".时间戳.bak" / ".bak" / ".tmp" 残留后缀，
    /// 让老备份包里已经混进去的残留副本也能按它的本体正确分类（宏的 bak 就是宏）。</summary>
    private static string StripDebrisSuffixes(string path)
    {
        while (true)
        {
            if (path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            {
                path = path[..path.LastIndexOf('.')];
                continue;
            }

            // 掉一段纯数字的时间戳扩展名（custom.dat.20260620123008683 → custom.dat）
            var lastDot = path.LastIndexOf('.');
            if (lastDot > 0)
            {
                var ext = path[(lastDot + 1)..];
                if (ext.Length >= 8 && ext.All(char.IsDigit))
                {
                    path = path[..lastDot];
                    continue;
                }
            }

            return path;
        }
    }

    private static bool ContainsAny(string value, IEnumerable<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (value.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
