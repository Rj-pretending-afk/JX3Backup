using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace JX3ConfigSwitcher.Ledger;

public partial class LedgerView : UserControl
{
    public LedgerView()
    {
        InitializeComponent();
    }

    /// <summary>Ctrl+左键点击矩阵里的 boss 圆点 = 手动翻转已打/未打（覆盖茗伊同步）。普通点击不动，避免误触。</summary>
    private void ProfileCdDot_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)
            && sender is FrameworkElement { DataContext: ProfileCdDotViewModel dot }
            && DataContext is LedgerViewModel viewModel)
        {
            viewModel.ToggleProfileCdBoss(dot);
            e.Handled = true;
        }
    }

    private void OverviewSessionGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid)
        {
            return;
        }

        var element = e.OriginalSource as DependencyObject;
        while (element is not null && element is not DataGridRow)
        {
            element = VisualTreeHelper.GetParent(element);
        }

        if (element is DataGridRow row)
        {
            row.DetailsVisibility = row.DetailsVisibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }
}
