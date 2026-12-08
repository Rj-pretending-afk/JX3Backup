using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using JX3ConfigSwitcher.ViewModels;

namespace JX3ConfigSwitcher.Views;

public partial class ScreenshotManagerView : UserControl
{
    private readonly DispatcherTimer _slideshowTimer;
    private Point _cropStart;
    private Rect _cropSelection;
    private bool _isSelectingCrop;

    public ScreenshotManagerView()
    {
        InitializeComponent();
        _slideshowTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _slideshowTimer.Tick += (_, _) => ViewModel?.NextCommand.Execute(null);
        Unloaded += (_, _) => _slideshowTimer.Stop();
        // 截图在第一次真正显示这一页时才读取（启动时不读，避免拖慢启动）。
        IsVisibleChanged += (_, _) => LoadScreenshotsIfVisible();
        DataContextChanged += (_, _) => LoadScreenshotsIfVisible();
    }

    private void LoadScreenshotsIfVisible()
    {
        if (IsVisible)
        {
            ViewModel?.EnsureLoaded();
        }
    }

    private ScreenshotManagerViewModel? ViewModel => DataContext as ScreenshotManagerViewModel;

    private void StartCrop_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.PreviewSource is null)
        {
            return;
        }

        ViewModel.Zoom = 1;
        CropOverlay.Visibility = Visibility.Visible;
        CropToolbar.Visibility = Visibility.Visible;
        CropRectangle.Visibility = Visibility.Collapsed;
        _cropSelection = Rect.Empty;
    }

    private void CancelCrop_Click(object sender, RoutedEventArgs e) => EndCropMode();

    private void SaveCrop_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.PreviewSource is not { } source || _cropSelection.IsEmpty)
        {
            return;
        }

        var imageBounds = GetDisplayedImageBounds(source.PixelWidth, source.PixelHeight);
        var selected = Rect.Intersect(_cropSelection, imageBounds);
        if (selected.Width < 2 || selected.Height < 2)
        {
            return;
        }

        var scaleX = source.PixelWidth / imageBounds.Width;
        var scaleY = source.PixelHeight / imageBounds.Height;
        var crop = new Int32Rect(
            (int)Math.Round((selected.X - imageBounds.X) * scaleX),
            (int)Math.Round((selected.Y - imageBounds.Y) * scaleY),
            Math.Max(1, (int)Math.Round(selected.Width * scaleX)),
            Math.Max(1, (int)Math.Round(selected.Height * scaleY)));
        ViewModel.SaveCrop(crop);
        EndCropMode();
    }

    private void CropOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _cropStart = e.GetPosition(CropOverlay);
        _isSelectingCrop = true;
        CropOverlay.CaptureMouse();
        CropRectangle.Visibility = Visibility.Visible;
        UpdateCropRectangle(_cropStart, _cropStart);
    }

    private void CropOverlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isSelectingCrop)
        {
            return;
        }

        UpdateCropRectangle(_cropStart, e.GetPosition(CropOverlay));
    }

    private void CropOverlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isSelectingCrop)
        {
            return;
        }

        UpdateCropRectangle(_cropStart, e.GetPosition(CropOverlay));
        _isSelectingCrop = false;
        CropOverlay.ReleaseMouseCapture();
    }

    private void UpdateCropRectangle(Point start, Point end)
    {
        var left = Math.Clamp(Math.Min(start.X, end.X), 0, CropOverlay.ActualWidth);
        var top = Math.Clamp(Math.Min(start.Y, end.Y), 0, CropOverlay.ActualHeight);
        var right = Math.Clamp(Math.Max(start.X, end.X), 0, CropOverlay.ActualWidth);
        var bottom = Math.Clamp(Math.Max(start.Y, end.Y), 0, CropOverlay.ActualHeight);
        _cropSelection = new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        Canvas.SetLeft(CropRectangle, left);
        Canvas.SetTop(CropRectangle, top);
        CropRectangle.Width = _cropSelection.Width;
        CropRectangle.Height = _cropSelection.Height;
    }

    private Rect GetDisplayedImageBounds(int pixelWidth, int pixelHeight)
    {
        var width = Math.Max(1, CropOverlay.ActualWidth);
        var height = Math.Max(1, CropOverlay.ActualHeight);
        var scale = Math.Min(width / pixelWidth, height / pixelHeight);
        var displayedWidth = pixelWidth * scale;
        var displayedHeight = pixelHeight * scale;
        return new Rect(
            (width - displayedWidth) / 2,
            (height - displayedHeight) / 2,
            displayedWidth,
            displayedHeight);
    }

    private void EndCropMode()
    {
        _isSelectingCrop = false;
        CropOverlay.ReleaseMouseCapture();
        CropOverlay.Visibility = Visibility.Collapsed;
        CropToolbar.Visibility = Visibility.Collapsed;
        CropRectangle.Visibility = Visibility.Collapsed;
        _cropSelection = Rect.Empty;
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.PreviewSource is null)
        {
            return;
        }

        var window = new ScreenshotFullscreenWindow(ViewModel, autoStart: false);
        if (Window.GetWindow(this) is { } owner)
        {
            window.Owner = owner;
        }

        window.ShowDialog();
    }

    private void FullscreenSlideshow_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.PreviewSource is null)
        {
            return;
        }

        var window = new ScreenshotFullscreenWindow(ViewModel, autoStart: true);
        if (Window.GetWindow(this) is { } owner)
        {
            window.Owner = owner;
        }

        window.ShowDialog();
    }

    private void Slideshow_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshowTimer.IsEnabled)
        {
            _slideshowTimer.Stop();
            SlideshowButton.Content = "幻灯片";
            return;
        }

        if (ViewModel?.Screenshots.Count > 0)
        {
            _slideshowTimer.Start();
            SlideshowButton.Content = "停止幻灯片";
        }
    }

    private void PreviewViewport_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ViewModel is null || Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        if (e.Delta > 0)
        {
            ViewModel.ZoomInCommand.Execute(null);
        }
        else
        {
            ViewModel.ZoomOutCommand.Execute(null);
        }

        e.Handled = true;
    }

    private void View_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase
            or ComboBox or DatePicker or Slider or PasswordBox)
        {
            return;
        }

        if (e.Key == Key.Left)
        {
            ExecuteIfAvailable(ViewModel.PreviousCommand);
            e.Handled = true;
        }
        else if (e.Key == Key.Right)
        {
            ExecuteIfAvailable(ViewModel.NextCommand);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            ExecuteIfAvailable(ViewModel.DeleteSelectedCommand);
            e.Handled = true;
        }
        else if (e.Key == Key.F11)
        {
            Fullscreen_Click(sender, e);
            e.Handled = true;
        }
    }

    private static void ExecuteIfAvailable(ICommand command)
    {
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}

internal sealed class ScreenshotFullscreenWindow : Window
{
    private readonly ScreenshotManagerViewModel _viewModel;
    private readonly DispatcherTimer _timer;
    private readonly Image _image;

    public ScreenshotFullscreenWindow(ScreenshotManagerViewModel viewModel, bool autoStart)
    {
        _viewModel = viewModel;
        Title = "截图全屏";
        WindowStyle = WindowStyle.None;
        WindowState = WindowState.Maximized;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        Topmost = true;

        _image = new Image
        {
            Source = viewModel.PreviewSource,
            Stretch = Stretch.Uniform
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Content = _image;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) =>
        {
            _viewModel.NextCommand.Execute(null);
            _image.Source = _viewModel.PreviewSource;
        };
        KeyDown += OnKeyDown;
        MouseLeftButtonDown += (_, _) => ToggleSlideshow();
        Closed += (_, _) => _timer.Stop();
        if (autoStart)
        {
            Loaded += (_, _) => _timer.Start();
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.F11)
        {
            Close();
        }
        else if (e.Key == Key.Left)
        {
            _viewModel.PreviousCommand.Execute(null);
            _image.Source = _viewModel.PreviewSource;
        }
        else if (e.Key == Key.Right)
        {
            _viewModel.NextCommand.Execute(null);
            _image.Source = _viewModel.PreviewSource;
        }
        else if (e.Key is Key.Space or Key.F5)
        {
            ToggleSlideshow();
        }
    }

    private void ToggleSlideshow()
    {
        if (_timer.IsEnabled)
        {
            _timer.Stop();
        }
        else
        {
            _timer.Start();
        }
    }
}
