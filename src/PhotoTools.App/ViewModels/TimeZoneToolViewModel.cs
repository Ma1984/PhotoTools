using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;
using PhotoTools.Core.Planning;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The time zone tool: adds missing time zone offsets to photos of the browser's folder (the selected items, all items,
/// or the folder with its subfolders). The zone comes from the folder (set here, inherited by subfolders, shown in the
/// tree) or the default zone. Photos get the EXIF offset tags in the file; raw files get XMP dates with offset in their
/// sidecar. Nothing is written before Apply and its confirmation.
/// </summary>
public sealed partial class TimeZoneToolViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;
    private readonly TreeState _treeState;
    private readonly Func<string> _currentFolder;
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private bool _syncingZoneSelection;
    private bool _active;
    private IReadOnlyList<MediaItemViewModel> _items = [];
    private IReadOnlyList<MediaItemViewModel> _selection = [];

    // The last scan, kept so zone/option changes re-plan instantly without re-reading files.
    private string _scanRoot = string.Empty;
    private ScanResult? _lastScan;
    private IReadOnlyList<string> _lastFiles = [];
    private IReadOnlyList<string> _lastCloudOnly = [];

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

        DefaultZoneId = settings.DefaultZoneId;
        AmbiguousPolicy = settings.AmbiguousPolicy;
        SelectedAmbiguousPolicy = AmbiguousPolicies.First(o => o.Value == AmbiguousPolicy);
        IncludeSubfolders = settings.TimeZoneIncludeSubfolders;
        FilteredZones = AllZones;
        RebuildScanPreview();
        Loc.Instance.CultureChanged += OnCultureChanged;
        Log(Loc.Format("LogTzdb", OffsetCalculator.TzdbVersion));
    }

    public static IReadOnlyList<string> AllZones => OffsetCalculator.AllZoneIds;

    public static IReadOnlyList<LocalizedOption<AmbiguousTimePolicy>> AmbiguousPolicies { get; } =
    [
        new(AmbiguousTimePolicy.Skip, "PolicySkip"),
        new(AmbiguousTimePolicy.Earlier, "PolicyEarlier"),
        new(AmbiguousTimePolicy.Later, "PolicyLater"),
    ];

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
        OnPropertyChanged(nameof(ScopeText));
        ScanCommand.NotifyCanExecuteChanged();
    }

    public void OnSettingsChanged()
    {
        RebuildScanPreview();
        RebuildWritePreviews();
        OnPropertyChanged(nameof(ConfirmText));
    }

    /// <summary>Ctrl+S: asks for confirmation of the planned writes.</summary>
    public void RequestSave()
    {
        if (RequestApplyCommand.CanExecute(null))
        {
            RequestApplyCommand.Execute(null);
        }
    }

    // ---- Scope and options ----------------------------------------------------------------------

    /// <summary>Scan the folder with all its subfolders instead of the filmstrip items.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeText))]
    public partial bool IncludeSubfolders { get; set; }

    /// <summary>What Scan will read.</summary>
    public string ScopeText
    {
        get
        {
            if (CurrentFolder.Length == 0)
            {
                return Loc.Instance["TzScopeNoFolder"];
            }

            if (IncludeSubfolders)
            {
                return Loc.Instance["TzScopeTree"];
            }

            return _selection.Count > 0
                ? Loc.Format("TzScopeSelection", _selection.Count)
                : Loc.Format("TzScopeFolder", PhotoItems(_items).Count());
        }
    }

    [ObservableProperty]
    public partial string DefaultZoneId { get; set; } = AppSettings.DefaultZone;

    [ObservableProperty]
    public partial string DefaultZoneError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial AmbiguousTimePolicy AmbiguousPolicy { get; set; }

    [ObservableProperty]
    public partial LocalizedOption<AmbiguousTimePolicy>? SelectedAmbiguousPolicy { get; set; }

    private bool KeepBackups => _settings.KeepBackups;

    private bool PreserveModificationTime => _settings.PreserveModificationTime;

    private string ExifToolPath => _settings.ExifToolPath;

    // ---- Zone of the current folder -------------------------------------------------------------

    public string CurrentFolder => _currentFolder();

    public bool HasFolder => CurrentFolder.Length > 0;

    [ObservableProperty]
    public partial string ZoneFilter { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> FilteredZones { get; set; }

    [ObservableProperty]
    public partial string? SelectedZone { get; set; }

    public string SelectedFolderInfo
    {
        get
        {
            if (!HasFolder)
            {
                return Loc.Instance["SelectedFolderHint"];
            }

            var folder = CurrentFolder;
            var resolution = CurrentResolver().ResolveForFolder(folder);
            var source = resolution.Source == ZoneSource.Default
                ? Loc.Instance["ZoneSourceDefault"]
                : PathUtil.Comparer.Equals(resolution.SourceFolder, folder)
                    ? Loc.Instance["ZoneSourceThisFolder"]
                    : Loc.Format("ZoneSourceInherited", resolution.SourceFolder);
            return $"{folder}{Environment.NewLine}{Loc.Format("EffectiveZone", resolution.ZoneId, source)}";
        }
    }

    // ---- Results --------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyButtonText), nameof(SummaryText), nameof(ShortSummary))]
    [NotifyCanExecuteChangedFor(nameof(RequestApplyCommand))]
    public partial OffsetPlan Plan { get; set; } = OffsetPlan.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowCountText))]
    public partial IReadOnlyList<FileRowViewModel> VisibleRows { get; set; } = [];

    public string RowCountText => Loc.Format("RowCount", VisibleRows.Count);

    [ObservableProperty]
    public partial bool HideSkipped { get; set; }

    public ObservableCollection<CommandPreviewViewModel> WritePreviews { get; } = [];

    [ObservableProperty]
    public partial CommandPreviewViewModel? ScanPreview { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(RequestApplyCommand), nameof(ConfirmApplyCommand), nameof(CancelCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConfirmingApply { get; set; }

    [ObservableProperty]
    public partial string VerificationText { get; set; } = string.Empty;

    public string ApplyButtonText => Loc.Format("ApplyButton", Plan.FilesToWrite, Plan.CommandCount);

    public string ConfirmText =>
        Loc.Format("ConfirmWrite", Plan.FilesToWrite - Plan.SidecarFiles.Count, Plan.CommandCount)
        + (Plan.SidecarFiles.Count > 0 ? " " + Loc.Format("TzConfirmSidecars", Plan.SidecarFiles.Count) : string.Empty)
        + " " + (KeepBackups ? Loc.Instance["ConfirmBackupsKept"] : Loc.Instance["ConfirmNoBackups"]);

    public string ShortSummary => Plan.Summary.Total == 0
        ? string.Empty
        : Loc.Format("ShortSummary", Plan.Summary.WillWrite, Plan.Summary.Skipped);

    public string SummaryText
    {
        get
        {
            var s = Plan.Summary;
            var lines = new List<string>
            {
                Loc.Format("SummaryFound", s.Total),
                Loc.Format("SummaryToWrite", s.WillWrite, Plan.CommandCount),
                Loc.Format("SummaryHasOffset", s.HasOffset),
                Loc.Format("SummaryNoDate", s.NoDate),
                Loc.Format("SummaryAmbiguous", s.Ambiguous),
                Loc.Format("SummaryNonexistent", s.Nonexistent),
            };
            if (OperatingSystem.IsWindows() || s.CloudOnly > 0)
            {
                lines.Add(Loc.Format("SummaryCloudOnly", s.CloudOnly));
            }

            lines.Add(Loc.Format("SummaryReadErrors", s.ReadError));
            if (s.UnknownZone > 0)
            {
                lines.Add(Loc.Format("SummaryUnknownZone", s.UnknownZone));
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    public void Dispose()
    {
        Loc.Instance.CultureChanged -= OnCultureChanged;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void AttachUi(IUiServices ui)
    {
        _ui = ui;
    }

    // ---- Property change hooks ------------------------------------------------------------------

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        _settings.TimeZoneIncludeSubfolders = value;
        _saveSettings();
    }

    partial void OnDefaultZoneIdChanged(string value)
    {
        if (OffsetCalculator.FindZone(value) is null)
        {
            DefaultZoneError = Loc.Instance["ErrorUnknownZone"];
            return;
        }

        DefaultZoneError = string.Empty;
        _settings.DefaultZoneId = value;
        _saveSettings();
        Replan();
        OnPropertyChanged(nameof(SelectedFolderInfo));
    }

    partial void OnSelectedAmbiguousPolicyChanged(LocalizedOption<AmbiguousTimePolicy>? value)
    {
        if (value is not null)
        {
            AmbiguousPolicy = value.Value;
        }
    }

    partial void OnAmbiguousPolicyChanged(AmbiguousTimePolicy value)
    {
        _settings.AmbiguousPolicy = value;
        _saveSettings();
        Replan();
    }

    partial void OnHideSkippedChanged(bool value)
    {
        RebuildRows();
    }

    partial void OnZoneFilterChanged(string value)
    {
        var filter = value.Trim();
        FilteredZones = filter.Length == 0
            ? AllZones
            : [.. AllZones.Where(z => z.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || z.Replace('_', ' ').Contains(filter, StringComparison.OrdinalIgnoreCase))];
    }

    partial void OnSelectedZoneChanged(string? value)
    {
        if (_syncingZoneSelection || value is null || !HasFolder)
        {
            return;
        }

        var folder = PathUtil.Normalize(CurrentFolder);
        if (!string.Equals(_treeState.FolderZones.GetValueOrDefault(folder), value, StringComparison.Ordinal))
        {
            _treeState.FolderZones[folder] = value;
            Log(Loc.Format("LogZoneSet", folder, value));
            _treeState.RaiseChanged();
        }
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(HasFolder))]
    private void ResetZone()
    {
        var folder = PathUtil.Normalize(CurrentFolder);
        if (_treeState.FolderZones.Remove(folder))
        {
            Log(Loc.Format("LogZoneReset", folder));
            _treeState.RaiseChanged();
        }

        SyncZoneSelection();
    }

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        IsConfirmingApply = false;
        VerificationText = string.Empty;
        await RunBusyAsync(ct => ScanCoreAsync(CollectFiles(), ct));
    }

    private bool CanScan()
    {
        return !IsBusy && HasFolder;
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void RequestApply()
    {
        OnPropertyChanged(nameof(ConfirmText));
        IsConfirmingApply = true;
    }

    private bool CanApply()
    {
        return !IsBusy && Plan.FilesToWrite > 0;
    }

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
        var options = CurrentWriteOptions();
        var files = _lastFiles;
        await RunBusyAsync(async ct =>
        {
            var service = new ExifToolService(new ExifToolRunner(ExifToolPath));
            Log(Loc.Format("LogApplying", plan.FilesToWrite, plan.CommandCount));
            var progress = new Progress<int>(done => ProgressText = Loc.Format("ProgressWriting", done, plan.FilesToWrite));
            var results = await service.WriteAsync(plan, options, _log.AddFromWorker, progress, ct);
            foreach (var result in results)
            {
                Log(Loc.Format("LogExitCode", result.Offset, result.ExitCode, result.FileCount));
            }

            Log(Loc.Instance["LogRescanning"]);
            var expected = plan.Files.Where(f => f.Status == PlanStatus.WillWrite)
                .ToDictionary(f => f.FullPath, f => (f.NewOffsetText!, f.UsesSidecar), PathUtil.Comparer);
            await ScanCoreAsync((files, _lastCloudOnly), ct);
            VerificationText = Verify(expected);
            Log(VerificationText);
        });
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel()
    {
        _cts?.Cancel();
    }

    // ---- Core flow ------------------------------------------------------------------------------

    /// <summary>The photos to scan: the selection, else the filmstrip, else (with subfolders) the folder tree. Videos are left out.</summary>
    private (IReadOnlyList<string> Files, IReadOnlyList<string> CloudOnly) CollectFiles()
    {
        if (IncludeSubfolders)
        {
            return MediaFolder.ListTree(CurrentFolder, MediaFilter.Photos, MediaTypes.ParseExtensions(_settings.VideoExtensions), _settings.SkipCloudOnly);
        }

        var items = _selection.Count > 0 ? _selection : _items;
        var files = items.SelectMany(i => i.Item.Files).Where(f => f.Kind is MediaKind.Photo or MediaKind.Raw).Select(f => f.FullPath).ToList();
        if (!_settings.SkipCloudOnly)
        {
            return (files, []);
        }

        var cloud = files.Where(CloudFileDetector.IsOnlineOnly).ToList();
        return ([.. files.Except(cloud, PathUtil.Comparer)], cloud);
    }

    private static IEnumerable<MediaItemViewModel> PhotoItems(IEnumerable<MediaItemViewModel> items)
    {
        return items.Where(i => i.Kind is MediaKind.Photo or MediaKind.Raw);
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> action)
    {
        _cts = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            await action(_cts.Token);
        }
        catch (OperationCanceledException) { Log(Loc.Instance["LogCancelled"]); }
        catch (ExifToolNotFoundException ex) { Log(Loc.Format("LogExifToolNotFound", ex.Message)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Log(Loc.Format("LogError", ex.Message)); }
        finally
        {
            IsBusy = false;
            ProgressText = string.Empty;
            _cts.Dispose();
            _cts = null;
        }
    }

    private async Task ScanCoreAsync((IReadOnlyList<string> Files, IReadOnlyList<string> CloudOnly) input, CancellationToken ct)
    {
        var (files, cloudOnly) = input;
        if (files.Count == 0 && cloudOnly.Count == 0)
        {
            Log(Loc.Instance["TzLogNothingToScan"]);
            return;
        }

        var cloudNote = cloudOnly.Count > 0 ? Loc.Format("LogCloudOnlySkipped", cloudOnly.Count) : string.Empty;
        Log(Loc.Format("LogFoundFiles", files.Count, cloudNote));
        var service = new ExifToolService(new ExifToolRunner(ExifToolPath));
        var progress = new Progress<int>(done => ProgressText = Loc.Format("ProgressScanning", done, files.Count));
        var scan = await service.ScanWithSidecarsAsync(files, _log.AddFromWorker, progress, cancellationToken: ct);

        _scanRoot = CurrentFolder;
        _lastScan = scan;
        _lastFiles = files;
        _lastCloudOnly = cloudOnly;
        RebuildScanPreview();
        await ReplanAsync();
        Log(Loc.Format("LogScanComplete", Plan.FilesToWrite, Plan.Summary.Skipped));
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

        var planner = new OffsetPlanner(CurrentResolver(), AmbiguousPolicy);
        var root = _scanRoot;
        var cloudOnly = _lastCloudOnly;
        var plan = await Task.Run(() => planner.Plan(root, scan.Records, cloudOnly, scan.Missing));
        Plan = plan;
        RebuildRows();
        RebuildWritePreviews();
        RefreshItems();
    }

    private string Verify(Dictionary<string, (string Offset, bool Sidecar)> expected)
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

            var verified = want.Sidecar
                ? record.DateZone == want.Offset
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
            Log(Loc.Format("LogNotVerified", path));
        }

        return mismatches.Count == 0 && ok == expected.Count
            ? Loc.Format("VerifyAllOk", ok)
            : Loc.Format("VerifyPartial", ok, expected.Count, expected.Count - ok);
    }

    private ZoneResolver CurrentResolver()
    {
        var defaultZone = OffsetCalculator.FindZone(DefaultZoneId) is null ? _settings.DefaultZoneId : DefaultZoneId;
        return new ZoneResolver(defaultZone, _treeState.FolderZones);
    }

    private WriteOptions CurrentWriteOptions()
    {
        return new WriteOptions(PreserveModificationTime, OverwriteOriginal: !KeepBackups);
    }

    private void RebuildRows()
    {
        var files = HideSkipped ? Plan.Files.Where(f => !f.IsSkipped) : Plan.Files;
        VisibleRows = [.. files.Select(f => new FileRowViewModel(f))];
    }

    private void RebuildWritePreviews()
    {
        WritePreviews.Clear();
        var options = CurrentWriteOptions();
        foreach (var group in Plan.Groups)
        {
            WritePreviews.Add(new CommandPreviewViewModel(group.BuildCommand(options), ExifToolPath, CopyAsync));
        }

        if (Plan.BuildSidecarCommand(options) is { } sidecars)
        {
            WritePreviews.Add(new CommandPreviewViewModel(sidecars, ExifToolPath, CopyAsync));
        }
    }

    private void RebuildScanPreview()
    {
        var files = _lastFiles;
        var batches = (files.Count + ExifToolService.ScanBatchSize - 1) / ExifToolService.ScanBatchSize;
        var note = files.Count == 0
            ? Loc.Instance["ScanNoteNoFiles"]
            : Loc.Format("ScanNoteFiles", files.Count, batches, ExifToolService.ScanBatchSize);
        ScanPreview = new CommandPreviewViewModel(ExifToolArgs.BuildScan(files), ExifToolPath, CopyAsync, note);
    }

    /// <summary>Shows each item's plan on the filmstrip (only while this tool is active).</summary>
    private void RefreshItems()
    {
        if (!_active)
        {
            return;
        }

        var byPath = Plan.Files.ToDictionary(f => f.FullPath, PathUtil.Comparer);
        foreach (var item in _items)
        {
            var planned = item.Paths.Select(p => byPath.GetValueOrDefault(p)).OfType<PlannedFile>().ToList();
            item.IsUnsaved = planned.Any(p => p.Status == PlanStatus.WillWrite);
            item.ToolMark = planned.Count == 0 ? string.Empty : item.IsUnsaved ? "🕓" : string.Empty;
            item.ToolStatus = planned.Count == 0
                ? string.Empty
                : planned.FirstOrDefault(p => p.Status == PlanStatus.WillWrite) is { } write
                    ? Loc.Format("TzItemWillWrite", write.NewOffsetText)
                    : planned[0].Status == PlanStatus.HasOffset
                        ? Loc.Format("TzItemHasOffset", planned[0].ExistingOffset)
                        : Loc.Instance["TzItemSkipped"];
        }
    }

    private void OnFolderChanged()
    {
        if (!PathUtil.Comparer.Equals(_scanRoot, CurrentFolder))
        {
            _lastScan = null;
            _lastFiles = [];
            _lastCloudOnly = [];
            Plan = OffsetPlan.Empty;
            VerificationText = string.Empty;
            IsConfirmingApply = false;
            RebuildRows();
            RebuildWritePreviews();
            RebuildScanPreview();
        }

        RefreshItems();
        SyncZoneSelection();
        OnPropertyChanged(nameof(CurrentFolder));
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(SelectedFolderInfo));
        OnPropertyChanged(nameof(ScopeText));
        ScanCommand.NotifyCanExecuteChanged();
        ResetZoneCommand.NotifyCanExecuteChanged();
    }

    private void SyncZoneSelection()
    {
        _syncingZoneSelection = true;
        try
        {
            SelectedZone = HasFolder ? _treeState.FolderZones.GetValueOrDefault(PathUtil.Normalize(CurrentFolder)) : null;
        }
        finally
        {
            _syncingZoneSelection = false;
        }
    }

    private void OnZonesChanged()
    {
        _settings.FolderZones = new Dictionary<string, string>(_treeState.FolderZones, PathUtil.Comparer);
        _saveSettings();
        OnPropertyChanged(nameof(SelectedFolderInfo));
        Replan();
    }

    private Task CopyAsync(string text)
    {
        if (_ui is null)
        {
            return Task.CompletedTask;
        }

        Log(Loc.Format("LogCopiedArgFile", text.Length));
        return _ui.CopyToClipboardAsync(text);
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        if (DefaultZoneError.Length > 0)
        {
            DefaultZoneError = Loc.Instance["ErrorUnknownZone"];
        }

        OnPropertyChanged(nameof(SelectedFolderInfo));
        OnPropertyChanged(nameof(ApplyButtonText));
        OnPropertyChanged(nameof(ConfirmText));
        OnPropertyChanged(nameof(ShortSummary));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(RowCountText));
        OnPropertyChanged(nameof(ScopeText));
        RebuildScanPreview();
        Replan();
    }

    private void Log(string line)
    {
        _log.Add(line);
    }
}
