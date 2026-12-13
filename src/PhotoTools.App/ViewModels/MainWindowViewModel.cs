using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.Core.Address;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Library;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The shell: tool switch, browser (folder tree and filmstrip) shared by the tools, settings and log windows, status bar.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly bool _initialized;
    private IUiServices? _ui;

    public MainWindowViewModel()
        : this(new SettingsStore(), new AppearanceService(), new ThumbnailLoader())
    {
    }

    /// <summary>Creates the shell from the settings in <paramref name="store"/>.</summary>
    /// <param name="store">Settings file.</param>
    /// <param name="appearance">Applies language and theme (a fake in tests).</param>
    /// <param name="thumbnails">Null: no thumbnails (tests).</param>
    public MainWindowViewModel(SettingsStore store, IAppearance? appearance = null, ThumbnailLoader? thumbnails = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _settings = store.Load();
        appearance ??= new AppearanceService();

        // Language first, so every text below is created in the right language.
        appearance.ApplyLanguage(_settings.Language);
        appearance.ApplyTheme(_settings.Theme);

        Log = new LogViewModel();
        Settings = new SettingsViewModel(_settings, SaveSettings, appearance) { SettingsFile = store.FilePath };
        Settings.Changed += OnSettingsChanged;
        thumbnails?.UseExifTool(() => _settings.ExifToolPath);
        var zones = new TreeState(_settings.FolderZones, []);
        var index = new PhotoIndex((files, ct) => PhotoFactsReader.ReadAsync(new ExifToolRunner(_settings.ExifToolPath), files, cancellationToken: ct));
        Browser = new BrowserViewModel(_settings, SaveSettings, Log, thumbnails, zones, index);
        Info = new InfoPanelViewModel(Browser, _settings, SaveSettings, (path, ct) => FileDetails.ReadAsync(new ExifToolRunner(_settings.ExifToolPath), path, ct));
        Browser.ItemsChanged += (_, _) => SelectedTool?.Tool.OnItemsChanged(Browser.Items);
        Browser.SelectionChanged += (_, _) => SelectedTool?.Tool.OnSelectionChanged(Browser.Selection);

        TimeZone = new TimeZoneToolViewModel(_settings, SaveSettings, Log, zones, () => Browser.CurrentFolder);
        Gps = new GpsViewModel(_settings, Log);
        Gps.SelectItemsRequested += (_, items) => Browser.RequestSelection(items);
        TimeShift = new TimeShiftToolViewModel(_settings, Log, () => Browser.CurrentFolder);
        Keywords = new KeywordsViewModel(_settings, SaveSettings, Log);
        Rating = new RatingViewModel(_settings, Log, SaveSettings);
        Backups = new BackupsViewModel(_settings, Log, () => Browser.CurrentFolder);
        Updates = new UpdatesViewModel(_settings, SaveSettings, Log);
        Settings.Updates = Updates;
        Clipboard = new MetadataClipboard(Browser, Gps, Rating, Keywords, Log);
        Import = new ImportViewModel(_settings, SaveSettings, Log, zones, () => Browser.CurrentFolder, Browser.NavigateTo);
        Checks = new ChecksViewModel(_settings, Log, () => Browser.CurrentFolder);
        Checks.SelectFilesRequested += (_, files) => SelectFiles(files);
        Duplicates = new DuplicatesViewModel(_settings, Log, () => Browser.CurrentFolder);
        Duplicates.SelectFilesRequested += (_, files) => SelectFiles(files);
        Address = new AddressToolViewModel(_settings, SaveSettings, Log, new AddressCache(Path.Combine(Path.GetDirectoryName(store.FilePath)!, "AddressCache.json")));
        Tools =
        [
            new ToolEntry(Import),
            new ToolEntry(Gps),
            new ToolEntry(TimeZone),
            new ToolEntry(TimeShift),
            new ToolEntry(Keywords),
            new ToolEntry(Rating),
            new ToolEntry(Address),
            new ToolEntry(Checks),
            new ToolEntry(Duplicates),
            new ToolEntry(Backups),
        ];
        SelectedTool = Tools.FirstOrDefault(t => t.Tool.Id == _settings.SelectedToolId) ?? Tools[0];
        Tour = new TourViewModel(_settings, SaveSettings, SelectToolById, () => SelectedTool?.Tool.Id);
        _initialized = true;
        Log.Add(Loc.Format("LogSettingsFile", _store.FilePath));
    }

    public LogViewModel Log { get; }

    public SettingsViewModel Settings { get; }

    public BrowserViewModel Browser { get; }

    /// <summary>The guided tour (F1, "?" button, once at the first start).</summary>
    public TourViewModel Tour { get; }

    /// <summary>Switches to a tool by id; false when unknown.</summary>
    public bool SelectToolById(string id)
    {
        var entry = Tools.FirstOrDefault(t => t.Tool.Id == id);
        if (entry is null)
        {
            return false;
        }

        SelectedTool = entry;
        return SelectedTool == entry;
    }

    /// <summary>The info panel under the folder tree.</summary>
    public InfoPanelViewModel Info { get; }

    public GpsViewModel Gps { get; }

    public TimeZoneToolViewModel TimeZone { get; }

    public TimeShiftToolViewModel TimeShift { get; }

    public KeywordsViewModel Keywords { get; }

    public RatingViewModel Rating { get; }

    public AddressToolViewModel Address { get; }

    public BackupsViewModel Backups { get; }

    public DuplicatesViewModel Duplicates { get; }

    public ImportViewModel Import { get; }

    /// <summary>Update check against the GitHub releases.</summary>
    public UpdatesViewModel Updates { get; }

    public ChecksViewModel Checks { get; }

    /// <summary>Selects the filmstrip items holding these files (a tool's list row was clicked).</summary>
    private void SelectFiles(IReadOnlyList<string> files)
    {
        var set = new HashSet<string>(files, PhotoTools.Core.Files.PathUtil.Comparer);
        Browser.RequestSelection([.. Browser.Items.Where(i => i.Paths.Any(set.Contains))]);
    }

    /// <summary>Copy and paste of location and metadata (Ctrl+Shift+C / Ctrl+Shift+V).</summary>
    public MetadataClipboard Clipboard { get; }

    public IReadOnlyList<ToolEntry> Tools { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBrowser), nameof(CurrentTool))]
    public partial ToolEntry? SelectedTool { get; set; }

    /// <summary>The active tool's view model (the content area picks its view by type).</summary>
    public object? CurrentTool => SelectedTool?.Tool;

    public bool ShowBrowser => SelectedTool?.Tool.UsesBrowser ?? true;

    /// <summary>Raised to open the settings window.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Raised to show or hide the log window.</summary>
    public event EventHandler? LogRequested;

    public void AttachUi(IUiServices ui)
    {
        _ui = ui;
        Settings.AttachUi(ui);
        Browser.AttachUi(ui);
        Gps.AttachUi(ui);
        TimeZone.AttachUi(ui);
        TimeShift.AttachUi(ui);
        Keywords.AttachUi(ui);
        Rating.AttachUi(ui);
        Import.AttachUi(ui);
        Address.AttachUi(ui);
    }

    /// <summary>A plain key press outside text boxes: the active tool may use it (rating digits).</summary>
    public bool HandleToolKey(char key)
    {
        return SelectedTool?.Tool is IKeyTool tool && tool.HandleKey(key);
    }

    public void Dispose()
    {
        Browser.Dispose();
        Settings.Dispose();
        foreach (var tool in Tools)
        {
            tool.Tool.Dispose();
        }
    }

    partial void OnSelectedToolChanged(ToolEntry? oldValue, ToolEntry? newValue)
    {
        oldValue?.Tool.Deactivate();
        if (newValue is null)
        {
            return;
        }

        foreach (var item in Browser.Items)
        {
            item.ToolStatus = string.Empty;
            item.ToolMark = string.Empty;
            item.IsUnsaved = false;
        }

        newValue.Tool.Activate(Browser.Items, Browser.Selection);
        _settings.SelectedToolId = newValue.Tool.Id;
        if (_initialized)
        {
            SaveSettings();
        }
    }

    /// <summary>Ctrl+S: the active tool asks for confirmation, then writes.</summary>
    [RelayCommand]
    private void SaveShortcut()
    {
        SelectedTool?.Tool.RequestSave();
    }

    [RelayCommand]
    private void OpenSettings()
    {
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleLog()
    {
        LogRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called by the view when a folder or file is dropped on the window outside the map.</summary>
    public void DropFolder(string path)
    {
        Browser.NavigateTo(path);
    }

    /// <summary>True when some tool holds unsaved changes (the window asks before closing).</summary>
    public bool HasUnsavedChanges => Tools.Any(t => t.Tool.HasUnsavedChanges);

    /// <summary>The window was asked to close with unsaved changes; a banner asks what to do.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingClose { get; set; }

    [RelayCommand]
    private void CancelClose()
    {
        IsConfirmingClose = false;
    }

    /// <summary>Filmstrip height in pixels, restored at the next start.</summary>
    public double FilmstripHeight
    {
        get => Math.Clamp(_settings.FilmstripHeight, 110, 600);
        set => _settings.FilmstripHeight = Math.Clamp(value, 110, 600);
    }

    private void OnSettingsChanged(object? sender, SettingsArea area)
    {
        if (area == SettingsArea.Browser)
        {
            Browser.Reload();
        }

        foreach (var tool in Tools)
        {
            tool.Tool.OnSettingsChanged();
        }
    }

    public void SaveSettings()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (IOException ex) { Log?.Add(Loc.Format("LogSaveFailed", ex.Message)); }
        catch (UnauthorizedAccessException ex) { Log?.Add(Loc.Format("LogSaveFailed", ex.Message)); }
    }
}

/// <summary>An entry of the tool switch.</summary>
public sealed class ToolEntry : LocalizedOption
{
    public ToolEntry(ITool tool)
        : base(tool.TitleKey)
    {
        Tool = tool;
        if (tool is System.ComponentModel.INotifyPropertyChanged notify)
        {
            notify.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ITool.HasUnsavedChanges))
                {
                    RaisePropertyChanged(nameof(HasUnsavedChanges));
                }
            };
        }
    }

    public ITool Tool { get; }

    /// <summary>The tab shows a dot while the tool holds unsaved changes.</summary>
    public bool HasUnsavedChanges => Tool.HasUnsavedChanges;
}
