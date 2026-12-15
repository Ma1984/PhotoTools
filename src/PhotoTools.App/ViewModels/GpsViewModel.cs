using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MapControl;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.Address;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// GPS tool: the map. Items selected in the filmstrip are dragged onto the map (or given typed coordinates) and get an
/// unsaved position; Save writes all unsaved positions through ExifTool after a confirmation. A RAW+JPEG item gets the
/// position in both files (the raw file through its XMP sidecar).
/// </summary>
public sealed partial class GpsViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly LogViewModel _log;
    private readonly GpsEditSession _session = new();
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<MediaItemViewModel> _items = [];
    private IReadOnlyList<MediaItemViewModel> _selected = [];
    private int _readGeneration;
    private bool _zoomAfterRead = true;
    private bool _active;

    public GpsViewModel(AppSettings settings, LogViewModel log)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        _settings = settings;
        _log = log;
        NominatimFactory = () => new NominatimClient(baseUrl: _settings.NominatimUrl);
        _session.Changed += (_, _) => OnSessionChanged();
        InitialCenter = new Location(Math.Clamp(settings.MapLatitude, -85, 85), GeoPoint.NormalizeLongitude(settings.MapLongitude));
        InitialZoom = Math.Clamp(settings.MapZoom, 1, 19);
        ApplyProvider();
        Loc.Instance.CultureChanged += OnCultureChanged;
    }

    public string Id => "gps";

    public string TitleKey => "ToolGps";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => HasPending;

    // ---- Map ------------------------------------------------------------------------------------

    /// <summary>Where the map starts (the last view).</summary>
    public Location InitialCenter { get; }

    public double InitialZoom { get; }

    /// <summary>Asks the view to move the map (animated).</summary>
    public event EventHandler<MapMoveRequest>? MoveRequested;

    /// <summary>The view reports the current map view so it can be restored next time.</summary>
    public void OnViewportChanged(double latitude, double longitude, double zoom)
    {
        _settings.MapLatitude = latitude;
        _settings.MapLongitude = GeoPoint.NormalizeLongitude(longitude);
        _settings.MapZoom = zoom;
    }

    [ObservableProperty]
    public partial TileSource? TileSource { get; set; }

    /// <summary>Changes with the provider so the tile layer drops cached tiles of the previous one.</summary>
    [ObservableProperty]
    public partial string TileSourceName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Attribution { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double MaxZoom { get; set; } = 19;

    public ObservableCollection<GpsMarkerViewModel> Markers { get; } = [];

    // ---- Selection, typed coordinates, save -----------------------------------------------------

    [ObservableProperty]
    public partial string SelectionInfo { get; set; } = Loc.Instance["GpsSelectHint"];

    [ObservableProperty]
    public partial string FolderInfo { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AssignTypedCommand))]
    public partial string CoordinateText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestSaveCommand), nameof(ConfirmSaveCommand), nameof(RevertAllCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsConfirmingSave { get; set; }

    [ObservableProperty]
    public partial string ConfirmText { get; set; } = string.Empty;

    public ObservableCollection<CommandPreviewViewModel> SavePreviews { get; } = [];

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    public int PendingCount => _session.PendingCount;

    public bool HasPending => _session.PendingCount > 0;

    public string PendingText => HasPending ? Loc.Format("GpsPendingCount", PendingCount) : Loc.Instance["GpsNoPending"];

    public string SaveButtonText => HasPending ? Loc.Format("GpsSaveCount", PendingCount) : Loc.Instance["GpsSave"];

    public bool HasSelection => _selected.Count > 0;

    /// <summary>Paths of every file of the selected items (a RAW+JPEG item gives both), for a drag or typed coordinates.</summary>
    public IReadOnlyList<string> SelectedPaths => [.. _selected.SelectMany(i => i.Paths)];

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

    // ---- ITool ----------------------------------------------------------------------------------

    public void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection)
    {
        _active = true;
        _items = items;
        _selected = selection;
        RefreshItems();
        SetSelectionCore(selection);
        _ = ReadPositionsAsync();
    }

    public void Deactivate()
    {
        _active = false;
    }

    public void OnItemsChanged(IReadOnlyList<MediaItemViewModel> items)
    {
        _items = items;
        _selected = [];
        _zoomAfterRead = true;
        RefreshItems();
        SetSelectionCore([]);
        if (_active)
        {
            _ = ReadPositionsAsync();
        }
    }

    public void OnSelectionChanged(IReadOnlyList<MediaItemViewModel> selection)
    {
        SetSelectionCore(selection);
    }

    public void OnSettingsChanged()
    {
        ApplyProvider();
        RefreshItems();
    }

    public void RequestSave()
    {
        if (RequestSaveCommand.CanExecute(null))
        {
            RequestSaveCommand.Execute(null);
        }
    }

    // ---- Assigning positions --------------------------------------------------------------------

    /// <summary>
    /// Gives the files an unsaved position (drop on the map). Paths may come from the filmstrip or from the file manager;
    /// files whose format cannot be written are reported and left out. Returns how many were marked.
    /// </summary>
    public int AssignPosition(IReadOnlyList<string> paths, GeoPoint point)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (IsBusy || IsConfirmingSave)
        {
            StatusText = Loc.Instance["GpsFinishSaveFirst"];
            return 0;
        }

        var videos = VideoExtensions();
        var writable = paths.Where(p => GpsWritePlan.CanWrite(p, videos)).Distinct(PathUtil.Comparer).ToList();
        var rejected = paths.Count - writable.Count;
        var marked = _session.Assign(writable, point);
        StatusText = Loc.Format("GpsPlaced", marked, point)
            + (rejected > 0 ? " " + Loc.Format("GpsPlacedRejected", rejected) : string.Empty);
        _log.Add(Loc.Format("GpsLogPlaced", marked, point));
        return marked;
    }

    /// <summary>The position an item shows: unsaved first, then the saved one of its first file that has one.</summary>
    public GeoPoint? EffectivePosition(MediaItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Paths.Select(_session.Effective).FirstOrDefault(p => p is not null);
    }

    /// <summary>The position a file will have after Save.</summary>
    public GeoPoint? EffectivePosition(string path)
    {
        return _session.Effective(path);
    }

    /// <summary>Reads the files that were not read yet (copy and paste work from any tool).</summary>
    public async Task EnsureReadAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var missing = paths.Where(p => _session.Reading(p) is null).Distinct(PathUtil.Comparer).ToList();
        if (missing.Count > 0)
        {
            _session.SetReadings(await new GpsService(new ExifToolRunner(_settings.ExifToolPath)).ReadAsync(missing));
        }
    }

    public bool IsItemPending(MediaItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Paths.Any(_session.IsPending);
    }

    // ---- Place search ---------------------------------------------------------------------------

    /// <summary>Text to search at OpenStreetMap Nominatim.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchPlaceCommand))]
    public partial string PlaceQuery { get; set; } = string.Empty;

    public ObservableCollection<PlaceResult> PlaceResults { get; } = [];

    [ObservableProperty]
    public partial PlaceResult? SelectedPlace { get; set; }

    [ObservableProperty]
    public partial string PlaceStatus { get; set; } = string.Empty;

    /// <summary>Creates the Nominatim client (tests replace it with a fake server).</summary>
    public Func<NominatimClient> NominatimFactory { get; set; }

    [RelayCommand(CanExecute = nameof(CanSearchPlace))]
    private async Task SearchPlaceAsync()
    {
        PlaceResults.Clear();
        PlaceStatus = Loc.Instance["GpsSearching"];
        try
        {
            var results = await NominatimFactory().SearchAsync(PlaceQuery, Loc.Instance.Culture.TwoLetterISOLanguageName == "cs" ? "cs" : "en");
            foreach (var result in results)
            {
                PlaceResults.Add(result);
            }

            PlaceStatus = results.Count == 0 ? Loc.Instance["GpsNoPlaceFound"] : string.Empty;
            SelectedPlace = results.Count > 0 ? results[0] : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
        {
            PlaceStatus = Loc.Format("AddrLookupFailed", ex.Message);
        }
    }

    private bool CanSearchPlace()
    {
        return PlaceQuery.Trim().Length > 0;
    }

    partial void OnSelectedPlaceChanged(PlaceResult? value)
    {
        if (value is null)
        {
            return;
        }

        CoordinateText = value.Point.ToString();
        var bounds = value is { South: { } s, West: { } w, North: { } n, East: { } e } ? new BoundingBox(s, w, n, e) : null;
        MoveRequested?.Invoke(this, new MapMoveRequest(new Location(value.Point.Latitude, value.Point.Longitude), bounds is null ? 15 : null, bounds));
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(CanAssignTyped))]
    private void AssignTyped()
    {
        if (GeoPoint.TryParse(CoordinateText) is { } point)
        {
            AssignPosition(SelectedPaths, point);
            MoveRequested?.Invoke(this, new MapMoveRequest(new Location(point.Latitude, point.Longitude), null, null));
        }
    }

    private bool CanAssignTyped()
    {
        return HasSelection && GeoPoint.TryParse(CoordinateText) is not null;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void RevertSelected()
    {
        _session.Revert(SelectedPaths);
    }

    [RelayCommand(CanExecute = nameof(CanRevertAll))]
    private void RevertAll()
    {
        _session.Revert();
        StatusText = Loc.Instance["GpsDiscarded"];
    }

    private bool CanRevertAll()
    {
        return HasPending && !IsBusy;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ZoomToSelection()
    {
        if (!ZoomTo(_selected))
        {
            StatusText = Loc.Instance["GpsNoPositionSelected"];
        }
    }

    /// <summary>Shows all files of the folder that have a position.</summary>
    [RelayCommand]
    private void ShowFolderOnMap()
    {
        if (!ZoomTo(_items))
        {
            StatusText = Loc.Instance["GpsFolderNoPositions"];
        }
    }

    /// <summary>Selects the items without a position in the filmstrip, ready to be dragged onto the map.</summary>
    [RelayCommand]
    private void SelectWithoutPosition()
    {
        var missing = _items.Where(i => EffectivePosition(i) is null).ToList();
        StatusText = missing.Count == 0 ? Loc.Instance["GpsAllHavePositions"] : Loc.Format("GpsSelectedWithout", missing.Count);
        if (missing.Count > 0)
        {
            SelectItemsRequested?.Invoke(this, missing);
        }
    }

    /// <summary>A pin was clicked: its files become the filmstrip selection.</summary>
    public void SelectMarker(GpsMarkerViewModel? marker)
    {
        if (marker is not null && marker.Items.Count > 0)
        {
            SelectItemsRequested?.Invoke(this, marker.Items);
        }
    }

    /// <summary>Asks the shell to select these items in the filmstrip.</summary>
    public event EventHandler<IReadOnlyList<MediaItemViewModel>>? SelectItemsRequested;

    private bool ZoomTo(IEnumerable<MediaItemViewModel> items)
    {
        var points = items.Select(EffectivePosition).OfType<GeoPoint>().ToList();
        if (points.Count == 0)
        {
            return false;
        }

        if (points.Select(p => (p.Latitude, p.Longitude)).Distinct().Count() == 1)
        {
            MoveRequested?.Invoke(this, new MapMoveRequest(new Location(points[0].Latitude, points[0].Longitude), 15, null));
            return true;
        }

        const double pad = 0.002;
        MoveRequested?.Invoke(this, new MapMoveRequest(null, null, new BoundingBox(
            points.Min(p => p.Latitude) - pad, points.Min(p => p.Longitude) - pad, points.Max(p => p.Latitude) + pad, points.Max(p => p.Longitude) + pad)));
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanRequestSave))]
    private void RequestSaveDialog()
    {
        var plan = _session.BuildPlan(VideoExtensions());
        var options = _settings.ToWriteOptions();
        SavePreviews.Clear();
        foreach (var group in plan.Groups)
        {
            SavePreviews.Add(new CommandPreviewViewModel(group.BuildCommand(options), _settings.ExifToolPath, CopyAsync));
        }

        var overwrite = _session.PendingOverwriteCount;
        var raws = plan.Groups.Where(g => g.Target is GpsTarget.NewSidecar or GpsTarget.ExistingSidecar).Sum(g => g.Files.Count);
        ConfirmText = Loc.Format("GpsConfirm", plan.FileCount, plan.Groups.Count)
            + (overwrite > 0 ? " " + Loc.Format("GpsConfirmOverwrite", overwrite) : string.Empty)
            + (raws > 0 ? " " + Loc.Format("GpsConfirmRaw", raws) : string.Empty)
            + " " + (_settings.KeepBackups ? Loc.Instance["ConfirmBackupsKept"] : Loc.Instance["ConfirmNoBackups"]);
        IsConfirmingSave = true;
    }

    /// <summary>The Save button and Ctrl+S.</summary>
    public IRelayCommand RequestSaveCommand => RequestSaveDialogCommand;

    private bool CanRequestSave()
    {
        return HasPending && !IsBusy;
    }

    [RelayCommand]
    private void CancelSave()
    {
        IsConfirmingSave = false;
        SavePreviews.Clear();
    }

    [RelayCommand(CanExecute = nameof(CanConfirmSave))]
    private async Task ConfirmSaveAsync()
    {
        IsConfirmingSave = false;
        var plan = _session.BuildPlan(VideoExtensions());
        await RunBusyAsync(async ct =>
        {
            var runner = new ExifToolRunner(_settings.ExifToolPath);
            var service = new GpsService(runner);
            _log.Add(Loc.Format("GpsLogSaving", plan.FileCount, plan.Groups.Count));
            var results = await service.WriteAsync(plan, _settings.ToWriteOptions(), _log.AddFromWorker, ct);
            foreach (var (group, result) in results)
            {
                _log.Add(Loc.Format("GpsLogExitCode", GpsArgs.TargetTitle(group.Target), group.Point, result.ExitCode, group.Files.Count));
            }

            var written = _session.PendingFiles.ToList();
            var reread = await service.ReadAsync(written, cancellationToken: ct);
            var failed = _session.CompleteSave(reread);
            StatusText = failed.Count == 0
                ? Loc.Format("GpsSavedVerified", written.Count)
                : Loc.Format("GpsNotVerified", failed.Count);
            foreach (var path in failed)
            {
                _log.Add(Loc.Format("GpsLogNotVerified", path));
            }
        });
        SavePreviews.Clear();
    }

    private bool CanConfirmSave()
    {
        return HasPending && !IsBusy;
    }

    // ---- Internals ------------------------------------------------------------------------------

    private void SetSelectionCore(IReadOnlyList<MediaItemViewModel> selection)
    {
        _selected = selection;
        var positions = selection.Select(EffectivePosition).ToList();
        SelectionInfo = selection.Count switch
        {
            0 => Loc.Instance["GpsSelectHint"],
            1 => Loc.Format("GpsSelectionOne", selection[0].Name, PositionText(selection[0])),
            _ => Loc.Format("GpsSelectionMany", selection.Count, positions.Count(p => p is not null)),
        };
        OnPropertyChanged(nameof(HasSelection));
        AssignTypedCommand.NotifyCanExecuteChanged();
        ZoomToSelectionCommand.NotifyCanExecuteChanged();
        RevertSelectedCommand.NotifyCanExecuteChanged();
        RebuildMarkers();
    }

    private async Task ReadPositionsAsync()
    {
        var generation = ++_readGeneration;
        var paths = _items.SelectMany(i => i.Paths).Where(p => _session.Reading(p) is null).ToList();
        if (paths.Count == 0)
        {
            UpdateFolderInfo(0);
            ZoomToNewFolder();
            return;
        }

        try
        {
            var service = new GpsService(new ExifToolRunner(_settings.ExifToolPath));
            var readings = await service.ReadAsync(paths);
            if (generation != _readGeneration)
            {
                return;
            }

            _session.SetReadings(readings);
            UpdateFolderInfo(readings.Count(r => r.Error is not null));
            ZoomToNewFolder();
        }
        catch (ExifToolNotFoundException ex) { FolderInfo = Loc.Format("GpsExifToolNotFound", ex.Message); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { FolderInfo = Loc.Format("GpsReadFailed", ex.Message); }
    }

    private void ZoomToNewFolder()
    {
        if (_zoomAfterRead)
        {
            // A newly opened folder: show where its photos were taken.
            _zoomAfterRead = false;
            ZoomTo(_items);
        }
    }

    private void UpdateFolderInfo(int errors)
    {
        var withPosition = _items.Count(i => EffectivePosition(i) is not null);
        FolderInfo = Loc.Format("GpsFolderPositions", _items.Count, withPosition, _items.Count - withPosition) + (errors > 0 ? Loc.Format("GpsFolderUnreadable", errors) : string.Empty);
    }

    private void OnSessionChanged()
    {
        RefreshItems();
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(SaveButtonText));
        RequestSaveCommand.NotifyCanExecuteChanged();
        ConfirmSaveCommand.NotifyCanExecuteChanged();
        RevertAllCommand.NotifyCanExecuteChanged();
        SetSelectionCore(_selected);
    }

    /// <summary>Shows the position state on the filmstrip items (only while this tool is active).</summary>
    private void RefreshItems()
    {
        if (!_active)
        {
            return;
        }

        foreach (var item in _items)
        {
            item.ToolStatus = PositionText(item);
            item.IsUnsaved = IsItemPending(item);
            item.ToolMark = EffectivePosition(item) is null ? string.Empty : "📍";
        }
    }

    /// <summary>"● 50.087465, 14.421253" for unsaved, the saved position otherwise, or why there is none.</summary>
    public string PositionText(MediaItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var pending = item.Paths.Select(_session.Pending).FirstOrDefault(p => p is not null);
        if (pending is { } p)
        {
            return $"● {p}";
        }

        var videos = VideoExtensions();
        var reading = item.Paths.Select(_session.Reading).FirstOrDefault(r => r?.Point is not null) ?? _session.Reading(item.FullPath);
        var canWrite = item.Paths.Any(path => GpsWritePlan.CanWrite(path, videos));
        if (!canWrite)
        {
            return reading?.Point is { } readOnly ? Loc.Format("GpsReadOnlyWithPosition", readOnly) : Loc.Instance["GpsReadOnlyFormat"];
        }

        if (reading?.Point is { } saved)
        {
            return reading.Source == GpsSource.Sidecar ? Loc.Format("GpsSidecar", saved) : saved.ToString();
        }

        return reading is null ? "…" : Loc.Instance["GpsNoPosition"];
    }

    private void RebuildMarkers()
    {
        Markers.Clear();
        var selected = new HashSet<MediaItemViewModel>(_selected);
        var groups = _items
            .Select(i => (Item: i, Point: EffectivePosition(i), Pending: IsItemPending(i)))
            .Where(x => x.Point is not null)
            .GroupBy(x => (x.Point!.Value, x.Pending));
        foreach (var group in groups)
        {
            var names = group.Select(x => x.Item.Name).ToList();
            var tip = string.Join(Environment.NewLine, names.Take(10)) + (names.Count > 10 ? Environment.NewLine + Loc.Format("GpsMoreFiles", names.Count - 10) : string.Empty);
            var point = group.Key.Value;
            Markers.Add(new GpsMarkerViewModel(
                new Location(point.Latitude, point.Longitude),
                names.Count.ToString(System.Globalization.CultureInfo.CurrentCulture),
                tip,
                group.Key.Pending,
                group.Any(x => selected.Contains(x.Item)),
                [.. group.Select(x => x.Item)]));
        }
    }

    private void ApplyProvider()
    {
        var provider = MapProviders.Resolve(_settings.MapProviderId, _settings.MapCustomUrlTemplate, _settings.MapCustomAttribution);
        TileSource = new UriTileSource { UriTemplate = provider.UrlTemplate, Subdomains = [.. provider.Subdomains] };
        TileSourceName = provider.Id == MapProviders.CustomId ? $"custom-{provider.UrlTemplate.GetHashCode(StringComparison.Ordinal):x8}" : provider.Id;
        Attribution = provider.Attribution;
        MaxZoom = provider.MaxZoom;
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(SaveButtonText));
        RefreshItems();
        SetSelectionCore(_selected);
        UpdateFolderInfo(0);
    }

    private IReadOnlySet<string> VideoExtensions()
    {
        return MediaTypes.ParseExtensions(_settings.VideoExtensions);
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> action)
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            await action(_cts.Token);
        }
        catch (OperationCanceledException) { _log.Add(Loc.Instance["LogCancelled"]); }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("GpsExifToolNotFoundStatus", ex.Message); _log.Add(Loc.Format("LogError", ex.Message)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { StatusText = ex.Message; _log.Add(Loc.Format("LogError", ex.Message)); }
        finally
        {
            IsBusy = false;
        }
    }

    private Task CopyAsync(string text)
    {
        return _ui?.CopyToClipboardAsync(text) ?? Task.CompletedTask;
    }
}

/// <summary>An entry of the map provider picker. Provider names are proper names; only "Custom URL" is translated.</summary>
public sealed record MapProviderOption(string Id, string Name, string? LabelKey = null)
{
    public override string ToString()
    {
        return LabelKey is null ? Name : Loc.Instance[LabelKey];
    }
}

/// <summary>A map move: center (optionally with zoom level), or a bounding box to fit.</summary>
public sealed record MapMoveRequest(Location? Center, double? Zoom, BoundingBox? Bounds);
