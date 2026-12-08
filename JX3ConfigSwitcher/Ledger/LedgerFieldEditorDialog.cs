using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using JX3ConfigSwitcher.Services;
using JX3ConfigSwitcher.Controls;
using MaterialDesignThemes.Wpf;

namespace JX3ConfigSwitcher.Ledger;

public sealed class LedgerFieldEditorDialog : Window
{
    private readonly LedgerSessionEditDraft _draft;
    private readonly TextBlock _error;
    private readonly DataGrid? _grid;
    private readonly DungeonAutocompleteBox? _raid;
    private readonly TextBox? _text;
    public StructuredLedgerSession? Result { get; private set; }

    public LedgerFieldEditorDialog(StructuredLedgerSession session, LedgerEditField field)
    {
        _draft = new LedgerSessionEditDraft(session, field);
        Title = _draft.Title;
        Width = _draft.IsAmountList ? 740 : 580;
        Height = _draft.IsAmountList ? 470 : 300;
        MinWidth = 480;
        MinHeight = 280;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "SurfaceShellBrush");
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        SetResourceReference(FontFamilyProperty, "BodyFont");

        var root = new Grid { Margin = new Thickness(20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 16), LastChildFill = true };
        var close = Button("关闭", PackIconKind.Close, () => DialogResult = false);
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        var title = new TextBlock { Text = Title, FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
        title.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        heading.Children.Add(title);
        root.Children.Add(heading);

        if (_draft.IsAmountList)
        {
            var panel = new DockPanel();
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            tools.Children.Add(Button("添加一行", PackIconKind.Plus, () => _draft.Rows.Add(new LedgerAmountEditRow())));
            tools.Children.Add(Button("移除所选行", PackIconKind.Minus, () =>
            {
                if (_grid?.SelectedItem is LedgerAmountEditRow selected) _draft.Rows.Remove(selected);
            }));
            DockPanel.SetDock(tools, Dock.Top);
            panel.Children.Add(tools);
            _grid = new DataGrid
            {
                ItemsSource = _draft.Rows, AutoGenerateColumns = false, CanUserAddRows = false,
                CanUserDeleteRows = false, IsReadOnly = false, SelectionMode = DataGridSelectionMode.Single,
                HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 40
            };
            _grid.Columns.Add(Column("项目 / 物品", nameof(LedgerAmountEditRow.Name), 2));
            _grid.Columns.Add(Column("金额（金）", nameof(LedgerAmountEditRow.Amount), 1));
            _grid.Columns.Add(Column("备注", nameof(LedgerAmountEditRow.Note), 2));
            panel.Children.Add(_grid);
            Grid.SetRow(panel, 1);
            root.Children.Add(panel);
        }
        else if (field == LedgerEditField.RaidName)
        {
            _raid = new DungeonAutocompleteBox(DungeonCatalog.Load().Maps.Select(map => map.Label))
            {
                Text = _draft.Text,
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetRow(_raid, 1);
            root.Children.Add(_raid);
        }
        else
        {
            _text = new TextBox { Text = _draft.Text, AcceptsReturn = field == LedgerEditField.Note,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetRow(_text, 1);
            root.Children.Add(_text);
        }
        _error = new TextBlock { Margin = new Thickness(0, 10, 0, 8), TextWrapping = TextWrapping.Wrap };
        _error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        Grid.SetRow(_error, 2);
        root.Children.Add(_error);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Button("取消", PackIconKind.Close, () => DialogResult = false));
        var save = Button("保存修改", PackIconKind.Check, Save);
        save.SetResourceReference(StyleProperty, "LedgerPrimaryPillButton");
        actions.Children.Add(save);
        Grid.SetRow(actions, 3);
        root.Children.Add(actions);
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (_raid?.CloseSuggestions() != true) DialogResult = false;
            e.Handled = true;
        };
        Loaded += (_, _) => { if (_raid is not null) _raid.FocusInput(); else _text?.Focus(); };
    }

    private static System.Windows.Controls.DataGridTextColumn Column(string title, string property, double width) => new()
    {
        Header = title, Width = new DataGridLength(width, DataGridLengthUnitType.Star),
        Binding = new Binding(property) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }
    };

    private static Button Button(string title, PackIconKind icon, Action click)
    {
        var button = new Button { ToolTip = title, Margin = new Thickness(4, 0, 0, 0), MinHeight = 36 };
        button.SetResourceReference(StyleProperty, "LedgerPillButton");
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new PackIcon { Kind = icon, Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = title, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        button.Content = content;
        button.Click += (_, _) => click();
        return button;
    }

    private void Save()
    {
        if (_grid is not null && (!_grid.CommitEdit(DataGridEditingUnit.Cell, true)
            || !_grid.CommitEdit(DataGridEditingUnit.Row, true))) return;
        if (_raid is not null) _draft.Text = _raid.Text;
        if (_text is not null) _draft.Text = _text.Text;
        if (!_draft.TryBuild(out var result, out var error)) { _error.Text = error; return; }
        Result = result;
        DialogResult = true;
    }
}
