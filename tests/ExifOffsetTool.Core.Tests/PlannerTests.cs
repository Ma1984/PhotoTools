using ExifOffsetTool.Core.Model;
using ExifOffsetTool.Core.Planning;
using NodaTime;
using static ExifOffsetTool.Core.Tests.TestPaths;

namespace ExifOffsetTool.Core.Tests;

public class PlannerTests
{
    private static ScanRecord Record(string path, LocalDateTime? dto = null, LocalDateTime? create = null, string? offsetOriginal = null,
        string? offset = null, string? offsetDigitized = null, string? error = null)
    {
        return new ScanRecord(path, dto, create, offsetOriginal, offset, offsetDigitized, error);
    }

    private static OffsetPlanner Planner(IReadOnlyDictionary<string, string>? zones = null, AmbiguousTimePolicy policy = AmbiguousTimePolicy.Skip)
    {
        return new OffsetPlanner(new ZoneResolver("Europe/Prague", zones), policy);
    }

    [Fact]
    public void Nearest_folder_override_wins_over_parent_and_default()
    {
        var zones = new Dictionary<string, string>
        {
            [P("Trips")] = "America/New_York",
            [P("Trips", "India")] = "Asia/Kolkata",
        };
        var resolver = new ZoneResolver("Europe/Prague", zones);

        var deep = resolver.ResolveForFile(P("Trips", "India", "Day1", "a.jpg"));
        var parent = resolver.ResolveForFile(P("Trips", "USA", "b.jpg"));
        var outside = resolver.ResolveForFile(P("Home", "c.jpg"));

        Assert.Equal("Asia/Kolkata", deep.ZoneId);
        Assert.Equal(ZoneSource.Folder, deep.Source);
        Assert.Equal(P("Trips", "India"), deep.SourceFolder);
        Assert.Equal("America/New_York", parent.ZoneId);
        Assert.Equal("Europe/Prague", outside.ZoneId);
        Assert.Equal(ZoneSource.Default, outside.Source);
        Assert.Null(outside.SourceFolder);
    }

    [Fact]
    public void Folder_zone_applies_to_files_directly_inside_it()
    {
        var resolver = new ZoneResolver("Europe/Prague", new Dictionary<string, string> { [P("India")] = "Asia/Kolkata" });

        Assert.Equal("Asia/Kolkata", resolver.ResolveForFile(P("India", "x.jpg")).ZoneId);
    }

    [Fact]
    public void Planned_offset_uses_resolved_zone()
    {
        var planner = Planner(new Dictionary<string, string> { [P("India")] = "Asia/Kolkata" });
        var file = P("India", "a.jpg");

        var row = planner.PlanFile(Root, file, Record(file, new LocalDateTime(2026, 7, 1, 10, 0)));

        Assert.Equal(PlanStatus.WillWrite, row.Status);
        Assert.Equal("+05:30", row.NewOffsetText);
        Assert.Equal(Path.Combine("India", "a.jpg"), row.RelativePath);
    }

    [Theory]
    [InlineData("+01:00", null, null)]
    [InlineData(null, "+01:00", null)]
    [InlineData(null, null, "+01:00")]
    [InlineData("", null, null)]
    public void Existing_offset_in_any_tag_is_never_planned(string? original, string? offset, string? digitized)
    {
        var file = P("a.jpg");

        var row = Planner().PlanFile(Root, file, Record(file, new LocalDateTime(2026, 7, 1, 10, 0), null, original, offset, digitized));

        Assert.Equal(PlanStatus.HasOffset, row.Status);
        Assert.Null(row.NewOffset);
    }

    [Fact]
    public void File_with_existing_offset_is_not_in_any_write_group()
    {
        var a = P("a.jpg");
        var b = P("b.jpg");
        var plan = Planner().Plan(Root, [
            (a, Record(a, new LocalDateTime(2026, 7, 1, 10, 0))),
            (b, Record(b, new LocalDateTime(2026, 7, 1, 10, 0), offsetOriginal: "+09:00")),
        ]);

        var group = Assert.Single(plan.Groups);
        Assert.Equal(a, Assert.Single(group.Files).FullPath);
        Assert.Equal(1, plan.Summary.HasOffset);
    }

    [Fact]
    public void No_date_is_skipped()
    {
        var file = P("a.jpg");

        var row = Planner().PlanFile(Root, file, Record(file));

        Assert.Equal(PlanStatus.NoDate, row.Status);
        Assert.True(row.IsSkipped);
    }

    [Fact]
    public void CreateDate_is_the_fallback_capture_time()
    {
        var file = P("a.jpg");

        var row = Planner().PlanFile(Root, file, Record(file, null, new LocalDateTime(2026, 1, 15, 8, 0)));

        Assert.Equal("+01:00", row.NewOffsetText);
    }

    [Fact]
    public void DateTimeOriginal_takes_precedence_over_CreateDate()
    {
        var file = P("a.jpg");

        var row = Planner().PlanFile(Root, file, Record(file, new LocalDateTime(2026, 7, 15, 8, 0), new LocalDateTime(2026, 1, 15, 8, 0)));

        Assert.Equal("+02:00", row.NewOffsetText);
    }

    [Fact]
    public void One_folder_across_DST_change_gets_per_file_offsets_and_two_groups()
    {
        var before = P("Trip", "before.jpg");
        var after = P("Trip", "after.jpg");
        var gap = P("Trip", "gap.jpg");
        var plan = Planner().Plan(Root, [
            (before, Record(before, new LocalDateTime(2026, 3, 29, 1, 59))),
            (after, Record(after, new LocalDateTime(2026, 3, 29, 3, 0))),
            (gap, Record(gap, new LocalDateTime(2026, 3, 29, 2, 30))),
        ]);

        Assert.Equal(["+01:00", "+02:00"], plan.Groups.Select(g => g.Offset));
        Assert.Equal(PlanStatus.Nonexistent, plan.Files.Single(f => f.FullPath == gap).Status);
        Assert.Equal(2, plan.FilesToWrite);
    }

    [Theory]
    [InlineData(AmbiguousTimePolicy.Skip, PlanStatus.Ambiguous, null)]
    [InlineData(AmbiguousTimePolicy.Earlier, PlanStatus.WillWrite, "+02:00")]
    [InlineData(AmbiguousTimePolicy.Later, PlanStatus.WillWrite, "+01:00")]
    public void Ambiguous_policy_is_applied_by_planner(AmbiguousTimePolicy policy, PlanStatus status, string? offset)
    {
        var file = P("a.jpg");

        var row = Planner(policy: policy).PlanFile(Root, file, Record(file, new LocalDateTime(2026, 10, 25, 2, 30)));

        Assert.Equal(status, row.Status);
        Assert.Equal(offset, row.NewOffsetText);
    }

    [Fact]
    public void Exiftool_error_and_cloud_only_and_missing_are_skipped_with_status()
    {
        var bad = P("bad.jpg");
        var cloud = P("cloud.jpg");
        var gone = P("gone.jpg");

        var plan = Planner().Plan(Root, [(bad, Record(bad, error: "File format error"))], [cloud], [(gone, "not returned by exiftool")]);

        Assert.Equal(PlanStatus.ReadError, plan.Files.Single(f => f.FullPath == bad).Status);
        Assert.Equal(PlanStatus.CloudOnly, plan.Files.Single(f => f.FullPath == cloud).Status);
        Assert.Equal(PlanStatus.ReadError, plan.Files.Single(f => f.FullPath == gone).Status);
        Assert.Equal(1, plan.Summary.CloudOnly);
        Assert.Empty(plan.Groups);
    }

    [Fact]
    public void Unknown_zone_is_skipped()
    {
        var planner = new OffsetPlanner(new ZoneResolver("Not/AZone"), AmbiguousTimePolicy.Skip);
        var file = P("a.jpg");

        var row = planner.PlanFile(Root, file, Record(file, new LocalDateTime(2026, 7, 1, 10, 0)));

        Assert.Equal(PlanStatus.UnknownZone, row.Status);
    }
}
