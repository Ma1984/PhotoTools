using System.Text.Json;
using NodaTime;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Model;
using PhotoTools.Core.TimeShift;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

/// <summary>Time shift: date parsing, planning photos and raw sidecars, the command, and real ExifTool.</summary>
public sealed class TimeShiftTests : IDisposable
{
    private const long Hour = 3600;

    private readonly string _root = Directory.CreateTempSubdirectory("phototools-shift-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Theory]
    [InlineData("2024:07:15 12:00:00", "2024:07:15 12:00:00", "")]
    [InlineData("2024:07:15 12:00:00+02:00", "2024:07:15 12:00:00", "+02:00")]
    [InlineData("2024:07:15 12:00:00.25Z", "2024:07:15 12:00:00", "Z")]
    [InlineData("2024:07:15 12:00", "2024:07:15 12:00:00", "")]
    public void Exif_dates_are_parsed_with_fraction_and_zone_kept(string text, string local, string suffix)
    {
        Assert.True(ExifDate.TryParse(text, out var date));
        Assert.Equal(local, (date with { Fraction = string.Empty, Suffix = string.Empty }).ToString());
        Assert.Equal(suffix, date.Suffix);
        Assert.Equal(text.Length == 16 ? text + ":00" : text, date.ToString());
    }

    [Theory]
    [InlineData("0000:00:00 00:00:00")]
    [InlineData("2024:07:15")]
    [InlineData("garbage")]
    [InlineData("")]
    [InlineData(null)]
    public void Unusable_dates_are_rejected(string? text)
    {
        Assert.False(ExifDate.TryParse(text, out _));
    }

    [Fact]
    public void Shifting_crosses_midnight_and_month_ends_and_keeps_the_zone()
    {
        Assert.True(ExifDate.TryParse("2024:02:28 23:30:00+01:00", out var date));
        Assert.Equal("2024:02:29 01:00:00+01:00", date.Plus((long)(1.5 * Hour)).ToString());
        Assert.Equal("2024:02:27 23:30:00+01:00", date.Plus(-24 * Hour).ToString());
    }

    [Fact]
    public void A_photo_moves_every_date_it_has_in_exif_and_xmp()
    {
        var reading = new TimeShiftReading(P("a.jpg"), new Dictionary<string, string>
        {
            ["EXIF:DateTimeOriginal"] = "2024:07:15 12:00:00",
            ["EXIF:CreateDate"] = "2024:07:15 12:00:00",
            ["EXIF:ModifyDate"] = "2024:07:16 08:00:00",
            ["XMP:CreateDate"] = "2024:07:15 12:00:00+02:00",
            ["EXIF:Model"] = "E-M1",
        });

        var file = Assert.Single(TimeShiftPlan.Create([reading], -2 * Hour).Files);

        Assert.Equal(ShiftStatus.WillWrite, file.Status);
        Assert.Equal(ShiftTarget.Photo, file.Target);
        Assert.Equal("E-M1", file.Model);
        Assert.Equal(new LocalDateTime(2024, 7, 15, 10, 0), file.NewCapture!.Value.Local);
        Assert.Equal(
            ["EXIF:DateTimeOriginal=2024:07:15 10:00:00", "EXIF:CreateDate=2024:07:15 10:00:00", "XMP-xmp:CreateDate=2024:07:15 10:00:00+02:00", "EXIF:ModifyDate=2024:07:16 06:00:00"],
            file.Tags.Select(t => $"{t.WriteTag}={t.New}"));
    }

    [Fact]
    public void A_raw_file_uses_its_sidecar_dates_first_and_otherwise_creates_a_sidecar()
    {
        var withSidecar = new TimeShiftReading(
            P("a.orf"),
            new Dictionary<string, string> { ["EXIF:DateTimeOriginal"] = "2024:07:15 12:00:00", ["EXIF:CreateDate"] = "2024:07:15 12:00:00" },
            new Dictionary<string, string> { ["XMP:DateTimeOriginal"] = "2024:07:15 13:00:00+02:00" });
        var without = new TimeShiftReading(P("b.orf"), new Dictionary<string, string> { ["EXIF:DateTimeOriginal"] = "2024:07:15 12:00:00" });

        var plan = TimeShiftPlan.Create([withSidecar, without], Hour);

        var a = plan.Files[0];
        Assert.Equal(ShiftTarget.ExistingSidecar, a.Target);
        Assert.Equal(P("a.xmp"), a.WritePath);
        Assert.Equal(
            ["XMP-exif:DateTimeOriginal=2024:07:15 14:00:00+02:00", "XMP-photoshop:DateCreated=2024:07:15 14:00:00+02:00", "XMP-xmp:CreateDate=2024:07:15 13:00:00"],
            a.Tags.Select(t => $"{t.WriteTag}={t.New}"));
        var b = plan.Files[1];
        Assert.Equal(ShiftTarget.NewSidecar, b.Target);
        Assert.Equal(["XMP-exif:DateTimeOriginal=2024:07:15 13:00:00", "XMP-photoshop:DateCreated=2024:07:15 13:00:00"], b.Tags.Select(t => $"{t.WriteTag}={t.New}"));
    }

    [Fact]
    public void Files_without_a_date_with_an_error_or_with_no_shift_are_not_written()
    {
        var readings = new[]
        {
            new TimeShiftReading(P("a.jpg"), new Dictionary<string, string> { ["EXIF:ModifyDate"] = "2024:07:15 12:00:00" }),
            new TimeShiftReading(P("b.jpg"), new Dictionary<string, string>(), Error: "broken"),
            new TimeShiftReading(P("c.jpg"), new Dictionary<string, string> { ["EXIF:DateTimeOriginal"] = "2024:07:15 12:00:00" }),
        };

        var plan = TimeShiftPlan.Create(readings, Hour);
        Assert.Equal([ShiftStatus.NoDate, ShiftStatus.ReadError, ShiftStatus.WillWrite], plan.Files.Select(f => f.Status));
        Assert.Single(plan.WriteFiles);

        var none = TimeShiftPlan.Create(readings, 0);
        Assert.Equal(ShiftStatus.NoShift, none.Files[2].Status);
        Assert.Null(none.BuildCommand(new WriteOptions()));
    }

    [Fact]
    public void Write_command_has_one_block_per_file()
    {
        var plan = TimeShiftPlan.Create(
        [
            new TimeShiftReading(P("a.jpg"), new Dictionary<string, string> { ["EXIF:DateTimeOriginal"] = "2024:07:15 12:00:00" }),
            new TimeShiftReading(P("b.orf"), new Dictionary<string, string> { ["EXIF:DateTimeOriginal"] = "2024:07:15 12:00:00" }),
        ], 30);

        var lines = plan.BuildCommand(new WriteOptions(PreserveModificationTime: true, OverwriteOriginal: false))!.ToArgFileLines();

        Assert.Equal(
        [
            "-charset", "filename=utf8", "-P", "-EXIF:DateTimeOriginal=2024:07:15 12:00:30", P("a.jpg"),
            "-execute",
            "-charset", "filename=utf8", "-o", P("b.xmp"), "-tagsFromFile", "@", "-all",
            "-XMP-exif:DateTimeOriginal=2024:07:15 12:00:30", "-XMP-photoshop:DateCreated=2024:07:15 12:00:30", P("b.orf"),
        ], lines);
    }

    [Fact]
    public void Json_with_groups_is_parsed_per_file()
    {
        var parsed = TimeShiftService.Parse("""
            [{"SourceFile":"/x/a.jpg","EXIF:DateTimeOriginal":"2024:07:15 12:00:00","EXIF:Model":"E-M1"},
             {"SourceFile":"/x/b.jpg","ExifTool:Error":"File format error"}]
            """);

        Assert.Equal("2024:07:15 12:00:00", parsed[Files.PathUtil.MatchKey("/x/a.jpg")].Tags["EXIF:DateTimeOriginal"]);
        Assert.Equal("File format error", parsed[Files.PathUtil.MatchKey("/x/b.jpg")].Error);
    }

    [Fact]
    public async Task Exiftool_shifts_photos_in_place_and_raw_files_through_sidecars()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var service = new TimeShiftService(runner);
        var newRaw = Copy("tiny.orf", "Výlet", "P1.ORF");
        var oldRaw = Copy("tiny.orf", "Výlet", "P2.ORF");
        var photo = Copy("tiny.jpg", "Výlet", "P3.jpg");
        var rawBytes = await File.ReadAllBytesAsync(newRaw, ct);
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-o", Path.ChangeExtension(oldRaw, ".xmp"), "-tagsFromFile", "@", "-all", "-XMP-dc:Title=Keep me", "-XMP-exif:DateTimeOriginal=2026:07:15 12:00:00+02:00"], "")], [oldRaw]), cancellationToken: ct);
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-EXIF:DateTimeOriginal=2026:07:15 12:00:00", "-EXIF:CreateDate=2026:07:15 12:00:00", "-XMP-xmp:CreateDate=2026:07:15 12:00:00+02:00"], "")], [photo]), cancellationToken: ct);

        var readings = await service.ReadAsync([newRaw, oldRaw, photo], cancellationToken: ct);
        var plan = TimeShiftPlan.Create(readings, -(Hour + 90));
        Assert.Equal(3, plan.WriteFiles.Count);

        var result = await service.WriteAsync(plan, new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);

        Assert.Equal(0, result!.ExitCode);
        Assert.Equal(rawBytes, await File.ReadAllBytesAsync(newRaw, ct));
        var again = TimeShiftPlan.Create(await service.ReadAsync([newRaw, oldRaw, photo], cancellationToken: ct), 0);
        Assert.All(again.Files, f => Assert.Equal(new LocalDateTime(2026, 7, 15, 10, 58, 30), f.Capture!.Value.Local));
        var sidecar = await TagsAsync(runner, Path.ChangeExtension(oldRaw, ".xmp"), ct);
        Assert.Equal("Keep me", sidecar.GetProperty("Title").GetString());
        Assert.Equal("2026:07:15 10:58:30+02:00", sidecar.GetProperty("DateTimeOriginal").GetString());
        var created = await TagsAsync(runner, Path.ChangeExtension(newRaw, ".xmp"), ct);
        Assert.Equal("2026:07:15 10:58:30", created.GetProperty("DateTimeOriginal").GetString());
        Assert.Equal("E-M5MarkIII", created.GetProperty("Model").GetString());
        var jpg = await TagsAsync(runner, photo, ct);
        Assert.Equal("2026:07:15 10:58:30", jpg.GetProperty("DateTimeOriginal").GetString());
        Assert.Equal("2026:07:15 10:58:30+02:00", Assert.Single(again.Files, f => f.FullPath == photo).Tags.Single(t => t.WriteTag == "XMP-xmp:CreateDate").Old.ToString());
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
