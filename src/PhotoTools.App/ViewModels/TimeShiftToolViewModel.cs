using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NodaTime;
using NodaTime.Text;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;
using PhotoTools.Core.Settings;
using PhotoTools.Core.TimeShift;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The time shift tool: moves the capture time of photos (selected items, else all photos of the folder) by a fixed
/// amount, or by the difference between a reference photo's time and its correct time (Lightroom's "Edit Capture Time").
/// DateTimeOriginal, CreateDate and ModifyDate move together; raw files through their XMP sidecar. Nothing is written
/// before Apply and its confirmation.
/// </summary>
public sealed partial class TimeShiftToolViewModel : ObservableObject, ITool
{
    private static readonly LocalDateTimePattern[] InputPatterns =
    [
        LocalDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd HH':'mm':'ss"),
        LocalDateTimePattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd HH':'mm"),
        LocalDateTimePattern.CreateWithInvariantCulture("uuuu':'MM':'dd HH':'mm':'ss"),
        LocalDateTimePattern.CreateWithInvariantCulture("d'.'M'.'uuuu H':'mm':'ss"),
        LocalDateTimePattern.CreateWithInvariantCulture("d'.'M'.'uuuu H':'mm"),
    ];

    private readonly AppSettings _settings;
    private readonly LogViewModel _log;
    private readonly Func<string> _currentFolder;
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private bool _active;
    private IReadOnlyList<MediaItemViewModel> _items = [];
    private IReadOnlyList<MediaItemViewModel> _selection = [];
    private IReadOnlyList<TimeShiftReading> _readings = [];
    private IReadOnlyList<string> _lastFiles = [];
    private string _readFolder = string.Empty;

    public TimeShiftToolViewModel(AppSettings settings, LogViewModel log, Func<string> currentFolder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(currentFolder);
        _settings = settings;
        _log = log;
        _currentFolder = currentFolder;
        SelectedDirection = Directions[0];
        RebuildReadPreview();
        Loc.Instance.CultureChanged += OnCultureChanged;
    }

    public static IReadOnlyList<LocalizedOption<int>> Directions { get; } =
    [
        new(1, "ShiftLater"),
        new(-1, "ShiftEarlier"),
    ];

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "timeshift";

    public string TitleKey => "ToolTimeShift";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => Plan.WriteFiles.Count > 0;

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
        ReadCommand.NotifyCanExecuteChanged();
        UseSelectedAsReferenceCommand.NotifyCanExecuteChanged();
    }

    public void OnSettingsChanged()
    {
        RebuildReadPreview();
        RebuildWritePreviews();
        OnPropertyChanged(nameof(ConfirmText));
    }

    public void RequestSave()
    {
        if (RequestApplyCommand.CanExecute(null))
        {
            RequestApplyCommand.Execute(null);
        }
    }

    // ---- Shift ----------------------------------------------------------------------------------

    /// <summary>True: shift by the reference photo; false: fixed amount.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFixedMode))]
    public partial bool IsReferenceMode { get; set; }

    public bool IsFixedMode
    {
        get => !IsReferenceMode;
        set => IsReferenceMode = !value;
    }

    [ObservableProperty]
    public partial LocalizedOption<int>? SelectedDirection { get; set; }

    [ObservableProperty]
    public partial decimal? Days { get; set; } = 0;

    [ObservableProperty]
    public partial decimal? Hours { get; set; } = 0;

    [ObservableProperty]
    public partial decimal? Minutes { get; set; } = 0;

    [ObservableProperty]
    public partial decimal? Seconds { get; set; } = 0;

    /// <summary>The reference photo (a file of the selected item).</summary>
    [ObservableProperty]
    public partial string ReferencePath { get; set; } = string.Empty;

    /// <summary>The reference photo's capture time as it is stored now.</summary>
    [ObservableProperty]
    public partial ExifDate? ReferenceTime { get; set; }

    /// <summary>The time the reference photo should have, typed by the user.</summary>
    [ObservableProperty]
    public partial string CorrectTimeText { get; set; } = string.Empty;

    public string ReferenceInfo => ReferencePath.Length == 0
        ? Loc.Instance["ShiftReferenceHint"]
        : ReferenceTime is { } time
            ? Loc.Format("ShiftReferenceInfo", Path.GetFileName(ReferencePath), time.Display)
            : Loc.Format("ShiftReferenceNoDate", Path.GetFileName(ReferencePath));

    public string CorrectTimeError => IsReferenceMode && ReferenceTime is not null && CorrectTimeText.Length > 0 && ParseInput(CorrectTimeText) is null
        ? Loc.Instance["ShiftErrorTime"]
        : string.Empty;

    /// <summary>The shift in seconds (positive: later).</summary>
    public long ShiftSeconds
    {
        get
        {
            if (IsReferenceMode)
            {
                return ReferenceTime is { } current && ParseInput(CorrectTimeText) is { } correct
                    ? (long)(correct - current.Local).ToDuration().TotalSeconds
                    : 0;
            }

            var total = (((Days ?? 0) * 24 + (Hours ?? 0)) * 60 + (Minutes ?? 0)) * 60 + (Seconds ?? 0);
            return (long)total * (SelectedDirection?.Value ?? 1);
        }
    }

    /// <summary>"+1 d 02:30:00", "−00:00:45".</summary>
    public string ShiftText => FormatShift(ShiftSeconds);

    public static string FormatShift(long seconds)
    {
        var sign = seconds < 0 ? "−" : "+";
        var span = TimeSpan.FromSeconds(Math.Abs(seconds));
        var time = span.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        return span.Days > 0 ? $"{sign}{span.Days} d {time}" : $"{sign}{time}";
    }

    public static LocalDateTime? ParseInput(string text)
    {
        foreach (var pattern in InputPatterns)
        {
            if (pattern.Parse(text.Trim()) is { Success: true } result)
            {
                return result.Value;
            }
        }

        return null;
    }

    // ---- Scope ----------------------------------------------------------------------------------

    public string CurrentFolder => _currentFolder();

    public bool HasFolder => CurrentFolder.Length > 0;

    public string ScopeText
    {
        get
        {
            if (!HasFolder)
            {
                return Loc.Instance["TzScopeNoFolder"];
            }

            return _selection.Count > 0
                ? Loc.Format("ShiftScopeSelection", PhotoItems(_selection).Count())
                : Loc.Format("ShiftScopeFolder", PhotoItems(_items).Count());
        }
    }

    // ---- Results --------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApplyButtonText), nameof(SummaryText), nameof(HasUnsavedChanges))]
    [NotifyCanExecuteChangedFor(nameof(RequestApplyCommand), nameof(ConfirmApplyCommand))]
    public partial TimeShiftPlan Plan { get; set; } = TimeShiftPlan.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowCountText))]
    public partial IReadOnlyList<TimeShiftRowViewModel> Rows { get; set; } = [];

    public string RowCountText => Loc.Format("RowCount", Rows.Count);

    public ObservableCollection<CommandPreviewViewModel> WritePreviews { get; } = [];

    [ObservableProperty]
    public partial CommandPreviewViewModel? ReadPreview { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand), nameof(RequestApplyCommand), nameof(ConfirmApplyCommand), nameof(CancelCommand), nameof(UseSelectedAsReferenceCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConfirmingApply { get; set; }

    [ObservableProperty]
    public partial string VerificationText { get; set; } = string.Empty;

    public string ApplyButtonText => Loc.Format("ShiftApplyButton", Plan.WriteFiles.Count);

    public string ConfirmText =>
        Loc.Format("ShiftConfirm", Plan.WriteFiles.Count, FormatShift(Plan.ShiftSeconds))
        + " " + (_settings.KeepBackups ? Loc.Instance["ConfirmBackupsKept"] : Loc.Instance["ConfirmNoBackups"]);

    public string SummaryText => Plan.Files.Count == 0
        ? string.Empty
        : string.Join(Environment.NewLine,
            Loc.Format("SummaryFound", Plan.Files.Count),
            Loc.Format("ShiftSummaryWrite", Plan.Count(ShiftStatus.WillWrite)),
            Loc.Format("SummaryNoDate", Plan.Count(ShiftStatus.NoDate)),
            Loc.Format("SummaryReadErrors", Plan.Count(ShiftStatus.ReadError)));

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

    // ---- Property hooks -------------------------------------------------------------------------

    partial void OnIsReferenceModeChanged(bool value)
    {
        ShiftChanged();
    }

    partial void OnSelectedDirectionChanged(LocalizedOption<int>? value)
    {
        ShiftChanged();
    }

    partial void OnDaysChanged(decimal? value)
    {
        ShiftChanged();
    }

    partial void OnHoursChanged(decimal? value)
    {
        ShiftChanged();
    }

    partial void OnMinutesChanged(decimal? value)
    {
        ShiftChanged();
    }

    partial void OnSecondsChanged(decimal? value)
    {
        ShiftChanged();
    }

    partial void OnReferenceTimeChanged(ExifDate? value)
    {
        OnPropertyChanged(nameof(ReferenceInfo));
        ShiftChanged();
    }

    partial void OnReferencePathChanged(string value)
    {
        OnPropertyChanged(nameof(ReferenceInfo));
    }

    partial void OnCorrectTimeTextChanged(string value)
    {
        ShiftChanged();
    }

    private void ShiftChanged()
    {
        IsConfirmingApply = false;
        OnPropertyChanged(nameof(ShiftSeconds));
        OnPropertyChanged(nameof(ShiftText));
        OnPropertyChanged(nameof(CorrectTimeError));
        Replan();
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task ReadAsync()
    {
        IsConfirmingApply = false;
        VerificationText = string.Empty;
        await RunBusyAsync(ct => ReadCoreAsync(CollectFiles(), ct));
    }

    private bool CanRead()
    {
        return !IsBusy && HasFolder;
    }

    /// <summary>Takes the one selected photo as reference and reads its current capture time.</summary>
    [RelayCommand(CanExecute = nameof(CanUseReference))]
    private async Task UseSelectedAsReferenceAsync()
    {
        var path = PhotoFiles(_selection).First();
        await RunBusyAsync(async ct =>
        {
            var service = new TimeShiftService(new ExifToolRunner(_settings.ExifToolPath));
            var reading = (await service.ReadAsync([path], _log.AddFromWorker, cancellationToken: ct))[0];
            var file = TimeShiftPlan.Create([reading], 0).Files[0];
            ReferencePath = path;
            ReferenceTime = file.Capture;
            CorrectTimeText = file.Capture?.Display ?? string.Empty;
            IsReferenceMode = true;
            Log(Loc.Format("ShiftLogReference", path, file.Capture?.Display ?? "–"));
        });
    }

    private bool CanUseReference()
    {
        return !IsBusy && _selection.Count == 1 && PhotoFiles(_selection).Any();
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void RequestApply()
    {
        OnPropertyChanged(nameof(ConfirmText));
        IsConfirmingApply = true;
    }

    private bool CanApply()
    {
        return !IsBusy && Plan.WriteFiles.Count > 0;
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
        var files = _lastFiles;
        var options = new WriteOptions(_settings.PreserveModificationTime, OverwriteOriginal: !_settings.KeepBackups);
        await RunBusyAsync(async ct =>
        {
            var service = new TimeShiftService(new ExifToolRunner(_settings.ExifToolPath));
            Log(Loc.Format("ShiftLogApplying", plan.WriteFiles.Count, FormatShift(plan.ShiftSeconds)));
            ProgressText = Loc.Format("ProgressWriting", 0, plan.WriteFiles.Count);
            var result = await service.WriteAsync(plan, options, _log.AddFromWorker, ct);
            Log(Loc.Format("LogExitCode", Loc.Instance["ToolTimeShift"], result?.ExitCode ?? 0, plan.WriteFiles.Count));

            // The shift is done: back to zero, so a second Apply cannot shift the same photos again.
            var expected = plan.WriteFiles.ToDictionary(f => f.FullPath, f => f.NewCapture!.Value.Local, PathUtil.Comparer);
            ResetShift();
            Log(Loc.Instance["LogRescanning"]);
            await ReadCoreAsync(files, ct);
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

    private IReadOnlyList<string> CollectFiles()
    {
        return [.. PhotoFiles(_selection.Count > 0 ? _selection : _items)];
    }

    private static IEnumerable<string> PhotoFiles(IEnumerable<MediaItemViewModel> items)
    {
        return items.SelectMany(i => i.Item.Files).Where(f => f.Kind is MediaKind.Photo or MediaKind.Raw).Select(f => f.FullPath);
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

    private async Task ReadCoreAsync(IReadOnlyList<string> files, CancellationToken ct)
    {
        if (files.Count == 0)
        {
            Log(Loc.Instance["TzLogNothingToScan"]);
            return;
        }

        Log(Loc.Format("LogFoundFiles", files.Count, string.Empty));
        var service = new TimeShiftService(new ExifToolRunner(_settings.ExifToolPath));
        var progress = new Progress<int>(done => ProgressText = Loc.Format("ProgressScanning", done, files.Count));
        _readings = await service.ReadAsync(files, _log.AddFromWorker, progress, cancellationToken: ct);
        _lastFiles = files;
        _readFolder = CurrentFolder;
        RebuildReadPreview();
        Replan();
        Log(Loc.Format("ShiftLogRead", _readings.Count, Plan.Count(ShiftStatus.NoDate)));
    }

    private void ResetShift()
    {
        Days = Hours = Minutes = Seconds = 0;
        if (ReferenceTime is { } time && ParseInput(CorrectTimeText) is { } correct)
        {
            ReferenceTime = time with { Local = correct };
        }
    }

    private void Replan()
    {
        Plan = TimeShiftPlan.Create(_readings, ShiftSeconds);
        var folder = _readFolder;
        Rows = [.. Plan.Files.Select(f => new TimeShiftRowViewModel(f, folder))];
        RebuildWritePreviews();
        RefreshItems();
    }

    private string Verify(Dictionary<string, LocalDateTime> expected)
    {
        var ok = 0;
        foreach (var file in Plan.Files)
        {
            if (expected.TryGetValue(file.FullPath, out var want))
            {
                if (file.Capture?.Local == want)
                {
                    ok++;
                }
                else
                {
                    Log(Loc.Format("LogNotVerified", file.FullPath));
                }
            }
        }

        return ok == expected.Count
            ? Loc.Format("ShiftVerifyAllOk", ok)
            : Loc.Format("ShiftVerifyPartial", ok, expected.Count, expected.Count - ok);
    }

    private void RebuildWritePreviews()
    {
        WritePreviews.Clear();
        var options = new WriteOptions(_settings.PreserveModificationTime, OverwriteOriginal: !_settings.KeepBackups);
        if (Plan.BuildCommand(options) is { } command)
        {
            WritePreviews.Add(new CommandPreviewViewModel(command, _settings.ExifToolPath, CopyAsync));
        }
    }

    private void RebuildReadPreview()
    {
        var note = _lastFiles.Count == 0 ? Loc.Instance["ShiftReadNoteNoFiles"] : Loc.Format("ShiftReadNoteFiles", _lastFiles.Count);
        ReadPreview = new CommandPreviewViewModel(TimeShiftArgs.BuildRead(_lastFiles), _settings.ExifToolPath, CopyAsync, note);
    }

    private void RefreshItems()
    {
        if (!_active)
        {
            return;
        }

        var byPath = Plan.Files.ToDictionary(f => f.FullPath, PathUtil.Comparer);
        foreach (var item in _items)
        {
            var planned = item.Paths.Select(p => byPath.GetValueOrDefault(p)).OfType<TimeShiftFile>().ToList();
            var write = planned.FirstOrDefault(p => p.Status == ShiftStatus.WillWrite);
            item.IsUnsaved = write is not null;
            item.ToolMark = write is null ? string.Empty : "⏱";
            item.ToolStatus = planned.Count == 0
                ? string.Empty
                : write is not null
                    ? Loc.Format("ShiftItemWillWrite", write.Capture!.Value.Display, write.NewCapture!.Value.Display)
                    : planned[0].Capture is { } capture
                        ? capture.Display
                        : Loc.Instance["ShiftStatusNoDate"];
        }
    }

    private void OnFolderChanged()
    {
        if (!PathUtil.Comparer.Equals(_readFolder, CurrentFolder))
        {
            _readings = [];
            _lastFiles = [];
            _readFolder = string.Empty;
            VerificationText = string.Empty;
            IsConfirmingApply = false;
            RebuildReadPreview();
            Replan();
        }

        RefreshItems();
        OnPropertyChanged(nameof(CurrentFolder));
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(ScopeText));
        ReadCommand.NotifyCanExecuteChanged();
        UseSelectedAsReferenceCommand.NotifyCanExecuteChanged();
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
        OnPropertyChanged(nameof(ReferenceInfo));
        OnPropertyChanged(nameof(CorrectTimeError));
        OnPropertyChanged(nameof(ApplyButtonText));
        OnPropertyChanged(nameof(ConfirmText));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(RowCountText));
        OnPropertyChanged(nameof(ScopeText));
        RebuildReadPreview();
        Replan();
    }

    private void Log(string line)
    {
        _log.Add(line);
    }
}

/// <summary>Pre-formatted row of the time shift grid.</summary>
public sealed class TimeShiftRowViewModel
{
    public TimeShiftRowViewModel(TimeShiftFile file, string folder)
    {
        ArgumentNullException.ThrowIfNull(file);
        File = folder.Length > 0 ? Path.GetRelativePath(folder, file.FullPath) : file.FullPath;
        Camera = file.Model ?? string.Empty;
        Current = file.Capture?.Display ?? string.Empty;
        New = file.Status == ShiftStatus.WillWrite ? file.NewCapture!.Value.Display : string.Empty;
        Target = file.Target switch
        {
            ShiftTarget.ExistingSidecar => Loc.Instance["ShiftTargetSidecar"],
            ShiftTarget.NewSidecar => Loc.Instance["ShiftTargetNewSidecar"],
            _ => Loc.Instance["ShiftTargetFile"],
        };
        Status = file.Status switch
        {
            ShiftStatus.WillWrite => Loc.Instance["ShiftStatusWillWrite"],
            ShiftStatus.NoShift => Loc.Instance["ShiftStatusNoShift"],
            ShiftStatus.NoDate => Loc.Instance["ShiftStatusNoDate"],
            _ => Loc.Format("ShiftStatusError", file.Error ?? string.Empty),
        };
    }

    public string File { get; }

    public string Camera { get; }

    public string Current { get; }

    public string New { get; }

    public string Target { get; }

    public string Status { get; }
}
