using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JX3ConfigSwitcher.Services;
using FolderBrowserDialog = System.Windows.Forms.FolderBrowserDialog;
using DialogResult = System.Windows.Forms.DialogResult;
using MessageBox = JX3ConfigSwitcher.Views.AppDialog;

namespace JX3ConfigSwitcher.ViewModels;

public sealed record ScreenshotItem(
    string FilePath,
    string FileName,
    DateTime ModifiedAt,
    long Size,
    BitmapSource Thumbnail)
{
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

    private readonly SettingsService _settingsService;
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

        Refresh();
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
        PreviewSource = value is null ? null : LoadBitmap(value.FilePath, 0);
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
        var selectedPath = SelectedScreenshot?.FilePath;
        Screenshots.Clear();
        if (!Directory.Exists(ScreenshotDirectory))
        {
            SelectedScreenshot = null;
            StatusMessage = "截图目录不存在。";
            return;
        }

        foreach (var path in SafeFiles(ScreenshotDirectory)
                     .Where(path => SupportedExtensions.Contains(Path.GetExtension(path)))
                     .OrderByDescending(File.GetLastWriteTime))
        {
            try
            {
                var info = new FileInfo(path);
                Screenshots.Add(new ScreenshotItem(
                    path,
                    info.Name,
                    info.LastWriteTime,
                    info.Length,
                    LoadBitmap(path, 220)));
            }
            catch
            {
                // Ignore incomplete or unsupported image files while the game is still writing them.
            }
        }

        SelectedScreenshot = Screenshots.FirstOrDefault(item => string.Equals(item.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase))
            ?? Screenshots.FirstOrDefault();
        StatusMessage = $"已读取 {Screenshots.Count} 张截图。";
        OnPropertyChanged(nameof(PositionText));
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
