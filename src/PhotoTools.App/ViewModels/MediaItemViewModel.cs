using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoTools.Core.Media;

namespace PhotoTools.App.ViewModels;

/// <summary>One filmstrip entry (a file, or a raw file with its JPEG). Tools put their state on it (status line, unsaved mark).</summary>
public sealed partial class MediaItemViewModel : ObservableObject
{
    public MediaItemViewModel(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Item = item;
    }

    public MediaItem Item { get; }

    public string FullPath => Item.FullPath;

    public string Name => Item.Name;

    public MediaKind Kind => Item.Kind;

    public bool IsVideo => Item.Kind == MediaKind.Video;

    /// <summary>All files of the item (raw first, then its JPEG).</summary>
    public IEnumerable<string> Paths => Item.Paths;

    public string Badge => Item.Badge;

    public string ToolTip => string.Join(Environment.NewLine, Item.Paths);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumbnail), nameof(ShowPlaceholder))]
    public partial Bitmap? Thumbnail { get; set; }

    /// <summary>True once loading finished, with or without a thumbnail.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    public partial bool ThumbnailDone { get; set; }

    public bool HasThumbnail => Thumbnail is not null;

    /// <summary>The file type glyph shown when there is no thumbnail.</summary>
    public bool ShowPlaceholder => Thumbnail is null && ThumbnailDone;

    public string PlaceholderGlyph => IsVideo ? "▶" : "▣";

    /// <summary>Line under the name, set by the active tool (e.g. the position in the GPS tool).</summary>
    [ObservableProperty]
    public partial string ToolStatus { get; set; } = string.Empty;

    /// <summary>The active tool has an unsaved change for this item.</summary>
    [ObservableProperty]
    public partial bool IsUnsaved { get; set; }

    /// <summary>Small mark in the corner (e.g. a pin when the item has a position).</summary>
    [ObservableProperty]
    public partial string ToolMark { get; set; } = string.Empty;
}
