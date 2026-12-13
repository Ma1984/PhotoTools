using Avalonia.Styling;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Theming;

/// <summary>Which Avalonia theme variant and dark palette a theme setting uses.</summary>
public static class ThemeMapping
{
    public static ThemeVariant Variant(AppTheme theme)
    {
        return theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark or AppTheme.Lightroom => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }

    /// <summary>True when the Dark variant should show the muted Lightroom colors instead of the plain dark ones.</summary>
    public static bool UsesLightroomPalette(AppTheme theme)
    {
        return theme == AppTheme.Lightroom;
    }
}
