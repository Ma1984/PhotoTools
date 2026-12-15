using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;
using PhotoTools.Core.Planning;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The time zone tab: adds the missing time zone offset to the photos and videos of the browser's folder. The folder is
/// read as soon as it is shown; the zone comes from the folder (set here, inherited by subfolders, shown in the tree) or
/// the default zone in the settings. A selection in the filmstrip narrows the table and the save to the selected files.
/// Photos get the EXIF offset tags, raw files XMP dates in their sidecar, videos QuickTime Keys and XMP dates. Files
/// that already have a zone are never changed. Nothing is written before Save and its confirmation.
/// </summary>
public sealed partial class TimeZoneToolViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;
    private readonly TreeState _treeState;
    private readonly Func<string> _currentFolder;
    private CancellationTokenSource? _cts;
    private bool _active;
    private bool _syncingZone;
    private IReadOnlyList<MediaItemViewModel> _items = [];
    private IReadOnlyList<MediaItemViewModel> _selection = [];

    // The last read, kept so zone and settings changes plan again at once without reading the files again.
    private string _scanRoot = string.Empty;
    private bool _scanIncludedSubfolders;
    private ScanResult? _lastScan;
    private IReadOnlyList<string> _lastFiles = [];
    private IReadOnlyList<string> _lastCloudOnly = [];
    private OffsetPlan _fullPlan = OffsetPlan.Empty;

    public TimeZoneToolViewModel(AppSettings settings, Action saveSettings, LogViewModel log, TreeState treeState, Func<string> currentFolder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(treeState);
        ArgumentNullException.ThrowIfNull(currentFolder);
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        _treeState = treeState;
        _currentFolder = currentFolder;
        _treeState.Changed += (_, _) => OnZonesChanged();
        IncludeSubfolders = settings.TimeZoneIncludeSubfolders;
        Loc.Instance.CultureChanged += OnCultureChanged;
        _log.Add(Loc.Format("LogTzdb", OffsetCalculator.TzdbVersion));
    }

    public static IReadOnlyList<string> AllZones => OffsetCalculator.AllZoneIds;

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "timezone";

    public string TitleKey => "ToolTimeZone";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => false;

    public void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection)
    {
        _active = true;
        _items = items;
        _selection = selection;
        OnFolderChanged();
    }

    public void Deactivate()
    {
        _active = false;
    }

    public void OnItemsChanged(IReadOnlyList<MediaItemViewModel> items)
    {
        _items = items;
        _selection = [];
        OnFolderChanged();
    }

    public void OnSelectionChanged(IReadOnlyList<MediaItemViewModel> selection)
    {
        _selection = selection;
        IsConfirmingApply = false;
        ApplyScope();
    }

    public void OnSettingsChanged()
    {
        OnPropertyChanged(nameof(ZoneSourceText));
        OnPropertyChanged(nameof(ConfirmText));
        Replan();
    }

    /// <summary>Ctrl+S: asks for confirmation of the planned writes.</summary>
    public void RequestSave()
    {
        if (RequestApplyCommand.CanExecute(null))
        {
            RequestApplyCommand.Execute(null);
        }
    }

    public event EventHandler<IReadOnlyList<string>>? FilesWritten;

    /// <summary>Raised to select filmstrip items ("Select files without a zone").</summary>
    public event EventHandler<IReadOnlyList<MediaItemViewModel>>? SelectItemsRequested;

    // ---- Folder and its zone --------------------------------------------------------------------

    public string CurrentFolder => _currentFolder();

    public bool HasFolder => CurrentFolder.Length > 0;

    public string FolderName => HasFolder ? Path.GetFileName(PathUtil.Normalize(CurrentFolder)) is { Length: > 0 } name ? name : CurrentFolder : string.Empty;

    /// <summary>The zone the folder's files get; editing it sets the folder's own zone.</summary>
    [ObservableProperty]
    public partial string ZoneText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ZoneError { get; set; } = string.Empty;

    /// <summary>Where the folder's zone comes from (this folder, a parent folder, the default).</summary>
    public string ZoneSourceText
    {
        get
        {
            if (!HasFolder)
            {
                return Loc.Instance["TzNoFolder"];
            }

            var resolution = CurrentResolver().ResolveForFolder(CurrentFolder);
            return resolution.Source == ZoneSource.Default
                ? Loc.Instance["TzSourceDefault"]
                : PathUtil.Comparer.Equals(resolution.SourceFolder, PathUtil.Normalize(CurrentFolder))
                    ? Loc.Instance["TzSourceThisFolder"]
                    : Loc.Format("TzSourceInherited", Path.GetFileName(resolution.SourceFolder) is { Length: > 0 } n ? n : resolution.SourceFolder);
        }
    }

    /// <summary>The folder has its own zone (it can go back to the inherited or default one).</summary>
    public bool HasOwnZone => HasFolder && _treeState.FolderZones.ContainsKey(PathUtil.Normalize(CurrentFolder));

    /// <summary>Read the folder with all its subfolders (each with its own zone) instead of the filmstrip.</summary>
    [ObservableProperty]
    public partial bool IncludeSubfolders { get; set; }

    // ---- Results --------------------------------------------------------------------------------

    /// <summary>The plan for the scope: the selected files, else everything read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Headline), nameof(Details), nameof(ApplyButtonText), nameof(ConfirmText), nameof(HasMissing), nameof(AllDone))]
    [NotifyCanExecuteChangedFor(nameof(RequestApplyCommand), nameof(ConfirmApplyCommand), nameof(SelectMissingCommand))]
    public partial OffsetPlan Plan { get; set; } = OffsetPlan.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<FileRowViewModel> VisibleRows { get; set; } = [];

    /// <summary>Show only the files that get a zone.</summary>
    [ObservableProperty]
    public partial bool OnlyMissing { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestApplyCommand), nameof(ConfirmApplyCommand), nameof(CancelCommand), nameof(RescanCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConfirmingApply { get; set; }

    /// <summary>Result of the check after the last save.</summary>
    [ObservableProperty]
    public partial string VerificationText { get; set; } = string.Empty;

    public bool HasMissing => Plan.FilesToWrite > 0;

    public bool AllDone => !IsBusy && Plan.Summary.Total > 0 && Plan.FilesToWrite == 0;

    /// <summary>The big line above the table.</summary>
    public string Headline
    {
        get
        {
            if (!HasFolder)
            {
                return Loc.Instance["TzNoFolder"];
            }

            if (IsBusy && Plan.Summary.Total == 0)
            {
                return Loc.Instance["TzReading"];
            }

            var s = Plan.Summary;
            return s.Total == 0 ? Loc.Instance["TzNoFiles"]
                : s.WillWrite > 0 ? Loc.Format("TzHeadlineMissing", s.WillWrite)
                : Loc.Instance["TzHeadlineAllDone"];
        }
    }

    /// <summary>The counts under the headline.</summary>
    public string Details
    {
        get
        {
            var s = Plan.Summary;
            if (s.Total == 0)
            {
                return string.Empty;
            }

            var parts = new List<string> { Loc.Format(_selection.Count > 0 && !IncludeSubfolders ? "TzDetailsSelected" : "TzDetailsFiles", s.Total) };
            if (Plan.VideoFiles.Count > 0)
            {
                parts.Add(Loc.Format("TzDetailsVideos", Plan.VideoFiles.Count));
            }

            if (Plan.SidecarFiles.Count > 0)
            {
                parts.Add(Loc.Format("TzDetailsRaw", Plan.SidecarFiles.Count));
            }

            if (s.HasOffset > 0)
            {
                parts.Add(Loc.Format("TzDetailsHasZone", s.HasOffset));
            }

            var problems = s.Total - s.WillWrite - s.HasOffset;
            if (problems > 0)
            {
                parts.Add(Loc.Format("TzDetailsSkipped", problems));
            }

            return string.Join(" · ", parts);
        }
    }

    public string ApplyButtonText => Loc.Format("TzApplyButton", Plan.FilesToWrite);

    public string ConfirmText =>
        Loc.Format("TzConfirm", Plan.FilesToWrite)
        + (Plan.SidecarFiles.Count > 0 ? " " + Loc.Format("TzConfirmSidecars", Plan.SidecarFiles.Count) : string.Empty)
        + " " + (_settings.KeepBackups ? Loc.Instance["ConfirmBackupsKept"] : Loc.Instance["ConfirmNoBackups"]);

    public void Dispose()
    {
        Loc.Instance.CultureChanged -= OnCultureChanged;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    // ---- Property change hooks ------------------------------------------------------------------

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        if (_settings.TimeZoneIncludeSubfolders != value)
        {
            _settings.TimeZoneIncludeSubfolders = value;
            _saveSettings();
        }

        if (_active)
        {
            _ = ReadAsync();
        }
    }

    partial void OnOnlyMissingChanged(bool value)
    {
        RebuildRows();
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(AllDone));
    }

    partial void OnZoneTextChanged(string value)
    {
        if (_syncingZone || !HasFolder)
        {
            return;
        }

        var zone = value.Trim();
        if (OffsetCalculator.FindZone(zone) is null)
        {
            ZoneError = zone.Length == 0 ? string.Empty : Loc.Instance["ErrorUnknownZone"];
            return;
        }

        ZoneError = string.Empty;
        var folder = PathUtil.Normalize(CurrentFolder);
        if (string.Equals(CurrentResolver().ResolveForFolder(folder).ZoneId, zone, StringComparison.Ordinal))
        {
            return;
        }

        _treeState.FolderZones[folder] = zone;
        _log.Add(Loc.Format("LogZoneSet", folder, zone));
        _treeState.RaiseChanged();
    }

    // ---- Commands -------------------------------------------------------------------------------

    /// <summary>Back to the zone of the parent folder or the default zone.</summary>
    [RelayCommand]
    private void ResetZone()
    {
        var folder = PathUtil.Normalize(CurrentFolder);
        if (_treeState.FolderZones.Remove(folder))
        {
            _log.Add(Loc.Format("LogZoneReset", folder));
            _treeState.RaiseChanged();
        }
    }

    /// <summary>Reads the files again (after changes made outside the app).</summary>
    [RelayCommand(CanExecute = nameof(CanRescan))]
    private Task RescanAsync()
    {
        return ReadAsync();
    }

    private bool CanRescan() => !IsBusy && HasFolder;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void RequestApply()
    {
        VerificationText = string.Empty;
        OnPropertyChanged(nameof(ConfirmText));
        IsConfirmingApply = true;
    }

    private bool CanApply() => !IsBusy && Plan.FilesToWrite > 0;

    [RelayCommand]
    private void CancelApply()
    {
        IsConfirmingApply = false;
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ConfirmApplyAsync()
    {
        IsConfirmingApply = false;
        var plan = Plan;
        var options = _settings.ToWriteOptions();
        await RunBusyAsync(async ct =>
        {
            var service = new ExifToolService(new ExifToolRunner(_settings.ExifToolPath));
            _log.Add(Loc.Format("LogApplying", plan.FilesToWrite, plan.CommandCount));
            var progress = new Progress<int>(done => ProgressText = Loc.Format("ProgressWriting", done, plan.FilesToWrite));
            var results = await service.WriteAsync(plan, options, _log.AddFromWorker, progress, ct);
            foreach (var result in results)
            {
                _log.Add(Loc.Format("LogExitCode", result.Offset, result.ExitCode, result.FileCount));
            }

            _log.Add(Loc.Instance["LogRescanning"]);
            var expected = plan.Files.Where(f => f.Status == PlanStatus.WillWrite)
                .ToDictionary(f => f.FullPath, f => (f.NewOffsetText!, f.UsesSidecar, f.IsVideo), PathUtil.Comparer);
            FilesWritten?.Invoke(this, [.. expected.Keys]);
            await ScanCoreAsync((_lastFiles, _lastCloudOnly), ct);
            VerificationText = Verify(expected);
            _log.Add(VerificationText);
        });
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel()
    {
        _cts?.Cancel();
    }

    /// <summary>Selects the filmstrip items that get a zone.</summary>
    [RelayCommand(CanExecute = nameof(HasMissing))]
    private void SelectMissing()
    {
        var paths = _fullPlan.Files.Where(f => f.Status == PlanStatus.WillWrite).Select(f => f.FullPath).ToHashSet(PathUtil.Comparer);
        SelectItemsRequested?.Invoke(this, [.. _items.Where(i => i.Paths.Any(paths.Contains))]);
    }

    /// <summary>Selects the files of these table rows in the filmstrip.</summary>
    public void SelectRows(IEnumerable<FileRowViewModel> rows)
    {
        var paths = rows.Select(r => r.FullPath).ToHashSet(PathUtil.Comparer);
        var items = _items.Where(i => i.Paths.Any(paths.Contains)).ToList();
        if (items.Count > 0)
        {
            SelectItemsRequested?.Invoke(this, items);
        }
    }

    // ---- Core flow ------------------------------------------------------------------------------

    /// <summary>The photos and writable videos to read: the filmstrip, or the folder with its subfolders.</summary>
    private (IReadOnlyList<string> Files, IReadOnlyList<string> CloudOnly) CollectFiles()
    {
        var videos = MediaTypes.ParseExtensions(_settings.VideoExtensions);
        if (IncludeSubfolders)
        {
            var (tree, cloudOnly) = MediaFolder.ListTree(CurrentFolder, MediaFilter.All, videos, _settings.SkipCloudOnly);
            return ([.. tree.Where(f => IsZoneFile(f, videos))], [.. cloudOnly.Where(f => IsZoneFile(f, videos))]);
        }

        var files = _items.SelectMany(i => i.Item.Files).Select(f => f.FullPath).Where(f => IsZoneFile(f, videos)).ToList();
        if (!_settings.SkipCloudOnly)
        {
            return (files, []);
        }

        var cloud = files.Where(CloudFileDetector.IsOnlineOnly).ToList();
        return ([.. files.Except(cloud, PathUtil.Comparer)], cloud);
    }

    /// <summary>Photos, raw files and the videos ExifTool can write (MP4, MOV...).</summary>
    public static bool IsZoneFile(string path, IReadOnlySet<string>? videoExtensions = null)
    {
        return MediaTypes.Classify(path, videoExtensions) switch
        {
            MediaKind.Photo or MediaKind.Raw => true,
            MediaKind.Video => MediaTypes.WritableVideoExtensions.Contains(Path.GetExtension(path).TrimStart('.')),
            _ => false,
        };
    }

    private async Task ReadAsync()
    {
        IsConfirmingApply = false;
        VerificationText = string.Empty;
        _cts?.Cancel();
        if (!HasFolder)
        {
            return;
        }

        await RunBusyAsync(ct => ScanCoreAsync(CollectFiles(), ct));
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> action)
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        IsBusy = true;
        try
        {
            await action(cts.Token);
        }
        catch (OperationCanceledException) { _log.Add(Loc.Instance["LogCancelled"]); }
        catch (ExifToolNotFoundException ex) { _log.Add(Loc.Format("LogExifToolNotFound", ex.Message)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { _log.Add(Loc.Format("LogError", ex.Message)); }
        finally
        {
            if (_cts == cts)
            {
                IsBusy = false;
                ProgressText = string.Empty;
                _cts = null;
            }

            cts.Dispose();
        }
    }

    private async Task ScanCoreAsync((IReadOnlyList<string> Files, IReadOnlyList<string> CloudOnly) input, CancellationToken ct)
    {
        var (files, cloudOnly) = input;
        var root = CurrentFolder;
        if (files.Count == 0 && cloudOnly.Count == 0)
        {
            Remember(root, ScanResult.Empty, files, cloudOnly);
            await ReplanAsync();
            return;
        }

        var service = new ExifToolService(new ExifToolRunner(_settings.ExifToolPath));
        var progress = new Progress<int>(done => ProgressText = Loc.Format("ProgressScanning", done, files.Count));
        var scan = await service.ScanWithSidecarsAsync(files, _log.AddFromWorker, progress, cancellationToken: ct);
        ct.ThrowIfCancellationRequested();
        Remember(root, scan, files, cloudOnly);
        await ReplanAsync();
        _log.Add(Loc.Format("LogScanComplete", _fullPlan.FilesToWrite, _fullPlan.Summary.Skipped));
    }

    private void Remember(string root, ScanResult scan, IReadOnlyList<string> files, IReadOnlyList<string> cloudOnly)
    {
        _scanRoot = root;
        _scanIncludedSubfolders = IncludeSubfolders;
        _lastScan = scan;
        _lastFiles = files;
        _lastCloudOnly = cloudOnly;
    }

    private void Replan()
    {
        _ = ReplanAsync();
    }

    private async Task ReplanAsync()
    {
        if (_lastScan is not { } scan)
        {
            return;
        }

        var planner = new OffsetPlanner(CurrentResolver(), _settings.AmbiguousPolicy, _settings.VideoTime);
        var root = _scanRoot;
        var cloudOnly = _lastCloudOnly;
        _fullPlan = await Task.Run(() => planner.Plan(root, scan.Records, cloudOnly, scan.Missing));
        ApplyScope();
        RefreshItems();
    }

    /// <summary>Narrows the plan to the selected files (when some are selected and the subfolders are not included).</summary>
    private void ApplyScope()
    {
        if (_selection.Count > 0 && !_scanIncludedSubfolders)
        {
            var selected = _selection.SelectMany(i => i.Paths).ToHashSet(PathUtil.Comparer);
            Plan = new OffsetPlan([.. _fullPlan.Files.Where(f => selected.Contains(f.FullPath))]);
        }
        else
        {
            Plan = _fullPlan;
        }

        RebuildRows();
    }

    private string Verify(Dictionary<string, (string Offset, bool Sidecar, bool Video)> expected)
    {
        if (_lastScan is null)
        {
            return Loc.Instance["VerifyNotPossible"];
        }

        var ok = 0;
        var mismatches = new List<string>();
        foreach (var (path, record) in _lastScan.Records)
        {
            if (!expected.TryGetValue(path, out var want))
            {
                continue;
            }

            var verified = want.Video ? record.VideoZone == want.Offset
                : want.Sidecar ? record.DateZone == want.Offset
                : record.OffsetTimeOriginal == want.Offset && record.OffsetTime == want.Offset && record.OffsetTimeDigitized == want.Offset;
            if (verified)
            {
                ok++;
            }
            else
            {
                mismatches.Add(path);
            }
        }

        foreach (var path in mismatches.Take(20))
        {
            _log.Add(Loc.Format("LogNotVerified", path));
        }

        return mismatches.Count == 0 && ok == expected.Count
            ? Loc.Format("VerifyAllOk", ok)
            : Loc.Format("VerifyPartial", ok, expected.Count, expected.Count - ok);
    }

    private ZoneResolver CurrentResolver()
    {
        return new ZoneResolver(_settings.DefaultZoneId, _treeState.FolderZones);
    }

    private void RebuildRows()
    {
        var files = OnlyMissing ? Plan.Files.Where(f => f.Status == PlanStatus.WillWrite) : Plan.Files;
        VisibleRows = [.. files.Select(f => new FileRowViewModel(f))];
    }

    /// <summary>Shows each item's state on the filmstrip (only while this tab is active).</summary>
    private void RefreshItems()
    {
        if (!_active)
        {
            return;
        }

        var byPath = _fullPlan.Files.ToDictionary(f => f.FullPath, PathUtil.Comparer);
        foreach (var item in _items)
        {
            var planned = item.Paths.Select(p => byPath.GetValueOrDefault(p)).OfType<PlannedFile>().ToList();
            var write = planned.FirstOrDefault(p => p.Status == PlanStatus.WillWrite);
            item.IsUnsaved = false;
            item.ToolMark = write is not null ? "🕓" : string.Empty;
            item.ToolStatus = planned.Count == 0
                ? string.Empty
                : write is not null
                    ? Loc.Format("TzItemWillWrite", write.NewOffsetText)
                    : planned[0].Status == PlanStatus.HasOffset
                        ? Loc.Format("TzItemHasOffset", planned[0].ExistingOffset)
                        : Loc.Instance["TzItemSkipped"];
        }
    }

    private void OnFolderChanged()
    {
        SyncZone();
        OnPropertyChanged(nameof(CurrentFolder));
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(FolderName));
        OnPropertyChanged(nameof(ZoneSourceText));
        OnPropertyChanged(nameof(HasOwnZone));
        RescanCommand.NotifyCanExecuteChanged();
        if (!_active)
        {
            return;
        }

        var sameRead = PathUtil.Comparer.Equals(_scanRoot, CurrentFolder) && _scanIncludedSubfolders == IncludeSubfolders && _lastScan is not null
            && (IncludeSubfolders || SameFiles());
        if (sameRead)
        {
            ApplyScope();
            RefreshItems();
            return;
        }

        _lastScan = null;
        _fullPlan = OffsetPlan.Empty;
        Plan = OffsetPlan.Empty;
        RebuildRows();
        _ = ReadAsync();
    }

    private bool SameFiles()
    {
        var videos = MediaTypes.ParseExtensions(_settings.VideoExtensions);
        var now = _items.SelectMany(i => i.Paths).Where(f => IsZoneFile(f, videos)).ToHashSet(PathUtil.Comparer);
        return now.SetEquals(_lastFiles.Concat(_lastCloudOnly));
    }

    private void SyncZone()
    {
        _syncingZone = true;
        try
        {
            ZoneText = HasFolder ? CurrentResolver().ResolveForFolder(CurrentFolder).ZoneId : string.Empty;
            ZoneError = string.Empty;
        }
        finally
        {
            _syncingZone = false;
        }
    }

    private void OnZonesChanged()
    {
        _settings.FolderZones = new Dictionary<string, string>(_treeState.FolderZones, PathUtil.Comparer);
        _saveSettings();
        SyncZone();
        OnPropertyChanged(nameof(ZoneSourceText));
        OnPropertyChanged(nameof(HasOwnZone));
        Replan();
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        if (ZoneError.Length > 0)
        {
            ZoneError = Loc.Instance["ErrorUnknownZone"];
        }

        OnPropertyChanged(nameof(ZoneSourceText));
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(ApplyButtonText));
        OnPropertyChanged(nameof(ConfirmText));
        Replan();
    }
}
