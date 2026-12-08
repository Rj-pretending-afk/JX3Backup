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
using JX3ConfigSwitcher.Controls;

namespace JX3ConfigSwitcher.Ledger;

public partial class LedgerView : UserControl
{
    private Point _profileCdDragStartPoint;
    private FrameworkElement? _profileCdDragSource;
    private FrameworkElement? _profileCdDropTarget;
    private Popup? _profileCdDragPopup;
    private sealed record ProfileCdRaidDrag(IProfileCdRaidItem Item);

    public LedgerView()
    {
        InitializeComponent();
        PreviewDragOver += (_, _) => UpdateProfileCdDragPreviewPosition();
        Loaded += (_, _) => ApplyResponsiveLayout(ActualWidth);
        SizeChanged += (_, args) => ApplyResponsiveLayout(args.NewSize.Width);
    }

    private void ApplyResponsiveLayout(double width)
    {
        var compact = width > 0 && width < 1080;
        LayoutRoot.Margin = compact ? new Thickness(16) : new Thickness(24);
    }

    // 视图切换只留 MVVM 命令（IsBossDetailView），两个 ScrollViewer 各自用 Style DataTrigger 响应。
    // 原来还有一对 Click 处理器直接给 Visibility 赋本地值——WPF 里本地值优先级高于 Style Setter，
    // 一旦点过一次，那两个 DataTrigger 就永久失效了。

    /// <summary>开启「编辑进度」后，左键点击矩阵里的 boss 圆点 = 手动翻转已打/未打（覆盖茗伊同步）。</summary>
    private void ProfileCdDot_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is LedgerViewModel { IsCdEditMode: true } viewModel
            && sender is FrameworkElement { DataContext: ProfileCdDotViewModel dot }
            )
        {
            viewModel.ToggleProfileCdBoss(dot);
            e.Handled = true;
        }
    }

    private void ProfileCdDrag_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _profileCdDragStartPoint = e.GetPosition(null);
    }

    private bool HasProfileCdDragDistance(MouseEventArgs e)
    {
        var current = e.GetPosition(null);
        return Math.Abs(current.X - _profileCdDragStartPoint.X) >= SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(current.Y - _profileCdDragStartPoint.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }

    private void ProfileCdRole_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && HasProfileCdDragDistance(e)
            && sender is FrameworkElement { DataContext: ProfileCdCharColumnViewModel role } element)
        {
            RunProfileCdDrag(element, role);
        }
    }

    private void ProfileCdRole_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ProfileCdCharColumnViewModel)) ? DragDropEffects.Move : DragDropEffects.None;
        if (e.Effects == DragDropEffects.Move && sender is FrameworkElement element) SetProfileCdDropTarget(element);
        e.Handled = true;
    }

    private void ProfileCdRole_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is LedgerViewModel vm
            && sender is FrameworkElement { DataContext: ProfileCdCharColumnViewModel target }
            && e.Data.GetData(typeof(ProfileCdCharColumnViewModel)) is ProfileCdCharColumnViewModel dragged)
        {
            ResetProfileCdDragVisuals();
            vm.ReorderProfileCdRole(dragged, target);
            e.Handled = true;
        }
    }

    private void ProfileCdRaid_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && HasProfileCdDragDistance(e)
            && sender is FrameworkElement { DataContext: IProfileCdRaidItem raid } element)
        {
            RunProfileCdDrag(element, new ProfileCdRaidDrag(raid));
        }
    }

    private void ProfileCdRaid_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ProfileCdRaidDrag)) ? DragDropEffects.Move : DragDropEffects.None;
        if (e.Effects == DragDropEffects.Move && sender is FrameworkElement element) SetProfileCdDropTarget(element);
        e.Handled = true;
    }

    private void ProfileCdRaid_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is LedgerViewModel vm
            && sender is FrameworkElement { DataContext: IProfileCdRaidItem target }
            && e.Data.GetData(typeof(ProfileCdRaidDrag)) is ProfileCdRaidDrag dragged)
        {
            ResetProfileCdDragVisuals();
            vm.ReorderProfileCdRaid(dragged.Item, target);
            e.Handled = true;
        }
    }

    private void ProfileCd_DragLeave(object sender, DragEventArgs e)
    {
        if (ReferenceEquals(sender, _profileCdDropTarget)) ResetProfileCdDropTarget();
    }

    private void RunProfileCdDrag(FrameworkElement source, object payload)
    {
        _profileCdDragSource = source;
        AnimateProfileCdElement(source, 0.94, 0.55);
        StartProfileCdDragPreview(payload);
        try
        {
            DragDrop.DoDragDrop(source, payload, DragDropEffects.Move);
        }
        finally
        {
            StopProfileCdDragPreview();
            ResetProfileCdDragVisuals();
        }
    }

    private void SetProfileCdDropTarget(FrameworkElement target)
    {
        if (ReferenceEquals(_profileCdDropTarget, target)) return;
        if (ReferenceEquals(_profileCdDragSource, target))
        {
            ResetProfileCdDropTarget();
            return;
        }
        ResetProfileCdDropTarget();
        _profileCdDropTarget = target;
        if (target is Border border)
        {
            border.BorderBrush = TryFindResource("AccentBrush") as Brush ?? Brushes.MediumPurple;
            border.BorderThickness = new Thickness(2);
        }
        AnimateProfileCdElement(target, 1.04, 1);
    }

    private void ResetProfileCdDropTarget()
    {
        if (_profileCdDropTarget is null) return;
        AnimateProfileCdElement(_profileCdDropTarget, 1, 1);
        if (_profileCdDropTarget is Border border)
        {
            border.ClearValue(Border.BorderBrushProperty);
            border.ClearValue(Border.BorderThicknessProperty);
        }
        _profileCdDropTarget = null;
    }

    private void ResetProfileCdDragVisuals()
    {
        ResetProfileCdDropTarget();
        if (_profileCdDragSource is not null) AnimateProfileCdElement(_profileCdDragSource, 1, 1);
        _profileCdDragSource = null;
    }

    private void StartProfileCdDragPreview(object payload)
    {
        StopProfileCdDragPreview();
        var (title, subtitle) = payload switch
        {
            ProfileCdCharColumnViewModel role => (role.CharacterName, string.IsNullOrWhiteSpace(role.Sect) ? role.Account : role.Sect),
            ProfileCdRaidDrag raid => (raid.Item.FullName, "副本顺序"),
            _ => ("Boss CD", "拖动排序")
        };
        var accent = TryFindResource("AccentBrush") as Brush ?? Brushes.MediumPurple;
        var background = TryFindResource("InputBrush") as Brush ?? Brushes.Black;
        var text = TryFindResource("TextBrush") as Brush ?? Brushes.White;
        var muted = TryFindResource("MutedBrush") as Brush ?? Brushes.Gray;
        _profileCdDragPopup = new Popup
        {
            AllowsTransparency = true,
            Placement = PlacementMode.AbsolutePoint,
            IsHitTestVisible = false,
            PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Width = 190,
                MinHeight = 72,
                Padding = new Thickness(13, 10, 13, 10),
                CornerRadius = new CornerRadius(8),
                Background = background,
                BorderBrush = accent,
                BorderThickness = new Thickness(1.5),
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 5, Opacity = 0.42 },
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = title, Foreground = accent, FontWeight = FontWeights.Bold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = subtitle, Foreground = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = "拖动中", Foreground = muted, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) }
                    }
                }
            }
        };
        UpdateProfileCdDragPreviewPosition();
        _profileCdDragPopup.IsOpen = true;
    }

    private void UpdateProfileCdDragPreviewPosition()
    {
        if (_profileCdDragPopup is null || !GetCursorPos(out var cursor)) return;
        var point = new Point(cursor.X, cursor.Y);
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            point = source.CompositionTarget.TransformFromDevice.Transform(point);
        }
        _profileCdDragPopup.HorizontalOffset = point.X + 14;
        _profileCdDragPopup.VerticalOffset = point.Y + 14;
    }

    private void StopProfileCdDragPreview()
    {
        if (_profileCdDragPopup is null) return;
        _profileCdDragPopup.IsOpen = false;
        _profileCdDragPopup.Child = null;
        _profileCdDragPopup = null;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private static void AnimateProfileCdElement(FrameworkElement element, double scale, double opacity)
    {
        if (element.RenderTransform is not ScaleTransform transform)
        {
            transform = new ScaleTransform(1, 1);
            element.RenderTransform = transform;
            element.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        var duration = new Duration(TimeSpan.FromMilliseconds(110));
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, duration));
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, duration));
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, duration));
    }

    private void ProfileCdRole_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (DataContext is not LedgerViewModel vm
            || sender is not FrameworkElement { DataContext: ProfileCdCharColumnViewModel role } element)
        {
            return;
        }

        var menu = new ContextMenu();
        var favorite = new MenuItem { Header = role.IsFavorite ? "取消喜欢" : "设为喜欢的角色" };
        favorite.Click += (_, _) => vm.ToggleFavoriteProfileCdRole(role);
        menu.Items.Add(favorite);
        var pin = new MenuItem { Header = role.IsPinned ? "取消置顶" : "置顶角色" };
        pin.Click += (_, _) => vm.TogglePinnedProfileCdRole(role);
        menu.Items.Add(pin);
        menu.Items.Add(new Separator());
        var archive = new MenuItem { Header = "归档角色" };
        archive.Click += (_, _) => vm.ArchiveProfileCdRole(role);
        menu.Items.Add(archive);
        element.ContextMenu = menu;
    }

    private void ProfileCdRaid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (DataContext is not LedgerViewModel vm
            || sender is not FrameworkElement { DataContext: IProfileCdRaidItem raid } element)
        {
            return;
        }

        var menu = new ContextMenu();
        var favorite = new MenuItem { Header = raid.IsFavorite ? "取消喜欢" : "设为喜欢的副本" };
        favorite.Click += (_, _) => vm.ToggleFavoriteProfileCdRaid(raid);
        menu.Items.Add(favorite);
        var pin = new MenuItem { Header = raid.IsPinned ? "取消置顶" : "置顶副本" };
        pin.Click += (_, _) => vm.TogglePinnedProfileCdRaid(raid);
        menu.Items.Add(pin);
        menu.Items.Add(new Separator());
        var hidden = new MenuItem { Header = raid.IsHidden ? "取消默认隐藏（符合条件时显示）" : "从默认显示隐藏" };
        hidden.Click += (_, _) => vm.ToggleHiddenProfileCdRaid(raid);
        menu.Items.Add(hidden);
        element.ContextMenu = menu;
    }

    private static T? Ancestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T match) return match;
            source = DependencyObjectTraversal.ParentOf(source);
        }
        return null;
    }

    private void DetailedGrid_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (Ancestor<CheckBox>(source)?.DataContext is StructuredLedgerSessionViewModel session)
        {
            // 勾选由这一处处理，阻止 DataGrid 的行选中和 ToggleButton 再各翻转一次。
            session.IsSelected = !session.IsSelected;
            e.Handled = true;
            return;
        }
        if (e.ClickCount != 2 || DataContext is not LedgerViewModel vm) return;
        var cell = Ancestor<DataGridCell>(source);
        if (cell?.DataContext is not StructuredLedgerSessionViewModel item
            || Ancestor<DataGridDetailsPresenter>(source) is not null) return;
        var field = cell.Column.Header?.ToString() switch
        {
            "副本" => LedgerEditField.RaidName,
            "收入" => LedgerEditField.Income,
            "支出" => LedgerEditField.Expense,
            "物品" => LedgerEditField.OwnItems,
            "特殊掉落" => LedgerEditField.SpecialDrops,
            "团牌" => LedgerEditField.TeamName,
            _ => (LedgerEditField?)null
        };
        if (field is null) return;
        e.Handled = true;
        vm.EditDetailedSession(item, field.Value);
    }

    private void DetailedGrid_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (Ancestor<CheckBox>(e.OriginalSource as DependencyObject)?.DataContext
            is StructuredLedgerSessionViewModel)
            e.Handled = true;
    }

    /// <summary>详尽：单击整行展开/收起。双击编辑与勾选不改变展开态。</summary>
    private void DetailRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1) return;
        if (sender is not DataGridRow row) return;

        // 点在按钮/勾选框/输入框/下拉上：交给控件自己处理，不切换展开态。
        var src = e.OriginalSource as DependencyObject;
        while (src is not null && src != row)
        {
            if (src is System.Windows.Controls.Primitives.ButtonBase or CheckBox
                     or System.Windows.Controls.Primitives.TextBoxBase or ComboBox)
                return;
            // 点在已展开的明细区里（编辑团牌/备注等），不要一点就收起。
            if (src is System.Windows.Controls.Primitives.DataGridDetailsPresenter)
                return;
            src = DependencyObjectTraversal.ParentOf(src);
        }

        if (row.DataContext is StructuredLedgerSessionViewModel session)
            session.IsExpanded = !session.IsExpanded;
    }

    /// <summary>行首箭头：给展开一个看得见、也能点的入口。</summary>
    private void ToggleRowDetails_Click(object sender, RoutedEventArgs e)
    {
        var element = sender as DependencyObject;
        while (element is not null && element is not DataGridRow)
        {
            element = DependencyObjectTraversal.ParentOf(element);
        }

        if (element is DataGridRow row)
        {
            if (row.DataContext is StructuredLedgerSessionViewModel session)
                session.IsExpanded = !session.IsExpanded;
            e.Handled = true;
        }
    }

    /// <summary>概览场次卡：悬停看明细(Tooltip)，单击展开卡片，双击跳转到「详尽」标签页。</summary>
    private void OverviewCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LedgerSessionViewModel session }) return;

        // 点在勾选框上：交给勾选框，不展开也不跳转。
        if (e.OriginalSource is DependencyObject src)
        {
            var cur = src;
            while (cur is not null && cur != sender)
            {
                if (cur is CheckBox) return;
                cur = DependencyObjectTraversal.ParentOf(cur);
            }
        }

        if (e.ClickCount >= 2)
        {
            // 双击 = 跳到「详尽」标签页（索引 2：Boss CD|自动记账|详尽|概览|月报|团牌）
            if (DataContext is LedgerViewModel vm) vm.SelectedLedgerTabIndex = 2;
            e.Handled = true;
            return;
        }

        // 单击 = 展开/收起本卡明细
        session.IsExpanded = !session.IsExpanded;
        e.Handled = true;
    }

}
