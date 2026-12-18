using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using AudioBridge.Core;
using AudioBridge.Service;

namespace AudioBridge.Nova;

/// <summary>
/// Application shell for the Nova (redesigned) interface. Identical lifecycle to the main
/// app - single instance, tray icon, close-to-tray, power-event hooks, theme application -
/// but with its OWN identity so both apps can coexist on one machine: separate mutex,
/// IPC pipe, settings directory (%LocalAppData%\AudioBridgeNova) and log file.
/// </summary>
public partial class App : Application
{
    private const string MutexName = @"Local\AudioBridgeNova.SingleInstance";
    private const string PipeName = "AudioBridgeNova.Ipc";

    private Mutex? _instanceMutex;
    private CancellationTokenSource? _ipcCts;
    private BridgeService? _service;
    private TrayIcon? _tray;
    private readonly TrayNotifier _notifier = new();
    private MainWindow? _mainWindow;
    private IntPtr _trayIconHandle;
    private ILogger _log = NullLogger.Instance;
    private bool _allowExit;

    public App()
    {
        // The app lives in the tray: closing the window hides it (the window still
        // counts as open), and only the tray menu's "Exit" calls Shutdown() for real.
        ShutdownMode = ShutdownMode.OnLastWindowClose;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var exitRequested = e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase);

        // --- Single instance: a second launch either shows the window or asks the
        //     running instance to exit gracefully (used by the installer/uninstaller). ---
        _instanceMutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            TrySignalRunningInstance(exitRequested ? "EXIT" : "SHOW");
            if (exitRequested) WaitForRunningInstanceToExit();
            Environment.Exit(0);
        }
        if (exitRequested)
        {
            try { _instanceMutex.ReleaseMutex(); _instanceMutex.Dispose(); } catch { }
            Environment.Exit(0);
        }

        DispatcherUnhandledException += (_, args) =>
        {
            _log.Error("Unhandled dispatcher exception.", args.Exception);
            args.Handled = true; // a tray utility stays alive; the status line reports problems
        };
        Exit += (_, _) => CleanupOnExit();

        _ipcCts = new CancellationTokenSource();
        _ = RunPipeServerAsync(_ipcCts.Token);

        // --- Services (Nova keeps its own settings/log namespace) ---
        var novaDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AudioBridgeNova");
        var settings = new SettingsStore(novaDir);
        _log = settings.Current.LoggingEnabled ? new FileLogger("Nova", Path.Combine(novaDir, "logs")) : NullLogger.Instance;
        _service = new BridgeService(settings, _log, _notifier,
            new StartupManager(new RegistryKeyValueStore("AudioBridgeNova")));

        ThemeManager.Apply(settings.Current.Theme);
        settings.Changed += s => Dispatcher.BeginInvoke(() => ThemeManager.Apply(s.Theme));

        var viewModel = new AppViewModel(_service, _log);
        _mainWindow = new MainWindow(viewModel, _log);
        _mainWindow.Closing += OnMainWindowClosing;

        // Force-create the window handle (without showing) so the tray can receive messages.
        var hwnd = new WindowInteropHelper(_mainWindow).EnsureHandle();

        _trayIconHandle = TrayIcon.LoadIconFromIco(Path.Combine(AppContext.BaseDirectory, "assets", "AudioBridge.ico"));
        try
        {
            var pngPath = Path.Combine(AppContext.BaseDirectory, "assets", "AudioBridge.png");
            if (File.Exists(pngPath))
                _mainWindow.Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri(pngPath, UriKind.Absolute));
        }
        catch (Exception ex)
        {
            _log.Warn($"Window icon failed: {ex.Message}");
        }

        // --- Tray: Open / Enable-Disable / Reconnect / Exit (and nothing else) ---
        _tray = new TrayIcon(hwnd, _trayIconHandle);
        _tray.MenuRequested += point => Dispatcher.BeginInvoke(() => ShowTrayMenu(point));
        _tray.OpenRequested += ShowMainWindow;

        _notifier.Balloon = (title, message, flags) =>
            Dispatcher.BeginInvoke(() => _tray?.Balloon(title, message, flags));

        // Sleep/resume keep the bridge reconnecting per settings.
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _ = Task.Run(async () =>
        {
            try { await _service.StartAsync(); }
            catch (Exception ex) { _log.Error("Service start failed.", ex); }
        });

        // Show or start minimized (tray only).
        var startMinimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase)
                             || settings.Current.StartMinimized;
        if (!startMinimized) ShowMainWindow();

        // Opt-in pairing helper; never shown by default (no intrusive startup popups).
        if (settings.Current.OpenBluetoothOnStartup && !startMinimized)
            _service.OpenBluetoothSettings();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false; // brief flash to bring it forward
    }

    /// <summary>Hide the window to the tray (the window's X button). The bridge keeps running.</summary>
    public void MinimizeToTray() => _mainWindow?.Hide();

    // ------------------------------------------------------------------ custom tray menu

    private TrayMenuWindow? _trayMenu;

    /// <summary>
    /// Shows Nova's custom tray menu next to the cursor (physical pixels converted to DIPs
    /// with the main window's DPI, so it lands correctly on scaled displays).
    /// </summary>
    private void ShowTrayMenu(System.Windows.Point physical)
    {
        if (_trayMenu is not null)
        {
            try { _trayMenu.Close(); } catch { }
            _trayMenu = null;
        }

        if (_mainWindow is null) return;

        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(_mainWindow);
        var pos = new System.Windows.Point(physical.X / dpi.DpiScaleX, physical.Y / dpi.DpiScaleY);

        var menu = new TrayMenuWindow(_service?.IsEnabled ?? false) { Opacity = 0 };
        menu.OpenRequested += () => { CloseTrayMenu(); ShowMainWindow(); };
        menu.ToggleRequested += () =>
        {
            CloseTrayMenu();
            _service!.SetEnabled(!_service.IsEnabled);
        };
        menu.ReconnectRequested += () => { CloseTrayMenu(); _service!.Retry(); };
        menu.ExitRequested += () => { CloseTrayMenu(); ExitApplication(); };
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_trayMenu, menu)) _trayMenu = null;
        };

        _trayMenu = menu;
        menu.Show();
        menu.UpdateLayout();

        var work = SystemParameters.WorkArea;
        menu.Left = Math.Max(work.Left + 4, Math.Min(pos.X - menu.ActualWidth + 14, work.Right - menu.ActualWidth - 4));
        menu.Top = pos.Y - menu.ActualHeight - 6;
        if (menu.Top < work.Top + 4) menu.Top = pos.Y + 6;
        menu.Opacity = 1;
        menu.Activate();
    }

    private void CloseTrayMenu()
    {
        try { _trayMenu?.Close(); } catch { }
        _trayMenu = null;
    }

    private void OnMainWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowExit) return;

        // Close button hides to tray; the bridge keeps running.
        e.Cancel = true;
        _mainWindow?.Hide();
    }

    private void ExitApplication()
    {
        _allowExit = true;
        Shutdown();
    }

    private void CleanupOnExit()
    {
        try { _ipcCts?.Cancel(); } catch { }

        try
        {
            if (_mainWindow is not null) _mainWindow.Closing -= OnMainWindowClosing;
        }
        catch { }

        try { _tray?.Dispose(); } catch { }
        try { _service?.Dispose(); } catch { }

        try { Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }

        try
        {
            _instanceMutex?.ReleaseMutex();
            _instanceMutex?.Dispose();
        }
        catch { }

        _log.Info("AudioBridge Nova exiting cleanly.");
    }

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
            _service?.OnSuspend();
        else if (e.Mode == Microsoft.Win32.PowerModes.Resume)
            _service?.OnResume();
    }

    private static void TrySignalRunningInstance(string message)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            var payload = Encoding.UTF8.GetBytes(message);
            client.Write(payload, 0, payload.Length);
            client.Flush();
        }
        catch
        {
            // The first instance may be busy; exiting quietly is still correct.
        }
    }

    /// <summary>Waits briefly for a running instance to release its mutex after an EXIT request.</summary>
    private static void WaitForRunningInstanceToExit()
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var existing = Mutex.OpenExisting(MutexName);
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            Thread.Sleep(100);
        }
    }

    private async Task RunPipeServerAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(token);

                var buffer = new byte[16];
                var read = await server.ReadAsync(buffer, 0, buffer.Length, token);
                var message = read > 0 ? Encoding.UTF8.GetString(buffer, 0, read) : string.Empty;
                if (message == "SHOW")
                    Current?.Dispatcher.BeginInvoke(new Action(ShowMainWindowPublic));
                else if (message == "EXIT")
                    Current?.Dispatcher.BeginInvoke(new Action(ExitApplication));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Keep serving.
            }
            finally
            {
                server?.Dispose();
            }
        }
    }

    private void ShowMainWindowPublic() => ShowMainWindow();
}