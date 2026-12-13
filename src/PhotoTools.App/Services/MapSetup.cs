using System.Net.Http.Headers;
using System.Reflection;
using MapControl;
using MapControl.Caching;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.Services;

/// <summary>
/// Process-wide map control setup. The OpenStreetMap tile usage policy requires an identifying User-Agent and
/// client-side caching, so tiles are cached on disk next to the settings (…/PhotoTools/TileCache).
/// </summary>
internal static class MapSetup
{
    public static void Configure()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PhotoTools", version));
        ImageLoader.HttpClient = client;

        var cacheFolder = Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath())!, "TileCache");
        try
        {
            Directory.CreateDirectory(cacheFolder);
            TileImageLoader.Cache = new ImageFileCache(cacheFolder, null!);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
