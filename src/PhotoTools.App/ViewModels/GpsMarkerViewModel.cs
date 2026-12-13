using MapControl;

namespace PhotoTools.App.ViewModels;

/// <summary>A pin on the map: one position shared by one or more files of the current folder.</summary>
public sealed class GpsMarkerViewModel
{
    public GpsMarkerViewModel(Location location, string label, string toolTip, bool isPending, bool isSelected, IReadOnlyList<MediaItemViewModel>? items = null)
    {
        Location = location;
        Label = label;
        ToolTip = toolTip;
        IsPending = isPending;
        IsSelected = isSelected;
        Items = items ?? [];
    }

    /// <summary>The filmstrip items under the pin.</summary>
    public IReadOnlyList<MediaItemViewModel> Items { get; }

    public Location Location { get; }

    /// <summary>File count shown on the pin.</summary>
    public string Label { get; }

    /// <summary>File names under the pin.</summary>
    public string ToolTip { get; }

    /// <summary>Unsaved position (drawn in the accent color).</summary>
    public bool IsPending { get; }

    /// <summary>At least one of its files is selected in the list.</summary>
    public bool IsSelected { get; }
}
