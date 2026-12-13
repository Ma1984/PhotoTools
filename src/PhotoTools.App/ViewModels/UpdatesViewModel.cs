using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.Platform;
using PhotoTools.Core.Settings;
using PhotoTools.Core.Updates;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// Update check against the GitHub releases: at start at most once a day (when enabled in the settings), or on demand.
/// A newer version shows a banner with Download (opens the release page), Later and Skip this version. Nothing is
/// downloaded or installed automatically.
/// </summary>
public sealed partial class UpdatesViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;
    private readonly Func<UpdateChecker> _checker;
    private readonly Func<DateTime> _now;

    public UpdatesViewModel(AppSettings settings, Action saveSettings, LogViewModel log, Func<UpdateChecker>? checker = null, Func<DateTime>? now = null)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        _checker = checker ?? (() => new UpdateChecker(UpdateChecker.CreateClient()));
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>The running version.</summary>
    public Version CurrentVersion { get; init; } = UpdateChecker.CurrentVersion;

    /// <summary>Opens a URL in the browser; tests replace it.</summary>
    public Func<string, string?> OpenUrl { get; init; } = SystemOpener.Open;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(BannerText))]
    public partial UpdateInfo? Available { get; set; }

    public bool IsUpdateAvailable => Available is not null;

    public string BannerText => Available is { } a
        ? Loc.Format("UpdBanner", UpdateChecker.Display(a.Version), UpdateChecker.Display(CurrentVersion))
        : string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    public partial bool IsChecking { get; set; }

    /// <summary>At start: checks when enabled and the last check is a day old. Errors stay in the log only.</summary>
    public async Task CheckAtStartAsync()
    {
        if (!_settings.CheckForUpdates || !UpdateChecker.IsDue(_settings.LastUpdateCheckUtc, _now()))
        {
            return;
        }

        await CheckCoreAsync(manual: false);
    }

    /// <summary>The settings window's "Check now": also offers a version that was skipped.</summary>
    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task CheckNowAsync()
    {
        return CheckCoreAsync(manual: true);
    }

    private bool CanCheck()
    {
        return !IsChecking;
    }

    [RelayCommand]
    private void Download()
    {
        if (Available is { } a)
        {
            var url = a.PageUrl.Length > 0 ? a.PageUrl : a.DownloadUrl;
            if (url is not null && OpenUrl(url) is { } error)
            {
                _log.Add(Loc.Format("LogError", error));
            }
        }
    }

    [RelayCommand]
    private void Later()
    {
        Available = null;
    }

    [RelayCommand]
    private void Skip()
    {
        if (Available is { } a)
        {
            _settings.SkippedUpdateVersion = UpdateChecker.Display(a.Version);
            _saveSettings();
            _log.Add(Loc.Format("UpdSkipped", _settings.SkippedUpdateVersion));
        }

        Available = null;
    }

    private async Task CheckCoreAsync(bool manual)
    {
        IsChecking = true;
        StatusText = Loc.Instance["UpdChecking"];
        try
        {
            var found = await _checker().CheckAsync(CurrentVersion);
            _settings.LastUpdateCheckUtc = _now();
            _saveSettings();
            if (found is not null && (manual || UpdateChecker.Display(found.Version) != _settings.SkippedUpdateVersion))
            {
                Available = found;
                StatusText = Loc.Format("UpdAvailable", UpdateChecker.Display(found.Version));
            }
            else
            {
                StatusText = Loc.Format("UpdUpToDate", UpdateChecker.Display(CurrentVersion));
            }

            _log.Add(StatusText);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            StatusText = Loc.Format("UpdFailed", ex.Message);
            _log.Add(StatusText);
        }
        finally
        {
            IsChecking = false;
        }
    }
}
