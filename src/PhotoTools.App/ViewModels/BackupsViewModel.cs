using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.Backups;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Platform;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// Backup cleanup: lists ExifTool's _original backups of the folder (optionally with subfolders). Checked backups can be
/// moved to the recycle bin / trash once the changes are fine, or restored (undo: the file gets its backup back).
/// Both ask for confirmation first.
/// </summary>
public sealed partial class BackupsViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly LogViewModel _log;
    private readonly Func<string> _currentFolder;
    private bool _active;

    public BackupsViewModel(AppSettings settings, LogViewModel log, Func<string> currentFolder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(currentFolder);
        _settings = settings;
        _log = log;
        _currentFolder = currentFolder;
        Loc.Instance.CultureChanged += OnCultureChanged;
    }

    /// <summary>Linux trash folder; tests point it into a temp folder.</summary>
    public string? TrashRoot { get; set; }

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "backups";

    public string TitleKey => "ToolBackups";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => false;

    public void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection)
    {
        _active = true;
        Scan();
    }

    public void Deactivate()
    {
        _active = false;
    }

    public void OnItemsChanged(IReadOnlyList<MediaItemViewModel> items)
    {
        if (_active)
        {
            Scan();
        }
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

    [ObservableProperty]
    public partial bool IncludeSubfolders { get; set; } = true;

    [ObservableProperty]
    public partial IReadOnlyList<BackupRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestDeleteCommand), nameof(RequestRestoreCommand), nameof(ConfirmCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Null: nothing to confirm; true: delete; false: restore.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    public partial bool? PendingDelete { get; set; }

    public bool IsConfirming => PendingDelete is not null;

    [ObservableProperty]
    public partial string ConfirmText { get; set; } = string.Empty;

    public string CurrentFolder => _currentFolder();

    public IReadOnlyList<BackupRowViewModel> Checked => [.. Rows.Where(r => r.IsChecked)];

    public void Dispose()
    {
        Loc.Instance.CultureChanged -= OnCultureChanged;
    }

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        Scan();
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand]
    private void Scan()
    {
        PendingDelete = null;
        var folder = CurrentFolder;
        var found = folder.Length == 0 ? [] : BackupFinder.Find(folder, IncludeSubfolders);
        foreach (var row in Rows)
        {
            row.PropertyChanged -= OnRowChanged;
        }

        Rows = [.. found.Select(b => new BackupRowViewModel(b, folder))];
        foreach (var row in Rows)
        {
            row.PropertyChanged += OnRowChanged;
        }

        UpdateSummary();
    }

    [RelayCommand]
    private void CheckAll()
    {
        foreach (var row in Rows)
        {
            row.IsChecked = true;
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
        ConfirmText = Loc.Format("BakConfirmDelete", rows.Count, FormatSize(rows.Sum(r => r.Backup.Size)));
        PendingDelete = true;
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void RequestRestore()
    {
        var rows = Checked.Where(r => r.Backup.OriginalExists).ToList();
        ConfirmText = Loc.Format("BakConfirmRestore", rows.Count);
        PendingDelete = false;
    }

    private bool CanAct()
    {
        return !IsBusy;
    }

    [RelayCommand]
    private void CancelConfirm()
    {
        PendingDelete = null;
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task ConfirmAsync()
    {
        var delete = PendingDelete;
        PendingDelete = null;
        var rows = Checked;
        IsBusy = true;
        try
        {
            if (delete == true)
            {
                var moved = 0;
                await Task.Run(() =>
                {
                    foreach (var row in rows)
                    {
                        try
                        {
                            Trash.MoveToTrash(row.Backup.BackupPath, TrashRoot);
                            moved++;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            _log.AddFromWorker(OutputKind.StandardError, Loc.Format("LogError", $"{row.Backup.BackupPath}: {ex.Message}"));
                        }
                    }
                });
                StatusText = Loc.Format("BakDeleted", moved, rows.Count);
            }
            else if (delete == false)
            {
                var originals = rows.Where(r => r.Backup.OriginalExists).Select(r => r.Backup.OriginalPath).ToList();
                var result = await new ExifToolRunner(_settings.ExifToolPath).RunAsync(BackupFinder.BuildRestore(originals), _log.AddFromWorker, echoStdout: true);
                StatusText = Loc.Format("BakRestored", originals.Count, result.ExitCode);
            }

            _log.Add(StatusText);
        }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("LogExifToolNotFound", ex.Message); }
        catch (InvalidOperationException ex) { StatusText = Loc.Format("LogError", ex.Message); }
        finally
        {
            IsBusy = false;
        }

        var status = StatusText;
        Scan();
        StatusText = status;
    }

    // ---- Internals ------------------------------------------------------------------------------

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var rows = Checked;
        SummaryText = Rows.Count == 0
            ? Loc.Instance["BakNone"]
            : Loc.Format("BakSummary", Rows.Count, FormatSize(Rows.Sum(r => r.Backup.Size)), rows.Count, FormatSize(rows.Sum(r => r.Backup.Size)), Rows.Count(r => !r.Backup.OriginalExists));
        StatusText = string.Empty;
    }

    public static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : value.ToString("0.#", CultureInfo.CurrentCulture) + " " + units[unit];
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        Scan();
    }
}

/// <summary>A backup in the grid.</summary>
public sealed partial class BackupRowViewModel : ObservableObject
{
    public BackupRowViewModel(BackupFile backup, string folder)
    {
        ArgumentNullException.ThrowIfNull(backup);
        Backup = backup;
        File = folder.Length > 0 ? Path.GetRelativePath(folder, backup.BackupPath) : backup.BackupPath;
        Size = BackupsViewModel.FormatSize(backup.Size);
        Date = backup.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        Original = backup.OriginalExists ? Loc.Instance["BakOriginalExists"] : Loc.Instance["BakOriginalMissing"];
    }

    public BackupFile Backup { get; }

    public string File { get; }

    public string Size { get; }

    public string Date { get; }

    public string Original { get; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = true;
}
