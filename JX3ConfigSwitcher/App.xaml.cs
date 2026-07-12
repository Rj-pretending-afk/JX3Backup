using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using MessageBox = JX3ConfigSwitcher.Views.AppDialog;

namespace JX3ConfigSwitcher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 任何没接住的 UI 线程异常都写到日志，方便定位"一开就闪退"。
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteCrashLog(args.ExceptionObject as Exception, "AppDomain");

        try
        {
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
    }

    private static void WriteCrashLog(Exception? ex, string source)
    {
        if (ex is null)
        {
            return;
        }

        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "data");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "startup-error.log"),
                $"[{source}] {DateTime.Now:O}\n{ex}\n\n");
        }
        catch
        {
            // 连日志都写不了就算了。
        }
    }
}
