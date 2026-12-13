using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.Library;
using PhotoTools.Core.Metadata;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>One line of the info panel.</summary>
public sealed record InfoRow(string Label, string Value);

/// <summary>
/// The collapsible info panel under the folder tree: camera, lens, exposure, date, rating and keywords of the selected
/// photo, and on request every tag ExifTool knows (with a search box). Reads nothing while collapsed.
/// </summary>
public sealed partial class InfoPanelViewModel : ObservableObject
{
    private readonly BrowserViewModel _browser;
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<DetailTag>>> _readDetails;
    private IReadOnlyList<DetailTag> _allTags = [];
    private int _generation;

    /// <param name="browser">Gives the selection and the cached facts.</param>
    /// <param name="settings">Keeps whether the panel is open.</param>
    /// <param name="saveSettings">Saves the settings.</param>
    /// <param name="readDetails">Reads every tag of a file (ExifTool in the app, a fake in tests).</param>
    public InfoPanelViewModel(BrowserViewModel browser, AppSettings settings, Action saveSettings, Func<string, CancellationToken, Task<IReadOnlyList<DetailTag>>> readDetails)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(readDetails);
        _browser = browser;
        _settings = settings;
        _saveSettings = saveSettings;
        _readDetails = readDetails;
        IsExpanded = settings.InfoPanelExpanded;
        browser.SelectionChanged += (_, _) => _ = RefreshAsync();
        Loc.Instance.CultureChanged += (_, _) => _ = RefreshAsync();
        Title = Loc.Instance["InfoNoSelection"];
    }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; }

    public ObservableCollection<InfoRow> Rows { get; } = [];

    /// <summary>The "all metadata" list is open.</summary>
    [ObservableProperty]
    public partial bool ShowAll { get; set; }

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    public ObservableCollection<DetailTag> Tags { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleAllCommand))]
    public partial string? CurrentPath { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Re-reads the panel for the current selection (the selection event calls it).</summary>
    public async Task RefreshAsync()
    {
        var generation = ++_generation;
        var selection = _browser.Selection;
        Rows.Clear();
        Tags.Clear();
        _allTags = [];
        CurrentPath = selection.Count == 1 ? selection[0].FullPath : null;
        Title = selection.Count switch
        {
            0 => Loc.Instance["InfoNoSelection"],
            1 => selection[0].Name,
            _ => Loc.Format("InfoManySelected", selection.Count),
        };
        if (!IsExpanded || CurrentPath is not { } path)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var facts = await _browser.FactsAsync(path);
            if (generation != _generation)
            {
                return;
            }

            foreach (var row in BuildRows(path, facts))
            {
                Rows.Add(row);
            }

            if (ShowAll)
            {
                await LoadTagsAsync(path, generation);
            }
        }
        finally
        {
            if (generation == _generation)
            {
                IsBusy = false;
            }
        }
    }

    /// <summary>The panel's lines; empty values are left out.</summary>
    public static IReadOnlyList<InfoRow> BuildRows(string path, PhotoFacts? facts)
    {
        var rows = new List<InfoRow>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                rows.Add(new InfoRow(Loc.Instance[key], value));
            }
        }

        if (facts is not null)
        {
            Add("InfoTaken", FormatTaken(facts.Taken));
            Add("InfoCamera", facts.Camera);
            Add("InfoLens", facts.Lens);
            Add("InfoExposure", facts.ExposureSummary);
            Add("InfoDimensions", facts.Dimensions.Replace("x", " × ", StringComparison.Ordinal));
            var label = facts.Color == ColorLabel.None ? facts.Label : Loc.Instance["Label" + facts.Color];
            Add("InfoRating", string.Join("  ", ((string[])[MetadataValues.Stars(facts.Rating.ToString(CultureInfo.InvariantCulture)), label]).Where(v => v.Length > 0)));
            Add("InfoKeywords", string.Join(", ", facts.Keywords
                .Select(k => k[(k.LastIndexOf('|') + 1)..]).Distinct(StringComparer.OrdinalIgnoreCase)));
            Add("InfoPosition", Loc.Instance[facts.HasPosition ? "InfoYes" : "InfoNo"]);
        }

        var file = new FileInfo(path);
        if (file.Exists)
        {
            Add("InfoFile", $"{Path.GetExtension(path).TrimStart('.').ToUpperInvariant()} · {FormatSize(file.Length)}");
        }

        return rows;
    }

    public static string FormatTaken(string exif)
    {
        return DateTime.TryParseExact(exif.Length >= 19 ? exif[..19] : exif, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value.ToString("G", Loc.Instance.Culture)
            : exif;
    }

    public static string FormatSize(long bytes)
    {
        var culture = Loc.Instance.Culture;
        return bytes switch
        {
            >= 1024 * 1024 => (bytes / 1024d / 1024d).ToString("0.0", culture) + " MB",
            >= 1024 => (bytes / 1024d).ToString("0", culture) + " kB",
            _ => bytes.ToString(culture) + " B",
        };
    }

    [RelayCommand(CanExecute = nameof(CanToggleAll))]
    private async Task ToggleAllAsync()
    {
        ShowAll = !ShowAll;
        if (ShowAll && CurrentPath is { } path && _allTags.Count == 0)
        {
            await LoadTagsAsync(path, _generation);
        }
    }

    private bool CanToggleAll() => CurrentPath is not null;

    private async Task LoadTagsAsync(string path, int generation)
    {
        IReadOnlyList<DetailTag> tags;
        try
        {
            tags = await _readDetails(path, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            tags = [new DetailTag(string.Empty, Loc.Instance["InfoError"], ex.Message)];
        }

        if (generation != _generation)
        {
            return;
        }

        _allTags = tags;
        ApplySearch();
    }

    partial void OnSearchChanged(string value) => ApplySearch();

    partial void OnIsExpandedChanged(bool value)
    {
        if (_settings.InfoPanelExpanded != value)
        {
            _settings.InfoPanelExpanded = value;
            _saveSettings();
        }

        if (value)
        {
            _ = RefreshAsync();
        }
    }

    private void ApplySearch()
    {
        Tags.Clear();
        var search = Search.Trim();
        foreach (var tag in _allTags)
        {
            if (search.Length == 0 || PhotoFilter.ContainsLoose(tag.Name, search) || PhotoFilter.ContainsLoose(tag.Value, search)
                || PhotoFilter.ContainsLoose(tag.Group, search))
            {
                Tags.Add(tag);
            }
        }
    }
}
