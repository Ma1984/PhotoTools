namespace PhotoTools.Core.Settings;

/// <summary>Color theme the user picked in the settings.</summary>
public enum AppTheme
{
    /// <summary>Light or dark, following the operating system.</summary>
    System,

    Light,

    /// <summary>Dark: muted mid-grey panels in the style of Lightroom Classic.</summary>
    Dark,

    /// <summary>Only read from settings of 0.2.0 and turned into <see cref="Dark"/>.</summary>
    Lightroom,
}
