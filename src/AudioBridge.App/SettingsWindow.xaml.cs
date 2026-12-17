using System.Windows;

namespace AudioBridge.App;

public partial class SettingsWindow : Window
{
    internal SettingsWindow(AppViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}