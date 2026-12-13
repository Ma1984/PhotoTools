using PhotoTools.Core.ExifTool;

namespace PhotoTools.Core.Tests;

/// <summary>The Windows release bundles ExifTool next to PhotoTools.exe; a bare name finds it there first.</summary>
public sealed class BundledExifToolTests : IDisposable
{
    private readonly string _app = Directory.CreateTempSubdirectory("phototools-app-dir-").FullName;

    public void Dispose()
    {
        Directory.Delete(_app, recursive: true);
    }

    [Fact]
    public void Bare_name_prefers_the_bundled_copy_then_the_path()
    {
        Assert.Equal("exiftool.exe", ExifToolRunner.ResolvePath("exiftool.exe", _app));

        File.WriteAllText(Path.Combine(_app, "exiftool.exe"), string.Empty);
        Assert.Equal(Path.Combine(_app, "exiftool.exe"), ExifToolRunner.ResolvePath("exiftool.exe", _app));

        Directory.CreateDirectory(Path.Combine(_app, "exiftool"));
        File.WriteAllText(Path.Combine(_app, "exiftool", "exiftool.exe"), string.Empty);
        Assert.Equal(Path.Combine(_app, "exiftool", "exiftool.exe"), ExifToolRunner.ResolvePath("exiftool.exe", _app));
    }

    [Fact]
    public void A_configured_path_is_used_as_it_is()
    {
        var own = Path.Combine(_app, "tools", "exiftool.exe");
        Assert.Equal(own, ExifToolRunner.ResolvePath(own, _app));
    }
}
