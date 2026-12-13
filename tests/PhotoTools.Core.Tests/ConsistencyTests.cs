using NodaTime;
using PhotoTools.Core.Checks;
using PhotoTools.Core.ExifTool;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

/// <summary>Inconsistency check: missing date or zone, a different offset, a time out of the series.</summary>
public sealed class ConsistencyTests : IDisposable
{
    private static readonly Duration Hour = Duration.FromHours(1);
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-check-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public void Natural_order_compares_numbers()
    {
        string[] names = ["P10.JPG", "P9.JPG", "p1.jpg", "P100.JPG", "P09a.JPG"];
        Assert.Equal(["p1.jpg", "P9.JPG", "P09a.JPG", "P10.JPG", "P100.JPG"], names.Order(NaturalComparer.Instance));
    }

    [Fact]
    public void Missing_date_missing_zone_and_a_minority_offset_are_reported_per_shot()
    {
        var t = new LocalDateTime(2026, 7, 14, 10, 0);
        CheckInput[] files =
        [
            new(P("a", "P1.ORF"), t, null, "E-M1"),
            new(P("a", "P1.JPG"), t, "+02:00", "E-M1"),
            new(P("a", "P2.JPG"), t.PlusMinutes(1), "+02:00", "E-M1"),
            new(P("a", "P3.JPG"), t.PlusMinutes(2), "+01:00", "E-M1"),
            new(P("a", "P4.JPG"), t.PlusMinutes(3), null, "E-M1"),
            new(P("a", "P5.JPG"), null, null, null),
        ];

        var issues = ConsistencyChecker.Check(files, Hour);

        Assert.Equal(
            [(IssueKind.OtherOffset, "P3.JPG", "+01:00|+02:00"), (IssueKind.NoOffset, "P4.JPG", ""), (IssueKind.NoDate, "P5.JPG", "")],
            issues.Select(i => (i.Kind, Path.GetFileName(i.FullPath), i.Detail)));
    }

    [Fact]
    public void A_time_out_of_its_series_is_found_also_at_the_ends_and_per_camera()
    {
        var t = new LocalDateTime(2026, 7, 14, 10, 0);
        CheckInput[] files =
        [
            new(P("b", "P1.JPG"), t.PlusHours(5), "+02:00", "E-M1"),
            new(P("b", "P2.JPG"), t.PlusMinutes(2), "+02:00", "E-M1"),
            new(P("b", "P3.JPG"), t.PlusMinutes(4), "+02:00", "E-M1"),
            new(P("b", "P9.JPG"), t.PlusMinutes(6), "+02:00", "E-M1"),
            new(P("b", "P10.JPG"), t.PlusDays(-1), "+02:00", "E-M1"),
            new(P("b", "P11.JPG"), t.PlusMinutes(8), "+02:00", "E-M1"),
            new(P("b", "P12.JPG"), t.PlusMinutes(10), "+02:00", "E-M1"),
            new(P("b", "P13.JPG"), t.PlusMinutes(-200), "+02:00", "E-M1"),
            // Another camera with a clock 3 hours off is its own series (not reported).
            new(P("b", "IMG_1.JPG"), t.PlusHours(3), "+02:00", "iPhone"),
            new(P("b", "IMG_2.JPG"), t.PlusHours(3).PlusMinutes(1), "+02:00", "iPhone"),
            new(P("b", "IMG_3.JPG"), t.PlusHours(3).PlusMinutes(2), "+02:00", "iPhone"),
        ];

        var issues = ConsistencyChecker.Check(files, Hour);

        Assert.All(issues, i => Assert.Equal(IssueKind.TimeOutOfSeries, i.Kind));
        Assert.Equal([("P1.JPG", "298"), ("P10.JPG", "1446"), ("P13.JPG", "210")], issues.Select(i => (Path.GetFileName(i.FullPath), i.Detail)).Order());
        Assert.Empty(ConsistencyChecker.Check(files, Duration.FromDays(2)));
    }

    [Fact]
    public async Task Exiftool_reads_dates_offsets_and_camera()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        string[] files = [Copy("P1.JPG"), Copy("P2.JPG"), Copy("P3.JPG")];
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-EXIF:Model=Cam", "-EXIF:DateTimeOriginal=2026:07:14 10:00:00", "-EXIF:OffsetTimeOriginal=+02:00"], "")], files), cancellationToken: ct);
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-EXIF:DateTimeOriginal=2026:07:14 23:00:00", "-EXIF:OffsetTimeOriginal=", "-EXIF:OffsetTime=", "-EXIF:OffsetTimeDigitized="], "")], [files[1]]), cancellationToken: ct);

        var inputs = await ConsistencyChecker.ReadAsync(runner, files, cancellationToken: ct);

        Assert.Equal("Cam", inputs[0].Model);
        Assert.Equal("+02:00", inputs[0].Offset);
        Assert.Null(inputs[1].Offset);
        var issues = ConsistencyChecker.Check(inputs, Hour);
        Assert.Equal([IssueKind.NoOffset, IssueKind.TimeOutOfSeries], issues.Where(i => i.FullPath == files[1]).Select(i => i.Kind));
    }

    private string Copy(string name)
    {
        var path = Path.Combine(_root, name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "tiny.jpg"), path);
        return path;
    }
}
