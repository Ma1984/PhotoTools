namespace PhotoTools.Core.Keywords;

/// <summary>
/// Keywords of one media file as ExifTool read them: Lightroom's hierarchical paths (XMP-lr:HierarchicalSubject) and the
/// flat keywords (XMP-dc:Subject, IPTC:Keywords). For a raw file the XMP sidecar wins when it exists.
/// </summary>
/// <param name="FullPath">The media file.</param>
/// <param name="Hierarchical">XMP-lr:HierarchicalSubject.</param>
/// <param name="Flat">XMP-dc:Subject and IPTC:Keywords.</param>
/// <param name="HasIptc">True when the file has IPTC keywords; they are then kept in step with XMP-dc:Subject.</param>
/// <param name="Error">ExifTool's error for the file.</param>
public sealed record KeywordReading(string FullPath, IReadOnlyList<string> Hierarchical, IReadOnlyList<string> Flat, bool HasIptc = false, string? Error = null)
{
    /// <summary>
    /// The keywords to show: every hierarchical path, plus each flat keyword that is not a level of one of them
    /// (keywords written by other programs without hierarchy).
    /// </summary>
    public IReadOnlySet<string> Keywords
    {
        get
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            var levels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Hierarchical.Select(KeywordPath.Normalize).Where(p => p.Length > 0))
            {
                result.Add(path);
                levels.UnionWith(KeywordPath.Levels(path));
            }

            foreach (var flat in Flat.Select(f => f.Trim()).Where(f => f.Length > 0 && !levels.Contains(f)))
            {
                result.Add(flat.Replace(KeywordPath.Separator, '/'));
            }

            return result;
        }
    }
}
