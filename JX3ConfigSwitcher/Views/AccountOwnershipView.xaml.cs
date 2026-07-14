using System.Windows.Controls;

namespace JX3ConfigSwitcher.Views;

/// <summary>账号归属：从备份视图抽出来的顶层模块。DataContext = 备份 MainViewModel。</summary>
public partial class AccountOwnershipView : UserControl
{
    public AccountOwnershipView()
    {
        InitializeComponent();
    }
}
