namespace PhotoTools.Core.TimeShift;

/// <summary>
/// The dates of one photo as ExifTool reported them, keyed "EXIF:DateTimeOriginal", "XMP:DateCreated", …
/// For a raw file, <see cref="SidecarTags"/> holds the dates of its XMP sidecar (null when there is none).
/// </summary>
public sealed record TimeShiftReading(
    string FullPath,
    IReadOnlyDictionary<string, string> Tags,
    IReadOnlyDictionary<string, string>? SidecarTags = null,
    string? Error = null)
{
    public string? Model => Tags.GetValueOrDefault("EXIF:Model");
}
