using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace JX3ConfigSwitcher.Views;

public sealed class AppDialog : Window
{
    private MessageBoxResult _result = MessageBoxResult.None;

    private AppDialog(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon)
    {
        Title = caption;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI, Arial");
        Foreground = FindBrush("TextBrush", Color.FromRgb(245, 248, 255));
        KeyDown += OnKeyDown;

        Content = BuildContent(messageBoxText, caption, button, icon);
    }

    public static MessageBoxResult Show(string messageBoxText)
        => Show(messageBoxText, string.Empty, MessageBoxButton.OK, MessageBoxImage.None);

    public static MessageBoxResult Show(string messageBoxText, string caption)
        => Show(messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.None);

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button)
        => Show(messageBoxText, caption, button, MessageBoxImage.None);

    public static MessageBoxResult Show(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon)
    {
        var dialog = new AppDialog(messageBoxText, caption, button, icon);
        if (Application.Current?.MainWindow is { IsVisible: true } owner)
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
        return dialog._result == MessageBoxResult.None ? DefaultResult(button) : dialog._result;
    }

    private FrameworkElement BuildContent(string message, string caption, MessageBoxButton button, MessageBoxImage icon)
    {
        var accent = FindBrush("AccentBrush", Color.FromRgb(124, 199, 255));
        var panel = FindBrush("PanelBrush", Color.FromRgb(17, 24, 36));
        var panelAlt = FindBrush("PanelAltBrush", Color.FromRgb(21, 31, 44));
        var line = FindBrush("LineBrush", Color.FromArgb(120, 220, 231, 255));
        var danger = FindBrush("DangerBrush", Color.FromRgb(255, 91, 117));
        var text = FindBrush("TextBrush", Color.FromRgb(245, 248, 255));
        var muted = FindBrush("MutedBrush", Color.FromRgb(173, 188, 210));
        var iconBrush = icon is MessageBoxImage.Warning or MessageBoxImage.Error ? danger : accent;

        var root = new Border
        {
            Margin = new Thickness(12),
            Padding = new Thickness(18),
            Background = panel,
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 24,
                ShadowDepth = 0,
                Opacity = 0.45
            }
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Child = grid;

        var titleBar = new Grid { Margin = new Thickness(0, 0, 0, 14), Cursor = Cursors.SizeAll };
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.MouseLeftButtonDown += (_, _) => DragMove();
        Grid.SetRow(titleBar, 0);
        grid.Children.Add(titleBar);

        var iconText = new TextBlock
        {
            Text = IconGlyph(icon),
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = iconBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        titleBar.Children.Add(iconText);

        var title = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(caption) ? "提示" : caption,
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            Foreground = text,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(title, 1);
        titleBar.Children.Add(title);

        var close = CreateButton("×", null, muted, panelAlt, line);
        close.Width = 38;
        close.Height = 34;
        close.Padding = new Thickness(0);
        close.Click += (_, _) => CloseWith(CancelResult(button));
        Grid.SetColumn(close, 2);
        titleBar.Children.Add(close);

        var scroll = new ScrollViewer
        {
            MaxHeight = 310,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);

        scroll.Content = new TextBlock
        {
            Text = message,
            Foreground = text,
            FontSize = 14,
            LineHeight = 22,
            TextWrapping = TextWrapping.Wrap
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        Grid.SetRow(buttons, 2);
        grid.Children.Add(buttons);

        foreach (var spec in ButtonSpecs(button))
        {
            var btn = CreateButton(spec.Text, spec.Result, text, spec.IsPrimary ? accent : panelAlt, line);
            btn.MinWidth = 96;
            btn.Margin = new Thickness(10, 0, 0, 0);
            btn.Click += (_, _) => CloseWith(spec.Result);
            buttons.Children.Add(btn);
        }

        return root;
    }

    private static Button CreateButton(string text, MessageBoxResult? result, Brush foreground, Brush background, Brush border)
    {
        return new Button
        {
            Content = text,
            Tag = result,
            Foreground = foreground,
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 9, 18, 9),
            FontWeight = FontWeights.Bold,
            Cursor = Cursors.Hand
        };
    }

    private static (string Text, MessageBoxResult Result, bool IsPrimary)[] ButtonSpecs(MessageBoxButton button)
        => button switch
        {
            MessageBoxButton.OKCancel => new[] { ("取消", MessageBoxResult.Cancel, false), ("确定", MessageBoxResult.OK, true) },
            MessageBoxButton.YesNo => new[] { ("否", MessageBoxResult.No, false), ("是", MessageBoxResult.Yes, true) },
            MessageBoxButton.YesNoCancel => new[] { ("取消", MessageBoxResult.Cancel, false), ("否", MessageBoxResult.No, false), ("是", MessageBoxResult.Yes, true) },
            _ => new[] { ("确定", MessageBoxResult.OK, true) }
        };

    private static MessageBoxResult DefaultResult(MessageBoxButton button)
        => button switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.OKCancel or MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK
        };

    private static MessageBoxResult CancelResult(MessageBoxButton button)
        => button switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.OKCancel or MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK
        };

    private static string IconGlyph(MessageBoxImage icon)
        => icon switch
        {
            MessageBoxImage.Warning => "!",
            MessageBoxImage.Error => "×",
            MessageBoxImage.Question => "?",
            _ => "i"
        };

    private static SolidColorBrush FindBrush(string key, Color fallback)
    {
        if (Application.Current?.TryFindResource(key) is SolidColorBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(fallback);
    }

    private void CloseWith(MessageBoxResult result)
    {
        _result = result;
        DialogResult = true;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseWith(CancelResult(MessageBoxButton.OKCancel));
        }
        else if (e.Key == Key.Enter)
        {
            CloseWith(MessageBoxResult.OK);
        }
    }
}
