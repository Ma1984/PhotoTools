using PhotoTools.Core.Gps;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

public class GeoPointTests
{
    [Theory]
    [InlineData(50.0874651234, 14.4212534567, 50.0874651, 14.4212535)]
    [InlineData(-33.8688, 151.2093, -33.8688, 151.2093)]
    [InlineData(10, 190, 10, -170)]
    [InlineData(10, -540, 10, -180)]
    [InlineData(10, 720.5, 10, 0.5)]
    public void Rounds_to_seven_decimals_and_wraps_longitude(double lat, double lon, double expectedLat, double expectedLon)
    {
        var point = new GeoPoint(lat, lon);

        Assert.Equal(expectedLat, point.Latitude, 9);
        Assert.Equal(expectedLon, point.Longitude, 9);
    }

    [Theory]
    [InlineData(90.0001, 0)]
    [InlineData(-91, 0)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void Rejects_invalid_coordinates(double lat, double lon)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GeoPoint(lat, lon));
    }

    [Fact]
    public void Refs_and_texts_are_invariant()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("cs-CZ");
            var point = new GeoPoint(-33.5, -70.25);

            Assert.Equal("S", point.LatitudeRef);
            Assert.Equal("W", point.LongitudeRef);
            Assert.Equal("33.5", point.AbsLatitudeText);
            Assert.Equal("70.25", point.AbsLongitudeText);
            Assert.Equal("-33.5, -70.25", point.ToString());
            Assert.Equal("N", new GeoPoint(0, 0).LatitudeRef);
            Assert.Equal("E", new GeoPoint(0, 0).LongitudeRef);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("50.087465, 14.421253", 50.087465, 14.421253)]
    [InlineData("  -33.5 151.25 ", -33.5, 151.25)]
    [InlineData("49.1;16.6", 49.1, 16.6)]
    public void Parses_pasted_coordinates(string text, double lat, double lon)
    {
        Assert.Equal(new GeoPoint(lat, lon), GeoPoint.TryParse(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("50,08 14,42")]
    [InlineData("91, 0")]
    [InlineData("10, 181")]
    [InlineData("Prague")]
    [InlineData("1, 2, 3")]
    public void Rejects_unparseable_text(string? text)
    {
        Assert.Null(GeoPoint.TryParse(text));
    }
}

public class MediaTypesTests
{
    [Theory]
    [InlineData("a.JPG", MediaKind.Photo)]
    [InlineData("a.heic", MediaKind.Photo)]
    [InlineData("a.dng", MediaKind.Photo)]
    [InlineData("P1010001.ORF", MediaKind.Raw)]
    [InlineData("a.cr3", MediaKind.Raw)]
    [InlineData("a.MOV", MediaKind.Video)]
    [InlineData("a.m2ts", MediaKind.Video)]
    [InlineData("a.xmp", MediaKind.None)]
    [InlineData("a.txt", MediaKind.None)]
    [InlineData("noext", MediaKind.None)]
    public void Classifies_by_extension(string name, MediaKind expected)
    {
        Assert.Equal(expected, MediaTypes.Classify(P(name)));
    }

    [Fact]
    public void Custom_video_list_replaces_the_default()
    {
        var videos = MediaTypes.ParseExtensions("mkv, .webm");

        Assert.Equal(MediaKind.Video, MediaTypes.Classify("a.MKV", videos));
        Assert.Equal(MediaKind.None, MediaTypes.Classify("a.mp4", videos));
    }

    [Theory]
    [InlineData(MediaKind.Photo, MediaFilter.Photos, true)]
    [InlineData(MediaKind.Raw, MediaFilter.Photos, true)]
    [InlineData(MediaKind.Video, MediaFilter.Photos, false)]
    [InlineData(MediaKind.Video, MediaFilter.Videos, true)]
    [InlineData(MediaKind.Raw, MediaFilter.Videos, false)]
    [InlineData(MediaKind.Video, MediaFilter.All, true)]
    [InlineData(MediaKind.None, MediaFilter.All, false)]
    public void Filter_matches(MediaKind kind, MediaFilter filter, bool expected)
    {
        Assert.Equal(expected, MediaTypes.Matches(kind, filter));
    }

    [Fact]
    public void Sidecar_uses_the_lightroom_name()
    {
        Assert.Equal(P("Trip", "P1010001.xmp"), MediaTypes.SidecarPath(P("Trip", "P1010001.ORF")));
    }

    [Fact]
    public void Folder_listing_is_flat_filtered_and_sorted()
    {
        var root = Directory.CreateTempSubdirectory("phototools-media-").FullName;
        try
        {
            foreach (var name in new[] { "b.jpg", "A.ORF", "A.xmp", "clip.mp4", "notes.txt", "c.MOV" })
            {
                File.WriteAllBytes(Path.Combine(root, name), []);
            }

            Directory.CreateDirectory(Path.Combine(root, "sub"));
            File.WriteAllBytes(Path.Combine(root, "sub", "deep.jpg"), []);

            Assert.Equal(["A.ORF", "b.jpg", "c.MOV", "clip.mp4"], MediaFolder.List(root).Select(f => f.Name));
            Assert.Equal(["A.ORF", "b.jpg"], MediaFolder.List(root, MediaFilter.Photos).Select(f => f.Name));
            Assert.Equal(["c.MOV", "clip.mp4"], MediaFolder.List(root, MediaFilter.Videos).Select(f => f.Name));
            Assert.Empty(MediaFolder.List(Path.Combine(root, "missing")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

public class GpsArgsTests
{
    private static readonly GeoPoint Prague = new(50.087465, 14.421253);
    private static readonly GeoPoint Santiago = new(-33.45, -70.66);

    [Fact]
    public void Read_command_is_read_only_json()
    {
        Assert.Equal(
            ["-charset", "filename=utf8", "-json", "-n", "-GPSLatitude", "-GPSLongitude", P("a.jpg")],
            GpsArgs.BuildRead([P("a.jpg")]).ToArgFileLines());
    }

    [Fact]
    public void Photo_gets_exif_tags_with_refs()
    {
        var lines = GpsArgs.BuildWrite(GpsTarget.PhotoInPlace, Santiago, [P("a.jpg")], new WriteOptions()).ToArgFileLines();

        Assert.Equal(
            ["-charset", "filename=utf8", "-P", "-EXIF:GPSLatitude=33.45", "-EXIF:GPSLatitudeRef=S", "-EXIF:GPSLongitude=70.66",
                "-EXIF:GPSLongitudeRef=W", P("a.jpg")],
            lines);
    }

    [Fact]
    public void Photo_xmp_refresh_only_edits_existing_tags()
    {
        var lines = GpsArgs.BuildWrite(GpsTarget.PhotoXmpUpdate, Prague, [P("a.jpg")], new WriteOptions(false, true)).ToArgFileLines();

        Assert.Equal(
            ["-charset", "filename=utf8", "-wm", "w", "-overwrite_original", "-XMP-exif:GPSLatitude=50.087465", "-XMP-exif:GPSLongitude=14.421253",
                P("a.jpg")],
            lines);
    }

    [Fact]
    public void Video_gets_xmp_and_both_quicktime_locations()
    {
        var lines = GpsArgs.BuildWrite(GpsTarget.Video, Santiago, [P("a.mov")], new WriteOptions()).ToArgFileLines();

        Assert.Equal(
            ["-charset", "filename=utf8", "-P", "-XMP-exif:GPSLatitude=-33.45", "-XMP-exif:GPSLongitude=-70.66",
                "-Keys:GPSCoordinates=-33.45, -70.66", "-UserData:GPSCoordinates=-33.45, -70.66", P("a.mov")],
            lines);
    }

    [Fact]
    public void New_sidecar_uses_output_pattern_and_ignores_backup_options()
    {
        var lines = GpsArgs.BuildWrite(GpsTarget.NewSidecar, Prague, [P("P1.ORF")], new WriteOptions(true, true)).ToArgFileLines();

        Assert.Equal(
            ["-charset", "filename=utf8", "-o", "%d%f.xmp", "-tagsFromFile", "@", "-all", "-XMP-exif:GPSLatitude=50.087465", "-XMP-exif:GPSLongitude=14.421253", P("P1.ORF")],
            lines);
    }

    [Fact]
    public void Every_argument_has_an_explanation()
    {
        foreach (var target in (GpsTarget[])[GpsTarget.PhotoInPlace, GpsTarget.PhotoXmpUpdate, GpsTarget.Video, GpsTarget.ExistingSidecar, GpsTarget.NewSidecar])
        {
            var command = GpsArgs.BuildWrite(target, Prague, [P("x")], new WriteOptions(true, true));
            Assert.All(command.Arguments, a => Assert.False(string.IsNullOrWhiteSpace(a.Explanation)));
            Assert.Contains("50.087465", command.Title, StringComparison.Ordinal);
        }

        foreach (var target in (GpsTarget[])[GpsTarget.RemovePhoto, GpsTarget.RemoveVideo, GpsTarget.RemoveSidecar])
        {
            var command = GpsArgs.BuildRemove(target, [P("x")], new WriteOptions(true, true));
            Assert.All(command.Arguments, a => Assert.False(string.IsNullOrWhiteSpace(a.Explanation)));
        }
    }

    [Fact]
    public void Remove_commands_delete_exif_xmp_and_quicktime_positions()
    {
        var photo = GpsArgs.BuildRemove(GpsTarget.RemovePhoto, [P("a.jpg")], new WriteOptions()).ToArgFileLines();
        Assert.Equal(["-charset", "filename=utf8", "-P", "-gps:all=", "-XMP-exif:GPS*=", P("a.jpg")], photo);
        var video = GpsArgs.BuildRemove(GpsTarget.RemoveVideo, [P("v.mp4")], new WriteOptions(OverwriteOriginal: true)).ToArgFileLines();
        Assert.Equal(["-charset", "filename=utf8", "-P", "-overwrite_original", "-XMP-exif:GPS*=", "-Keys:GPSCoordinates=", "-UserData:GPSCoordinates=",
            "-ItemList:GPSCoordinates=", P("v.mp4")], video);
        var sidecar = GpsArgs.BuildRemove(GpsTarget.RemoveSidecar, [P("a.xmp")], new WriteOptions()).ToArgFileLines();
        Assert.Equal(["-charset", "filename=utf8", "-P", "-XMP-exif:GPS*=", P("a.xmp")], sidecar);
        Assert.Throws<ArgumentOutOfRangeException>(() => GpsArgs.BuildRemove(GpsTarget.PhotoInPlace, [P("a.jpg")], new WriteOptions()));
    }
}

public class GpsWritePlanTests
{
    private static readonly GeoPoint Prague = new(50.087465, 14.421253);
    private static readonly GeoPoint Brno = new(49.195, 16.608);

    [Fact]
    public void Routes_each_kind_to_its_target()
    {
        var existingSidecar = P("P2.xmp");
        var plan = GpsWritePlan.Create(
            [
                new(P("a.jpg"), Prague),
                new(P("P1.ORF"), Prague),
                new(P("P2.ORF"), Prague),
                new(P("clip.mp4"), Prague),
                new(P("old.mts"), Prague),
                new(P("notes.txt"), Prague),
            ],
            fileExists: path => path == existingSidecar);

        Assert.Equal(4, plan.FileCount);
        Assert.Equal(
            [GpsTarget.PhotoInPlace, GpsTarget.PhotoXmpUpdate, GpsTarget.Video, GpsTarget.ExistingSidecar, GpsTarget.NewSidecar],
            plan.Groups.Select(g => g.Target));
        Assert.Equal([P("a.jpg")], plan.Groups[0].Files);
        Assert.Equal([P("clip.mp4")], plan.Groups[2].Files);
        Assert.Equal([existingSidecar], plan.Groups[3].Files);
        Assert.Equal([P("P1.ORF")], plan.Groups[4].Files);
        Assert.Equal([P("old.mts"), P("notes.txt")], plan.Skipped.Select(s => s.FullPath));
    }

    [Fact]
    public void Groups_by_position_and_last_assignment_wins()
    {
        var plan = GpsWritePlan.Create(
            [new(P("a.jpg"), Prague), new(P("b.jpg"), Brno), new(P("c.jpg"), Prague), new(P("b.jpg"), Prague), new(P("d.jpg"), Brno)],
            fileExists: _ => false);

        var inPlace = plan.Groups.Where(g => g.Target == GpsTarget.PhotoInPlace).ToList();
        Assert.Equal(4, plan.FileCount);
        Assert.Equal([Prague, Brno], inPlace.Select(g => g.Point));
        Assert.Equal([P("a.jpg"), P("b.jpg"), P("c.jpg")], inPlace[0].Files);
        Assert.Equal([P("d.jpg")], inPlace[1].Files);
    }

    [Fact]
    public void Empty_assignments_give_an_empty_plan()
    {
        var plan = GpsWritePlan.Create([]);

        Assert.Empty(plan.Groups);
        Assert.Equal(0, plan.FileCount);
    }
}

public class GpsJsonParserTests
{
    [Fact]
    public void Reads_signed_numbers_and_strings_and_ignores_partial_positions()
    {
        const string json = """
            [
              {"SourceFile": "C:/Fotky/a.jpg", "GPSLatitude": -33.45, "GPSLongitude": -70.66},
              {"SourceFile": "/f/b.mov", "GPSLatitude": "50.1", "GPSLongitude": "14.4"},
              {"SourceFile": "/f/c.jpg", "GPSLatitude": 50.1},
              {"SourceFile": "/f/d.jpg", "Error": "File not found"},
              {"NoSource": true}
            ]
            """;

        var parsed = GpsJsonParser.Parse(json);

        Assert.Equal(4, parsed.Count);
        Assert.Equal(new GeoPoint(-33.45, -70.66), parsed["C:/Fotky/a.jpg"].Point);
        Assert.Equal(new GeoPoint(50.1, 14.4), parsed["/f/b.mov"].Point);
        Assert.Null(parsed["/f/c.jpg"].Point);
        Assert.Equal("File not found", parsed["/f/d.jpg"].Error);
    }

    [Fact]
    public void Empty_output_gives_nothing()
    {
        Assert.Empty(GpsJsonParser.Parse(" "));
    }
}

public class MapProvidersTests
{
    [Theory]
    [InlineData("https://tile.openstreetmap.org/{z}/{x}/{y}.png", true)]
    [InlineData("https://{s}.tile.example.com/{z}/{x}/{y}@2x.png?key=abc", true)]
    [InlineData("http://localhost:8080/{z}/{y}/{x}", true)]
    [InlineData("https://tile.example.com/{z}/{x}.png", false)]
    [InlineData("tile.example.com/{z}/{x}/{y}.png", false)]
    [InlineData("file:///c:/tiles/{z}/{x}/{y}.png", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Validates_templates(string? template, bool expected)
    {
        Assert.Equal(expected, MapProviders.IsValidTemplate(template));
    }

    [Fact]
    public void Defaults_to_openstreetmap()
    {
        Assert.Same(MapProviders.OpenStreetMap, MapProviders.Resolve(null, null, null));
        Assert.Same(MapProviders.OpenStreetMap, MapProviders.Resolve("unknown", null, null));
        Assert.Same(MapProviders.OpenStreetMap, MapProviders.Resolve("custom", "not a url", "x"));
        Assert.Equal("© OpenStreetMap contributors", MapProviders.OpenStreetMap.Attribution);
        Assert.Equal(MapProviders.OpenStreetMapId, new Settings.AppSettings().MapProviderId);
    }

    [Fact]
    public void Resolves_builtin_and_custom()
    {
        Assert.Same(MapProviders.OpenTopoMap, MapProviders.Resolve("OpenTopoMap", null, null));

        var custom = MapProviders.Resolve("custom", " https://t.example/{z}/{x}/{y}.png ", " © Example ");

        Assert.Equal("https://t.example/{z}/{x}/{y}.png", custom.UrlTemplate);
        Assert.Equal("© Example", custom.Attribution);
    }
}

public class GpsEditSessionTests
{
    private static readonly GeoPoint Prague = new(50.087465, 14.421253);
    private static readonly GeoPoint Brno = new(49.195, 16.608);

    [Fact]
    public void Assign_marks_pending_and_skips_files_already_there()
    {
        var session = new GpsEditSession();
        session.SetReadings([new GpsReading(P("a.jpg"), Prague, GpsSource.File), new GpsReading(P("b.jpg"), null, GpsSource.None)]);
        var changes = 0;
        session.Changed += (_, _) => changes++;

        var marked = session.Assign([P("a.jpg"), P("b.jpg")], Prague);

        Assert.Equal(1, marked);
        Assert.False(session.IsPending(P("a.jpg")));
        Assert.Equal(Prague, session.Pending(P("b.jpg")));
        Assert.Equal(0, session.PendingOverwriteCount);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Effective_prefers_pending_and_overwrites_are_counted()
    {
        var session = new GpsEditSession();
        session.SetReadings([new GpsReading(P("a.jpg"), Prague, GpsSource.File)]);

        session.Assign([P("a.jpg"), P("c.mp4")], Brno);

        Assert.Equal(Brno, session.Effective(P("a.jpg")));
        Assert.Equal(Prague, session.Saved(P("a.jpg")));
        Assert.Equal(1, session.PendingOverwriteCount);
        Assert.Equal(2, session.BuildPlan(fileExists: _ => false).FileCount);

        session.Assign([P("a.jpg")], Prague); // dragged back to where it was
        Assert.False(session.IsPending(P("a.jpg")));
    }

    [Fact]
    public void Revert_selected_or_all()
    {
        var session = new GpsEditSession();
        session.Assign([P("a.jpg"), P("b.jpg"), P("c.jpg")], Prague);

        session.Revert([P("a.jpg")]);
        Assert.Equal(2, session.PendingCount);

        session.Revert();
        Assert.Equal(0, session.PendingCount);
    }

    [Fact]
    public void Complete_save_keeps_files_that_did_not_verify()
    {
        var session = new GpsEditSession();
        session.Assign([P("a.jpg"), P("b.mts")], Prague);

        var failed = session.CompleteSave([new GpsReading(P("a.jpg"), Prague, GpsSource.File), new GpsReading(P("b.mts"), null, GpsSource.None)]);

        Assert.Equal([P("b.mts")], failed);
        Assert.Equal(1, session.PendingCount);
        Assert.Equal(Prague, session.Saved(P("a.jpg")));
    }
}

public class GpsRemovalTests
{
    private static readonly GeoPoint Prague = new(50.087465, 14.421253);

    [Fact]
    public void Remove_marks_only_files_with_a_saved_position_and_drops_pending_ones()
    {
        var session = new GpsEditSession();
        session.SetReadings([new GpsReading(P("a.jpg"), Prague, GpsSource.File), new GpsReading(P("b.jpg"), null, GpsSource.None)]);
        session.Assign([P("b.jpg")], Prague);

        var removed = session.Remove([P("a.jpg"), P("b.jpg")]);

        Assert.Equal(1, removed);
        Assert.True(session.IsRemoval(P("a.jpg")));
        Assert.Null(session.Effective(P("a.jpg")));
        Assert.False(session.IsPending(P("b.jpg")));
        Assert.Equal(1, session.PendingRemovalCount);
        Assert.Equal(1, session.PendingCount);
    }

    [Fact]
    public void Assign_or_revert_cancels_a_removal()
    {
        var session = new GpsEditSession();
        session.SetReadings([new GpsReading(P("a.jpg"), Prague, GpsSource.File), new GpsReading(P("b.jpg"), Prague, GpsSource.File)]);
        session.Remove([P("a.jpg"), P("b.jpg")]);

        session.Assign([P("a.jpg")], new GeoPoint(1, 2));
        session.Revert([P("b.jpg")]);

        Assert.False(session.IsRemoval(P("a.jpg")));
        Assert.False(session.IsRemoval(P("b.jpg")));
        Assert.Equal(0, session.PendingRemovalCount);
    }

    [Fact]
    public void Plan_routes_removals_by_kind_and_skips_raw_files_with_the_position_inside()
    {
        var session = new GpsEditSession();
        session.SetReadings([
            new GpsReading(P("a.jpg"), Prague, GpsSource.File),
            new GpsReading(P("c.mp4"), Prague, GpsSource.File),
            new GpsReading(P("r1.ORF"), Prague, GpsSource.Sidecar),
            new GpsReading(P("r2.ORF"), Prague, GpsSource.File),
        ]);
        session.Remove([P("a.jpg"), P("c.mp4"), P("r1.ORF"), P("r2.ORF")]);

        var plan = session.BuildPlan(fileExists: p => p == P("r1.xmp"));

        Assert.All(plan.Groups, g => Assert.True(g.IsRemoval));
        Assert.Equal([P("a.jpg")], plan.Groups.Single(g => g.Target == GpsTarget.RemovePhoto).Files);
        Assert.Equal([P("c.mp4")], plan.Groups.Single(g => g.Target == GpsTarget.RemoveVideo).Files);
        Assert.Equal([P("r1.xmp")], plan.Groups.Single(g => g.Target == GpsTarget.RemoveSidecar).Files);
        Assert.Equal(P("r2.ORF"), Assert.Single(plan.Skipped).FullPath);
    }

    [Fact]
    public void Complete_save_forgets_removals_that_verified()
    {
        var session = new GpsEditSession();
        session.SetReadings([new GpsReading(P("a.jpg"), Prague, GpsSource.File), new GpsReading(P("b.jpg"), Prague, GpsSource.File)]);
        session.Remove([P("a.jpg"), P("b.jpg")]);

        var failed = session.CompleteSave([new GpsReading(P("a.jpg"), null, GpsSource.None), new GpsReading(P("b.jpg"), Prague, GpsSource.File)]);

        Assert.Equal([P("b.jpg")], failed);
        Assert.False(session.IsRemoval(P("a.jpg")));
        Assert.True(session.IsRemoval(P("b.jpg")));
    }
}

public class GpsCanWriteTests
{
    [Theory]
    [InlineData("a.jpg", true)]
    [InlineData("a.ORF", true)]
    [InlineData("a.mov", true)]
    [InlineData("a.MP4", true)]
    [InlineData("a.mts", false)]
    [InlineData("a.avi", false)]
    [InlineData("a.txt", false)]
    public void Knows_writable_files(string name, bool expected)
    {
        Assert.Equal(expected, GpsWritePlan.CanWrite(P(name)));
    }
}
