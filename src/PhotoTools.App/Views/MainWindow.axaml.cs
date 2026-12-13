using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;

namespace PhotoTools.App.Views;

/// <summary>
/// The shell window. Code-behind handles what XAML cannot: dragging filmstrip items (to the map), double-click to open,
/// the filmstrip size, hiding the browser for tools that bring their own tree, and the settings/log windows.
/// </summary>
public sealed partial class MainWindow : Window, IUiServices
{
    private const double DragThreshold = 4;

    private PointerPressedEventArgs? _press;
    private Point _pressPoint;
    private ListBoxItem? _keepSelectionItem;
    private bool _dragging;
    private bool _closeConfirmed;
    private bool _syncingSelection;
    private MainWindowViewModel? _subscribed;
    private LogWindow? _logWindow;
    private SettingsWindow? _settingsWindow;

    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(KeyDownEvent, OnToolKeyDown, RoutingStrategies.Bubble);
        Filmstrip.AddHandler(PointerPressedEvent, OnFilmstripPointerPressed, RoutingStrategies.Tunnel);
        Filmstrip.AddHandler(PointerMovedEvent, OnFilmstripPointerMoved, RoutingStrategies.Tunnel);
        Filmstrip.AddHandler(PointerReleasedEvent, OnFilmstripPointerReleased, RoutingStrategies.Tunnel);
        Filmstrip.DoubleTapped += OnFilmstripDoubleTapped;
        ((Avalonia.Controls.Primitives.PopupFlyoutBase)SmartFilterButton.Flyout!).Opening += (_, _) => _ = ViewModel?.Browser.PrepareFilterAsync();
        Filmstrip.SelectionChanged += (_, _) =>
        {
            if (!_syncingSelection)
            {
                ViewModel?.Browser.SetSelection(Filmstrip.SelectedItems?.OfType<MediaItemViewModel>().ToList() ?? []);
            }
        };
        TourLayer.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
            {
                PlaceTour();
            }
        };
        FilmstripPane.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty && ViewModel is { } vm)
            {
                vm.Browser.FitThumbnails(FilmstripPane.Bounds.Height);
            }
        };
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    private void OnTourStepChanged(object? sender, EventArgs e)
    {
        // After the tool switch has its layout.
        Avalonia.Threading.Dispatcher.UIThread.Post(PlaceTour, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The control a tour step talks about, by x:Name (only a visible one).</summary>
    public Control? FindTourTarget(string? name)
    {
        return name is null ? null : this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
    }

    /// <summary>Puts the outline around the step's control and the card next to it, inside the window.</summary>
    public void PlaceTour()
    {
        if (ViewModel?.Tour is not { IsActive: true } tour)
        {
            return;
        }

        var area = TourLayer.Bounds.Size;
        TourCard.Measure(Size.Infinity);
        var card = TourCard.DesiredSize;
        var target = FindTourTarget(tour.Current.Target);
        var rect = target?.TranslatePoint(default, TourLayer) is { } origin ? new Rect(origin, target.Bounds.Size) : (Rect?)null;
        TourHighlight.IsVisible = rect is not null;
        Point position;
        if (rect is { } r)
        {
            var outline = r.Inflate(4);
            Canvas.SetLeft(TourHighlight, outline.X);
            Canvas.SetTop(TourHighlight, outline.Y);
            TourHighlight.Width = outline.Width;
            TourHighlight.Height = outline.Height;
            const double gap = 14;
            Point[] candidates =
            [
                new(r.X, r.Bottom + gap),
                new(r.Right + gap, r.Y),
                new(r.X, r.Y - card.Height - gap),
                new(r.X - card.Width - gap, r.Y),
                new(r.Right - card.Width - gap, r.Bottom - card.Height - gap),
            ];
            position = candidates.FirstOrDefault(p => p.X >= 0 && p.Y >= 0 && p.X + card.Width <= area.Width && p.Y + card.Height <= area.Height, candidates[^1]);
        }
        else
        {
            position = new Point((area.Width - card.Width) / 2, (area.Height - card.Height) / 2);
        }

        Canvas.SetLeft(TourCard, Math.Clamp(position.X, 0, Math.Max(0, area.Width - card.Width)));
        Canvas.SetTop(TourCard, Math.Clamp(position.Y, 0, Math.Max(0, area.Height - card.Height)));
    }

    /// <summary>Digits go to the active tool (rating: 0–5 stars, 6–9 labels), except while typing in a text box.</summary>
    private void OnToolKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || ViewModel is not { } vm
            || e.Source is TextBox || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox)
        {
            return;
        }

        var key = e.Key switch
        {
            >= Key.D0 and <= Key.D9 => (char)('0' + (e.Key - Key.D0)),
            >= Key.NumPad0 and <= Key.NumPad9 => (char)('0' + (e.Key - Key.NumPad0)),
            _ => '\0',
        };
        if (key != '\0' && vm.HandleToolKey(key))
        {
            e.Handled = true;
        }
    }

    private void OnSelectionRequested(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm || Filmstrip.SelectedItems is not { } selected)
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            selected.Clear();
            foreach (var item in vm.Browser.Selection)
            {
                selected.Add(item);
            }
        }
        finally
        {
            _syncingSelection = false;
        }

        if (vm.Browser.Selection.Count > 0)
        {
            Filmstrip.ScrollIntoView(vm.Browser.Selection[0]);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribed.SettingsRequested -= OnSettingsRequested;
            _subscribed.LogRequested -= OnLogRequested;
            _subscribed.Browser.SelectionRequested -= OnSelectionRequested;
            _subscribed.Tour.StepChanged -= OnTourStepChanged;
        }

        _subscribed = ViewModel;
        if (_subscribed is { } vm)
        {
            vm.AttachUi(this);
            vm.PropertyChanged += OnViewModelPropertyChanged;
            vm.SettingsRequested += OnSettingsRequested;
            vm.LogRequested += OnLogRequested;
            vm.Browser.SelectionRequested += OnSelectionRequested;
            vm.Tour.StepChanged += OnTourStepChanged;
            ShellGrid.RowDefinitions[2].Height = new GridLength(vm.FilmstripHeight);
            ApplyBrowserVisibility();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            if (vm.HasUnsavedChanges && !_closeConfirmed)
            {
                e.Cancel = true;
                vm.IsConfirmingClose = true;
                return;
            }

            vm.FilmstripHeight = ShellGrid.RowDefinitions[2].ActualHeight;
            vm.SaveSettings();
        }

        _logWindow?.Close();
        _settingsWindow?.Close();
        base.OnClosing(e);
    }

    private void OnCloseWithoutSaving(object? sender, RoutedEventArgs e)
    {
        _closeConfirmed = true;
        Close();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFileAsync(string title)
    {
        var result = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false });
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = suggestedName });
        return file?.TryGetLocalPath();
    }

    public async Task CopyToClipboardAsync(string text)
    {
        if (Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    // ---- Windows --------------------------------------------------------------------------------

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow { DataContext = vm.Settings };
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show(this);
        }
        else
        {
            _settingsWindow.Activate();
        }
    }

    private void OnLogRequested(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (_logWindow is null)
        {
            _logWindow = new LogWindow { DataContext = vm.Log };
            _logWindow.Closed += (_, _) => _logWindow = null;
            _logWindow.Show(this);
        }
        else
        {
            _logWindow.Close();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.ShowBrowser))
        {
            ApplyBrowserVisibility();
        }
    }

    /// <summary>A tool with its own folder tree (time zone, for now) gets the whole area.</summary>
    private void ApplyBrowserVisibility()
    {
        var show = ViewModel?.ShowBrowser ?? true;
        TreePane.IsVisible = show;
        TreeSplitter.IsVisible = show;
        FilmstripPane.IsVisible = show;
        FilmstripSplitter.IsVisible = show;
        Grid.SetColumn(ToolHost, show ? 2 : 0);
        Grid.SetColumnSpan(ToolHost, show ? 1 : 3);
        Grid.SetRowSpan(ToolHost, show ? 1 : 3);
    }

    // ---- Dropping folders on the window ---------------------------------------------------------

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Link : DragDropEffects.None;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        var items = e.DataTransfer.TryGetFiles();
        var path = items?.Select(i => i.TryGetLocalPath()).FirstOrDefault(p => p is not null);
        if (path is not null)
        {
            ViewModel?.DropFolder(path);
        }
    }

    // ---- Filmstrip: drag source and double-click ------------------------------------------------

    private void OnFilmstripDoubleTapped(object? sender, TappedEventArgs e)
    {
        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (item?.DataContext is MediaItemViewModel media)
        {
            ViewModel?.Browser.OpenCommand.Execute(media);
        }
    }

    private void OnFilmstripPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _press = null;
        _keepSelectionItem = null;
        if (!e.GetCurrentPoint(Filmstrip).Properties.IsLeftButtonPressed || e.ClickCount > 1)
        {
            return;
        }

        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (item is null)
        {
            return;
        }

        _press = e;
        _pressPoint = e.GetPosition(Filmstrip);
        // Pressing an already selected item of a multi-selection must not collapse the selection, or several items
        // could never be dragged together. The click without drag selects just that item on release.
        if (item.IsSelected && e.KeyModifiers == KeyModifiers.None && Filmstrip.SelectedItems?.Count > 1)
        {
            _keepSelectionItem = item;
            e.Handled = true;
        }
    }

    private async void OnFilmstripPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_press is null || _dragging || ViewModel is not { } vm)
        {
            return;
        }

        var delta = e.GetPosition(Filmstrip) - _pressPoint;
        if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
        {
            return;
        }

        var paths = vm.Browser.Selection.SelectMany(i => i.Paths).ToList();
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
            data.Add(DataTransferItem.Create(DragFormats.Files, string.Join('\n', paths)));
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Link);
        }
        finally
        {
            _dragging = false;
        }
    }

    private void OnFilmstripPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_keepSelectionItem is { } item && !_dragging)
        {
            Filmstrip.SelectedItems?.Clear();
            item.IsSelected = true;
        }

        _press = null;
        _keepSelectionItem = null;
    }
}
