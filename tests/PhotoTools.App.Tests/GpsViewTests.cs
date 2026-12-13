using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>GPS tool: view model behavior and headless UI (tool switch, file list, drop on the map, save confirmation).</summary>
public sealed class GpsViewTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-app-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public Task Defaults_to_openstreetmap_with_attribution()
    {
        return Ui.RunAsync(() =>
        {
            var vm = CreateViewModel(out _);

            Assert.Equal(MapProviders.OpenStreetMapId, vm.SelectedProvider.Id);
            Assert.Equal("© OpenStreetMap contributors", vm.Attribution);
            Assert.False(vm.IsCustomProvider);
        });
    }

    [Fact]
    public Task Invalid_custom_provider_falls_back_to_openstreetmap_and_says_so()
    {
        return Ui.RunAsync(() =>
        {
            var vm = CreateViewModel(out var settings);

            vm.SelectedProvider = GpsViewModel.ProviderOptions.Single(o => o.Id == MapProviders.CustomId);
            vm.CustomTemplate = "not a url";

            Assert.NotEmpty(vm.ProviderError);
            Assert.Equal("© OpenStreetMap contributors", vm.Attribution);

            vm.CustomTemplate = "https://tiles.example.com/{z}/{x}/{y}.png";
            vm.CustomAttribution = "© Example";

            Assert.Empty(vm.ProviderError);
            Assert.Equal("© Example", vm.Attribution);
            Assert.Equal(MapProviders.CustomId, settings.MapProviderId);
            Assert.Equal("https://tiles.example.com/{z}/{x}/{y}.png", settings.MapCustomUrlTemplate);
        });
    }

    [Fact]
    public Task Lists_media_of_the_folder_with_the_filter()
    {
        return Ui.RunAsync(async () =>
        {
            CreateFiles("a.jpg", "b.ORF", "c.mp4", "d.mts", "notes.txt");
            var vm = CreateViewModel(out _);

            await WaitForAsync(() => vm.Files.Count == 4);
            Assert.Equal(["a.jpg", "b.ORF", "c.mp4", "d.mts"], vm.Files.Select(f => f.Name));
            Assert.False(vm.Files.Single(f => f.Name == "d.mts").CanWrite);

            vm.Filter = MediaFilter.Videos;
            await WaitForAsync(() => vm.Files.Count == 2);
            Assert.Equal(["c.mp4", "d.mts"], vm.Files.Select(f => f.Name));

            vm.Filter = MediaFilter.Photos;
            await WaitForAsync(() => vm.Files.Count == 2);
            Assert.Equal(["a.jpg", "b.ORF"], vm.Files.Select(f => f.Name));
        });
    }

    [Fact]
    public Task Assigning_marks_files_unsaved_skips_read_only_formats_and_shows_markers()
    {
        return Ui.RunAsync(async () =>
        {
            CreateFiles("a.jpg", "b.ORF", "d.mts");
            var vm = CreateViewModel(out _);
            await WaitForAsync(() => vm.Files.Count == 3);
            var prague = new GeoPoint(50.087465, 14.421253);

            var marked = vm.AssignPosition(vm.Files.Select(f => f.FullPath).ToList(), prague);

            Assert.Equal(2, marked);
            Assert.Equal(2, vm.PendingCount);
            Assert.Contains("1 file(s) skipped", vm.StatusText, StringComparison.Ordinal);
            Assert.True(vm.Files.Single(f => f.Name == "a.jpg").IsPending);
            Assert.StartsWith("●", vm.Files.Single(f => f.Name == "b.ORF").PositionText, StringComparison.Ordinal);
            var marker = Assert.Single(vm.Markers);
            Assert.True(marker.IsPending);
            Assert.Equal("2", marker.Label);
            Assert.Equal("Save 2 (Ctrl+S)", vm.SaveButtonText);

            vm.RequestSaveCommand.Execute(null);
            Assert.True(vm.IsConfirmingSave);
            Assert.Contains("2 file(s)", vm.ConfirmText, StringComparison.Ordinal);
            Assert.Contains("XMP sidecar", vm.ConfirmText, StringComparison.Ordinal);
            Assert.Equal(
                [GpsTarget.PhotoInPlace, GpsTarget.PhotoXmpUpdate, GpsTarget.NewSidecar],
                vm.SavePreviews.Select(p => Enum.GetValues<GpsTarget>().Single(t => p.Title.Contains(GpsArgs.TargetTitle(t), StringComparison.Ordinal))));

            vm.CancelSaveCommand.Execute(null);
            vm.RevertAllCommand.Execute(null);
            Assert.Equal(0, vm.PendingCount);
            Assert.Empty(vm.Markers);
        });
    }

    [Fact]
    public Task Typed_coordinates_apply_to_the_selection()
    {
        return Ui.RunAsync(async () =>
        {
            CreateFiles("a.jpg", "b.jpg");
            var vm = CreateViewModel(out _);
            await WaitForAsync(() => vm.Files.Count == 2);

            vm.CoordinateText = "-33.45, -70.66";
            Assert.False(vm.AssignTypedCommand.CanExecute(null));

            vm.SetSelection([vm.Files[1]]);
            Assert.True(vm.AssignTypedCommand.CanExecute(null));
            vm.AssignTypedCommand.Execute(null);

            Assert.Null(vm.Files[0].Pending);
            Assert.Equal(new GeoPoint(-33.45, -70.66), vm.Files[1].Pending);
        });
    }

    [Fact]
    public Task Gps_tab_shows_files_and_a_drop_on_the_map_places_them()
    {
        return Ui.RunAsync(async () =>
        {
            CreateFiles("a.jpg", "b.mp4");
            var store = new SettingsStore(Path.Combine(_root, "settings", "settings.json"));
            store.Save(new AppSettings { GpsRootFolder = _root, RootFolder = _root, SelectedTool = 1, ExifToolPath = "phototools-no-exiftool" });
            var mainVm = new MainWindowViewModel(store);
            var window = new MainWindow { DataContext = mainVm, Width = 1400, Height = 900 };
            window.Show();
            try
            {
                await WaitForAsync(() => mainVm.Gps.Files.Count == 2);
                Dispatcher.UIThread.RunJobs();

                var view = window.GetVisualDescendants().OfType<GpsView>().Single();
                Assert.True(view.IsEffectivelyVisible);
                var list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "FileList");
                list.SelectAll();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, mainVm.Gps.SelectedPaths.Count);

                // Drop the files (in-process drag format) in the middle of the map.
                var map = view.GetVisualDescendants().OfType<MapControl.Map>().Single();
                var center = map.TranslatePoint(new Point(map.Bounds.Width / 2, map.Bounds.Height / 2), window)!.Value;
                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(DataFormat.CreateInProcessFormat<string>("PhotoTools.GpsFiles"), string.Join('\n', mainVm.Gps.SelectedPaths)));
                window.DragDrop(center, RawDragEventType.DragEnter, data, DragDropEffects.Link, RawInputModifiers.None);
                window.DragDrop(center, RawDragEventType.DragOver, data, DragDropEffects.Link, RawInputModifiers.None);
                window.DragDrop(center, RawDragEventType.Drop, data, DragDropEffects.Link, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(2, mainVm.Gps.PendingCount);
                var expected = map.ViewToLocation(new Point(map.Bounds.Width / 2, map.Bounds.Height / 2));
                Assert.All(mainVm.Gps.Files, f => Assert.Equal(expected.Latitude, f.Pending!.Value.Latitude, 4));

                // Ctrl+S asks for confirmation instead of writing.
                window.KeyPressQwerty(PhysicalKey.S, RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.True(mainVm.Gps.IsConfirmingSave);

                var shots = Environment.GetEnvironmentVariable("PHOTOTOOLS_SCREENSHOTS");
                if (!string.IsNullOrWhiteSpace(shots))
                {
                    Directory.CreateDirectory(shots);
                    using var stream = File.Create(Path.Combine(shots, "gps-tool.png"));
    #pragma warning disable CS0618 // PNG with default options is all a review screenshot needs.
                    window.CaptureRenderedFrame()?.Save(stream);
    #pragma warning restore CS0618
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    private GpsViewModel CreateViewModel(out AppSettings settings)
    {
        settings = new AppSettings { GpsRootFolder = _root, ExifToolPath = "phototools-no-exiftool" };
        return new GpsViewModel(settings, () => { }, _ => { });
    }

    private void CreateFiles(params string[] names)
    {
        foreach (var name in names)
        {
            File.WriteAllBytes(Path.Combine(_root, name), []);
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition(), "condition not met in time");
    }
}
