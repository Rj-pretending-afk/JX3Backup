using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.ViewModels;

namespace JX3ConfigSwitcher.Views;

public partial class BackupView : UserControl
{
    private Point _dragStartPoint;
    private Popup? _dragPopup;

    public BackupView()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyCurrentShellAccent();
    }

    public void ApplyAccent(Color accent)
    {
        // 对齐 Couchpotato Dashboard 暖色系（IMPLEMENTATION_SPEC.md §1.2）：表面 = mix(accent N%, baseHex)。
        // Blend(accent, base, w) = w 份 base + (1-w) 份 accent，故 accent% = 1-w。
        var shell = Blend(accent, Color.FromRgb(0x26, 0x26, 0x24), 0.90);
        var card = Blend(accent, Color.FromRgb(0x30, 0x30, 0x2E), 0.93);
        var cardAlt = Blend(accent, Color.FromRgb(0x34, 0x32, 0x2F), 0.93);
        var groove = Blend(accent, Color.FromRgb(0x1F, 0x1E, 0x1D), 0.89);
        var line = Blend(accent, Color.FromRgb(0x5A, 0x54, 0x4C), 0.85);
        var softAccent = Blend(accent, Color.FromRgb(0x30, 0x30, 0x2E), 0.78);

        var accentText = UseDarkText(accent) ? Color.FromRgb(0x14, 0x13, 0x12) : Colors.White;

        SetBrush("AccentBrush", accent);
        SetBrush("AccentTextBrush", accentText);
        SetBrush("AccentSoftBrush", WithAlpha(softAccent, 210));
        SetBrush("PanelBrush", card);
        SetBrush("PanelAltBrush", cardAlt);
        SetBrush("InputBrush", groove);
        SetBrush("InputHoverBrush", Blend(accent, groove, 0.82));
        SetBrush("LineBrush", line);
        SetBrush("LineStrongBrush", Blend(accent, Color.FromRgb(0x78, 0x70, 0x64), 0.8));
        SetBrush("AppBackground", shell);
        SetBrush(SystemColors.HighlightBrushKey, softAccent);
        SetBrush(SystemColors.InactiveSelectionHighlightBrushKey, softAccent);
        SetBrush(SystemColors.HighlightTextBrushKey, accentText);
        SetBrush(SystemColors.InactiveSelectionHighlightTextBrushKey, Colors.White);
    }

    private void ApplyCurrentShellAccent()
    {
        if (Application.Current.TryFindResource("PrimaryHueMidBrush") is SolidColorBrush brush)
        {
            ApplyAccent(brush.Color);
        }
    }

    private void SlotCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
    }

    /// <summary>
    /// 门派/账号页左卡：门派预设网格(UniformGrid) / 当前门派预设(WrapPanel) 两个内层 ListBox
    /// 都设了 CanContentScroll=False + VerticalScrollBarVisibility=Disabled 想让滚轮直接冒泡给
    /// 外层 ScrollViewer，但实测鼠标悬停在门派卡上时滚轮仍然没反应——属性组合这条路不够可靠。
    /// 改成直接在 Preview（隧道）阶段截获，手动找到最近的祖先 ScrollViewer 并代它滚动、标记
    /// Handled=true，不再依赖内层 ListBox 自己的 ScrollViewer 内部逻辑判断"要不要吞掉"。
    /// </summary>
    private void ForwardMouseWheelToAncestorScrollViewer(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject element)
        {
            return;
        }

        var scrollViewer = FindAncestorScrollViewer(element);
        if (scrollViewer is null)
        {
            return;
        }

        scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private static ScrollViewer? FindAncestorScrollViewer(DependencyObject element)
    {
        var parent = VisualTreeHelper.GetParent(element);
        while (parent is not null and not ScrollViewer)
        {
            parent = VisualTreeHelper.GetParent(parent);
        }

        return parent as ScrollViewer;
    }

    /// <summary>点角色卡右上角的多选勾：自己翻一下选中态并吃掉事件，别让它冒泡触发卡片拖拽/覆盖。</summary>
    private void MultiSelectCheck_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is CheckBox { DataContext: CharacterDashboardCardViewModel card })
        {
            card.IsChecked = !card.IsChecked;
            e.Handled = true;
        }
    }

    /// <summary>点门派预设网格里的"+"卡（IsAddSlot）= 新增一个空预设（弹对话框问名字）。
    /// 普通预设卡的点击还是走 ListBox 选中，不受影响。</summary>
    private void SlotCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SlotViewModel { IsAddSlot: true } }
            && DataContext is MainViewModel vm
            && vm.CreateEmptySectPresetCommand.CanExecute(null))
        {
            vm.CreateEmptySectPresetCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void SlotCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement element)
        {
            return;
        }

        var current = e.GetPosition(null);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (element.DataContext is SlotViewModel { HasData: true } slot)
        {
            AnimateDragSource(element, isDragging: true);
            element.GiveFeedback += SlotCard_GiveFeedback;
            StartDragPreview(slot);
            try
            {
                DragDrop.DoDragDrop(element, slot.Number, DragDropEffects.Copy);
            }
            finally
            {
                StopDragPreview();
                element.GiveFeedback -= SlotCard_GiveFeedback;
                AnimateDragSource(element, isDragging: false);
            }
        }
    }

    private void CharacterCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement element)
        {
            return;
        }

        var current = e.GetPosition(null);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (element.DataContext is CharacterDashboardCardViewModel card)
        {
            AnimateDragSource(element, isDragging: true);
            element.GiveFeedback += SlotCard_GiveFeedback;
            StartCharacterDragPreview(card);
            try
            {
                DragDrop.DoDragDrop(element, card.Character, DragDropEffects.Copy);
            }
            finally
            {
                StopDragPreview();
                element.GiveFeedback -= SlotCard_GiveFeedback;
                AnimateDragSource(element, isDragging: false);
            }
        }
    }

    /// <summary>「未分类回滚」备份卡的拖拽起手：负载是 BackupLibraryItemViewModel，拖到角色卡上做版本级覆盖。</summary>
    private void BackupCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement element)
        {
            return;
        }

        var current = e.GetPosition(null);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (element.DataContext is BackupLibraryItemViewModel backup)
        {
            AnimateDragSource(element, isDragging: true);
            element.GiveFeedback += SlotCard_GiveFeedback;
            StartBackupDragPreview(backup);
            try
            {
                DragDrop.DoDragDrop(element, backup, DragDropEffects.Copy);
            }
            finally
            {
                StopDragPreview();
                element.GiveFeedback -= SlotCard_GiveFeedback;
                AnimateDragSource(element, isDragging: false);
            }
        }
    }

    private void SlotCard_GiveFeedback(object sender, GiveFeedbackEventArgs e)
    {
        UpdateDragPreviewPosition();
        e.UseDefaultCursors = true;
        e.Handled = true;
    }

    private static bool HasCoverPayload(DragEventArgs e)
        => e.Data.GetDataPresent(typeof(int)) || e.Data.GetDataPresent(typeof(BackupLibraryItemViewModel));

    private void RoleCard_DragEnter(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement element && HasCoverPayload(e))
        {
            AnimateDropTarget(element, isActive: true);
        }

        RoleCard_DragOver(sender, e);
    }

    private void RoleCard_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasCoverPayload(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void RoleCard_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            AnimateDropTarget(element, isActive: false);
        }

        e.Handled = true;
    }

    /// <summary>角色卡上的放下：门派预设/存档格拖来的是 slot 号（走 slot 级覆盖），
    /// 「未分类回滚」拖来的是具体备份版本（走版本级覆盖）。两种负载都在这里分派。</summary>
    private async void RoleCard_Drop(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement dropElement)
        {
            AnimateDropTarget(dropElement, isActive: false);
        }

        if (DataContext is not MainViewModel viewModel || sender is not FrameworkElement element)
        {
            return;
        }

        var target = element.DataContext switch
        {
            CharacterConfig character => character,
            CharacterDashboardCardViewModel card => card.Character,
            _ => null
        };
        if (target is null)
        {
            return;
        }

        if (e.Data.GetData(typeof(BackupLibraryItemViewModel)) is BackupLibraryItemViewModel backup)
        {
            await viewModel.CoverBackupToCharacterAsync(backup.Id, target);
        }
        else if (e.Data.GetData(typeof(int)) is int slotNumber)
        {
            await viewModel.CoverSlotToCharacterAsync(slotNumber, target);
        }
    }

    private void SectPreset_DragEnter(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement element && e.Data.GetDataPresent(typeof(CharacterConfig)))
        {
            AnimateDropTarget(element, isActive: true);
        }

        SectPreset_DragOver(sender, e);
    }

    private void SectPreset_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(CharacterConfig)) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void SectPreset_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            AnimateDropTarget(element, isActive: false);
        }

        e.Handled = true;
    }

    private async void SectPreset_Drop(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement dropElement)
        {
            AnimateDropTarget(dropElement, isActive: false);
        }

        if (DataContext is not MainViewModel viewModel
            || sender is not FrameworkElement { DataContext: SlotViewModel slot }
            || e.Data.GetData(typeof(CharacterConfig)) is not CharacterConfig source)
        {
            return;
        }

        await viewModel.SaveCharacterToSectPresetAsync(slot.Number, source);
    }

    private static void AnimateDragSource(FrameworkElement element, bool isDragging)
    {
        EnsureScaleTransform(element);
        var scale = (ScaleTransform)element.RenderTransform;
        var toScale = isDragging ? 0.94 : 1.0;
        var toOpacity = isDragging ? 0.68 : 1.0;

        AnimateDouble(scale, ScaleTransform.ScaleXProperty, toScale, 120);
        AnimateDouble(scale, ScaleTransform.ScaleYProperty, toScale, 120);
        AnimateDouble(element, OpacityProperty, toOpacity, 120);
    }

    private void StartDragPreview(SlotViewModel slot)
    {
        StopDragPreview();
        var accentBrush = (Brush)FindResource("AccentBrush");
        var panelBrush = (Brush)FindResource("InputBrush");
        var lineBrush = (Brush)FindResource("LineStrongBrush");
        var mutedBrush = (Brush)FindResource("MutedBrush");
        var textBrush = (Brush)FindResource("TextBrush");

        _dragPopup = new Popup
        {
            AllowsTransparency = true,
            Placement = PlacementMode.AbsolutePoint,
            IsHitTestVisible = false,
            PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Width = 168,
                Height = 84,
                Background = panelBrush,
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(12),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 22,
                    ShadowDepth = 6,
                    Opacity = 0.42
                },
                Child = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition { Width = new GridLength(4) },
                        new ColumnDefinition { Width = new GridLength(10) },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                    },
                    Children =
                    {
                        CreateSectBar(slot.SectColor),
                        CreatePreviewText(slot, textBrush, mutedBrush, accentBrush)
                    }
                }
            }
        };

        UpdateDragPreviewPosition();
        _dragPopup.IsOpen = true;
    }

    private void StartCharacterDragPreview(CharacterDashboardCardViewModel card)
    {
        StopDragPreview();
        var accentBrush = TryBrush(card.Color) ?? (Brush)FindResource("AccentBrush");
        var panelBrush = (Brush)FindResource("InputBrush");
        var mutedBrush = (Brush)FindResource("MutedBrush");
        var textBrush = (Brush)FindResource("TextBrush");

        _dragPopup = new Popup
        {
            AllowsTransparency = true,
            Placement = PlacementMode.AbsolutePoint,
            IsHitTestVisible = false,
            PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Width = 190,
                Height = 88,
                Background = panelBrush,
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(12),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 22,
                    ShadowDepth = 6,
                    Opacity = 0.42
                },
                Child = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition { Width = new GridLength(4) },
                        new ColumnDefinition { Width = new GridLength(10) },
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                    },
                    Children =
                    {
                        new Border { Background = accentBrush },
                        CreateCharacterPreviewText(card, textBrush, mutedBrush, accentBrush)
                    }
                }
            }
        };

        UpdateDragPreviewPosition();
        _dragPopup.IsOpen = true;
    }

    private void StartBackupDragPreview(BackupLibraryItemViewModel backup)
    {
        StopDragPreview();
        var accentBrush = (Brush)FindResource("AccentBrush");
        var panelBrush = (Brush)FindResource("InputBrush");
        var mutedBrush = (Brush)FindResource("MutedBrush");
        var textBrush = (Brush)FindResource("TextBrush");

        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = backup.Title,
            Foreground = accentBrush,
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        panel.Children.Add(new TextBlock
        {
            Text = backup.DateText,
            Foreground = textBrush,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12
        });
        panel.Children.Add(new TextBlock
        {
            Text = backup.Modules,
            Foreground = mutedBrush,
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        _dragPopup = new Popup
        {
            AllowsTransparency = true,
            Placement = PlacementMode.AbsolutePoint,
            IsHitTestVisible = false,
            PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Width = 210,
                MinHeight = 78,
                Background = panelBrush,
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 12, 14, 12),
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 6, Opacity = 0.42 },
                Child = panel
            }
        };

        UpdateDragPreviewPosition();
        _dragPopup.IsOpen = true;
    }

    private static StackPanel CreateCharacterPreviewText(CharacterDashboardCardViewModel card, Brush textBrush, Brush mutedBrush, Brush accentBrush)
    {
        var panel = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
        Grid.SetColumn(panel, 2);
        panel.Children.Add(new TextBlock
        {
            Text = card.CharacterName,
            Foreground = accentBrush,
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        panel.Children.Add(new TextBlock
        {
            Text = card.SectTag,
            Foreground = textBrush,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        panel.Children.Add(new TextBlock
        {
            Text = card.Server,
            Foreground = mutedBrush,
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        return panel;
    }

    private static Border CreateSectBar(string sectColor)
    {
        var brush = TryBrush(sectColor) ?? Brushes.DeepSkyBlue;
        return new Border
        {
            Background = brush
        };
    }

    private static StackPanel CreatePreviewText(SlotViewModel slot, Brush textBrush, Brush mutedBrush, Brush accentBrush)
    {
        var panel = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
        Grid.SetColumn(panel, 2);
        panel.Children.Add(new TextBlock
        {
            Text = slot.NumberText,
            Foreground = accentBrush,
            FontWeight = FontWeights.Bold,
            FontSize = 14
        });
        panel.Children.Add(new TextBlock
        {
            Text = slot.Name,
            Foreground = textBrush,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        panel.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(slot.SectTag) ? slot.KindText : slot.SectTag,
            Foreground = mutedBrush,
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        return panel;
    }

    private void UpdateDragPreviewPosition()
    {
        if (_dragPopup is null)
        {
            return;
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        var screenPoint = new Point(cursor.X, cursor.Y);
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            screenPoint = source.CompositionTarget.TransformFromDevice.Transform(screenPoint);
        }

        _dragPopup.HorizontalOffset = screenPoint.X + 14;
        _dragPopup.VerticalOffset = screenPoint.Y + 14;
    }

    private void StopDragPreview()
    {
        if (_dragPopup is null)
        {
            return;
        }

        _dragPopup.IsOpen = false;
        _dragPopup.Child = null;
        _dragPopup = null;
    }

    private void AnimateDropTarget(FrameworkElement element, bool isActive)
    {
        EnsureScaleTransform(element);
        var scale = (ScaleTransform)element.RenderTransform;
        var toScale = isActive ? 1.025 : 1.0;

        AnimateDouble(scale, ScaleTransform.ScaleXProperty, toScale, 140);
        AnimateDouble(scale, ScaleTransform.ScaleYProperty, toScale, 140);

        if (element is Border border)
        {
            border.BorderBrush = isActive
                ? (Brush)FindResource("AccentBrush")
                : (Brush)FindResource("LineBrush");
            border.Background = isActive
                ? (Brush)FindResource("AccentSoftBrush")
                : (Brush)FindResource("InputBrush");
        }
    }

    private void SetBrush(object key, Color color)
    {
        if (Resources[key] is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = color;
            return;
        }

        Resources[key] = new SolidColorBrush(color);
    }

    private static Color Blend(Color source, Color target, double targetWeight)
    {
        var sourceWeight = 1 - targetWeight;
        return Color.FromRgb(
            (byte)((source.R * sourceWeight) + (target.R * targetWeight)),
            (byte)((source.G * sourceWeight) + (target.G * targetWeight)),
            (byte)((source.B * sourceWeight) + (target.B * targetWeight)));
    }

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Brush? TryBrush(string value)
    {
        try
        {
            return (Brush)new BrushConverter().ConvertFromString(value)!;
        }
        catch
        {
            return null;
        }
    }

    private static bool UseDarkText(Color color)
    {
        var luminance = (0.2126 * color.R) + (0.7152 * color.G) + (0.0722 * color.B);
        return luminance > 150;
    }

    private static void EnsureScaleTransform(FrameworkElement element)
    {
        if (element.RenderTransform is ScaleTransform)
        {
            return;
        }

        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new ScaleTransform(1, 1);
    }

    private static void AnimateDouble(IAnimatable target, DependencyProperty property, double to, int milliseconds)
    {
        target.BeginAnimation(
            property,
            new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.HoldEnd
            });
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativePoint
    {
        public readonly int X;
        public readonly int Y;
    }
}
