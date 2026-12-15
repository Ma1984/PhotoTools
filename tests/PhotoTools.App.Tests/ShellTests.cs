using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Browse;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The shell: folder tree with favorites, filmstrip, thumbnails, tool switch, settings and log windows.</summary>
public sealed class ShellTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Filmstrip_lists_media_with_the_filter_and_groups_raw_with_jpeg()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "P1.ORF", "P1.JPG", "c.mp4", "d.mts", "notes.txt", "P1.xmp");
            var settings = new AppSettings { BrowserFolder = _folder.Root };
            using var browser = new BrowserViewModel(settings, () => { }, new LogViewModel(), null);

            Assert.Equal(["a.jpg", "c.mp4", "d.mts", "P1.ORF"], browser.Items.Select(i => i.Name).Order(StringComparer.OrdinalIgnoreCase));
            Assert.Equal("ORF+JPG", browser.Items.Single(i => i.Name == "P1.ORF").Badge);
            Assert.Equal("4 items (5 files)", browser.InfoText);

            browser.SelectedFilter = BrowserViewModel.Filters.Single(f => f.Value == MediaFilter.Videos);
            Assert.Equal(["c.mp4", "d.mts"], browser.Items.Select(i => i.Name));
            Assert.Equal(MediaFilter.Videos, settings.MediaFilter);

            browser.SelectedFilter = BrowserViewModel.Filters.Single(f => f.Value == MediaFilter.Photos);
            settings.ShowRawJpgSeparately = true;
            browser.Reload();
            Assert.Equal(3, browser.Items.Count);
        });
    }

    [Fact]
    public Task Pinned_folders_are_listed_first_and_the_tree_opens_at_the_last_folder()
    {
        return Ui.RunAsync(() =>
        {
            var trip = Path.Combine(_folder.Root, "Trips", "2024 Norsko");
            Directory.CreateDirectory(Path.Combine(trip, "Day 1"));
            var settings = new AppSettings { BrowserFolder = trip };
            using var browser = new BrowserViewModel(settings, () => { }, new LogViewModel(), null);
            Assert.Equal(trip, browser.CurrentFolder);
            Assert.Equal(trip, browser.SelectedFolder!.Path);
            Assert.False(browser.IsCurrentFavorite);

            browser.PinCurrentCommand.Execute(null);

            Assert.Equal([trip], settings.FavoriteFolders);
            Assert.Equal(FolderRootKind.Favorite, browser.Roots[0].RootKind);
            Assert.Equal("2024 Norsko", browser.Roots[0].Name);
            Assert.True(browser.IsCurrentFavorite);
            // The folder opens under its favorite (the deepest root), not under the drive.
            Assert.Same(browser.Roots[0], browser.SelectedFolder);

            browser.NavigateTo(Path.Combine(trip, "Day 1"));
            Assert.Same(browser.Roots[0], browser.SelectedFolder!.Parent);

            browser.TogglePinCommand.Execute(trip);
            Assert.Empty(settings.FavoriteFolders);
            Assert.NotEqual(FolderRootKind.Favorite, browser.Roots[0].RootKind);
        });
    }

    [Fact]
    public Task Thumbnails_come_from_the_embedded_preview_upright_or_from_the_jpeg_itself()
    {
        return Ui.RunAsync(async () =>
        {
            var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
                .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
            Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
            _folder.CopySample("thumb.jpg", "rotated.jpg");
            _folder.CopySample("tiny.jpg", "plain.jpg");
            _folder.CopySample("tiny.mp4", "clip.mp4");
            var settings = new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool };
            var loader = new ThumbnailLoader(Path.Combine(_folder.Root, ".cache"));
            loader.UseExifTool(() => settings.ExifToolPath);
            using var browser = new BrowserViewModel(settings, () => { }, new LogViewModel(), loader);

            await TestFolder.WaitForAsync(() => browser.Items.All(i => i.ThumbnailDone), 15000);

            // thumb.jpg embeds a 32×24 thumbnail with orientation 6 (rotate 90°): it is shown 24×32.
            var rotated = browser.Items.Single(i => i.Name == "rotated.jpg").Thumbnail!;
            Assert.Equal(24, rotated.PixelSize.Width);
            Assert.Equal(32, rotated.PixelSize.Height);
            Assert.NotNull(browser.Items.Single(i => i.Name == "plain.jpg").Thumbnail);
            var video = browser.Items.Single(i => i.Name == "clip.mp4");
            Assert.Equal(loader.CanThumbnailVideos, video.HasThumbnail);
            Assert.Equal(!loader.CanThumbnailVideos, video.ShowPlaceholder);

            // A second load comes from the cache.
            Assert.NotEmpty(Directory.EnumerateFiles(Path.Combine(_folder.Root, ".cache"), "*.png", SearchOption.AllDirectories));
            browser.Reload();
            await TestFolder.WaitForAsync(() => browser.Items.All(i => i.ThumbnailDone), 15000);
            Assert.Equal(24, browser.Items.Single(i => i.Name == "rotated.jpg").Thumbnail!.PixelSize.Width);
        });
    }

    [Fact]
    public Task Tool_switch_shows_the_tool_and_is_saved()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                // Only the two tabs are left, the time zone first.
                Assert.Equal(["timezone", "gps"], vm.Tools.Select(t => t.Tool.Id));
                Assert.Same(vm.TimeZone, vm.CurrentTool);
                var tree = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "TreePane");
                var info = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "InfoPanel");
                Assert.True(tree.IsVisible);
                Assert.True(info.IsVisible);
                Assert.Single(window.GetVisualDescendants().OfType<TimeZoneView>());

                vm.SelectedTool = vm.Tools.Single(t => t.Tool == vm.Gps);
                Dispatcher.UIThread.RunJobs();

                Assert.True(tree.IsVisible);
                Assert.True(info.IsVisible);
                Assert.Single(window.GetVisualDescendants().OfType<GpsView>());
                Assert.Empty(window.GetVisualDescendants().OfType<TimeZoneView>());
                Assert.Equal("gps", settings.Store.Load().SelectedToolId);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public Task Settings_and_log_open_in_their_own_windows()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.mp4", "c.webm");
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                vm.OpenSettingsCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                var settingsWindow = window.OwnedWindows.OfType<SettingsWindow>().Single();
                Assert.Same(vm.Settings, settingsWindow.DataContext);
                Screenshots.Save(settingsWindow, "settings.png");

                // A new video extension applies to the filmstrip at once.
                Assert.Equal(2, vm.Browser.Items.Count);
                vm.Settings.VideoExtensions = "mp4,webm";
                Assert.Equal(["a.jpg", "b.mp4", "c.webm"], vm.Browser.Items.Select(i => i.Name));
                Assert.Equal("mp4,webm", settings.Store.Load().VideoExtensions);
                settingsWindow.Close();

                window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                var log = window.OwnedWindows.OfType<LogWindow>().Single();
                Assert.Contains(vm.Log.Lines, l => l.Contains(settings.Path, StringComparison.Ordinal));
                window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(window.OwnedWindows.OfType<LogWindow>());
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public Task Closing_with_unsaved_positions_asks_first()
    {
        return Ui.RunAsync(() =>
        {
            _folder.Create("a.jpg");
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm };
            window.Show();
            vm.Gps.AssignPosition([vm.Browser.Items[0].FullPath], new GeoPoint(50, 14));

            window.Close();
            Dispatcher.UIThread.RunJobs();

            Assert.True(window.IsVisible);
            Assert.True(vm.IsConfirmingClose);
            vm.Gps.RevertAllCommand.Execute(null);
            window.Close();
            Assert.False(window.IsVisible);
        });
    }
}
