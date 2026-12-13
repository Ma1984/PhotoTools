using System.Diagnostics;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Keywords;
using PhotoTools.Core.Model;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

/// <summary>Hierarchical keywords: library, Lightroom text files, planning, and real ExifTool.</summary>
public sealed class KeywordTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-kw-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Theory]
    [InlineData(" Places | Europe |Norway ", "Places|Europe|Norway")]
    [InlineData("Places > Norway", "Places|Norway")]
    [InlineData("||", "")]
    public void Typed_paths_are_normalized(string text, string expected)
    {
        Assert.Equal(expected, KeywordPath.Normalize(text));
    }

    [Fact]
    public void Library_keeps_ancestors_and_removes_subtrees()
    {
        var library = new KeywordLibrary(["Places|Europe|Norway", "places|Europe|Czechia", "Family"]);
        Assert.Equal(["Family", "Places", "Places|Europe", "Places|Europe|Czechia", "Places|Europe|Norway"], library.Paths);
        Assert.Equal(["Places|Europe|Czechia", "Places|Europe|Norway"], library.Children("Places|Europe"));
        Assert.False(library.Add("Places|Europe"));

        Assert.Equal(3, library.Remove("Places|Europe"));
        Assert.Equal(["Family", "Places"], library.Paths);
    }

    [Fact]
    public void Lightroom_keyword_files_round_trip_without_synonyms()
    {
        const string text = "Places\r\n\tEurope\r\n\t\tNorway\r\n\t\t\t{Norge}\r\n\t\tČesko\r\n[People]\r\n\tAnna\r\nNature\r\n";

        var library = new KeywordLibrary();
        Assert.Equal(7, library.ImportLightroom(text));
        Assert.Contains("Places|Europe|Česko", library.Paths);
        Assert.Contains("People|Anna", library.Paths);
        Assert.DoesNotContain(library.Paths, p => p.Contains("Norge", StringComparison.Ordinal));

        var exported = library.ExportLightroom();
        Assert.Equal("Nature\r\nPeople\r\n\tAnna\r\nPlaces\r\n\tEurope\r\n\t\tČesko\r\n\t\tNorway\r\n", exported);
        Assert.Equal(library.Paths, new KeywordLibrary(KeywordLibrary.ParseLightroom(exported)).Paths);
    }

    [Fact]
    public void Flat_keywords_that_are_levels_of_a_path_are_not_listed_twice()
    {
        var reading = new KeywordReading("a.jpg", ["Places|Norway"], ["Places", "Norway", "sunset"]);
        Assert.Equal(new HashSet<string> { "Places|Norway", "sunset" }, reading.Keywords);
    }

    [Fact]
    public void Session_tracks_adds_and_removes_and_plans_lightroom_style_operations()
    {
        var session = new KeywordEditSession();
        session.SetReadings([
            new KeywordReading(P("a.jpg"), ["Places|Norway"], ["Places", "Norway"], HasIptc: true),
            new KeywordReading(P("b.orf"), [], []),
            new KeywordReading(P("c.mts"), [], []),
        ]);

        Assert.Equal(2, session.Add([P("a.jpg"), P("b.orf")], "Places|Europe|Oslo"));
        Assert.Equal(1, session.Remove([P("a.jpg")], "Places|Norway"));
        Assert.Equal(1, session.Add([P("c.mts")], "x"));
        Assert.Equal(new HashSet<string> { "Places|Europe|Oslo" }, session.Effective(P("a.jpg")));

        var plan = session.BuildPlan(fileExists: _ => false);

        Assert.Equal(2, plan.FileCount);
        Assert.Single(plan.Skipped);
        var photo = plan.Groups.Single(g => g.Target == KeywordTarget.Photo);
        var tokens = photo.Operations.SelectMany(o => o.Tokens).ToList();
        Assert.Equal(
        [
            "-XMP-lr:HierarchicalSubject-=Places|Norway",
            "-XMP-dc:Subject-=Norway", "-IPTC:Keywords-=Norway",
            "-XMP-lr:HierarchicalSubject-=Places|Europe|Oslo", "-XMP-lr:HierarchicalSubject+=Places|Europe|Oslo",
            "-XMP-dc:Subject-=Europe", "-XMP-dc:Subject+=Europe", "-IPTC:Keywords-=Europe", "-IPTC:Keywords+=Europe",
            "-XMP-dc:Subject-=Oslo", "-XMP-dc:Subject+=Oslo", "-IPTC:Keywords-=Oslo", "-IPTC:Keywords+=Oslo",
            "-XMP-dc:Subject-=Places", "-XMP-dc:Subject+=Places", "-IPTC:Keywords-=Places", "-IPTC:Keywords+=Places",
        ], tokens);
        Assert.Contains("-codedcharacterset=utf8", photo.BuildCommand(new WriteOptions()).ToArgFileLines());
        var raw = plan.Groups.Single(g => g.Target == KeywordTarget.NewSidecar);
        Assert.DoesNotContain(raw.Operations.SelectMany(o => o.Tokens), t => t.StartsWith("-IPTC", StringComparison.Ordinal));

        // Undoing a change by hand leaves nothing pending.
        session.Add([P("a.jpg")], "Places|Norway");
        session.Remove([P("a.jpg"), P("b.orf")], "Places|Europe|Oslo");
        session.Revert([P("c.mts")]);
        Assert.Equal(0, session.PendingCount);
    }

    [Fact]
    public async Task Exiftool_writes_keywords_to_photos_sidecars_and_videos()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var service = new KeywordService(runner);
        var photo = Copy("tiny.jpg", "Výlet", "P1.jpg");
        var raw = Copy("tiny.orf", "Výlet", "P2.ORF");
        var rawBytes = await File.ReadAllBytesAsync(raw, ct);
        var files = new List<string> { photo, raw };
        if (MakeVideo(Path.Combine(_root, "Výlet", "V3.mp4")) is { } video)
        {
            files.Add(video);
        }

        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-IPTC:Keywords=old", "-XMP-dc:Subject=old"], "")], [photo]), cancellationToken: ct);
        var session = new KeywordEditSession();
        session.SetReadings(await service.ReadAsync(files, cancellationToken: ct));
        Assert.Equal(new HashSet<string> { "old" }, session.Saved(photo));

        session.Add(files, "Místa|Evropa|Žďár");
        session.Remove([photo], "old");
        var results = await service.WriteAsync(session.BuildPlan(), new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);
        Assert.All(results, r => Assert.Equal(0, r.Result.ExitCode));

        var failed = session.CompleteSave(await service.ReadAsync(files, cancellationToken: ct));
        Assert.Empty(failed);
        Assert.All(files, f => Assert.Equal(new HashSet<string> { "Místa|Evropa|Žďár" }, session.Saved(f)));
        Assert.Equal(rawBytes, await File.ReadAllBytesAsync(raw, ct));
        Assert.True(File.Exists(Path.ChangeExtension(raw, ".xmp")));
        var iptc = await runner.RunAsync(new ExifToolCommand("read", [new ExifToolArgument(["-s3", "-sep", ",", "-IPTC:Keywords"], "")], [photo]), echoStdout: false, cancellationToken: ct);
        Assert.Equal("Evropa,Místa,Žďár", iptc.StandardOutput.Trim());

        // Saving the same keyword again changes nothing (no duplicates).
        session.Add([photo], "Místa|Evropa|Žďár");
        Assert.Equal(0, session.PendingCount);
    }

    private static string? MakeVideo(string path)
    {
        var ffmpeg = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator).Select(d => Path.Combine(d, "ffmpeg")).FirstOrDefault(File.Exists);
        if (ffmpeg is null)
        {
            return null;
        }

        using var process = Process.Start(new ProcessStartInfo(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", "color=c=blue:s=32x32:d=0.2", "-pix_fmt", "yuv420p", path]) { RedirectStandardError = true })!;
        process.WaitForExit();
        return process.ExitCode == 0 ? path : null;
    }

    private string Copy(string sample, params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }
}
