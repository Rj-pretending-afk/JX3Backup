using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using JX3ConfigSwitcher.Models;

namespace JX3ConfigSwitcher.Services;

/// <summary>
/// 把 userpreferences.jx3dat（完整 dump）按内容分组解析/合并。
/// 地面真相（实测真实文件的 1000+ 顶层键）：剑网3 把按键绑定（Hotkey/*）、界面框体位置
/// （OnlineFrameAnchor/*）、显示/聊天设置（UISetting_* 等）全都塞在这一个 dump 里——
/// 不拆开的话，「界面布局 / 快捷键 / 显示聊天」这些勾选对 dump 内的内容完全不起作用。
/// 这里做的就是：恢复时若没勾"完整 dump"，从备份包里的 dump 抽出所勾模块对应的键组，
/// 合并写进目标角色的 dump（替换同组旧键，其余保持不动）。
/// </summary>
public static class UserPrefsSectionService
{
    // 键 → 模块的路由。ActionBar*/BarBind 永远归"技能/动作按钮"（由 SkillPlacementService 处理），
    // 这里绝不碰；宏在 custom.dat 里，与 dump 无关。
    // 注意真实 dump 里有两种键：带引号的 ["Hotkey/1"] 和裸标识符 Hotkey_Count（配套计数等），
    // 同一组的两种键必须一起走，否则目标会出现"键数组和计数对不上"的脏状态。
    private static readonly Regex KeyBindingsPattern = new(@"^Hotkey[/_]", RegexOptions.Compiled);
    private static readonly Regex UiLayoutPattern = new(@"^(OnlineFrameAnchor[/_]|HideActionBarBg[/_]|OpenActionBar[/_])", RegexOptions.Compiled);
    private static readonly Regex ActionOwnedPattern = new(@"^(ActionBar\d+_|BarBind_)", RegexOptions.Compiled);

    /// <summary>能按组合并的模块（其它模块跟 dump 无关）。</summary>
    public static readonly IReadOnlyList<ConfigModule> MergeableModules = new[]
    {
        ConfigModule.UiLayout,
        ConfigModule.KeyBindings,
        ConfigModule.DisplayChatAddon
    };

    public static ConfigModule? RouteKey(string key)
    {
        if (ActionOwnedPattern.IsMatch(key))
        {
            return null; // 技能/动作按钮领域，这里不管
        }

        if (KeyBindingsPattern.IsMatch(key))
        {
            return ConfigModule.KeyBindings;
        }

        if (UiLayoutPattern.IsMatch(key))
        {
            return ConfigModule.UiLayout;
        }

        // 其余一切（UISetting/GasField/ChatPanel/MiddleMap/QuestTrace/……）都算显示/聊天/插件。
        return ConfigModule.DisplayChatAddon;
    }

    /// <summary>
    /// 把 source dump 里属于 selectedModules 的键组合并进 target dump 文本：
    /// 先删掉 target 里同组的所有旧键（组内整体替换，防止残留过期键），再插入 source 的键。
    /// 返回合并后的完整 dump 文本。
    /// </summary>
    public static string MergeSections(string targetLua, string sourceLua, IReadOnlyCollection<ConfigModule> selectedModules)
    {
        var wanted = selectedModules.Where(MergeableModules.Contains).ToHashSet();
        if (wanted.Count == 0)
        {
            return targetLua;
        }

        var (targetPrefix, targetEntries, targetSuffix) = SplitTopLevel(targetLua);
        var (_, sourceEntries, _) = SplitTopLevel(sourceLua);

        bool InWantedGroup(string key)
        {
            var route = RouteKey(key);
            return route is not null && wanted.Contains(route.Value);
        }

        var kept = targetEntries.Where(entry => !InWantedGroup(entry.Key)).ToList();
        var incoming = sourceEntries.Where(entry => InWantedGroup(entry.Key)).ToList();

        var builder = new StringBuilder(targetPrefix);
        var first = true;
        foreach (var entry in kept.Concat(incoming))
        {
            if (!first)
            {
                builder.Append(',');
            }

            builder.Append(entry.Text);
            first = false;
        }

        builder.Append(targetSuffix);
        return builder.ToString();
    }

    /// <summary>source dump 里有没有任何属于这些模块的键（决定要不要走合并、要不要提示跳过）。</summary>
    public static bool HasSections(string sourceLua, IReadOnlyCollection<ConfigModule> selectedModules)
    {
        var wanted = selectedModules.Where(MergeableModules.Contains).ToHashSet();
        if (wanted.Count == 0)
        {
            return false;
        }

        var (_, entries, _) = SplitTopLevel(sourceLua);
        return entries.Any(entry =>
        {
            var route = RouteKey(entry.Key);
            return route is not null && wanted.Contains(route.Value);
        });
    }

    public readonly record struct TopLevelEntry(string Key, string Text);

    /// <summary>
    /// 把 `return { ["k1"]=v1, ["k2"]=v2, ... }` 按顶层逗号拆成条目。
    /// 手写扫描器：跟踪大括号深度和字符串状态（含转义），value 里嵌套表/含逗号的字符串都不会拆错——
    /// 这是正则做不到、而真实 dump 里确实存在的情况。
    /// </summary>
    public static (string Prefix, IReadOnlyList<TopLevelEntry> Entries, string Suffix) SplitTopLevel(string lua)
    {
        var open = lua.IndexOf('{');
        if (open < 0)
        {
            throw new InvalidOperationException("dump 不是可解析的 Lua 表（找不到起始大括号）。");
        }

        var close = lua.LastIndexOf('}');
        if (close <= open)
        {
            throw new InvalidOperationException("dump 不是可解析的 Lua 表（大括号未闭合）。");
        }

        var prefix = lua[..(open + 1)];
        var suffix = lua[close..];
        var body = lua[(open + 1)..close];

        var entries = new List<TopLevelEntry>();
        var depth = 0;
        var inString = false;
        var start = 0;

        void Flush(int end)
        {
            var text = body[start..end].Trim();
            if (text.Length == 0)
            {
                return;
            }

            // 两种真实存在的键形态：["Xxx/1"]=... 和裸标识符 Xxx_Count=...
            var keyMatch = Regex.Match(text, @"^\[""(?<k>[^""]*)""\]");
            if (!keyMatch.Success)
            {
                keyMatch = Regex.Match(text, @"^(?<k>[A-Za-z_][A-Za-z0-9_#]*)\s*=");
            }

            entries.Add(new TopLevelEntry(keyMatch.Success ? keyMatch.Groups["k"].Value : string.Empty, text));
        }

        for (var i = 0; i < body.Length; i++)
        {
            var c = body[i];
            if (inString)
            {
                if (c == '\\')
                {
                    i++; // 跳过转义字符
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    break;
                case ',' when depth == 0:
                    Flush(i);
                    start = i + 1;
                    break;
            }
        }

        Flush(body.Length);
        return (prefix, entries, suffix);
    }
}
