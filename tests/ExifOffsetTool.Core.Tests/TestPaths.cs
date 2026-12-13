namespace ExifOffsetTool.Core.Tests;

/// <summary>Builds absolute, platform-correct paths under a fake root for pure (no I/O) tests.</summary>
internal static class TestPaths
{
    public static string Root { get; } = Path.Combine(Path.GetTempPath(), "exifoffsettool-fake-root");

    public static string P(params string[] parts)
    {
        return Path.Combine([Root, .. parts]);
    }
}
