using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The Zone tab in the real window: it reads the folder by itself, the selection narrows the action, videos get a zone too.</summary>
public sealed class TimeZoneViewTests : IDisposable
{
    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Tab_without_a_folder_asks_for_one_and_offers_no_action()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            using var settings = new TempSettings(new AppSettings { BrowserFolder = string.Empty, ExifToolPath = "phototools-no-exiftool" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());

            Assert.Same(vm.TimeZone, vm.SelectedTool?.Tool);
            Assert.False(vm.TimeZone.HasFolder);
            Assert.False(vm.TimeZone.RequestApplyCommand.CanExecute(null));
            Assert.False(vm.TimeZone.HasMissing);
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(AppTheme.Light, "timezone-light.png")]
    [InlineData(AppTheme.Dark, "timezone-dark.png")]
    public Task Folder_is_read_by_itself_and_the_zone_is_written_to_the_selection_including_videos(AppTheme theme, string screenshot)
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.Czech);
            var ct = TestContext.Current.CancellationToken;
            var photo = _folder.CopySample("tiny.jpg", "a.jpg");
            var video = _folder.CopySample("tiny.mp4", "b.mp4");
            _folder.CopySample("tiny.orf", "c.ORF");
            await new ExifToolRunner(exiftool!).RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(
                ["-overwrite_original", "-DateTimeOriginal=2026:01:10 09:30:00"], "")], [photo]), cancellationToken: ct);

            using var settings = new TempSettings(new AppSettings
            {
                BrowserFolder = _folder.Root, ExifToolPath = exiftool!, DefaultZoneId = "Europe/Prague", Language = AppLanguage.Czech, Theme = theme,
            });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                var zone = vm.TimeZone;
                Assert.Same(zone, vm.SelectedTool?.Tool);
                await TestFolder.WaitForAsync(() => zone.Plan.FilesToWrite == 3 && !zone.IsBusy, 15000);
                Assert.Equal("Bez časového pásma: 3", zone.Headline);
                var view = window.GetVisualDescendants().OfType<TimeZoneView>().Single();
                Assert.True(view.IsEffectivelyVisible);
                Dispatcher.UIThread.RunJobs();
                Screenshots.Save(window, screenshot);

                // Selecting the video narrows the action to it.
                vm.Browser.RequestSelection([.. vm.Browser.Items.Where(i => i.Paths.Contains(video))]);
                await TestFolder.WaitForAsync(() => zone.Plan.FilesToWrite == 1);
                zone.RequestApplyCommand.Execute(null);
                Assert.True(zone.IsConfirmingApply);
                await zone.ConfirmApplyCommand.ExecuteAsync(null);

                var tags = await new ExifToolRunner(exiftool!).RunAsync(new ExifToolCommand("read", [new ExifToolArgument(["-s3", "-Keys:CreationDate"], "")], [video]),
                    echoStdout: false, cancellationToken: ct);
                Assert.Equal("2026:07:15 12:00:00+02:00", tags.StandardOutput.Trim());
                Assert.NotEmpty(zone.VerificationText);

                // The photo and the raw file still miss their zone; the whole folder is offered again without a selection.
                vm.Browser.RequestSelection([]);
                await TestFolder.WaitForAsync(() => zone.Plan.FilesToWrite == 2 && !zone.IsBusy, 10000);
            }
            finally
            {
                window.Close();
                Loc.Instance.SetCulture(UiLanguage.English);
            }
        });
    }
}
