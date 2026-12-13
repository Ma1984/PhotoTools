using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Library;
using PhotoTools.Core.Media;
using PhotoTools.Core.Metadata;

namespace PhotoTools.Core.Tests;

/// <summary>Smart filters: facts parsing, filter rules, the stamp-based index and a real ExifTool read.</summary>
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

    private static PhotoFacts Facts(int rating = 0, string label = "", string[]? keywords = null, bool gps = false, string camera = "", string lens = "")
    {
        return PhotoFacts.Empty("/x/a.jpg") with { Rating = rating, Label = label, Keywords = keywords ?? [], HasPosition = gps, Camera = camera, Lens = lens };
    }

    [Fact]
    public void Parse_reads_all_facts_and_prefers_xmp_rating()
    {
        const string json = """
            [{"SourceFile":"/p/a.jpg","EXIF:Rating":2,"XMP:Rating":4,"XMP:Label":"Red","XMP:HierarchicalSubject":["Místa|Praha","Lidé|Eva"],
              "XMP:Subject":["Praha","Eva"],"IPTC:Keywords":"Praha","EXIF:Make":"OLYMPUS CORPORATION","EXIF:Model":"E-M1MarkII",
              "EXIF:LensModel":"OLYMPUS M.12-40mm F2.8","EXIF:ExposureTime":"1/250","EXIF:FNumber":5.6,"EXIF:ISO":400,
              "EXIF:FocalLength":"40.0 mm","EXIF:DateTimeOriginal":"2026:07:01 10:00:00","EXIF:GPSLatitude":50.08,"Composite:GPSLongitude":14.42},
             {"SourceFile":"/p/b.jpg","EXIF:Rating":3,"EXIF:Make":"Canon","EXIF:Model":"Canon EOS R6","Composite:LensID":"RF24-105mm F4 L IS USM"}]
            """;
        var parsed = PhotoFactsReader.Parse(json);
        var a = parsed["/p/a.jpg"];
        Assert.Equal(4, a.Rating);
        Assert.Equal(ColorLabel.Red, a.Color);
        Assert.Equal(["Místa|Praha", "Lidé|Eva", "Praha", "Eva"], a.Keywords);
        Assert.True(a.HasPosition);
        Assert.Equal("Olympus E-M1MarkII", a.Camera);
        Assert.Equal("OLYMPUS M.12-40mm F2.8", a.Lens);
        Assert.Equal("1/250 s · f/5.6 · ISO 400 · 40.0 mm", a.ExposureSummary);
        var b = parsed["/p/b.jpg"];
        Assert.Equal(3, b.Rating);
        Assert.False(b.HasPosition);
        Assert.Equal("Canon EOS R6", b.Camera);
        Assert.Equal("RF24-105mm F4 L IS USM", b.Lens);
        Assert.Empty(b.Keywords);
    }

    [Fact]
    public void Sidecar_owns_rating_label_keywords_and_adds_position()
    {
        var raw = Facts(rating: 2, label: "Blue", keywords: ["old"], camera: "Olympus E-M1") with { Exposure = "1/60" };
        var side = Facts(rating: 5, keywords: ["new"], gps: true);
        var merged = PhotoFactsReader.Merge(raw, side);
        Assert.Equal(5, merged.Rating);
        Assert.Equal(string.Empty, merged.Label);
        Assert.Equal(["new"], merged.Keywords);
        Assert.True(merged.HasPosition);
        Assert.Equal("Olympus E-M1", merged.Camera);
        Assert.Equal("1/60", merged.Exposure);
    }

    [Fact]
    public void Empty_filter_matches_everything()
    {
        Assert.False(PhotoFilter.None.IsActive);
        Assert.True(PhotoFilter.None.Matches(Facts()));
        Assert.True(PhotoFilter.None.Matches(Facts(rating: -1)));
    }

    [Fact]
    public void Filter_parts_must_all_match()
    {
        var filter = new PhotoFilter { MinRating = 4, Label = ColorLabel.Red, Keyword = "praha", Position = PositionFilter.Without, Camera = "Canon EOS R6", Lens = "RF50" };
        Assert.True(filter.IsActive);
        var good = Facts(5, "Red", ["Místa|Praha"], false, "Canon EOS R6", "RF50");
        Assert.True(filter.Matches(good));
        Assert.False(filter.Matches(good with { Rating = 3 }));
        Assert.False(filter.Matches(good with { Rating = -1 }));
        Assert.False(filter.Matches(good with { Label = "Green" }));
        Assert.False(filter.Matches(good with { Keywords = ["Brno"] }));
        Assert.False(filter.Matches(good with { HasPosition = true }));
        Assert.False(filter.Matches(good with { Camera = "Olympus E-M1" }));
        Assert.False(filter.Matches(good with { Lens = "RF35" }));
        Assert.True(new PhotoFilter { Position = PositionFilter.With }.Matches(Facts(gps: true)));
        Assert.True(new PhotoFilter { Label = ColorLabel.None }.Matches(Facts()));
        Assert.False(new PhotoFilter { Label = ColorLabel.None }.Matches(Facts(label: "Yellow")));
    }

    [Theory]
    [InlineData("Místa|Praha", "mista", true)]
    [InlineData("Lidé|Šárka", "SARKA", true)]
    [InlineData("Praha", "brno", false)]
    public void Keyword_match_ignores_case_and_accents(string keyword, string part, bool expected)
    {
        Assert.Equal(expected, PhotoFilter.ContainsLoose(keyword, part));
    }

    [Fact]
    public async Task Index_reads_only_new_or_changed_files()
    {
        var stamps = new Dictionary<string, string> { ["a"] = "1", ["b"] = "1" };
        var reads = new List<string[]>();
        var index = new PhotoIndex(
            (files, _) =>
            {
                reads.Add([.. files]);
                return Task.FromResult<IReadOnlyList<PhotoFacts>>([.. files.Select(f => PhotoFacts.Empty(f) with { Rating = int.Parse(stamps[f]) })]);
            },
            f => stamps[f]);
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(2, await index.UpdateAsync(["a", "b"], ct));
        Assert.Equal(0, await index.UpdateAsync(["a", "b"], ct));
        stamps["b"] = "3";
        Assert.Equal(1, await index.UpdateAsync(["a", "b"], ct));
        Assert.Equal(["b"], reads[^1]);
        Assert.Equal(3, index.Get("b")!.Rating);
        Assert.Null(index.Get("c"));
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
    public async Task Exiftool_reads_facts_with_raw_sidecars()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var photo = Copy("tiny.jpg", "Výlet & co", "P1.jpg");
        var raw = Copy("tiny.orf", "Výlet & co", "P2.ORF");
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(
            ["-overwrite_original", "-XMP-xmp:Rating=4", "-XMP-xmp:Label=Red", "-XMP-lr:HierarchicalSubject=Místa|Praha & okolí",
             "-GPSLatitude=50.08", "-GPSLatitudeRef=N", "-GPSLongitude=14.42", "-GPSLongitudeRef=E"], "")], [photo]), cancellationToken: ct);
        var sidecar = MediaTypes.SidecarPath(raw);
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-o", sidecar, "-XMP-xmp:Rating=5", "-XMP-dc:Subject=Brno"], "")], [raw]), cancellationToken: ct);

        var facts = await PhotoFactsReader.ReadAsync(runner, [photo, raw], cancellationToken: ct);
        var p = facts[0];
        Assert.Equal(photo, p.FullPath);
        Assert.Equal(4, p.Rating);
        Assert.Equal(ColorLabel.Red, p.Color);
        Assert.Contains("Místa|Praha & okolí", p.Keywords);
        Assert.True(p.HasPosition);
        var r = facts[1];
        Assert.Equal(raw, r.FullPath);
        Assert.Equal(5, r.Rating);
        Assert.Equal(["Brno"], r.Keywords);
        Assert.False(r.HasPosition);
        Assert.True(new PhotoFilter { MinRating = 5, Keyword = "brno" }.Matches(r));
    }

    [Fact]
    public void Details_parse_groups_names_and_lists()
    {
        const string json = """[{"SourceFile":"/p/a.jpg","IFD0:Make":"Canon","ExifIFD:ExposureTime":"1/250","XMP-dc:Subject":["Praha","Brno"],"Composite:ImageSize":"6000x4000","XMP-dc:Title":"A &amp; B"}]""";
        var tags = FileDetails.Parse(json);
        Assert.Equal(new DetailTag("IFD0", "Make", "Canon"), tags[0]);
        Assert.Equal(new DetailTag("XMP-dc", "Subject", "Praha, Brno"), tags[2]);
        Assert.Equal("A & B", tags[4].Value);
        Assert.Empty(FileDetails.Parse(""));
    }

    [Fact]
    public async Task Exiftool_reads_all_details_of_a_file()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var photo = Copy("tiny.jpg", "Výlet", "P1.jpg");
        var tags = await FileDetails.ReadAsync(new ExifToolRunner(exiftool), photo, ct);
        Assert.Contains(tags, t => t.Group == "System" && t.Name == "FileName" && t.Value == "P1.jpg");
        Assert.Contains(tags, t => t.Name == "ImageSize");
        var facts = await PhotoFactsReader.ReadAsync(new ExifToolRunner(exiftool), [photo], cancellationToken: ct);
        Assert.Matches(@"^\d+x\d+$", facts[0].Dimensions);
    }

    private string Copy(string sample, params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }
}
