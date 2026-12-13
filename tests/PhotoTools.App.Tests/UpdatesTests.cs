using System.Net;
using Avalonia.Threading;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;
using PhotoTools.Core.Updates;

namespace PhotoTools.App.Tests;

/// <summary>The update banner: when it checks, what it offers, Download / Later / Skip.</summary>
public sealed class UpdatesTests
{
    private const string Release = """{"tag_name":"v0.3.0","html_url":"https://example.test/release","assets":[]}""";

    [Fact]
    public Task A_newer_release_shows_the_banner_and_can_be_skipped()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var settings = new AppSettings();
            var saves = 0;
            var opened = new List<string>();
            var now = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
            using var handler = new FakeHandler(Release);
            var updates = new UpdatesViewModel(settings, () => saves++, new LogViewModel(), () => new UpdateChecker(UpdateChecker.CreateClient(handler), "https://api.example.test/latest"), () => now)
            {
                CurrentVersion = new Version(0, 2, 0),
                OpenUrl = url => { opened.Add(url); return null; },
            };

            await updates.CheckAtStartAsync();
            Assert.True(updates.IsUpdateAvailable);
            Assert.Equal("PhotoTools 0.3.0 is available (you have 0.2.0).", updates.BannerText);
            Assert.Equal(now, settings.LastUpdateCheckUtc);
            Assert.Equal(1, handler.Calls);

            updates.DownloadCommand.Execute(null);
            Assert.Equal(["https://example.test/release"], opened);
            updates.SkipCommand.Execute(null);
            Assert.False(updates.IsUpdateAvailable);
            Assert.Equal("0.3.0", settings.SkippedUpdateVersion);

            // Not due again the same day; a day later the skipped version is not offered at start, but "Check now" shows it.
            await updates.CheckAtStartAsync();
            Assert.Equal(1, handler.Calls);
            now = now.AddDays(1);
            await updates.CheckAtStartAsync();
            Assert.Equal(2, handler.Calls);
            Assert.False(updates.IsUpdateAvailable);
            await updates.CheckNowCommand.ExecuteAsync(null);
            Assert.True(updates.IsUpdateAvailable);
            updates.LaterCommand.Execute(null);
            Assert.False(updates.IsUpdateAvailable);

            // Turned off in the settings: no request at start.
            settings.CheckForUpdates = false;
            now = now.AddDays(5);
            await updates.CheckAtStartAsync();
            Assert.Equal(3, handler.Calls);
            Assert.True(saves > 0);
        });
    }

    [Fact]
    public Task Up_to_date_and_errors_are_reported_in_the_settings()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var settings = new AppSettings();
            using var ok = new FakeHandler(Release);
            var current = new UpdatesViewModel(settings, () => { }, new LogViewModel(), () => new UpdateChecker(UpdateChecker.CreateClient(ok), "https://api.example.test/latest"))
            {
                CurrentVersion = new Version(0, 3, 0),
            };
            await current.CheckNowCommand.ExecuteAsync(null);
            Assert.Equal("PhotoTools 0.3.0 is up to date.", current.StatusText);

            using var failing = new FakeHandler("boom", HttpStatusCode.BadGateway);
            var broken = new UpdatesViewModel(settings, () => { }, new LogViewModel(), () => new UpdateChecker(UpdateChecker.CreateClient(failing), "https://api.example.test/latest"));
            await broken.CheckNowCommand.ExecuteAsync(null);
            Assert.StartsWith("Update check failed:", broken.StatusText, StringComparison.Ordinal);
            Assert.False(broken.IsUpdateAvailable);
        });
    }

    [Fact]
    public Task The_banner_and_the_settings_option_are_in_the_window()
    {
        return Ui.RunAsync(() =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            using var settings = new TempSettings(new AppSettings { ExifToolPath = "phototools-no-exiftool" });
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            Assert.Same(vm.Updates, vm.Settings.Updates);
            Assert.True(vm.Settings.CheckForUpdates);
            vm.Settings.CheckForUpdates = false;
            Assert.False(settings.Store.Load().CheckForUpdates);

            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                vm.Updates.Available = new UpdateInfo(new Version(9, 0, 0), "v9.0.0", "https://example.test", null);
                Dispatcher.UIThread.RunJobs();
                Assert.StartsWith("PhotoTools 9.0.0 is available", vm.Updates.BannerText, StringComparison.Ordinal);
                Screenshots.Save(window, "update-banner.png");
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });
    }

    private sealed class FakeHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
