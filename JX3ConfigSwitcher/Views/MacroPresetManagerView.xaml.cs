using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using JX3ConfigSwitcher.Services;
using JX3ConfigSwitcher.ViewModels;

namespace JX3ConfigSwitcher.Views;

public partial class MacroPresetManagerView : UserControl
{
    private MacroPresetManagerViewModel? _viewModel;
    private Point _dragStartPoint;
    private Popup? _macroDragPopup;
    private FrameworkElement? _macroDragSource;
    private FrameworkElement? _macroDropTarget;

    public MacroPresetManagerView()
    {
        InitializeComponent();
        PreviewDragOver += (_, _) => UpdateMacroDragPreviewPosition();
        DataContextChanged += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.EditRequested -= OnEditRequested;
            }

            _viewModel = DataContext as MacroPresetManagerViewModel;
            if (_viewModel is not null)
            {
                _viewModel.EditRequested += OnEditRequested;
            }
        };
    }

    /// <summary>双击宏卡 / 点＋新建后：切到编辑器 tab。</summary>
    private void OnEditRequested()
    {
        MacroTabs.SelectedIndex = 2;
    }

    /// <summary>
    /// 导入面板里那几个 WrapPanel-ItemsPanel 的 ListBox（门派/账号/角色卡）嵌在外层 ScrollViewer 里，
    /// 只靠 CanContentScroll=False + VerticalScrollBarVisibility=Disabled 期望滚轮自动冒泡不够可靠
    /// （同 BackupView 那边遇到的坑），改成 Preview 阶段直接找最近的祖先 ScrollViewer 代为滚动。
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
        var parent = System.Windows.Media.VisualTreeHelper.GetParent(element);
        while (parent is not null and not ScrollViewer)
        {
            parent = System.Windows.Media.VisualTreeHelper.GetParent(parent);
        }

        return parent as ScrollViewer;
    }

    // ===== 宏编辑器：编辑框内实时着色，且输入法绝对安全 =====
    // 上色不靠改 TextBox 内容（改内容会打断中文组字＝之前"打不了字"的病根），而是让 TextBox 文字透明、
    // 背后叠一层同字体同排版的彩色文本层 MacroHighlightLayer。代码只重建这层，永不碰 TextBox。
    // 唯一风险：文字透明时看不见输入法正在组的拼音串——所以监听组字事件，组字期间把 TextBox 文字临时
    // 恢复可见、隐藏彩色层，组字提交后再切回。就算这套事件在某些输入法下没触发，退化结果也只是"暂时
    // 没上色"，绝不会"看不见正在打的字"。
    private bool _macroComposing;

    private void MacroCommandTextBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox textBox || textBox.Tag is not null)
        {
            return;
        }

        textBox.Tag = "wired";
        // handledEventsToo=true：即便 TextBox 内部把这些事件标记 Handled，我们仍要收到，才能可靠切换组字态。
        textBox.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,
            new TextCompositionEventHandler(MacroComposition_Start), true);
        textBox.AddHandler(TextCompositionManager.PreviewTextInputEvent,
            new TextCompositionEventHandler(MacroComposition_End), true);
        UpdateMacroHighlight(textBox.Text);
        UpdateCaretCounter();
    }

    private void MacroComposition_Start(object sender, TextCompositionEventArgs e)
    {
        _macroComposing = true;
        SetMacroEditorTyping(true);
    }

    private void MacroComposition_End(object sender, TextCompositionEventArgs e)
    {
        _macroComposing = false;
        SetMacroEditorTyping(false);
        if (MacroCommandTextBox is not null)
        {
            UpdateMacroHighlight(MacroCommandTextBox.Text);
        }
    }

    /// <summary>true=正在打字/组字：TextBox 文字恢复可见、彩色层隐藏；false=空闲：文字透明、彩色层显示。</summary>
    private void SetMacroEditorTyping(bool typing)
    {
        if (MacroCommandTextBox is null || MacroHighlightLayer is null)
        {
            return;
        }

        MacroCommandTextBox.Foreground = typing
            ? TryFindResource("TextBrush") as Brush ?? Brushes.White
            : Brushes.Transparent;
        MacroHighlightLayer.Visibility = typing ? Visibility.Hidden : Visibility.Visible;
    }

    private void MacroCommandTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // 组字进行中不重建彩色层（此刻它本来就是隐藏的，原文字可见）；组字提交时由 MacroComposition_End 收尾重建。
        if (!_macroComposing && sender is TextBox textBox)
        {
            UpdateMacroHighlight(textBox.Text);
        }

        UpdateCaretCounter();
    }

    private void MacroCommandTextBox_SelectionChanged(object sender, RoutedEventArgs e) => UpdateCaretCounter();

    /// <summary>用同一套着色规则把彩色文本填进背后的 TextBlock；只动这层，TextBox 完全不受影响。</summary>
    private void UpdateMacroHighlight(string? text)
    {
        if (MacroHighlightLayer is null)
        {
            return;
        }

        MacroHighlightLayer.Inlines.Clear();
        var lines = MacroSyntaxHighlighter.SplitLines(text).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                MacroHighlightLayer.Inlines.Add(new LineBreak());
            }

            foreach (var inline in MacroSyntaxHighlighter.Highlight(lines[i]))
            {
                MacroHighlightLayer.Inlines.Add(inline);
            }
        }
    }

    /// <summary>字数计数器跟着打字光标走：只读 TextBox 的光标矩形，不碰文本，输入法不受影响。</summary>
    private void UpdateCaretCounter()
    {
        if (CaretCounter is null || MacroCommandTextBox is null)
        {
            return;
        }

        var text = MacroCommandTextBox.Text ?? string.Empty;
        var length = MacroEditorEntryViewModel.CountGameCharacters(text);
        var overLimit = length > MacroEditorEntryViewModel.CommandMaxLength;
        CaretCounterText.Text = $"{length}/{MacroEditorEntryViewModel.CommandMaxLength}";
        CaretCounterText.Foreground = overLimit
            ? TryFindResource("DangerBrush") as Brush ?? Brushes.OrangeRed
            : TryFindResource("MutedBrush") as Brush ?? Brushes.Gray;

        var rect = MacroCommandTextBox.GetRectFromCharacterIndex(MacroCommandTextBox.CaretIndex);
        if (rect.IsEmpty || double.IsInfinity(rect.Right) || double.IsInfinity(rect.Bottom))
        {
            CaretCounter.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(CaretCounter, rect.Right + 4);
        Canvas.SetTop(CaretCounter, rect.Bottom + 2);
        CaretCounter.Visibility = Visibility.Visible;
    }

    /// <summary>宏库列表 ListBox.SelectionChanged（SelectionMode=Extended，支持 Ctrl/Shift 多选）：
    /// 把当前多选集合同步进 VM，右键菜单据此判断走单条操作还是批量操作。</summary>
    private void BankItems_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is not null && sender is ListBox listBox)
        {
            _viewModel.SetSelectedBankItems(listBox.SelectedItems.Cast<MacroBankItemViewModel>().ToList());
        }
    }

    /// <summary>宏卡双击 = 进编辑器（单击仍走 ListBox 选中，不拦）。</summary>
    private void BankItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2
            && _viewModel is not null
            && sender is FrameworkElement { DataContext: MacroBankItemViewModel item })
        {
            _viewModel.EditItem(item);
            e.Handled = true;
        }
    }

    private void BankItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
    }

    /// <summary>拖一张宏卡到另一张上重排顺序。只有真的拖动超过阈值才触发（普通点击=选中/双击不受影响，
    /// ListBox 自己在 MouseLeftButtonDown 阶段已经处理过选中，这里只关心"按住并移动"这个后续手势）。</summary>
    private void BankItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement { DataContext: MacroBankItemViewModel item } element)
        {
            return;
        }

        var current = e.GetPosition(null);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        RunMacroDrag(element, item, [item]);
    }

    private void BankItem_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(MacroBankItemViewModel)) ? DragDropEffects.Move : DragDropEffects.None;
        if (e.Effects == DragDropEffects.Move && sender is FrameworkElement target) SetMacroDropTarget(target);
        UpdateMacroDragPreviewPosition();
        e.Handled = true;
    }

    private void BankItem_DragLeave(object sender, DragEventArgs e)
    {
        if (ReferenceEquals(sender, _macroDropTarget)) ResetMacroDropTarget();
    }

    private void BankItem_Drop(object sender, DragEventArgs e)
    {
        if (_viewModel is null
            || sender is not FrameworkElement { DataContext: MacroBankItemViewModel target }
            || e.Data.GetData(typeof(MacroBankItemViewModel)) is not MacroBankItemViewModel dragged)
        {
            return;
        }

        ResetMacroDropTarget();
        _viewModel.ReorderItem(dragged.Item.Id, target.Item.Id);
        e.Handled = true;
    }

    /// <summary>宏卡右键菜单。如果右键的这条宏正处在一个 &gt;1 的多选集合里，菜单变成"批量操作"（对整个
    /// 选中集合生效）；否则只对这一条生效。菜单本身（门派 20 项、标签目录）都是活的，在这里动态构建。</summary>
    private void BankItem_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_viewModel is null || sender is not FrameworkElement { DataContext: MacroBankItemViewModel item } element)
        {
            return;
        }

        var vm = _viewModel;
        var selection = vm.CurrentSelectedBankItems;
        var isBatch = selection.Count > 1 && selection.Contains(item);
        var targets = isBatch ? selection : new[] { item };
        var menu = new ContextMenu();

        if (isBatch)
        {
            var header = new MenuItem { Header = $"已选中 {targets.Count} 个宏", IsEnabled = false };
            menu.Items.Add(header);
            menu.Items.Add(new Separator());
        }
        else
        {
            var edit = new MenuItem { Header = "编辑" };
            edit.Click += (_, _) => vm.EditItem(item);
            menu.Items.Add(edit);

            var copyText = new MenuItem { Header = "复制宏文本" };
            copyText.Click += (_, _) => vm.CopyItemText(item);
            menu.Items.Add(copyText);

            var duplicate = new MenuItem { Header = "创建副本" };
            duplicate.Click += (_, _) => vm.DuplicateItem(item);
            menu.Items.Add(duplicate);

            menu.Items.Add(new Separator());
        }

        var sectMenu = new MenuItem { Header = isBatch ? "批量更改门派" : "更改门派" };
        var general = new MenuItem { Header = "通用（不属于门派）" };
        general.Click += (_, _) => ApplySect(vm, targets, null);
        sectMenu.Items.Add(general);
        sectMenu.Items.Add(new Separator());
        foreach (var sectName in SectCatalog.DisplaySectOrder)
        {
            var name = sectName;
            var sectItem = new MenuItem { Header = name };
            sectItem.Click += (_, _) => ApplySect(vm, targets, name);
            sectMenu.Items.Add(sectItem);
        }

        menu.Items.Add(sectMenu);

        var tagMenu = new MenuItem { Header = isBatch ? "批量管理标签" : "管理标签" };
        if (vm.Tags.Count == 0)
        {
            tagMenu.Items.Add(new MenuItem { Header = "（还没有标签）", IsEnabled = false });
        }
        else
        {
            // 单条时勾选态反映这条宏现在有没有这个标签；批量时不预判勾选（点一下=给所有选中的都加上，
            // 再点一下=都摘掉——用 IsChecked 只做视觉反馈，不代表"部分选中"这种混合态）。
            foreach (var tag in vm.Tags)
            {
                var tagId = tag.Id;
                var isAssigned = !isBatch && item.Tags.Any(t => t.Id == tagId);
                var tagItem = new MenuItem { Header = tag.Name, IsCheckable = true, IsChecked = isAssigned };
                tagItem.Click += (_, _) =>
                {
                    if (isBatch)
                    {
                        vm.BatchToggleTag(targets, tagId, tagItem.IsChecked);
                    }
                    else
                    {
                        vm.ToggleItemTag(item, tagId, tagItem.IsChecked);
                    }
                };
                tagMenu.Items.Add(tagItem);
            }
        }

        tagMenu.Items.Add(new Separator());
        var newTag = new MenuItem { Header = "新建标签…" };
        newTag.Click += (_, _) =>
        {
            if (vm.CreateTagCommand.CanExecute(null))
            {
                vm.CreateTagCommand.Execute(null);
            }
        };
        tagMenu.Items.Add(newTag);
        menu.Items.Add(tagMenu);

        menu.Items.Add(new Separator());
        var delete = new MenuItem { Header = isBatch ? $"批量删除（{targets.Count} 个）" : "删除" };
        delete.Click += (_, _) =>
        {
            if (isBatch)
            {
                vm.BatchDeleteItems(targets);
            }
            else
            {
                vm.DeleteItem(item);
            }
        };
        menu.Items.Add(delete);

        element.ContextMenu = menu;
    }

    private static void ApplySect(MacroPresetManagerViewModel vm, IReadOnlyList<MacroBankItemViewModel> targets, string? sectName)
    {
        if (targets.Count > 1)
        {
            vm.BatchSetSect(targets, sectName);
        }
        else if (targets.Count == 1)
        {
            vm.SetItemSect(targets[0], sectName);
        }
    }

    /// <summary>左侧"按标签筛选"chip 的右键菜单：重命名 / 更改颜色(色板子菜单) / 删除。</summary>
    private void TagFilterChip_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_viewModel is null || sender is not FrameworkElement { DataContext: TagChoiceViewModel tag } element)
        {
            return;
        }

        var vm = _viewModel;
        var tagId = tag.Id;
        var menu = new ContextMenu();

        var rename = new MenuItem { Header = "重命名" };
        rename.Click += (_, _) => vm.RenameTag(tagId);
        menu.Items.Add(rename);

        var colorMenu = new MenuItem { Header = "更改颜色" };
        foreach (var color in MacroPresetManagerViewModel.TagColors)
        {
            var value = color;
            var swatch = new Border
            {
                Width = 64,
                Height = 16,
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value))
            };
            var colorItem = new MenuItem { Header = swatch };
            colorItem.Click += (_, _) => vm.SetTagColor(tagId, value);
            colorMenu.Items.Add(colorItem);
        }

        menu.Items.Add(colorMenu);

        menu.Items.Add(new Separator());
        var delete = new MenuItem { Header = "删除标签" };
        delete.Click += (_, _) => vm.DeleteTag(tagId);
        menu.Items.Add(delete);

        element.ContextMenu = menu;
    }

    private bool _tagChipDragging;

    private void TagChip_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
        _tagChipDragging = false;
    }

    /// <summary>拖一个标签 chip 到另一个上重排顺序（过阈值才算拖动）。</summary>
    private void TagChip_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement { DataContext: TagChoiceViewModel tag } element)
        {
            return;
        }

        var current = e.GetPosition(null);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _tagChipDragging = true;
        DragDrop.DoDragDrop(element, tag, DragDropEffects.Move);
    }

    /// <summary>标签筛选 chip 的点击语义（不是拖）：不按 Ctrl = 单选（再点已选中的那个会清空筛选）；
    /// 按住 Ctrl = 累加/去掉这一个。在这里手动决定最终选中态并 Handled=true，
    /// 不依赖 ToggleButton 自己的点击自动翻转（那样做不出"单选/Ctrl多选"这种条件分支）。</summary>
    private void TagChip_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_tagChipDragging)
        {
            _tagChipDragging = false;
            return;
        }

        if (_viewModel is not null && sender is FrameworkElement { DataContext: TagChoiceViewModel tag })
        {
            _viewModel.SetTagFilterSelection(tag.Id, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            e.Handled = true;
        }
    }

    private void TagChip_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(TagChoiceViewModel)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void TagChip_Drop(object sender, DragEventArgs e)
    {
        if (_viewModel is null
            || sender is not FrameworkElement { DataContext: TagChoiceViewModel target }
            || e.Data.GetData(typeof(TagChoiceViewModel)) is not TagChoiceViewModel dragged)
        {
            return;
        }

        _viewModel.ReorderTag(dragged.Id, target.Id);
        e.Handled = true;
    }

    // ===== 应用到角色：从宏库拖宏到角色卡上 =====

    /// <summary>拖拽负载：一次拖的一个或多个宏（Ctrl/Shift 多选时是整组）。</summary>
    private sealed record ApplyMacroDrag(IReadOnlyList<MacroBankItemViewModel> Macros);

    private void ApplyMacroCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
    }

    private void ApplyMacroCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed
            || sender is not FrameworkElement { DataContext: MacroBankItemViewModel item } element)
        {
            return;
        }

        var current = e.GetPosition(null);
        if (Math.Abs(current.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        // 拖已多选集合里的一员 = 拖整组；否则只拖这一个。
        var selected = ApplyMacroList.SelectedItems.Cast<MacroBankItemViewModel>().ToList();
        var macros = selected.Count > 1 && selected.Contains(item) ? selected : new List<MacroBankItemViewModel> { item };
        RunMacroDrag(element, new ApplyMacroDrag(macros), macros);
    }

    private void ApplyRoleCard_DragEnter(object sender, DragEventArgs e)
    {
        // 只加粗边框做落点高亮——不碰 BorderBrush（那是 XAML 里绑定的门派色，
        // 用 ClearValue 会连绑定一起清掉）。
        if (sender is Border border && e.Data.GetDataPresent(typeof(ApplyMacroDrag)))
        {
            border.BorderThickness = new Thickness(2.5);
        }

        ApplyRoleCard_DragOver(sender, e);
    }

    private void ApplyRoleCard_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ApplyMacroDrag)) ? DragDropEffects.Copy : DragDropEffects.None;
        UpdateMacroDragPreviewPosition();
        e.Handled = true;
    }

    private void ApplyRoleCard_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border border)
        {
            border.BorderThickness = new Thickness(1);
        }
    }

    private void ApplyRoleCard_Drop(object sender, DragEventArgs e)
    {
        ApplyRoleCard_DragLeave(sender, e);
        if (_viewModel is null
            || sender is not FrameworkElement { DataContext: CharacterDashboardCardViewModel card }
            || e.Data.GetData(typeof(ApplyMacroDrag)) is not ApplyMacroDrag drag)
        {
            return;
        }

        _viewModel.ApplyMacrosToCharacter(drag.Macros, card.Character);
    }

    private void RunMacroDrag(
        FrameworkElement source,
        object payload,
        IReadOnlyList<MacroBankItemViewModel> macros)
    {
        _macroDragSource = source;
        AnimateMacroDragSource(source, true);
        StartMacroDragPreview(macros);
        try
        {
            DragDrop.DoDragDrop(source, payload, payload is ApplyMacroDrag ? DragDropEffects.Copy : DragDropEffects.Move);
        }
        finally
        {
            ResetMacroDropTarget();
            StopMacroDragPreview();
            AnimateMacroDragSource(source, false);
            _macroDragSource = null;
        }
    }

    private void StartMacroDragPreview(IReadOnlyList<MacroBankItemViewModel> macros)
    {
        StopMacroDragPreview();
        var first = macros[0];
        var accent = TryBrush(first.SectColor) ?? TryFindResource("AccentBrush") as Brush ?? Brushes.MediumPurple;
        var background = TryFindResource("InputBrush") as Brush ?? Brushes.Black;
        var text = TryFindResource("TextBrush") as Brush ?? Brushes.White;
        var muted = TryFindResource("MutedBrush") as Brush ?? Brushes.Gray;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = macros.Count == 1 ? first.Name : $"{first.Name} 等 {macros.Count} 个宏",
            Foreground = accent,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        panel.Children.Add(new TextBlock
        {
            Text = macros.Count == 1 ? first.SectDisplay : "批量应用",
            Foreground = text,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 3, 0, 0)
        });
        panel.Children.Add(new TextBlock
        {
            Text = "拖动中",
            Foreground = muted,
            FontSize = 11,
            Margin = new Thickness(0, 2, 0, 0)
        });
        _macroDragPopup = new Popup
        {
            AllowsTransparency = true,
            Placement = PlacementMode.AbsolutePoint,
            IsHitTestVisible = false,
            PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Width = 190,
                MinHeight = 76,
                Padding = new Thickness(13, 10, 13, 10),
                CornerRadius = new CornerRadius(8),
                Background = background,
                BorderBrush = accent,
                BorderThickness = new Thickness(1.5),
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 5, Opacity = 0.42 },
                Child = panel
            }
        };
        UpdateMacroDragPreviewPosition();
        _macroDragPopup.IsOpen = true;
    }

    private void UpdateMacroDragPreviewPosition()
    {
        if (_macroDragPopup is null || !GetCursorPos(out var cursor)) return;
        var point = new Point(cursor.X, cursor.Y);
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            point = source.CompositionTarget.TransformFromDevice.Transform(point);
        }
        _macroDragPopup.HorizontalOffset = point.X + 14;
        _macroDragPopup.VerticalOffset = point.Y + 14;
    }

    private void StopMacroDragPreview()
    {
        if (_macroDragPopup is null) return;
        _macroDragPopup.IsOpen = false;
        _macroDragPopup.Child = null;
        _macroDragPopup = null;
    }

    private static void AnimateMacroDragSource(FrameworkElement element, bool active)
    {
        if (element.RenderTransform is not ScaleTransform)
        {
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = new ScaleTransform(1, 1);
        }
        var scale = (ScaleTransform)element.RenderTransform;
        var duration = TimeSpan.FromMilliseconds(120);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(active ? 0.94 : 1, duration));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(active ? 0.94 : 1, duration));
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(active ? 0.62 : 1, duration));
    }

    private void SetMacroDropTarget(FrameworkElement target)
    {
        if (ReferenceEquals(target, _macroDropTarget) || ReferenceEquals(target, _macroDragSource)) return;
        ResetMacroDropTarget();
        _macroDropTarget = target;
        AnimateMacroElement(target, 1.035);
    }

    private void ResetMacroDropTarget()
    {
        if (_macroDropTarget is null) return;
        AnimateMacroElement(_macroDropTarget, 1);
        _macroDropTarget = null;
    }

    private static void AnimateMacroElement(FrameworkElement element, double target)
    {
        if (element.RenderTransform is not ScaleTransform)
        {
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = new ScaleTransform(1, 1);
        }
        var scale = (ScaleTransform)element.RenderTransform;
        var duration = TimeSpan.FromMilliseconds(120);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(target, duration));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(target, duration));
    }

    private static Brush? TryBrush(string value)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); }
        catch { return null; }
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }
}
