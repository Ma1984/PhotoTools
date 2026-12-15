using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.Tests;

/// <summary>
/// GPS writes against a real exiftool, on real containers: a JPEG, an MP4 and a MOV made by ffmpeg and a minimal ORF (TestData).
/// Camera samples (ORF, phone MOV/MP4) are picked up from the folder in PHOTOTOOLS_SAMPLES when it is set.
/// Skipped when exiftool is not on PATH.
/// </summary>
public sealed class GpsIntegrationTests : IDisposable
{
    private static readonly DateTime FixedMtimeUtc = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly GeoPoint Prague = new(50.087465, 14.421253);
    private static readonly GeoPoint Santiago = new(-33.45, -70.66);

    private readonly string _root = Directory.CreateTempSubdirectory("phototools-gps-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public async Task Photo_gets_exif_position_keeps_mtime_and_backup()
    {
        var (runner, service, ct) = Setup();
        var photo = Copy("tiny.jpg", "Dovolená", "léto.jpg");

        await WriteAsync(service, [new(photo, Santiago)], new WriteOptions(), ct);

        Assert.Equal(Santiago, await ReadOneAsync(service, photo, GpsSource.File, ct));
        var tags = await TagsAsync(runner, photo, ct);
        Assert.Equal("S", tags.GetProperty("GPSLatitudeRef").GetString());
        Assert.Equal("W", tags.GetProperty("GPSLongitudeRef").GetString());
        Assert.False(tags.TryGetProperty("XMP-exif:GPSLatitude", out _), "the XMP refresh must not add XMP to a photo without it");
        Assert.Equal(FixedMtimeUtc, File.GetLastWriteTimeUtc(photo));
        Assert.True(File.Exists(photo + "_original"));
    }

    [Fact]
    public async Task Photo_with_stale_xmp_position_gets_both_updated()
    {
        var (runner, service, ct) = Setup();
        var photo = Copy("tiny.jpg", "stale.jpg");
        await RunAsync(runner, ["-overwrite_original", "-XMP-exif:GPSLatitude=10", "-XMP-exif:GPSLongitude=20", photo], ct);

        await WriteAsync(service, [new(photo, Prague)], new WriteOptions(OverwriteOriginal: true), ct);

        var tags = await TagsAsync(runner, photo, ct);
        Assert.Equal(Prague.Latitude, tags.GetProperty("XMP-exif:GPSLatitude").GetDouble(), 6);
        Assert.Equal(Prague.Longitude, tags.GetProperty("XMP-exif:GPSLongitude").GetDouble(), 6);
        Assert.Equal(Prague.Latitude, tags.GetProperty("EXIF:GPSLatitude").GetDouble(), 6);
        Assert.False(File.Exists(photo + "_original"));
    }

    [Theory]
    [InlineData("tiny.mp4")]
    [InlineData("tiny.mov")]
    public async Task Video_gets_xmp_and_quicktime_positions(string sample)
    {
        var (runner, service, ct) = Setup();
        var video = Copy(sample, "Video", "klip" + Path.GetExtension(sample));

        await WriteAsync(service, [new(video, Santiago)], new WriteOptions(OverwriteOriginal: true), ct);

        Assert.Equal(Santiago, await ReadOneAsync(service, video, GpsSource.File, ct));
        await AssertVideoTagsAsync(runner, video, Santiago, ct);
        Assert.Equal(FixedMtimeUtc, File.GetLastWriteTimeUtc(video));
    }

    [Fact]
    public async Task Video_with_phone_location_gets_every_location_replaced()
    {
        var (runner, service, ct) = Setup();
        var video = Copy("tiny.mov", "phone.mov");
        await RunAsync(runner, ["-overwrite_original", "-Keys:GPSCoordinates=10, 20", "-UserData:GPSCoordinates=10, 20", video], ct);

        await WriteAsync(service, [new(video, Prague)], new WriteOptions(OverwriteOriginal: true), ct);

        await AssertVideoTagsAsync(runner, video, Prague, ct);
    }

    [Fact]
    public async Task Raw_file_is_never_modified_and_gets_a_sidecar_that_is_then_updated()
    {
        var (runner, service, ct) = Setup();
        // tiny.orf is an 8x8 TIFF with Olympus tags and the ORF header ("IIRO"): ExifTool reads it as ORF.
        // Real camera files are covered by Camera_samples_from_PHOTOTOOLS_SAMPLES.
        var raw = Copy("tiny.orf", "RAW", "P1010001.ORF");
        var rawBytes = await File.ReadAllBytesAsync(raw, ct);
        var sidecar = Path.Combine(_root, "RAW", "P1010001.xmp");

        var first = await WriteAsync(service, [new(raw, Prague)], new WriteOptions(), ct);
        Assert.Equal([GpsTarget.NewSidecar], first.Groups.Select(g => g.Target));
        Assert.True(File.Exists(sidecar));
        Assert.Equal(Prague, await ReadOneAsync(service, raw, GpsSource.Sidecar, ct));
        Assert.Equal("2026:07:15 12:00:00", (await TagsAsync(runner, sidecar, ct)).GetProperty("XMP-exif:DateTimeOriginal").GetString());

        var second = await WriteAsync(service, [new(raw, Santiago)], new WriteOptions(OverwriteOriginal: true), ct);
        Assert.Equal([GpsTarget.ExistingSidecar], second.Groups.Select(g => g.Target));
        Assert.Equal(Santiago, await ReadOneAsync(service, raw, GpsSource.Sidecar, ct));

        Assert.Equal(rawBytes, await File.ReadAllBytesAsync(raw, ct));
        Assert.Equal(FixedMtimeUtc, File.GetLastWriteTimeUtc(raw));
        Assert.False(File.Exists(raw + "_original"));
    }

    [Fact]
    public async Task Mixed_selection_with_two_positions_runs_and_verifies()
    {
        var (_, service, ct) = Setup();
        var a = Copy("tiny.jpg", "a.jpg");
        var b = Copy("tiny.mp4", "b.mp4");
        var c = Copy("tiny.orf", "c.ORF");
        var skipped = Copy("tiny.mp4", "d.mts");

        var plan = await WriteAsync(service, [new(a, Prague), new(b, Prague), new(c, Santiago), new(skipped, Prague)], new WriteOptions(), ct);

        Assert.Equal(3, plan.FileCount);
        Assert.Equal([skipped], plan.Skipped.Select(s => s.FullPath));
        var readings = await service.ReadAsync([a, b, c, skipped], cancellationToken: ct);
        Assert.Equal([Prague, Prague, Santiago, null], readings.Select(r => r.Point));
    }

    [Fact]
    public async Task Camera_samples_from_PHOTOTOOLS_SAMPLES()
    {
        var samples = Environment.GetEnvironmentVariable("PHOTOTOOLS_SAMPLES");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(samples) || !Directory.Exists(samples), "PHOTOTOOLS_SAMPLES is not set");
        var (runner, service, ct) = Setup();

        var files = MediaFolder.List(samples).Where(f => f.Kind != MediaKind.None).ToList();
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var copy = Path.Combine(_root, "samples", file.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file.FullPath, copy);
            var before = await File.ReadAllBytesAsync(copy, ct);

            var plan = await WriteAsync(service, [new(copy, Santiago)], new WriteOptions(OverwriteOriginal: true), ct, allowSkipped: true);
            if (plan.Skipped.Count > 0)
            {
                continue; // e.g. MTS, which ExifTool cannot write
            }

            var expectedSource = file.Kind == MediaKind.Raw ? GpsSource.Sidecar : GpsSource.File;
            Assert.Equal(Santiago, await ReadOneAsync(service, copy, expectedSource, ct));
            if (file.Kind == MediaKind.Raw)
            {
                Assert.Equal(before, await File.ReadAllBytesAsync(copy, ct));
            }
            else if (file.Kind == MediaKind.Video)
            {
                await AssertVideoTagsAsync(runner, copy, Santiago, ct);
            }
        }
    }

    [Fact]
    public async Task Removing_the_position_clears_photo_video_and_sidecar_but_never_touches_the_raw_file()
    {
        var (runner, service, ct) = Setup();
        var photo = Copy("tiny.jpg", "pryč.jpg");
        var video = Copy("tiny.mp4", "pryč.mp4");
        var raw = Copy("tiny.orf", "pryč.ORF");
        await WriteAsync(service, [new(photo, Prague), new(video, Prague), new(raw, Prague)], new WriteOptions(OverwriteOriginal: true), ct);
        var rawBytes = await File.ReadAllBytesAsync(raw, ct);
        await RunAsync(runner, ["-overwrite_original", "-XMP-exif:GPSLatitude=10", "-XMP-exif:GPSLongitude=20", photo], ct);

        var session = new GpsEditSession();
        session.SetReadings(await service.ReadAsync([photo, video, raw], cancellationToken: ct));
        Assert.Equal(3, session.Remove([photo, video, raw]));
        var plan = session.BuildPlan(fileExists: File.Exists);
        var results = await service.WriteAsync(plan, new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);

        Assert.All(results, r => Assert.True(r.Result.ExitCode == 0, $"{r.Group.Target}: {r.Result.StandardError}"));
        var reread = await service.ReadAsync([photo, video, raw], cancellationToken: ct);
        Assert.All(reread, r => Assert.Null(r.Point));
        Assert.Empty(session.CompleteSave(reread));
        foreach (var file in new[] { photo, video })
        {
            var tags = await TagsAsync(runner, file, ct);
            Assert.DoesNotContain(tags.EnumerateObject(), t => t.Name.Contains("GPSLatitude", StringComparison.Ordinal) || t.Name.Contains("GPSCoordinates", StringComparison.Ordinal));
        }

        Assert.Equal(rawBytes, await File.ReadAllBytesAsync(raw, ct));
        Assert.True(File.Exists(Path.ChangeExtension(raw, ".xmp")), "the sidecar stays, only its position goes");
    }

    private static (ExifToolRunner Runner, GpsService Service, CancellationToken Ct) Setup()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var runner = new ExifToolRunner(exiftool);
        return (runner, new GpsService(runner), TestContext.Current.CancellationToken);
    }

    private string Copy(string sample, params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        File.SetLastWriteTimeUtc(path, FixedMtimeUtc);
        return path;
    }

    private static async Task<GpsWritePlan> WriteAsync(
        GpsService service,
        KeyValuePair<string, GeoPoint>[] assignments,
        WriteOptions options,
        CancellationToken ct,
        bool allowSkipped = false)
    {
        var plan = GpsWritePlan.Create(assignments);
        var results = await service.WriteAsync(plan, options, cancellationToken: ct);
        Assert.All(results, r => Assert.True(r.Result.ExitCode == 0, $"{r.Group.Target}: {r.Result.StandardError}"));
        if (!allowSkipped && assignments.Length > plan.FileCount + plan.Skipped.Count)
        {
            Assert.Fail("files were lost by the plan");
        }

        return plan;
    }

    private static async Task<GeoPoint?> ReadOneAsync(GpsService service, string path, GpsSource expectedSource, CancellationToken ct)
    {
        var reading = Assert.Single(await service.ReadAsync([path], cancellationToken: ct));
        Assert.Equal(expectedSource, reading.Source);
        return reading.Point;
    }

    private static async Task AssertVideoTagsAsync(ExifToolRunner runner, string video, GeoPoint expected, CancellationToken ct)
    {
        var tags = await TagsAsync(runner, video, ct);
        Assert.Equal(expected.Latitude, tags.GetProperty("XMP-exif:GPSLatitude").GetDouble(), 6);
        Assert.Equal(expected.Longitude, tags.GetProperty("XMP-exif:GPSLongitude").GetDouble(), 6);
        foreach (var key in new[] { "Keys:GPSCoordinates", "UserData:GPSCoordinates" })
        {
            var parts = tags.GetProperty(key).GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(expected.Latitude, double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), 4);
            Assert.Equal(expected.Longitude, double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), 4);
        }

        Assert.False(tags.TryGetProperty("ExifTool:Warning", out var warning), warning.ToString());
    }

    /// <summary>All tags with group names, raw values (-G1 -n). The JsonDocument is kept alive for the test.</summary>
    private static async Task<JsonElement> TagsAsync(ExifToolRunner runner, string path, CancellationToken ct)
    {
        var command = new ExifToolCommand(
            "dump",
            [ExifToolArgs.CharsetFilenameUtf8, new("-json", "j"), new("-n", "n"), new("-G0:1", "groups"), new("-a", "all")],
            [path]);
        var result = await runner.RunAsync(command, echoStdout: false, cancellationToken: ct);
        var root = JsonElement.Parse(result.StandardOutput)[0];
        // Normalize "Family0:Family1:Tag" keys to "Family1:Tag".
        var flat = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            var parts = property.Name.Split(':');
            flat[parts.Length == 3 ? $"{parts[1]}:{parts[2]}" : property.Name] = property.Value;
            if (parts.Length == 3 && parts[0] == "EXIF")
            {
                flat[$"EXIF:{parts[2]}"] = property.Value;
            }

            flat.TryAdd(parts[^1], property.Value);
        }

        return JsonSerializer.SerializeToElement(flat);
    }

    private static async Task RunAsync(ExifToolRunner runner, IReadOnlyList<string> tokens, CancellationToken ct)
    {
        var arguments = new List<ExifToolArgument> { ExifToolArgs.CharsetFilenameUtf8 };
        arguments.AddRange(tokens.Select(t => new ExifToolArgument(t, "test setup")));
        var result = await runner.RunAsync(new ExifToolCommand("setup", arguments, []), cancellationToken: ct);
        Assert.True(result.ExitCode == 0, result.StandardError);
    }
}
