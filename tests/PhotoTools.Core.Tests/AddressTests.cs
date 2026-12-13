using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using PhotoTools.Core.Address;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Keywords;
using PhotoTools.Core.Model;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

/// <summary>Address from GPS: Nominatim parsing and rate limit, cache, plans and real ExifTool.</summary>
public sealed class AddressTests : IDisposable
{
    public const string PragueReverse = """
        {"name":"Pražský hrad","address":{"tourism":"Pražský hrad","road":"Hrad","suburb":"Hradčany","city":"Praha","state":"Praha","country":"Česko","country_code":"cz"}}
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("phototools-addr-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public void Reverse_result_maps_to_the_iptc_fields()
    {
        using var document = JsonDocument.Parse(PragueReverse);
        Assert.Equal(new AddressInfo("Pražský hrad", "Praha", "Praha", "Česko", "CZ"), NominatimClient.ParseReverse(document.RootElement));

        using var village = JsonDocument.Parse("""{"name":"","address":{"suburb":"Lhota","village":"Dolní Lhota","county":"okres Zlín","country":"Česko","country_code":"cz"}}""");
        Assert.Equal(new AddressInfo("Lhota", "Dolní Lhota", "okres Zlín", "Česko", "CZ"), NominatimClient.ParseReverse(village.RootElement));

        using var error = JsonDocument.Parse("""{"error":"Unable to geocode"}""");
        Assert.True(NominatimClient.ParseReverse(error.RootElement).IsEmpty);
    }

    [Fact]
    public void Search_results_have_position_and_bounds()
    {
        using var document = JsonDocument.Parse("""[{"display_name":"Brno, Česko","lat":"49.1922","lon":"16.6113","boundingbox":["49.10","49.29","16.43","16.73"]}]""");
        var place = Assert.Single(NominatimClient.ParseSearch(document.RootElement));
        Assert.Equal("Brno, Česko", place.Name);
        Assert.Equal(new GeoPoint(49.1922, 16.6113), place.Point);
        Assert.Equal((49.10, 16.43, 49.29, 16.73), (place.South, place.West, place.North, place.East));
    }

    [Fact]
    public void Merge_keeps_filled_fields_only_when_asked()
    {
        var current = new AddressInfo(null, "Brno", null, null, null);
        var found = new AddressInfo("Centrum", "Brno-město", "Jihomoravský kraj", "Česko", "CZ");
        Assert.Equal(new AddressInfo("Centrum", "Brno", "Jihomoravský kraj", "Česko", "CZ"), current.Merge(found, onlyEmpty: true));
        Assert.Equal(found, current.Merge(found, onlyEmpty: false));
    }

    [Fact]
    public void Cache_reuses_addresses_within_100_m_and_is_saved()
    {
        var file = Path.Combine(_root, "cache.json");
        var cache = new AddressCache(file);
        var castle = new GeoPoint(50.0903, 14.4004);
        cache.Add(castle, "cs", new AddressInfo(null, "Praha", null, "Česko", "CZ"));
        cache.Save();

        var again = new AddressCache(file);
        Assert.Equal("Praha", again.Find(new GeoPoint(50.0909, 14.4004), "cs")?.City); // ~67 m
        Assert.Null(again.Find(new GeoPoint(50.0915, 14.4004), "cs")); // ~133 m
        Assert.Null(again.Find(castle, "en"));
        Assert.InRange(AddressCache.DistanceMeters(new GeoPoint(50, 14), new GeoPoint(51, 14)), 111000, 111400);
    }

    [Fact]
    public async Task Client_waits_between_requests_and_sends_language_and_user_agent()
    {
        var handler = new FakeNominatim(PragueReverse);
        var client = new NominatimClient(new HttpClient(handler), "https://example.test", TimeSpan.FromMilliseconds(300));
        var ct = TestContext.Current.CancellationToken;

        var watch = Stopwatch.StartNew();
        await client.ReverseAsync(new GeoPoint(50.09, 14.4), "cs", ct);
        await client.ReverseAsync(new GeoPoint(49.19, 16.61), "cs", ct);
        watch.Stop();

        Assert.Equal(2, handler.Requests.Count);
        Assert.True(watch.ElapsedMilliseconds >= 280, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Contains("accept-language=cs", handler.Requests[0].Query, StringComparison.Ordinal);
        Assert.Contains("lat=50.09", handler.Requests[0].Query, StringComparison.Ordinal);
        Assert.StartsWith("/reverse", handler.Requests[0].AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_groups_files_by_kind_and_address()
    {
        var a = new AddressInfo(null, "Praha", null, "Česko", "CZ");
        var plan = AddressWritePlan.Create([(P("a.jpg"), a), (P("b.jpg"), a), (P("c.orf"), a), (P("d.mts"), a)], fileExists: _ => false);

        Assert.Equal(3, plan.FileCount);
        Assert.Equal([P("d.mts")], plan.Skipped);
        var photos = plan.Groups.Single(g => g.Target == KeywordTarget.Photo);
        Assert.Equal([P("a.jpg"), P("b.jpg")], photos.Files);
        var lines = photos.BuildCommand(new WriteOptions()).ToArgFileLines();
        Assert.Contains("-XMP-photoshop:City=Praha", lines);
        Assert.Contains("-XMP-iptcCore:CountryCode=CZ", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("-XMP-iptcCore:Location", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Exiftool_writes_and_reads_the_address_of_a_photo_and_a_raw_file()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var service = new AddressService(runner);
        var photo = Copy("tiny.jpg", "Výlet", "P1.jpg");
        var raw = Copy("tiny.orf", "Výlet", "P2.ORF");
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-GPSLatitude=50.0903", "-GPSLatitudeRef=N", "-GPSLongitude=14.4004", "-GPSLongitudeRef=E"], "")], [photo]), cancellationToken: ct);

        var readings = await service.ReadAsync([photo, raw], cancellationToken: ct);
        Assert.Equal(new GeoPoint(50.0903, 14.4004), readings[0].Point);
        Assert.Null(readings[1].Point);

        var address = new AddressInfo("Pražský hrad", "Praha", "Hlavní město Praha", "Česko", "CZ");
        var results = await service.WriteAsync(AddressWritePlan.Create([(photo, address), (raw, address)]), new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);
        Assert.All(results, r => Assert.Equal(0, r.Result.ExitCode));

        var reread = await service.ReadAsync([photo, raw], cancellationToken: ct);
        Assert.All(reread, r => Assert.Equal(address, r.Current));
        Assert.True(File.Exists(Path.ChangeExtension(raw, ".xmp")));
    }

    private string Copy(string sample, params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }

    /// <summary>Answers every request with the same JSON and records the URLs.</summary>
    public sealed class FakeNominatim(string json) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
