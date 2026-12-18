using System.Windows;
using AudioBridge.Core;
using Microsoft.Win32;

namespace AudioBridge.Nova;

/// <summary>
/// Applies the Light/Dark theme resource dictionary. "System" follows the Windows
/// apps-light/dark personalization setting. Swapping the merged dictionary updates
/// every DynamicResource-bound brush live.
/// </summary>
internal static class ThemeManager
{
    public static void Apply(AppTheme theme)
    {
        var app = Application.Current;
        if (app is null) return;

        var name = theme switch
        {
            AppTheme.Light => "Light",
            AppTheme.Dark => "Dark",
            _ => IsWindowsDarkTheme() ? "Dark" : "Light",
        };

        var existing = app.Resources.MergedDictionaries
            .FirstOrDefault(d => d.Source is not null &&
                                 d.Source.OriginalString.StartsWith("Themes/", StringComparison.Ordinal));
        if (existing is not null)
            app.Resources.MergedDictionaries.Remove(existing);

        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"Themes/{name}.xaml", UriKind.Relative),
        });
    }

    private static bool IsWindowsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return (int?)key?.GetValue("AppsUseLightTheme") == 0;
        }
        catch
        {
            return false;
        }
    }
}