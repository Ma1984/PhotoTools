using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoTools.App.Localization;
using PhotoTools.Core.Library;

namespace PhotoTools.App.ViewModels;

/// <summary>One line of the info panel.</summary>
public sealed record InfoRow(string Label, string Value, bool IsWarning = false);

/// <summary>A titled block of the info panel (date and time, location, camera, file).</summary>
public sealed record InfoGroup(string Title, IReadOnlyList<InfoRow> Rows);

/// <summary>
/// The panel on the right: a preview of the selected photo and its basic metadata (date and time zone, location, camera,
/// file). Read once per file through the browser's index; the tabs make it read again after they save.
/// </summary>
public sealed partial class InfoPanelViewModel : ObservableObject
{
    private readonly BrowserViewModel _browser;
    private int _generation;

    public InfoPanelViewModel(BrowserViewModel browser)
    {
        ArgumentNullException.ThrowIfNull(browser);
        _browser = browser;
        browser.SelectionChanged += (_, _) => _ = RefreshAsync();
        Loc.Instance.CultureChanged += (_, _) => _ = RefreshAsync();
        Title = Loc.Instance["InfoNoSelection"];
    }

    /// <summary>The file name, "3 selected" or the hint to select something.</summary>
    [ObservableProperty]
    public partial string Title { get; set; }

    /// <summary>The selected item (its thumbnail is the preview); null when not exactly one is selected.</summary>
    [ObservableProperty]
    public partial MediaItemViewModel? Item { get; set; }

    [ObservableProperty]
    public partial bool HasSingle { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<InfoGroup> Groups { get; set; } = [];

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>The path shown (one selected item), for tests.</summary>
    public string? CurrentPath { get; private set; }

    public async Task RefreshAsync()
    {
        var generation = ++_generation;
        var selection = _browser.Selection;
        var item = selection.Count == 1 ? selection[0] : null;
        CurrentPath = item?.FullPath;
        HasSingle = item is not null;
        Item = item;
        Title = selection.Count switch
        {
            0 => Loc.Instance["InfoNoSelection"],
            1 => selection[0].Name,
            _ => Loc.Format("InfoManySelected", selection.Count),
        };
        if (item is null)
        {
            Groups = [];
            return;
        }

        IsBusy = true;
        try
        {
            var facts = await _browser.FactsAsync(item.FullPath);
            if (generation == _generation)
            {
                Groups = BuildGroups(item.FullPath, facts);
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

    /// <summary>The blocks shown for a file; empty rows are left out, a missing zone or position is said so.</summary>
    public static IReadOnlyList<InfoGroup> BuildGroups(string path, PhotoFacts? facts)
    {
        var groups = new List<InfoGroup>();
        if (facts is not null)
        {
            var date = new List<InfoRow>();
            Add(date, "InfoTaken", FormatTaken(facts.Taken) + (facts.TakenIsUtc && facts.Taken.Length > 0 ? " (UTC)" : string.Empty));
            if (facts.Taken.Length > 0)
            {
                date.Add(facts.Offset is { } offset
                    ? new InfoRow(Loc.Instance["InfoZone"], offset)
                    : new InfoRow(Loc.Instance["InfoZone"], Loc.Instance["InfoZoneMissing"], IsWarning: true));
            }

            AddGroup(groups, "InfoGroupDate", date);

            var place = new List<InfoRow>();
            if (facts is { Latitude: { } lat, Longitude: { } lon })
            {
                place.Add(new InfoRow(Loc.Instance["InfoPosition"], string.Create(CultureInfo.InvariantCulture, $"{lat:0.######}, {lon:0.######}")));
                if (facts.Altitude is { } altitude)
                {
                    place.Add(new InfoRow(Loc.Instance["InfoAltitude"], altitude.ToString("0", Loc.Instance.Culture) + " m"));
                }
            }
            else
            {
                place.Add(new InfoRow(Loc.Instance["InfoPosition"], Loc.Instance["InfoNoPosition"], IsWarning: true));
            }

            AddGroup(groups, "InfoGroupPlace", place);

            var camera = new List<InfoRow>();
            Add(camera, "InfoCamera", facts.Camera);
            Add(camera, "InfoLens", facts.Lens);
            Add(camera, "InfoExposure", facts.ExposureSummary);
            AddGroup(groups, "InfoGroupCamera", camera);
        }

        var file = new List<InfoRow>();
        if (facts is not null)
        {
            Add(file, "InfoDimensions", facts.Dimensions.Replace("x", " × ", StringComparison.Ordinal));
            Add(file, "InfoDuration", facts.Duration);
        }

        var info = new FileInfo(path);
        if (info.Exists)
        {
            Add(file, "InfoFile", $"{Path.GetExtension(path).TrimStart('.').ToUpperInvariant()} · {FormatSize(info.Length)}");
        }

        if (facts?.Error is { Length: > 0 } error)
        {
            file.Add(new InfoRow(Loc.Instance["InfoError"], error, IsWarning: true));
        }

        AddGroup(groups, "InfoGroupFile", file);
        return groups;

        static void Add(List<InfoRow> rows, string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                rows.Add(new InfoRow(Loc.Instance[key], value));
            }
        }

        static void AddGroup(List<InfoGroup> groups, string key, List<InfoRow> rows)
        {
            if (rows.Count > 0)
            {
                groups.Add(new InfoGroup(Loc.Instance[key], rows));
            }
        }
    }

    /// <summary>"2026:09:14 18:42:07" in the UI culture's date and time format.</summary>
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
}
