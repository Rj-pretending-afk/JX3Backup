using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Controls;

public sealed class DungeonAutocompleteBox : Grid
{
    private readonly TextBox _input = new();
    private readonly ListBox _matches = new();
    private readonly Popup _popup;
    private readonly DungeonSearchIndex _index;
    private readonly DispatcherTimer _timer;
    private bool _composing;
    private bool _committing;
    public string Text { get => _input.Text; set => _input.Text = value; }

    public DungeonAutocompleteBox(IEnumerable<string> labels)
    {
        _index = new DungeonSearchIndex(labels);
        _input.SetResourceReference(StyleProperty, "MaterialDesignOutlinedTextBox");
        _input.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _input.SetResourceReference(Control.BackgroundProperty, "InputBrush");
        Children.Add(_input);
        _matches.MaxHeight = 240;
        _matches.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
        _matches.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _matches.SetValue(ScrollViewer.CanContentScrollProperty, true);
        _matches.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        var itemStyle = new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 9, 12, 9)));
        _matches.ItemContainerStyle = itemStyle;
        var border = new Border { Child = _matches, BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        border.SetBinding(WidthProperty, new Binding(nameof(ActualWidth)) { Source = _input });
        _popup = new Popup
        {
            Child = border, PlacementTarget = _input, Placement = PlacementMode.Bottom,
            StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.None
        };
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(80)
        };
        _timer.Tick += (_, _) => RefreshMatches();
        _input.TextChanged += (_, _) =>
        {
            if (_committing || _composing || !_input.IsKeyboardFocused) return;
            _timer.Stop();
            _timer.Start();
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(_input, (_, _) => { _composing = true; _timer.Stop(); });
        TextCompositionManager.AddPreviewTextInputUpdateHandler(_input, (_, _) => _composing = true);
        TextCompositionManager.AddPreviewTextInputHandler(_input, (_, _) =>
        {
            _composing = false;
            _timer.Stop();
            _timer.Start();
        });
        _input.PreviewKeyDown += InputKeyDown;
        _input.LostKeyboardFocus += (_, _) =>
        {
            _composing = false;
            _timer.Stop();
            _popup.IsOpen = false;
        };
        _matches.PreviewMouseLeftButtonDown += (_, e) =>
        {
            var source = e.OriginalSource as DependencyObject;
            while (source is not null && source is not ListBoxItem)
                source = DependencyObjectTraversal.ParentOf(source);
            if (source is ListBoxItem { Content: string label })
            {
                Commit(label);
                e.Handled = true;
            }
        };
        Unloaded += (_, _) => { _timer.Stop(); _popup.IsOpen = false; };
    }

    public void FocusInput() { _input.Focus(); _input.SelectAll(); }
    public bool CloseSuggestions()
    {
        _timer.Stop();
        var open = _popup.IsOpen;
        _popup.IsOpen = false;
        return open;
    }

    private void RefreshMatches()
    {
        _timer.Stop();
        if (_composing || !_input.IsKeyboardFocused) return;
        var results = _index.Find(Text);
        _matches.ItemsSource = results;
        _matches.SelectedIndex = -1;
        _popup.IsOpen = results.Count > 0;
    }

    private void InputKeyDown(object sender, KeyEventArgs e)
    {
        if (_composing || e.Key == Key.ImeProcessed) return;
        if (e.Key is Key.Down or Key.Up)
        {
            if (_timer.IsEnabled || !_popup.IsOpen) RefreshMatches();
            if (!_popup.IsOpen) return;
            var direction = e.Key == Key.Down ? 1 : -1;
            _matches.SelectedIndex = Math.Clamp(_matches.SelectedIndex + direction, 0, _matches.Items.Count - 1);
            _matches.ScrollIntoView(_matches.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Tab && _popup.IsOpen)
        {
            if (_matches.SelectedItem is string label) Commit(label);
            else _popup.IsOpen = false;
            e.Handled = e.Key == Key.Enter;
        }
        else if (e.Key == Key.Escape && _popup.IsOpen)
        {
            _popup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void Commit(string label)
    {
        _timer.Stop();
        _committing = true;
        try { Text = label; _popup.IsOpen = false; _input.Focus(); _input.CaretIndex = Text.Length; }
        finally { _committing = false; }
    }
}
