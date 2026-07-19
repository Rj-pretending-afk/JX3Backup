using System;
using System.Collections.Generic;
using System.Linq;

namespace JX3ConfigSwitcher.Services;

public sealed record SectOption(string Sect, string Kungfu, string Color)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Kungfu) ? Sect : $"{Sect} / {Kungfu}";
    public string Tag => DisplayName;
    public string ContrastText => DefaultContrastText(Color);

    public static string DefaultContrastText(string color) => UseDarkText(color) ? "#0F141B" : "#FFFFFF";

    private static bool UseDarkText(string color)
    {
        if (string.IsNullOrWhiteSpace(color) || color.Length < 7 || color[0] != '#')
        {
            return false;
        }

        try
        {
            var red = Convert.ToInt32(color.Substring(1, 2), 16);
            var green = Convert.ToInt32(color.Substring(3, 2), 16);
            var blue = Convert.ToInt32(color.Substring(5, 2), 16);
            var luminance = (red * 0.299) + (green * 0.587) + (blue * 0.114);
            return luminance > 150;
        }
        catch
        {
            return false;
        }
    }
}

public sealed record SectFamily(string Name, string Color, string Glyph)
{
    public string ContrastText => SectOption.DefaultContrastText(Color);

    /// <summary>门派卡文字/图标取色 = 门派本色的"对比色"版本：保持色相/饱和度、只把亮度抬到深色背景上够看清
    /// 的下限（<see cref="SectColorScheme.Readable"/>）。这样近黑门派（苍云）变成看得见的蓝灰、仍保留门派身份，
    /// 凌雪阁则保持血红——不再像旧的一刀切灰 #C7CDD6 那样把凌雪阁的红抹成灰白。
    /// 跟 <see cref="ContrastText"/>（判断该配黑字还是白字，用途不同）不是一回事，不要混用。</summary>
    public string ReadableColor => SectColorScheme.Readable(Color);
}

/// <summary>门派"对比色"配色：把任意门派色转成在深色卡片背景上一定看得清的版本。
/// 做法是保持色相与饱和度、只在亮度不足时抬到下限（HSL 的 L 提到 <see cref="LightnessFloor"/>），
/// 因此既修好"近黑门派看不见"（苍云 #1E212A），也不会把本就是深色但有色相的门派（凌雪阁血红 #C01A2E）
/// 错当成"太暗"抹成灰白。所有门派统一走这套，就是用户要的"门派色 + 对比色"。</summary>
public static class SectColorScheme
{
    // 深色卡片背景（约 #26262A）上，文字/描边够清晰的亮度下限。低于它就把 L 抬上来。
    // 0.62：苍云等近黑门派的字要在深卡上一眼看清，需要抬得高一些。
    private const double LightnessFloor = 0.62;

    public static string Readable(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length < 7 || hex[0] != '#')
        {
            return "#C7CDD6";
        }

        try
        {
            var r = Convert.ToInt32(hex.Substring(1, 2), 16) / 255.0;
            var g = Convert.ToInt32(hex.Substring(3, 2), 16) / 255.0;
            var b = Convert.ToInt32(hex.Substring(5, 2), 16) / 255.0;
            RgbToHsl(r, g, b, out var h, out var s, out var l);
            if (l >= LightnessFloor)
            {
                return hex;
            }

            HslToRgb(h, s, LightnessFloor, out var nr, out var ng, out var nb);
            return $"#{ToByte(nr):X2}{ToByte(ng):X2}{ToByte(nb):X2}";
        }
        catch
        {
            return "#C7CDD6";
        }
    }

    private static byte ToByte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);

    private static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2;
        if (Math.Abs(max - min) < 1e-9)
        {
            h = 0;
            s = 0;
            return;
        }

        var d = max - min;
        s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        if (Math.Abs(max - r) < 1e-9)
        {
            h = ((g - b) / d) + (g < b ? 6 : 0);
        }
        else if (Math.Abs(max - g) < 1e-9)
        {
            h = ((b - r) / d) + 2;
        }
        else
        {
            h = ((r - g) / d) + 4;
        }

        h /= 6;
    }

    private static void HslToRgb(double h, double s, double l, out double r, out double g, out double b)
    {
        if (s <= 0)
        {
            r = g = b = l;
            return;
        }

        var q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        var p = (2 * l) - q;
        r = HueToRgb(p, q, h + (1.0 / 3));
        g = HueToRgb(p, q, h);
        b = HueToRgb(p, q, h - (1.0 / 3));
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0)
        {
            t += 1;
        }

        if (t > 1)
        {
            t -= 1;
        }

        if (t < 1.0 / 6)
        {
            return p + ((q - p) * 6 * t);
        }

        if (t < 1.0 / 2)
        {
            return q;
        }

        if (t < 2.0 / 3)
        {
            return p + ((q - p) * ((2.0 / 3) - t) * 6);
        }

        return p;
    }
}

public static class SectCatalog
{
    public const int MaxSectPresetSlots = 6;

    // 注意：这个列表的下标会编码进已持久化的备份槽位号（GetSectSlotNumber = 100 + index*10 +
    // presetIndex，写进数据库和备份 zip 文件名），所以顺序不能随便改，否则会把老用户已有的备份错配
    // 到别的门派。IMPLEMENTATION_SPEC.md 要求的门派网格固定展示顺序在 DisplaySectOrder 里单独维护，
    // 只影响 UI 排布，不影响这里的下标。
    private static readonly IReadOnlyList<SectFamily> Families = new List<SectFamily>
    {
        new("天策", "#CC3D38", "枪"),
        new("万花", "#B57EDC", "花"),
        new("纯阳", "#3E92CC", "剑"),
        new("七秀", "#EC7FA9", "袖"),
        new("少林", "#C8922E", "禅"),
        new("藏剑", "#E0B12C", "锋"),
        new("丐帮", "#A87145", "酒"),
        new("明教", "#E2792C", "日"),
        new("五毒", "#7A3FB0", "蛊"),
        new("唐门", "#3457B5", "弩"),
        new("苍云", "#1E212A", "盾"),
        new("长歌", "#1FAE9C", "琴"),
        new("霸刀", "#6A47E0", "刀"),
        new("蓬莱", "#28B7D6", "伞"),
        new("凌雪阁", "#C01A2E", "影"),
        new("衍天宗", "#7A5BD0", "星"),
        new("药宗", "#5AC795", "药"),
        new("刀宗", "#4E9BC4", "刃"),
        new("万灵", "#F2C81F", "灵"),
        new("段氏", "#BFC6CE", "脉")
    };

    /// <summary>IMPLEMENTATION_SPEC.md §3.1 要求的门派网格固定展示顺序（仅用于 UI 排布，
    /// 不影响 <see cref="Families"/> 的下标/槽位号编码）。</summary>
    public static readonly IReadOnlyList<string> DisplaySectOrder = new List<string>
    {
        "纯阳", "万花", "少林", "七秀", "天策", "藏剑", "五毒", "唐门", "明教", "丐帮",
        "苍云", "长歌", "霸刀", "蓬莱", "凌雪阁", "衍天宗", "药宗", "刀宗", "万灵", "段氏"
    };

    private static readonly IReadOnlyList<SectOption> Options = new List<SectOption>
    {
        new("未知", "手动标记", "#2C9FB5"),
        new("万花", "花间游", "#B57EDC"),
        new("万花", "离经易道", "#B57EDC"),
        new("纯阳", "紫霞功", "#3E92CC"),
        new("纯阳", "太虚剑意", "#3E92CC"),
        new("少林", "易筋经", "#C8922E"),
        new("少林", "洗髓经", "#C8922E"),
        new("七秀", "冰心诀", "#EC7FA9"),
        new("七秀", "云裳心经", "#EC7FA9"),
        new("天策", "傲血战意", "#CC3D38"),
        new("天策", "铁牢律", "#CC3D38"),
        new("藏剑", "问水诀", "#E0B12C"),
        new("藏剑", "山居剑意", "#E0B12C"),
        new("五毒", "毒经", "#7A3FB0"),
        new("五毒", "补天诀", "#7A3FB0"),
        new("唐门", "惊羽诀", "#3457B5"),
        new("唐门", "天罗诡道", "#3457B5"),
        new("明教", "焚影圣诀", "#E2792C"),
        new("明教", "明尊琉璃体", "#E2792C"),
        new("丐帮", "笑尘诀", "#A87145"),
        new("苍云", "分山劲", "#1E212A"),
        new("苍云", "铁骨衣", "#1E212A"),
        new("长歌", "莫问", "#1FAE9C"),
        new("长歌", "相知", "#1FAE9C"),
        new("霸刀", "北傲诀", "#6A47E0"),
        new("蓬莱", "凌海诀", "#28B7D6"),
        new("凌雪阁", "隐龙诀", "#C01A2E"),
        new("衍天宗", "太玄经", "#7A5BD0"),
        new("药宗", "无方", "#5AC795"),
        new("药宗", "灵素", "#5AC795"),
        new("刀宗", "孤锋诀", "#4E9BC4"),
        new("万灵", "山海心诀", "#F2C81F"),
        new("段氏", "周天功", "#BFC6CE")
    };

    public static IReadOnlyList<SectOption> All => Options;

    public static IReadOnlyList<SectFamily> AllFamilies => Families;

    public static SectOption Default => Options[0];

    public static int GetSectSlotNumber(string sectName, int presetIndex)
    {
        if (presetIndex is < 1 or > MaxSectPresetSlots)
        {
            throw new ArgumentOutOfRangeException(nameof(presetIndex), $"门派预设编号必须在 1-{MaxSectPresetSlots}。");
        }

        var index = GetFamilyIndex(sectName);
        return 100 + (index * 10) + presetIndex;
    }

    public static SectFamily? FindFamily(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Families.FirstOrDefault(family => value.Contains(family.Name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>门派没扫出来时的中性回退：显示"未知门派"灰色，而不是硬套第一个门派(天策)。
    /// 之前套 Families[0] 会让"没扫到门派"的角色一律显示成天策红，看不出到底是真天策还是没扫到——
    /// 这就是用户看到"一堆天策"的原因。门派/心法/装分都来自茗伊插件数据，没装茗伊或没数据的角色扫不到。</summary>
    public static readonly SectFamily Unknown = new("未知门派", "#8A9099", "?");

    public static SectFamily GetFamilyForCharacter(string? sect, string? kungfu, string? sectTag)
    {
        return FindFamily(sect)
            ?? FindFamily(kungfu)
            ?? FindFamily(sectTag)
            ?? Unknown;
    }

    public static SectFamily? FindFamilyBySlotNumber(int slotNumber)
    {
        if (slotNumber < 100)
        {
            return null;
        }

        var index = (slotNumber - 100) / 10;
        return index >= 0 && index < Families.Count ? Families[index] : null;
    }

    private static int GetFamilyIndex(string sectName)
    {
        var index = Families.ToList().FindIndex(family => string.Equals(family.Name, sectName, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            throw new ArgumentException($"未知门派：{sectName}", nameof(sectName));
        }

        return index;
    }

    private static readonly IReadOnlyDictionary<int, string> ForceNames = new Dictionary<int, string>
    {
        [0] = "江湖",
        [1] = "少林",
        [2] = "万花",
        [3] = "天策",
        [4] = "纯阳",
        [5] = "七秀",
        [6] = "五毒",
        [7] = "唐门",
        [8] = "藏剑",
        [9] = "丐帮",
        [10] = "明教",
        [21] = "苍云",
        [22] = "长歌",
        [23] = "霸刀",
        [24] = "蓬莱",
        [25] = "凌雪阁",
        [211] = "衍天宗",
        [212] = "药宗",
        [213] = "刀宗",
        [214] = "万灵",
        [215] = "段氏"
    };

    private static readonly IReadOnlyDictionary<int, string> KungfuNames = new Dictionary<int, string>
    {
        [10002] = "洗髓经",
        [10003] = "易筋经",
        [10014] = "紫霞功",
        [10015] = "太虚剑意",
        [10021] = "花间游",
        [10028] = "离经易道",
        [10026] = "傲血战意",
        [10062] = "铁牢律",
        [10080] = "云裳心经",
        [10081] = "冰心诀",
        [10144] = "问水诀",
        [10145] = "山居剑意",
        [10175] = "毒经",
        [10176] = "补天诀",
        [10224] = "惊羽诀",
        [10225] = "天罗诡道",
        [10242] = "焚影圣诀",
        [10243] = "明尊琉璃体",
        [10268] = "笑尘诀",
        [10389] = "铁骨衣",
        [10390] = "分山劲",
        [10447] = "莫问",
        [10448] = "相知",
        [10464] = "北傲诀",
        [10533] = "凌海诀",
        [10585] = "隐龙诀",
        [10615] = "太玄经",
        [10626] = "灵素",
        [10627] = "无方",
        [10698] = "孤锋诀",
        [10756] = "山海心诀",
        [10786] = "周天功",
        [10821] = "幽罗引"
    };

    public static SectOption? Find(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Options.FirstOrDefault(option =>
            EqualsToken(option.Tag, value)
            || EqualsToken(option.Kungfu, value)
            || EqualsToken(option.Sect, value));
    }

    public static SectOption? FindByColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return null;
        }

        return Options.FirstOrDefault(option => EqualsToken(option.Color, color));
    }

    public static SectOption? FindByKungfuId(int? kungfuId)
    {
        if (kungfuId is null || !KungfuNames.TryGetValue(kungfuId.Value, out var name))
        {
            return null;
        }

        return Find(name);
    }

    public static string? GetSectByForceId(int? forceId)
    {
        return forceId is not null && ForceNames.TryGetValue(forceId.Value, out var name)
            ? name
            : null;
    }

    public static SectOption? DetectFromText(string text)
    {
        var kungfu = Options
            .Where(option => !string.IsNullOrWhiteSpace(option.Kungfu))
            .FirstOrDefault(option => text.Contains(option.Kungfu, StringComparison.OrdinalIgnoreCase));
        if (kungfu is not null)
        {
            return kungfu;
        }

        return Options
            .Where(option => option.Sect != "未知")
            .FirstOrDefault(option => text.Contains(option.Sect, StringComparison.OrdinalIgnoreCase));
    }

    private static bool EqualsToken(string left, string right)
    {
        return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
