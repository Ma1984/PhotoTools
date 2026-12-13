namespace PhotoTools.Core.Settings;

/// <summary>Color theme the user picked in the settings.</summary>
public enum AppTheme
{
    /// <summary>Light or dark, following the operating system.</summary>
    System,

    Light,

    /// <summary>Dark, near-black panels.</summary>
    Dark,

    /// <summary>Muted mid-grey panels with soft contrast, in the style of Lightroom Classic.</summary>
    Lightroom,
}
