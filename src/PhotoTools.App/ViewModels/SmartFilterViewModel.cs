using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.Library;
using PhotoTools.Core.Metadata;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// The filmstrip's smart filter (rating, label, keyword, position, camera, lens). Shown as one button with a flyout above
/// the filmstrip; when a filter is active a short summary with a clear button stands next to it.
/// </summary>
public sealed partial class SmartFilterViewModel : ObservableObject
{
    private bool _updatingLists;

    public SmartFilterViewModel()
    {
        SelectedRating = Ratings[0];
        SelectedLabel = LabelChoices[0];
        SelectedPosition = Positions[0];
        Loc.Instance.CultureChanged += (_, _) => OnPropertyChanged(nameof(Summary));
    }

    /// <summary>Raised when the filter changed (not when only the camera and lens lists were refreshed).</summary>
    public event EventHandler? Changed;

    public static IReadOnlyList<LocalizedOption<int>> Ratings { get; } =
    [
        new(0, "FltRatingAny"),
        new(1, "FltRating1"),
        new(2, "FltRating2"),
        new(3, "FltRating3"),
        new(4, "FltRating4"),
        new(5, "FltRating5"),
    ];

    public static IReadOnlyList<LocalizedOption<ColorLabel?>> LabelChoices { get; } =
    [
        new(null, "FltLabelAny"),
        new(ColorLabel.None, "FltLabelNone"),
        new(ColorLabel.Red, "LabelRed"),
        new(ColorLabel.Yellow, "LabelYellow"),
        new(ColorLabel.Green, "LabelGreen"),
        new(ColorLabel.Blue, "LabelBlue"),
        new(ColorLabel.Purple, "LabelPurple"),
    ];

    public static IReadOnlyList<LocalizedOption<PositionFilter>> Positions { get; } =
    [
        new(PositionFilter.Any, "FltPositionAny"),
        new(PositionFilter.With, "FltPositionWith"),
        new(PositionFilter.Without, "FltPositionWithout"),
    ];

    [ObservableProperty]
    public partial LocalizedOption<int> SelectedRating { get; set; }

    [ObservableProperty]
    public partial LocalizedOption<ColorLabel?> SelectedLabel { get; set; }

    [ObservableProperty]
    public partial string Keyword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial LocalizedOption<PositionFilter> SelectedPosition { get; set; }

    /// <summary>Cameras in the current folder; the first entry ("— any —") clears the choice.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Cameras { get; set; } = [AnyChoice];

    [ObservableProperty]
    public partial string? SelectedCamera { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> Lenses { get; set; } = [AnyChoice];

    [ObservableProperty]
    public partial string? SelectedLens { get; set; }

    public PhotoFilter Filter => new()
    {
        MinRating = SelectedRating?.Value ?? 0,
        Label = SelectedLabel?.Value,
        Keyword = Keyword.Trim(),
        Position = SelectedPosition?.Value ?? PositionFilter.Any,
        Camera = SelectedCamera ?? string.Empty,
        Lens = SelectedLens ?? string.Empty,
    };

    public bool IsActive => Filter.IsActive;

    /// <summary>"★★★★+ · Red · „praha“ · Without position · Canon EOS R6".</summary>
    public string Summary
    {
        get
        {
            var filter = Filter;
            var parts = new List<string>();
            if (filter.MinRating > 0)
            {
                parts.Add(SelectedRating.Label);
            }

            if (filter.Label is not null)
            {
                parts.Add(SelectedLabel.Label);
            }

            if (filter.Keyword.Length > 0)
            {
                parts.Add($"„{filter.Keyword}“");
            }

            if (filter.Position != PositionFilter.Any)
            {
                parts.Add(SelectedPosition.Label);
            }

            parts.AddRange(((string[])[filter.Camera, filter.Lens]).Where(p => p.Length > 0));
            return string.Join(" · ", parts);
        }
    }

    /// <summary>Fills the camera and lens choices from the folder's facts; a chosen value stays even when missing.</summary>
    public void SetChoices(IEnumerable<PhotoFacts> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var list = facts.ToList();
        var camera = SelectedCamera;
        var lens = SelectedLens;
        _updatingLists = true;
        try
        {
            Cameras = Choices(list.Select(f => f.Camera), camera);
            Lenses = Choices(list.Select(f => f.Lens), lens);
            SelectedCamera = camera;
            SelectedLens = lens;
        }
        finally
        {
            _updatingLists = false;
        }
    }

    [RelayCommand(CanExecute = nameof(IsActive))]
    private void Clear()
    {
        _updatingLists = true;
        try
        {
            SelectedRating = Ratings[0];
            SelectedLabel = LabelChoices[0];
            Keyword = string.Empty;
            SelectedPosition = Positions[0];
            SelectedCamera = null;
            SelectedLens = null;
        }
        finally
        {
            _updatingLists = false;
        }

        Raise();
    }

    partial void OnSelectedRatingChanged(LocalizedOption<int> value) => Raise();

    partial void OnSelectedLabelChanged(LocalizedOption<ColorLabel?> value) => Raise();

    partial void OnKeywordChanged(string value) => Raise();

    partial void OnSelectedPositionChanged(LocalizedOption<PositionFilter> value) => Raise();

    partial void OnSelectedCameraChanged(string? value)
    {
        if (value == AnyChoice)
        {
            SelectedCamera = null;
            return;
        }

        Raise();
    }

    partial void OnSelectedLensChanged(string? value)
    {
        if (value == AnyChoice)
        {
            SelectedLens = null;
            return;
        }

        Raise();
    }

    private static string AnyChoice => Loc.Instance["FltAny"];

    private static string[] Choices(IEnumerable<string> values, string? keep)
    {
        var set = values.Append(keep ?? string.Empty).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase);
        return [AnyChoice, .. set];
    }

    private void Raise()
    {
        if (_updatingLists)
        {
            return;
        }

        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(Summary));
        ClearCommand.NotifyCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
