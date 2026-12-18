using System.Windows;
using System.Windows.Input;

namespace AudioBridge.Nova;

/// <summary>
/// Nova's own tray context menu (replaces the native Win32 popup): a small themed
/// flyout with Open / Enable-Disable / Reconnect / Exit. Closes on click-away, Escape
/// or any action; actions are raised as events for the App shell to execute.
/// </summary>
public partial class TrayMenuWindow : Window
{
    private bool _activated;

    public event Action? OpenRequested;
    public event Action? ToggleRequested;
    public event Action? ReconnectRequested;
    public event Action? ExitRequested;

    internal TrayMenuWindow(bool bridgeEnabled)
    {
        InitializeComponent();
        ToggleItem.Content = bridgeEnabled ? "Disable bridge" : "Enable bridge";

        Activated += (_, _) => _activated = true;
        Deactivated += (_, _) =>
        {
            if (_activated) Close();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        Close();
        OpenRequested?.Invoke();
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        Close();
        ToggleRequested?.Invoke();
    }

    private void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        Close();
        ReconnectRequested?.Invoke();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Close();
        ExitRequested?.Invoke();
    }
}