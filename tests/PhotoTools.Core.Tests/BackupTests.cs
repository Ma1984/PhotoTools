using PhotoTools.Core.Backups;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Platform;

namespace PhotoTools.Core.Tests;

/// <summary>_original backups: finding, moving to the trash, restoring with ExifTool.</summary>
public sealed class BackupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phototools-bak-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    [Fact]
    public void Backups_are_found_with_their_originals()
    {
        Create("a.jpg", "a.jpg_original", "orphan.ORF_original", "sub/b.xmp", "sub/b.xmp_original", "notes.txt");

        var top = BackupFinder.Find(_root, includeSubfolders: false, TestContext.Current.CancellationToken);
        Assert.Equal(["a.jpg_original", "orphan.ORF_original"], top.Select(b => Path.GetFileName(b.BackupPath)));
        Assert.True(top[0].OriginalExists);
        Assert.Equal(Path.Combine(_root, "a.jpg"), top[0].OriginalPath);
        Assert.False(top[1].OriginalExists);
        Assert.Equal(3, top[0].Size);

        var all = BackupFinder.Find(_root, includeSubfolders: true, TestContext.Current.CancellationToken);
        Assert.Equal(3, all.Count);
        Assert.Empty(BackupFinder.Find(Path.Combine(_root, "missing"), true, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Trash_keeps_the_file_and_where_it_came_from()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the freedesktop trash is the Linux path; Windows uses the recycle bin");
        Create("x/a.jpg_original", "y/a.jpg_original");
        var trash = Path.Combine(_root, "Trash");

        Trash.MoveToTrash(Path.Combine(_root, "x", "a.jpg_original"), trash);
        Trash.MoveToTrash(Path.Combine(_root, "y", "a.jpg_original"), trash);

        Assert.False(File.Exists(Path.Combine(_root, "x", "a.jpg_original")));
        Assert.True(File.Exists(Path.Combine(trash, "files", "a.jpg_original")));
        Assert.True(File.Exists(Path.Combine(trash, "files", "a.2.jpg_original")));
        var info = File.ReadAllText(Path.Combine(trash, "info", "a.jpg_original.trashinfo"));
        Assert.Contains("Path=" + Path.Combine(_root, "x", "a.jpg_original"), info, StringComparison.Ordinal);
        Assert.Contains("DeletionDate=", info, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Exiftool_restores_the_original_and_removes_the_backup()
    {
        var exiftool = ExifToolIntegrationTests.FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var photo = Path.Combine(_root, "Výlet", "P1.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(photo)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "tiny.jpg"), photo);
        var before = await File.ReadAllBytesAsync(photo, ct);
        var runner = new ExifToolRunner(exiftool);
        await runner.RunAsync(new ExifToolCommand("edit", [new ExifToolArgument("-XMP-dc:Title=changed", "")], [photo]), cancellationToken: ct);
        var backup = Assert.Single(BackupFinder.Find(_root, true, ct));
        Assert.NotEqual(before, await File.ReadAllBytesAsync(photo, ct));

        var result = await runner.RunAsync(BackupFinder.BuildRestore([backup.OriginalPath]), cancellationToken: ct);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(before, await File.ReadAllBytesAsync(photo, ct));
        Assert.Empty(BackupFinder.Find(_root, true, ct));
    }

    private void Create(params string[] names)
    {
        foreach (var name in names)
        {
            var path = Path.Combine(_root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "abc");
        }
    }
}
