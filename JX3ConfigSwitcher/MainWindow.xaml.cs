using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using JX3ConfigSwitcher.Ledger;
using JX3ConfigSwitcher.Profiles;
using JX3ConfigSwitcher.Theme;
using JX3ConfigSwitcher.Views;
using MaterialDesignThemes.Wpf;
using MessageBox = JX3ConfigSwitcher.Views.AppDialog;

namespace JX3ConfigSwitcher;

/// <summary>
/// 剑3备份器主壳：账本(首页，默认 Boss CD) / 备份 / 宏库 / 截图管理 四个模块共用顶栏选的 Profile。
/// 账本走 ShellProfileStore；备份器(MainViewModel)通过 ShellBackupProfileApi 跟随同一套 Profile。
/// </summary>
public partial class MainWindow : Window
{
    private readonly ShellProfileStore _profileStore = new();
    private readonly ShellPrefs _shellPrefs = new();
    private readonly BackupView? _backupView;
    private readonly ViewModels.MainViewModel? _backupViewModel;
    private readonly LedgerViewModel? _ledgerViewModel;
    private BackupSettingsView? _settingsView;
    private bool _isLoadingProfile;
    private bool _syncingSectCombo;

    public MainWindow()
    {
        TraceStartup("MainWindow:begin");
        InitializeComponent();
        TraceStartup("MainWindow:xaml-ready");

        // 备份器视图 + VM，接到壳的 ShellProfileStore（账本/备份共用一套 profile）。
        _backupView = BackupWindowFactory.CreateView(hostApi: new ShellBackupProfileApi(_profileStore)) as BackupView;
        TraceStartup("MainWindow:backup-view-ready");
        _backupViewModel = _backupView?.DataContext as ViewModels.MainViewModel;
        BackupHost.Content = _backupView;

        _ledgerViewModel = new LedgerViewModel(_profileStore, new LedgerRepository(), _backupViewModel);
        TraceStartup("MainWindow:ledger-vm-ready");
        LedgerHost.Content = new LedgerView { DataContext = _ledgerViewModel };
        TraceStartup("MainWindow:ledger-view-ready");

        if (_backupViewModel is not null)
        {
            MacroHost.Content = new MacroPresetManagerView { DataContext = _backupViewModel.MacroPresetManager };
            ScreenshotHost.Content = new ScreenshotManagerView { DataContext = _backupViewModel.ScreenshotManager };
            // 从备份视图抽出来的顶层模块：账号归属 + 设置，都用同一个备份 VM。
            AccountHost.Content = new AccountOwnershipView { DataContext = _backupViewModel };
            _settingsView = new BackupSettingsView { DataContext = _backupViewModel };
            _settingsView.CreateProfileRequested += CreateShellProfile_Click;
            _settingsView.DeleteProfileRequested += DeleteShellProfile_Click;
            _settingsView.SectSelector.ItemsSource = MenpaiPalette.All;
            _settingsView.SectSelector.SelectionChanged += SectCombo_SelectionChanged;
            SettingsHost.Content = _settingsView;
        }

        ReloadShellProfiles();
        TraceStartup("MainWindow:profiles-ready");

        if (_backupViewModel is not null)
        {
            _backupViewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ViewModels.MainViewModel.HasValidGamePath)
                    && _backupViewModel.HasValidGamePath)
                {
                    ModuleTabs.SelectedIndex = 0;
                }
            };
            ModuleTabs.SelectedIndex = _backupViewModel.HasValidGamePath ? 0 : 5;
        }

        StateChanged += (_, _) =>
            MaxIcon.Kind = WindowState == WindowState.Maximized
                ? PackIconKind.WindowRestore
                : PackIconKind.WindowMaximize;
        TraceStartup("MainWindow:end");
    }

    private static void TraceStartup(string message)
    {
        try
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "startup-trace.log"), $"{DateTime.Now:O} {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    /// <summary>切到「账本」标签时重读一遍角色/CD——刚在账号归属里分配完角色，回账本能立刻刷出来。</summary>
    private void ModuleTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, ModuleTabs))
        {
            return;
        }

        if (_backupViewModel is { HasValidGamePath: false }
            && ModuleTabs.SelectedItem is TabItem { Tag: not "设置" })
        {
            ModuleTabs.SelectedIndex = 5;
            return;
        }

        if (ModuleTabs.SelectedItem is TabItem { Tag: "账本" })
        {
            _ledgerViewModel?.ReloadProfiles((ShellProfileCombo.SelectedItem as ShellProfileRecord)?.Id);
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ShellProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingProfile || ShellProfileCombo.SelectedItem is not ShellProfileRecord profile)
        {
            return;
        }

        _shellPrefs.LastProfileName = profile.Name;
        SyncProfile(profile);
    }

    private void CreateShellProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = InputDialog.Ask("新建 Profile", "输入用户名称。角色可以在账本页分配给任意 profile。", "");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var profile = _profileStore.GetProfiles()
                .FirstOrDefault(item => string.Equals(item.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? _profileStore.CreateProfile(name);
        ReloadShellProfiles(profile.Id);
    }

    private void DeleteShellProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ShellProfileCombo.SelectedItem is not ShellProfileRecord profile)
        {
            return;
        }

        if (_profileStore.GetProfiles().Count <= 1)
        {
            MessageBox.Show("至少保留一个 Profile。", "无法删除", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 一级确认：Yes/No。
        var confirm = MessageBox.Show(
            $"确认删除 Profile「{profile.Name}」？\n\n角色数据不会删除，会回到未认领状态；账本历史会保留。",
            "确认删除 Profile", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        // 二级确认：手动输入 Profile 名称，一致才真删，防误删。
        var typed = InputDialog.Ask("二次确认删除", $"请输入 Profile 名称以确认删除：{profile.Name}", "");
        if (!string.Equals(typed?.Trim(), profile.Name, StringComparison.Ordinal))
        {
            MessageBox.Show("名称不一致，已取消删除。", "取消删除", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _profileStore.DeleteProfile(profile.Id);
        ReloadShellProfiles();
    }

    private void ReloadShellProfiles(long? selectedProfileId = null)
    {
        _isLoadingProfile = true;
        var profiles = _profileStore.GetProfiles();
        ShellProfileCombo.ItemsSource = profiles;
        var selected = selectedProfileId is null
            ? profiles.FirstOrDefault(item => string.Equals(item.Name, _shellPrefs.LastProfileName, StringComparison.OrdinalIgnoreCase))
              ?? profiles.FirstOrDefault()
            : profiles.FirstOrDefault(item => item.Id == selectedProfileId.Value) ?? profiles.FirstOrDefault();
        ShellProfileCombo.SelectedItem = selected;
        _shellPrefs.LastProfileName = selected?.Name;
        _isLoadingProfile = false;
        SyncProfile(selected);
    }

    /// <summary>账本按 Id、备份器按 Name 跟随当前 Profile，并把门派色应用到备份视图与 MaterialDesign 主色。</summary>
    private void SyncProfile(ShellProfileRecord? selected)
    {
        _ledgerViewModel?.ReloadProfiles(selected?.Id);
        _backupViewModel?.ReloadProfilesFromHost(selected?.Name);

        var menpai = selected is null
            ? MenpaiPalette.Default
            : MenpaiPalette.Resolve(selected.SectName)
              ?? MenpaiPalette.All.FirstOrDefault(item => string.Equals(item.Hex, selected.AccentHex, StringComparison.OrdinalIgnoreCase))
              ?? MenpaiPalette.Default;

        // 设置页的门派配色下拉框跟随当前 Profile（_syncingSectCombo 防止这次程序设值回环触发换肤）。
        if (_settingsView is not null)
        {
            _syncingSectCombo = true;
            _settingsView.SectSelector.SelectedItem = menpai;
            _syncingSectCombo = false;
        }

        ApplyProfileTheme(menpai);
    }

    /// <summary>在「设置」页选门派色：写进当前 Profile 主题并整窗换肤。</summary>
    private void SectCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingProfile
            || _syncingSectCombo
            || _settingsView?.SectSelector.SelectedItem is not Menpai menpai
            || ShellProfileCombo.SelectedItem is not ShellProfileRecord profile)
        {
            return;
        }

        _profileStore.UpdateProfileTheme(profile.Id, menpai.Name, menpai.Hex);
        ApplyProfileTheme(menpai);
    }

    private void ApplyProfileTheme(Menpai menpai)
    {
        var accent = AccentTheme.ResolveUiAccent(menpai.Name);

        // 主壳 wash 表面（AppBackground/Surface*/Panel* 等 DynamicResource）跟着门派色重算——整窗换肤。
        AccentTheme.Apply(accent);

        try
        {
            var helper = new PaletteHelper();
            var theme = helper.GetTheme();
            theme.SetPrimaryColor(accent);
            helper.SetTheme(theme);
        }
        catch
        {
            // MaterialDesign 主色设置失败不影响功能，忽略。
        }

        _backupView?.ApplyAccent(accent);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _backupViewModel?.SaveAndDispose(Width, Height);
        base.OnClosing(e);
    }
}
