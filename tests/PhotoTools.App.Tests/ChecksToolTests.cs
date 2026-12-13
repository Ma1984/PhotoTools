using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Checks;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The check tool: findings for a folder and selecting them in the filmstrip.</summary>
public sealed class ChecksToolTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Theory]
    [InlineData(5, "5 min")]
    [InlineData(185, "3 h 5 min")]
    [InlineData(1446, "1 d 0 h 6 min")]
    public void Minutes_are_shown_readable(long minutes, string expected)
    {
        Assert.Equal(expected, IssueRowViewModel.FormatMinutes(minutes));
    }

    [Fact]
    public Task Missing_exiftool_is_reported()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            _folder.Create("a.jpg");
            using var tool = new ChecksViewModel(new AppSettings { ExifToolPath = "phototools-no-exiftool" }, new LogViewModel(), () => _folder.Root);
            Assert.Equal("Press Check to look at the photos of this folder.", tool.SummaryText);
            await tool.RunCommand.ExecuteAsync(null);
            Assert.Contains("ExifTool", tool.StatusText, StringComparison.Ordinal);
            Assert.Empty(tool.Rows);
        });
    }

    [Fact]
    public Task Findings_are_listed_and_a_row_selects_its_photo()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var ct = TestContext.Current.CancellationToken;
            var runner = new ExifToolRunner(exiftool);
            string[] files = [.. Enumerable.Range(1, 4).Select(n => _folder.CopySample("tiny.jpg", $"P{n}.JPG"))];
            for (var n = 0; n < files.Length; n++)
            {
                var hour = n == 2 ? 18 : 10;
                await runner.RunAsync(new ExifToolCommand("prep", [new([
                    "-overwrite_original", "-EXIF:Model=Cam", $"-EXIF:DateTimeOriginal=2026:07:14 {hour}:0{n}:00",
                    n == 3 ? "-EXIF:OffsetTimeOriginal=" : "-EXIF:OffsetTimeOriginal=+02:00", "-EXIF:OffsetTime=", "-EXIF:OffsetTimeDigitized="], "")], [files[n]]), cancellationToken: ct);
            }

            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, SelectedToolId = "checks" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                await TestFolder.WaitForAsync(() => vm.Browser.Items.Count == 4);
                Assert.Single(window.GetVisualDescendants().OfType<ChecksView>());
                await vm.Checks.RunCommand.ExecuteAsync(null);

                Assert.Equal([("P3.JPG", IssueKind.TimeOutOfSeries), ("P4.JPG", IssueKind.NoOffset)], vm.Checks.Rows.Select(r => (r.File, r.Kind)));
                Assert.Equal("7 h 59 min away from the neighbouring shots of the same camera", vm.Checks.Rows[0].Detail);
                Assert.Equal("Without date: 0, without time zone: 1, other offset: 0, time out of series: 1.", vm.Checks.SummaryText);

                vm.Checks.SelectedRow = vm.Checks.Rows[0];
                Dispatcher.UIThread.RunJobs();
                var filmstrip = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Filmstrip");
                Assert.Equal("P3.JPG", Assert.Single(filmstrip.SelectedItems!.OfType<MediaItemViewModel>()).Name);
                vm.Checks.SelectAllCommand.Execute(null);
                Assert.Equal(["P3.JPG", "P4.JPG"], vm.Browser.Selection.Select(i => i.Name).Order());
                Dispatcher.UIThread.RunJobs();
                Screenshots.Save(window, "checks-tool.png");
            }
            finally
            {
                window.Close();
            }
        });
    }
}
