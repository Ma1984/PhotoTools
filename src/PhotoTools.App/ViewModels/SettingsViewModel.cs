using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>What a settings change affects, so the shell only refreshes what is needed.</summary>
public enum SettingsArea
{
    /// <summary>ExifTool path, backups, -P, OneDrive: tools rebuild their command previews.</summary>
    Writing,

    /// <summary>Video extensions or RAW+JPEG grouping: the filmstrip reloads.</summary>
    Browser,

    /// <summary>Map provider.</summary>
    Map,
}

/// <summary>The settings window: everything that applies to all tools. Changes apply and save immediately.</summary>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly IAppearance _appearance;
    private readonly bool _initialized;
    private IUiServices? _ui;

    public SettingsViewModel(AppSettings settings, Action saveSettings, IAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(appearance);
        _settings = settings;
        _saveSettings = saveSettings;
        _appearance = appearance;

        ExifToolPath = settings.ExifToolPath;
        KeepBackups = settings.KeepBackups;
        CheckForUpdates = settings.CheckForUpdates;
        PreserveModificationTime = settings.PreserveModificationTime;
        SkipCloudOnly = settings.SkipCloudOnly;
        VideoExtensions = settings.VideoExtensions;
        ShowRawJpgSeparately = settings.ShowRawJpgSeparately;
        SelectedLanguage = LanguageOptions.FirstOrDefault(o => o.Value == settings.Language) ?? LanguageOptions[0];
        SelectedTheme = ThemeOptions.FirstOrDefault(o => o.Value == settings.Theme) ?? ThemeOptions[0];
        SelectedProvider = ProviderOptions.FirstOrDefault(o => string.Equals(o.Id, settings.MapProviderId, StringComparison.OrdinalIgnoreCase))
            ?? ProviderOptions[0];
        CustomTemplate = settings.MapCustomUrlTemplate;
        CustomAttribution = settings.MapCustomAttribution;
        UpdateProviderError();
        _initialized = true;
        Loc.Instance.CultureChanged += OnCultureChanged;
    }

    /// <summary>Raised after a change was applied and saved.</summary>
    public event EventHandler<SettingsArea>? Changed;

    public static IReadOnlyList<LocalizedOption<AppLanguage>> LanguageOptions { get; } =
    [
        new(AppLanguage.System, "LanguageSystem"),
        new(AppLanguage.English, "LanguageEnglish"),
        new(AppLanguage.Czech, "LanguageCzech"),
    ];

    public static IReadOnlyList<LocalizedOption<AppTheme>> ThemeOptions { get; } =
    [
        new(AppTheme.System, "ThemeSystem"),
        new(AppTheme.Light, "ThemeLight"),
        new(AppTheme.Dark, "ThemeDark"),
        new(AppTheme.Lightroom, "ThemeLightroom"),
    ];

    /// <summary>Provider choices: the built-in key-free providers and "Custom".</summary>
    public static IReadOnlyList<MapProviderOption> ProviderOptions { get; } =
        [.. MapProviders.BuiltIn.Select(p => new MapProviderOption(p.Id, p.Name)), new MapProviderOption(MapProviders.CustomId, "Custom URL", "GpsCustomUrl")];

    public static bool IsWindows => OperatingSystem.IsWindows();

    public string SettingsFile { get; init; } = string.Empty;

    [ObservableProperty]
    public partial string ExifToolPath { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExifToolStatusLine))]
    public partial string ExifToolStatus { get; set; } = Loc.Instance["ExifToolChecking"];

    /// <summary>"ExifTool: version 13.10" for the status bar.</summary>
    public string ExifToolStatusLine => Loc.Format("StatusExifTool", ExifToolStatus);

    /// <summary>False when ExifTool could not be started (the status bar links to the settings).</summary>
    [ObservableProperty]
    public partial bool ExifToolFound { get; set; } = true;

    [ObservableProperty]
    public partial bool KeepBackups { get; set; }

    [ObservableProperty]
    public partial bool CheckForUpdates { get; set; }

    /// <summary>The shell's update check, for "Check now" (set by the main view model).</summary>
    [ObservableProperty]
    public partial UpdatesViewModel? Updates { get; set; }

    [ObservableProperty]
    public partial bool PreserveModificationTime { get; set; }

    [ObservableProperty]
    public partial bool SkipCloudOnly { get; set; }

    [ObservableProperty]
    public partial string VideoExtensions { get; set; }

    [ObservableProperty]
    public partial bool ShowRawJpgSeparately { get; set; }

    [ObservableProperty]
    public partial LocalizedOption<AppLanguage> SelectedLanguage { get; set; }

    [ObservableProperty]
    public partial LocalizedOption<AppTheme> SelectedTheme { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomProvider))]
    public partial MapProviderOption SelectedProvider { get; set; }

    public bool IsCustomProvider => SelectedProvider.Id == MapProviders.CustomId;

    [ObservableProperty]
    public partial string CustomTemplate { get; set; }

    [ObservableProperty]
    public partial string CustomAttribution { get; set; }

    [ObservableProperty]
    public partial string ProviderError { get; set; } = string.Empty;

    public void AttachUi(IUiServices ui)
    {
        _ui = ui;
        _ = RefreshExifToolStatusAsync();
    }

    public void Dispose()
    {
        Loc.Instance.CultureChanged -= OnCultureChanged;
    }

    [RelayCommand]
    private async Task BrowseExifToolAsync()
    {
        if (_ui is not null && await _ui.PickFileAsync(Loc.Instance["PickExifTool"]) is { } path)
        {
            ExifToolPath = path;
        }
    }

    partial void OnExifToolPathChanged(string value)
    {
        if (!_initialized)
        {
            return;
        }

        _settings.ExifToolPath = value;
        Apply(SettingsArea.Writing);
        _ = RefreshExifToolStatusAsync();
    }

    partial void OnCheckForUpdatesChanged(bool value)
    {
        if (_initialized)
        {
            _settings.CheckForUpdates = value;
            Apply(SettingsArea.Writing);
        }
    }

    partial void OnKeepBackupsChanged(bool value)
    {
        if (_initialized)
        {
            _settings.KeepBackups = value;
            Apply(SettingsArea.Writing);
        }
    }

    partial void OnPreserveModificationTimeChanged(bool value)
    {
        if (_initialized)
        {
            _settings.PreserveModificationTime = value;
            Apply(SettingsArea.Writing);
        }
    }

    partial void OnSkipCloudOnlyChanged(bool value)
    {
        if (_initialized)
        {
            _settings.SkipCloudOnly = value;
            Apply(SettingsArea.Writing);
        }
    }

    partial void OnVideoExtensionsChanged(string value)
    {
        if (!_initialized)
        {
            return;
        }

        _settings.VideoExtensions = MediaTypes.ParseExtensions(value).Count == 0 ? MediaTypes.DefaultVideoExtensions : value;
        Apply(SettingsArea.Browser);
    }

    partial void OnShowRawJpgSeparatelyChanged(bool value)
    {
        if (_initialized)
        {
            _settings.ShowRawJpgSeparately = value;
            Apply(SettingsArea.Browser);
        }
    }

    partial void OnSelectedLanguageChanged(LocalizedOption<AppLanguage> value)
    {
        if (!_initialized || value is null)
        {
            return;
        }

        _settings.Language = value.Value;
        _saveSettings();
        _appearance.ApplyLanguage(value.Value);
    }

    partial void OnSelectedThemeChanged(LocalizedOption<AppTheme> value)
    {
        if (!_initialized || value is null)
        {
            return;
        }

        _settings.Theme = value.Value;
        _saveSettings();
        _appearance.ApplyTheme(value.Value);
    }

    partial void OnSelectedProviderChanged(MapProviderOption value)
    {
        OnMapChanged();
    }

    partial void OnCustomTemplateChanged(string value)
    {
        OnMapChanged();
    }

    partial void OnCustomAttributionChanged(string value)
    {
        OnMapChanged();
    }

    private void OnMapChanged()
    {
        if (!_initialized)
        {
            return;
        }

        _settings.MapProviderId = SelectedProvider.Id;
        _settings.MapCustomUrlTemplate = CustomTemplate;
        _settings.MapCustomAttribution = CustomAttribution;
        UpdateProviderError();
        Apply(SettingsArea.Map);
    }

    private void UpdateProviderError()
    {
        var resolved = MapProviders.Resolve(SelectedProvider.Id, CustomTemplate, CustomAttribution);
        ProviderError = IsCustomProvider && resolved.Id != MapProviders.CustomId ? Loc.Instance["GpsProviderError"] : string.Empty;
    }

    private void Apply(SettingsArea area)
    {
        _saveSettings();
        Changed?.Invoke(this, area);
    }

    /// <summary>Checks the ExifTool path (exiftool -ver).</summary>
    public async Task RefreshExifToolStatusAsync()
    {
        var path = ExifToolPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            ExifToolStatus = Loc.Instance["ExifToolNotSet"];
            ExifToolFound = false;
            return;
        }

        var version = await new ExifToolRunner(path).TryGetVersionAsync();
        if (path == ExifToolPath)
        {
            ExifToolFound = version is not null;
            ExifToolStatus = version is null ? Loc.Instance["ExifToolNotFound"] : Loc.Format("ExifToolVersion", version);
        }
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        UpdateProviderError();
        _ = RefreshExifToolStatusAsync();
    }
}
