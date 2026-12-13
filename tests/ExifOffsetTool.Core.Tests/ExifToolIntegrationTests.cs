using ExifOffsetTool.Core.ExifTool;
using ExifOffsetTool.Core.Files;
using ExifOffsetTool.Core.Model;
using ExifOffsetTool.Core.Planning;

namespace ExifOffsetTool.Core.Tests;

/// <summary>End-to-end tests against a real exiftool. Skipped when exiftool is not on PATH.</summary>
public sealed class ExifToolIntegrationTests : IDisposable
{
    private static readonly DateTime FixedMtimeUtc = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private readonly string _root = Directory.CreateTempSubdirectory("exifoffsettool-it-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    internal static string? FindExifTool()
    {
        var name = OperatingSystem.IsWindows() ? "exiftool.exe" : "exiftool";
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim('"'), name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    [Fact]
    public async Task Scan_plan_write_rescan_adds_offsets_and_keeps_existing_ones()
    {
        var exiftool = FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var service = new ExifToolService(new ExifToolRunner(exiftool));

        var summer = await CreateJpegAsync(service, ["Dovolená Šumava", "léto ž.jpg"], "2026:07:15 12:00:00", null, ct);
        var winter = await CreateJpegAsync(service, ["Dovolená Šumava", "zima.JPG"], "2026:01:15 09:30:00", null, ct);
        var india = await CreateJpegAsync(service, ["India", "Day 1", "taj.jpg"], "2026:02:10 07:00:00", null, ct);
        var existing = await CreateJpegAsync(service, ["Plain", "has-offset.jpg"], "2026:07:15 12:00:00", "+09:00", ct);
        var noDate = await CreateJpegAsync(service, ["Plain", "nodate.jpg"], null, null, ct);
        var gap = await CreateJpegAsync(service, ["Plain", "gap.jpg"], "2026:03:29 02:30:00", null, ct);
        foreach (var file in new[] { summer, winter, india, existing, noDate, gap })
        {
            File.SetLastWriteTimeUtc(file, FixedMtimeUtc);
        }

        var existingBytes = await File.ReadAllBytesAsync(existing, ct);
        var zones = new ZoneResolver("Europe/Prague", new Dictionary<string, string> { [Path.Combine(_root, "India")] = "Asia/Kolkata" });
        var planner = new OffsetPlanner(zones, AmbiguousTimePolicy.Skip);

        // Scan -> plan
        var enumerated = FileEnumerator.Enumerate([_root], new ExtensionFilter(ExtensionFilter.DefaultExtensions), true, ct);
        Assert.Equal(6, enumerated.Files.Count);
        var scan = await service.ScanAsync(enumerated.Files, cancellationToken: ct);
        Assert.Empty(scan.Missing);
        var plan = planner.Plan(_root, scan.Records, enumerated.CloudOnly, scan.Missing);

        Assert.Equal(3, plan.FilesToWrite);
        Assert.Equal(["+01:00", "+02:00", "+05:30"], plan.Groups.Select(g => g.Offset));
        Assert.Equal(PlanStatus.HasOffset, Status(plan, existing));
        Assert.Equal(PlanStatus.NoDate, Status(plan, noDate));
        Assert.Equal(PlanStatus.Nonexistent, Status(plan, gap));

        // Write
        var results = await service.WriteAsync(plan, new WriteOptions(), cancellationToken: ct);
        Assert.All(results, r => Assert.True(r.Success, r.StandardError));
        Assert.Equal(3, results.Count);

        // Rescan to verify
        var rescan = await service.ScanAsync(enumerated.Files, cancellationToken: ct);
        var byPath = rescan.Records.ToDictionary(r => r.FullPath, r => r.Record, PathUtil.Comparer);
        AssertOffsets(byPath[summer], "+02:00");
        AssertOffsets(byPath[winter], "+01:00");
        AssertOffsets(byPath[india], "+05:30");

        // Pre-existing offset untouched (and no other tags added to that file).
        Assert.Equal("+09:00", byPath[existing].OffsetTimeOriginal);
        Assert.Null(byPath[existing].OffsetTime);
        Assert.Null(byPath[existing].OffsetTimeDigitized);
        Assert.Equal(existingBytes, await File.ReadAllBytesAsync(existing, ct));

        // Skipped files untouched.
        Assert.False(byPath[noDate].HasAnyOffset);
        Assert.False(byPath[gap].HasAnyOffset);

        // -P preserved the modification time; backups were kept (-overwrite_original is off by default).
        foreach (var file in new[] { summer, winter, india, existing, noDate, gap })
        {
            Assert.Equal(FixedMtimeUtc, File.GetLastWriteTimeUtc(file));
        }

        Assert.True(File.Exists(summer + "_original"));
        Assert.False(File.Exists(existing + "_original"));

        // A second plan finds nothing left to write.
        var replan = planner.Plan(_root, rescan.Records);
        Assert.Equal(0, replan.FilesToWrite);
    }

    [Fact]
    public async Task Create_only_write_mode_never_overwrites_an_offset_added_after_the_scan()
    {
        var exiftool = FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var ct = TestContext.Current.CancellationToken;
        var service = new ExifToolService(new ExifToolRunner(exiftool));
        var file = await CreateJpegAsync(service, ["race.jpg"], "2026:07:15 12:00:00", null, ct);

        var planner = new OffsetPlanner(new ZoneResolver("Europe/Prague"), AmbiguousTimePolicy.Skip);
        var plan = planner.Plan(_root, (await service.ScanAsync([file], cancellationToken: ct)).Records);
        Assert.Equal(1, plan.FilesToWrite);

        // Someone else writes an offset between scan and apply.
        await RunAsync(service, ["-overwrite_original", "-OffsetTimeOriginal=-07:00", file], ct);

        await service.WriteAsync(plan, new WriteOptions(OverwriteOriginal: true), cancellationToken: ct);

        var record = Assert.Single((await service.ScanAsync([file], cancellationToken: ct)).Records).Record;
        Assert.Equal("-07:00", record.OffsetTimeOriginal);
    }

    [Fact]
    public async Task Missing_file_is_reported_not_thrown()
    {
        var exiftool = FindExifTool();
        Assert.SkipWhen(exiftool is null, "exiftool is not on PATH");
        var service = new ExifToolService(new ExifToolRunner(exiftool));

        var result = await service.ScanAsync([Path.Combine(_root, "does-not-exist.jpg")], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(result.Missing);
        Assert.Empty(result.Records);
    }

    [Fact]
    public async Task Missing_exiftool_raises_not_found()
    {
        var runner = new ExifToolRunner(Path.Combine(_root, "no-such-exiftool"));

        Assert.Null(await runner.TryGetVersionAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ExifToolNotFoundException>(
            () => runner.RunAsync(ExifToolArgs.BuildScan([]), cancellationToken: TestContext.Current.CancellationToken));
    }

    private static PlanStatus Status(OffsetPlan plan, string path)
    {
        return plan.Files.Single(f => PathUtil.Comparer.Equals(f.FullPath, path)).Status;
    }

    private static void AssertOffsets(ScanRecord record, string expected)
    {
        Assert.Equal(expected, record.OffsetTimeOriginal);
        Assert.Equal(expected, record.OffsetTime);
        Assert.Equal(expected, record.OffsetTimeDigitized);
    }

    private async Task<string> CreateJpegAsync(ExifToolService service, string[] parts, string? dateTimeOriginal, string? offset, CancellationToken ct)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "tiny.jpg"), path);
        var args = new List<string> { "-overwrite_original" };
        if (dateTimeOriginal is not null)
        {
            args.Add($"-DateTimeOriginal={dateTimeOriginal}");
        }

        if (offset is not null)
        {
            args.Add($"-OffsetTimeOriginal={offset}");
        }

        if (args.Count > 1)
        {
            args.Add(path);
            await RunAsync(service, args, ct);
        }

        return path;
    }

    private static async Task RunAsync(ExifToolService service, IReadOnlyList<string> tokens, CancellationToken ct)
    {
        var arguments = new List<ExifToolArgument> { ExifToolArgs.CharsetFilenameUtf8 };
        arguments.AddRange(tokens.Select(t => new ExifToolArgument(t, "test setup")));
        var result = await service.Runner.RunAsync(new ExifToolCommand("setup", arguments, []), cancellationToken: ct);
        Assert.True(result.ExitCode == 0, result.StandardError);
    }
}
