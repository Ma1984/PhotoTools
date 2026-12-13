using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using PhotoTools.App.ViewModels;
using PhotoTools.Core.Gps;

namespace PhotoTools.App.Views;

/// <summary>
/// GPS tool view. Drag and drop: selected files are dragged from the list (an in-process format carrying their paths)
/// or from the file manager (files), and dropped on the map at the pointer position.
/// </summary>
public sealed partial class GpsView : UserControl
{
    /// <summary>In-process drag format: newline separated file paths.</summary>
    private static readonly DataFormat<string> FilesFormat = DataFormat.CreateInProcessFormat<string>("PhotoTools.GpsFiles");

    private const double DragThreshold = 4;

    private PointerPressedEventArgs? _press;
    private Point _pressPoint;
    private ListBoxItem? _keepSelectionItem;
    private bool _dragging;
    private GpsViewModel? _subscribed;

    public GpsView()
    {
        InitializeComponent();
        FileList.AddHandler(PointerPressedEvent, OnListPointerPressed, RoutingStrategies.Tunnel);
        FileList.AddHandler(PointerMovedEvent, OnListPointerMoved, RoutingStrategies.Tunnel);
        FileList.AddHandler(PointerReleasedEvent, OnListPointerReleased, RoutingStrategies.Tunnel);
        FileList.SelectionChanged += (_, _) => ViewModel?.SetSelection(FileList.SelectedItems?.OfType<GpsFileViewModel>().ToList() ?? []);
        Map.AddHandler(DragDrop.DragOverEvent, OnMapDragOver);
        Map.AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.IsVisible = false);
        Map.AddHandler(DragDrop.DropEvent, OnMapDrop);
        Map.ViewportChanged += (_, _) => ViewModel?.OnViewportChanged(Map.Center.Latitude, Map.Center.Longitude, Map.ZoomLevel);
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

    // ---- Drag source: the file list -------------------------------------------------------------

    private void OnListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _press = null;
        _keepSelectionItem = null;
        if (!e.GetCurrentPoint(FileList).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (item is null)
        {
            return;
        }

        _press = e;
        _pressPoint = e.GetPosition(FileList);
        // Pressing an already selected item of a multi-selection must not collapse the selection, or several files
        // could never be dragged together. The click without drag selects just that item on release.
        if (item.IsSelected && e.KeyModifiers == KeyModifiers.None && FileList.SelectedItems?.Count > 1)
        {
            _keepSelectionItem = item;
            e.Handled = true;
        }
    }

    private async void OnListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_press is null || _dragging || ViewModel is not { } vm)
        {
            return;
        }

        var delta = e.GetPosition(FileList) - _pressPoint;
        if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
        {
            return;
        }

        var paths = vm.SelectedPaths;
        var press = _press;
        _press = null;
        _keepSelectionItem = null;
        if (paths.Count == 0)
        {
            return;
        }

        _dragging = true;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(FilesFormat, string.Join('\n', paths)));
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Link);
        }
        finally
        {
            _dragging = false;
            DropHint.IsVisible = false;
        }
    }

    private void OnListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_keepSelectionItem is { } item && !_dragging)
        {
            FileList.SelectedItems?.Clear();
            item.IsSelected = true;
        }

        _press = null;
        _keepSelectionItem = null;
    }

    // ---- Drop target: the map -------------------------------------------------------------------

    private void OnMapDragOver(object? sender, DragEventArgs e)
    {
        var accepted = e.DataTransfer.Contains(FilesFormat) || e.DataTransfer.Contains(DataFormat.File);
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
        if (e.DataTransfer.TryGetValue(FilesFormat) is { } text)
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
