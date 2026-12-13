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

/// <summary>The info panel under the folder tree: rows for the selected photo, all metadata with search, collapsed = no reads.</summary>
public sealed class InfoPanelTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Panel_shows_the_selected_photo_and_reads_nothing_while_collapsed()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.jpg");
            var factReads = 0;
            var detailReads = 0;
            var index = new PhotoIndex(
                (files, _) =>
                {
                    factReads++;
                    return Task.FromResult<IReadOnlyList<PhotoFacts>>([.. files.Select(f => PhotoFacts.Empty(f) with
                    {
                        Rating = 4, Label = "Red", Camera = "Canon EOS R6", Lens = "RF50mm F1.8 STM", Exposure = "1/250", Aperture = "5.6",
                        Iso = "400", FocalLength = "50.0 mm", Taken = "2026:07:01 10:15:00", Keywords = ["Místa|Praha", "Praha"], HasPosition = true,
                        Dimensions = "6000x4000",
                    })]);
                },
                _ => "same");
            var settings = new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" };
            var saved = 0;
            using var browser = new BrowserViewModel(settings, () => { }, new LogViewModel(), null, null, index);
            var info = new InfoPanelViewModel(browser, settings, () => saved++, (path, _) =>
            {
                detailReads++;
                return Task.FromResult<IReadOnlyList<DetailTag>>([new("IFD0", "Make", "Canon"), new("ExifIFD", "LensModel", "RF50mm"), new("System", "FileName", Path.GetFileName(path))]);
            });

            Assert.True(info.IsExpanded);
            Assert.Equal("no photo selected", info.Title);
            browser.SetSelection([browser.Items[0]]);
            await TestFolder.WaitForAsync(() => info.Rows.Count > 0);
            Assert.Equal("a.jpg", info.Title);
            var rows = info.Rows.ToDictionary(r => r.Label, r => r.Value);
            Assert.Equal("Canon EOS R6", rows["Camera"]);
            Assert.Equal("RF50mm F1.8 STM", rows["Lens"]);
            Assert.Equal("1/250 s · f/5.6 · ISO 400 · 50.0 mm", rows["Exposure"]);
            Assert.Equal("6000 × 4000", rows["Size"]);
            Assert.Equal("★★★★  Red", rows["Rating"]);
            Assert.Equal("Praha", rows["Keywords"]);
            Assert.Equal("yes", rows["Position"]);
            Assert.Equal(new DateTime(2026, 7, 1, 10, 15, 0).ToString("G", Loc.Instance.Culture), rows["Taken"]);
            Assert.StartsWith("JPG · 0 B", rows["File"], StringComparison.Ordinal);

            await info.ToggleAllCommand.ExecuteAsync(null);
            Assert.True(info.ShowAll);
            Assert.Equal(3, info.Tags.Count);
            info.Search = "lens";
            Assert.Equal("LensModel", Assert.Single(info.Tags).Name);
            info.Search = "";

            browser.SetSelection([.. browser.Items]);
            await TestFolder.WaitForAsync(() => info.Title == "2 selected");
            Assert.Empty(info.Rows);
            Assert.False(info.ToggleAllCommand.CanExecute(null));

            info.IsExpanded = false;
            Assert.False(settings.InfoPanelExpanded);
            Assert.Equal(1, saved);
            var before = (factReads, detailReads);
            browser.SetSelection([browser.Items[1]]);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("b.jpg", info.Title);
            Assert.Empty(info.Rows);
            Assert.Equal(before, (factReads, detailReads));

            info.IsExpanded = true;
            await TestFolder.WaitForAsync(() => info.Rows.Count > 0 && info.Tags.Count == 3);
            Assert.Equal("b.jpg", info.Tags.Single(t => t.Name == "FileName").Value);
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
            var info = new InfoPanelViewModel(browser, settings, () => { }, (_, _) => Task.FromResult<IReadOnlyList<DetailTag>>([]));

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
    public Task Window_panel_reads_real_metadata()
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
                 "-ISO=200", "-FocalLength=35", "-DateTimeOriginal=2026:07:01 10:15:00", "-XMP-xmp:Rating=3"], "")], [a]), cancellationToken: ct);

            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, SelectedToolId = "rating", Language = AppLanguage.Czech });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 1);
                vm.Browser.RequestSelection([vm.Browser.Items[0]]);
                await TestFolder.WaitForAsync(() => vm.Info.Rows.Count >= 5, 10000);
                var rows = vm.Info.Rows.ToDictionary(r => r.Label, r => r.Value);
                Assert.Equal("Canon EOS R6", rows["Fotoaparát"]);
                Assert.Equal("RF24-105mm F4 L IS USM", rows["Objektiv"]);
                Assert.Equal("1/250 s · f/8.0 · ISO 200 · 35.0 mm", rows["Expozice"]);
                Assert.Equal("★★★", rows["Hodnocení"]);
                var panel = window.GetVisualDescendants().OfType<Expander>().Single(e => e.Name == "InfoPanel");
                Assert.True(panel.IsExpanded);

                await vm.Info.ToggleAllCommand.ExecuteAsync(null);
                await TestFolder.WaitForAsync(() => vm.Info.Tags.Count > 10, 10000);
                vm.Info.Search = "model";
                Assert.Contains(vm.Info.Tags, t => t.Name == "Model" && t.Value == "Canon EOS R6");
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
