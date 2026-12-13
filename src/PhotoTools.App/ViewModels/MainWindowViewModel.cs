using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Services;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Model;
using PhotoTools.Core.Planning;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private const int MaxLogLines = 10_000;

    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly TreeState _treeState;
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private bool _syncingZoneSelection;
    private readonly bool _initialized;

    // The last scan, kept so zone/option changes re-plan instantly without re-reading files.
    private string _scanRoot = string.Empty;
    private ScanResult? _lastScan;
    private EnumeratedFiles? _lastEnumeration;

    public MainWindowViewModel()
        : this(new SettingsStore())
    {
    }

    public MainWindowViewModel(SettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _settings = store.Load();
        _treeState = new TreeState(_settings.FolderZones, _settings.CheckedFolders);
        _treeState.Changed += (_, _) => OnTreeChanged();

        ExifToolPath = _settings.ExifToolPath;
        RootFolder = _settings.RootFolder;
        Extensions = _settings.Extensions;
        DefaultZoneId = _settings.DefaultZoneId;
        AmbiguousPolicy = _settings.AmbiguousPolicy;
        KeepBackups = _settings.KeepBackups;
        PreserveModificationTime = _settings.PreserveModificationTime;
        SkipCloudOnly = _settings.SkipCloudOnly;
        FilteredZones = AllZones;

        Gps = new GpsViewModel(_settings, SaveSettings, Log);
        SelectedToolIndex = _settings.SelectedTool;

        LoadTree();
        RebuildScanPreview();
        _initialized = true;
        Log($"Settings: {_store.FilePath}");
        Log($"Time zone database: {OffsetCalculator.TzdbVersion} (bundled with NodaTime)");
    }

    public static IReadOnlyList<string> AllZones => OffsetCalculator.AllZoneIds;

    // ---- Tools ----------------------------------------------------------------------------------

    /// <summary>The GPS tool (map tagging).</summary>
    public GpsViewModel Gps { get; }

    /// <summary>0 = time zone tool, 1 = GPS tool.</summary>
    [ObservableProperty]
    public partial int SelectedToolIndex { get; set; }

    public bool IsGpsTool => SelectedToolIndex == 1;

    partial void OnSelectedToolIndexChanged(int value)
    {
        _settings.SelectedTool = value;
        SaveSettings();
    }

    /// <summary>Ctrl+S: saves the GPS tool's unsaved positions (asks for confirmation first).</summary>
    [RelayCommand]
    private void SaveShortcut()
    {
        if (IsGpsTool && Gps.RequestSaveCommand.CanExecute(null))
        {
            Gps.RequestSaveCommand.Execute(null);
        }
    }

    public static IReadOnlyList<AmbiguousTimePolicy> AmbiguousPolicies { get; } = Enum.GetValues<AmbiguousTimePolicy>();

    public static bool IsWindows => OperatingSystem.IsWindows();

    // ---- Top bar --------------------------------------------------------------------------------

    [ObservableProperty]
    public partial string ExifToolPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExifToolStatus { get; set; } = "checking…";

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
    public partial bool KeepBackups { get; set; }

    [ObservableProperty]
    public partial bool PreserveModificationTime { get; set; }

    [ObservableProperty]
    public partial bool SkipCloudOnly { get; set; }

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
                return "Click a folder name to set its time zone.";
            }

            var resolution = CurrentResolver().ResolveForFolder(folder.Path);
            var source = resolution.Source == ZoneSource.Default
                ? "default zone"
                : PathUtil.Comparer.Equals(resolution.SourceFolder, folder.Path) ? "set on this folder" : $"inherited from {resolution.SourceFolder}";
            return $"{folder.Path}{Environment.NewLine}Effective zone: {resolution.ZoneId} ({source})";
        }
    }

    // ---- Results --------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyButtonText), nameof(SummaryText), nameof(ShortSummary))]
    [NotifyCanExecuteChangedFor(nameof(RequestApplyCommand))]
    public partial OffsetPlan Plan { get; set; } = OffsetPlan.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<FileRowViewModel> VisibleRows { get; set; } = [];

    [ObservableProperty]
    public partial bool HideSkipped { get; set; }

    public ObservableCollection<CommandPreviewViewModel> WritePreviews { get; } = [];

    [ObservableProperty]
    public partial CommandPreviewViewModel? ScanPreview { get; set; }

    public ObservableCollection<string> LogLines { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(RequestApplyCommand), nameof(ConfirmApplyCommand), nameof(CancelCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConfirmingApply { get; set; }

    [ObservableProperty]
    public partial string VerificationText { get; set; } = string.Empty;

    public string ApplyButtonText => $"Apply to {Plan.FilesToWrite} files in {Plan.Groups.Count} commands";

    public string ConfirmText =>
        $"Write OffsetTimeOriginal/OffsetTime/OffsetTimeDigitized to {Plan.FilesToWrite} files with {Plan.Groups.Count} exiftool call(s)? "
        + (KeepBackups ? "Backups (*_original) will be kept." : "NO backups will be kept (-overwrite_original).");

    public string ShortSummary => Plan.Summary.Total == 0
        ? string.Empty
        : $"· {Plan.Summary.WillWrite} to write · {Plan.Summary.Skipped} skipped";

    public string SummaryText
    {
        get
        {
            var s = Plan.Summary;
            var lines = new List<string>
            {
                $"Files found: {s.Total}",
                $"To write: {s.WillWrite} (in {Plan.Groups.Count} offset groups)",
                $"Already have offset: {s.HasOffset}",
                $"No date: {s.NoDate}",
                $"Ambiguous (DST end): {s.Ambiguous}",
                $"Nonexistent (DST gap): {s.Nonexistent}",
            };
            if (IsWindows || s.CloudOnly > 0)
            {
                lines.Add($"OneDrive online-only: {s.CloudOnly}");
            }

            lines.Add($"Read errors: {s.ReadError}");
            if (s.UnknownZone > 0)
            {
                lines.Add($"Unknown zone: {s.UnknownZone}");
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    public void Dispose()
    {
        Gps.Dispose();
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public void AttachUi(IUiServices ui)
    {
        _ui = ui;
        Gps.AttachUi(ui);
        _ = RefreshExifToolStatusAsync();
    }

    // ---- Property change hooks ------------------------------------------------------------------

    partial void OnExifToolPathChanged(string value)
    {
        _settings.ExifToolPath = value;
        SaveSettings();
        RebuildScanPreview();
        RebuildWritePreviews();
        _ = RefreshExifToolStatusAsync();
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
            DefaultZoneError = "Unknown IANA zone";
            return;
        }

        DefaultZoneError = string.Empty;
        _settings.DefaultZoneId = value;
        SaveSettings();
        Replan();
        OnPropertyChanged(nameof(SelectedFolderInfo));
    }

    partial void OnAmbiguousPolicyChanged(AmbiguousTimePolicy value)
    {
        _settings.AmbiguousPolicy = value;
        SaveSettings();
        Replan();
    }

    partial void OnKeepBackupsChanged(bool value)
    {
        _settings.KeepBackups = value;
        SaveSettings();
        RebuildWritePreviews();
        OnPropertyChanged(nameof(ConfirmText));
    }

    partial void OnPreserveModificationTimeChanged(bool value)
    {
        _settings.PreserveModificationTime = value;
        SaveSettings();
        RebuildWritePreviews();
    }

    partial void OnSkipCloudOnlyChanged(bool value)
    {
        _settings.SkipCloudOnly = value;
        SaveSettings();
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
            Log($"Zone of {folder.Path} set to {value}");
        }
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand]
    private async Task BrowseExifToolAsync()
    {
        if (_ui is not null && await _ui.PickFileAsync("Select exiftool executable") is { } path)
        {
            ExifToolPath = path;
        }
    }

    [RelayCommand]
    private async Task BrowseRootAsync()
    {
        if (_ui is not null && await _ui.PickFolderAsync("Select root folder") is { } path)
        {
            RootFolder = path;
        }
    }

    /// <summary>Called by the view when a folder is dropped on the window.</summary>
    public void DropFolder(string path)
    {
        if (IsGpsTool)
        {
            Gps.DropFolder(Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path);
            return;
        }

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
            Log($"Zone of {folder.Path} reset to inherited");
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
            Log($"Applying: {plan.FilesToWrite} files in {plan.Groups.Count} exiftool call(s)");
            var progress = new Progress<int>(done => ProgressText = $"Writing… {done}/{plan.FilesToWrite}");
            var results = await service.WriteAsync(plan, options, LogFromWorker, progress, ct);
            foreach (var result in results)
            {
                Log($"{result.Offset}: exit code {result.ExitCode} ({result.FileCount} files)");
            }

            Log("Re-scanning to verify…");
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

    [RelayCommand]
    private void ClearLog()
    {
        LogLines.Clear();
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
        catch (OperationCanceledException) { Log("Cancelled."); }
        catch (ExifToolNotFoundException ex) { Log($"ERROR: {ex.Message}. Set the exiftool path at the top."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Log($"ERROR: {ex.Message}"); }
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
            Log("Nothing to scan: check at least one folder in the tree.");
            return;
        }

        var filter = new ExtensionFilter(Extensions);
        var skipCloud = SkipCloudOnly;
        ProgressText = "Listing files…";
        var enumeration = await Task.Run(() => FileEnumerator.Enumerate(checkedFolders, filter, skipCloud, ct), ct);
        var cloudNote = enumeration.CloudOnly.Count > 0 ? $", {enumeration.CloudOnly.Count} online-only skipped" : string.Empty;
        Log($"Found {enumeration.Files.Count} file(s) to scan{cloudNote}");
        foreach (var bad in enumeration.Unsupported)
        {
            Log($"Skipped (line break in file name): {bad}");
        }

        var service = new ExifToolService(new ExifToolRunner(ExifToolPath));
        var progress = new Progress<int>(done => ProgressText = $"Scanning… {done}/{enumeration.Files.Count}");
        var scan = await service.ScanAsync(enumeration.Files, LogFromWorker, progress, ct);

        _scanRoot = root;
        _lastScan = scan;
        _lastEnumeration = enumeration;
        RebuildScanPreview();
        await ReplanAsync();
        Log($"Scan complete: {Plan.FilesToWrite} to write, {Plan.Summary.Skipped} skipped.");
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
            return "Verification not possible.";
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
            Log($"NOT VERIFIED: {path}");
        }

        return mismatches.Count == 0 && ok == expected.Count
            ? $"Verified: all {ok} written files now have the expected offsets."
            : $"Verification: {ok} of {expected.Count} files have the expected offsets; {expected.Count - ok} do not (see log).";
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
            ? "files from the checked folders (run a scan)"
            : $"{files.Count} file(s) in {batches} call(s) of up to {ExifToolService.ScanBatchSize}";
        ScanPreview = new CommandPreviewViewModel(ExifToolArgs.BuildScan(files), ExifToolPath, CopyAsync, note);
    }

    private Task CopyAsync(string text)
    {
        if (_ui is null)
        {
            return Task.CompletedTask;
        }

        Log($"Copied argfile to clipboard ({text.Length} characters).");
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

    private async Task RefreshExifToolStatusAsync()
    {
        var path = ExifToolPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            ExifToolStatus = "not set";
            return;
        }

        var version = await new ExifToolRunner(path).TryGetVersionAsync();
        if (path == ExifToolPath)
        {
            ExifToolStatus = version is null ? "not found" : $"version {version}";
        }
    }

    public void SaveSettings()
    {
        if (!_initialized)
        {
            return;
        }

        _settings.FolderZones = new Dictionary<string, string>(_treeState.FolderZones, PathUtil.Comparer);
        _settings.CheckedFolders = [.. _treeState.CheckedFolders.Order(PathUtil.Comparer)];
        try
        {
            _store.Save(_settings);
        }
        catch (IOException ex) { Log($"Could not save settings: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Log($"Could not save settings: {ex.Message}"); }
    }

    // ---- Log ------------------------------------------------------------------------------------

    private void LogFromWorker(OutputKind kind, string line)
    {
        var text = kind == OutputKind.StandardError ? $"[stderr] {line}" : line;
        Dispatcher.UIThread.Post(() => Log(text));
    }

    private void Log(string line)
    {
        LogLines.Add($"{DateTime.Now:HH:mm:ss}  {line}");
        while (LogLines.Count > MaxLogLines)
        {
            LogLines.RemoveAt(0);
        }
    }
}
