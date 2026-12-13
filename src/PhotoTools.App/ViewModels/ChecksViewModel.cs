using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NodaTime;
using PhotoTools.App.Localization;
using PhotoTools.Core.Checks;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// Check: lists photos of the folder (optionally with subfolders) without capture date or time zone, with an offset other
/// than the rest of the folder, or with a time that does not fit between the neighbouring shots of the same camera.
/// Read-only; a row selects its file in the filmstrip, to fix it in the time zone or time shift tool.
/// </summary>
public sealed partial class ChecksViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly LogViewModel _log;
    private readonly Func<string> _currentFolder;
    private CancellationTokenSource? _cts;
    private bool _checked;

    public ChecksViewModel(AppSettings settings, LogViewModel log, Func<string> currentFolder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _log = log;
        _currentFolder = currentFolder;
        Loc.Instance.CultureChanged += OnCultureChanged;
        UpdateSummary();
    }

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "checks";

    public string TitleKey => "ToolChecks";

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
        _cts?.Cancel();
        Rows = [];
        _checked = false;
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

    [ObservableProperty]
    public partial bool IncludeSubfolders { get; set; }

    /// <summary>Minutes a shot may be out of order before it is reported.</summary>
    [ObservableProperty]
    public partial decimal ToleranceMinutes { get; set; } = 60;

    [ObservableProperty]
    public partial IReadOnlyList<IssueRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    public partial IssueRowViewModel? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial bool IsBusy { get; set; }

    public string CurrentFolder => _currentFolder();

    /// <summary>Asks the shell to select these files in the filmstrip (when they are in the current folder).</summary>
    public event EventHandler<IReadOnlyList<string>>? SelectFilesRequested;

    public void Dispose()
    {
        Loc.Instance.CultureChanged -= OnCultureChanged;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    partial void OnSelectedRowChanged(IssueRowViewModel? value)
    {
        if (value is not null)
        {
            SelectFilesRequested?.Invoke(this, [value.FullPath]);
        }
    }

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        Rows = [];
        _checked = false;
        UpdateSummary();
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        var folder = CurrentFolder;
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            return;
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsBusy = true;
        StatusText = Loc.Instance["ChkRunning"];
        try
        {
            var videos = MediaTypes.ParseExtensions(_settings.VideoExtensions);
            var recursive = IncludeSubfolders;
            var files = await Task.Run(() => recursive
                ? MediaFolder.ListTree(folder, MediaFilter.Photos, videos, skipCloudOnly: _settings.SkipCloudOnly, ct).Files
                : [.. MediaFolder.List(folder, MediaFilter.Photos, videos).Where(f => !_settings.SkipCloudOnly || !CloudFileDetector.IsOnlineOnly(f.FullPath)).Select(f => f.FullPath)], ct);
            var inputs = files.Count == 0 ? [] : await ConsistencyChecker.ReadAsync(new ExifToolRunner(_settings.ExifToolPath), files, _log.AddFromWorker, ct);
            var issues = ConsistencyChecker.Check(inputs, Duration.FromMinutes((long)Math.Max(1, ToleranceMinutes)));
            Rows = [.. issues.Select(i => new IssueRowViewModel(i, folder))];
            _checked = true;
            UpdateSummary();
            StatusText = string.Empty;
            _log.Add(Loc.Format("ChkLog", folder, files.Count, issues.Count));
        }
        catch (OperationCanceledException) { StatusText = Loc.Instance["LogCancelled"]; }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("LogExifToolNotFound", ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { StatusText = Loc.Format("LogError", ex.Message); }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanRun()
    {
        return !IsBusy;
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
    }

    /// <summary>Selects every listed file in the filmstrip (those of the current folder).</summary>
    [RelayCommand]
    private void SelectAll()
    {
        if (Rows.Count > 0)
        {
            SelectFilesRequested?.Invoke(this, [.. Rows.Select(r => r.FullPath).Distinct(PathUtil.Comparer)]);
        }
    }

    // ---- Internals ------------------------------------------------------------------------------

    private void UpdateSummary()
    {
        if (!_checked)
        {
            SummaryText = Loc.Instance["ChkNotRun"];
            return;
        }

        SummaryText = Rows.Count == 0
            ? Loc.Instance["ChkNone"]
            : Loc.Format(
                "ChkSummary",
                Rows.Count(r => r.Kind == IssueKind.NoDate),
                Rows.Count(r => r.Kind == IssueKind.NoOffset),
                Rows.Count(r => r.Kind == IssueKind.OtherOffset),
                Rows.Count(r => r.Kind == IssueKind.TimeOutOfSeries));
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

/// <summary>A finding in the grid.</summary>
public sealed partial class IssueRowViewModel : ObservableObject
{
    private readonly Issue _issue;

    public IssueRowViewModel(Issue issue, string folder)
    {
        ArgumentNullException.ThrowIfNull(issue);
        _issue = issue;
        File = folder.Length > 0 ? Path.GetRelativePath(folder, issue.FullPath) : issue.FullPath;
    }

    public IssueKind Kind => _issue.Kind;

    public string FullPath => _issue.FullPath;

    public string File { get; }

    public string Problem => Loc.Instance["ChkKind" + _issue.Kind];

    public string Detail => _issue.Kind switch
    {
        IssueKind.OtherOffset when _issue.Detail.Split('|') is [var own, var most] => Loc.Format("ChkDetailOffset", own, most),
        IssueKind.TimeOutOfSeries when long.TryParse(_issue.Detail, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) => Loc.Format("ChkDetailTime", FormatMinutes(minutes)),
        IssueKind.NoOffset => Loc.Instance["ChkDetailNoOffset"],
        _ => Loc.Instance["ChkDetailNoDate"],
    };

    public void Refresh()
    {
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(Detail));
    }

    public static string FormatMinutes(long minutes)
    {
        var span = TimeSpan.FromMinutes(minutes);
        return span.TotalDays >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0} d {1} h {2} min", (int)span.TotalDays, span.Hours, span.Minutes)
            : span.TotalHours >= 1
                ? string.Format(CultureInfo.InvariantCulture, "{0} h {1} min", (int)span.TotalHours, span.Minutes)
                : string.Format(CultureInfo.InvariantCulture, "{0} min", span.Minutes);
    }
}
