using ExifOffsetTool.Core.ExifTool;
using NodaTime;

namespace ExifOffsetTool.Core.Tests;

public class ScanJsonParserTests
{
    [Fact]
    public void Parses_strings_and_missing_tags()
    {
        const string json = """
            [{
              "SourceFile": "C:/Photos/a.jpg",
              "DateTimeOriginal": "2026:07:15 12:34:56",
              "CreateDate": "2026:07:15 12:34:50",
              "OffsetTimeOriginal": "+02:00"
            },
            {
              "SourceFile": "C:/Photos/b.jpg"
            }]
            """;

        var records = ScanJsonParser.Parse(json);

        Assert.Equal(2, records.Count);
        Assert.Equal(new LocalDateTime(2026, 7, 15, 12, 34, 56), records[0].DateTimeOriginal);
        Assert.Equal("+02:00", records[0].OffsetTimeOriginal);
        Assert.Null(records[0].OffsetTime);
        Assert.True(records[0].HasAnyOffset);
        Assert.Null(records[1].CaptureTime);
        Assert.False(records[1].HasAnyOffset);
    }

    [Fact]
    public void Numbers_are_accepted_as_values()
    {
        const string json = """[{ "SourceFile": "a.jpg", "DateTimeOriginal": 2026, "OffsetTime": 0 }]""";

        var record = Assert.Single(ScanJsonParser.Parse(json));

        Assert.Null(record.DateTimeOriginal);
        Assert.Equal("0", record.OffsetTime);
        Assert.True(record.HasAnyOffset);
    }

    [Fact]
    public void Zero_date_means_no_date_and_falls_back_to_CreateDate()
    {
        const string json = """[{ "SourceFile": "a.jpg", "DateTimeOriginal": "0000:00:00 00:00:00", "CreateDate": "2026:01:02 03:04:05" }]""";

        var record = Assert.Single(ScanJsonParser.Parse(json));

        Assert.Null(record.DateTimeOriginal);
        Assert.Equal(new LocalDateTime(2026, 1, 2, 3, 4, 5), record.CaptureTime);
    }

    [Theory]
    [InlineData("2026:07:15 12:34:56.789", 2026, 7, 15, 12, 34, 56)]
    [InlineData("2026:07:15 12:34:56+02:00", 2026, 7, 15, 12, 34, 56)]
    public void Only_first_19_characters_are_used(string value, int y, int mo, int d, int h, int mi, int s)
    {
        Assert.Equal(new LocalDateTime(y, mo, d, h, mi, s), ScanJsonParser.ParseExifDate(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026:07:15")]
    [InlineData("    :  :     :  :  ")]
    [InlineData("2026:13:45 25:61:00")]
    [InlineData("0000:00:00 00:00:00")]
    public void Invalid_dates_are_null(string? value)
    {
        Assert.Null(ScanJsonParser.ParseExifDate(value));
    }

    [Fact]
    public void Error_key_is_captured()
    {
        var record = Assert.Single(ScanJsonParser.Parse("""[{ "SourceFile": "x.jpg", "Error": "File format error" }]"""));

        Assert.Equal("File format error", record.Error);
    }

    [Fact]
    public void Empty_output_gives_no_records()
    {
        Assert.Empty(ScanJsonParser.Parse(""));
    }

    [Fact]
    public void Non_ascii_source_file_round_trips()
    {
        var record = Assert.Single(ScanJsonParser.Parse("""[{ "SourceFile": "/fotky/Dovolená/kůň.jpg" }]"""));

        Assert.Equal("/fotky/Dovolená/kůň.jpg", record.SourceFile);
    }
}
