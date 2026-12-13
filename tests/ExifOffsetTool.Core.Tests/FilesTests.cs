using ExifOffsetTool.Core.Files;
using ExifOffsetTool.Core.Model;
using ExifOffsetTool.Core.Settings;
using static ExifOffsetTool.Core.Tests.TestPaths;

namespace ExifOffsetTool.Core.Tests;

public class FilesTests
{
    [Theory]
    [InlineData(FileAttributes.Normal, false)]
    [InlineData(FileAttributes.Archive | FileAttributes.ReadOnly, false)]
    [InlineData((FileAttributes)0x1000, true)]
    [InlineData((FileAttributes)0x40000, true)]
    [InlineData((FileAttributes)0x400000 | FileAttributes.Archive, true)]
    public void Online_only_attributes_are_detected(FileAttributes attributes, bool expected)
    {
        Assert.Equal(expected, CloudFileDetector.IsOnlineOnly(attributes));
    }

    [Fact]
    public void Extension_filter_is_case_insensitive_and_tolerant()
    {
        var filter = new ExtensionFilter(" ORF, .jpg;*.Jpeg dng ");

        Assert.True(filter.Matches("a.orf"));
        Assert.True(filter.Matches("b.JPG"));
        Assert.True(filter.Matches("c.jpeg"));
        Assert.True(filter.Matches("d.DNG"));
        Assert.False(filter.Matches("e.png"));
        Assert.False(filter.Matches("f.jpg_original"));
        Assert.False(filter.Matches("noext"));
    }

    [Fact]
    public void Nested_checked_folders_are_collapsed()
    {
        var result = FileEnumerator.RemoveNested([P("A", "B"), P("A"), P("AB"), P("A", "B", "C")]);

        Assert.Equal([P("A"), P("AB")], result.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Enumerates_matching_files_recursively_without_duplicates()
    {
        var root = Directory.CreateTempSubdirectory("exifoffsettool-enum-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Sub", "Deeper"));
            File.WriteAllText(Path.Combine(root, "a.JPG"), "");
            File.WriteAllText(Path.Combine(root, "b.txt"), "");
            File.WriteAllText(Path.Combine(root, "Sub", "c.orf"), "");
            File.WriteAllText(Path.Combine(root, "Sub", "Deeper", "d.dng"), "");
            File.WriteAllText(Path.Combine(root, "Sub", "c.orf_original"), "");

            var result = FileEnumerator.Enumerate([root, Path.Combine(root, "Sub")], new ExtensionFilter(ExtensionFilter.DefaultExtensions), true,
                TestContext.Current.CancellationToken);

            Assert.Equal(3, result.Files.Count);
            Assert.Empty(result.CloudOnly);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Relative_path_is_relative_to_root()
    {
        Assert.Equal(Path.Combine("x", "y.jpg"), PathUtil.Relative(Root, P("x", "y.jpg")));
        Assert.True(PathUtil.IsSameOrUnder(P("x"), Root));
        Assert.False(PathUtil.IsSameOrUnder(Root + "2", Root));
    }

    [Fact]
    public void Settings_round_trip()
    {
        var dir = Directory.CreateTempSubdirectory("exifoffsettool-settings-").FullName;
        try
        {
            var store = new SettingsStore(Path.Combine(dir, "sub", "settings.json"));
            var settings = store.Load();
            Assert.Equal("Europe/Prague", settings.DefaultZoneId);
            Assert.True(settings.KeepBackups);
            Assert.True(settings.PreserveModificationTime);

            settings.FolderZones[P("India")] = "Asia/Kolkata";
            settings.AmbiguousPolicy = AmbiguousTimePolicy.Later;
            store.Save(settings);
            var loaded = store.Load();

            Assert.Equal("Asia/Kolkata", loaded.FolderZones[P("India")]);
            Assert.Equal(AmbiguousTimePolicy.Later, loaded.AmbiguousPolicy);
            Assert.False(loaded.ToWriteOptions().OverwriteOriginal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
