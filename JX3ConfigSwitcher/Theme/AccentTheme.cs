using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace JX3ConfigSwitcher.Theme;

// MenpaiPalette 在 JX3ConfigSwitcher 命名空间；这里显式限定，避免再加 using 造成循环观感。

/// <summary>
/// 门派主题色系统：把单一 accent 算成 AccentBrush + 4 个 wash 表面，发布到 Application 资源。
/// 所有用 DynamicResource 引用这些键的元素，切换门派时自动重绘（设计交接 §5）。
/// </summary>
public static class AccentTheme
{
    // Couchpotato Dashboard 暖色系 base（IMPLEMENTATION_SPEC.md §1.2）。
    private static readonly Color ShellBase = Rgb(0x26, 0x26, 0x24);
    private static readonly Color RailBase = Rgb(0x20, 0x1F, 0x1E);
    private static readonly Color CardBase = Rgb(0x30, 0x30, 0x2E);
    private static readonly Color GrooveBase = Rgb(0x1F, 0x1E, 0x1D);
    // 比 CardBase 再亮一档，用于「凹槽块被悬停时浮起」的表面（待确认卡等）。
    private static readonly Color RaisedBase = Rgb(0x3B, 0x3A, 0x38);

    // 默认强调色遵循设计系统：衍天宗。没有 Profile 或门派无法识别时也保持一致。
    public static readonly Color DefaultAccent = Rgb(0x7A, 0x5B, 0xD0);

    // 门派 UI 强调色微调表：绝大多数门派直接用自己的识别色（MenpaiPalette）当整站强调色；只有
    // 识别色不适合直接铺满界面时才在这里给一个"看得清、又不偏离门派色印象"的变体：
    //  - 苍云识别色 #1E212A 近黑，当强调色按钮/选中态会几乎看不见 -> 提到可辨认的玄铁蓝灰。
    //  - 霸刀 #6A47E0 跟衍天宗 #7A5BD0 都是蓝紫、切换 profile 时太接近 -> 霸刀往靛蓝挪一点区分。
    // 其余门派（含明教的暖橙识别色 #E2792C，跟默认暖橙够区分）都走 else 用识别色本身，不再回退
    // 暖橙——这正是之前"大部分门派颜色没实装"的原因。
    private static readonly IReadOnlyDictionary<string, Color> SectAccentTweaks = new Dictionary<string, Color>
    {
        ["苍云"] = Rgb(0x5A, 0x6B, 0x82),
        ["霸刀"] = Rgb(0x59, 0x3F, 0xD6),
    };

    /// <summary>门派名 -> 该门派做当前 Profile 时整站的 UI 强调色。默认就是门派自己的识别色
    /// （MenpaiPalette），只有识别色不适合铺满界面的少数门派走 SectAccentTweaks 的微调变体；
    /// 真的认不出门派（无 profile）才用默认暖橙。</summary>
    public static Color ResolveUiAccent(string? sectName)
    {
        if (string.IsNullOrWhiteSpace(sectName))
        {
            return DefaultAccent;
        }
        if (SectAccentTweaks.TryGetValue(sectName, out var tweak))
        {
            return tweak;
        }
        var menpai = System.Array.Find(JX3ConfigSwitcher.MenpaiPalette.All, m => m.Name == sectName);
        return menpai?.Color ?? DefaultAccent;
    }

    public static void Apply(Color accent)
    {
        var res = Application.Current?.Resources;
        if (res is null)
        {
            return;
        }

        res["AccentBrush"] = Frozen(accent);
        res["AccentTextBrush"] = Frozen(UseDarkText(accent) ? Colors.Black : Colors.White);
        res["PrimaryHueMidBrush"] = Frozen(accent);
        res["SecondaryHueMidBrush"] = Frozen(accent);
        res["SurfaceShellBrush"] = Frozen(Mix(accent, ShellBase, 0.10));
        res["SurfaceRailBrush"] = Frozen(Mix(accent, RailBase, 0.09));
        res["SurfaceCardBrush"] = Frozen(Mix(accent, CardBase, 0.07));
        res["SurfaceGrooveBrush"] = Frozen(Mix(accent, GrooveBase, 0.11));
        res["SurfaceRaisedBrush"] = Frozen(Mix(accent, RaisedBase, 0.12));
        res["AppBackground"] = Frozen(Mix(accent, ShellBase, 0.10));
        res["PanelBrush"] = Frozen(Mix(accent, CardBase, 0.07), 0xCC);
        res["PanelAltBrush"] = Frozen(Mix(accent, Rgb(0x34, 0x32, 0x2F), 0.07), 0xB8);
        res["InputBrush"] = Frozen(Mix(accent, GrooveBase, 0.11), 0xCC);
        res["InputHoverBrush"] = Frozen(Mix(accent, Rgb(0x3A, 0x37, 0x33), 0.18), 0xD6);
        res["LineBrush"] = Frozen(Mix(accent, Rgb(0x5A, 0x54, 0x4C), 0.15));
        res["LineStrongBrush"] = Frozen(Mix(accent, Rgb(0x78, 0x70, 0x64), 0.20));
        res["AccentSoftBrush"] = Frozen(accent, 0x80);
        res["DangerSoftBrush"] = Frozen(Rgb(0x2B, 0x1D, 0x20), 0x4A);
        res["ButtonSecondaryBrush"] = Frozen(Mix(accent, CardBase, 0.11)); // 工具栏灰按钮次级底（IMPLEMENTATION_SPEC.md §1.2）
    }

    /// <summary>color-mix(in srgb, accent aw, base) —— sRGB 空间逐通道线性混合。</summary>
    private static Color Mix(Color accent, Color baseColor, double accentWeight)
    {
        double bw = 1 - accentWeight;
        return Color.FromRgb(
            (byte)Math.Round(accent.R * accentWeight + baseColor.R * bw),
            (byte)Math.Round(accent.G * accentWeight + baseColor.G * bw),
            (byte)Math.Round(accent.B * accentWeight + baseColor.B * bw));
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    private static SolidColorBrush Frozen(Color c, byte? alpha = null)
    {
        if (alpha is not null)
        {
            c = Color.FromArgb(alpha.Value, c.R, c.G, c.B);
        }

        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static bool UseDarkText(Color c) =>
        (0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B) > 170;
}
