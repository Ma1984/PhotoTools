namespace PhotoTools.Core.Metadata;

/// <summary>
/// Rating and label of one media file as ExifTool read them. For a raw file the XMP sidecar wins when it exists (as in
/// Lightroom). A photo without XMP rating falls back to EXIF:Rating (written by Windows Explorer).
/// </summary>
/// <param name="FullPath">The media file.</param>
/// <param name="Values">Normalized values per field; a missing field is empty.</param>
/// <param name="HasExifRating">The photo has EXIF:Rating; it is then kept in step with XMP.</param>
/// <param name="Error">ExifTool's error for the file.</param>
/// <param name="HasIptc">The photo has IPTC title, caption or keywords; title and caption are then mirrored to IPTC.</param>
public sealed record MetadataReading(string FullPath, IReadOnlyDictionary<MetadataField, string> Values, bool HasExifRating = false, string? Error = null, bool HasIptc = false)
{
    public string this[MetadataField field] => Values.GetValueOrDefault(field) ?? string.Empty;

    public static MetadataReading Empty(string path, string? error = null)
    {
        return new MetadataReading(path, new Dictionary<MetadataField, string>(), Error: error);
    }
}
