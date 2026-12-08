using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using JX3ConfigSwitcher.ViewModels;

namespace JX3ConfigSwitcher.Views;

/// <summary>角色归属：账号提供默认归属，角色可以独立覆盖。DataContext = 备份 MainViewModel。</summary>
public partial class AccountOwnershipView : UserControl
{
    public AccountOwnershipView()
    {
        InitializeComponent();
    }

    private void HostRolesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && sender is DataGrid grid)
        {
            viewModel.SetSelectedHostRoles(grid.SelectedItems.Cast<HostRoleViewModel>());
        }
    }

    private void HostRolesGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row is null || row.IsSelected) return;

        grid.SelectedItems.Clear();
        row.IsSelected = true;
        grid.SelectedItem = row.Item;
    }

    private void HostRolesGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not DataGrid grid || DataContext is not MainViewModel viewModel || grid.SelectedItems.Count == 0)
        {
            e.Handled = true;
            return;
        }

        var selected = grid.SelectedItems.Cast<HostRoleViewModel>().ToArray();
        var menu = new ContextMenu();
        var assign = new MenuItem { Header = $"更改归属（{selected.Length}）" };
        foreach (var profileName in viewModel.HostProfileNames)
        {
            var captured = profileName;
            var item = new MenuItem { Header = captured };
            item.Click += (_, _) => viewModel.AssignHostRolesToProfile(selected, captured == "未分配" ? null : captured);
            assign.Items.Add(item);
        }

        menu.Items.Add(assign);
        var follow = new MenuItem { Header = "重新跟随账号默认归属" };
        follow.Click += (_, _) => viewModel.ResetHostRolesToAccount(selected);
        menu.Items.Add(follow);
        menu.Items.Add(new Separator());

        var archive = new MenuItem { Header = "归档选中角色" };
        archive.Click += (_, _) => viewModel.SetHostRolesArchived(selected, true);
        menu.Items.Add(archive);
        var restore = new MenuItem { Header = "恢复选中角色" };
        restore.Click += (_, _) => viewModel.SetHostRolesArchived(selected, false);
        menu.Items.Add(restore);

        grid.ContextMenu = menu;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T target) return target;
            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }
}
