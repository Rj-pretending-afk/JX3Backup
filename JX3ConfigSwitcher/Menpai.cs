using System.Linq;
using System.Windows.Media;

namespace JX3ConfigSwitcher;

/// <summary>剑网3 门派及其代表色（用于 Profile 主题强调色）。</summary>
public sealed class Menpai
{
    public string Name { get; }
    public string Hex { get; }
    public Brush Brush { get; }

    public Menpai(string name, string hex)
    {
        Name = name;
        Hex = hex;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        Brush = brush;
    }

    public Color Color => ((SolidColorBrush)Brush).Color;
}

public static class MenpaiPalette
{
    public static readonly Menpai[] All =
    {
        new("纯阳", "#3E92CC"),
        new("万花", "#B57EDC"),
        new("少林", "#C8922E"),
        new("七秀", "#EC7FA9"),
        new("天策", "#CC3D38"),
        new("藏剑", "#E0B12C"),
        new("五毒", "#7A3FB0"),
        new("唐门", "#3457B5"),
        new("明教", "#E2792C"),
        new("丐帮", "#A87145"),
        new("苍云", "#5A6B82"),
        new("长歌", "#1FAE9C"),
        new("霸刀", "#593FD6"),
        new("蓬莱", "#28B7D6"),
        new("凌雪阁", "#C01A2E"),
        new("衍天宗", "#7A5BD0"),
        new("药宗", "#5AC795"),
        new("刀宗", "#4E9BC4"),
        new("万灵", "#F2C81F"),
        new("段氏", "#BFC6CE"),
    };

    /// <summary>默认门派色：衍天宗（没设置门派/新 Profile 时用它）。</summary>
    public static Menpai Default => All.FirstOrDefault(menpai => menpai.Name == "衍天宗") ?? All[0];

    /// <summary>
    /// 把角色的门派名解析成对应的门派色。容忍长短写法（游戏里可能是"凌雪"或"凌雪阁"），先精确匹配，
    /// 再前缀/包含匹配，都不中返回 null（调用方自己给个中性回退色）。
    /// </summary>
    public static Menpai? Resolve(string? sect)
    {
        if (string.IsNullOrWhiteSpace(sect))
        {
            return null;
        }

        var name = sect.Trim();
        return All.FirstOrDefault(menpai => menpai.Name == name)
            ?? All.FirstOrDefault(menpai => menpai.Name.StartsWith(name, System.StringComparison.Ordinal)
                || name.StartsWith(menpai.Name, System.StringComparison.Ordinal))
            ?? All.FirstOrDefault(menpai => menpai.Name.Contains(name, System.StringComparison.Ordinal)
                || name.Contains(menpai.Name, System.StringComparison.Ordinal));
    }
}
