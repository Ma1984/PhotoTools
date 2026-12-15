using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using PhotoTools.App.ViewModels;
using PhotoTools.Core.Gps;

namespace PhotoTools.App.Views;

/// <summary>
/// Location tab view. A right click places the selection. Drop target: items dragged from the filmstrip (in-process format with their paths) or files from the
/// file manager, dropped on the map at the pointer position.
/// </summary>
public sealed partial class GpsView : UserControl
{
    private GpsViewModel? _subscribed;

    public GpsView()
    {
        InitializeComponent();
        Map.AddHandler(DragDrop.DragOverEvent, OnMapDragOver);
        Map.AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.IsVisible = false);
        Map.AddHandler(DragDrop.DropEvent, OnMapDrop);
        MarkerLayer.SelectionChanged += (_, _) => ViewModel?.SelectMarker(MarkerLayer.SelectedItem as GpsMarkerViewModel);
        Map.ViewportChanged += (_, _) => ViewModel?.OnViewportChanged(Map.Center.Latitude, Map.Center.Longitude, Map.ZoomLevel);
        Map.AddHandler(PointerPressedEvent, OnMapPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>A right click on the map places the selected files there.</summary>
    private void OnMapPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } vm || !e.GetCurrentPoint(Map).Properties.IsRightButtonPressed)
        {
            return;
        }

        var location = Map.ViewToLocation(e.GetPosition(Map));
        if (location is not null && location.Latitude is >= -90 and <= 90)
        {
            vm.PlaceSelection(new GeoPoint(location.Latitude, location.Longitude));
            e.Handled = true;
        }
    }

    private GpsViewModel? ViewModel => DataContext as GpsViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_subscribed is not null)
        {
            _subscribed.MoveRequested -= OnMoveRequested;
        }

        _subscribed = ViewModel;
        if (_subscribed is { } vm)
        {
            vm.MoveRequested += OnMoveRequested;
            Map.Center = vm.InitialCenter;
            Map.ZoomLevel = vm.InitialZoom;
        }
    }

    private void OnMoveRequested(object? sender, MapMoveRequest request)
    {
        if (request.Bounds is { } bounds)
        {
            Map.ZoomToBounds(bounds);
            return;
        }

        if (request.Center is { } center)
        {
            Map.TargetCenter = center;
        }

        if (request.Zoom is { } zoom)
        {
            Map.TargetZoomLevel = Math.Max(Map.ZoomLevel, zoom);
        }
    }

    private void OnMapDragOver(object? sender, DragEventArgs e)
    {
        var accepted = e.DataTransfer.Contains(DragFormats.Files) || e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = accepted ? DragDropEffects.Link : DragDropEffects.None;
        DropHint.IsVisible = accepted;
        e.Handled = true;
    }

    private void OnMapDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        DropHint.IsVisible = false;
        if (ViewModel is not { } vm)
        {
            return;
        }

        string[] paths;
        if (e.DataTransfer.TryGetValue(DragFormats.Files) is { } text)
        {
            paths = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        else
        {
            paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().Where(File.Exists).ToArray() ?? [];
        }

        if (paths.Length == 0)
        {
            return;
        }

        var location = Map.ViewToLocation(e.GetPosition(Map));
        if (location is null || location.Latitude is < -90 or > 90)
        {
            return;
        }

        vm.AssignPosition(paths, new GeoPoint(location.Latitude, location.Longitude));
    }
}
