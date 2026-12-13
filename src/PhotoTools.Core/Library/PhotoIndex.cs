using System.Globalization;
using System.Net;
using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;
using PhotoTools.Core.Metadata;

namespace PhotoTools.Core.Library;

/// <summary>Reads <see cref="PhotoFacts"/> through ExifTool, one call per batch of files.</summary>
public static class PhotoFactsReader
{
    public const int BatchSize = 500;

    private static readonly string[] Tags =
    [
        "XMP-xmp:Rating", "EXIF:Rating", "XMP-xmp:Label", "XMP-lr:HierarchicalSubject", "XMP-dc:Subject", "IPTC:Keywords",
        "Make", "Model", "LensModel", "LensID", "Lens", "ExposureTime", "FNumber", "ISO", "FocalLength", "DateTimeOriginal", "ImageSize",
    ];

    public static ExifToolCommand BuildRead(IReadOnlyList<string> files)
    {
        var arguments = new List<ExifToolArgument>
        {
            ExifToolArgs.CharsetFilenameUtf8,
            new("-json", CoreStrings.ArgJson),
            new("-G0", CoreStrings.ShiftArgGroups),
            new("-a", CoreStrings.ShiftArgDuplicates),
            new("-E", CoreStrings.MetaArgEscape),
        };
        arguments.AddRange(Tags.Select(t => new ExifToolArgument("-" + t, Text.Format(CoreStrings.ShiftArgRead, t))));
        arguments.Add(new("-GPSLatitude#", Text.Format(CoreStrings.ShiftArgRead, "GPSLatitude")));
        arguments.Add(new("-GPSLongitude#", Text.Format(CoreStrings.ShiftArgRead, "GPSLongitude")));
        return new ExifToolCommand(CoreStrings.LibReadTitle, arguments, files);
    }

    /// <summary>Reads the facts; a raw file's sidecar (when it exists) gives rating, label, keywords and position.</summary>
    public static async Task<IReadOnlyList<PhotoFacts>> ReadAsync(
        ExifToolRunner runner,
        IReadOnlyList<string> files,
        Func<string, bool>? fileExists = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(files);
        fileExists ??= File.Exists;
        var facts = new List<PhotoFacts>(files.Count);
        foreach (var batch in files.Chunk(BatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var toRead = new List<string>(batch);
            var sidecars = new Dictionary<string, string>(PathUtil.Comparer);
            foreach (var file in batch)
            {
                if (MediaTypes.Classify(file) == MediaKind.Raw && MediaTypes.SidecarPath(file) is var sidecar && fileExists(sidecar))
                {
                    sidecars[file] = sidecar;
                    toRead.Add(sidecar);
                }
            }

            var result = await runner.RunAsync(BuildRead(toRead), echoStdout: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            Dictionary<string, PhotoFacts> parsed;
            try
            {
                parsed = Parse(result.StandardOutput);
            }
            catch (JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }

            foreach (var file in batch)
            {
                if (!parsed.TryGetValue(PathUtil.MatchKey(file), out var own))
                {
                    facts.Add(PhotoFacts.Empty(file, Text.Format(CoreStrings.MissingNotReturned, result.ExitCode)));
                    continue;
                }

                if (sidecars.TryGetValue(file, out var sidecarPath) && parsed.TryGetValue(PathUtil.MatchKey(sidecarPath), out var side))
                {
                    own = Merge(own, side);
                }

                facts.Add(own with { FullPath = file });
            }
        }

        return facts;
    }

    /// <summary>Raw file + sidecar: the sidecar owns rating, label and keywords (as in Lightroom); position from either.</summary>
    public static PhotoFacts Merge(PhotoFacts raw, PhotoFacts sidecar)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(sidecar);
        return raw with
        {
            Rating = sidecar.Rating,
            Label = sidecar.Label,
            Keywords = sidecar.Keywords,
            HasPosition = sidecar.HasPosition || raw.HasPosition,
        };
    }

    /// <summary>Parses -json -G0 -a output.</summary>
    public static Dictionary<string, PhotoFacts> Parse(string json)
    {
        var result = new Dictionary<string, PhotoFacts>(PathUtil.Comparer);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        using var document = JsonDocument.Parse(json);
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (!element.TryGetProperty("SourceFile", out var source) || source.GetString() is not { } path)
            {
                continue;
            }

            var rating = int.TryParse(First(element, "XMP:Rating") ?? First(element, "EXIF:Rating"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r)
                ? Math.Clamp(r, -1, 5)
                : 0;
            var keywords = new List<string>();
            foreach (var name in (string[])["XMP:HierarchicalSubject", "XMP:Subject", "IPTC:Keywords"])
            {
                foreach (var keyword in List(element, name))
                {
                    if (!keywords.Contains(keyword, StringComparer.OrdinalIgnoreCase))
                    {
                        keywords.Add(keyword);
                    }
                }
            }

            var hasPosition = Number(element, "GPSLatitude") is { } lat && Number(element, "GPSLongitude") is { } lon && (lat != 0 || lon != 0);
            var lens = First(element, "LensModel") ?? First(element, "LensID") ?? First(element, "Lens") ?? string.Empty;
            var error = element.TryGetProperty("ExifTool:Error", out var e) ? e.GetString() : null;
            result[PathUtil.MatchKey(path)] = new PhotoFacts(
                path,
                rating,
                MetadataValues.Normalize(MetadataField.Label, First(element, "XMP:Label")),
                keywords,
                hasPosition,
                PhotoFacts.CameraName(First(element, "Make"), First(element, "Model")),
                lens.Trim(),
                First(element, "ExposureTime") ?? string.Empty,
                First(element, "FNumber") ?? string.Empty,
                First(element, "ISO") ?? string.Empty,
                First(element, "FocalLength") ?? string.Empty,
                First(element, "DateTimeOriginal") ?? string.Empty,
                error)
            {
                Dimensions = First(element, "ImageSize") ?? string.Empty,
            };
        }

        return result;
    }

    /// <summary>The first value of a tag: an exact group:name, or a bare name in any group.</summary>
    private static string? First(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (Is(property.Name, name) && ValueText(property.Value) is { Length: > 0 } text)
            {
                return text;
            }
        }

        return null;
    }

    private static double? Number(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (Is(property.Name, name))
            {
                if (property.Value.ValueKind == JsonValueKind.Number)
                {
                    return property.Value.GetDouble();
                }

                if (double.TryParse(ValueText(property.Value), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    return value;
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> List(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            yield break;
        }

        var items = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToList() : [value];
        foreach (var item in items)
        {
            if (ValueText(item) is { Length: > 0 } text)
            {
                yield return text;
            }
        }
    }

    private static bool Is(string property, string name)
    {
        return name.Contains(':', StringComparison.Ordinal)
            ? string.Equals(property, name, StringComparison.Ordinal)
            : property.EndsWith(":" + name, StringComparison.Ordinal);
    }

    private static string? ValueText(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => WebUtility.HtmlDecode(value.GetString())?.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => value.ToString(),
        };
    }
}

/// <summary>
/// Facts of the files the browser has seen, re-read only for files that changed on disk (size, time, sidecar). Tools that
/// save metadata need not tell the index: the next update sees the new file times.
/// </summary>
public sealed class PhotoIndex
{
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<PhotoFacts>>> _read;
    private readonly Func<string, string> _stamp;
    private readonly Dictionary<string, (string Stamp, PhotoFacts Facts)> _entries = new(PathUtil.Comparer);
    private readonly Lock _gate = new();

    /// <param name="read">Reads facts of files (ExifTool in the app, fakes in tests).</param>
    /// <param name="stamp">A text that changes when the file or its sidecar changes; default size + write times.</param>
    public PhotoIndex(Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<PhotoFacts>>> read, Func<string, string>? stamp = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        _read = read;
        _stamp = stamp ?? FileStamp;
    }

    public PhotoFacts? Get(string path)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(path, out var entry) ? entry.Facts : null;
        }
    }

    /// <summary>Reads the files that are new or changed; returns how many were read.</summary>
    public async Task<int> UpdateAsync(IEnumerable<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        var stale = new List<(string Path, string Stamp)>();
        foreach (var file in files.Distinct(PathUtil.Comparer))
        {
            var stamp = _stamp(file);
            lock (_gate)
            {
                if (_entries.TryGetValue(file, out var entry) && entry.Stamp == stamp)
                {
                    continue;
                }
            }

            stale.Add((file, stamp));
        }

        if (stale.Count == 0)
        {
            return 0;
        }

        var read = await _read([.. stale.Select(s => s.Path)], cancellationToken).ConfigureAwait(false);
        var byPath = read.ToDictionary(f => f.FullPath, PathUtil.Comparer);
        lock (_gate)
        {
            foreach (var (path, stamp) in stale)
            {
                _entries[path] = (stamp, byPath.GetValueOrDefault(path) ?? PhotoFacts.Empty(path));
            }
        }

        return stale.Count;
    }

    /// <summary>Forgets everything (another ExifTool, for example).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }

    public static string FileStamp(string path)
    {
        var file = new FileInfo(path);
        var stamp = file.Exists ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : "-";
        if (MediaTypes.Classify(path) == MediaKind.Raw)
        {
            var sidecar = new FileInfo(MediaTypes.SidecarPath(path));
            stamp += sidecar.Exists ? $"|{sidecar.Length}:{sidecar.LastWriteTimeUtc.Ticks}" : "|-";
        }

        return stamp;
    }
}
