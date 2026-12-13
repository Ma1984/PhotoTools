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
using PhotoTools.Core.Media;
using PhotoTools.Core.Metadata;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The filmstrip's smart filter: view model with a fake index, and the real window with ExifTool.</summary>
public sealed class SmartFilterTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    private (BrowserViewModel Browser, List<int> Reads) Create(Dictionary<string, PhotoFacts> facts)
    {
        var reads = new List<int>();
        var index = new PhotoIndex(
            (files, _) =>
            {
                reads.Add(files.Count);
                return Task.FromResult<IReadOnlyList<PhotoFacts>>(
                    [.. files.Select(f => facts.TryGetValue(Path.GetFileName(f), out var x) ? x with { FullPath = f } : PhotoFacts.Empty(f))]);
            },
            _ => "same");
        var settings = new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = "phototools-no-exiftool" };
        return (new BrowserViewModel(settings, () => { }, new LogViewModel(), null, null, index), reads);
    }

    private static PhotoFacts F(int rating = 0, string label = "", string camera = "", string lens = "", bool gps = false, params string[] keywords)
    {
        return PhotoFacts.Empty("x") with { Rating = rating, Label = label, Camera = camera, Lens = lens, HasPosition = gps, Keywords = keywords };
    }

    [Fact]
    public Task Filter_shows_only_matching_items_and_clear_brings_all_back()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.jpg", "c.jpg", "P1.ORF", "P1.JPG");
            var (browser, reads) = Create(new()
            {
                ["a.jpg"] = F(5, "Red", "Canon EOS R6", "RF50", true, "Místa|Praha"),
                ["b.jpg"] = F(3, camera: "Canon EOS R6"),
                ["c.jpg"] = F(4, "Red", "Olympus E-M1", keywords: "Brno"),
                ["P1.ORF"] = F(4, camera: "Olympus E-M1"),
            });
            using var _ = browser;
            Assert.Equal(4, browser.Items.Count);
            Assert.True(browser.CanFilter);
            Assert.Empty(reads);

            await browser.PrepareFilterAsync();
            Assert.Equal(["— any —", "Canon EOS R6", "Olympus E-M1"], browser.SmartFilter.Cameras);
            Assert.Equal(["— any —", "RF50"], browser.SmartFilter.Lenses);

            browser.SmartFilter.SelectedRating = SmartFilterViewModel.Ratings[4];
            await TestFolder.WaitForAsync(() => browser.Items.Count == 3);
            Assert.Equal(["P1.ORF", "a.jpg", "c.jpg"], browser.Items.Select(i => i.Name).Order(StringComparer.Ordinal));
            Assert.Equal("3 of 4 items (filtered)", browser.InfoText);
            Assert.True(browser.SmartFilter.IsActive);
            Assert.Equal("★★★★ and more", browser.SmartFilter.Summary);

            browser.SmartFilter.SelectedLabel = SmartFilterViewModel.LabelChoices.Single(l => l.Value == ColorLabel.Red);
            browser.SmartFilter.Keyword = "MISTA";
            await TestFolder.WaitForAsync(() => browser.Items.Count == 1);
            Assert.Equal("a.jpg", browser.Items[0].Name);
            Assert.Equal("★★★★ and more · Red · „MISTA“", browser.SmartFilter.Summary);

            browser.SmartFilter.ClearCommand.Execute(null);
            await TestFolder.WaitForAsync(() => browser.Items.Count == 4);
            Assert.False(browser.SmartFilter.IsActive);
            Assert.Equal("4 items (5 files)", browser.InfoText);
            Assert.Single(reads);
        });
    }

    [Fact]
    public Task Camera_position_and_any_choice_work_and_filter_follows_to_the_next_folder()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg", "b.jpg", Path.Combine("other", "c.jpg"), Path.Combine("other", "d.jpg"));
            var (browser, _) = Create(new()
            {
                ["a.jpg"] = F(camera: "Canon EOS R6", gps: true),
                ["b.jpg"] = F(camera: "Olympus E-M1"),
                ["c.jpg"] = F(camera: "Olympus E-M1"),
                ["d.jpg"] = F(camera: "Olympus E-M1", gps: true),
            });
            using var _ = browser;
            await browser.PrepareFilterAsync();

            browser.SmartFilter.SelectedCamera = "Olympus E-M1";
            await TestFolder.WaitForAsync(() => browser.Items.Count == 1);
            Assert.Equal("b.jpg", browser.Items[0].Name);
            browser.SmartFilter.SelectedCamera = browser.SmartFilter.Cameras[0];
            Assert.Null(browser.SmartFilter.SelectedCamera);
            await TestFolder.WaitForAsync(() => browser.Items.Count == 2);

            browser.SmartFilter.SelectedPosition = SmartFilterViewModel.Positions.Single(p => p.Value == PositionFilter.Without);
            await TestFolder.WaitForAsync(() => browser.Items.Count == 1);
            Assert.Equal("Without position", browser.SmartFilter.Summary);

            browser.NavigateTo(Path.Combine(_folder.Root, "other"));
            await TestFolder.WaitForAsync(() => browser.Items.Count == 1 && browser.Items[0].Name == "c.jpg");
            Assert.Equal(2, browser.AllItems.Count);
        });
    }

    [Fact]
    public Task Window_filter_flyout_reads_real_metadata()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.Czech);
            var ct = TestContext.Current.CancellationToken;
            var runner = new ExifToolRunner(exiftool!);
            var a = _folder.CopySample("tiny.jpg", "a.jpg");
            _folder.CopySample("tiny.jpg", "b.jpg");
            var raw = _folder.CopySample("tiny.orf", "P1.ORF");
            await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-XMP-xmp:Rating=5", "-XMP-dc:Subject=Praha"], "")], [a]), cancellationToken: ct);
            await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-o", MediaTypes.SidecarPath(raw), "-XMP-xmp:Rating=5", "-XMP-dc:Subject=Brno"], "")], [raw]), cancellationToken: ct);

            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, SelectedToolId = "rating", Language = AppLanguage.Czech });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 3);
                var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SmartFilterButton");
                Assert.True(button.IsVisible);
                button.Flyout!.ShowAt(button);
                Dispatcher.UIThread.RunJobs();
                var rating = window.GetVisualDescendants().Concat(TopLevelDescendants(button)).OfType<ComboBox>().First(c => c.Name == "FilterRating");
                rating.SelectedIndex = 5;
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 2, 10000);
                Assert.Equal(["P1.ORF", "a.jpg"], vm.Browser.Items.Select(i => i.Name).Order(StringComparer.Ordinal));
                Assert.Equal("2 z 3 položek (filtrováno)", vm.Browser.InfoText);
                var summary = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SmartFilterSummary");
                Assert.True(summary.IsEffectivelyVisible);
                Assert.Equal("★★★★★", summary.Text);
                Screenshots.Save(window, "smart-filter.png");

                vm.Browser.SmartFilter.Keyword = "brno";
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 1);
                Assert.Equal("P1.ORF", vm.Browser.Items[0].Name);
                button.Flyout.Hide();
            }
            finally
            {
                window.Close();
                Loc.Instance.SetCulture(UiLanguage.English);
            }
        });
    }

    private static IEnumerable<Avalonia.Visual> TopLevelDescendants(Button button)
    {
        return button.Flyout is Avalonia.Controls.Primitives.PopupFlyoutBase { } flyout
            && (flyout as Flyout)?.Content is Avalonia.Visual content
            ? [content, .. content.GetVisualDescendants()]
            : [];
    }
}
