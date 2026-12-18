using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AudioBridge.Nova;

/// <summary>
/// Nova window: one-screen console (status card + deck) instead of the main app's
/// morphing card. All controls are always visible; popups float for device/output/theme
/// and the "more" settings sheet.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppViewModel _viewModel;
    private readonly AudioBridge.Core.ILogger? _log;
    private readonly bool _reducedMotion;
    private Border? _activePopup;
    private bool _pulsing;

    internal MainWindow(AppViewModel viewModel, AudioBridge.Core.ILogger? log = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _log = log;
        DataContext = viewModel;
        _reducedMotion = DetectReducedMotion();
        RootBorder.MouseLeftButtonDown += Root_MouseLeftButtonDown;

        // Rounded clip: WPF's Border clips children to its rectangle, not its rounded
        // corners - without this the aurora glows bleed into the window's corner area.
        SizeChanged += (_, _) => ApplyRoundedClip();
        Loaded += (_, _) => ApplyRoundedClip();

        // Pulse the amber border while the bridge is trying to connect.
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += (_, _) => _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        UpdateBorderPulse();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppViewModel.StatusBrushKey))
            UpdateBorderPulse();
    }

    /// <summary>Pulses the amber stroke overlay while connecting/backing off.</summary>
    private void UpdateBorderPulse()
    {
        var shouldPulse = _viewModel.StatusBrushKey == "ThemeStatusWarning" && !_reducedMotion;
        if (shouldPulse == _pulsing) return;
        _pulsing = shouldPulse;

        if (shouldPulse)
        {
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            var fade = new DoubleAnimation(1, 0.2, TimeSpan.FromMilliseconds(750))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = ease,
            };
            HeroPulse.BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            HeroPulse.BeginAnimation(OpacityProperty, null);
            HeroPulse.Opacity = 1;
        }
    }

    // ------------------------------------------------------------------ popup buttons

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
        => TogglePopup((Button)sender, ThemeOverlay);

    private void MoreButton_Click(object sender, RoutedEventArgs e)
        => TogglePopup((Button)sender, MoreOverlay);

    private void DeviceButton_Click(object sender, RoutedEventArgs e)
        => TogglePopup((Button)sender, DeviceOverlay);

    private void OutputButton_Click(object sender, RoutedEventArgs e)
        => TogglePopup((Button)sender, OutputOverlay);

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        => (Application.Current as App)?.MinimizeToTray();

    /// <summary>Clips the whole visual tree to the window's rounded outline.</summary>
    private void ApplyRoundedClip()
    {
        if (RootGrid.ActualWidth <= 0 || RootGrid.ActualHeight <= 0) return;
        RootGrid.Clip = new RectangleGeometry(
            new Rect(0, 0, RootGrid.ActualWidth, RootGrid.ActualHeight), 16, 16);
    }

    // ------------------------------------------------------------------ popup geometry

    private void TogglePopup(Button anchor, Border overlay)
    {
        if (_activePopup == overlay)
        {
            CloseAllPopups();
            return;
        }

        CloseAllPopups();

        var transform = anchor.TransformToVisual(RootGrid);
        var origin = transform.Transform(new Point(0, 0));
        var anchorRect = new Rect(origin.X, origin.Y, anchor.ActualWidth, anchor.ActualHeight);

        overlay.Visibility = Visibility.Visible;
        overlay.UpdateLayout();

        var left = anchorRect.Left;
        left = Math.Max(10, Math.Min(left, RootGrid.ActualWidth - overlay.ActualWidth - 10));

        var top = anchorRect.Bottom + 6;
        top = Math.Max(10, Math.Min(top, RootGrid.ActualHeight - overlay.ActualHeight - 10));

        overlay.Margin = new Thickness(left, top, 0, 0);
        _activePopup = overlay;
        PopupBackdrop.Visibility = Visibility.Visible;
    }

    private void CloseAllPopups()
    {
        DeviceOverlay.Visibility = Visibility.Collapsed;
        OutputOverlay.Visibility = Visibility.Collapsed;
        ThemeOverlay.Visibility = Visibility.Collapsed;
        MoreOverlay.Visibility = Visibility.Collapsed;
        PopupBackdrop.Visibility = Visibility.Collapsed;
        _activePopup = null;
    }

    private void PopupBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseAllPopups();

    // ------------------------------------------------------------------ list interaction
    // Clicking ANY entry is an explicit action (connect / select), even when it is the
    // entry that is already selected - selection-change events do not fire for those.

    private void DeviceList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindListBoxItem(e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: DeviceItem item })
        {
            _viewModel.UserSelectDevice(item);
            CloseAllPopups();
            e.Handled = true;
        }
    }

    private void OutputList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindListBoxItem(e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: OutputItem item })
        {
            _viewModel.SelectedOutputItem = item;
            CloseAllPopups();
            e.Handled = true;
        }
    }

    private void ThemeOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            _viewModel.ThemeName = tag;
            CloseAllPopups();
        }
    }

    private static ListBoxItem? FindListBoxItem(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is ListBoxItem item) return item;
            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    // ------------------------------------------------------------------ window dragging

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.OriginalSource is DependencyObject src && IsInsideInteractive(src)) return;
        try { DragMove(); } catch { /* DragMove requires a pressed left button */ }
    }

    private static bool IsInsideInteractive(DependencyObject source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is ButtonBase or Slider or Thumb or ListBoxItem or CheckBox or ComboBox)
                return true;
            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    /// <summary>Respects the Windows "show animations" accessibility setting when present.</summary>
    private static bool DetectReducedMotion()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics");
            return key?.GetValue("MinAnimate") as string == "0";
        }
        catch
        {
            return false;
        }
    }
}