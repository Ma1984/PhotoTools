using PhotoTools.Core.Browse;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Media;
using PhotoTools.Core.Platform;
using PhotoTools.Core.Thumbnails;

namespace PhotoTools.Core.Tests;

/// <summary>Shell building blocks: RAW+JPG grouping, folder tree roots, thumbnails, opening files.</summary>
public sealed class ShellCoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-shell-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private static MediaFile F(string name)
    {
        var path = TestPaths.P(name);
        return new MediaFile(path, MediaTypes.Classify(path));
    }

    [Fact]
    public void Raw_and_jpg_with_the_same_name_are_one_item_with_the_raw_first()
    {
        var files = new[] { F("P1.JPG"), F("P1.ORF"), F("P2.jpg"), F("P3.ORF"), F("P4.mp4") };

        var items = MediaGrouping.Group(files);

        Assert.Equal(["P1.ORF", "P2.jpg", "P3.ORF", "P4.mp4"], items.Select(i => i.Name));
        var pair = items[0];
        Assert.True(pair.IsGroup);
        Assert.Equal("ORF+JPG", pair.Badge);
        Assert.Equal([TestPaths.P("P1.ORF"), TestPaths.P("P1.JPG")], pair.Paths);
        Assert.False(items[1].IsGroup);
    }

    [Fact]
    public void Separate_option_shows_every_file()
    {
        var files = new[] { F("P1.JPG"), F("P1.ORF") };

        Assert.Equal(2, MediaGrouping.Group(files, separate: true).Count);
    }

    [Fact]
    public void Video_and_ambiguous_names_are_not_grouped()
    {
        var files = new[] { F("A.mov"), F("A.jpg"), F("B.ORF"), F("B.CR2"), F("B.jpg") };

        var items = MediaGrouping.Group(files);

        Assert.Equal(5, items.Count);
        Assert.All(items, i => Assert.False(i.IsGroup));
    }

    [Fact]
    public void Folder_roots_put_favorites_first_without_duplicates_and_skip_missing_folders()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var favorite = Path.Combine(_root, "Fotky 2024");
        Directory.CreateDirectory(favorite);
        var missing = Path.Combine(_root, "gone");
        var drive = Path.GetPathRoot(_root)!;

        var roots = FolderRoots.Build([favorite, missing, pictures], drives: [drive]);

        Assert.Equal(favorite, roots[0].Path);
        Assert.Equal("Fotky 2024", roots[0].Name);
        Assert.Equal(FolderRootKind.Favorite, roots[0].Kind);
        Assert.DoesNotContain(roots, r => r.Path == missing);
        Assert.Equal(roots.Count(r => r.Kind != FolderRootKind.Drive), roots.Where(r => r.Kind != FolderRootKind.Drive).Select(r => r.Path).Distinct().Count());
        Assert.Equal(FolderRootKind.Drive, roots[^1].Kind);
        Assert.Equal(drive, roots[^1].Name);
    }

    [Fact]
    public void Embedded_thumbnail_json_is_parsed_and_the_smallest_image_wins()
    {
        var big = Convert.ToBase64String(new byte[100]);
        var small = Convert.ToBase64String(new byte[10]);
        var json = $$"""
            [{"SourceFile":"a.orf","Orientation":6,"PreviewImage":"base64:{{big}}","JpgFromRaw":"base64:{{small}}"},
             {"SourceFile":"b.jpg","Orientation":"Horizontal"},
             {"SourceFile":"c.jpg","ThumbnailImage":"(Binary data 10 bytes, use -b option to extract)"}]
            """;

        var parsed = EmbeddedThumbnails.Parse(json, ["PreviewImage", "JpgFromRaw"]);

        Assert.Equal(10, parsed[0].Image!.Length);
        Assert.Equal(6, parsed[0].Orientation);
        Assert.Null(parsed[1].Image);
        Assert.Null(parsed[1].Orientation);
        Assert.Null(parsed[2].Image);
    }

    [Fact]
    public void Thumbnail_commands_are_read_only()
    {
        var small = EmbeddedThumbnails.BuildCommand(["a.jpg"], large: false).ToArgFileLines();
        var large = EmbeddedThumbnails.BuildCommand(["a.orf"], large: true).ToArgFileLines();

        Assert.Contains("-ThumbnailImage", small);
        Assert.Contains("-PreviewImage", large);
        Assert.All(small.Concat(large), l => Assert.DoesNotContain("=", l.Replace("filename=utf8", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Exiftool_extracts_the_embedded_thumbnail_with_orientation()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var photo = Copy("thumb.jpg", "Dovolená", "léto.jpg");
        var plain = Copy("tiny.jpg", "plain.jpg");
        var raw = Copy("tiny.orf", "P1.ORF");

        var found = await new EmbeddedThumbnails(new ExifToolRunner(exiftool)).ExtractAsync([photo, plain, raw], TestContext.Current.CancellationToken);

        var image = found[photo];
        Assert.Equal(6, image.Orientation);
        Assert.Equal(0xFF, image.Data[0]);
        Assert.Equal(0xD8, image.Data[1]);
        Assert.False(found.ContainsKey(plain));
        Assert.False(found.ContainsKey(raw));
    }

    [Fact]
    public async Task Ffmpeg_extracts_a_video_frame_as_jpeg()
    {
        var frames = VideoFrames.TryCreate();
        Assert.SkipWhen(frames is null, "ffmpeg is not on PATH");
        var video = Copy("tiny.mp4", "Video", "klip.mp4");

        var jpeg = await frames.ExtractAsync(video, 160, TestContext.Current.CancellationToken);
        var broken = Path.Combine(_root, "broken.mp4");
        await File.WriteAllTextAsync(broken, "not a video", TestContext.Current.CancellationToken);
        var none = await frames.ExtractAsync(broken, 160, TestContext.Current.CancellationToken);

        Assert.NotNull(jpeg);
        Assert.Equal(0xFF, jpeg[0]);
        Assert.Equal(0xD8, jpeg[1]);
        Assert.Null(none);
    }

    [Fact]
    public void Windows_shell_thumbnail_does_not_fail_on_missing_handlers()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows only");
            return;
        }

        var video = Copy("tiny.mp4", "klip.mp4");
        var text = Path.Combine(_root, "missing.mp4");

        // A runner may lack the video thumbnail handler; then null is fine. When there is one, the size is bounded.
        var pixels = WindowsShellThumbnails.TryGet(video, 96);
        if (pixels is not null)
        {
            Assert.InRange(pixels.Width, 1, 512);
            Assert.Equal(pixels.Width * pixels.Height * 4, pixels.Bgra.Length);
        }

        Assert.Null(WindowsShellThumbnails.TryGet(text, 96));
    }

    [Fact]
    public void Cache_keys_change_with_the_file_and_entries_round_trip_and_prune()
    {
        var file = Path.Combine(_root, "a.jpg");
        File.WriteAllBytes(file, [1, 2, 3]);
        var cache = new ThumbnailCache(Path.Combine(_root, "cache"));

        var key = ThumbnailCache.Key(file, 160)!;
        cache.Put(key, [9, 9]);
        Assert.Equal([9, 9], cache.TryGet(key));
        Assert.NotEqual(key, ThumbnailCache.Key(file, 320));
        File.WriteAllBytes(file, [1, 2, 3, 4]);
        Assert.NotEqual(key, ThumbnailCache.Key(file, 160));
        Assert.Null(ThumbnailCache.Key(Path.Combine(_root, "missing.jpg"), 160));

        Assert.Equal(1, cache.Prune(0));
        Assert.Null(cache.TryGet(key));
    }

    [Fact]
    public void Opening_a_file_uses_the_system_handler()
    {
        var info = SystemOpener.StartInfo(Path.Combine(_root, "klip 1.mp4"));

        if (OperatingSystem.IsWindows())
        {
            Assert.True(info.UseShellExecute);
            Assert.EndsWith("klip 1.mp4", info.FileName, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(OperatingSystem.IsMacOS() ? "open" : "xdg-open", info.FileName);
            Assert.Equal([Path.Combine(_root, "klip 1.mp4")], info.ArgumentList);
        }
    }

    [Fact]
    public void Executable_locator_searches_the_given_path()
    {
        var bin = Path.Combine(_root, "bin");
        Directory.CreateDirectory(bin);
        var name = OperatingSystem.IsWindows() ? "tool.exe" : "tool";
        File.WriteAllText(Path.Combine(bin, name), string.Empty);

        Assert.Equal(Path.Combine(bin, name), ExecutableLocator.Find("tool", bin + Path.PathSeparator + Path.Combine(_root, "none")));
        Assert.Null(ExecutableLocator.Find("other", bin));
    }

    private string Copy(string sample, params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }
}

/// <summary>EXIF orientation applied to thumbnail pixels.</summary>
public sealed class OrientationTests
{
    // 2×1 image: pixel A (value 1) left, pixel B (value 2) right. Each pixel is 4 equal bytes.
    private static readonly ThumbnailPixels Source = new(2, 1, [1, 1, 1, 1, 2, 2, 2, 2]);

    [Theory]
    [InlineData(1, 2, 1, new byte[] { 1, 2 })]
    [InlineData(2, 2, 1, new byte[] { 2, 1 })]
    [InlineData(3, 2, 1, new byte[] { 2, 1 })]
    [InlineData(6, 1, 2, new byte[] { 1, 2 })] // rotate 90° clockwise: left pixel goes to the top
    [InlineData(8, 1, 2, new byte[] { 2, 1 })] // rotate 90° counter-clockwise: right pixel goes to the top
    public void Orientation_moves_pixels_like_a_viewer(int orientation, int width, int height, byte[] order)
    {
        var upright = Orientation.Apply(Source, orientation);

        Assert.Equal(width, upright.Width);
        Assert.Equal(height, upright.Height);
        Assert.Equal(order, upright.Bgra.Where((_, i) => i % 4 == 0).ToArray());
    }
}
