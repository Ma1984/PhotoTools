using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Metadata;

namespace PhotoTools.App.ViewModels;

/// <summary>What Ctrl+Shift+C copied from one item.</summary>
/// <param name="Source">The item's name.</param>
/// <param name="Position">GPS position, if any.</param>
/// <param name="Rating">Rating ("" = none).</param>
/// <param name="Label">Color label ("" = none).</param>
/// <param name="Keywords">Keyword paths.</param>
/// <param name="Title">Title ("" = none).</param>
/// <param name="Caption">Caption ("" = none).</param>
public sealed record MetadataClip(string Source, GeoPoint? Position, string Rating, string Label, IReadOnlySet<string> Keywords, string Title = "", string Caption = "");

/// <summary>
/// Copy and paste of location and metadata between items (Ctrl+Shift+C on one item, Ctrl+Shift+V on the selection).
/// Pasting does not write anything: the values become unsaved changes of the GPS, rating and keywords tools, which are
/// saved there (Ctrl+S) with their usual confirmation. Keywords are added to the ones the files already have.
/// </summary>
public sealed partial class MetadataClipboard : ObservableObject
{
    private readonly BrowserViewModel _browser;
    private readonly GpsViewModel _gps;
    private readonly RatingViewModel _rating;
    private readonly KeywordsViewModel _keywords;
    private readonly LogViewModel _log;

    public MetadataClipboard(BrowserViewModel browser, GpsViewModel gps, RatingViewModel rating, KeywordsViewModel keywords, LogViewModel log)
    {
        _browser = browser;
        _gps = gps;
        _rating = rating;
        _keywords = keywords;
        _log = log;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClip), nameof(ClipText))]
    public partial MetadataClip? Clip { get; set; }

    public bool HasClip => Clip is not null;

    /// <summary>One line describing the copied values.</summary>
    public string ClipText => Clip is { } clip ? Describe(clip) : string.Empty;

    [ObservableProperty]
    public partial bool IsPasting { get; set; }

    [ObservableProperty]
    public partial bool PasteLocation { get; set; }

    [ObservableProperty]
    public partial bool PasteRating { get; set; }

    [ObservableProperty]
    public partial bool PasteLabel { get; set; }

    [ObservableProperty]
    public partial bool PasteKeywords { get; set; }

    [ObservableProperty]
    public partial bool PasteText { get; set; }

    [ObservableProperty]
    public partial string PasteTargetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Last result, also written to the log (status bar).</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>Ctrl+Shift+C: copies the values of the one selected item.</summary>
    [RelayCommand]
    private async Task CopyAsync()
    {
        if (_browser.Selection.Count != 1)
        {
            Report(Loc.Instance["ClipSelectOne"]);
            return;
        }

        var item = _browser.Selection[0];
        IReadOnlyList<string> paths = [.. item.Paths];
        IsBusy = true;
        try
        {
            await _gps.EnsureReadAsync(paths);
            await _rating.EnsureReadAsync(paths);
            await _keywords.EnsureReadAsync(paths);
            Clip = new MetadataClip(
                item.Name,
                paths.Select(_gps.EffectivePosition).FirstOrDefault(p => p is not null),
                paths.Select(p => _rating.Effective(p, MetadataField.Rating)).FirstOrDefault(v => v.Length > 0) ?? string.Empty,
                paths.Select(p => _rating.Effective(p, MetadataField.Label)).FirstOrDefault(v => v.Length > 0) ?? string.Empty,
                paths.SelectMany(_keywords.Effective).ToHashSet(StringComparer.Ordinal),
                paths.Select(p => _rating.Effective(p, MetadataField.Title)).FirstOrDefault(v => v.Length > 0) ?? string.Empty,
                paths.Select(p => _rating.Effective(p, MetadataField.Caption)).FirstOrDefault(v => v.Length > 0) ?? string.Empty);
            Report(Loc.Format("ClipCopied", ClipText));
        }
        catch (ExifToolNotFoundException ex) { Report(Loc.Format("LogExifToolNotFound", ex.Message)); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { Report(Loc.Format("LogError", ex.Message)); }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Ctrl+Shift+V: asks which values to paste into the selection.</summary>
    [RelayCommand]
    private void Paste()
    {
        if (Clip is not { } clip)
        {
            Report(Loc.Instance["ClipEmpty"]);
            return;
        }

        if (_browser.Selection.Count == 0)
        {
            Report(Loc.Instance["ClipSelectTargets"]);
            return;
        }

        PasteLocation = clip.Position is not null;
        PasteRating = clip.Rating.Length > 0;
        PasteLabel = clip.Label.Length > 0;
        PasteKeywords = clip.Keywords.Count > 0;
        PasteText = false;
        PasteTargetText = Loc.Format("ClipPasteTarget", _browser.Selection.Count, clip.Source);
        IsPasting = true;
    }

    [RelayCommand]
    private void CancelPaste()
    {
        IsPasting = false;
    }

    /// <summary>Puts the checked values on the selection as unsaved changes.</summary>
    [RelayCommand]
    private async Task ConfirmPasteAsync()
    {
        IsPasting = false;
        if (Clip is not { } clip)
        {
            return;
        }

        var targets = _browser.Selection.SelectMany(i => i.Paths).ToList();
        var tools = new List<string>();
        IsBusy = true;
        try
        {
            if (PasteLocation && clip.Position is { } point)
            {
                await _gps.EnsureReadAsync(targets);
                if (_gps.AssignPosition(targets, point) > 0)
                {
                    tools.Add(Loc.Instance["ToolGps"]);
                }
            }

            if (PasteRating || PasteLabel || PasteText)
            {
                await _rating.EnsureReadAsync(targets);
                var changed = (PasteRating ? _rating.SetValue(targets, MetadataField.Rating, clip.Rating) : 0)
                    + (PasteLabel ? _rating.SetValue(targets, MetadataField.Label, clip.Label) : 0)
                    + (PasteText ? _rating.SetValue(targets, MetadataField.Title, clip.Title) + _rating.SetValue(targets, MetadataField.Caption, clip.Caption) : 0);
                if (changed > 0)
                {
                    tools.Add(Loc.Instance["ToolRating"]);
                }
            }

            if (PasteKeywords && clip.Keywords.Count > 0)
            {
                await _keywords.EnsureReadAsync(targets);
                if (_keywords.AddKeywords(targets, clip.Keywords) > 0)
                {
                    tools.Add(Loc.Instance["ToolKeywords"]);
                }
            }

            Report(tools.Count == 0
                ? Loc.Instance["ClipNothingChanged"]
                : Loc.Format("ClipPasted", _browser.Selection.Count, string.Join(", ", tools)));
        }
        catch (ExifToolNotFoundException ex) { Report(Loc.Format("LogExifToolNotFound", ex.Message)); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { Report(Loc.Format("LogError", ex.Message)); }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Describe(MetadataClip clip)
    {
        var parts = new List<string> { clip.Source };
        if (clip.Position is { } point)
        {
            parts.Add("📍 " + point);
        }

        if (MetadataValues.Stars(clip.Rating) is { Length: > 0 } stars)
        {
            parts.Add(stars);
        }

        if (clip.Label.Length > 0)
        {
            parts.Add(RatingViewModel.LabelName(clip.Label));
        }

        if (clip.Keywords.Count > 0)
        {
            parts.Add(Loc.Format("ClipKeywordCount", clip.Keywords.Count));
        }

        if (clip.Title.Length > 0)
        {
            parts.Add($"„{clip.Title}“");
        }

        return string.Join(" · ", parts);
    }

    private void Report(string text)
    {
        StatusText = text;
        _log.Add(text);
    }
}
