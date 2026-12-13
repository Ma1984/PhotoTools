using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;

namespace PhotoTools.Core.Thumbnails;

/// <summary>An image ExifTool extracted from a file, with the EXIF orientation it must be shown with (1 = upright).</summary>
public sealed record EmbeddedImage(byte[] Data, int Orientation);

/// <summary>
/// Reads the small preview images that cameras embed in photos and raw files (EXIF ThumbnailImage, else PreviewImage or
/// JpgFromRaw), many files per ExifTool call. Binary values come back base64-encoded inside the JSON output.
/// </summary>
public sealed class EmbeddedThumbnails
{
    /// <summary>Files per call when asking for the small EXIF thumbnail (about 10 kB each).</summary>
    public const int SmallBatchSize = 100;

    /// <summary>Files per call when asking for the larger previews (up to a few MB each).</summary>
    public const int LargeBatchSize = 10;

    private readonly ExifToolRunner _runner;

    public EmbeddedThumbnails(ExifToolRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>The read-only command for one batch.</summary>
    /// <param name="files">The files of the batch.</param>
    /// <param name="large">False: the EXIF thumbnail (and orientation). True: the larger embedded previews.</param>
    public static ExifToolCommand BuildCommand(IReadOnlyList<string> files, bool large)
    {
        var arguments = new List<ExifToolArgument>
        {
            ExifToolArgs.CharsetFilenameUtf8,
            new("-json", "One JSON object per file. Nothing is written."),
            new("-b", "Binary values (the images) as base64 inside the JSON."),
            new("-n", "Orientation as a number (1–8)."),
            new("-Orientation", "How the image has to be rotated for display."),
        };
        if (large)
        {
            arguments.Add(new ExifToolArgument("-PreviewImage", "The embedded preview JPEG (raw files, some photos)."));
            arguments.Add(new ExifToolArgument("-JpgFromRaw", "The full-size JPEG some raw formats embed."));
        }
        else
        {
            arguments.Add(new ExifToolArgument("-ThumbnailImage", "The small EXIF thumbnail (about 160×120)."));
        }

        return new ExifToolCommand(large ? "Read previews (read-only)" : "Read thumbnails (read-only)", arguments, files);
    }

    /// <summary>
    /// Extracts an embedded image for each file that has one. Photos that the app can decode itself (JPEG, PNG) are not
    /// asked for the large previews: decoding the file is cheaper than transferring a big preview.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, EmbeddedImage>> ExtractAsync(IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        var found = new Dictionary<string, EmbeddedImage>(PathUtil.Comparer);
        var orientations = new Dictionary<string, int>(PathUtil.Comparer);
        foreach (var batch in files.Chunk(SmallBatchSize))
        {
            await RunAsync(batch, large: false, found, orientations, cancellationToken).ConfigureAwait(false);
        }

        var missing = files.Where(f => !found.ContainsKey(f) && !IsDirectlyDecodable(f)).ToList();
        foreach (var batch in missing.Chunk(LargeBatchSize))
        {
            await RunAsync(batch, large: true, found, orientations, cancellationToken).ConfigureAwait(false);
        }

        return found;
    }

    /// <summary>JPEG and PNG: the app decodes the file itself when it has no embedded thumbnail.</summary>
    public static bool IsDirectlyDecodable(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.');
        return ext.Equals("jpg", StringComparison.OrdinalIgnoreCase) || ext.Equals("jpeg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals("png", StringComparison.OrdinalIgnoreCase);
    }

    private async Task RunAsync(
        IReadOnlyList<string> batch,
        bool large,
        Dictionary<string, EmbeddedImage> found,
        Dictionary<string, int> orientations,
        CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(BuildCommand(batch, large), echoStdout: false, cancellationToken: cancellationToken).ConfigureAwait(false);
        IReadOnlyList<(string SourceFile, int? Orientation, byte[]? Image)> parsed;
        try
        {
            parsed = Parse(result.StandardOutput, large ? ["PreviewImage", "JpgFromRaw"] : ["ThumbnailImage"]);
        }
        catch (JsonException) { return; }

        var byKey = parsed.ToDictionary(p => PathUtil.MatchKey(p.SourceFile), p => p, PathUtil.Comparer);
        foreach (var path in batch)
        {
            if (!byKey.TryGetValue(PathUtil.MatchKey(path), out var entry))
            {
                continue;
            }

            if (entry.Orientation is { } o)
            {
                orientations[path] = o;
            }

            if (entry.Image is { Length: > 0 } image)
            {
                found[path] = new EmbeddedImage(image, orientations.GetValueOrDefault(path, 1));
            }
        }
    }

    /// <summary>Parses the JSON output. Of several image tags the smallest present one is used (it is enough for a thumbnail).</summary>
    public static IReadOnlyList<(string SourceFile, int? Orientation, byte[]? Image)> Parse(string json, IReadOnlyList<string> imageTags)
    {
        ArgumentNullException.ThrowIfNull(imageTags);
        var list = new List<(string, int?, byte[]?)>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return list;
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("SourceFile", out var source) || source.GetString() is not { } file)
            {
                continue;
            }

            int? orientation = element.TryGetProperty("Orientation", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out var value)
                && value is >= 1 and <= 8 ? value : null;
            byte[]? best = null;
            foreach (var tag in imageTags)
            {
                if (element.TryGetProperty(tag, out var image) && image.ValueKind == JsonValueKind.String
                    && Decode(image.GetString()) is { Length: > 0 } bytes && (best is null || bytes.Length < best.Length))
                {
                    best = bytes;
                }
            }

            list.Add((file, orientation, best));
        }

        return list;
    }

    private static byte[]? Decode(string? value)
    {
        const string prefix = "base64:";
        if (value is null || !value.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(value[prefix.Length..]);
        }
        catch (FormatException) { return null; }
    }
}
