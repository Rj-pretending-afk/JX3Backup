using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JX3ConfigSwitcher.Services;
using FolderBrowserDialog = System.Windows.Forms.FolderBrowserDialog;
using DialogResult = System.Windows.Forms.DialogResult;
using MessageBox = JX3ConfigSwitcher.Views.AppDialog;

namespace JX3ConfigSwitcher.ViewModels;

public sealed class ScreenshotItem : ObservableObject
{
    private BitmapSource? _thumbnail;

    public ScreenshotItem(string filePath, string fileName, DateTime modifiedAt, long size, BitmapSource? thumbnail = null)
    {
        FilePath = filePath;
        FileName = fileName;
        ModifiedAt = modifiedAt;
        Size = size;
        _thumbnail = thumbnail;
    }

    public string FilePath { get; }
    public string FileName { get; }
    public DateTime ModifiedAt { get; }
    public long Size { get; }

    /// <summary>缩略图在后台线程解码后回填；没解码完之前是 null（界面先显示占位底色）。</summary>
    public BitmapSource? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }

    public string SizeText => Size < 1024 * 1024
        ? $"{Size / 1024d:0} KB"
        : $"{Size / 1024d / 1024d:0.0} MB";
}

public sealed partial class ScreenshotManagerViewModel : ObservableObject
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"
    };

    // 列表里缩略图只显示 88×66，解码到 176 宽足够（留 2 倍给高 DPI）。
    private const int ThumbnailDecodeWidth = 176;

    private readonly SettingsService _settingsService;
    private readonly Dictionary<string, (DateTime ModifiedAt, long Size, BitmapSource Thumbnail)> _thumbnailCache =
        new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _thumbnailLoad;
    private bool _pendingInitialLoad;
    private string _gamePath = string.Empty;

    public ScreenshotManagerViewModel(SettingsService settingsService)
    {
        _settingsService = settingsService;
        ScreenshotDirectory = settingsService.Settings.ScreenshotDirectory ?? string.Empty;
        IncludeInBackups = settingsService.Settings.IncludeScreenshotsInBackups;
        BackupCount = Math.Clamp(settingsService.Settings.ScreenshotBackupCount, 1, 500);
    }

    public ObservableCollection<ScreenshotItem> Screenshots { get; } = new();

    [ObservableProperty]
    private ScreenshotItem? selectedScreenshot;

    [ObservableProperty]
    private BitmapSource? previewSource;

    [ObservableProperty]
    private string screenshotDirectory = string.Empty;

    [ObservableProperty]
    private bool includeInBackups;

    [ObservableProperty]
    private int backupCount = 20;

    [ObservableProperty]
    private double zoom = 1;

    [ObservableProperty]
    private string statusMessage = "选择截图目录或使用自动识别。";

    public int SelectedIndex => SelectedScreenshot is null ? -1 : Screenshots.IndexOf(SelectedScreenshot);
    public string PositionText => Screenshots.Count == 0 ? "0 / 0" : $"{Math.Max(SelectedIndex + 1, 1)} / {Screenshots.Count}";

    public void Initialize(string gamePath)
    {
        _gamePath = gamePath ?? string.Empty;
        if (!Directory.Exists(ScreenshotDirectory))
        {
            ScreenshotDirectory = FindScreenshotDirectory(_gamePath) ?? string.Empty;
        }

        // 启动时不读截图：几百张图同步解码会让整个程序卡好几秒。等第一次打开「截图管理」再读。
        _pendingInitialLoad = true;
    }

    /// <summary>截图页第一次显示时调用：把启动时推迟的读取补上。之后的调用是空操作。</summary>
    public void EnsureLoaded()
    {
        if (_pendingInitialLoad)
        {
            Refresh();
        }
    }

    public void UpdateGamePath(string gamePath)
    {
        _gamePath = gamePath ?? string.Empty;
        if (!Directory.Exists(ScreenshotDirectory))
        {
            ScreenshotDirectory = FindScreenshotDirectory(_gamePath) ?? string.Empty;
        }
    }

    partial void OnSelectedScreenshotChanged(ScreenshotItem? value)
    {
        BitmapSource? preview = null;
        if (value is not null)
        {
            try
            {
                preview = LoadBitmap(value.FilePath, 0);
            }
            catch
            {
                // 列表是先列文件、后解码的：选中的可能是一张打不开的图（比如游戏还在写）。预览留空，不让程序崩。
            }
        }

        PreviewSource = preview;
        Zoom = 1;
        OnPropertyChanged(nameof(SelectedIndex));
        OnPropertyChanged(nameof(PositionText));
    }

    partial void OnScreenshotDirectoryChanged(string value)
    {
        _settingsService.Settings.ScreenshotDirectory = value;
        _settingsService.Save();
    }

    partial void OnIncludeInBackupsChanged(bool value)
    {
        _settingsService.Settings.IncludeScreenshotsInBackups = value;
        _settingsService.Save();
    }

    partial void OnBackupCountChanged(int value)
    {
        var clamped = Math.Clamp(value, 1, 500);
        if (clamped != value)
        {
            BackupCount = clamped;
            return;
        }

        _settingsService.Settings.ScreenshotBackupCount = clamped;
        _settingsService.Save();
    }

    [RelayCommand]
    private void AutoFind()
    {
        ScreenshotDirectory = FindScreenshotDirectory(_gamePath) ?? string.Empty;
        Refresh();
        if (Screenshots.Count == 0)
        {
            StatusMessage = "没有自动找到截图。可手动选择截图目录。";
        }
    }

    [RelayCommand]
    private void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择剑网3截图目录",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(ScreenshotDirectory) ? ScreenshotDirectory : string.Empty
        };
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        ScreenshotDirectory = dialog.SelectedPath;
        Refresh();
    }

    [RelayCommand]
    public void Refresh()
    {
        _pendingInitialLoad = false;
        _thumbnailLoad?.Cancel();
        _thumbnailLoad = null;

        var selectedPath = SelectedScreenshot?.FilePath;
        Screenshots.Clear();
        if (!Directory.Exists(ScreenshotDirectory))
        {
            _thumbnailCache.Clear();
            SelectedScreenshot = null;
            StatusMessage = "截图目录不存在。";
            return;
        }

        // 这里只列文件（很快）；缩略图在后台解码后逐张回填，界面不等它。
        var files = new List<FileInfo>();
        foreach (var path in SafeFiles(ScreenshotDirectory)
                     .Where(path => SupportedExtensions.Contains(Path.GetExtension(path))))
        {
            try
            {
                var info = new FileInfo(path);
                _ = info.Length;
                files.Add(info);
            }
            catch
            {
                // Ignore files that vanish or are unreadable while the game is still writing them.
            }
        }

        var missing = new List<ScreenshotItem>();
        var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in files.OrderByDescending(info => info.LastWriteTime))
        {
            alive.Add(info.FullName);
            var cached = _thumbnailCache.TryGetValue(info.FullName, out var entry)
                         && entry.ModifiedAt == info.LastWriteTime
                         && entry.Size == info.Length
                ? entry.Thumbnail
                : null;
            var item = new ScreenshotItem(info.FullName, info.Name, info.LastWriteTime, info.Length, cached);
            Screenshots.Add(item);
            if (cached is null)
            {
                missing.Add(item);
            }
        }

        foreach (var stale in _thumbnailCache.Keys.Where(key => !alive.Contains(key)).ToList())
        {
            _thumbnailCache.Remove(stale);
        }

        SelectedScreenshot = Screenshots.FirstOrDefault(item => string.Equals(item.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase))
            ?? Screenshots.FirstOrDefault();
        StatusMessage = $"已读取 {Screenshots.Count} 张截图。";
        OnPropertyChanged(nameof(PositionText));
        StartThumbnailLoad(missing);
    }

    private void StartThumbnailLoad(IReadOnlyList<ScreenshotItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var source = new CancellationTokenSource();
        _thumbnailLoad = source;
        var token = source.Token;
        // 界面线程的上下文只在消息循环里才有；拿不到时退回应用的 Dispatcher（单测里两者都没有，就不回填列表）。
        var context = SynchronizationContext.Current
            ?? (Application.Current is { } app
                ? new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher)
                : null);
        _ = Task.Run(() =>
        {
            // 最多 3 路并行：填得够快，又不会把 CPU 占满影响正在运行的游戏。
            var options = new ParallelOptions { MaxDegreeOfParallelism = 3 };
            Parallel.ForEach(items, options, (item, state) =>
            {
                if (token.IsCancellationRequested)
                {
                    state.Stop();
                    return;
                }

                BitmapSource? thumbnail = null;
                try
                {
                    thumbnail = LoadBitmap(item.FilePath, ThumbnailDecodeWidth);
                }
                catch
                {
                    // 游戏还在写的半张图、或解码不了的文件：下面把它从列表里拿掉（和以前同步读取时的行为一致）。
                }

                if (thumbnail is not null)
                {
                    // 位图已 Freeze，可以跨线程；属性变更通知由 WPF 绑定自动切回界面线程。
                    item.Thumbnail = thumbnail;
                }

                // 列表和缓存只在界面线程读写。
                context?.Post(_ =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    if (thumbnail is not null)
                    {
                        // 下次刷新（删除/裁剪后）不用重新解码没变的图。
                        _thumbnailCache[item.FilePath] = (item.ModifiedAt, item.Size, thumbnail);
                        return;
                    }

                    var wasSelected = ReferenceEquals(SelectedScreenshot, item);
                    Screenshots.Remove(item);
                    if (wasSelected)
                    {
                        SelectedScreenshot = Screenshots.FirstOrDefault();
                    }

                    StatusMessage = $"已读取 {Screenshots.Count} 张截图。";
                    OnPropertyChanged(nameof(PositionText));
                }, null);
            });
        }, token);
    }

    [RelayCommand]
    private void Previous()
    {
        if (Screenshots.Count == 0)
        {
            return;
        }

        var index = SelectedIndex <= 0 ? Screenshots.Count - 1 : SelectedIndex - 1;
        SelectedScreenshot = Screenshots[index];
    }

    [RelayCommand]
    private void Next()
    {
        if (Screenshots.Count == 0)
        {
            return;
        }

        var index = SelectedIndex < 0 || SelectedIndex >= Screenshots.Count - 1 ? 0 : SelectedIndex + 1;
        SelectedScreenshot = Screenshots[index];
    }

    [RelayCommand]
    private void ZoomIn() => Zoom = Math.Min(5, Zoom + 0.15);

    [RelayCommand]
    private void ZoomOut() => Zoom = Math.Max(0.1, Zoom - 0.15);

    [RelayCommand]
    private void Fit() => Zoom = 1;

    [RelayCommand]
    private void OpenFolder()
    {
        if (!Directory.Exists(ScreenshotDirectory))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(ScreenshotDirectory) { UseShellExecute = true });
    }

    [RelayCommand]
    private void RevealSelected()
    {
        if (SelectedScreenshot is null || !File.Exists(SelectedScreenshot.FilePath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{SelectedScreenshot.FilePath}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private void CopySelected()
    {
        if (PreviewSource is null)
        {
            return;
        }

        Clipboard.SetImage(PreviewSource);
        StatusMessage = "截图已复制到剪贴板。";
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        if (SelectedScreenshot is null)
        {
            return;
        }

        var item = SelectedScreenshot;
        if (MessageBox.Show($"永久删除截图？\n\n{item.FileName}", "删除截图", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            File.Delete(item.FilePath);
            Refresh();
            StatusMessage = $"已删除：{item.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "删除失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public string? SaveCrop(Int32Rect crop)
    {
        if (PreviewSource is null || SelectedScreenshot is null || crop.Width <= 0 || crop.Height <= 0)
        {
            return null;
        }

        crop.X = Math.Clamp(crop.X, 0, Math.Max(0, PreviewSource.PixelWidth - 1));
        crop.Y = Math.Clamp(crop.Y, 0, Math.Max(0, PreviewSource.PixelHeight - 1));
        crop.Width = Math.Min(crop.Width, PreviewSource.PixelWidth - crop.X);
        crop.Height = Math.Min(crop.Height, PreviewSource.PixelHeight - crop.Y);
        var cropped = new CroppedBitmap(PreviewSource, crop);
        var output = Path.Combine(
            Path.GetDirectoryName(SelectedScreenshot.FilePath)!,
            $"{Path.GetFileNameWithoutExtension(SelectedScreenshot.FilePath)}-crop-{DateTime.Now:yyyyMMdd-HHmmss}.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(cropped));
        using (var stream = File.Create(output))
        {
            encoder.Save(stream);
        }

        Refresh();
        SelectedScreenshot = Screenshots.FirstOrDefault(item => string.Equals(item.FilePath, output, StringComparison.OrdinalIgnoreCase));
        StatusMessage = $"裁剪副本已保存：{Path.GetFileName(output)}";
        return output;
    }

    public IReadOnlyList<string> GetBackupFiles()
    {
        if (!IncludeInBackups || !Directory.Exists(ScreenshotDirectory))
        {
            return Array.Empty<string>();
        }

        return SafeFiles(ScreenshotDirectory)
            .Where(path => SupportedExtensions.Contains(Path.GetExtension(path)))
            .OrderByDescending(File.GetLastWriteTime)
            .Take(BackupCount)
            .ToList();
    }

    private static string? FindScreenshotDirectory(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
        {
            return null;
        }

        var root = Directory.Exists(gamePath) ? gamePath : Path.GetDirectoryName(gamePath);
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        var roots = new List<string>();
        var current = Path.GetFullPath(root);
        for (var depth = 0; depth < 6 && !string.IsNullOrWhiteSpace(current); depth++)
        {
            roots.Add(current);
            current = Directory.GetParent(current)?.FullName ?? string.Empty;
        }

        var candidates = roots.SelectMany(candidateRoot => new[]
        {
            Path.Combine(candidateRoot, "ScreenShot"),
            Path.Combine(candidateRoot, "Screenshots"),
            Path.Combine(candidateRoot, "screenshot"),
            Path.Combine(candidateRoot, "bin", "zhcn", "ScreenShot"),
            Path.Combine(candidateRoot, "bin", "zhcn_hd", "ScreenShot"),
            Path.Combine(candidateRoot, "bin", "zhcn_hd", "Screenshots"),
            Path.Combine(candidateRoot, "bin", "zh", "DCIM"),
            Path.Combine(candidateRoot, "Game", "JX3", "bin", "zhcn", "ScreenShot"),
            Path.Combine(candidateRoot, "Game", "JX3", "bin", "zhcn_hd", "ScreenShot"),
            Path.Combine(candidateRoot, "Game", "JX3", "bin", "zh", "DCIM"),
            Path.Combine(candidateRoot, "SeasunGame", "Game", "JX3", "bin", "zhcn", "ScreenShot"),
            Path.Combine(candidateRoot, "SeasunGame", "Game", "JX3", "bin", "zhcn_hd", "ScreenShot"),
            Path.Combine(candidateRoot, "SeasunGame", "Game", "JX3", "bin", "zh", "DCIM")
        });
        return candidates
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(path => SafeFiles(path).Count(file => SupportedExtensions.Contains(Path.GetExtension(file))))
            .FirstOrDefault();
    }

    private static IEnumerable<string> SafeFiles(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static BitmapSource LoadBitmap(string path, int decodeWidth)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (decodeWidth > 0)
        {
            image.DecodePixelWidth = decodeWidth;
        }
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
