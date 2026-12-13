using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.Duplicates;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Media;
using PhotoTools.Core.Platform;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// Duplicate finder: byte-identical files, or files with the same capture time and camera, in the folder (optionally
/// with subfolders). In each group one file is kept (the plainest name, then the oldest); the others can be moved to the
/// recycle bin / trash after a confirmation. Identical files are checked for removal right away, same-time files are
/// not (they may be different edits on purpose).
/// </summary>
public sealed partial class DuplicatesViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly LogViewModel _log;
    private readonly Func<string> _currentFolder;
    private CancellationTokenSource? _cts;

    public DuplicatesViewModel(AppSettings settings, LogViewModel log, Func<string> currentFolder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(currentFolder);
        _settings = settings;
        _log = log;
        _currentFolder = currentFolder;
        SelectedMode = Modes[0];
        Loc.Instance.CultureChanged += OnCultureChanged;
        UpdateSummary();
    }

    /// <summary>Linux trash folder; tests point it into a temp folder.</summary>
    public string? TrashRoot { get; set; }

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "duplicates";

    public string TitleKey => "ToolDuplicates";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => false;

    public void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection)
    {
        OnPropertyChanged(nameof(CurrentFolder));
    }

    public void Deactivate()
    {
        _cts?.Cancel();
    }

    public void OnItemsChanged(IReadOnlyList<MediaItemViewModel> items)
    {
        // Another folder: the old results no longer apply.
        _cts?.Cancel();
        SetRows([]);
        _scanned = false;
        UpdateSummary();
        OnPropertyChanged(nameof(CurrentFolder));
    }

    public void OnSelectionChanged(IReadOnlyList<MediaItemViewModel> selection)
    {
    }

    public void OnSettingsChanged()
    {
    }

    public void RequestSave()
    {
    }

    // ---- State ----------------------------------------------------------------------------------

    public static IReadOnlyList<LocalizedOption<DuplicateMode>> Modes { get; } =
    [
        new(DuplicateMode.Content, "DupModeContent"),
        new(DuplicateMode.CaptureTime, "DupModeTime"),
    ];

    [ObservableProperty]
    public partial LocalizedOption<DuplicateMode> SelectedMode { get; set; }

    [ObservableProperty]
    public partial bool IncludeSubfolders { get; set; } = true;

    [ObservableProperty]
    public partial IReadOnlyList<DuplicateRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    public partial DuplicateRowViewModel? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(RequestDeleteCommand), nameof(ConfirmDeleteCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsConfirming { get; set; }

    [ObservableProperty]
    public partial string ConfirmText { get; set; } = string.Empty;

    public string CurrentFolder => _currentFolder();

    public IReadOnlyList<DuplicateRowViewModel> Checked => [.. Rows.Where(r => r.IsChecked)];

    /// <summary>Asks the shell to select these files in the filmstrip (when they are in the current folder).</summary>
    public event EventHandler<IReadOnlyList<string>>? SelectFilesRequested;

    private bool _scanned;

    public void Dispose()
    {
        Loc.Instance.CultureChanged -= OnCultureChanged;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    partial void OnSelectedModeChanged(LocalizedOption<DuplicateMode> value)
    {
        SetRows([]);
        _scanned = false;
        UpdateSummary();
    }

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        SetRows([]);
        _scanned = false;
        UpdateSummary();
    }

    partial void OnSelectedRowChanged(DuplicateRowViewModel? value)
    {
        if (value is not null)
        {
            SelectFilesRequested?.Invoke(this, [value.FullPath]);
        }
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task ScanAsync()
    {
        var folder = CurrentFolder;
        IsConfirming = false;
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            return;
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var mode = SelectedMode.Value;
        var recursive = IncludeSubfolders;
        IsBusy = true;
        StatusText = Loc.Instance["DupScanning"];
        try
        {
            var videos = MediaTypes.ParseExtensions(_settings.VideoExtensions);
            var files = await Task.Run(() => recursive
                ? MediaFolder.ListTree(folder, MediaFilter.All, videos, skipCloudOnly: true, ct).Files
                : [.. MediaFolder.List(folder, MediaFilter.All, videos).Where(f => !CloudFileDetector.IsOnlineOnly(f.FullPath)).Select(f => f.FullPath)], ct);
            IReadOnlyList<DuplicateGroup> groups = mode == DuplicateMode.Content
                ? await Task.Run(() => DuplicateFinder.ByContentAsync(files, cancellationToken: ct), ct)
                : DuplicateFinder.ByCaptureTime(await DuplicateFinder.ReadCaptureAsync(new ExifToolRunner(_settings.ExifToolPath), files, ct));
            SetRows(BuildRows(groups, folder, checkCopies: mode == DuplicateMode.Content));
            _scanned = true;
            UpdateSummary();
            StatusText = string.Empty;
            _log.Add(Loc.Format("DupLogScanned", folder, files.Count, groups.Count));
        }
        catch (OperationCanceledException) { StatusText = Loc.Instance["LogCancelled"]; }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("LogExifToolNotFound", ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { StatusText = Loc.Format("LogError", ex.Message); }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelScan()
    {
        _cts?.Cancel();
    }

    /// <summary>Checks every file except the one to keep in each group.</summary>
    [RelayCommand]
    private void CheckCopies()
    {
        foreach (var row in Rows)
        {
            row.IsChecked = !row.IsKeep;
        }
    }

    [RelayCommand]
    private void CheckNone()
    {
        foreach (var row in Rows)
        {
            row.IsChecked = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void RequestDelete()
    {
        var rows = Checked;
        if (rows.Count == 0)
        {
            StatusText = Loc.Instance["DupNothingChecked"];
            return;
        }

        // Never remove every file of a group: one copy always stays.
        var whole = rows.GroupBy(r => r.Group).Count(g => g.Count() == Rows.Count(r => r.Group == g.Key));
        if (whole > 0)
        {
            StatusText = Loc.Format("DupWholeGroup", whole);
            return;
        }

        ConfirmText = Loc.Format("DupConfirmDelete", rows.Count, BackupsViewModel.FormatSize(rows.Sum(r => r.Size)));
        IsConfirming = true;
    }

    private bool CanAct()
    {
        return !IsBusy;
    }

    [RelayCommand]
    private void CancelDelete()
    {
        IsConfirming = false;
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task ConfirmDeleteAsync()
    {
        IsConfirming = false;
        var rows = Checked;
        IsBusy = true;
        var moved = new List<DuplicateRowViewModel>();
        try
        {
            await Task.Run(() =>
            {
                foreach (var row in rows)
                {
                    try
                    {
                        Trash.MoveToTrash(row.FullPath, TrashRoot);
                        moved.Add(row);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _log.AddFromWorker(OutputKind.StandardError, Loc.Format("LogError", $"{row.FullPath}: {ex.Message}"));
                    }
                }
            });
        }
        finally
        {
            IsBusy = false;
        }

        // Drop the moved files, and groups left with a single file.
        var left = Rows.Except(moved).ToList();
        SetRows([.. left.Where(r => left.Count(o => o.Group == r.Group) > 1)]);
        UpdateSummary();
        StatusText = Loc.Format("DupDeleted", moved.Count, rows.Count);
        _log.Add(StatusText);
    }

    // ---- Internals ------------------------------------------------------------------------------

    private static List<DuplicateRowViewModel> BuildRows(IReadOnlyList<DuplicateGroup> groups, string folder, bool checkCopies)
    {
        var rows = new List<DuplicateRowViewModel>();
        for (var i = 0; i < groups.Count; i++)
        {
            var keep = groups[i].Keep;
            foreach (var file in groups[i].Files)
            {
                var isKeep = file == keep;
                rows.Add(new DuplicateRowViewModel(i + 1, file, folder, isKeep) { IsChecked = checkCopies && !isKeep });
            }
        }

        return rows;
    }

    private void SetRows(IReadOnlyList<DuplicateRowViewModel> rows)
    {
        foreach (var row in Rows)
        {
            row.PropertyChanged -= OnRowChanged;
        }

        Rows = rows;
        foreach (var row in Rows)
        {
            row.PropertyChanged += OnRowChanged;
        }
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var rows = Checked;
        var groups = Rows.Select(r => r.Group).Distinct().Count();
        SummaryText = !_scanned
            ? Loc.Instance["DupNotScanned"]
            : Rows.Count == 0
                ? Loc.Instance["DupNone"]
                : Loc.Format("DupSummary", groups, Rows.Count, rows.Count, BackupsViewModel.FormatSize(rows.Sum(r => r.Size)));
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        foreach (var row in Rows)
        {
            row.Refresh();
        }

        UpdateSummary();
    }
}

/// <summary>A file of a duplicate group in the grid.</summary>
public sealed partial class DuplicateRowViewModel : ObservableObject
{
    public DuplicateRowViewModel(int group, DuplicateFile file, string folder, bool isKeep)
    {
        ArgumentNullException.ThrowIfNull(file);
        Group = group;
        FullPath = file.FullPath;
        Size = file.Size;
        IsKeep = isKeep;
        File = folder.Length > 0 ? Path.GetRelativePath(folder, file.FullPath) : file.FullPath;
        SizeText = BackupsViewModel.FormatSize(file.Size);
        Date = file.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    public int Group { get; }

    public string FullPath { get; }

    public long Size { get; }

    public bool IsKeep { get; }

    public string File { get; }

    public string SizeText { get; }

    public string Date { get; }

    public string KeepText => IsKeep ? Loc.Instance["DupKeep"] : string.Empty;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    public void Refresh()
    {
        OnPropertyChanged(nameof(KeepText));
    }
}
