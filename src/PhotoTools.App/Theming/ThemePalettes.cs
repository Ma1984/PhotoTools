using Avalonia.Media;
using Avalonia.Themes.Fluent;

namespace PhotoTools.App.Theming;

/// <summary>Colors of the dark theme (FluentTheme takes palettes only for Light and Dark).</summary>
public static class ThemePalettes
{
    /// <summary>
    /// Dark: muted mid-grey panels, soft light-grey text and a desaturated accent, close to the default
    /// look of Lightroom Classic. Guessed by eye, not taken from Adobe.
    /// </summary>
    public static void ApplyDark(ColorPaletteResources p)
    {
        ArgumentNullException.ThrowIfNull(p);
        p.Accent = Color.Parse("#FF7F9BB8");
        p.RegionColor = Color.Parse("#FF3C3C3C");
        p.AltHigh = Color.Parse("#FF333333");
        p.AltLow = Color.Parse("#FF333333");
        p.AltMedium = Color.Parse("#FF333333");
        p.AltMediumHigh = Color.Parse("#FF333333");
        p.AltMediumLow = Color.Parse("#FF333333");
        p.BaseHigh = Color.Parse("#FFD6D6D6");
        p.BaseLow = Color.Parse("#FF555555");
        p.BaseMedium = Color.Parse("#FFA3A3A3");
        p.BaseMediumHigh = Color.Parse("#FFBDBDBD");
        p.BaseMediumLow = Color.Parse("#FF7C7C7C");
        p.ChromeAltLow = Color.Parse("#FFBDBDBD");
        p.ChromeBlackHigh = Color.Parse("#FF1A1A1A");
        p.ChromeBlackLow = Color.Parse("#FFBDBDBD");
        p.ChromeBlackMedium = Color.Parse("#FF1A1A1A");
        p.ChromeBlackMediumLow = Color.Parse("#FF1A1A1A");
        p.ChromeDisabledHigh = Color.Parse("#FF555555");
        p.ChromeDisabledLow = Color.Parse("#FFA3A3A3");
        p.ChromeGray = Color.Parse("#FF8C8C8C");
        p.ChromeHigh = Color.Parse("#FF8C8C8C");
        p.ChromeLow = Color.Parse("#FF2F2F2F");
        p.ChromeMedium = Color.Parse("#FF363636");
        p.ChromeMediumLow = Color.Parse("#FF404040");
        p.ChromeWhite = Color.Parse("#FFE6E6E6");
        p.ListLow = Color.Parse("#FF484848");
        p.ListMedium = Color.Parse("#FF525252");
        p.ErrorText = Color.Parse("#FFF08A7A");
    }
}
