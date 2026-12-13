using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Keywords;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The keywords tool: the user's hierarchical keyword library (Lightroom text import/export, keywords collected from
/// photos) and the keywords of the filmstrip selection. Changes are pending until Save (Ctrl+S) and its confirmation.
/// Photos are written in place, raw files through their XMP sidecar, MP4/MOV in place.
/// </summary>
public sealed partial class KeywordsViewModel : ObservableObject, ITool
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;
    private readonly KeywordEditSession _session = new();
    private readonly KeywordLibrary _library;
    private IUiServices? _ui;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<MediaItemViewModel> _items = [];
    private IReadOnlyList<MediaItemViewModel> _selected = [];
    private int _readGeneration;
    private bool _active;

    public KeywordsViewModel(AppSettings settings, Action saveSettings, LogViewModel log)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(log);
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        _library = new KeywordLibrary(settings.Keywords);
        _session.Changed += (_, _) => OnSessionChanged();
        Loc.Instance.CultureChanged += OnCultureChanged;
        RebuildTree();
        UpdateSelection();
    }

    // ---- ITool ----------------------------------------------------------------------------------

    public string Id => "keywords";

    public string TitleKey => "ToolKeywords";

    public bool UsesBrowser => true;

    public bool HasUnsavedChanges => _session.PendingCount > 0;

    public void Activate(IReadOnlyList<MediaItemViewModel> items, IReadOnlyList<MediaItemViewModel> selection)
    {
        _active = true;
        _items = items;
        _selected = selection;
        RefreshItems();
        UpdateSelection();
        _ = ReadKeywordsAsync();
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
            _ = ReadKeywordsAsync();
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

    // ---- Library --------------------------------------------------------------------------------

    public ObservableCollection<KeywordNodeViewModel> Roots { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AssignNodeCommand), nameof(DeleteFromLibraryCommand))]
    public partial KeywordNodeViewModel? SelectedNode { get; set; }

    [ObservableProperty]
    public partial string LibraryFilter { get; set; } = string.Empty;

    /// <summary>Every library path, for the add box's suggestions.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> AllPaths { get; set; } = [];

    public string LibraryInfo => Loc.Format("KwLibraryCount", _library.Count);

    // ---- Selection ------------------------------------------------------------------------------

    public ObservableCollection<SelectionKeywordViewModel> SelectionKeywords { get; } = [];

    [ObservableProperty]
    public partial string SelectionInfo { get; set; } = string.Empty;

    /// <summary>Typed keyword ("Places|Europe|Norway" or "Places > Norway") to add to the selection.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddTypedCommand))]
    public partial string NewKeyword { get; set; } = string.Empty;

    public bool HasSelection => SelectedFiles.Count > 0;

    /// <summary>The files of the selected items that were read (RAW+JPEG items give both files).</summary>
    public IReadOnlyList<string> SelectedFiles => [.. _selected.SelectMany(i => i.Paths).Where(p => _session.Reading(p) is not null)];

    // ---- Saving ---------------------------------------------------------------------------------

    [ObservableProperty]
    public partial string FolderInfo { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestSaveDialogCommand), nameof(ConfirmSaveCommand), nameof(ImportFromFolderCommand))]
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

    public string PendingText => HasPending ? Loc.Format("KwPendingCount", PendingCount) : Loc.Instance["KwNoPending"];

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

    /// <summary>The keywords a media file will have after Save (empty before it was read).</summary>
    public IReadOnlySet<string> Effective(string path)
    {
        return _session.Effective(path);
    }

    /// <summary>Adds keywords to the files (paste) and to the library. Returns how many files changed.</summary>
    public int AddKeywords(IReadOnlyList<string> paths, IEnumerable<string> keywords)
    {
        ArgumentNullException.ThrowIfNull(keywords);
        var changed = new HashSet<string>(Core.Files.PathUtil.Comparer);
        foreach (var keyword in keywords)
        {
            var before = paths.Where(p => !_session.Effective(p).Contains(keyword)).ToList();
            if (_session.Add(paths, keyword) > 0)
            {
                changed.UnionWith(before);
            }

            _library.Add(keyword);
        }

        SaveLibrary();
        return changed.Count;
    }

    /// <summary>Reads the files that were not read yet (copy and paste work from any tool).</summary>
    public async Task EnsureReadAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var missing = paths.Where(p => _session.Reading(p) is null).Distinct(Core.Files.PathUtil.Comparer).ToList();
        if (missing.Count > 0)
        {
            _session.SetReadings(await new KeywordService(new ExifToolRunner(_settings.ExifToolPath)).ReadAsync(missing));
        }
    }

    // ---- Commands -------------------------------------------------------------------------------

    /// <summary>Adds the typed keyword to the library and to the selection.</summary>
    [RelayCommand(CanExecute = nameof(CanAddTyped))]
    private void AddTyped()
    {
        var path = KeywordPath.Normalize(NewKeyword);
        AddToLibrary(path);
        path = _library.Paths.First(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        if (HasSelection)
        {
            Assign(path);
        }

        NewKeyword = string.Empty;
    }

    private bool CanAddTyped()
    {
        return KeywordPath.Normalize(NewKeyword).Length > 0;
    }

    /// <summary>Assigns a library keyword to the selection (double-click in the tree, or the button).</summary>
    [RelayCommand(CanExecute = nameof(CanAssignNode))]
    private void AssignNode(KeywordNodeViewModel? node)
    {
        if ((node ?? SelectedNode) is { } target)
        {
            Assign(target.Path);
        }
    }

    private bool CanAssignNode(KeywordNodeViewModel? node)
    {
        return (node ?? SelectedNode) is not null;
    }

    [RelayCommand]
    private void RemoveFromSelection(string? path)
    {
        if (path is not null && !IsLocked())
        {
            var count = _session.Remove(SelectedFiles, path);
            StatusText = Loc.Format("KwRemoved", path.Replace("|", " › ", StringComparison.Ordinal), count);
        }
    }

    [RelayCommand(CanExecute = nameof(CanDeleteFromLibrary))]
    private void DeleteFromLibrary()
    {
        if (SelectedNode is { } node)
        {
            var removed = _library.Remove(node.Path);
            SaveLibrary();
            StatusText = Loc.Format("KwLibraryDeleted", node.Path.Replace("|", " › ", StringComparison.Ordinal), removed);
        }
    }

    private bool CanDeleteFromLibrary()
    {
        return SelectedNode is not null;
    }

    /// <summary>Adds every keyword found in the folder's files to the library.</summary>
    [RelayCommand(CanExecute = nameof(CanImportFromFolder))]
    private void ImportFromFolder()
    {
        var before = _library.Count;
        foreach (var keyword in _items.SelectMany(i => i.Paths).SelectMany(p => _session.Saved(p)))
        {
            _library.Add(keyword);
        }

        SaveLibrary();
        StatusText = Loc.Format("KwImportedFromFolder", _library.Count - before);
    }

    private bool CanImportFromFolder()
    {
        return !IsBusy;
    }

    [RelayCommand]
    private async Task ImportLightroomAsync()
    {
        if (_ui is null || await _ui.PickFileAsync(Loc.Instance["KwPickImport"]) is not { } file)
        {
            return;
        }

        try
        {
            var added = _library.ImportLightroom(await File.ReadAllTextAsync(file));
            SaveLibrary();
            StatusText = Loc.Format("KwImported", added, Path.GetFileName(file));
            _log.Add(StatusText);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText = Loc.Format("LogError", ex.Message); }
    }

    [RelayCommand]
    private async Task ExportLightroomAsync()
    {
        if (_ui is null || await _ui.PickSaveFileAsync(Loc.Instance["KwPickExport"], "keywords.txt") is not { } file)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(file, _library.ExportLightroom());
            StatusText = Loc.Format("KwExported", _library.Count, Path.GetFileName(file));
            _log.Add(StatusText);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText = Loc.Format("LogError", ex.Message); }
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

        var raws = plan.Groups.Where(g => g.Target is KeywordTarget.NewSidecar or KeywordTarget.ExistingSidecar).Sum(g => g.Files.Count);
        ConfirmText = Loc.Format("KwConfirm", plan.FileCount, plan.Groups.Count)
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
            var service = new KeywordService(new ExifToolRunner(_settings.ExifToolPath));
            _log.Add(Loc.Format("KwLogSaving", plan.FileCount, plan.Groups.Count));
            foreach (var (group, result) in await service.WriteAsync(plan, _settings.ToWriteOptions(), _log.AddFromWorker, ct))
            {
                _log.Add(Loc.Format("LogExitCode", KeywordWritePlan.TargetTitle(group.Target), result.ExitCode, group.Files.Count));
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

    private void Assign(string path)
    {
        if (IsLocked())
        {
            return;
        }

        if (!HasSelection)
        {
            StatusText = Loc.Instance["KwSelectFirst"];
            return;
        }

        var count = _session.Add(SelectedFiles, path);
        StatusText = Loc.Format("KwAdded", path.Replace("|", " › ", StringComparison.Ordinal), count);
    }

    private bool IsLocked()
    {
        if (IsBusy || IsConfirmingSave)
        {
            StatusText = Loc.Instance["GpsFinishSaveFirst"];
            return true;
        }

        return false;
    }

    private void AddToLibrary(string path)
    {
        if (_library.Add(path))
        {
            SaveLibrary();
        }
    }

    private void SaveLibrary()
    {
        _settings.Keywords = [.. _library.Paths];
        _saveSettings();
        RebuildTree();
    }

    partial void OnLibraryFilterChanged(string value)
    {
        RebuildTree();
    }

    private void RebuildTree()
    {
        var filter = LibraryFilter.Trim();
        var visible = filter.Length == 0
            ? _library.Paths.ToHashSet(StringComparer.Ordinal)
            : _library.Paths.Where(p => KeywordPath.Leaf(p).Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                .SelectMany(KeywordPath.SelfAndAncestors).ToHashSet(StringComparer.Ordinal);
        var counts = KeywordCounts(_items.SelectMany(i => i.Paths));
        var selection = KeywordCounts(SelectedFiles);
        var selectedCount = SelectedFiles.Count;
        Roots.Clear();
        foreach (var node in Build(string.Empty))
        {
            Roots.Add(node);
        }

        AllPaths = [.. _library.Paths];
        OnPropertyChanged(nameof(LibraryInfo));

        List<KeywordNodeViewModel> Build(string parent)
        {
            return [.. _library.Children(parent).Where(visible.Contains).Select(path => new KeywordNodeViewModel(
                path,
                counts.GetValueOrDefault(path),
                selection.GetValueOrDefault(path) is var n && n > 0 ? (n == selectedCount ? "✓" : "–") : string.Empty,
                filter.Length > 0,
                Build(path)))];
        }
    }

    /// <summary>For each keyword: how many of the files have it (or a keyword below it).</summary>
    private Dictionary<string, int> KeywordCounts(IEnumerable<string> files)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            foreach (var path in _session.Effective(file).SelectMany(KeywordPath.SelfAndAncestors).Distinct(StringComparer.Ordinal))
            {
                counts[path] = counts.GetValueOrDefault(path) + 1;
            }
        }

        return counts;
    }

    private void UpdateSelection()
    {
        var files = SelectedFiles;
        SelectionKeywords.Clear();
        if (files.Count > 0)
        {
            var pendingFiles = files.Where(_session.IsPending).ToList();
            foreach (var group in files.SelectMany(f => _session.Effective(f)).GroupBy(k => k, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                var pending = pendingFiles.Any(f => !_session.Saved(f).Contains(group.Key));
                SelectionKeywords.Add(new SelectionKeywordViewModel(group.Key, group.Count(), files.Count, pending));
            }
        }

        SelectionInfo = _selected.Count == 0
            ? Loc.Instance["KwSelectHint"]
            : Loc.Format("KwSelectionInfo", _selected.Count, SelectionKeywords.Count);
        OnPropertyChanged(nameof(HasSelection));
        RebuildTree();
    }

    private async Task ReadKeywordsAsync()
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
            var service = new KeywordService(new ExifToolRunner(_settings.ExifToolPath));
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

    private void UpdateFolderInfo()
    {
        var with = _items.Count(i => i.Paths.Any(p => _session.Effective(p).Count > 0));
        FolderInfo = Loc.Format("KwFolderInfo", _items.Count, with);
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
            var keywords = item.Paths.SelectMany(p => _session.Effective(p)).Distinct(StringComparer.Ordinal).ToList();
            item.IsUnsaved = item.Paths.Any(_session.IsPending);
            item.ToolMark = keywords.Count > 0 ? "🏷" : string.Empty;
            item.ToolStatus = string.Join(", ", keywords.Select(KeywordPath.Leaf).Order(StringComparer.CurrentCultureIgnoreCase));
        }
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
        OnPropertyChanged(nameof(LibraryInfo));
        UpdateSelection();
        UpdateFolderInfo();
    }
}

/// <summary>A keyword in the library tree.</summary>
public sealed partial class KeywordNodeViewModel : ObservableObject
{
    public KeywordNodeViewModel(string path, int count, string selectionMark, bool expanded, IReadOnlyList<KeywordNodeViewModel> children)
    {
        Path = path;
        Name = KeywordPath.Leaf(path);
        Count = count;
        SelectionMark = selectionMark;
        IsExpanded = expanded;
        Children = children;
    }

    public string Path { get; }

    public string Name { get; }

    /// <summary>Files of the folder with this keyword (or one below it).</summary>
    public int Count { get; }

    public string CountText => Count > 0 ? Count.ToString(System.Globalization.CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>"✓" all selected files have it, "–" some do.</summary>
    public string SelectionMark { get; }

    public IReadOnlyList<KeywordNodeViewModel> Children { get; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }
}

/// <summary>A keyword of the selected files.</summary>
public sealed class SelectionKeywordViewModel(string path, int count, int total, bool isPending)
{
    public string Path { get; } = path;

    public string Display { get; } = path.Replace("|", " › ", StringComparison.Ordinal);

    /// <summary>"3/5" when only some selected files have it.</summary>
    public string CountText { get; } = count < total ? $"{count}/{total}" : string.Empty;

    public bool IsPending { get; } = isPending;
}
