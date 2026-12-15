using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Library;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The panel on the right: preview and basic metadata of the selected photo, read once per file.</summary>
public sealed class InfoPanelTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    private static Dictionary<string, InfoRow> Rows(InfoPanelViewModel info)
    {
        return info.Groups.SelectMany(g => g.Rows).ToDictionary(r => r.Label);
    }

    [Fact]
    public Task Panel_shows_date_zone_position_camera_and_file_of_the_selected_photo()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.jpg");
            var index = new PhotoIndex(
                (files, _) => Task.FromResult<IReadOnlyList<PhotoFacts>>([.. files.Select(f => Path.GetFileName(f) == "a.jpg"
                    ? PhotoFacts.Empty(f) with
                    {
                        Camera = "Canon EOS R6", Lens = "RF50mm F1.8 STM", Exposure = "1/250", Aperture = "5.6", Iso = "400", FocalLength = "50.0 mm",
                        Taken = "2026:07:01 10:15:00", Offset = "+02:00", Latitude = 50.0875, Longitude = 14.4214, Altitude = 245.4, Dimensions = "6000x4000",
                    }
                    : PhotoFacts.Empty(f) with { Taken = "2026:07:01 11:00:00" })]),
                _ => "same");
            var settings = new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" };
            using var browser = new BrowserViewModel(settings, () => { }, new LogViewModel(), null, null, index);
            var info = new InfoPanelViewModel(browser);

            Assert.Equal("Nothing selected", info.Title);
            Assert.False(info.HasSingle);
            browser.SetSelection([browser.Items[0]]);
            await TestFolder.WaitForAsync(() => info.Groups.Count > 0);
            Assert.Equal("a.jpg", info.Title);
            Assert.Same(browser.Items[0], info.Item);
            Assert.Equal(["Date and time", "Location", "Camera", "File"], info.Groups.Select(g => g.Title));
            var rows = Rows(info);
            Assert.Equal(new DateTime(2026, 7, 1, 10, 15, 0).ToString("G", Loc.Instance.Culture), rows["Taken"].Value);
            Assert.Equal("+02:00", rows["Time zone"].Value);
            Assert.False(rows["Time zone"].IsWarning);
            Assert.Equal("50.0875, 14.4214", rows["GPS"].Value);
            Assert.Equal("245 m", rows["Altitude"].Value);
            Assert.Equal("Canon EOS R6", rows["Camera"].Value);
            Assert.Equal("RF50mm F1.8 STM", rows["Lens"].Value);
            Assert.Equal("1/250 s · f/5.6 · ISO 400 · 50.0 mm", rows["Exposure"].Value);
            Assert.Equal("6000 × 4000", rows["Size"].Value);
            Assert.StartsWith("JPG · 0 B", rows["Type"].Value, StringComparison.Ordinal);

            // What is missing is said, not left out.
            browser.SetSelection([browser.Items[1]]);
            await TestFolder.WaitForAsync(() => info.Title == "b.jpg" && !info.IsBusy);
            rows = Rows(info);
            Assert.Equal("missing", rows["Time zone"].Value);
            Assert.True(rows["Time zone"].IsWarning);
            Assert.Equal("no position", rows["GPS"].Value);
            Assert.True(rows["GPS"].IsWarning);
            Assert.DoesNotContain("Camera", info.Groups.Select(g => g.Title));

            browser.SetSelection([.. browser.Items]);
            await TestFolder.WaitForAsync(() => info.Title == "2 selected");
            Assert.Empty(info.Groups);
            Assert.Null(info.Item);
        });
    }

    [Fact]
    public Task First_click_reads_one_file_then_the_folder_in_the_background()
    {
        return Ui.RunAsync(async () =>
        {
            _folder.Create("a.jpg", "b.jpg", "c.jpg");
            var reads = new List<string[]>();
            var index = new PhotoIndex(
                (files, _) =>
                {
                    reads.Add([.. files.Select(Path.GetFileName).Order(StringComparer.Ordinal)!]);
                    return Task.FromResult<IReadOnlyList<PhotoFacts>>([.. files.Select(f => PhotoFacts.Empty(f))]);
                },
                _ => "same");
            var settings = new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" };
            using var browser = new BrowserViewModel(settings, () => { }, new LogViewModel(), null, null, index);
            var info = new InfoPanelViewModel(browser);

            browser.SetSelection([browser.Items[0]]);
            await TestFolder.WaitForAsync(() => reads.Count == 2);
            Assert.Equal(["a.jpg"], reads[0]);
            Assert.Equal(["b.jpg", "c.jpg"], reads[1]);

            browser.SetSelection([browser.Items[2]]);
            await TestFolder.WaitForAsync(() => info.Title == "c.jpg" && !info.IsBusy);
            Assert.Equal(2, reads.Count);
        });
    }

    [Fact]
    public void Thumbnails_come_in_a_small_first_chunk_then_bigger_ones()
    {
        var chunks = ThumbnailLoader.Chunks(Enumerable.Range(0, 700).ToList()).ToList();
        Assert.Equal([40, 300, 300, 60], chunks.Select(c => c.Count));
        Assert.Equal(699, chunks[^1][^1]);
        Assert.Empty(ThumbnailLoader.Chunks(new List<int>()));
    }

    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(2048, "2 kB")]
    [InlineData(25 * 1024 * 1024 + 300_000, "25.3 MB")]
    public Task Sizes_are_short(long bytes, string expected)
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            Assert.Equal(expected, InfoPanelViewModel.FormatSize(bytes));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task Window_panel_reads_real_metadata_and_again_after_a_save()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.Czech);
            var ct = TestContext.Current.CancellationToken;
            var a = _folder.CopySample("tiny.jpg", "a.jpg");
            await new ExifToolRunner(exiftool!).RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(
                ["-overwrite_original", "-Make=Canon", "-Model=Canon EOS R6", "-LensModel=RF24-105mm F4 L IS USM", "-ExposureTime=1/250", "-FNumber=8",
                 "-ISO=200", "-FocalLength=35", "-DateTimeOriginal=2026:07:01 10:15:00"], "")], [a]), cancellationToken: ct);

            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, SelectedToolId = "gps", Language = AppLanguage.Czech });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 1);
                vm.Browser.RequestSelection([vm.Browser.Items[0]]);
                await TestFolder.WaitForAsync(() => Rows(vm.Info).Count >= 6, 10000);
                var rows = Rows(vm.Info);
                Assert.Equal("Canon EOS R6", rows["Přístroj"].Value);
                Assert.Equal("RF24-105mm F4 L IS USM", rows["Objektiv"].Value);
                Assert.Equal("1/250 s · f/8.0 · ISO 200 · 35.0 mm", rows["Expozice"].Value);
                Assert.Equal("chybí", rows["Časové pásmo"].Value);
                Assert.Equal("bez polohy", rows["GPS"].Value);
                var panel = window.GetVisualDescendants().OfType<Border>().Single(e => e.Name == "InfoPanel");
                Assert.True(panel.IsEffectivelyVisible);

                // Placing it on the map and saving makes the panel read the file again (ExifTool keeps the file time).
                vm.Gps.AssignPosition(vm.Gps.SelectedPaths, new Core.Gps.GeoPoint(50.0875, 14.4214));
                vm.Gps.RequestSave();
                await vm.Gps.ConfirmSaveCommand.ExecuteAsync(null);
                await TestFolder.WaitForAsync(() => Rows(vm.Info).TryGetValue("GPS", out var gps) && gps.Value == "50.0875, 14.4214", 10000);
                Dispatcher.UIThread.RunJobs();
                Screenshots.Save(window, "info-panel.png");
            }
            finally
            {
                window.Close();
                Loc.Instance.SetCulture(UiLanguage.English);
            }
        });
    }
}
