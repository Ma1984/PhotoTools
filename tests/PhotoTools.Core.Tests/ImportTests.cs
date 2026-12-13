using PhotoTools.Core.Duplicates;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Import;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

/// <summary>Import from a memory card: folder pattern, planning (pairs, name clashes, already imported), copying.</summary>
public sealed class ImportTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-import-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Theory]
    [InlineData("yyyy/yyyy-MM-dd", "2026|2026-07-14")]
    [InlineData("yyyy\\MM", "2026|07")]
    [InlineData("yyyy-MM-dd", "2026-07-14")]
    public void Folder_pattern_makes_nested_folders(string pattern, string expected)
    {
        Assert.Equal(Path.Combine(expected.Split('|')), ImportPlanner.FolderFor(pattern, new DateTime(2026, 7, 14, 10, 0, 0, DateTimeKind.Unspecified)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("yyyy/..")]
    public void Invalid_patterns_are_rejected(string pattern)
    {
        Assert.Null(ImportPlanner.FolderFor(pattern, new DateTime(2026, 7, 14, 10, 0, 0, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void Exif_dates_are_parsed()
    {
        Assert.Equal(new DateTime(2026, 7, 14, 23, 59, 1, DateTimeKind.Unspecified), ImportPlanner.ParseExifDate("2026:07:14 23:59:01+02:00"));
        Assert.Null(ImportPlanner.ParseExifDate("0000:00:00 00:00:00"));
        Assert.Null(ImportPlanner.ParseExifDate("garbage"));
    }

    [Fact]
    public void Plan_groups_by_date_keeps_pairs_together_and_never_overwrites()
    {
        var card = P("card", "DCIM", "100OLYMP");
        string F(string name) => Path.Combine(card, name);
        var dest = P("Pictures");
        var times = new Dictionary<string, DateTime>
        {
            [F("P1.ORF")] = new(2026, 7, 14, 23, 59, 59, DateTimeKind.Unspecified),
            [F("P1.JPG")] = new(2026, 7, 15, 0, 0, 1, DateTimeKind.Unspecified),
            [F("P2.JPG")] = new(2026, 7, 15, 8, 0, 0, DateTimeKind.Unspecified),
            [F("P3.JPG")] = new(2026, 7, 15, 9, 0, 0, DateTimeKind.Unspecified),
        };
        var day15 = Path.Combine(dest, "2026", "2026-07-15");
        var existing = new HashSet<string> { Path.Combine(day15, "P2.JPG"), Path.Combine(day15, "P3.JPG"), Path.Combine(day15, "P3_1.JPG") };

        var plan = ImportPlanner.Plan(
            [F("P1.ORF"), F("P1.JPG"), F("P2.JPG"), F("P3.JPG"), F("V4.MP4")],
            times,
            dest,
            ImportPlanner.DefaultPattern,
            fileTime: _ => new DateTime(2026, 7, 16, 12, 0, 0, DateTimeKind.Unspecified),
            sameFile: (_, target) => target.EndsWith("P2.JPG", StringComparison.Ordinal),
            exists: existing.Contains);

        var day14 = Path.Combine(dest, "2026", "2026-07-14");
        Assert.Equal(Path.Combine(day14, "P1.JPG"), plan.Single(i => i.Source == F("P1.JPG")).Destination);
        Assert.Equal(Path.Combine(day14, "P1.ORF"), plan.Single(i => i.Source == F("P1.ORF")).Destination);
        Assert.Equal(ImportAction.AlreadyThere, plan.Single(i => i.Source == F("P2.JPG")).Action);
        var p3 = plan.Single(i => i.Source == F("P3.JPG"));
        Assert.Equal((Path.Combine(day15, "P3_2.JPG"), ImportAction.Copy), (p3.Destination, p3.Action));
        var video = plan.Single(i => i.Source == F("V4.MP4"));
        Assert.True(video.FromFileTime);
        Assert.Equal(Path.Combine(dest, "2026", "2026-07-16", "V4.MP4"), video.Destination);
    }

    [Fact]
    public void A_changed_copy_with_the_same_name_and_capture_time_counts_as_imported()
    {
        var card = P("card");
        var file = Path.Combine(card, "P1.JPG");
        var target = Path.Combine(P("Pictures"), "2026-07-14", "P1.JPG");
        var taken = new DateTime(2026, 7, 14, 10, 0, 0, DateTimeKind.Unspecified);
        var times = new Dictionary<string, DateTime> { [file] = taken };

        Assert.Equal([target], ImportPlanner.ExistingTargets([file], times, P("Pictures"), "yyyy-MM-dd", exists: p => p == target));
        var same = ImportPlanner.SameFileTest(times, new Dictionary<string, DateTime> { [target] = taken });
        var other = ImportPlanner.SameFileTest(times, new Dictionary<string, DateTime> { [target] = taken.AddSeconds(1) });

        Assert.True(same(file, target));
        Assert.False(other(file, target));
        Assert.Equal(ImportAction.AlreadyThere, ImportPlanner.Plan([file], times, P("Pictures"), "yyyy-MM-dd", sameFile: same, exists: p => p == target).Single().Action);
    }

    [Fact]
    public async Task Copy_creates_folders_keeps_times_and_skips_imported_files()
    {
        var ct = TestContext.Current.CancellationToken;
        var card = Path.Combine(_root, "card");
        Directory.CreateDirectory(card);
        var a = Path.Combine(card, "A.JPG");
        var b = Path.Combine(card, "B.JPG");
        await File.WriteAllTextAsync(a, "photo a", ct);
        await File.WriteAllTextAsync(b, "photo b", ct);
        var stamp = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(a, stamp);
        var dest = Path.Combine(_root, "Pictures");
        var times = new Dictionary<string, DateTime> { [a] = new(2026, 7, 14, 10, 0, 0, DateTimeKind.Unspecified), [b] = new(2026, 7, 14, 11, 0, 0, DateTimeKind.Unspecified) };

        var plan = ImportPlanner.Plan([a, b], times, dest, "yyyy-MM-dd");
        var (copied, failed) = await ImportPlanner.CopyAsync(plan, cancellationToken: ct);

        Assert.Empty(failed);
        Assert.Equal(2, copied.Count);
        var target = Path.Combine(dest, "2026-07-14", "A.JPG");
        Assert.Equal("photo a", await File.ReadAllTextAsync(target, ct));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(target));
        Assert.True(File.Exists(a));

        // Importing the card again: everything is already there.
        var again = ImportPlanner.Plan([a, b], times, dest, "yyyy-MM-dd");
        Assert.All(again, i => Assert.Equal(ImportAction.AlreadyThere, i.Action));
        Assert.Empty((await ImportPlanner.CopyAsync(again, cancellationToken: ct)).Copied);
    }

    [Fact]
    public async Task Exiftool_capture_times_decide_the_folder()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var card = Path.Combine(_root, "card");
        Directory.CreateDirectory(card);
        var photo = Path.Combine(card, "P1.JPG");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "tiny.jpg"), photo);
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-EXIF:DateTimeOriginal=2025:12:31 23:30:00"], "")], [photo]), cancellationToken: ct);

        var times = ImportPlanner.CaptureTimes(await DuplicateFinder.ReadCaptureAsync(runner, [photo], ct));
        var item = Assert.Single(ImportPlanner.Plan([photo], times, Path.Combine(_root, "out"), ImportPlanner.DefaultPattern));

        Assert.False(item.FromFileTime);
        Assert.Equal(Path.Combine(_root, "out", "2025", "2025-12-31", "P1.JPG"), item.Destination);
    }
}
