using System.Windows;

namespace AudioBridge.App;

public partial class MainWindow : Window
{
    private static SettingsWindow? _settingsWindow;
    private readonly AppViewModel _viewModel;

    internal MainWindow(AppViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_viewModel) { Owner = this };
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        else
        {
            _settingsWindow.Activate();
        }
    }

    private void VolumeSlider_Activated(object sender, RoutedEventArgs e) =>
        _viewModel.IsWindowsVolumeSliderActive = true;

    private void VolumeSlider_Deactivated(object sender, RoutedEventArgs e) =>
        _viewModel.IsWindowsVolumeSliderActive = false;
}