using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Services;

/// <summary>Applies the language and theme settings to the running app.</summary>
public interface IAppearance
{
    void ApplyLanguage(AppLanguage language);

    void ApplyTheme(AppTheme theme);
}
