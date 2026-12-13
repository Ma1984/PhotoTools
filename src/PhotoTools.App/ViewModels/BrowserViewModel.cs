using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.Browse;
using PhotoTools.Core.Files;
using PhotoTools.Core.Library;
using PhotoTools.Core.Media;
using PhotoTools.Core.Platform;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The shell's browser: folder tree (favorites, user folders, drives) and the filmstrip of the current folder with
/// thumbnails. The selection is shared by all tools.
/// </summary>
public sealed partial class BrowserViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly LogViewModel _log;
    private readonly ThumbnailLoader? _thumbnails;
    private readonly TreeState _treeState;
    private readonly bool _initialized;
    private IUiServices? _ui;
    private CancellationTokenSource? _thumbnailCts;
    private int _loadGeneration;
    private readonly PhotoIndex? _index;
    private List<MediaItemViewModel> _all = [];
    private int _filterGeneration;

    /// <summary>Creates the browser and shows the last folder.</summary>
    /// <param name="settings">Shared settings.</param>
    /// <param name="saveSettings">Saves the settings.</param>
    /// <param name="log">The application log.</param>
    /// <param name="thumbnails">Null in tests that do not need thumbnails.</param>
    /// <param name="treeState">Folder zones shown next to the folder names; null: none.</param>
    /// <param name="index">Facts for the smart filter; null: the filter is not offered.</param>
    public BrowserViewModel(AppSettings settings, Action saveSettings, LogViewModel log, ThumbnailLoader? thumbnails, TreeState? treeState = null, PhotoIndex? index = null)
    {
        _index = index;
        SmartFilter.Changed += (_, _) => _ = ApplyFilterAsync();
        _treeState = treeState ?? new TreeState(new Dictionary<string, string>(), []);
        _treeState.Changed += (_, _) =>
        {
            foreach (var root in Roots)
            {
                root.RefreshZone();
            }
        };
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(log);
        _settings = settings;
        _saveSettings = saveSettings;
        _log = log;
        _thumbnails = thumbnails;
        SelectedFilter = Filters.FirstOrDefault(f => f.Value == settings.MediaFilter) ?? Filters[0];
        BuildRoots();
        _initialized = true;
        NavigateTo(settings.BrowserFolder);
        Loc.Instance.CultureChanged += OnCultureChanged;
    }

    public static IReadOnlyList<LocalizedOption<MediaFilter>> Filters { get; } =
    [
        new(MediaFilter.All, "FilterAll"),
        new(MediaFilter.Photos, "FilterPhotos"),
        new(MediaFilter.Videos, "FilterVideos"),
    ];

    /// <summary>Raised after the filmstrip got new items (another folder, filter or grouping).</summary>
    public event EventHandler? ItemsChanged;

    /// <summary>Raised when the filmstrip selection changed.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Raised when a tool asks the filmstrip to select other items (the view follows).</summary>
    public event EventHandler? SelectionRequested;

    public ObservableCollection<FolderNodeViewModel> Roots { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PinCurrentCommand), nameof(RefreshCommand))]
    public partial FolderNodeViewModel? SelectedFolder { get; set; }

    /// <summary>The folder the filmstrip shows (empty when none).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCurrentFavorite))]
    public partial string CurrentFolder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial LocalizedOption<MediaFilter> SelectedFilter { get; set; }

    /// <summary>The items shown: the folder's items that pass the smart filter.</summary>
    public ObservableCollection<MediaItemViewModel> Items { get; } = [];

    /// <summary>All items of the folder, filtered or not.</summary>
    public IReadOnlyList<MediaItemViewModel> AllItems => _all;

    public SmartFilterViewModel SmartFilter { get; } = new();

    public bool CanFilter => _index is not null;

    /// <summary>True while the smart filter reads the folder's metadata.</summary>
    [ObservableProperty]
    public partial bool IsReadingFacts { get; set; }

    public IReadOnlyList<MediaItemViewModel> Selection { get; private set; } = [];

    [ObservableProperty]
    public partial string InfoText { get; set; } = Loc.Instance["BrowserPickFolder"];

    public bool IsCurrentFavorite => _settings.FavoriteFolders.Contains(CurrentFolder, PathUtil.Comparer);

    /// <summary>Thumbnail height in the filmstrip; follows the filmstrip height.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThumbnailWidth))]
    public partial double ThumbnailHeight { get; set; } = 100;

    /// <summary>Item width: room for a 3:2 landscape thumbnail.</summary>
    public double ThumbnailWidth => Math.Round(ThumbnailHeight * 1.5);

    /// <summary>The view reports the filmstrip height; the thumbnails take what the header and the two text lines leave.</summary>
    public void FitThumbnails(double filmstripHeight)
    {
        ThumbnailHeight = Math.Max(40, Math.Round(filmstripHeight - 82));
    }

    public void AttachUi(IUiServices ui)
    {
        _ui = ui;
    }

    public void Dispose()
    {
        Loc.Instance.CultureChanged -= OnCultureChanged;
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        _thumbnailCts = null;
    }

    /// <summary>Called by the view when the filmstrip selection changes.</summary>
    public void SetSelection(IReadOnlyList<MediaItemViewModel> selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        Selection = selection;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Selects items on behalf of a tool: updates <see cref="Selection"/> and asks the view to follow.</summary>
    public void RequestSelection(IReadOnlyList<MediaItemViewModel> selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        SetSelection([.. selection.Where(Items.Contains)]);
        SelectionRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows a folder: expands the tree to it (under the deepest matching root) and lists its media.</summary>
    public void NavigateTo(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (File.Exists(path))
        {
            path = Path.GetDirectoryName(path);
        }

        if (path is null || !Directory.Exists(path))
        {
            return;
        }

        var root = Roots.Where(r => PathUtil.IsSameOrUnder(path, r.Path)).OrderByDescending(r => r.Path.Length).FirstOrDefault();
        var node = root?.ExpandTo(path);
        if (node is not null)
        {
            SelectedFolder = node;
        }
        else
        {
            SelectedFolder = null;
            Load(PathUtil.Normalize(path));
        }
    }

    /// <summary>The settings window changed the video extensions or the RAW+JPEG grouping.</summary>
    public void Reload()
    {
        if (CurrentFolder.Length > 0)
        {
            Load(CurrentFolder);
        }
    }

    partial void OnSelectedFolderChanged(FolderNodeViewModel? value)
    {
        if (value is { IsPlaceholder: false })
        {
            Load(value.Path);
        }
    }

    partial void OnSelectedFilterChanged(LocalizedOption<MediaFilter> value)
    {
        if (!_initialized || value is null)
        {
            return;
        }

        _settings.MediaFilter = value.Value;
        _saveSettings();
        Reload();
    }

    // ---- Commands -------------------------------------------------------------------------------

    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (_ui is not null && await _ui.PickFolderAsync(Loc.Instance["PickBrowseFolder"]) is { } path)
        {
            NavigateTo(path);
        }
    }

    [RelayCommand(CanExecute = nameof(HasCurrentFolder))]
    private void PinCurrent()
    {
        TogglePin(CurrentFolder);
    }

    private bool HasCurrentFolder()
    {
        return CurrentFolder.Length > 0;
    }

    /// <summary>Pins a folder at the top of the tree, or unpins it when it is pinned.</summary>
    [RelayCommand]
    private void TogglePin(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var normalized = PathUtil.Normalize(path);
        var existing = _settings.FavoriteFolders.FindIndex(f => PathUtil.Comparer.Equals(PathUtil.Normalize(f), normalized));
        if (existing >= 0)
        {
            _settings.FavoriteFolders.RemoveAt(existing);
            _log.Add(Loc.Format("LogUnpinned", normalized));
        }
        else
        {
            _settings.FavoriteFolders.Add(normalized);
            _log.Add(Loc.Format("LogPinned", normalized));
        }

        _saveSettings();
        var current = CurrentFolder;
        BuildRoots();
        NavigateTo(current);
        OnPropertyChanged(nameof(IsCurrentFavorite));
    }

    [RelayCommand(CanExecute = nameof(HasCurrentFolder))]
    private void Refresh()
    {
        BuildRoots();
        NavigateTo(CurrentFolder);
        Reload();
    }

    /// <summary>Double-click: opens the file in the system's default application (a video in the player).</summary>
    [RelayCommand]
    private void Open(MediaItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (SystemOpener.Open(item.FullPath) is { } error)
        {
            _log.Add(Loc.Format("LogOpenFailed", item.FullPath, error));
        }
    }

    // ---- Internals ------------------------------------------------------------------------------

    private void BuildRoots()
    {
        Roots.Clear();
        foreach (var root in FolderRoots.Build(_settings.FavoriteFolders))
        {
            Roots.Add(new FolderNodeViewModel(root, _treeState));
        }
    }

    private void Load(string folder)
    {
        var generation = ++_loadGeneration;
        CurrentFolder = folder;
        _settings.BrowserFolder = folder;
        if (_initialized)
        {
            _saveSettings();
        }

        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        _thumbnailCts = new CancellationTokenSource();

        var videos = MediaTypes.ParseExtensions(_settings.VideoExtensions);
        var files = MediaFolder.List(folder, _settings.MediaFilter, videos);
        var items = MediaGrouping.Group(files, _settings.ShowRawJpgSeparately);
        if (generation != _loadGeneration)
        {
            return;
        }

        _all = [.. items.Select(i => new MediaItemViewModel(i))];
        _filterGeneration++;
        if (SmartFilter.IsActive && _index is not null)
        {
            ShowItems([]);
            _ = ApplyFilterAsync();
        }
        else
        {
            ShowItems(_all);
        }

        PinCurrentCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        if (_thumbnails is not null && _all.Count > 0)
        {
            var token = _thumbnailCts.Token;
            var snapshot = _all.ToList();
            _ = LoadThumbnailsAsync(snapshot, token);
        }
    }

    /// <summary>Reads the folder's facts (only changed files) and fills the camera and lens choices; the flyout calls it on opening.</summary>
    public async Task PrepareFilterAsync()
    {
        if (_index is null || _all.Count == 0)
        {
            return;
        }

        var generation = _filterGeneration;
        if (await UpdateIndexAsync() && generation == _filterGeneration)
        {
            SmartFilter.SetChoices(Facts());
        }
    }

    /// <summary>Facts of one file (read when new or changed); null without an index or when ExifTool fails.</summary>
    public async Task<PhotoFacts?> FactsAsync(string path)
    {
        if (_index is null)
        {
            return null;
        }

        try
        {
            await _index.UpdateAsync([path]);
            PrefetchFolder();
            return _index.Get(path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Add(Loc.Format("FltReadFailed", ex.Message));
            return null;
        }
    }

    private int _prefetchedGeneration = -1;

    /// <summary>
    /// After the first single-file read (info panel), reads the rest of the folder in one ExifTool call in the
    /// background, so clicking through the photos needs no further ExifTool start.
    /// </summary>
    private void PrefetchFolder()
    {
        if (_prefetchedGeneration == _loadGeneration || _all.Count < 2)
        {
            return;
        }

        _prefetchedGeneration = _loadGeneration;
        _ = UpdateIndexAsync();
    }

    /// <summary>Shows the items that pass the smart filter; reads metadata of new or changed files first.</summary>
    public async Task ApplyFilterAsync()
    {
        var generation = ++_filterGeneration;
        if (!SmartFilter.IsActive || _index is null)
        {
            ShowItems(_all);
            return;
        }

        IsReadingFacts = true;
        InfoText = Loc.Instance["FltReading"];
        var ok = await UpdateIndexAsync();
        if (generation != _filterGeneration)
        {
            return;
        }

        IsReadingFacts = false;
        if (!ok)
        {
            ShowItems(_all);
            return;
        }

        var filter = SmartFilter.Filter;
        SmartFilter.SetChoices(Facts());
        ShowItems([.. _all.Where(i => i.Paths.Any(p => _index.Get(p) is { } facts && filter.Matches(facts)))]);
    }

    private async Task<bool> UpdateIndexAsync()
    {
        try
        {
            await _index!.UpdateAsync([.. _all.SelectMany(i => i.Paths)]);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Add(Loc.Format("FltReadFailed", ex.Message));
            IsReadingFacts = false;
            return false;
        }
    }

    private IEnumerable<PhotoFacts> Facts()
    {
        return _all.SelectMany(i => i.Paths).Select(p => _index!.Get(p)).OfType<PhotoFacts>();
    }

    private void ShowItems(IReadOnlyList<MediaItemViewModel> items)
    {
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        Selection = [];
        UpdateInfo();
        ItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadThumbnailsAsync(IReadOnlyList<MediaItemViewModel> items, CancellationToken token)
    {
        try
        {
            await Task.Run(() => _thumbnails!.LoadAsync(items, token), token);
        }
        catch (OperationCanceledException) { }
    }

    private void UpdateInfo()
    {
        var files = Items.Sum(i => i.Item.Files.Count);
        InfoText = CurrentFolder.Length == 0
            ? Loc.Instance["BrowserPickFolder"]
            : Items.Count != _all.Count
                ? Loc.Format("FltShown", Items.Count, _all.Count)
                : files == Items.Count
                    ? Loc.Format("BrowserItems", Items.Count)
                    : Loc.Format("BrowserItemsFiles", Items.Count, files);
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        UpdateInfo();
        foreach (var root in Roots)
        {
            root.RefreshTexts();
        }
    }
}
