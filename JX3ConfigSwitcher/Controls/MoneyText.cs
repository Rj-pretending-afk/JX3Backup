using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media.Imaging;

namespace JX3ConfigSwitcher.Controls;

public enum MoneySignMode
{
    None,
    Auto,
    Positive,
    Negative
}

public sealed class MoneyText : TextBlock
{
    private static readonly BitmapImage BrickIcon = LoadIcon("zhuan.png");
    private static readonly BitmapImage GoldIcon = LoadIcon("jin.png");

    private bool _ownsToolTip;

    public static readonly DependencyProperty AmountProperty = DependencyProperty.Register(
        nameof(Amount), typeof(decimal), typeof(MoneyText),
        new FrameworkPropertyMetadata(0m, FrameworkPropertyMetadataOptions.AffectsRender, OnDisplayPropertyChanged));

    public static readonly DependencyProperty SignModeProperty = DependencyProperty.Register(
        nameof(SignMode), typeof(MoneySignMode), typeof(MoneyText),
        new FrameworkPropertyMetadata(MoneySignMode.None, FrameworkPropertyMetadataOptions.AffectsRender, OnDisplayPropertyChanged));

    public decimal Amount
    {
        get => (decimal)GetValue(AmountProperty);
        set => SetValue(AmountProperty, value);
    }

    public MoneySignMode SignMode
    {
        get => (MoneySignMode)GetValue(SignModeProperty);
        set => SetValue(SignModeProperty, value);
    }

    public MoneyText()
    {
        Loaded += (_, _) => Rebuild();
    }

    private static void OnDisplayPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs _) =>
        ((MoneyText)sender).Rebuild();

    private void Rebuild()
    {
        Inlines.Clear();
        var absolute = decimal.Truncate(Math.Abs(Amount));
        var bricks = decimal.ToInt64(decimal.Floor(absolute / 10000m));
        var gold = absolute - bricks * 10000m;
        var sign = SignMode switch
        {
            MoneySignMode.Positive => "+",
            MoneySignMode.Negative => "-",
            MoneySignMode.Auto when Amount > 0 => "+",
            MoneySignMode.Auto when Amount < 0 => "-",
            _ => string.Empty
        };

        if (sign.Length > 0) Inlines.Add(new Run(sign));
        if (bricks > 0)
        {
            Inlines.Add(new Run(bricks.ToString("0", CultureInfo.InvariantCulture)));
            Inlines.Add(CreateIcon(BrickIcon, "砖"));
        }

        Inlines.Add(new Run(gold.ToString("0", CultureInfo.InvariantCulture)));
        Inlines.Add(CreateIcon(GoldIcon, "金"));
        // 只接管「自己写过的」Tooltip；调用方显式设过的不覆盖。
        if (ToolTip is null || _ownsToolTip)
        {
            ToolTip = $"{sign}{(bricks > 0 ? $"{bricks}砖" : string.Empty)}{gold:0}金";
            _ownsToolTip = true;
        }
    }

    private InlineUIContainer CreateIcon(BitmapImage source, string label)
    {
        var image = new Image
        {
            Source = source,
            // 只给高度、不给宽度：Stretch=Uniform 会按图片自身宽高比自动算宽度。
            // 原实现对两个图标都写死 25:18，换一套比例不同的图标就会被压变形。
            Stretch = System.Windows.Media.Stretch.Uniform,
            Margin = new Thickness(2, 0, 5, 0),
            ToolTip = label
        };
        // 绑定而不是取一次快照：FontSize 之后再变（响应式/DPI 缩放）图标也会跟着变。
        image.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(FontSize))
        {
            Source = this,
            Converter = IconHeightConverter.Instance
        });
        return new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Center };
    }

    /// <summary>字号 → 图标高度：0.95 倍并保证不小于 12，避免小字号下图标糊成一团。</summary>
    private sealed class IconHeightConverter : IValueConverter
    {
        internal static readonly IconHeightConverter Instance = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double fontSize ? Math.Max(12d, fontSize * 0.95) : 12d;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private static BitmapImage LoadIcon(string fileName)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri($"pack://application:,,,/Assets/Money/{fileName}", UriKind.Absolute);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
