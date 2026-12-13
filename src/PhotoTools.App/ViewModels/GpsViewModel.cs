using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MapControl;
using PhotoTools.App.Services;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;
using PhotoTools.App.Localization;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// GPS mode: folder tree and file list on the left, map in the center. Files dropped on the map (or given typed
/// coordinates) get an unsaved position; Save writes all unsaved positions through ExifTool after a confirmation.
/// </summary>
public sealed partial class GpsViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action<string> _log;
    private readonly TreeState _treeState = new(new Dictionary<string, string>(), []);
    private readonly GpsEditSession _session = new();
    private readonly bool _initialized;
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<GpsFileViewModel> _selected = [];
    private int _loadGeneration;

    public GpsViewModel(AppSettings settings, Action saveSettings, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(log);
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        _session.Changed += (_, _) => OnSessionChanged();

        RootFolder = string.IsNullOrWhiteSpace(settings.GpsRootFolder) ? settings.RootFolder : settings.GpsRootFolder;
        Filter = settings.GpsMediaFilter;
        SelectedProvider = ProviderOptions.FirstOrDefault(o => string.Equals(o.Id, settings.MapProviderId, StringComparison.OrdinalIgnoreCase))
            ?? ProviderOptions[0];
        CustomTemplate = settings.MapCustomUrlTemplate;
        CustomAttribution = settings.MapCustomAttribution;
        InitialCenter = new Location(Math.Clamp(settings.MapLatitude, -85, 85), GeoPoint.NormalizeLongitude(settings.MapLongitude));
        InitialZoom = Math.Clamp(settings.MapZoom, 1, 19);
        ApplyProvider();
        LoadTree();
        _initialized = true;
        Loc.Instance.CultureChanged += OnCultureChanged;
    }

    /// <summary>
    /// Refreshes texts built in code after a language change. Status lines that report a past action
    /// (FolderInfo, StatusText) keep their language until the next action.
    /// </summary>
    private void OnCultureChanged(object? sender, EventArgs e)
    {
        foreach (var file in Files)
        {
            file.RefreshTexts();
        }

        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(SaveButtonText));
        SetSelection(_selected);
        ApplyProvider();
    }

    /// <summary>Provider choices: the built-in key-free providers and "Custom".</summary>
    public static IReadOnlyList<MapProviderOption> ProviderOptions { get; } =
        [.. MapProviders.BuiltIn.Select(p => new MapProviderOption(p.Id, p.Name)), new MapProviderOption(MapProviders.CustomId, "Custom URL", "GpsCustomUrl")];

    public static IReadOnlyList<LocalizedOption<MediaFilter>> Filters { get; } =
    [
        new(MediaFilter.All, "FilterAll"),
        new(MediaFilter.Photos, "FilterPhotos"),
        new(MediaFilter.Videos, "FilterVideos"),
    ];

    // ---- Folder tree and files ------------------------------------------------------------------

    [ObservableProperty]
    public partial string RootFolder { get; set; } = string.Empty;

    public ObservableCollection<FolderNodeViewModel> RootNodes { get; } = [];

    [ObservableProperty]
    public partial FolderNodeViewModel? SelectedFolder { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedFilter))]
    public partial MediaFilter Filter { get; set; }

    /// <summary>The filter combo's item for <see cref="Filter"/>.</summary>
    public LocalizedOption<MediaFilter> SelectedFilter
    {
        get => Filters.First(o => o.Value == Filter);
        set
        {
            if (value is not null)
            {
                Filter = value.Value;
            }
        }
    }

    public ObservableCollection<GpsFileViewModel> Files { get; } = [];

    [ObservableProperty]
    public partial string FolderInfo { get; set; } = Loc.Instance["GpsPickFolder"];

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
    [NotifyPropertyChangedFor(nameof(IsCustomProvider))]
    public partial MapProviderOption SelectedProvider { get; set; }

    public bool IsCustomProvider => SelectedProvider.Id == MapProviders.CustomId;

    [ObservableProperty]
    public partial string CustomTemplate { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CustomAttribution { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProviderError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial TileSource? TileSource { get; set; }

    [ObservableProperty]
    public partial string Attribution { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double MaxZoom { get; set; } = 19;

    public ObservableCollection<GpsMarkerViewModel> Markers { get; } = [];

    // ---- Selection, typed coordinates, save -----------------------------------------------------

    [ObservableProperty]
    public partial string SelectionInfo { get; set; } = Loc.Instance["GpsSelectHint"];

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

    /// <summary>Called by the view when the list selection changes.</summary>
    public void SetSelection(IReadOnlyList<GpsFileViewModel> selected)
    {
        _selected = selected;
        var positions = selected.Select(f => f.Pending ?? f.Saved).ToList();
        SelectionInfo = selected.Count switch
        {
            0 => Loc.Instance["GpsSelectHint"],
            1 => Loc.Format("GpsSelectionOne", selected[0].Name, selected[0].PositionText),
            _ => Loc.Format("GpsSelectionMany", selected.Count, positions.Count(p => p is not null)),
        };
        OnPropertyChanged(nameof(HasSelection));
        AssignTypedCommand.NotifyCanExecuteChanged();
        ZoomToSelectionCommand.NotifyCanExecuteChanged();
        RevertSelectedCommand.NotifyCanExecuteChanged();
        RebuildMarkers();
    }

    /// <summary>
    /// Gives the files an unsaved position (drop on the map). Paths may come from the list or from the file manager;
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
        _log(Loc.Format("GpsLogPlaced", marked, point));
        return marked;
    }

    /// <summary>Paths of the selected files, for a drag.</summary>
    public IReadOnlyList<string> SelectedPaths => _selected.Select(f => f.FullPath).ToList();

    public void DropFolder(string path)
    {
        if (Directory.Exists(path))
        {
            RootFolder = path;
        }
    }

    // ---- Property change hooks ------------------------------------------------------------------

    partial void OnRootFolderChanged(string value)
    {
        if (!_initialized)
        {
            return;
        }

        _settings.GpsRootFolder = value;
        _saveSettings();
        LoadTree();
    }

    partial void OnSelectedFolderChanged(FolderNodeViewModel? value)
    {
        if (value is { IsPlaceholder: false })
        {
            _settings.GpsFolder = value.Path;
        }

        _ = LoadFilesAsync();
    }

    partial void OnFilterChanged(MediaFilter value)
    {
        _settings.GpsMediaFilter = value;
        if (_initialized)
        {
            _saveSettings();
            _ = LoadFilesAsync();
        }
    }

    partial void OnSelectedProviderChanged(MapProviderOption value)
    {
        if (_initialized)
        {
            ApplyProvider();
        }
    }

    partial void OnCustomTemplateChanged(string value)
    {
        if (_initialized)
        {
            ApplyProvider();
        }
    }

    partial void OnCustomAttributionChanged(string value)
    {
        if (_initialized)
        {
            ApplyProvider();
        }
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand]
    private async Task BrowseRootAsync()
    {
        if (_ui is not null && await _ui.PickFolderAsync(Loc.Instance["GpsPickRoot"]) is { } path)
        {
            RootFolder = path;
        }
    }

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
        var points = _selected.Select(f => f.Pending ?? f.Saved).OfType<GeoPoint>().ToList();
        if (points.Count == 0)
        {
            StatusText = Loc.Instance["GpsNoPositionSelected"];
            return;
        }

        if (points.Count == 1)
        {
            MoveRequested?.Invoke(this, new MapMoveRequest(new Location(points[0].Latitude, points[0].Longitude), 15, null));
            return;
        }

        const double pad = 0.002;
        MoveRequested?.Invoke(this, new MapMoveRequest(null, null, new BoundingBox(
            points.Min(p => p.Latitude) - pad, points.Min(p => p.Longitude) - pad, points.Max(p => p.Latitude) + pad, points.Max(p => p.Longitude) + pad)));
    }

    [RelayCommand(CanExecute = nameof(CanRequestSave))]
    private void RequestSave()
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
            _log(Loc.Format("GpsLogSaving", plan.FileCount, plan.Groups.Count));
            var results = await service.WriteAsync(plan, _settings.ToWriteOptions(), LogFromWorker, ct);
            foreach (var (group, result) in results)
            {
                _log(Loc.Format("GpsLogExitCode", GpsArgs.TargetTitle(group.Target), group.Point, result.ExitCode, group.Files.Count));
            }

            var written = _session.PendingFiles.ToList();
            var reread = await service.ReadAsync(written, cancellationToken: ct);
            var failed = _session.CompleteSave(reread);
            StatusText = failed.Count == 0
                ? Loc.Format("GpsSavedVerified", written.Count)
                : Loc.Format("GpsNotVerified", failed.Count);
            foreach (var path in failed)
            {
                _log(Loc.Format("GpsLogNotVerified", path));
            }
        });
        SavePreviews.Clear();
    }

    private bool CanConfirmSave()
    {
        return HasPending && !IsBusy;
    }

    // ---- Internals ------------------------------------------------------------------------------

    private void LoadTree()
    {
        RootNodes.Clear();
        SelectedFolder = null;
        if (string.IsNullOrWhiteSpace(RootFolder) || !Directory.Exists(RootFolder))
        {
            FolderInfo = Loc.Instance["GpsChooseRoot"];
            return;
        }

        var root = new FolderNodeViewModel(RootFolder, null, _treeState);
        RootNodes.Add(root);
        root.IsExpanded = true;
        SelectedFolder = FindLoaded(root, _settings.GpsFolder) ?? root;
    }

    /// <summary>Expands the tree down to the last used folder.</summary>
    private static FolderNodeViewModel? FindLoaded(FolderNodeViewModel node, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !PathUtil.IsSameOrUnder(path, node.Path))
        {
            return null;
        }

        if (PathUtil.Comparer.Equals(PathUtil.Normalize(path), node.Path))
        {
            return node;
        }

        node.IsExpanded = true;
        foreach (var child in node.Children)
        {
            if (FindLoaded(child, path) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private async Task LoadFilesAsync()
    {
        var generation = ++_loadGeneration;
        Files.Clear();
        _selected = [];
        OnPropertyChanged(nameof(HasSelection));
        if (SelectedFolder is not { IsPlaceholder: false } folder)
        {
            RebuildMarkers();
            return;
        }

        var videos = VideoExtensions();
        var filter = Filter;
        var media = await Task.Run(() => MediaFolder.List(folder.Path, filter, videos));
        if (generation != _loadGeneration)
        {
            return;
        }

        foreach (var file in media)
        {
            var row = new GpsFileViewModel(file, GpsWritePlan.CanWrite(file.FullPath, videos));
            ApplySession(row);
            Files.Add(row);
        }

        FolderInfo = Loc.Format("GpsFolderFiles", media.Count, folder.Name);
        RebuildMarkers();
        await ReadPositionsAsync(generation, media.Select(m => m.FullPath).ToList());
    }

    private async Task ReadPositionsAsync(int generation, List<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        try
        {
            var service = new GpsService(new ExifToolRunner(_settings.ExifToolPath));
            var readings = await service.ReadAsync(paths);
            if (generation != _loadGeneration)
            {
                return;
            }

            _session.SetReadings(readings);
            var errors = readings.Count(r => r.Error is not null);
            FolderInfo = Loc.Format("GpsFolderPositions", paths.Count, readings.Count(r => r.HasPosition)) + (errors > 0 ? Loc.Format("GpsFolderUnreadable", errors) : string.Empty);
        }
        catch (ExifToolNotFoundException ex) { FolderInfo = Loc.Format("GpsExifToolNotFound", ex.Message); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { FolderInfo = Loc.Format("GpsReadFailed", ex.Message); }
        finally
        {
            foreach (var row in Files)
            {
                row.IsRead = true;
            }
        }
    }

    private void OnSessionChanged()
    {
        foreach (var row in Files)
        {
            ApplySession(row);
        }

        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(SaveButtonText));
        RequestSaveCommand.NotifyCanExecuteChanged();
        ConfirmSaveCommand.NotifyCanExecuteChanged();
        RevertAllCommand.NotifyCanExecuteChanged();
        SetSelection(_selected);
    }

    private void ApplySession(GpsFileViewModel row)
    {
        var reading = _session.Reading(row.FullPath);
        row.Source = reading?.Source ?? GpsSource.None;
        row.Saved = reading?.Point;
        row.Pending = _session.Pending(row.FullPath);
    }

    private void RebuildMarkers()
    {
        Markers.Clear();
        var selected = new HashSet<string>(_selected.Select(f => f.FullPath), PathUtil.Comparer);
        var groups = Files
            .Select(f => (File: f, Point: f.Pending ?? f.Saved))
            .Where(x => x.Point is not null)
            .GroupBy(x => (x.Point!.Value, x.File.IsPending));
        foreach (var group in groups)
        {
            var names = group.Select(x => x.File.Name).ToList();
            var tip = string.Join(Environment.NewLine, names.Take(10)) + (names.Count > 10 ? Environment.NewLine + Loc.Format("GpsMoreFiles", names.Count - 10) : string.Empty);
            var point = group.Key.Value;
            Markers.Add(new GpsMarkerViewModel(
                new Location(point.Latitude, point.Longitude),
                names.Count.ToString(System.Globalization.CultureInfo.CurrentCulture),
                tip,
                group.Key.IsPending,
                group.Any(x => selected.Contains(x.File.FullPath))));
        }
    }

    private void ApplyProvider()
    {
        var provider = MapProviders.Resolve(SelectedProvider.Id, CustomTemplate, CustomAttribution);
        ProviderError = IsCustomProvider && provider.Id != MapProviders.CustomId
            ? Loc.Instance["GpsProviderError"]
            : string.Empty;
        TileSource = new UriTileSource { UriTemplate = provider.UrlTemplate, Subdomains = [.. provider.Subdomains] };
        Attribution = provider.Attribution;
        MaxZoom = provider.MaxZoom;

        _settings.MapProviderId = SelectedProvider.Id;
        _settings.MapCustomUrlTemplate = CustomTemplate;
        _settings.MapCustomAttribution = CustomAttribution;
        if (_initialized)
        {
            _saveSettings();
        }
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
        catch (OperationCanceledException) { _log(Loc.Instance["LogCancelled"]); }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("GpsExifToolNotFoundStatus", ex.Message); _log(Loc.Format("LogError", ex.Message)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { StatusText = ex.Message; _log(Loc.Format("LogError", ex.Message)); }
        finally
        {
            IsBusy = false;
        }
    }

    private void LogFromWorker(OutputKind kind, string line)
    {
        var text = kind == OutputKind.StandardError ? $"[stderr] {line}" : line;
        Dispatcher.UIThread.Post(() => _log(text));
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
