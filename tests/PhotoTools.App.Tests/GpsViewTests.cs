using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>GPS tool on the shell's filmstrip: view model behavior and headless UI (drag from the filmstrip onto the map, Ctrl+S).</summary>
public sealed class GpsViewTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Defaults_to_openstreetmap_with_attribution()
    {
        return Ui.RunAsync(() =>
        {
            using var gps = new GpsViewModel(new AppSettings(), new LogViewModel());

            Assert.Equal("© OpenStreetMap contributors", gps.Attribution);
            Assert.Equal(MapProviders.OpenStreetMapId, gps.TileSourceName);
        });
    }

    [Fact]
    public Task Invalid_custom_provider_falls_back_to_openstreetmap_and_says_so()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var settings = new AppSettings();
            using var gps = new GpsViewModel(settings, new LogViewModel());
            using var options = new SettingsViewModel(settings, () => { }, new AppearanceService());
            options.Changed += (_, _) => gps.OnSettingsChanged();

            options.SelectedProvider = SettingsViewModel.ProviderOptions.Single(o => o.Id == MapProviders.CustomId);
            options.CustomTemplate = "not a url";

            Assert.True(options.IsCustomProvider);
            Assert.NotEmpty(options.ProviderError);
            Assert.Equal("© OpenStreetMap contributors", gps.Attribution);

            options.CustomTemplate = "https://tiles.example.com/{z}/{x}/{y}.png";
            options.CustomAttribution = "© Example";

            Assert.Empty(options.ProviderError);
            Assert.Equal("© Example", gps.Attribution);
            Assert.Equal(MapProviders.CustomId, settings.MapProviderId);
            Assert.Equal("https://tiles.example.com/{z}/{x}/{y}.png", settings.MapCustomUrlTemplate);
        });
    }

    [Fact]
    public Task Assigning_marks_items_unsaved_skips_read_only_formats_and_shows_markers()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.ORF", "d.mts");
            var (browser, gps) = Create();
            await TestFolder.WaitForAsync(() => browser.Items.Count == 3);
            var prague = new GeoPoint(50.087465, 14.421253);

            var marked = gps.AssignPosition([.. browser.Items.SelectMany(i => i.Paths)], prague);

            Assert.Equal(2, marked);
            Assert.Equal(2, gps.PendingCount);
            Assert.Contains("1 file(s) skipped", gps.StatusText, StringComparison.Ordinal);
            var jpg = browser.Items.Single(i => i.Name == "a.jpg");
            Assert.True(jpg.IsUnsaved);
            Assert.Equal("📍", jpg.ToolMark);
            Assert.StartsWith("●", browser.Items.Single(i => i.Name == "b.ORF").ToolStatus, StringComparison.Ordinal);
            Assert.Equal("read-only format", browser.Items.Single(i => i.Name == "d.mts").ToolStatus);
            var marker = Assert.Single(gps.Markers);
            Assert.True(marker.IsPending);
            Assert.Equal("2", marker.Label);
            Assert.Equal("Save 2 (Ctrl+S)", gps.SaveButtonText);
            Assert.True(gps.HasUnsavedChanges);

            gps.RequestSave();
            Assert.True(gps.IsConfirmingSave);
            Assert.Contains("2 file(s)", gps.ConfirmText, StringComparison.Ordinal);
            Assert.Contains("XMP sidecar", gps.ConfirmText, StringComparison.Ordinal);
            Assert.Equal(
                [GpsTarget.PhotoInPlace, GpsTarget.PhotoXmpUpdate, GpsTarget.NewSidecar],
                gps.SavePreviews.Select(p => Enum.GetValues<GpsTarget>().Single(t => p.Title.Contains(GpsArgs.TargetTitle(t), StringComparison.Ordinal))));

            gps.CancelSaveCommand.Execute(null);
            gps.RevertAllCommand.Execute(null);
            Assert.Equal(0, gps.PendingCount);
            Assert.Empty(gps.Markers);
            Assert.False(jpg.IsUnsaved);
        });
    }

    [Fact]
    public Task Typed_coordinates_apply_to_every_file_of_the_selected_items()
    {
        return Ui.RunAsync(async () =>
        {
            _folder.Create("P1.ORF", "P1.JPG", "P2.jpg");
            var (browser, gps) = Create();
            await TestFolder.WaitForAsync(() => browser.Items.Count == 2);

            gps.CoordinateText = "-33.45, -70.66";
            Assert.False(gps.AssignTypedCommand.CanExecute(null));

            browser.SetSelection([browser.Items[0]]);
            Assert.True(gps.AssignTypedCommand.CanExecute(null));
            gps.AssignTypedCommand.Execute(null);

            Assert.Equal(2, gps.PendingCount);
            Assert.True(browser.Items[0].IsUnsaved);
            Assert.False(browser.Items[1].IsUnsaved);
            Assert.Equal(new GeoPoint(-33.45, -70.66), gps.EffectivePosition(browser.Items[0]));
        });
    }

    [Fact]
    public Task Filmstrip_items_dragged_onto_the_map_get_a_position_and_ctrl_s_asks_first()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.mp4", "c.ORF", "c.JPG");
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, SelectedToolId = "gps", ExifToolPath = "phototools-no-exiftool" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1400, Height = 900 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 3);
                var filmstrip = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Filmstrip");
                filmstrip.SelectAll();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(4, vm.Gps.SelectedPaths.Count);

                // Drop the items (the filmstrip's in-process drag format) in the middle of the map.
                var view = window.GetVisualDescendants().OfType<GpsView>().Single();
                var map = view.GetVisualDescendants().OfType<MapControl.Map>().Single();
                var center = map.TranslatePoint(new Point(map.Bounds.Width / 2, map.Bounds.Height / 2), window)!.Value;
                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(DragFormats.Files, string.Join('\n', vm.Gps.SelectedPaths)));
                window.DragDrop(center, RawDragEventType.DragEnter, data, DragDropEffects.Link, RawInputModifiers.None);
                window.DragDrop(center, RawDragEventType.DragOver, data, DragDropEffects.Link, RawInputModifiers.None);
                window.DragDrop(center, RawDragEventType.Drop, data, DragDropEffects.Link, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(4, vm.Gps.PendingCount);
                var expected = map.ViewToLocation(new Point(map.Bounds.Width / 2, map.Bounds.Height / 2));
                Assert.All(vm.Browser.Items, i => Assert.Equal(expected.Latitude, vm.Gps.EffectivePosition(i)!.Value.Latitude, 4));

                // Ctrl+S asks for confirmation instead of writing.
                window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.True(vm.Gps.IsConfirmingSave);
                Screenshots.Save(window, "gps-tool.png");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private (BrowserViewModel Browser, GpsViewModel Gps) Create()
    {
        var settings = new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" };
        var log = new LogViewModel();
        var browser = new BrowserViewModel(settings, () => { }, log, null);
        var gps = new GpsViewModel(settings, log);
        gps.Activate(browser.Items, browser.Selection);
        browser.ItemsChanged += (_, _) => gps.OnItemsChanged(browser.Items);
        browser.SelectionChanged += (_, _) => gps.OnSelectionChanged(browser.Selection);
        gps.OnItemsChanged(browser.Items);
        return (browser, gps);
    }
}
