using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Library;
using PhotoTools.Core.Media;

namespace PhotoTools.Core.Tests;

/// <summary>Basic facts for the info panel: parsing, raw sidecars, the stamp-based index and a real ExifTool read.</summary>
public sealed class PhotoLibraryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-lib-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public void Parse_reads_date_zone_position_camera_and_size()
    {
        const string json = """
            [{"SourceFile":"/p/a.jpg","EXIF:Make":"OLYMPUS CORPORATION","EXIF:Model":"E-M1MarkII",
              "EXIF:LensModel":"OLYMPUS M.12-40mm F2.8","EXIF:ExposureTime":"1/250","EXIF:FNumber":5.6,"EXIF:ISO":400,
              "EXIF:FocalLength":"40.0 mm","EXIF:DateTimeOriginal":"2026:07:01 10:00:00","EXIF:OffsetTimeOriginal":"+02:00",
              "EXIF:GPSLatitude":50.08,"Composite:GPSLongitude":14.42,"EXIF:GPSAltitude":245.4,"Composite:ImageSize":"6000x4000"},
             {"SourceFile":"/p/b.jpg","EXIF:Make":"Canon","EXIF:Model":"Canon EOS R6","Composite:LensID":"RF24-105mm F4 L IS USM",
              "EXIF:DateTimeOriginal":"2026:07:01 11:00:00"}]
            """;
        var parsed = PhotoFactsReader.Parse(json);
        var a = parsed["/p/a.jpg"];
        Assert.Equal("2026:07:01 10:00:00", a.Taken);
        Assert.Equal("+02:00", a.Offset);
        Assert.True(a.HasPosition);
        Assert.Equal(50.08, a.Latitude);
        Assert.Equal(14.42, a.Longitude);
        Assert.Equal(245.4, a.Altitude);
        Assert.Equal("Olympus E-M1MarkII", a.Camera);
        Assert.Equal("OLYMPUS M.12-40mm F2.8", a.Lens);
        Assert.Equal("1/250 s · f/5.6 · ISO 400 · 40.0 mm", a.ExposureSummary);
        Assert.Equal("6000x4000", a.Dimensions);
        var b = parsed["/p/b.jpg"];
        Assert.Null(b.Offset);
        Assert.False(b.HasPosition);
        Assert.Null(b.Altitude);
        Assert.Equal("Canon EOS R6", b.Camera);
        Assert.Equal("RF24-105mm F4 L IS USM", b.Lens);
    }

    [Fact]
    public void Video_time_comes_from_the_local_creation_date_else_utc_create_date()
    {
        const string json = """
            [{"SourceFile":"/p/a.mp4","QuickTime:CreateDate":"2026:09:14 16:42:07","Keys:CreationDate":"2026:09:14 18:42:07+02:00","QuickTime:Duration":"0:00:12"},
             {"SourceFile":"/p/b.mp4","QuickTime:CreateDate":"2026:09:14 16:42:07"},
             {"SourceFile":"/p/c.mp4","QuickTime:CreateDate":"0000:00:00 00:00:00"}]
            """;
        var parsed = PhotoFactsReader.Parse(json);
        Assert.Equal("2026:09:14 18:42:07", parsed["/p/a.mp4"].Taken);
        Assert.Equal("+02:00", parsed["/p/a.mp4"].Offset);
        Assert.False(parsed["/p/a.mp4"].TakenIsUtc);
        Assert.Equal("0:00:12", parsed["/p/a.mp4"].Duration);
        Assert.Equal("2026:09:14 16:42:07", parsed["/p/b.mp4"].Taken);
        Assert.True(parsed["/p/b.mp4"].TakenIsUtc);
        Assert.Null(parsed["/p/b.mp4"].Offset);
        Assert.Equal(string.Empty, parsed["/p/c.mp4"].Taken);
    }

    [Fact]
    public void Zone_of_an_xmp_date_counts()
    {
        var parsed = PhotoFactsReader.Parse("""[{"SourceFile":"/p/a.xmp","XMP:DateTimeOriginal":"2026:07:01 10:00:00+05:30"}]""");
        Assert.Equal("+05:30", parsed["/p/a.xmp"].Offset);
    }

    [Fact]
    public void Sidecar_zone_and_position_win_over_the_raw_file()
    {
        var raw = PhotoFacts.Empty("/x/a.orf") with { Camera = "Olympus E-M1", Exposure = "1/60", Taken = "2026:07:01 10:00:00", Latitude = 1, Longitude = 2 };
        var side = PhotoFacts.Empty("/x/a.xmp") with { Offset = "+02:00", Latitude = 50, Longitude = 14, Altitude = 300 };
        var merged = PhotoFactsReader.Merge(raw, side);
        Assert.Equal("+02:00", merged.Offset);
        Assert.Equal(50, merged.Latitude);
        Assert.Equal(14, merged.Longitude);
        Assert.Equal(300, merged.Altitude);
        Assert.Equal("Olympus E-M1", merged.Camera);
        Assert.Equal("1/60", merged.Exposure);

        var keep = PhotoFactsReader.Merge(raw, PhotoFacts.Empty("/x/a.xmp"));
        Assert.Equal(1, keep.Latitude);
        Assert.Null(keep.Offset);
    }

    [Fact]
    public async Task Index_reads_only_new_changed_or_forgotten_files()
    {
        var stamps = new Dictionary<string, string> { ["a"] = "1", ["b"] = "1" };
        var reads = new List<string[]>();
        var index = new PhotoIndex(
            (files, _) =>
            {
                reads.Add([.. files]);
                return Task.FromResult<IReadOnlyList<PhotoFacts>>([.. files.Select(f => PhotoFacts.Empty(f) with { Camera = stamps[f] })]);
            },
            f => stamps[f]);
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(2, await index.UpdateAsync(["a", "b"], ct));
        Assert.Equal(0, await index.UpdateAsync(["a", "b"], ct));
        stamps["b"] = "3";
        Assert.Equal(1, await index.UpdateAsync(["a", "b"], ct));
        Assert.Equal(["b"], reads[^1]);
        Assert.Equal("3", index.Get("b")!.Camera);
        Assert.Null(index.Get("c"));

        // ExifTool -P keeps the file time: a tool that wrote the file makes the index forget it.
        index.Forget(["a"]);
        Assert.Null(index.Get("a"));
        Assert.Equal(1, await index.UpdateAsync(["a", "b"], ct));
        Assert.Equal(["a"], reads[^1]);
    }

    [Fact]
    public void File_stamp_follows_the_raw_sidecar()
    {
        var raw = Path.Combine(_root, "P1.ORF");
        File.WriteAllText(raw, "raw");
        var before = PhotoIndex.FileStamp(raw);
        File.WriteAllText(MediaTypes.SidecarPath(raw), "<x/>");
        Assert.NotEqual(before, PhotoIndex.FileStamp(raw));
    }

    [Fact]
    public async Task Exiftool_reads_facts_with_raw_sidecars_and_videos()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var photo = Copy("tiny.jpg", "Výlet & co", "P1.jpg");
        var raw = Copy("tiny.orf", "Výlet & co", "P2.ORF");
        var video = Copy("tiny.mp4", "Výlet & co", "V1.mp4");
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(
            ["-overwrite_original", "-DateTimeOriginal=2026:07:01 10:15:00", "-OffsetTimeOriginal=+02:00",
             "-GPSLatitude=50.08", "-GPSLatitudeRef=N", "-GPSLongitude=14.42", "-GPSLongitudeRef=E", "-GPSAltitude=250", "-GPSAltitudeRef=0"], "")], [photo]),
            cancellationToken: ct);
        var sidecar = MediaTypes.SidecarPath(raw);
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(
            ["-o", sidecar, "-tagsFromFile", "@", "-all", "-XMP-exif:DateTimeOriginal=2026:07:01 10:00:00+05:30", "-XMP-exif:GPSLatitude=49.2", "-XMP-exif:GPSLongitude=16.6"], "")], [raw]),
            cancellationToken: ct);

        var facts = await PhotoFactsReader.ReadAsync(runner, [photo, raw, video], cancellationToken: ct);
        var p = facts[0];
        Assert.Equal(photo, p.FullPath);
        Assert.Equal("2026:07:01 10:15:00", p.Taken);
        Assert.Equal("+02:00", p.Offset);
        Assert.Equal(50.08, p.Latitude!.Value, 5);
        Assert.Equal(250, p.Altitude!.Value, 1);
        Assert.Matches(@"^\d+x\d+$", p.Dimensions);
        var r = facts[1];
        Assert.Equal(raw, r.FullPath);
        Assert.Equal("+05:30", r.Offset);
        Assert.Equal(49.2, r.Latitude!.Value, 5);
        var v = facts[2];
        Assert.Equal("2026:07:15 10:00:00", v.Taken);
        Assert.True(v.TakenIsUtc);
        Assert.Null(v.Offset);
    }

    private string Copy(string sample, params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }
}
