using System.Windows;
using Microsoft.Win32;

namespace NpsPilot.Infrastructure;

public static class ThemeManager
{
    private static readonly Uri LightUri = new("pack://application:,,,/Themes/LightTheme.xaml", UriKind.Absolute);
    private static readonly Uri DarkUri = new("pack://application:,,,/Themes/DarkTheme.xaml", UriKind.Absolute);

    public static bool IsDark { get; private set; }

    public static event Action? ThemeChanged;

    public static bool IsSystemDark()
    {
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1);
            return value is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool ResolveDark(string? mode)
        => string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase) ||
           (string.Equals(mode, "system", StringComparison.OrdinalIgnoreCase) && IsSystemDark());

    /// <summary>
    /// Replaces only the palette dictionary, leaving control styles and the
    /// live visual tree in place. Every themed brush is a DynamicResource, so
    /// switching never requires recreating MainWindow.
    /// </summary>
    public static bool Apply(string? mode, bool force = false)
    {
        if (Application.Current is null) return false;
        var dark = ResolveDark(mode);
        var resources = Application.Current.Resources;
        var paletteIndex = FindPaletteIndex(resources);
        if (!force && dark == IsDark && paletteIndex >= 0) return false;
        IsDark = dark;

        // Remove every previous palette first; the merged list order decides
        // which resource wins, so leaving the old palette behind would keep
        // the old theme on screen.
        var insertAt = paletteIndex;
        for (var i = resources.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            var source = resources.MergedDictionaries[i].Source?.OriginalString ?? "";
            if (!source.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) &&
                !source.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)) continue;
            if (insertAt < 0 || i < insertAt) insertAt = i;
            resources.MergedDictionaries.RemoveAt(i);
        }

        if (insertAt < 0) insertAt = 0;
        resources.MergedDictionaries.Insert(insertAt,
            new ResourceDictionary { Source = dark ? DarkUri : LightUri });

        ThemeChanged?.Invoke();
        return true;
    }

    private static int FindPaletteIndex(ResourceDictionary resources)
    {
        for (var i = 0; i < resources.MergedDictionaries.Count; i++)
        {
            var source = resources.MergedDictionaries[i].Source?.OriginalString ?? "";
            if (source.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                source.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }
}
