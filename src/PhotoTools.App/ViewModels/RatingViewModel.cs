using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Media;
using PhotoTools.Core.Metadata;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The rating tool: star rating (1–5) and Lightroom color label of the filmstrip selection, written to XMP (raw files
/// through their sidecar). Keys as in Lightroom: 0–5 stars, 6 red, 7 yellow, 8 green, 9 blue. Changes are pending until
/// Save (Ctrl+S) and its confirmation.
/// </summary>
public sealed partial class RatingViewModel : ObservableObject, ITool, IKeyTool
{
    private readonly AppSettings _settings;
    private readonly LogViewModel _log;
    private readonly MetadataEditSession _session = new();
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<MediaItemViewModel> _items = [];
    private IReadOnlyList<MediaItemViewModel> _selected = [];
    private int _readGeneration;
    private bool _active;

    private readonly Action _saveSettings;

    public RatingViewModel(AppSettings settings, LogViewModel log, Action? saveSettings = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        _settings = settings;
        _log = log;
        _saveSettings = saveSettings ?? (() => { });
        foreach (var template in settings.MetadataTemplates)
        {
            Templates.Add(template);
        }

        SelectedTemplate = Templates.FirstOrDefault();
        _session.Changed += (_, _) => OnSessionChanged();
        Loc.Instance.CultureChanged += OnCultureChanged;
        UpdateSelection();
    }

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "rating";

    public string TitleKey => "ToolRating";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => _session.PendingCount > 0;

    public void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection)
    {
        _active = true;
        _items = items;
        _selected = selection;
        RefreshItems();
        UpdateSelection();
        _ = ReadAsync();
    }

    public void Deactivate()
    {
        _active = false;
    }

    public void OnItemsChanged(IReadOnlyList<MediaItemViewModel> items)
    {
        _items = items;
        _selected = [];
        RefreshItems();
        UpdateSelection();
        if (_active)
        {
            _ = ReadAsync();
        }
    }

    public void OnSelectionChanged(IReadOnlyList<MediaItemViewModel> selection)
    {
        _selected = selection;
        UpdateSelection();
    }

    public void OnSettingsChanged()
    {
        RefreshItems();
    }

    public void RequestSave()
    {
        if (RequestSaveCommand.CanExecute(null))
        {
            RequestSaveCommand.Execute(null);
        }
    }

    /// <summary>Lightroom's keys: 0–5 set the rating, 6–9 toggle red, yellow, green, blue.</summary>
    public bool HandleKey(char key)
    {
        switch (key)
        {
            case >= '0' and <= '5':
                SetRating((key - '0').ToString(System.Globalization.CultureInfo.InvariantCulture));
                return true;
            case >= '6' and <= '9':
                ToggleLabel((ColorLabel)(key - '6' + (int)ColorLabel.Red));
                return true;
            default:
                return false;
        }
    }

    // ---- State ----------------------------------------------------------------------------------

    public static IReadOnlyList<ColorLabel> Labels { get; } = [ColorLabel.Red, ColorLabel.Yellow, ColorLabel.Green, ColorLabel.Blue, ColorLabel.Purple];

    [ObservableProperty]
    public partial string SelectionInfo { get; set; } = string.Empty;

    /// <summary>Rating of the selection: "★★★", or a note that it differs.</summary>
    [ObservableProperty]
    public partial string SelectionRating { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SelectionLabel { get; set; } = string.Empty;

    /// <summary>The common rating of the selected files (0 = none or mixed), for highlighting the star buttons.</summary>
    [ObservableProperty]
    public partial int CurrentRating { get; set; }

    public bool HasSelection => SelectedFiles.Count > 0;

    /// <summary>Title box: the common title of the selection (empty when they differ, see <see cref="TitlePlaceholder"/>).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyTextCommand))]
    public partial string TitleText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyTextCommand))]
    public partial string CaptionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TitlePlaceholder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CaptionPlaceholder { get; set; } = string.Empty;

    private string _shownTitle = string.Empty;
    private string _shownCaption = string.Empty;

    /// <summary>The files of the selected items that were read (RAW+JPEG items give both files).</summary>
    public IReadOnlyList<string> SelectedFiles => [.. _selected.SelectMany(i => i.Paths).Where(p => _session.Reading(p) is not null)];

    [ObservableProperty]
    public partial string FolderInfo { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestSaveDialogCommand), nameof(ConfirmSaveCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsConfirmingSave { get; set; }

    [ObservableProperty]
    public partial string ConfirmText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    public ObservableCollection<CommandPreviewViewModel> SavePreviews { get; } = [];

    public int PendingCount => _session.PendingCount;

    public bool HasPending => PendingCount > 0;

    public string PendingText => HasPending ? Loc.Format("RatingPendingCount", PendingCount) : Loc.Instance["RatingNoPending"];

    public string SaveButtonText => HasPending ? Loc.Format("GpsSaveCount", PendingCount) : Loc.Instance["GpsSave"];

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

    /// <summary>The value a media file will have after Save (empty before it was read).</summary>
    public string Effective(string path, MetadataField field)
    {
        return _session.Effective(path, field);
    }

    /// <summary>Sets a field of the files (paste); empty clears it. Returns how many changed.</summary>
    public int SetValue(IReadOnlyList<string> paths, MetadataField field, string? value)
    {
        return _session.Set(paths, field, value);
    }

    /// <summary>Reads the files that were not read yet (copy and paste work from any tool).</summary>
    public async Task EnsureReadAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var missing = paths.Where(p => _session.Reading(p) is null).Distinct(Core.Files.PathUtil.Comparer).ToList();
        if (missing.Count > 0)
        {
            _session.SetReadings(await new MetadataService(new ExifToolRunner(_settings.ExifToolPath)).ReadAsync(missing));
        }
    }

    // ---- Commands -------------------------------------------------------------------------------

    /// <summary>Sets the rating ("0" clears it) of the selection.</summary>
    [RelayCommand]
    private void SetRating(string? rating)
    {
        Apply(MetadataField.Rating, rating);
    }

    /// <summary>Sets the label of the selection; when every selected file already has it, removes it (as Lightroom).</summary>
    [RelayCommand]
    private void ToggleLabel(ColorLabel label)
    {
        var value = MetadataValues.LabelValue(label);
        var files = SelectedFiles;
        var all = files.Count > 0 && files.All(f => MetadataValues.ColorOf(_session.Effective(f, MetadataField.Label)) == label);
        Apply(MetadataField.Label, all ? string.Empty : value);
    }

    /// <summary>Sets the typed title and caption on the selection (only the boxes that were edited).</summary>
    [RelayCommand(CanExecute = nameof(CanApplyText))]
    private void ApplyText()
    {
        if (IsBusy || IsConfirmingSave)
        {
            StatusText = Loc.Instance["GpsFinishSaveFirst"];
            return;
        }

        // Read both boxes first: setting the title refreshes the boxes from the session.
        var files = SelectedFiles;
        var (title, titleEdited) = (TitleText, TitleText != _shownTitle);
        var (caption, captionEdited) = (CaptionText, CaptionText != _shownCaption);
        var count = 0;
        if (titleEdited)
        {
            count += _session.Set(files, MetadataField.Title, title);
        }

        if (captionEdited)
        {
            count += _session.Set(files, MetadataField.Caption, caption);
        }

        StatusText = Loc.Format("RatingChanged", count);
    }

    private bool CanApplyText()
    {
        return HasSelection && (TitleText != _shownTitle || CaptionText != _shownCaption);
    }

    // ---- Templates (author, copyright, contact) ---------------------------------------------------

    public ObservableCollection<MetadataTemplate> Templates { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyTemplateCommand), nameof(EditTemplateCommand), nameof(DeleteTemplateCommand))]
    public partial MetadataTemplate? SelectedTemplate { get; set; }

    /// <summary>Author and copyright of the selection: the common values or a note that they differ.</summary>
    [ObservableProperty]
    public partial string SelectionAuthor { get; set; } = string.Empty;

    /// <summary>The template editor is open (a copy is edited; Save stores it).</summary>
    [ObservableProperty]
    public partial bool IsEditingTemplate { get; set; }

    /// <summary>The template being edited.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveTemplateCommand))]
    public partial MetadataTemplate? EditedTemplate { get; set; }

    private MetadataTemplate? _editOriginal;

    /// <summary>Year used for "{year}" in a template's copyright (tests set it).</summary>
    public Func<int> CurrentYear { get; init; } = () => DateTime.Now.Year;

    [RelayCommand(CanExecute = nameof(CanApplyTemplate))]
    private void ApplyTemplate()
    {
        if (IsBusy || IsConfirmingSave)
        {
            StatusText = Loc.Instance["GpsFinishSaveFirst"];
            return;
        }

        var files = SelectedFiles;
        var values = SelectedTemplate!.Values(CurrentYear());
        var count = files.Count(f => values.Any(v => _session.Effective(f, v.Key) != v.Value));
        foreach (var (field, value) in values)
        {
            _session.Set(files, field, value);
        }

        StatusText = Loc.Format("TplApplied", SelectedTemplate.Name, count);
    }

    private bool CanApplyTemplate() => HasSelection && SelectedTemplate is not null;

    [RelayCommand]
    private void NewTemplate()
    {
        _editOriginal = null;
        EditedTemplate = new MetadataTemplate { Name = Loc.Instance["TplNewName"] };
        IsEditingTemplate = true;
    }

    [RelayCommand(CanExecute = nameof(HasTemplate))]
    private void EditTemplate()
    {
        _editOriginal = SelectedTemplate;
        EditedTemplate = SelectedTemplate!.Copy();
        IsEditingTemplate = true;
    }

    private bool HasTemplate() => SelectedTemplate is not null;

    [RelayCommand(CanExecute = nameof(CanSaveTemplate))]
    private void SaveTemplate()
    {
        var edited = EditedTemplate!;
        edited.Name = edited.Name.Trim();
        var index = _editOriginal is null ? -1 : Templates.IndexOf(_editOriginal);
        if (index >= 0)
        {
            Templates[index] = edited;
        }
        else
        {
            Templates.Add(edited);
        }

        StoreTemplates();
        SelectedTemplate = edited;
        IsEditingTemplate = false;
        EditedTemplate = null;
        StatusText = Loc.Format("TplSaved", edited.Name);
    }

    private bool CanSaveTemplate() => EditedTemplate is not null;

    [RelayCommand]
    private void CancelTemplate()
    {
        IsEditingTemplate = false;
        EditedTemplate = null;
    }

    [RelayCommand(CanExecute = nameof(HasTemplate))]
    private void DeleteTemplate()
    {
        var template = SelectedTemplate!;
        Templates.Remove(template);
        StoreTemplates();
        SelectedTemplate = Templates.FirstOrDefault();
        StatusText = Loc.Format("TplDeleted", template.Name);
    }

    private void StoreTemplates()
    {
        _settings.MetadataTemplates = [.. Templates];
        _saveSettings();
    }

    [RelayCommand]
    private void ClearLabel()
    {
        Apply(MetadataField.Label, string.Empty);
    }

    [RelayCommand]
    private void RevertSelected()
    {
        _session.Revert(_selected.SelectMany(i => i.Paths));
    }

    [RelayCommand]
    private void RevertAll()
    {
        _session.RevertAll();
    }

    /// <summary>The Save button and Ctrl+S.</summary>
    public IRelayCommand RequestSaveCommand => RequestSaveDialogCommand;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void RequestSaveDialog()
    {
        var plan = _session.BuildPlan(VideoExtensions());
        var options = _settings.ToWriteOptions();
        SavePreviews.Clear();
        foreach (var group in plan.Groups)
        {
            SavePreviews.Add(new CommandPreviewViewModel(group.BuildCommand(options), _settings.ExifToolPath, CopyAsync));
        }

        var raws = plan.Groups.Where(g => g.Target is MetadataTarget.NewSidecar or MetadataTarget.ExistingSidecar).Sum(g => g.Files.Count);
        ConfirmText = Loc.Format("RatingConfirm", plan.FileCount, plan.Groups.Count)
            + (raws > 0 ? " " + Loc.Format("GpsConfirmRaw", raws) : string.Empty)
            + (plan.Skipped.Count > 0 ? " " + Loc.Format("KwConfirmSkipped", plan.Skipped.Count) : string.Empty)
            + " " + (_settings.KeepBackups ? Loc.Instance["ConfirmBackupsKept"] : Loc.Instance["ConfirmNoBackups"]);
        IsConfirmingSave = true;
    }

    private bool CanSave()
    {
        return HasPending && !IsBusy;
    }

    [RelayCommand]
    private void CancelSave()
    {
        IsConfirmingSave = false;
        SavePreviews.Clear();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task ConfirmSaveAsync()
    {
        IsConfirmingSave = false;
        var plan = _session.BuildPlan(VideoExtensions());
        await RunBusyAsync(async ct =>
        {
            var service = new MetadataService(new ExifToolRunner(_settings.ExifToolPath));
            _log.Add(Loc.Format("RatingLogSaving", plan.FileCount, plan.Groups.Count));
            foreach (var (group, result) in await service.WriteAsync(plan, _settings.ToWriteOptions(), _log.AddFromWorker, ct))
            {
                _log.Add(Loc.Format("LogExitCode", MetadataWritePlan.TargetTitle(group.Target), result.ExitCode, group.Files.Count));
            }

            var written = _session.PendingFiles.ToList();
            var failed = _session.CompleteSave(await service.ReadAsync(written, cancellationToken: ct));
            StatusText = failed.Count == 0 ? Loc.Format("KwSavedVerified", written.Count) : Loc.Format("KwNotVerified", failed.Count);
            foreach (var path in failed)
            {
                _log.Add(Loc.Format("LogNotVerified", path));
            }
        });
        SavePreviews.Clear();
    }

    // ---- Internals ------------------------------------------------------------------------------

    private void Apply(MetadataField field, string? value)
    {
        if (IsBusy || IsConfirmingSave)
        {
            StatusText = Loc.Instance["GpsFinishSaveFirst"];
            return;
        }

        if (!HasSelection)
        {
            StatusText = Loc.Instance["RatingSelectFirst"];
            return;
        }

        var count = _session.Set(SelectedFiles, field, value);
        StatusText = Loc.Format("RatingChanged", count);
    }

    private void UpdateSelection()
    {
        var files = SelectedFiles;
        if (files.Count == 0)
        {
            SelectionInfo = _selected.Count == 0 ? Loc.Instance["RatingSelectHint"] : Loc.Instance["RatingNotRead"];
            SelectionRating = string.Empty;
            SelectionLabel = string.Empty;
            SelectionAuthor = string.Empty;
            CurrentRating = 0;
            ShowText(string.Empty, string.Empty, string.Empty, string.Empty);
        }
        else
        {
            SelectionInfo = Loc.Format("RatingSelectionInfo", _selected.Count);
            var ratings = files.Select(f => _session.Effective(f, MetadataField.Rating)).Distinct(StringComparer.Ordinal).ToList();
            var labels = files.Select(f => _session.Effective(f, MetadataField.Label)).Distinct(StringComparer.Ordinal).ToList();
            SelectionRating = ratings.Count > 1 ? Loc.Instance["RatingMixed"] : MetadataValues.Stars(ratings[0]) is { Length: > 0 } stars ? stars : Loc.Instance["RatingNone"];
            SelectionLabel = labels.Count > 1 ? Loc.Instance["RatingMixed"] : labels[0].Length > 0 ? LabelName(labels[0]) : Loc.Instance["RatingNone"];
            CurrentRating = ratings.Count == 1 && int.TryParse(ratings[0], out var r) && r > 0 ? r : 0;
            SelectionAuthor = Common(files, MetadataField.Creator) + "  ·  " + Common(files, MetadataField.Rights);
            var titles = files.Select(f => _session.Effective(f, MetadataField.Title)).Distinct(StringComparer.Ordinal).ToList();
            var captions = files.Select(f => _session.Effective(f, MetadataField.Caption)).Distinct(StringComparer.Ordinal).ToList();
            ShowText(
                titles.Count == 1 ? titles[0] : string.Empty,
                titles.Count == 1 ? Loc.Instance["RatingPlaceholderTitle"] : Loc.Instance["RatingPlaceholderDiffers"],
                captions.Count == 1 ? captions[0] : string.Empty,
                captions.Count == 1 ? Loc.Instance["RatingPlaceholderCaption"] : Loc.Instance["RatingPlaceholderDiffers"]);
        }

        OnPropertyChanged(nameof(HasSelection));
        ApplyTextCommand.NotifyCanExecuteChanged();
        ApplyTemplateCommand.NotifyCanExecuteChanged();
    }

    private string Common(IReadOnlyList<string> files, MetadataField field)
    {
        var values = files.Select(f => _session.Effective(f, field)).Distinct(StringComparer.Ordinal).ToList();
        return values.Count > 1 ? Loc.Instance["RatingMixed"] : values[0].Length > 0 ? values[0] : Loc.Instance["TplNoValue" + field];
    }

    private void ShowText(string title, string titlePlaceholder, string caption, string captionPlaceholder)
    {
        _shownTitle = title;
        _shownCaption = caption;
        TitleText = title;
        CaptionText = caption;
        TitlePlaceholder = titlePlaceholder;
        CaptionPlaceholder = captionPlaceholder;
    }

    /// <summary>The localized name of a known label, else the text as written.</summary>
    public static string LabelName(string label)
    {
        return MetadataValues.ColorOf(label) is var color && color != ColorLabel.None ? Loc.Instance["Label" + color] : label;
    }

    private async Task ReadAsync()
    {
        var generation = ++_readGeneration;
        var paths = _items.SelectMany(i => i.Paths).Where(p => _session.Reading(p) is null).ToList();
        if (paths.Count == 0)
        {
            UpdateFolderInfo();
            return;
        }

        try
        {
            var service = new MetadataService(new ExifToolRunner(_settings.ExifToolPath));
            var readings = await service.ReadAsync(paths);
            if (generation != _readGeneration)
            {
                return;
            }

            _session.SetReadings(readings);
            UpdateFolderInfo();
        }
        catch (ExifToolNotFoundException ex) { FolderInfo = Loc.Format("GpsExifToolNotFound", ex.Message); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { FolderInfo = Loc.Format("GpsReadFailed", ex.Message); }
    }

    /// <summary>For test setups: readings as if ExifTool had returned them.</summary>
    internal void SetReadings(IEnumerable<MetadataReading> readings)
    {
        _session.SetReadings(readings);
    }

    private void UpdateFolderInfo()
    {
        var rated = _items.Count(i => i.Paths.Any(p => _session.Effective(p, MetadataField.Rating).Length > 0));
        var labeled = _items.Count(i => i.Paths.Any(p => _session.Effective(p, MetadataField.Label).Length > 0));
        FolderInfo = Loc.Format("RatingFolderInfo", _items.Count, rated, labeled);
    }

    private void OnSessionChanged()
    {
        RefreshItems();
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasPending));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(SaveButtonText));
        RequestSaveDialogCommand.NotifyCanExecuteChanged();
        ConfirmSaveCommand.NotifyCanExecuteChanged();
        UpdateSelection();
        UpdateFolderInfo();
    }

    private void RefreshItems()
    {
        if (!_active)
        {
            return;
        }

        foreach (var item in _items)
        {
            var rating = item.Paths.Select(p => _session.Effective(p, MetadataField.Rating)).FirstOrDefault(v => v.Length > 0) ?? string.Empty;
            var label = item.Paths.Select(p => _session.Effective(p, MetadataField.Label)).FirstOrDefault(v => v.Length > 0) ?? string.Empty;
            item.IsUnsaved = item.Paths.Any(_session.IsPending);
            item.ToolMark = label.Length > 0 ? LabelDot(MetadataValues.ColorOf(label)) : string.Empty;
            var title = item.Paths.Select(p => _session.Effective(p, MetadataField.Title)).FirstOrDefault(v => v.Length > 0) ?? string.Empty;
            item.ToolStatus = string.Join("  ", new[] { MetadataValues.Stars(rating), label.Length > 0 ? LabelName(label) : string.Empty, title }.Where(s => s.Length > 0));
        }
    }

    private static string LabelDot(ColorLabel label)
    {
        return label switch
        {
            ColorLabel.Red => "🔴",
            ColorLabel.Yellow => "🟡",
            ColorLabel.Green => "🟢",
            ColorLabel.Blue => "🔵",
            ColorLabel.Purple => "🟣",
            _ => "⚪",
        };
    }

    private IReadOnlySet<string> VideoExtensions()
    {
        return MediaTypes.ParseExtensions(_settings.VideoExtensions);
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> action)
    {
        _cts = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            await action(_cts.Token);
        }
        catch (OperationCanceledException) { _log.Add(Loc.Instance["LogCancelled"]); }
        catch (ExifToolNotFoundException ex) { StatusText = Loc.Format("LogExifToolNotFound", ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { StatusText = Loc.Format("LogError", ex.Message); }
        finally
        {
            IsBusy = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    private Task CopyAsync(string text)
    {
        return _ui?.CopyToClipboardAsync(text) ?? Task.CompletedTask;
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(SaveButtonText));
        RefreshItems();
        UpdateSelection();
        UpdateFolderInfo();
    }
}

/// <summary>A tool that takes plain key presses (digits) while the filmstrip or the tool has focus.</summary>
public interface IKeyTool
{
    /// <summary>Returns true when the key was used.</summary>
    bool HandleKey(char key);
}
