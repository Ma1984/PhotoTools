using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.Address;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The address tool: looks up the address of each photo's GPS position at OpenStreetMap Nominatim (one request per
/// second, positions within 100 m share one request, results cached) and fills the IPTC location fields
/// (Sublocation, City, State, Country, country code) as Lightroom shows them. Nothing is written before Save.
/// </summary>
public sealed partial class AddressToolViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;
    private readonly AddressCache _cache;
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<MediaItemViewModel> _items = [];
    private IReadOnlyList<MediaItemViewModel> _selected = [];
    private IReadOnlyList<AddressReading> _readings = [];
    private readonly Dictionary<string, AddressInfo> _found = new(PathUtil.Comparer);
    private bool _active;
    private int _readGeneration;

    /// <param name="settings">App settings.</param>
    /// <param name="saveSettings">Saves the settings.</param>
    /// <param name="log">Log window.</param>
    /// <param name="cache">Address cache (positions already looked up).</param>
    public AddressToolViewModel(AppSettings settings, Action saveSettings, LogViewModel log, AddressCache cache)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(cache);
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        _cache = cache;
        NominatimFactory = () => new NominatimClient(baseUrl: _settings.NominatimUrl);
        OnlyEmpty = settings.AddressOnlyEmpty;
        Loc.Instance.CultureChanged += OnCultureChanged;
    }

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "address";

    public string TitleKey => "ToolAddress";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => Plan.FileCount > 0;

    public void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection)
    {
        _active = true;
        _items = items;
        _selected = selection;
        Rebuild();
        _ = ReadAsync();
    }

    public void Deactivate()
    {
        _active = false;
    }

    public void OnItemsChanged(IReadOnlyList<MediaItemViewModel> items)
    {
        _items = items;
        _selected = [];
        _readings = [];
        _found.Clear();
        Rebuild();
        if (_active)
        {
            _ = ReadAsync();
        }
    }

    public void OnSelectionChanged(IReadOnlyList<MediaItemViewModel> selection)
    {
        _selected = selection;
        Rebuild();
    }

    public void OnSettingsChanged()
    {
        Rebuild();
    }

    public void RequestSave()
    {
        if (RequestSaveDialogCommand.CanExecute(null))
        {
            RequestSaveDialogCommand.Execute(null);
        }
    }

    /// <summary>Creates the Nominatim client (tests replace it with a fake server).</summary>
    public Func<NominatimClient> NominatimFactory { get; set; }

    // ---- State ----------------------------------------------------------------------------------

    /// <summary>Keep fields that already have a value.</summary>
    [ObservableProperty]
    public partial bool OnlyEmpty { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AddressRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges), nameof(SaveButtonText))]
    [NotifyCanExecuteChangedFor(nameof(RequestSaveDialogCommand), nameof(ConfirmSaveCommand))]
    public partial AddressWritePlan Plan { get; set; } = AddressWritePlan.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookUpCommand), nameof(RequestSaveDialogCommand), nameof(ConfirmSaveCommand), nameof(CancelCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConfirmingSave { get; set; }

    [ObservableProperty]
    public partial string ConfirmText { get; set; } = string.Empty;

    public ObservableCollection<CommandPreviewViewModel> SavePreviews { get; } = [];

    public string ScopeText => _selected.Count > 0
        ? Loc.Format("AddrScopeSelection", _selected.Count, ScopeReadings().Count(r => r.Point is not null))
        : Loc.Format("AddrScopeFolder", _items.Count, ScopeReadings().Count(r => r.Point is not null));

    public string SaveButtonText => Plan.FileCount > 0 ? Loc.Format("GpsSaveCount", Plan.FileCount) : Loc.Instance["GpsSave"];

    /// <summary>The language of the place names: the UI language.</summary>
    public static string Language => Loc.Instance.Culture.TwoLetterISOLanguageName == "cs" ? "cs" : "en";

    public void AttachUi(IUiServices ui)
    {
        _ui = ui;
    }

    public void Dispose()
    {
        Loc.Instance.CultureChanged -= OnCultureChanged;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    partial void OnOnlyEmptyChanged(bool value)
    {
        _settings.AddressOnlyEmpty = value;
        _saveSettings();
        Rebuild();
    }

    // ---- Commands -------------------------------------------------------------------------------

    /// <summary>Looks up the address of every position in scope (cache first, then Nominatim).</summary>
    [RelayCommand(CanExecute = nameof(CanLookUp))]
    private async Task LookUpAsync()
    {
        var targets = ScopeReadings().Where(r => r.Point is not null).ToList();
        if (targets.Count == 0)
        {
            StatusText = Loc.Instance["AddrNothingToLookUp"];
            return;
        }

        var language = Language;
        await RunBusyAsync(async ct =>
        {
            var client = NominatimFactory();
            var requests = 0;
            for (var i = 0; i < targets.Count; i++)
            {
                ProgressText = Loc.Format("AddrProgress", i + 1, targets.Count, requests);
                var point = targets[i].Point!.Value;
                if (_cache.Find(point, language) is not { } address)
                {
                    address = await client.ReverseAsync(point, language, ct);
                    _cache.Add(point, language, address);
                    requests++;
                }

                _found[targets[i].FullPath] = address;
                Rebuild();
            }

            _cache.Save();
            StatusText = Loc.Format("AddrLookedUp", targets.Count, requests);
            _log.Add(StatusText);
        });
    }

    private bool CanLookUp()
    {
        return !IsBusy;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void RequestSaveDialog()
    {
        var options = _settings.ToWriteOptions();
        SavePreviews.Clear();
        foreach (var group in Plan.Groups)
        {
            SavePreviews.Add(new CommandPreviewViewModel(group.BuildCommand(options), _settings.ExifToolPath, CopyAsync));
        }

        ConfirmText = Loc.Format("AddrConfirm", Plan.FileCount, Plan.Groups.Count)
            + " " + (_settings.KeepBackups ? Loc.Instance["ConfirmBackupsKept"] : Loc.Instance["ConfirmNoBackups"]);
        IsConfirmingSave = true;
    }

    private bool CanSave()
    {
        return !IsBusy && Plan.FileCount > 0;
    }

    [RelayCommand]
    private void CancelSave()
    {
        IsConfirmingSave = false;
        SavePreviews.Clear();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task ConfirmSaveAsync()
    {
        IsConfirmingSave = false;
        var plan = Plan;
        var expected = Proposed().ToDictionary(p => p.FullPath, p => p.Address, PathUtil.Comparer);
        await RunBusyAsync(async ct =>
        {
            var service = new AddressService(new ExifToolRunner(_settings.ExifToolPath));
            _log.Add(Loc.Format("AddrLogSaving", plan.FileCount, plan.Groups.Count));
            foreach (var (group, result) in await service.WriteAsync(plan, _settings.ToWriteOptions(), _log.AddFromWorker, ct))
            {
                _log.Add(Loc.Format("LogExitCode", group.Address.Display, result.ExitCode, group.Files.Count));
            }

            var reread = await service.ReadAsync([.. expected.Keys], cancellationToken: ct);
            Merge(reread);
            var failed = reread.Where(r => r.Current != expected[r.FullPath]).Select(r => r.FullPath).ToList();
            foreach (var path in failed)
            {
                _log.Add(Loc.Format("LogNotVerified", path));
            }

            foreach (var path in expected.Keys)
            {
                _found.Remove(path);
            }

            StatusText = failed.Count == 0 ? Loc.Format("AddrSavedVerified", expected.Count) : Loc.Format("AddrNotVerified", failed.Count);
            Rebuild();
        });
        SavePreviews.Clear();
    }

    [RelayCommand]
    private void Discard()
    {
        _found.Clear();
        Rebuild();
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel()
    {
        _cts?.Cancel();
    }

    // ---- Internals ------------------------------------------------------------------------------

    private IReadOnlyList<AddressReading> ScopeReadings()
    {
        var paths = (_selected.Count > 0 ? _selected : _items).SelectMany(i => i.Paths).ToHashSet(PathUtil.Comparer);
        return [.. _readings.Where(r => paths.Contains(r.FullPath))];
    }

    /// <summary>Files whose address would change: found address merged into the current one.</summary>
    private IEnumerable<(string FullPath, AddressInfo Address)> Proposed()
    {
        foreach (var reading in _readings)
        {
            if (_found.TryGetValue(reading.FullPath, out var found) && !found.IsEmpty)
            {
                var merged = reading.Current.Merge(found, OnlyEmpty);
                if (merged != reading.Current)
                {
                    yield return (reading.FullPath, merged);
                }
            }
        }
    }

    private async Task ReadAsync()
    {
        var generation = ++_readGeneration;
        var paths = _items.SelectMany(i => i.Paths).ToList();
        if (paths.Count == 0)
        {
            return;
        }

        try
        {
            var readings = await new AddressService(new ExifToolRunner(_settings.ExifToolPath)).ReadAsync(paths);
            if (generation == _readGeneration)
            {
                _readings = readings;
                Rebuild();
            }
        }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("GpsExifToolNotFound", ex.Message); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { StatusText = Loc.Format("GpsReadFailed", ex.Message); }
    }

    /// <summary>Test hook: waits until the folder's positions and addresses are read.</summary>
    public Task RefreshAsync()
    {
        return ReadAsync();
    }

    private void Merge(IReadOnlyList<AddressReading> reread)
    {
        var byPath = reread.ToDictionary(r => r.FullPath, PathUtil.Comparer);
        _readings = [.. _readings.Select(r => byPath.GetValueOrDefault(r.FullPath) ?? r)];
    }

    private void Rebuild()
    {
        var proposed = Proposed().ToList();
        Plan = AddressWritePlan.Create(proposed, MediaTypes.ParseExtensions(_settings.VideoExtensions));
        var byPath = proposed.ToDictionary(p => p.FullPath, p => p.Address, PathUtil.Comparer);
        Rows = [.. ScopeReadings().Select(r => new AddressRowViewModel(r, byPath.GetValueOrDefault(r.FullPath), _found.ContainsKey(r.FullPath)))];
        OnPropertyChanged(nameof(ScopeText));
        if (!_active)
        {
            return;
        }

        var readings = _readings.ToDictionary(r => r.FullPath, PathUtil.Comparer);
        foreach (var item in _items)
        {
            var pending = item.Paths.Where(byPath.ContainsKey).Select(p => byPath[p]).FirstOrDefault();
            var current = item.Paths.Select(p => readings.GetValueOrDefault(p)?.Current).FirstOrDefault(c => c is { IsEmpty: false });
            item.IsUnsaved = pending is not null;
            item.ToolMark = (pending ?? current) is null ? string.Empty : "🏠";
            item.ToolStatus = (pending ?? current)?.City ?? string.Empty;
        }
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> action)
    {
        _cts = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            await action(_cts.Token);
        }
        catch (OperationCanceledException) { StatusText = Loc.Instance["LogCancelled"]; }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("LogExifToolNotFound", ex.Message); }
        catch (HttpRequestException ex) { StatusText = Loc.Format("AddrLookupFailed", ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { StatusText = Loc.Format("LogError", ex.Message); }
        finally
        {
            IsBusy = false;
            ProgressText = string.Empty;
            _cts.Dispose();
            _cts = null;
        }
    }

    private Task CopyAsync(string text)
    {
        return _ui?.CopyToClipboardAsync(text) ?? Task.CompletedTask;
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(SaveButtonText));
        Rebuild();
    }
}

/// <summary>A row of the address grid.</summary>
public sealed class AddressRowViewModel
{
    public AddressRowViewModel(AddressReading reading, AddressInfo? proposed, bool lookedUp)
    {
        ArgumentNullException.ThrowIfNull(reading);
        File = Path.GetFileName(reading.FullPath);
        Position = reading.Point?.ToString() ?? string.Empty;
        Current = reading.Current.Display;
        New = proposed?.Display ?? string.Empty;
        Status = reading.Error is not null ? Loc.Format("ShiftStatusError", reading.Error)
            : reading.Point is null ? Loc.Instance["AddrStatusNoGps"]
            : proposed is not null ? Loc.Instance["AddrStatusWillWrite"]
            : lookedUp ? Loc.Instance["AddrStatusUnchanged"]
            : string.Empty;
    }

    public string File { get; }

    public string Position { get; }

    public string Current { get; }

    public string New { get; }

    public string Status { get; }
}
