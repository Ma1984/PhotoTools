using System.Net;
using System.Text;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoTools.App.Localization;
using PhotoTools.App.Services;
using PhotoTools.App.ViewModels;
using PhotoTools.App.Views;
using PhotoTools.Core.Address;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Tests;

/// <summary>The address tool and the place search of the GPS tool, against a fake Nominatim server.</summary>
public sealed class AddressToolTests : IDisposable
{
    private const string Reverse = """
        {"name":"","address":{"suburb":"Hradčany","city":"Praha","state":"Hlavní město Praha","country":"Česko","country_code":"cz"}}
        """;

    private readonly TestFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public Task Place_search_moves_the_map_and_fills_the_coordinates()
    {
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var handler = new Fake("""[{"display_name":"Brno, Czechia","lat":"49.1922","lon":"16.6113","boundingbox":["49.10","49.29","16.43","16.73"]}]""");
            using var gps = new GpsViewModel(new AppSettings { ExifToolPath = "phototools-no-exiftool" }, new LogViewModel())
            {
                NominatimFactory = () => new NominatimClient(new HttpClient(handler), "https://example.test", TimeSpan.Zero),
            };
            MapMoveRequest? moved = null;
            gps.MoveRequested += (_, request) => moved = request;

            gps.PlaceQuery = "Brno";
            await gps.SearchPlaceCommand.ExecuteAsync(null);

            Assert.Equal("Brno, Czechia", Assert.Single(gps.PlaceResults).Name);
            Assert.Equal("49.1922, 16.6113", gps.CoordinateText);
            Assert.NotNull(moved?.Bounds);
            Assert.Contains("q=Brno", handler.Requests[0].Query, StringComparison.Ordinal);
        });
    }

    [Fact]
    public Task Addresses_are_looked_up_once_per_place_and_saved()
    {
        var exiftool = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool")).FirstOrDefault(File.Exists);
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        return Ui.RunAsync(async () =>
        {
            Loc.Instance.SetCulture(UiLanguage.English);
            var ct = TestContext.Current.CancellationToken;
            var a = _folder.CopySample("tiny.jpg", "a.jpg");
            var b = _folder.CopySample("tiny.jpg", "b.jpg");
            _folder.CopySample("tiny.jpg", "c.jpg");
            var runner = new ExifToolRunner(exiftool!);
            await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-GPSLatitude=50.0903", "-GPSLatitudeRef=N", "-GPSLongitude=14.4004", "-GPSLongitudeRef=E"], "")], [a]), cancellationToken: ct);
            await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-GPSLatitude=50.0906", "-GPSLatitudeRef=N", "-GPSLongitude=14.4004", "-GPSLongitudeRef=E", "-XMP-photoshop:City=Prague"], "")], [b]), cancellationToken: ct);
            var handler = new Fake(Reverse);
            using var settings = new TempSettings(new AppSettings { BrowserFolder = _folder.Root, ExifToolPath = exiftool!, KeepBackups = false });
            File.Delete(Path.Combine(Path.GetDirectoryName(settings.Store.FilePath)!, "AddressCache.json")); // shared temp folder
            using var vm = new MainWindowViewModel(settings.Store, new AppearanceService());
            var tool = vm.Address;
            var window = new MainWindow { DataContext = vm, Width = 1300, Height = 850 };
            window.Show();
            try
            {
                tool.NominatimFactory = () => new NominatimClient(new HttpClient(handler), "https://example.test", TimeSpan.Zero);
                vm.SelectedTool = vm.Tools.Single(t => t.Tool == tool);
                Dispatcher.UIThread.RunJobs();
                Assert.Single(window.GetVisualDescendants().OfType<AddressView>());
                await tool.RefreshAsync();
                Assert.Contains("2 file(s) with GPS", tool.ScopeText, StringComparison.Ordinal);

                await tool.LookUpCommand.ExecuteAsync(null);

                Assert.Single(handler.Requests); // b is 33 m from a
                Assert.Equal(2, tool.Plan.FileCount);
                var rowB = tool.Rows.Single(r => r.File == "b.jpg");
                Assert.Equal("Hradčany, Prague, Hlavní město Praha, Česko", rowB.New); // only empty fields filled
                Assert.Equal("no GPS position", tool.Rows.Single(r => r.File == "c.jpg").Status);
                Dispatcher.UIThread.RunJobs();
                Screenshots.Save(window, "address-tool.png");

                vm.SaveShortcutCommand.Execute(null);
                Assert.True(tool.IsConfirmingSave);
                await tool.ConfirmSaveCommand.ExecuteAsync(null);

                Assert.StartsWith("Saved and verified: 2", tool.StatusText, StringComparison.Ordinal);
                Assert.False(tool.HasUnsavedChanges);
                Assert.Equal("Hradčany, Praha, Hlavní město Praha, Česko", tool.Rows.Single(r => r.File == "a.jpg").Current);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed class Fake(string json) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
