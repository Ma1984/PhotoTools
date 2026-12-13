using PhotoTools.Core.Duplicates;
using PhotoTools.Core.ExifTool;

namespace PhotoTools.Core.Tests;

/// <summary>Duplicate finder: identical content, same capture time, and the suggested file to keep.</summary>
public sealed class DuplicateTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-dup-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public async Task Identical_files_are_grouped_and_the_plain_name_is_kept()
    {
        var a = Write("IMG_1.jpg", "same bytes");
        var copy = Write("IMG_1 (1).jpg", "same bytes");
        var nested = Write(Path.Combine("sub", "IMG_1 - kopie.jpg"), "same bytes");
        Write("IMG_2.jpg", "same size!");
        Write("IMG_3.jpg", "other");
        Write("empty1.jpg", string.Empty);
        Write("empty2.jpg", string.Empty);

        var groups = await DuplicateFinder.ByContentAsync(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories), cancellationToken: TestContext.Current.CancellationToken);

        var group = Assert.Single(groups);
        Assert.Equal(new[] { a, copy, nested }.Order(StringComparer.Ordinal), group.Files.Select(f => f.FullPath).Order(StringComparer.Ordinal));
        Assert.Equal(a, group.Keep.FullPath);
        Assert.Equal(64, group.Key.Length);
    }

    [Fact]
    public void Same_capture_time_and_camera_are_duplicates_but_raw_jpeg_pairs_are_not()
    {
        var orf = Write("P1.ORF", "raw");
        var jpg = Write("P1.JPG", "jpeg");
        var edit = Write("P1-edit.jpg", "edited");
        var pairOnlyRaw = Write("P2.ORF", "raw2");
        var pairOnlyJpg = Write("P2.JPG", "jpeg2");
        var otherCamera = Write("Q1.jpg", "q");
        var burst = Write("P3.jpg", "burst");
        CaptureInfo[] infos =
        [
            new(orf, "2026:07:01 10:00:00", "12", "E-M1"),
            new(jpg, "2026:07:01 10:00:00", "12", "E-M1"),
            new(edit, "2026:07:01 10:00:00", "12", "E-M1"),
            new(pairOnlyRaw, "2026:07:01 11:00:00", null, "E-M1"),
            new(pairOnlyJpg, "2026:07:01 11:00:00", null, "E-M1"),
            new(otherCamera, "2026:07:01 10:00:00", "12", "iPhone"),
            new(burst, "2026:07:01 10:00:00", "13", "E-M1"),
            new(Write("nodate1.jpg", "x"), null, null, null),
            new(Write("nodate2.jpg", "y"), "0000:00:00 00:00:00", null, null),
        ];

        var group = Assert.Single(DuplicateFinder.ByCaptureTime(infos));

        Assert.Equal(new[] { orf, jpg, edit }.Order(StringComparer.Ordinal), group.Files.Select(f => f.FullPath).Order(StringComparer.Ordinal));
        Assert.Contains("E-M1", group.Key, StringComparison.Ordinal);
    }

    [Fact]
    public void Capture_json_uses_exif_then_quicktime()
    {
        const string json = """
            [{"SourceFile":"/x/a.jpg","EXIF:DateTimeOriginal":"2026:01:02 03:04:05","EXIF:SubSecTimeOriginal":7,"EXIF:Model":"E-M1"},
             {"SourceFile":"/x/b.mp4","QuickTime:CreateDate":"2026:01:02 03:04:06","QuickTime:Model":"Pixel"}]
            """;

        var infos = DuplicateFinder.ParseCapture(json);

        Assert.Equal(("2026:01:02 03:04:05", "7", "E-M1"), (infos[0].DateTimeOriginal, infos[0].SubSec, infos[0].Model));
        Assert.Equal(("2026:01:02 03:04:06", (string?)null, "Pixel"), (infos[1].DateTimeOriginal, infos[1].SubSec, infos[1].Model));
    }

    [Fact]
    public async Task Exiftool_capture_times_find_a_reexported_copy()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var runner = new ExifToolRunner(exiftool);
        var original = Copy("tiny.jpg", "A.jpg");
        var copy = Copy("tiny.jpg", "B.jpg");
        var other = Copy("tiny.jpg", "C.jpg");
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-EXIF:DateTimeOriginal=2026:05:06 07:08:09", "-EXIF:SubSecTimeOriginal=42", "-EXIF:Model=Test"], "")], [original, copy]), cancellationToken: ct);
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-EXIF:DateTimeOriginal=2026:05:06 07:08:10", "-EXIF:Model=Test", "-XMP-dc:Title=edited"], "")], [other]), cancellationToken: ct);
        await runner.RunAsync(new ExifToolCommand("prep", [new ExifToolArgument(["-overwrite_original", "-XMP-dc:Title=edited"], "")], [copy]), cancellationToken: ct);

        var infos = await DuplicateFinder.ReadCaptureAsync(runner, [original, copy, other], ct);
        var group = Assert.Single(DuplicateFinder.ByCaptureTime(infos));
        Assert.Equal([original, copy], group.Files.Select(f => f.FullPath));

        // The files differ in content now, so the content mode finds nothing.
        Assert.Empty(await DuplicateFinder.ByContentAsync([original, copy, other], cancellationToken: ct));
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string Copy(string sample, string name)
    {
        var path = Path.Combine(_root, name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", sample), path);
        return path;
    }
}
