using ExifOffsetTool.Core.Model;
using ExifOffsetTool.Core.Planning;
using NodaTime;

namespace ExifOffsetTool.Core.Tests;

public class OffsetCalculatorTests
{
    private static readonly DateTimeZone Prague = OffsetCalculator.FindZone("Europe/Prague")!;

    private static string? Compute(string zoneId, LocalDateTime local, AmbiguousTimePolicy policy = AmbiguousTimePolicy.Skip)
    {
        var result = OffsetCalculator.Compute(OffsetCalculator.FindZone(zoneId)!, local, policy);
        return result.Offset is { } offset ? OffsetFormatter.Format(offset) : null;
    }

    [Fact]
    public void Prague_spring_gap_0230_is_nonexistent()
    {
        var result = OffsetCalculator.Compute(Prague, new LocalDateTime(2026, 3, 29, 2, 30), AmbiguousTimePolicy.Earlier);

        Assert.Equal(PlanStatus.Nonexistent, result.Status);
        Assert.Null(result.Offset);
    }

    [Fact]
    public void Prague_spring_0159_is_winter_time()
    {
        Assert.Equal("+01:00", Compute("Europe/Prague", new LocalDateTime(2026, 3, 29, 1, 59)));
    }

    [Fact]
    public void Prague_spring_0300_is_summer_time()
    {
        Assert.Equal("+02:00", Compute("Europe/Prague", new LocalDateTime(2026, 3, 29, 3, 0)));
    }

    [Theory]
    [InlineData(AmbiguousTimePolicy.Skip, null)]
    [InlineData(AmbiguousTimePolicy.Earlier, "+02:00")]
    [InlineData(AmbiguousTimePolicy.Later, "+01:00")]
    public void Prague_autumn_0230_is_ambiguous_and_follows_policy(AmbiguousTimePolicy policy, string? expected)
    {
        var result = OffsetCalculator.Compute(Prague, new LocalDateTime(2026, 10, 25, 2, 30), policy);

        Assert.Equal(expected, result.Offset is { } o ? OffsetFormatter.Format(o) : null);
        Assert.Equal(expected is null ? PlanStatus.Ambiguous : PlanStatus.WillWrite, result.Status);
    }

    [Fact]
    public void Prague_autumn_0159_is_summer_time()
    {
        Assert.Equal("+02:00", Compute("Europe/Prague", new LocalDateTime(2026, 10, 25, 1, 59)));
    }

    [Fact]
    public void Prague_autumn_0300_is_winter_time()
    {
        Assert.Equal("+01:00", Compute("Europe/Prague", new LocalDateTime(2026, 10, 25, 3, 0)));
    }

    [Fact]
    public void Kolkata_is_plus_0530()
    {
        Assert.Equal("+05:30", Compute("Asia/Kolkata", new LocalDateTime(2026, 1, 10, 12, 0)));
    }

    [Fact]
    public void New_York_in_July_is_minus_0400()
    {
        Assert.Equal("-04:00", Compute("America/New_York", new LocalDateTime(2026, 7, 4, 12, 0)));
    }

    [Theory]
    [InlineData(7200, "+02:00")]
    [InlineData(-14400, "-04:00")]
    [InlineData(19800, "+05:30")]
    [InlineData(0, "+00:00")]
    [InlineData(-34200, "-09:30")]
    public void Offsets_are_formatted_for_exif(int seconds, string expected)
    {
        Assert.Equal(expected, OffsetFormatter.Format(Offset.FromSeconds(seconds)));
    }

    [Fact]
    public void Unknown_zone_is_null()
    {
        Assert.Null(OffsetCalculator.FindZone("Mars/Olympus_Mons"));
    }
}
