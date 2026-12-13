using System.ComponentModel;
using System.Globalization;
using PhotoTools.Core.Localization;

namespace PhotoTools.App.Localization;

/// <summary>
/// The current UI language. XAML binds to the indexer (see <see cref="TrExtension"/>), so switching the
/// language updates every bound text without restarting.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    private Loc()
    {
    }

    /// <summary>
    /// The operating system's UI culture, captured before the app (or a test) changes the culture: every change goes
    /// through <see cref="SetCulture"/>, which first initializes this class.
    /// </summary>
    public static CultureInfo SystemUICulture { get; } = CultureInfo.CurrentUICulture;

    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised after the culture changed, for texts built in code.</summary>
    public event EventHandler? CultureChanged;

    public CultureInfo Culture { get; private set; } = CultureInfo.CurrentUICulture;

    /// <summary>The text for <paramref name="key"/> in the current language; "#key" when the key is missing.</summary>
    public string this[string key] => Strings.ResourceManager.GetString(key, Culture) ?? $"#{key}";

    /// <summary>Formats the text for <paramref name="key"/> with the current culture.</summary>
    public static string Format(string key, params object?[] args)
    {
        return Text.Format(Instance[key], args);
    }

    /// <summary>Switches the UI language for this process.</summary>
    public void SetCulture(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        if (Equals(Culture, culture))
        {
            return;
        }

        Culture = culture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        CultureChanged?.Invoke(this, EventArgs.Empty);
    }
}
