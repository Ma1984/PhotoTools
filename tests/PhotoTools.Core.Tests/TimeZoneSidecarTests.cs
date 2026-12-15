using System.Text.Json;
using NodaTime;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Model;
using PhotoTools.Core.Planning;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

/// <summary>Time zone for raw files: XMP dates with offset in the sidecar (planning, commands, real ExifTool).</summary>
public sealed class TimeZoneSidecarTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-tz-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Theory]
    [InlineData("2024:07:15 12:00:00", null)]
    [InlineData("2024:07:15 12:00:00+02:00", "+02:00")]
    [InlineData("2024:07:15 12:00:00.123-05:30", "-05:30")]
    [InlineData("2024:07:15 12:00:00Z", "Z")]
    [InlineData("2024:07:15 12:00:00 garbage", null)]
    [InlineData(null, null)]
    public void Zone_suffix_of_an_xmp_date_is_recognized(string? value, string? zone)
    {
        Assert.Equal(zone, ScanJsonParser.ParseZoneSuffix(value));
    }

    [Fact]
    public void A_sidecar_with_a_zone_means_the_raw_file_already_has_an_offset()
    {
        var raw = new ScanRecord("a.orf", new LocalDateTime(2024, 7, 15, 12, 0), null, null, null, null);
        var sidecar = new ScanRecord("a.xmp", new LocalDateTime(2024, 7, 15, 13, 0), null, null, null, null, DateZone: "+01:00");

        var merged = ScanRecord.MergeSidecar(raw, sidecar);

        Assert.True(merged.HasAnyOffset);
        Assert.Equal("+01:00", merged.ExistingOffset);
        Assert.Equal(new LocalDateTime(2024, 7, 15, 13, 0), merged.CaptureTime);
        Assert.False(raw.HasAnyOffset);
    }

    [Fact]
    public void Raw_files_go_to_one_sidecar_command_and_photos_to_offset_groups()
    {
        var jpg = P("Trip", "P1.JPG");
        var orf = P("Trip", "P1.ORF");
        var summer = new LocalDateTime(2024, 7, 15, 12, 0);
        var plan = new OffsetPlanner(new ZoneResolver("Europe/Prague"), AmbiguousTimePolicy.Skip).Plan(Root, [
            (jpg, new ScanRecord(jpg, summer, null, null, null, null)),
            (orf, new ScanRecord(orf, summer, null, null, null, null)),
        ]);

        Assert.Equal(2, plan.FilesToWrite);
        Assert.Equal([jpg], plan.Groups.Single().Files.Select(f => f.FullPath));
        Assert.Equal("2024:07:15 12:00:00+02:00", Assert.Single(plan.SidecarFiles).XmpDateText);
        Assert.Equal(2, plan.CommandCount);
    }

    [Fact]
    public void Sidecar_command_creates_missing_sidecars_and_edits_existing_ones()
    {
        var a = P("a.ORF");
        var b = P("b.CR3");
        var existing = P("b.xmp");

        var lines = ExifToolArgs.BuildSidecarDates(
            [(a, "2024:07:15 12:00:00+02:00"), (b, "2024:01:15 08:00:00+01:00")],
            new WriteOptions(PreserveModificationTime: true, OverwriteOriginal: true),
            path => path == existing).ToArgFileLines();

        var split = lines.ToList().IndexOf("-execute");
        var first = lines.Take(split).ToList();
        var second = lines.Skip(split + 1).ToList();
        Assert.Equal(["-charset", "filename=utf8", "-o", P("a.xmp"), "-tagsFromFile", "@", "-all", "-XMP-exif:DateTimeOriginal=2024:07:15 12:00:00+02:00",
            "-XMP-photoshop:DateCreated=2024:07:15 12:00:00+02:00", a], first);
        Assert.Contains("-P", second);
        Assert.Contains("-overwrite_original", second);
        Assert.Equal(existing, second[^1]);
        Assert.DoesNotContain(b, second);
        Assert.Equal(1, lines.Count(l => l == "-execute"));
    }

    [Fact]
    public async Task Exiftool_writes_the_zone_to_a_new_and_an_existing_sidecar_and_leaves_the_raw_file_alone()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var service = new ExifToolService(runner);
        var newRaw = Copy("tiny.orf", "Výlet", "P1.ORF");
        var oldRaw = Copy("tiny.orf", "Výlet", "P2.ORF");
        var photo = Copy("tiny.jpg", "Výlet", "P3.jpg");
        var rawBytes = await File.ReadAllBytesAsync(newRaw, ct);
        // P2 already has a Lightroom sidecar without a zone.
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-o", Path.ChangeExtension(oldRaw, ".xmp"), "-XMP-dc:Title=Keep me"], "")], [oldRaw]), cancellationToken: ct);

        var scan = await service.ScanWithSidecarsAsync([newRaw, oldRaw, photo], cancellationToken: ct);
        var plan = new OffsetPlanner(new ZoneResolver("Asia/Kolkata"), AmbiguousTimePolicy.Skip).Plan(_root, scan.Records, null, scan.Missing);
        Assert.Equal(2, plan.SidecarFiles.Count);

        var results = await service.WriteAsync(plan, new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);

        Assert.All(results, r => Assert.Equal(0, r.ExitCode));
        Assert.Equal(rawBytes, await File.ReadAllBytesAsync(newRaw, ct));
        var reread = await service.ScanWithSidecarsAsync([newRaw, oldRaw, photo], cancellationToken: ct);
        Assert.All(reread.Records.Where(r => r.FullPath != photo), r => Assert.Equal("+05:30", r.Record.DateZone));
        var tags = await TagsAsync(runner, Path.ChangeExtension(oldRaw, ".xmp"), ct);
        Assert.Equal("Keep me", tags.GetProperty("Title").GetString());
        Assert.Equal("2026:07:15 12:00:00+05:30", tags.GetProperty("DateTimeOriginal").GetString());
        Assert.Equal("2026:07:15 12:00:00+05:30", tags.GetProperty("DateCreated").GetString());

        // A second scan plans nothing: every file now has its zone.
        var again = new OffsetPlanner(new ZoneResolver("Asia/Kolkata"), AmbiguousTimePolicy.Skip).Plan(_root, reread.Records, null, reread.Missing);
        Assert.Equal(0, again.FilesToWrite);
    }

    [Fact]
    public void Video_creation_date_in_utc_becomes_local_time_with_the_zone()
    {
        var video = P("clip.mp4");
        var record = new ScanRecord(video, null, new LocalDateTime(2026, 7, 15, 10, 0), null, null, null);

        var utc = new OffsetPlanner(new ZoneResolver("Europe/Prague"), AmbiguousTimePolicy.Skip).PlanFile(Root, video, record);
        var local = new OffsetPlanner(new ZoneResolver("Europe/Prague"), AmbiguousTimePolicy.Skip, VideoTimePolicy.Local).PlanFile(Root, video, record);

        Assert.Equal(PlanStatus.WillWrite, utc.Status);
        Assert.Equal("2026:07:15 12:00:00+02:00", utc.XmpDateText);
        Assert.Equal("2026:07:15 10:00:00+02:00", local.XmpDateText);
    }

    [Fact]
    public void Video_with_a_zone_in_creation_date_is_left_alone_and_videos_get_their_own_command()
    {
        var done = P("done.mov");
        var todo = P("todo.mp4");
        var photo = P("a.jpg");
        var plan = new OffsetPlanner(new ZoneResolver("Europe/Prague"), AmbiguousTimePolicy.Skip).Plan(Root, [
            (done, new ScanRecord(done, null, new LocalDateTime(2026, 7, 15, 10, 0), null, null, null, VideoZone: "+02:00")),
            (todo, new ScanRecord(todo, null, new LocalDateTime(2026, 1, 15, 10, 0), null, null, null)),
            (photo, new ScanRecord(photo, new LocalDateTime(2026, 1, 15, 10, 0), null, null, null, null)),
        ]);

        Assert.Equal(PlanStatus.HasOffset, plan.Files.Single(f => f.FullPath == done).Status);
        Assert.Equal(todo, Assert.Single(plan.VideoFiles).FullPath);
        Assert.Equal(photo, Assert.Single(Assert.Single(plan.Groups).Files).FullPath);
        Assert.Equal(2, plan.CommandCount);
        var lines = plan.BuildVideoCommand(new WriteOptions())!.ToArgFileLines();
        Assert.Contains("-Keys:CreationDate=2026:01:15 11:00:00+01:00", lines);
        Assert.Contains("-XMP-exif:DateTimeOriginal=2026:01:15 11:00:00+01:00", lines);
        Assert.Equal(todo, lines[^1]);
    }

    [Fact]
    public async Task Exiftool_writes_the_zone_into_mp4_and_mov_and_the_next_scan_sees_it()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var service = new ExifToolService(runner);
        var mp4 = Copy("tiny.mp4", "Video", "a.mp4");
        var mov = Copy("tiny.mov", "Video", "b.mov");

        var scan = await service.ScanWithSidecarsAsync([mp4, mov], cancellationToken: ct);
        var plan = new OffsetPlanner(new ZoneResolver("Europe/Prague"), AmbiguousTimePolicy.Skip).Plan(_root, scan.Records, null, scan.Missing);
        Assert.Equal(2, plan.VideoFiles.Count);
        var results = await service.WriteAsync(plan, new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);

        Assert.All(results, r => Assert.Equal(0, r.ExitCode));
        foreach (var file in new[] { mp4, mov })
        {
            var tags = await TagsAsync(runner, file, ct);
            Assert.Equal("2026:07:15 12:00:00+02:00", tags.GetProperty("CreationDate").GetString());
            Assert.Equal("2026:07:15 10:00:00", tags.GetProperty("CreateDate").GetString());
        }

        var reread = await service.ScanWithSidecarsAsync([mp4, mov], cancellationToken: ct);
        Assert.All(reread.Records, r => Assert.Equal("+02:00", r.Record.VideoZone));
        var again = new OffsetPlanner(new ZoneResolver("Europe/Prague"), AmbiguousTimePolicy.Skip).Plan(_root, reread.Records, null, reread.Missing);
        Assert.Equal(0, again.FilesToWrite);
    }

    private static async Task<JsonElement> TagsAsync(ExifToolRunner runner, string file, CancellationToken ct)
    {
        var result = await runner.RunAsync(new ExifToolCommand("read", [new ExifToolArgument(["-json", "-n"], "")], [file]), echoStdout: false, cancellationToken: ct);
        using var document = JsonDocument.Parse(result.StandardOutput);
        return document.RootElement[0].Clone();
    }

    private string Copy(string sample, params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }
}
