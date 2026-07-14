using System.Windows;
using System.Windows.Controls;

namespace JX3ConfigSwitcher.Views;

/// <summary>设置：游戏路径/扫描 + 云同步 + 清理 + Profile 管理。内容 DataContext = 备份 MainViewModel；
/// Profile 新建/删除 由主壳接管（通过下面两个事件）。</summary>
public partial class BackupSettingsView : UserControl
{
    public event RoutedEventHandler? CreateProfileRequested;
    public event RoutedEventHandler? DeleteProfileRequested;

    public BackupSettingsView()
    {
        InitializeComponent();
    }

    private void NewProfile_Click(object sender, RoutedEventArgs e) => CreateProfileRequested?.Invoke(this, e);
    private void DeleteProfile_Click(object sender, RoutedEventArgs e) => DeleteProfileRequested?.Invoke(this, e);
}
