using System.Globalization;

namespace PhotoTools.Core.Localization;

/// <summary>Language the user picked in the settings.</summary>
public enum AppLanguage
{
    /// <summary>Czech when the operating system's UI language is Czech, otherwise English.</summary>
    System,

    English,

    Czech,
}

/// <summary>Maps the language setting to the culture used for resource lookup.</summary>
public static class UiLanguage
{
    public static CultureInfo English { get; } = CultureInfo.GetCultureInfo("en");

    public static CultureInfo Czech { get; } = CultureInfo.GetCultureInfo("cs");

    /// <summary>The cultures the app has texts for.</summary>
    public static IReadOnlyList<CultureInfo> Supported { get; } = [English, Czech];

    /// <summary>Resolves a setting to a supported culture.</summary>
    /// <param name="language">The user's setting.</param>
    /// <param name="systemCulture">The operating system's UI culture, used for <see cref="AppLanguage.System"/>.</param>
    public static CultureInfo Resolve(AppLanguage language, CultureInfo systemCulture)
    {
        ArgumentNullException.ThrowIfNull(systemCulture);
        return language switch
        {
            AppLanguage.English => English,
            AppLanguage.Czech => Czech,
            _ => FromSystem(systemCulture),
        };
    }

    /// <summary>Picks the supported culture with the same language as <paramref name="systemCulture"/>, falling back to English.</summary>
    public static CultureInfo FromSystem(CultureInfo systemCulture)
    {
        ArgumentNullException.ThrowIfNull(systemCulture);
        for (var culture = systemCulture; !string.IsNullOrEmpty(culture.Name); culture = culture.Parent)
        {
            var match = Supported.FirstOrDefault(c => string.Equals(c.TwoLetterISOLanguageName, culture.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return English;
    }
}
