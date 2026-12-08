using System;
using System.Diagnostics;
using System.Linq;

namespace JX3ConfigSwitcher.Services;

public sealed class GameProcessGuard
{
    private readonly Func<bool>? _isRunningOverride;

    private static readonly string[] ProcessNames =
    {
        "JX3Client",
        "JX3ClientX64",
        "jx3client",
        "jx3clientx64"
    };

    public GameProcessGuard(Func<bool>? isRunningOverride = null)
    {
        _isRunningOverride = isRunningOverride;
    }

    public bool IsGameRunning()
    {
        if (_isRunningOverride is not null)
        {
            return _isRunningOverride();
        }

        // 账本自动扫描每 30 秒在界面线程问一次：只按名字查，并且释放 Process 句柄，
        // 不再枚举全部进程后留下一堆待回收的句柄对象。
        foreach (var name in DistinctProcessNames)
        {
            Process[] matches;
            try
            {
                matches = Process.GetProcessesByName(name);
            }
            catch
            {
                continue;
            }

            foreach (var process in matches)
            {
                process.Dispose();
            }

            if (matches.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    // Windows 进程名不区分大小写，去重后只需要查两次。
    private static readonly string[] DistinctProcessNames =
        ProcessNames.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
