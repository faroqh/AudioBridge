using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AudioBridge.App;

/// <summary>
/// Redesigned compact window: two main sections (button row + device selector) plus the
/// morphing settings surface. All application logic lives in <see cref="AppViewModel"/> /
/// <see cref="AudioBridge.Service.BridgeService"/>; this file only handles input, the
/// dropdown overlays, window dragging and the settings morph animation.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppViewModel _viewModel;
    private bool _settingsOpen;
    private bool _animating;
    private bool _syncingDropdown;
    private readonly bool _reducedMotion;

    internal MainWindow(AppViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _reducedMotion = DetectReducedMotion();
        RootBorder.MouseLeftButtonDown += Root_MouseLeftButtonDown;
    }

    // ------------------------------------------------------------------ buttons

    private void BluetoothButton_Click(object sender, RoutedEventArgs e) =>
        _viewModel.ToggleBluetoothCommand.Execute(null);

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        (Application.Current as App)?.MinimizeToTray();

    // ------------------------------------------------------------------ dragging (borderless window)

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

    // ------------------------------------------------------------------ dropdown overlays

    private void DeviceButton_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceOverlay.Visibility == Visibility.Visible)
        {
            CloseAllDropdowns();
            return;
        }

        _syncingDropdown = true;
        DeviceListbox.SelectedItem = _viewModel.SelectedDevice;
        _syncingDropdown = false;
        OpenDropdown(DeviceButton, DeviceOverlay);
    }

    private void OutputButton_Click(object sender, RoutedEventArgs e)
    {
        if (OutputOverlay.Visibility == Visibility.Visible)
        {
            CloseAllDropdowns();
            return;
        }

        _syncingDropdown = true;
        OutputListbox.SelectedItem = _viewModel.SelectedOutputItem;
        _syncingDropdown = false;
        OpenDropdown(OutputButton, OutputOverlay);
    }

    private void OpenDropdown(Button anchor, Border overlay)
    {
        CloseAllDropdowns();

        var transform = anchor.TransformToVisual(RootGrid);
        var origin = transform.Transform(new Point(0, 0));

        overlay.Width = Math.Min(320, Math.Max(220, RootGrid.ActualWidth - origin.X));
        overlay.Margin = new Thickness(origin.X, origin.Y + anchor.ActualHeight + 6, 0, 0);
        overlay.Visibility = Visibility.Visible;
        DropdownBackdrop.Visibility = Visibility.Visible;
    }

    private void CloseAllDropdowns()
    {
        DeviceOverlay.Visibility = Visibility.Collapsed;
        OutputOverlay.Visibility = Visibility.Collapsed;
        DropdownBackdrop.Visibility = Visibility.Collapsed;
    }

    private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseAllDropdowns();

    private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingDropdown) return;
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is DeviceItem item)
        {
            _viewModel.UserSelectDevice(item);
            CloseAllDropdowns();
        }
    }

    private void OutputList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingDropdown) return;
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is OutputItem item)
        {
            _viewModel.SelectedOutputItem = item;
            CloseAllDropdowns();
        }
    }

    // ------------------------------------------------------------------ settings morph animation

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ToggleSettings();

    private void ToggleSettings()
    {
        if (_animating) return; // repeated clicks during a transition are ignored (no conflicts)
        CloseAllDropdowns();

        if (_reducedMotion)
        {
            if (_settingsOpen) ShowMainInstant();
            else ShowSettingsInstant();
            return;
        }

        _animating = true;
        if (!_settingsOpen) AnimateSettingsOpen();
        else AnimateSettingsClose();
    }

    private void ShowSettingsInstant()
    {
        MainContent.Visibility = Visibility.Collapsed;
        MainContent.Opacity = 1;
        MainContent.BeginAnimation(OpacityProperty, null);

        SettingsSurface.Visibility = Visibility.Visible;
        SettingsSurface.Margin = new Thickness(0);
        SettingsSurface.Width = RootGrid.ActualWidth;
        SettingsSurface.Height = RootGrid.ActualHeight;
        SettingsContent.Opacity = 1;
        SettingsContent.BeginAnimation(OpacityProperty, null);
        _settingsOpen = true;
    }

    private void ShowMainInstant()
    {
        SettingsSurface.Visibility = Visibility.Collapsed;
        SettingsSurface.BeginAnimation(OpacityProperty, null);
        SettingsContent.Opacity = 0;
        MainContent.Visibility = Visibility.Visible;
        MainContent.Opacity = 1;
        MainContent.BeginAnimation(OpacityProperty, null);
        _settingsOpen = false;
    }

    private Rect SettingsButtonRectInRoot()
    {
        var transform = SettingsButton.TransformToVisual(RootGrid);
        var origin = transform.Transform(new Point(0, 0));
        return new Rect(origin.X, origin.Y, SettingsButton.ActualWidth, SettingsButton.ActualHeight);
    }

    private void AnimateSettingsOpen()
    {
        var start = SettingsButtonRectInRoot();
        var targetWidth = RootGrid.ActualWidth;
        var targetHeight = RootGrid.ActualHeight;
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        // 1) Main controls transition out of view...
        var fadeOut = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(110)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };
        fadeOut.Completed += (_, _) =>
        {
            MainContent.Visibility = Visibility.Collapsed;

            // 2) ...the glass surface grows out of the Settings button...
            SettingsSurface.Visibility = Visibility.Visible;
            SettingsSurface.Margin = new Thickness(start.X, start.Y, 0, 0);
            SettingsSurface.Width = start.Width;
            SettingsSurface.Height = start.Height;
            SettingsContent.Opacity = 0;

            var sb = new Storyboard();
            AddDouble(sb, SettingsSurface, "Width", start.Width, targetWidth, 300, ease);
            AddDouble(sb, SettingsSurface, "Height", start.Height, targetHeight, 300, ease);
            AddThickness(sb, SettingsSurface, "Margin",
                new Thickness(start.X, start.Y, 0, 0), new Thickness(0), 300, ease);

            // 3) ...and the settings controls appear inside it.
            AddDouble(sb, SettingsContent, "Opacity", 0, 1, 170, ease, beginMs: 130);

            sb.Completed += (_, _) =>
            {
                _settingsOpen = true;
                _animating = false;
            };
            sb.Begin();
        };

        MainContent.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void AnimateSettingsClose()
    {
        // Restore main content invisibly so the button rect is a valid animation target.
        MainContent.Visibility = Visibility.Visible;
        MainContent.Opacity = 0;

        var end = SettingsButtonRectInRoot();
        var startWidth = SettingsSurface.Width;
        var startHeight = SettingsSurface.Height;
        var startMargin = SettingsSurface.Margin;
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        // 1) Settings controls disappear...
        var contentFade = new DoubleAnimation(SettingsContent.Opacity, 0,
            new Duration(TimeSpan.FromMilliseconds(100)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };
        contentFade.Completed += (_, _) =>
        {
            // 2) ...the surface contracts back toward the Settings button...
            var sb = new Storyboard();
            AddDouble(sb, SettingsSurface, "Width", startWidth, end.Width, 280, ease);
            AddDouble(sb, SettingsSurface, "Height", startHeight, end.Height, 280, ease);
            AddThickness(sb, SettingsSurface, "Margin", startMargin,
                new Thickness(end.X, end.Y, 0, 0), 280, ease);

            sb.Completed += (_, _) =>
            {
                SettingsSurface.Visibility = Visibility.Collapsed;
                SettingsContent.Opacity = 0;

                // 3) ...and the main interface returns.
                var fadeIn = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(130)))
                {
                    EasingFunction = ease,
                };
                fadeIn.Completed += (_, _) =>
                {
                    _settingsOpen = false;
                    _animating = false;
                };
                MainContent.BeginAnimation(OpacityProperty, fadeIn);
            };
            sb.Begin();
        };

        SettingsContent.BeginAnimation(OpacityProperty, contentFade);
    }

    private static void AddDouble(Storyboard sb, DependencyObject target, string property,
        double from, double to, int ms, IEasingFunction ease, int beginMs = 0)
    {
        var animation = new DoubleAnimation(from, to, new Duration(TimeSpan.FromMilliseconds(ms)))
        {
            EasingFunction = ease,
            BeginTime = TimeSpan.FromMilliseconds(beginMs),
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        sb.Children.Add(animation);
    }

    private static void AddThickness(Storyboard sb, DependencyObject target, string property,
        Thickness from, Thickness to, int ms, IEasingFunction ease, int beginMs = 0)
    {
        var animation = new ThicknessAnimation(from, to, new Duration(TimeSpan.FromMilliseconds(ms)))
        {
            EasingFunction = ease,
            BeginTime = TimeSpan.FromMilliseconds(beginMs),
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        sb.Children.Add(animation);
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