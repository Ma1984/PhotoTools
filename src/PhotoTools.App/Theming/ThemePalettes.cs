using Avalonia.Media;
using Avalonia.Themes.Fluent;

namespace PhotoTools.App.Theming;

/// <summary>
/// Colors of the dark variants. FluentTheme accepts palettes only for Light and Dark, so the Lightroom theme
/// is the Dark variant with these colors swapped in at runtime.
/// </summary>
public static class ThemePalettes
{
    /// <summary>Dark: near-black panels (Fluent's own dark uses pure black, which is harsh around photos).</summary>
    public static void ApplyDark(ColorPaletteResources p)
    {
        ArgumentNullException.ThrowIfNull(p);
        p.Accent = Color.Parse("#FF3D8BD9");
        p.RegionColor = Color.Parse("#FF1E1E1E");
        p.AltHigh = Color.Parse("#FF1E1E1E");
        p.AltLow = Color.Parse("#FF1E1E1E");
        p.AltMedium = Color.Parse("#FF1E1E1E");
        p.AltMediumHigh = Color.Parse("#FF1E1E1E");
        p.AltMediumLow = Color.Parse("#FF1E1E1E");
        p.BaseHigh = Color.Parse("#FFF2F2F2");
        p.BaseLow = Color.Parse("#FF3A3A3A");
        p.BaseMedium = Color.Parse("#FF9E9E9E");
        p.BaseMediumHigh = Color.Parse("#FFB8B8B8");
        p.BaseMediumLow = Color.Parse("#FF6B6B6B");
        p.ChromeAltLow = Color.Parse("#FFB8B8B8");
        p.ChromeBlackHigh = Color.Parse("#FF000000");
        p.ChromeBlackLow = Color.Parse("#FFB8B8B8");
        p.ChromeBlackMedium = Color.Parse("#FF000000");
        p.ChromeBlackMediumLow = Color.Parse("#FF000000");
        p.ChromeDisabledHigh = Color.Parse("#FF3A3A3A");
        p.ChromeDisabledLow = Color.Parse("#FF9E9E9E");
        p.ChromeGray = Color.Parse("#FF808080");
        p.ChromeHigh = Color.Parse("#FF808080");
        p.ChromeLow = Color.Parse("#FF191919");
        p.ChromeMedium = Color.Parse("#FF242424");
        p.ChromeMediumLow = Color.Parse("#FF2E2E2E");
        p.ChromeWhite = Color.Parse("#FFFFFFFF");
        p.ListLow = Color.Parse("#FF2A2A2A");
        p.ListMedium = Color.Parse("#FF383838");
        p.ErrorText = Color.Parse("#FFFF6B5B");
    }

    /// <summary>
    /// Lightroom: muted mid-grey panels, soft light-grey text and a desaturated accent, close to the default
    /// look of Lightroom Classic. Guessed by eye, not taken from Adobe.
    /// </summary>
    public static void ApplyLightroom(ColorPaletteResources p)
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
