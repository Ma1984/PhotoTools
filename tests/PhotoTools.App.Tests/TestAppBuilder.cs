using Avalonia;
using Avalonia.Headless;
using PhotoTools.App.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace PhotoTools.App.Tests;

/// <summary>The real App (styles, map control templates) on the headless platform with Skia, so frames can be captured.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // Tests never download map tiles.
        MapControl.ImageLoader.HttpClient = new HttpClient(new NoNetworkHandler());
        return AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}

/// <summary>Answers every request with 404 so the map shows no tiles and nothing leaves the machine.</summary>
internal sealed class NoNetworkHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { RequestMessage = request });
    }
}
