using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Model;
using PhotoTools.Core.Planning;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The time zone tool: adds missing EXIF offset tags. It still has its own root folder and checked-folder tree; the next
/// phase moves it onto the shell's browser.
/// </summary>
public sealed partial class TimeZoneToolViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;
    private readonly TreeState _treeState;
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private bool _syncingZoneSelection;
    private readonly bool _initialized;

    // The last scan, kept so zone/option changes re-plan instantly without re-reading files.
    private string _scanRoot = string.Empty;
    private ScanResult? _lastScan;
    private EnumeratedFiles? _lastEnumeration;

    public TimeZoneToolViewModel(AppSettings settings, Action saveSettings, LogViewModel log)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(log);
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        Loc.Instance.CultureChanged += OnCultureChanged;

        _treeState = new TreeState(_settings.FolderZones, _settings.CheckedFolders);
        _treeState.Changed += (_, _) => OnTreeChanged();

        RootFolder = _settings.RootFolder;
        Extensions = _settings.Extensions;
        DefaultZoneId = _settings.DefaultZoneId;
        AmbiguousPolicy = _settings.AmbiguousPolicy;
        SelectedAmbiguousPolicy = AmbiguousPolicies.First(o => o.Value == AmbiguousPolicy);
        FilteredZones = AllZones;

        LoadTree();
        RebuildScanPreview();
        _initialized = true;
        Log(Loc.Format("LogTzdb", OffsetCalculator.TzdbVersion));
    }

    public string Id => "timezone";

    public string TitleKey => "ToolTimeZone";

    public bool UsesBrowser => false;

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

    /// <summary>Ctrl+S: asks for confirmation of the planned writes.</summary>
    public void RequestSave()
    {
        if (RequestApplyCommand.CanExecute(null))
        {
            RequestApplyCommand.Execute(null);
        }
    }

    public static IReadOnlyList<string> AllZones => OffsetCalculator.AllZoneIds;

    public static IReadOnlyList<LocalizedOption<AmbiguousTimePolicy>> AmbiguousPolicies { get; } =
    [
        new(AmbiguousTimePolicy.Skip, "PolicySkip"),
        new(AmbiguousTimePolicy.Earlier, "PolicyEarlier"),
        new(AmbiguousTimePolicy.Later, "PolicyLater"),
    ];

    public static bool IsWindows => OperatingSystem.IsWindows();

    // ---- Top bar --------------------------------------------------------------------------------

    [ObservableProperty]
    public partial string RootFolder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Extensions { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DefaultZoneId { get; set; } = AppSettings.DefaultZone;

    [ObservableProperty]
    public partial string DefaultZoneError { get; set; } = string.Empty;

    // ---- Options --------------------------------------------------------------------------------

    [ObservableProperty]
    public partial AmbiguousTimePolicy AmbiguousPolicy { get; set; }

    [ObservableProperty]
    public partial LocalizedOption<AmbiguousTimePolicy>? SelectedAmbiguousPolicy { get; set; }

    /// <summary>Backups and -P come from the settings window.</summary>
    private bool KeepBackups => _settings.KeepBackups;

    private bool PreserveModificationTime => _settings.PreserveModificationTime;

    private bool SkipCloudOnly => _settings.SkipCloudOnly;

    private string ExifToolPath => _settings.ExifToolPath;

    // ---- Tree and zone picker -------------------------------------------------------------------

    public ObservableCollection<FolderNodeViewModel> RootNodes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedFolder), nameof(SelectedFolderInfo))]
    [NotifyCanExecuteChangedFor(nameof(ResetZoneCommand))]
    public partial FolderNodeViewModel? SelectedFolder { get; set; }

    public bool HasSelectedFolder => SelectedFolder is { IsPlaceholder: false };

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
            if (SelectedFolder is not { IsPlaceholder: false } folder)
            {
                return Loc.Instance["SelectedFolderHint"];
            }

            var resolution = CurrentResolver().ResolveForFolder(folder.Path);
            var source = resolution.Source == ZoneSource.Default
                ? Loc.Instance["ZoneSourceDefault"]
                : PathUtil.Comparer.Equals(resolution.SourceFolder, folder.Path)
                    ? Loc.Instance["ZoneSourceThisFolder"]
                    : Loc.Format("ZoneSourceInherited", resolution.SourceFolder);
            return $"{folder.Path}{Environment.NewLine}{Loc.Format("EffectiveZone", resolution.ZoneId, source)}";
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

    public string ApplyButtonText => Loc.Format("ApplyButton", Plan.FilesToWrite, Plan.Groups.Count);

    public string ConfirmText =>
        Loc.Format("ConfirmWrite", Plan.FilesToWrite, Plan.Groups.Count) + " "
        + (KeepBackups ? Loc.Instance["ConfirmBackupsKept"] : Loc.Instance["ConfirmNoBackups"]);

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
                Loc.Format("SummaryToWrite", s.WillWrite, Plan.Groups.Count),
                Loc.Format("SummaryHasOffset", s.HasOffset),
                Loc.Format("SummaryNoDate", s.NoDate),
                Loc.Format("SummaryAmbiguous", s.Ambiguous),
                Loc.Format("SummaryNonexistent", s.Nonexistent),
            };
            if (IsWindows || s.CloudOnly > 0)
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

    /// <summary>The shell calls this when the settings window changed ExifTool path, backups or -P.</summary>
    public void OnSettingsChanged()
    {
        RebuildScanPreview();
        RebuildWritePreviews();
        OnPropertyChanged(nameof(ConfirmText));
    }

    partial void OnRootFolderChanged(string value)
    {
        _settings.RootFolder = value;
        SaveSettings();
        LoadTree();
    }

    partial void OnExtensionsChanged(string value)
    {
        _settings.Extensions = value;
        SaveSettings();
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
        SaveSettings();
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
        SaveSettings();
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

    partial void OnSelectedFolderChanged(FolderNodeViewModel? value)
    {
        _syncingZoneSelection = true;
        try
        {
            SelectedZone = value?.ExplicitZone;
        }
        finally
        {
            _syncingZoneSelection = false;
        }
    }

    partial void OnSelectedZoneChanged(string? value)
    {
        if (_syncingZoneSelection || value is null || SelectedFolder is not { IsPlaceholder: false } folder)
        {
            return;
        }

        if (!string.Equals(folder.ExplicitZone, value, StringComparison.Ordinal))
        {
            folder.SetExplicitZone(value);
            Log(Loc.Format("LogZoneSet", folder.Path, value));
        }
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand]
    private async Task BrowseRootAsync()
    {
        if (_ui is not null && await _ui.PickFolderAsync(Loc.Instance["PickRootFolder"]) is { } path)
        {
            RootFolder = path;
        }
    }

    /// <summary>Called by the view when a folder is dropped on the window.</summary>
    public void DropFolder(string path)
    {
        if (Directory.Exists(path))
        {
            RootFolder = path;
        }
        else if (File.Exists(path) && Path.GetDirectoryName(path) is { } dir)
        {
            RootFolder = dir;
        }
    }

    [RelayCommand(CanExecute = nameof(CanResetZone))]
    private void ResetZone()
    {
        if (SelectedFolder is { IsPlaceholder: false } folder)
        {
            folder.SetExplicitZone(null);
            _syncingZoneSelection = true;
            SelectedZone = null;
            _syncingZoneSelection = false;
            Log(Loc.Format("LogZoneReset", folder.Path));
        }
    }

    private bool CanResetZone()
    {
        return HasSelectedFolder;
    }

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        IsConfirmingApply = false;
        VerificationText = string.Empty;
        await RunBusyAsync(ct => ScanCoreAsync(ct));
    }

    private bool CanScan()
    {
        return !IsBusy;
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
        await RunBusyAsync(async ct =>
        {
            var service = new ExifToolService(new ExifToolRunner(ExifToolPath));
            Log(Loc.Format("LogApplying", plan.FilesToWrite, plan.Groups.Count));
            var progress = new Progress<int>(done => ProgressText = Loc.Format("ProgressWriting", done, plan.FilesToWrite));
            var results = await service.WriteAsync(plan, options, LogFromWorker, progress, ct);
            foreach (var result in results)
            {
                Log(Loc.Format("LogExitCode", result.Offset, result.ExitCode, result.FileCount));
            }

            Log(Loc.Instance["LogRescanning"]);
            var expected = plan.Groups.SelectMany(g => g.Files).ToDictionary(f => f.FullPath, f => f.NewOffsetText!, PathUtil.Comparer);
            await ScanCoreAsync(ct);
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
            SaveSettings();
        }
    }

    private async Task ScanCoreAsync(CancellationToken ct)
    {
        var root = RootFolder;
        var checkedFolders = _treeState.CheckedFolders.Where(Directory.Exists).ToList();
        if (checkedFolders.Count == 0)
        {
            Log(Loc.Instance["LogNothingToScan"]);
            return;
        }

        var filter = new ExtensionFilter(Extensions);
        var skipCloud = SkipCloudOnly;
        ProgressText = Loc.Instance["ProgressListing"];
        var enumeration = await Task.Run(() => FileEnumerator.Enumerate(checkedFolders, filter, skipCloud, ct), ct);
        var cloudNote = enumeration.CloudOnly.Count > 0 ? Loc.Format("LogCloudOnlySkipped", enumeration.CloudOnly.Count) : string.Empty;
        Log(Loc.Format("LogFoundFiles", enumeration.Files.Count, cloudNote));
        foreach (var bad in enumeration.Unsupported)
        {
            Log(Loc.Format("LogSkippedLineBreak", bad));
        }

        var service = new ExifToolService(new ExifToolRunner(ExifToolPath));
        var progress = new Progress<int>(done => ProgressText = Loc.Format("ProgressScanning", done, enumeration.Files.Count));
        var scan = await service.ScanAsync(enumeration.Files, LogFromWorker, progress, ct);

        _scanRoot = root;
        _lastScan = scan;
        _lastEnumeration = enumeration;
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
        if (_lastScan is not { } scan || _lastEnumeration is not { } enumeration)
        {
            return;
        }

        var planner = new OffsetPlanner(CurrentResolver(), AmbiguousPolicy);
        var root = _scanRoot;
        var plan = await Task.Run(() => planner.Plan(root, scan.Records, enumeration.CloudOnly, scan.Missing));
        Plan = plan;
        RebuildRows();
        RebuildWritePreviews();
    }

    private string Verify(Dictionary<string, string> expected)
    {
        if (_lastScan is null)
        {
            return Loc.Instance["VerifyNotPossible"];
        }

        var ok = 0;
        var mismatches = new List<string>();
        foreach (var (path, record) in _lastScan.Records)
        {
            if (!expected.TryGetValue(path, out var offset))
            {
                continue;
            }

            if (record.OffsetTimeOriginal == offset && record.OffsetTime == offset && record.OffsetTimeDigitized == offset)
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
    }

    private void RebuildScanPreview()
    {
        var files = _lastEnumeration?.Files ?? [];
        var batches = (files.Count + ExifToolService.ScanBatchSize - 1) / ExifToolService.ScanBatchSize;
        var note = files.Count == 0
            ? Loc.Instance["ScanNoteNoFiles"]
            : Loc.Format("ScanNoteFiles", files.Count, batches, ExifToolService.ScanBatchSize);
        ScanPreview = new CommandPreviewViewModel(ExifToolArgs.BuildScan(files), ExifToolPath, CopyAsync, note);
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

    private void LoadTree()
    {
        RootNodes.Clear();
        SelectedFolder = null;
        if (string.IsNullOrWhiteSpace(RootFolder) || !Directory.Exists(RootFolder))
        {
            return;
        }

        var root = new FolderNodeViewModel(RootFolder, null, _treeState);
        RootNodes.Add(root);
        root.IsExpanded = true;
    }

    private void OnTreeChanged()
    {
        foreach (var node in RootNodes)
        {
            node.RefreshZone();
        }

        OnPropertyChanged(nameof(SelectedFolderInfo));
        SaveSettings();
        Replan();
    }

    public void SaveSettings()
    {
        if (!_initialized)
        {
            return;
        }

        _settings.FolderZones = new Dictionary<string, string>(_treeState.FolderZones, PathUtil.Comparer);
        _settings.CheckedFolders = [.. _treeState.CheckedFolders.Order(PathUtil.Comparer)];
        _saveSettings();
    }

    // ---- Language change ------------------------------------------------------------------------

    /// <summary>Rebuilds every text that is made in code; XAML texts update through their bindings.</summary>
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
        foreach (var node in RootNodes)
        {
            node.RefreshTexts();
        }

        RebuildScanPreview();
        Replan();
    }

    // ---- Log ------------------------------------------------------------------------------------

    private void LogFromWorker(OutputKind kind, string line)
    {
        _log.AddFromWorker(kind, line);
    }

    private void Log(string line)
    {
        _log.Add(line);
    }
}
