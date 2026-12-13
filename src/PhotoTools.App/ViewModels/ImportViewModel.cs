using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.Duplicates;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Import;
using PhotoTools.Core.Media;
using PhotoTools.Core.Planning;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// Import from a memory card: copies the photos and videos of a card folder into DEST/yyyy/yyyy-MM-dd (pattern
/// configurable) by capture date, never overwriting and skipping files already imported. The destination folders get
/// the chosen time zone (as in the time zone tool), and the offsets can be written into the photos right away.
/// The card is only read.
/// </summary>
public sealed partial class ImportViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;
    private readonly TreeState _zones;
    private readonly Func<string> _currentFolder;
    private readonly Action<string> _openFolder;
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<ImportItem> _plan = [];
    private IReadOnlyDictionary<string, DateTime> _times = new Dictionary<string, DateTime>();

    public ImportViewModel(AppSettings settings, Action saveSettings, LogViewModel log, TreeState zones, Func<string> currentFolder, Action<string> openFolder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        _zones = zones;
        _currentFolder = currentFolder;
        _openFolder = openFolder;
        Source = settings.ImportSource;
        Destination = settings.ImportDestination.Length > 0 ? settings.ImportDestination : DefaultDestination();
        Pattern = settings.ImportPattern;
        ZoneId = settings.ImportZoneId;
        WriteZone = settings.ImportWriteZone;
        Loc.Instance.CultureChanged += OnCultureChanged;
        UpdateSummary();
    }

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "import";

    public string TitleKey => "ToolImport";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => false;

    public void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection)
    {
    }

    public void Deactivate()
    {
    }

    public void OnItemsChanged(IReadOnlyList<MediaItemViewModel> items)
    {
    }

    public void OnSelectionChanged(IReadOnlyList<MediaItemViewModel> selection)
    {
    }

    public void OnSettingsChanged()
    {
    }

    public void RequestSave()
    {
        if (RequestImportCommand.CanExecute(null))
        {
            RequestImportCommand.Execute(null);
        }
    }

    // ---- State ----------------------------------------------------------------------------------

    public static IReadOnlyList<string> AllZones => OffsetCalculator.AllZoneIds;

    [ObservableProperty]
    public partial string Source { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Destination { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PatternExample))]
    public partial string Pattern { get; set; } = ImportPlanner.DefaultPattern;

    /// <summary>"→ 2026/2026-07-14", or an error for an invalid pattern.</summary>
    public string PatternExample => ImportPlanner.FolderFor(Pattern, new DateTime(2026, 7, 14, 10, 0, 0, DateTimeKind.Unspecified)) is { } folder
        ? "→ " + folder.Replace('\\', '/')
        : Loc.Instance["ImpPatternInvalid"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoneError))]
    public partial string ZoneId { get; set; } = AppSettings.DefaultZone;

    public string ZoneError => OffsetCalculator.FindZone(ZoneId) is null ? Loc.Instance["ErrorUnknownZone"] : string.Empty;

    [ObservableProperty]
    public partial bool WriteZone { get; set; } = true;

    [ObservableProperty]
    public partial IReadOnlyList<ImportRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewCommand), nameof(RequestImportCommand), nameof(ConfirmImportCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsConfirming { get; set; }

    [ObservableProperty]
    public partial string ConfirmText { get; set; } = string.Empty;

    /// <summary>The first folder files were copied to (Open folder).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenImportedCommand))]
    public partial string? ImportedFolder { get; set; }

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

    partial void OnSourceChanged(string value)
    {
        ClearPlan();
    }

    partial void OnDestinationChanged(string value)
    {
        ClearPlan();
    }

    partial void OnPatternChanged(string value)
    {
        ClearPlan();
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand]
    private async Task BrowseSourceAsync()
    {
        if (_ui is not null && await _ui.PickFolderAsync(Loc.Instance["ImpPickSource"]) is { } path)
        {
            Source = path;
        }
    }

    [RelayCommand]
    private void UseCurrentFolder()
    {
        Source = _currentFolder();
    }

    [RelayCommand]
    private async Task BrowseDestinationAsync()
    {
        if (_ui is not null && await _ui.PickFolderAsync(Loc.Instance["ImpPickDestination"]) is { } path)
        {
            Destination = path;
        }
    }

    /// <summary>Lists the card, reads capture times and shows where each file goes.</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task PreviewAsync()
    {
        IsConfirming = false;
        StatusText = string.Empty;
        if (!Directory.Exists(Source))
        {
            StatusText = Loc.Instance["ImpSourceMissing"];
            return;
        }

        if (string.IsNullOrWhiteSpace(Destination) || !Path.IsPathRooted(Destination))
        {
            StatusText = Loc.Instance["ImpDestinationMissing"];
            return;
        }

        if (ImportPlanner.FolderFor(Pattern, DateTime.Today) is null)
        {
            StatusText = Loc.Instance["ImpPatternInvalid"];
            return;
        }

        if (PathUtil.IsSameOrUnder(Destination, Source) || PathUtil.IsSameOrUnder(Source, Destination))
        {
            StatusText = Loc.Instance["ImpNested"];
            return;
        }

        RememberSettings();
        await RunBusyAsync(async ct =>
        {
            var source = Source;
            var videos = MediaTypes.ParseExtensions(_settings.VideoExtensions);
            var files = await Task.Run(() => MediaFolder.ListTree(source, MediaFilter.All, videos, skipCloudOnly: false, ct).Files, ct);
            ProgressText = Loc.Format("ImpReading", files.Count);
            var destination = Destination;
            var pattern = Pattern;
            Dictionary<string, DateTime> times = [];
            Dictionary<string, DateTime> targetTimes = [];
            try
            {
                var runner = new ExifToolRunner(_settings.ExifToolPath);
                times = ImportPlanner.CaptureTimes(await DuplicateFinder.ReadCaptureAsync(runner, files, ct));
                var existing = ImportPlanner.ExistingTargets(files, times, destination, pattern);
                if (existing.Count > 0)
                {
                    targetTimes = ImportPlanner.CaptureTimes(await DuplicateFinder.ReadCaptureAsync(runner, existing, ct));
                }
            }
            catch (ExifToolNotFoundException ex)
            {
                // Without ExifTool the file dates still sort the files; say so.
                _log.Add(Loc.Format("LogExifToolNotFound", ex.Message));
            }

            _times = times;
            _plan = await Task.Run(() => ImportPlanner.Plan(files, times, destination, pattern, sameFile: ImportPlanner.SameFileTest(times, targetTimes)), ct);
            Rows = [.. _plan.Select(i => new ImportRowViewModel(i, source, destination))];
            UpdateSummary();
            _log.Add(Loc.Format("ImpLogPreview", source, files.Count, _plan.Count(i => i.Action == ImportAction.Copy)));
        });
    }

    [RelayCommand(CanExecute = nameof(CanImport))]
    private void RequestImport()
    {
        var copy = _plan.Where(i => i.Action == ImportAction.Copy).ToList();
        var bytes = copy.Sum(i => SafeLength(i.Source));
        ConfirmText = Loc.Format("ImpConfirm", copy.Count, BackupsViewModel.FormatSize(bytes), Destination)
            + " " + (WriteZone && ZoneError.Length == 0 ? Loc.Format("ImpConfirmZone", ZoneId) : Loc.Format("ImpConfirmZoneFolders", ZoneId));
        IsConfirming = true;
    }

    private bool CanImport()
    {
        return !IsBusy && _plan.Any(i => i.Action == ImportAction.Copy);
    }

    private bool CanAct()
    {
        return !IsBusy;
    }

    [RelayCommand]
    private void CancelImport()
    {
        IsConfirming = false;
    }

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task ConfirmImportAsync()
    {
        IsConfirming = false;
        RememberSettings();
        var plan = _plan;
        var zone = ZoneError.Length == 0 ? ZoneId : null;
        var writeZone = WriteZone && zone is not null;
        await RunBusyAsync(async ct =>
        {
            var total = plan.Count(i => i.Action == ImportAction.Copy);
            var progress = new Progress<int>(done => ProgressText = Loc.Format("ImpCopying", done, total));
            var (copied, failed) = await ImportPlanner.CopyAsync(plan, progress, ct);
            foreach (var (item, error) in failed)
            {
                _log.Add(Loc.Format("LogError", $"{item.Source}: {error}"));
            }

            var folders = copied.Select(i => PathUtil.Normalize(i.DestinationFolder)).Distinct(PathUtil.Comparer).Order(PathUtil.Comparer).ToList();
            if (zone is not null)
            {
                foreach (var folder in folders)
                {
                    _zones.FolderZones[folder] = zone;
                }

                _zones.RaiseChanged();
            }

            var zoneText = string.Empty;
            if (writeZone && copied.Count > 0)
            {
                zoneText = " " + await WriteZoneAsync([.. copied.Select(i => i.Destination)], zone!, ct);
            }

            ImportedFolder = folders.FirstOrDefault();
            StatusText = Loc.Format("ImpDone", copied.Count, total, folders.Count) + (failed.Count > 0 ? " " + Loc.Format("ImpFailed", failed.Count) : string.Empty) + zoneText;
            _log.Add(StatusText);
            var source = Source;
            var destination = Destination;
            var copiedTargets = copied.ToDictionary(i => i.Destination, i => i.Source, PathUtil.Comparer);
            var times = _times;
            _plan = ImportPlanner.Plan(
                [.. plan.Select(i => i.Source)],
                times,
                destination,
                Pattern,
                sameFile: (s, t) => (copiedTargets.TryGetValue(t, out var from) && PathUtil.Comparer.Equals(from, s)) || ImportPlanner.SameContent(s, t));
            Rows = [.. _plan.Select(i => new ImportRowViewModel(i, source, destination))];
            UpdateSummary();
        });
    }

    [RelayCommand(CanExecute = nameof(CanOpenImported))]
    private void OpenImported()
    {
        if (ImportedFolder is { } folder)
        {
            _openFolder(folder);
        }
    }

    private bool CanOpenImported()
    {
        return ImportedFolder is not null;
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
    }

    // ---- Internals ------------------------------------------------------------------------------

    /// <summary>Writes the zone's offsets into the imported photos (the time zone tool's rules: files with an offset are left alone).</summary>
    private async Task<string> WriteZoneAsync(IReadOnlyList<string> files, string zone, CancellationToken ct)
    {
        var photos = files.Where(f => MediaTypes.Classify(f) is MediaKind.Photo or MediaKind.Raw).ToList();
        if (photos.Count == 0)
        {
            return string.Empty;
        }

        try
        {
            var service = new ExifToolService(new ExifToolRunner(_settings.ExifToolPath));
            ProgressText = Loc.Format("ImpWritingZone", photos.Count, zone);
            var scan = await service.ScanWithSidecarsAsync(photos, _log.AddFromWorker, cancellationToken: ct);
            var root = Destination;
            var plan = new OffsetPlanner(new ZoneResolver(zone), _settings.AmbiguousPolicy).Plan(root, scan.Records, missing: scan.Missing);
            var results = await service.WriteAsync(plan, _settings.ToWriteOptions(), _log.AddFromWorker, cancellationToken: ct);
            var failed = results.Count(r => !r.Success);
            return failed == 0
                ? Loc.Format("ImpZoneWritten", plan.FilesToWrite, zone)
                : Loc.Format("ImpZoneFailed", failed);
        }
        catch (ExifToolNotFoundException ex) { return Loc.Format("LogExifToolNotFound", ex.Message); }
    }

    private void RememberSettings()
    {
        _settings.ImportSource = Source;
        _settings.ImportDestination = Destination;
        _settings.ImportPattern = Pattern;
        _settings.ImportZoneId = ZoneId;
        _settings.ImportWriteZone = WriteZone;
        _saveSettings();
    }

    private void ClearPlan()
    {
        _plan = [];
        Rows = [];
        IsConfirming = false;
        RequestImportCommand.NotifyCanExecuteChanged();
        ConfirmImportCommand.NotifyCanExecuteChanged();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        RequestImportCommand.NotifyCanExecuteChanged();
        ConfirmImportCommand.NotifyCanExecuteChanged();
        if (_plan.Count == 0)
        {
            SummaryText = Loc.Instance["ImpNotPreviewed"];
            return;
        }

        var copy = _plan.Where(i => i.Action == ImportAction.Copy).ToList();
        SummaryText = Loc.Format(
            "ImpSummary",
            _plan.Count,
            copy.Count,
            BackupsViewModel.FormatSize(copy.Sum(i => SafeLength(i.Source))),
            _plan.Count - copy.Count,
            copy.Select(i => i.DestinationFolder).Distinct(PathUtil.Comparer).Count(),
            _plan.Count(i => i.FromFileTime));
    }

    private static long SafeLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string DefaultDestination()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return pictures.Length > 0 ? pictures : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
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
        catch (OperationCanceledException) { StatusText = Loc.Instance["LogCancelled"]; }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("LogExifToolNotFound", ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { StatusText = Loc.Format("LogError", ex.Message); }
        finally
        {
            IsBusy = false;
            ProgressText = string.Empty;
        }
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(PatternExample));
        OnPropertyChanged(nameof(ZoneError));
        foreach (var row in Rows)
        {
            row.Refresh();
        }

        UpdateSummary();
    }
}

/// <summary>A file of the card in the preview grid.</summary>
public sealed partial class ImportRowViewModel : ObservableObject
{
    private readonly ImportItem _item;

    public ImportRowViewModel(ImportItem item, string source, string destination)
    {
        ArgumentNullException.ThrowIfNull(item);
        _item = item;
        File = Path.GetRelativePath(source, item.Source);
        Target = Path.GetRelativePath(destination, item.Destination);
        Taken = item.Taken.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + (item.FromFileTime ? " *" : string.Empty);
    }

    public string File { get; }

    public string Taken { get; }

    public string Target { get; }

    public bool IsCopy => _item.Action == ImportAction.Copy;

    public string Status => _item.Action == ImportAction.Copy ? Loc.Instance["ImpStatusCopy"] : Loc.Instance["ImpStatusThere"];

    public void Refresh()
    {
        OnPropertyChanged(nameof(Status));
    }
}
