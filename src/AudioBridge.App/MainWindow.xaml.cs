using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace AudioBridge.App;

/// <summary>
/// Code-behind for the AI_UI-ported window. Handles ONLY: window dragging, the four
/// popup overlays, the settings morph animation, the waveform art and trivial button
/// forwards. All state/commands live in <see cref="AppViewModel"/>.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Bar heights from the AI_UI SignalArt design (viewBox 220x56, 27 bars).</summary>
    private static readonly double[] WaveHeights =
        { 4, 7, 5, 13, 9, 20, 32, 15, 26, 47, 32, 18, 37, 53, 31, 22, 40, 27, 13, 22, 11, 8, 12, 5, 6, 4, 3 };

    private readonly AppViewModel _viewModel;
    private bool _settingsOpen;
    private bool _animating;
    private bool _syncingPopup;
    private readonly bool _reducedMotion;
    private Border? _activePopup;

    private readonly AudioBridge.Core.ILogger? _log;

    internal MainWindow(AppViewModel viewModel, AudioBridge.Core.ILogger? log = null)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _log = log;
        DataContext = viewModel;
        _reducedMotion = DetectReducedMotion();
        RootBorder.MouseLeftButtonDown += Root_MouseLeftButtonDown;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += (_, _) => BuildWaveform(_viewModel.IsPhoneConnected);
    }

    /// <summary>
    /// Requests the native Windows 11 acrylic/mica backdrop (DWM-blurred desktop behind
    /// the semi-transparent panel). Unsupported platforms (Win10, older builds) simply
    /// keep the plain semi-transparent panel — no visual breakage.
    /// </summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var backdrop = DwmBackdropTransient; // acrylic-style blur
            var hr = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
            _log?.Info(hr == 0
                ? "Acrylic backdrop enabled (DWMWA_SYSTEMBACKDROP_TYPE)."
                : $"Acrylic backdrop unavailable (HRESULT 0x{hr:X8}); keeping plain panel.");
        }
        catch
        {
            // Backdrop is a visual enhancement only.
        }
    }

    private const int DwmwaSystemBackdropType = 38;
    private const int DwmBackdropTransient = 3; // DWMSBT_TRANSIENTWINDOW (acrylic blur)

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute,
        ref int value, int size);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppViewModel.IsPhoneConnected) ||
            e.PropertyName == nameof(AppViewModel.ThemeName))
        {
            BuildWaveform(_viewModel.IsPhoneConnected);
        }
    }

    // ------------------------------------------------------------------ buttons

    private void BluetoothButton_Click(object sender, RoutedEventArgs e) =>
        _viewModel.ToggleRadioCommand.Execute(null);

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        (Application.Current as App)?.MinimizeToTray();

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ToggleSettings();

    private void ActionsButton_Click(object sender, RoutedEventArgs e) =>
        TogglePopup(ActionsButton, ActionsOverlay, rightAlign: true);

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        // Works from both the card's theme button and the one inside Settings.
        if (sender is Button anchor) TogglePopup(anchor, ThemeOverlay, rightAlign: true);
    }

    private void DeviceButton_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        TogglePopup(ActionsButton, ActionsOverlay, rightAlign: true);
    }

    private void ThemeOption_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string name) _viewModel.ThemeName = name;
        CloseAllPopups();
    }

    private void ActionOption_Click(object sender, RoutedEventArgs e)
    {
        switch ((sender as FrameworkElement)?.Tag as string)
        {
            case "forget": _viewModel.ForgetCommand.Execute(null); break;
            case "copy": _viewModel.CopyDiagnosticsCommand.Execute(null); break;
            case "reset": _viewModel.ResetSettingsCommand.Execute(null); break;
        }

        CloseAllPopups();
    }

    // ------------------------------------------------------------------ popup management

    private void DeviceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activePopup == DeviceOverlay)
        {
            CloseAllPopups();
            return;
        }

        _syncingPopup = true;
        DeviceListbox.SelectedItem = _viewModel.SelectedDevice;
        _syncingPopup = false;
        OpenPopup(DeviceButton, DeviceOverlay, above: false, rightAlign: false);
    }

    private void OutputButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activePopup == OutputOverlay)
        {
            CloseAllPopups();
            return;
        }

        _syncingPopup = true;
        OutputListbox.SelectedItem = _viewModel.SelectedOutputItem;
        _syncingPopup = false;
        OpenPopup(OutputButton, OutputOverlay, above: true, rightAlign: false);
    }

    private void TogglePopup(Button anchor, Border overlay, bool rightAlign)
    {
        if (_activePopup == overlay)
        {
            CloseAllPopups();
            return;
        }

        OpenPopup(anchor, overlay, above: false, rightAlign);
    }

    private void OpenPopup(Button anchor, Border overlay, bool above, bool rightAlign)
    {
        CloseAllPopups();

        var transform = anchor.TransformToVisual(CardGrid);
        var origin = transform.Transform(new Point(0, 0));
        var anchorRect = new Rect(origin.X, origin.Y, anchor.ActualWidth, anchor.ActualHeight);

        overlay.MinWidth = 168;
        overlay.Width = rightAlign ? double.NaN : Math.Max(168, anchorRect.Width);

        overlay.Visibility = Visibility.Visible;
        overlay.UpdateLayout();

        var left = rightAlign ? anchorRect.Right - overlay.ActualWidth : anchorRect.Left;
        left = Math.Max(8, Math.Min(left, CardGrid.ActualWidth - overlay.ActualWidth - 8));

        var top = above ? anchorRect.Top - overlay.ActualHeight - 6 : anchorRect.Bottom + 6;
        top = Math.Max(8, Math.Min(top, CardGrid.ActualHeight - overlay.ActualHeight - 8));

        overlay.Margin = new Thickness(left, top, 0, 0);
        _activePopup = overlay;
        PopupBackdrop.Visibility = Visibility.Visible;
    }

    private void CloseAllPopups()
    {
        ThemeOverlay.Visibility = Visibility.Collapsed;
        DeviceOverlay.Visibility = Visibility.Collapsed;
        ActionsOverlay.Visibility = Visibility.Collapsed;
        OutputOverlay.Visibility = Visibility.Collapsed;
        PopupBackdrop.Visibility = Visibility.Collapsed;
        _activePopup = null;
    }

    private void PopupBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseAllPopups();

    private void DeviceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingPopup) return;
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is DeviceItem item)
        {
            _viewModel.UserSelectDevice(item);
            CloseAllPopups();
        }
    }

    /// <summary>
    /// Clicking ANY device entry always means "connect to this device" — even when it is
    /// already the selected one (selection changes don't fire for the current selection,
    /// which made reconnecting to the same phone after a disconnect impossible).
    /// </summary>
    private void DeviceList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_syncingPopup) return;
        if (FindListBoxItem(e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: DeviceItem item })
        {
            _viewModel.UserSelectDevice(item);
            CloseAllPopups();
            e.Handled = true;
        }
    }

    private void OutputList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingPopup) return;
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is OutputItem item)
        {
            _viewModel.SelectedOutputItem = item;
            CloseAllPopups();
        }
    }

    private void OutputList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_syncingPopup) return;
        if (FindListBoxItem(e.OriginalSource as DependencyObject) is ListBoxItem { DataContext: OutputItem item })
        {
            _viewModel.SelectedOutputItem = item;
            CloseAllPopups();
            e.Handled = true;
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

    // ------------------------------------------------------------------ Escape handling

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_activePopup is not null)
            {
                CloseAllPopups();
                e.Handled = true;
            }
            else if (_settingsOpen)
            {
                ToggleSettings();
                e.Handled = true;
            }
        }

        base.OnKeyDown(e);
    }

    // ------------------------------------------------------------------ settings morph animation
    // The glass surface grows out of the Settings button's rect and fills the card,
    // mirroring the AI_UI clip-path morph (inset(gear) -> inset(0)), reversed on close.

    private void ToggleSettings()
    {
        if (_animating) return; // repeated clicks during a transition are ignored
        CloseAllPopups();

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

    private Rect GearRectInCard()
    {
        var transform = SettingsButton.TransformToVisual(CardGrid);
        var origin = transform.Transform(new Point(0, 0));
        return new Rect(origin.X, origin.Y, SettingsButton.ActualWidth, SettingsButton.ActualHeight);
    }

    private void ShowSettingsInstant()
    {
        MainContent.Opacity = 0;
        MainContent.IsHitTestVisible = false;

        SettingsSurface.Visibility = Visibility.Visible;
        SettingsSurface.Margin = new Thickness(0);
        SettingsSurface.Width = CardGrid.ActualWidth;
        SettingsSurface.Height = CardGrid.ActualHeight;
        SettingsContent.Opacity = 1;
        _settingsOpen = true;
    }

    private void ShowMainInstant()
    {
        SettingsSurface.Visibility = Visibility.Collapsed;
        SettingsContent.Opacity = 0;
        MainContent.Opacity = 1;
        MainContent.IsHitTestVisible = true;
        _settingsOpen = false;
    }

    private void AnimateSettingsOpen()
    {
        var start = GearRectInCard();
        var targetWidth = CardGrid.ActualWidth;
        var targetHeight = CardGrid.ActualHeight;
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        // 1) Main controls fade out...
        var fadeOut = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(110)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };
        fadeOut.Completed += (_, _) =>
        {
            MainContent.IsHitTestVisible = false;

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
        MainContent.IsHitTestVisible = true;

        var end = GearRectInCard();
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

    // ------------------------------------------------------------------ waveform art (SignalArt)

    private void BuildWaveform(bool connected)
    {
        if (WaveformCanvas is null) return;
        WaveformCanvas.Children.Clear();

        var stroke = TryFindResource(connected ? "ThemeAccent" : "ThemeMuted") as Brush ?? Brushes.Gray;

        var line = new Line
        {
            X1 = 0, Y1 = 28, X2 = 220, Y2 = 28,
            Stroke = stroke,
            StrokeThickness = 1.2,
            StrokeDashArray = new DoubleCollection { 2, 4 },
            Opacity = 0.36,
        };
        WaveformCanvas.Children.Add(line);

        for (var i = 0; i < WaveHeights.Length; i++)
        {
            var h = connected ? WaveHeights[i] : 3;
            var x = 12 + i * 7.5;
            var bar = new Rectangle
            {
                Width = 2.5,
                Height = h,
                RadiusX = 1.25,
                RadiusY = 1.25,
                Fill = stroke,
                Opacity = 0.48 + 0.52 * (1 - Math.Abs(i - 13) / 13.0),
            };
            Canvas.SetLeft(bar, x - 1.25);
            Canvas.SetTop(bar, 28 - h / 2);
            WaveformCanvas.Children.Add(bar);
        }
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