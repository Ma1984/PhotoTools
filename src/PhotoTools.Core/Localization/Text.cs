using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PhotoTools.Core.Localization;

/// <summary>Formats localized format strings with the current culture.</summary>
public static class Text
{
    /// <summary>string.Format with <see cref="CultureInfo.CurrentCulture"/>.</summary>
    [SuppressMessage("Performance", "CA1863:Use 'CompositeFormat'", Justification = "The format comes from resources and changes with the UI language.")]
    public static string Format(string format, params object?[] args)
    {
        return string.Format(CultureInfo.CurrentCulture, format, args);
    }
}
