using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace JX3ConfigSwitcher.Views;

/// <summary>把可用宽度向下取整成"整数张卡"的宽度（卡宽由 ConverterParameter 传入），配合 HorizontalAlignment=Center
/// 让 WrapPanel 里的固定宽度卡片按当前宽度能放几列就放几列、并整体居中（不会右边留一条空、看着偏左）。</summary>
public sealed class WrapCenterWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double available || available <= 0
            || !double.TryParse(parameter as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var tile) || tile <= 0)
        {
            return double.NaN;
        }

        var columns = Math.Max(1, (int)(available / tile));
        return columns * tile;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>取路径末尾一段（角色 userdata 路径的最后一层通常就是角色名），用于回滚历史里标出这条快照是哪个角色的。</summary>
public sealed class PathTailConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        var path = value as string;
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrWhiteSpace(name) ? path : name;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// 门派卡"动态布局"用：MultiBinding 两个值（Border 自己的 ActualWidth / ActualHeight），
/// 按宽高比判断这张卡此刻是横版还是竖版，返回对应布局那一半的 Visibility。
/// ConverterParameter = "Landscape" 或 "Portrait"，同一张卡上挂两份互斥布局，各自用
/// 这个转换器算一次，天然互斥（不用额外维护一个布尔属性）。
/// 门派预设格子用 UniformGrid，卡片宽度随窗口宽度/列数变化，是真的会在横竖之间切换的。
/// </summary>
public sealed class CardAspectVisibilityConverter : IMultiValueConverter
{
    // >1.24 算横版；<=1.24 算竖版。留一点余量，避免宽高接近 1:1 时来回抖动。
    private const double LandscapeThreshold = 1.24;

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not double width || values[1] is not double height || height <= 0)
        {
            return Visibility.Collapsed;
        }

        var isLandscape = width / height > LandscapeThreshold;
        var wantsLandscape = string.Equals(parameter as string, "Landscape", StringComparison.OrdinalIgnoreCase);
        return isLandscape == wantsLandscape ? Visibility.Visible : Visibility.Collapsed;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>把一个 "#RRGGBB" 颜色字符串转成指定 alpha 的 SolidColorBrush。
/// ConverterParameter 是 byte 的十六进制字符串，如 "0x1F"（12%）、"0x66"（40%）、"0x99"（60%）。</summary>
public sealed class AlphaBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string hex || string.IsNullOrWhiteSpace(hex))
        {
            return Brushes.Transparent;
        }

        var color = (Color)ColorConverter.ConvertFromString(hex);
        var alpha = ParseAlpha(parameter);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static byte ParseAlpha(object? parameter)
    {
        if (parameter is string s && !string.IsNullOrWhiteSpace(s))
        {
            var trimmed = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s;
            if (byte.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        return 0xFF;
    }
}

/// <summary>门派卡自身底色 = Mix(门派识别色, weight, #30302E)（IMPLEMENTATION_SPEC.md §3.1 "底
/// Mix(c, .07, #30302E)"），跟整站 accent 的 Mix 是两回事，不要混用。
/// ConverterParameter 是 0..1 的权重字符串。</summary>
public sealed class SectWashBrushConverter : IValueConverter
{
    private static readonly Color CardBase = Color.FromRgb(0x30, 0x30, 0x2E);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string hex || string.IsNullOrWhiteSpace(hex))
        {
            return Brushes.Transparent;
        }

        var color = (Color)ColorConverter.ConvertFromString(hex);
        var weight = parameter is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0.07;
        var mixed = Color.FromRgb(
            (byte)Math.Round((color.R * weight) + (CardBase.R * (1 - weight))),
            (byte)Math.Round((color.G * weight) + (CardBase.G * (1 - weight))),
            (byte)Math.Round((color.B * weight) + (CardBase.B * (1 - weight))));
        var brush = new SolidColorBrush(mixed);
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
