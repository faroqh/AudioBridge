using System.Windows;
using System.Windows.Media;
using AudioBridge.Core;
using Microsoft.Win32;

namespace AudioBridge.Nova;

/// <summary>
/// Applies the Light/Dark theme resource dictionary. "System" follows the Windows
/// apps-light/dark personalization setting. Swapping the merged dictionary updates
/// every DynamicResource-bound brush live. The accent brush is re-tinted with the
/// user's Windows accent color (ColorizationColor, 0xAARRGGBB) after each theme change.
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

        // NOTE: ApplyAccent() is intentionally NOT called â€” the AI_UI design uses a
        // fixed brand accent (purple), not the Windows accent color.
    }

    /// <summary>Re-tints the ThemeAccent brush with the Windows accent color (best effort).</summary>
    public static void ApplyAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if ((int?)key?.GetValue("ColorizationColor") is int argb && argb != 0)
            {
                var color = Color.FromArgb(
                    (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
                if (Application.Current?.Resources["ThemeAccent"] is SolidColorBrush brush)
                    brush.Color = color;
            }
        }
        catch
        {
            // Keep the theme's default accent.
        }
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