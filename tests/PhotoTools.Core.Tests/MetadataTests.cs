using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Metadata;
using PhotoTools.Core.Model;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

/// <summary>Star rating and color label: values, planning, and real ExifTool.</summary>
public sealed class MetadataTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-meta-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Theory]
    [InlineData("3", "3")]
    [InlineData("4.0", "4")]
    [InlineData("0", "")]
    [InlineData("-1", "-1")]
    [InlineData("7", "")]
    [InlineData("", "")]
    [InlineData("abc", "")]
    public void Ratings_are_normalized(string value, string expected)
    {
        Assert.Equal(expected, MetadataValues.Normalize(MetadataField.Rating, value));
    }

    [Fact]
    public void Stars_and_label_colors()
    {
        Assert.Equal("★★★", MetadataValues.Stars("3"));
        Assert.Equal("✕", MetadataValues.Stars("-1"));
        Assert.Equal(string.Empty, MetadataValues.Stars(string.Empty));
        Assert.Equal(ColorLabel.Red, MetadataValues.ColorOf("Red"));
        Assert.Equal(ColorLabel.Green, MetadataValues.ColorOf("zelená"));
        Assert.Equal(ColorLabel.None, MetadataValues.ColorOf("To print"));
        Assert.Equal("Purple", MetadataValues.LabelValue(ColorLabel.Purple));
        Assert.Equal(string.Empty, MetadataValues.LabelValue(ColorLabel.None));
    }

    [Fact]
    public void Parse_prefers_xmp_and_falls_back_to_exif_rating()
    {
        const string json = """
            [{"SourceFile":"/x/a.jpg","XMP:Rating":4,"EXIF:Rating":2,"XMP:Label":"Red"},
             {"SourceFile":"/x/b.jpg","EXIF:Rating":3},
             {"SourceFile":"/x/c.jpg"}]
            """;

        var parsed = MetadataService.Parse(json);

        var a = parsed.Values.Single(r => r.FullPath.EndsWith("a.jpg", StringComparison.Ordinal));
        Assert.Equal("4", a[MetadataField.Rating]);
        Assert.Equal("Red", a[MetadataField.Label]);
        Assert.True(a.HasExifRating);
        Assert.Equal("3", parsed.Values.Single(r => r.FullPath.EndsWith("b.jpg", StringComparison.Ordinal))[MetadataField.Rating]);
        var c = parsed.Values.Single(r => r.FullPath.EndsWith("c.jpg", StringComparison.Ordinal));
        Assert.Equal(string.Empty, c[MetadataField.Rating]);
        Assert.False(c.HasExifRating);
    }

    [Fact]
    public void Session_tracks_changes_and_plans_grouped_assignments()
    {
        var session = new MetadataEditSession();
        session.SetReadings([
            new MetadataReading(P("a.jpg"), new Dictionary<MetadataField, string> { [MetadataField.Rating] = "2" }, HasExifRating: true),
            new MetadataReading(P("b.jpg"), new Dictionary<MetadataField, string>()),
            new MetadataReading(P("c.orf"), new Dictionary<MetadataField, string>()),
            new MetadataReading(P("d.mts"), new Dictionary<MetadataField, string>()),
        ]);

        Assert.Equal(4, session.Set([P("a.jpg"), P("b.jpg"), P("c.orf"), P("d.mts")], MetadataField.Rating, "5"));
        Assert.Equal(1, session.Set([P("b.jpg")], MetadataField.Label, "Green"));
        Assert.Equal(0, session.Set([P("x.jpg")], MetadataField.Rating, "1"));
        Assert.Equal("5", session.Effective(P("a.jpg"), MetadataField.Rating));
        Assert.True(session.IsPending(P("b.jpg"), MetadataField.Label));
        Assert.Equal(4, session.PendingCount);

        var plan = session.BuildPlan(fileExists: _ => false);

        Assert.Equal(3, plan.FileCount);
        Assert.Equal(P("d.mts"), Assert.Single(plan.Skipped).FullPath);
        var photos = plan.Groups.Where(g => g.Target == MetadataTarget.Photo).ToList();
        Assert.Equal(2, photos.Count);
        Assert.Equal(["-XMP-xmp:Rating=5", "-EXIF:Rating=5"], photos.Single(g => g.Files.Contains(P("a.jpg"))).Operations.SelectMany(o => o.Tokens));
        Assert.Equal(["-XMP-xmp:Rating=5", "-XMP-xmp:Label=Green"], photos.Single(g => g.Files.Contains(P("b.jpg"))).Operations.SelectMany(o => o.Tokens));
        var raw = plan.Groups.Single(g => g.Target == MetadataTarget.NewSidecar);
        var lines = raw.BuildCommand(new WriteOptions()).ToArgFileLines();
        Assert.Contains("%d%f.xmp", lines);
        Assert.True(lines.ToList().IndexOf("-tagsFromFile") < lines.ToList().IndexOf("-XMP-xmp:Rating=5"));

        // Clearing writes an empty assignment; setting a value back to what was read leaves nothing pending.
        session.Set([P("b.jpg")], MetadataField.Label, string.Empty);
        session.Set([P("b.jpg"), P("c.orf"), P("d.mts")], MetadataField.Rating, "0");
        session.Set([P("a.jpg")], MetadataField.Rating, "2");
        Assert.Equal(0, session.PendingCount);
        session.Set([P("a.jpg")], MetadataField.Rating, null);
        Assert.Equal(["-XMP-xmp:Rating=", "-EXIF:Rating="], session.BuildPlan(fileExists: _ => false).Groups.Single().Operations.SelectMany(o => o.Tokens));
    }

    [Fact]
    public void Title_and_caption_are_escaped_and_mirrored_to_iptc_only_when_the_photo_has_it()
    {
        Assert.Equal("Line 1\nTom & Jerry", MetadataValues.Normalize(MetadataField.Caption, "  Line 1  \r\nTom & Jerry\t "));
        Assert.Equal("a&amp;b &lt;c&gt;&#xa;d", MetadataValues.EscapeForArgFile("a&b <c>\nd"));
        var session = new MetadataEditSession();
        session.SetReadings([
            new MetadataReading(P("a.jpg"), new Dictionary<MetadataField, string>(), HasIptc: true),
            new MetadataReading(P("b.jpg"), new Dictionary<MetadataField, string>()),
            new MetadataReading(P("c.orf"), new Dictionary<MetadataField, string>(), HasIptc: true),
        ]);

        session.Set([P("a.jpg"), P("b.jpg"), P("c.orf")], MetadataField.Title, "Žďár");
        session.Set([P("a.jpg"), P("b.jpg"), P("c.orf")], MetadataField.Caption, "Line 1\nA & B");
        var plan = session.BuildPlan(fileExists: _ => true);

        var iptc = plan.Groups.Single(g => g.Files.Contains(P("a.jpg")));
        Assert.Equal(
            ["-XMP-dc:Title=Žďár", "-IPTC:ObjectName=Žďár", "-XMP-dc:Description=Line 1&#xa;A &amp; B", "-IPTC:Caption-Abstract=Line 1&#xa;A &amp; B"],
            iptc.Operations.SelectMany(o => o.Tokens));
        var lines = iptc.BuildCommand(new WriteOptions()).ToArgFileLines();
        Assert.Contains("-E", lines);
        Assert.Contains("-codedcharacterset=utf8", lines);
        Assert.DoesNotContain(plan.Groups.Single(g => g.Files.Contains(P("b.jpg"))).Operations.SelectMany(o => o.Tokens), t => t.StartsWith("-IPTC", StringComparison.Ordinal));
        Assert.Equal(MetadataTarget.ExistingSidecar, plan.Groups.Single(g => g.Files.Contains(P("c.xmp"))).Target);
    }

    [Fact]
    public async Task Exiftool_writes_rating_and_label_to_photos_sidecars_and_videos()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var service = new MetadataService(runner);
        var photo = Copy("tiny.jpg", "Výlet", "P1.jpg");
        var raw = Copy("tiny.orf", "Výlet", "P2.ORF");
        var video = Copy("tiny.mp4", "Výlet", "V3.mp4");
        var rawBytes = await File.ReadAllBytesAsync(raw, ct);
        string[] files = [photo, raw, video];

        // Windows Explorer style EXIF rating on the photo: it is read and kept in step.
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-EXIF:Rating=2"], "")], [photo]), cancellationToken: ct);
        var session = new MetadataEditSession();
        session.SetReadings(await service.ReadAsync(files, cancellationToken: ct));
        Assert.Equal("2", session.Saved(photo, MetadataField.Rating));
        Assert.Equal(string.Empty, session.Saved(raw, MetadataField.Rating));

        session.Set(files, MetadataField.Rating, "4");
        session.Set(files, MetadataField.Label, MetadataValues.LabelValue(ColorLabel.Yellow));
        var results = await service.WriteAsync(session.BuildPlan(), new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);
        Assert.All(results, r => Assert.Equal(0, r.Result.ExitCode));

        Assert.Empty(session.CompleteSave(await service.ReadAsync(files, cancellationToken: ct)));
        Assert.All(files, f => Assert.Equal("4", session.Saved(f, MetadataField.Rating)));
        Assert.All(files, f => Assert.Equal("Yellow", session.Saved(f, MetadataField.Label)));
        Assert.Equal(rawBytes, await File.ReadAllBytesAsync(raw, ct));
        Assert.True(File.Exists(Path.ChangeExtension(raw, ".xmp")));
        var exif = await runner.RunAsync(new ExifToolCommand("read", [new ExifToolArgument(["-s3", "-EXIF:Rating"], "")], [photo]), echoStdout: false, cancellationToken: ct);
        Assert.Equal("4", exif.StandardOutput.Trim());

        // Title and a caption with two lines, Czech letters and HTML characters; IPTC follows on a photo that has IPTC.
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-IPTC:Keywords=x", "-codedcharacterset=utf8"], "")], [photo]), cancellationToken: ct);
        session = new MetadataEditSession();
        session.SetReadings(await service.ReadAsync(files, cancellationToken: ct));
        Assert.True(session.Reading(photo)!.HasIptc);
        session.Set(files, MetadataField.Title, "Výlet <Žďár>");
        session.Set(files, MetadataField.Caption, "Řádek 1\nTom & Jerry");
        results = await service.WriteAsync(session.BuildPlan(), new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);
        Assert.All(results, r => Assert.Equal(0, r.Result.ExitCode));
        Assert.Empty(session.CompleteSave(await service.ReadAsync(files, cancellationToken: ct)));
        Assert.All(files, f => Assert.Equal("Řádek 1\nTom & Jerry", session.Saved(f, MetadataField.Caption)));
        Assert.All(files, f => Assert.Equal("Výlet <Žďár>", session.Saved(f, MetadataField.Title)));
        var iptc = await runner.RunAsync(new ExifToolCommand("read", [new ExifToolArgument(["-s3", "-IPTC:ObjectName"], "")], [photo]), echoStdout: false, cancellationToken: ct);
        Assert.Equal("Výlet <Žďár>", iptc.StandardOutput.Trim());

        // Clearing removes the tags again (the sidecar now exists and is edited in place).
        session.Set(files, MetadataField.Title, null);
        session.Set(files, MetadataField.Caption, null);
        session.Set(files, MetadataField.Rating, null);
        session.Set(files, MetadataField.Label, null);
        results = await service.WriteAsync(session.BuildPlan(), new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);
        Assert.All(results, r => Assert.Equal(0, r.Result.ExitCode));
        Assert.Contains(results, r => r.Group.Target == MetadataTarget.ExistingSidecar);
        Assert.Empty(session.CompleteSave(await service.ReadAsync(files, cancellationToken: ct)));
        Assert.All(files, f => Assert.Equal(string.Empty, session.Saved(f, MetadataField.Rating) + session.Saved(f, MetadataField.Label) + session.Saved(f, MetadataField.Title) + session.Saved(f, MetadataField.Caption)));
    }

    [Fact]
    public void Template_values_skip_empty_fields_and_fill_the_year()
    {
        var template = new MetadataTemplate { Name = "Me", Creator = " Jan Novák ", Rights = "© {year} Jan Novák", Website = "" };
        var values = template.Values(2026);
        Assert.Equal(2, values.Count);
        Assert.Equal("Jan Novák", values[MetadataField.Creator]);
        Assert.Equal("© 2026 Jan Novák", values[MetadataField.Rights]);
        var copy = template.Copy();
        copy.Name = "Other";
        Assert.Equal("Me", template.Name);
    }

    [Fact]
    public void Creator_and_rights_get_iptc_twins_contact_stays_xmp()
    {
        var change = new MetadataWritePlan.FileChange(P("a.jpg"), new Dictionary<MetadataField, string>
        {
            [MetadataField.Creator] = "Jan",
            [MetadataField.Rights] = "© Jan",
            [MetadataField.Email] = "jan@example.com",
        }, HasIptc: true);
        var plan = MetadataWritePlan.Create([change], fileExists: _ => false);
        var tokens = Assert.Single(plan.Groups).Operations.SelectMany(o => o.Tokens).ToList();
        Assert.Equal(["-XMP-dc:Creator=Jan", "-IPTC:By-line=Jan", "-XMP-dc:Rights=© Jan", "-IPTC:CopyrightNotice=© Jan", "-XMP-iptcCore:CreatorWorkEmail=jan@example.com"], tokens);
    }

    [Fact]
    public async Task Exiftool_writes_template_fields_to_photo_and_raw_sidecar()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var service = new MetadataService(runner);
        var photo = Copy("tiny.jpg", "Šablona", "P1.jpg");
        var raw = Copy("tiny.orf", "Šablona", "P2.ORF");
        string[] files = [photo, raw];
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-IPTC:Keywords=x", "-codedcharacterset=utf8"], "")], [photo]), cancellationToken: ct);
        var session = new MetadataEditSession();
        session.SetReadings(await service.ReadAsync(files, cancellationToken: ct));
        var template = new MetadataTemplate { Creator = "Jan Novák", Rights = "© {year} Jan Novák & spol.", Email = "jan@example.com", Website = "https://example.com", Phone = "+420 123 456 789" };
        foreach (var (field, value) in template.Values(2026))
        {
            session.Set(files, field, value);
        }

        var results = await service.WriteAsync(session.BuildPlan(), new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);
        Assert.All(results, r => Assert.Equal(0, r.Result.ExitCode));
        Assert.Empty(session.CompleteSave(await service.ReadAsync(files, cancellationToken: ct)));
        foreach (var file in files)
        {
            Assert.Equal("Jan Novák", session.Saved(file, MetadataField.Creator));
            Assert.Equal("© 2026 Jan Novák & spol.", session.Saved(file, MetadataField.Rights));
            Assert.Equal("jan@example.com", session.Saved(file, MetadataField.Email));
            Assert.Equal("https://example.com", session.Saved(file, MetadataField.Website));
            Assert.Equal("+420 123 456 789", session.Saved(file, MetadataField.Phone));
        }

        var iptc = await runner.RunAsync(new ExifToolCommand("read", [new ExifToolArgument(["-s3", "-IPTC:By-line", "-IPTC:CopyrightNotice"], "")], [photo]), echoStdout: false, cancellationToken: ct);
        Assert.Equal(["Jan Novák", "© 2026 Jan Novák & spol."], iptc.StandardOutput.Trim().Split('\n').Select(l => l.Trim()));
    }

    private string Copy(string sample, params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }
}
