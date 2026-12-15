using System.Text;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Model;
using static PhotoTools.Core.Tests.TestPaths;

namespace PhotoTools.Core.Tests;

public class ExifToolArgsTests
{
    [Fact]
    public void Scan_command_has_expected_arguments_then_files()
    {
        var files = new[] { P("a.jpg"), P("b.orf") };

        var lines = ExifToolArgs.BuildScan(files).ToArgFileLines();

        Assert.Equal(
            ["-charset", "filename=utf8", "-json", "-n", "-DateTimeOriginal", "-CreateDate", "-OffsetTimeOriginal", "-OffsetTime",
                "-OffsetTimeDigitized", "-CreationDate", files[0], files[1]],
            lines);
    }

    [Fact]
    public void Write_command_with_defaults_keeps_backups_and_preserves_mtime()
    {
        var lines = ExifToolArgs.BuildWrite("+02:00", [P("a.jpg")], new WriteOptions()).ToArgFileLines();

        Assert.Equal(
            ["-charset", "filename=utf8", "-wm", "cg", "-P", "-OffsetTimeOriginal=+02:00", "-OffsetTime=+02:00", "-OffsetTimeDigitized=+02:00",
                P("a.jpg")],
            lines);
        Assert.DoesNotContain("-overwrite_original", lines);
    }

    [Fact]
    public void Write_command_reflects_options()
    {
        var noP = ExifToolArgs.BuildWrite("-04:00", [P("a.jpg")], new WriteOptions(PreserveModificationTime: false, OverwriteOriginal: true))
            .ToArgFileLines();

        Assert.DoesNotContain("-P", noP);
        Assert.Contains("-overwrite_original", noP);
        Assert.Contains("-OffsetTime=-04:00", noP);
        Assert.Contains("cg", noP);
    }

    [Fact]
    public void Every_argument_has_an_explanation()
    {
        var commands = new[]
        {
            ExifToolArgs.BuildScan([P("a.jpg")]),
            ExifToolArgs.BuildWrite("+05:30", [P("a.jpg")], new WriteOptions(true, true)),
        };

        foreach (var argument in commands.SelectMany(c => c.Arguments))
        {
            Assert.False(string.IsNullOrWhiteSpace(argument.Explanation), argument.Display);
        }
    }

    [Fact]
    public void Display_joins_tokens()
    {
        Assert.Equal("-wm cg", ExifToolArgs.BuildWrite("+01:00", [], new WriteOptions()).Arguments[1].Display);
    }

    [Fact]
    public async Task Non_ascii_paths_are_written_to_argfile_as_utf8_without_bom()
    {
        var file = P("Dovolená Šumava", "Příliš žluťoučký kůň.jpg");
        var command = ExifToolArgs.BuildWrite("+02:00", [file], new WriteOptions());

        var argFile = await ArgFile.WriteTempAsync(command.ToArgFileLines(), TestContext.Current.CancellationToken);
        try
        {
            var bytes = await File.ReadAllBytesAsync(argFile, TestContext.Current.CancellationToken);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "argfile must not start with a BOM");
            var text = Encoding.UTF8.GetString(bytes);
            Assert.Equal(command.ToArgFileText(), text);
            Assert.Contains(file + "\n", text, StringComparison.Ordinal);
            Assert.Equal(command.ToArgFileLines(), text.TrimEnd('\n').Split('\n'));
        }
        finally
        {
            File.Delete(argFile);
        }
    }

    [Fact]
    public void Argfile_rejects_line_breaks_in_arguments()
    {
        Assert.Throws<ArgumentException>(() => ArgFile.Compose(["ok", "bad\nname.jpg"]));
    }
}
