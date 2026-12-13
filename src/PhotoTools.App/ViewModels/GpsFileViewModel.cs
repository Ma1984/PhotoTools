using CommunityToolkit.Mvvm.ComponentModel;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Media;

namespace PhotoTools.App.ViewModels;

/// <summary>One file in the GPS mode file list.</summary>
public sealed partial class GpsFileViewModel : ObservableObject
{
    public GpsFileViewModel(MediaFile file, bool canWrite)
    {
        ArgumentNullException.ThrowIfNull(file);
        FullPath = file.FullPath;
        Name = file.Name;
        Kind = file.Kind;
        CanWrite = canWrite;
    }

    public string FullPath { get; }

    public string Name { get; }

    public MediaKind Kind { get; }

    public bool CanWrite { get; }

    /// <summary>Short type badge: photo, RAW (sidecar) or video.</summary>
    public string KindLabel => Kind switch
    {
        MediaKind.Raw => "RAW",
        MediaKind.Video => "VIDEO",
        _ => "PHOTO",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText), nameof(HasPosition))]
    public partial GeoPoint? Saved { get; set; }

    [ObservableProperty]
    public partial GpsSource Source { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText), nameof(HasPosition), nameof(IsPending))]
    public partial GeoPoint? Pending { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    public partial bool IsRead { get; set; }

    public bool IsPending => Pending is not null;

    public bool HasPosition => (Pending ?? Saved) is not null;

    /// <summary>"● 50.087465, 14.421253" for unsaved, the saved position otherwise, or why there is none.</summary>
    public string PositionText
    {
        get
        {
            if (Pending is { } pending)
            {
                return $"● {pending}";
            }

            if (!CanWrite)
            {
                return Saved is { } readOnly ? $"{readOnly} (read-only format)" : "read-only format";
            }

            if (Saved is { } saved)
            {
                return Source == GpsSource.Sidecar ? $"{saved} (sidecar)" : saved.ToString();
            }

            return IsRead ? "no position" : "…";
        }
    }
}
