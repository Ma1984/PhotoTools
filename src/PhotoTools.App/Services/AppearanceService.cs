using System.Globalization;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using PhotoTools.App.Localization;
using PhotoTools.App.Theming;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Services;

/// <summary>Sets the UI culture and the Avalonia theme variant/palette of the current application.</summary>
public sealed class AppearanceService : IAppearance
{
    // The OS language, captured before the app changes CurrentUICulture.
    private static readonly CultureInfo SystemUiCulture = CultureInfo.CurrentUICulture;

    public void ApplyLanguage(AppLanguage language)
    {
        Loc.Instance.SetCulture(UiLanguage.Resolve(language, SystemUiCulture));
    }

    public void ApplyTheme(AppTheme theme)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        var fluent = app.Styles.OfType<FluentTheme>().FirstOrDefault();
        if (fluent is not null && fluent.Palettes.TryGetValue(ThemeVariant.Dark, out var dark))
        {
            if (ThemeMapping.UsesLightroomPalette(theme))
            {
                ThemePalettes.ApplyLightroom(dark);
            }
            else
            {
                ThemePalettes.ApplyDark(dark);
            }
        }

        app.RequestedThemeVariant = ThemeMapping.Variant(theme);
    }
}
