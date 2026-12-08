using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using JX3ConfigSwitcher.Controls;
using JX3ConfigSwitcher.Services;
using MessageBox = JX3ConfigSwitcher.Views.AppDialog;

namespace JX3ConfigSwitcher;

public partial class App : Application
{
    private const int RecentInputLimit = 24;
    private readonly Queue<string> _recentInput = new();
    private bool _recoverableErrorDialogPending;
    private SingleInstanceLease? _instanceLease;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _instanceLease = new SingleInstanceLease(AppContext.BaseDirectory);
        if (!_instanceLease.IsPrimary)
        {
            SingleInstanceLease.ActivateExisting();
            Shutdown();
            return;
        }

        // 任何没接住的 UI 线程异常都写到日志，方便定位"一开就闪退"。
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteCrashLog(args.ExceptionObject as Exception, "AppDomain");
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        InputManager.Current.PreProcessInput += OnPreProcessInput;

        try
        {
            // 总数据导入先在运行中完成校验和暂存，下一次启动时才替换 data/，避免 SQLite 文件锁。
            TotalDataBackupService.ApplyPendingImportIfPresent();
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            WriteCrashLog(ex, "OnStartup");
            MessageBox.Show(
                $"剑3备份器启动失败。\n\n{ex.Message}\n\n详情见 data/startup-error.log。",
                "启动失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception, "Dispatcher");
        if (!IsRecoverableInputException(e.Exception))
        {
            return;
        }

        e.Handled = true;
        if (_recoverableErrorDialogPending)
        {
            return;
        }

        _recoverableErrorDialogPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                MessageBox.Show(
                    "刚才的界面操作发生异常，程序已阻止退出。诊断信息已写入 data/crash-report.log。",
                    "操作未完成",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                _recoverableErrorDialogPending = false;
            }
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instanceLease?.Dispose();
        InputManager.Current.PreProcessInput -= OnPreProcessInput;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        base.OnExit(e);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception, "TaskScheduler");
        e.SetObserved();
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is not KeyEventArgs keyEvent
            || keyEvent.RoutedEvent != Keyboard.KeyDownEvent)
        {
            return;
        }

        var key = keyEvent.Key == Key.System ? keyEvent.SystemKey : keyEvent.Key;
        var focus = Keyboard.FocusedElement?.GetType().Name ?? "none";
        var entry = $"{DateTime.Now:HH:mm:ss.fff} key={key} modifiers={Keyboard.Modifiers} focus={focus}";
        lock (_recentInput)
        {
            _recentInput.Enqueue(entry);
            while (_recentInput.Count > RecentInputLimit)
            {
                _recentInput.Dequeue();
            }
        }
    }

    private void WriteCrashLog(Exception? ex, string source)
    {
        if (ex is null)
        {
            return;
        }

        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(dir);
            var process = Process.GetCurrentProcess();
            var focused = Keyboard.FocusedElement as DependencyObject;
            string[] recentInput;
            lock (_recentInput)
            {
                recentInput = _recentInput.ToArray();
            }

            var report = new StringBuilder()
                .AppendLine($"[{source}] {DateTime.Now:O}")
                .AppendLine($"Version: {Assembly.GetEntryAssembly()?.GetName().Version}")
                .AppendLine($"OS: {Environment.OSVersion}; 64-bit={Environment.Is64BitProcess}")
                .AppendLine($"Process: {process.ProcessName} pid={process.Id}; thread={Environment.CurrentManagedThreadId}")
                .AppendLine($"BaseDirectory: {AppContext.BaseDirectory}")
                .AppendLine($"Window: {DescribeWindow(MainWindow)}")
                .AppendLine($"Focus: {DescribeFocus(focused)}")
                .AppendLine("Recent key-down events:")
                .AppendLine(recentInput.Length == 0 ? "  (none)" : string.Join(Environment.NewLine, recentInput.Select(item => $"  {item}")))
                .AppendLine("Exception:")
                .AppendLine(ex.ToString())
                .AppendLine()
                .ToString();

            File.AppendAllText(Path.Combine(dir, "startup-error.log"), report);
            File.AppendAllText(Path.Combine(dir, "crash-report.log"), report);
        }
        catch
        {
            // 连日志都写不了就算了。
        }
    }

    private static string DescribeWindow(Window? window)
    {
        if (window is null)
        {
            return "none";
        }

        return $"{window.GetType().Name}; active={window.IsActive}; visible={window.IsVisible}; state={window.WindowState}";
    }

    private static bool IsRecoverableInputException(Exception exception)
    {
        if (exception is not (InvalidOperationException or ArgumentException))
        {
            return false;
        }

        var stack = exception.ToString();
        return stack.Contains("System.Windows.Input.InputManager.ProcessStagingArea", StringComparison.Ordinal)
            && stack.Contains("JX3ConfigSwitcher.", StringComparison.Ordinal);
    }

    private static string DescribeFocus(DependencyObject? focused)
    {
        if (focused is null)
        {
            return "none";
        }

        var parts = new List<string>();
        var current = focused;
        for (var depth = 0; current is not null && depth < 8; depth++)
        {
            var name = current is FrameworkElement element && !string.IsNullOrWhiteSpace(element.Name)
                ? $"#{element.Name}"
                : string.Empty;
            parts.Add(current.GetType().Name + name);
            current = DependencyObjectTraversal.ParentOf(current);
        }

        return string.Join(" <- ", parts);
    }

}
