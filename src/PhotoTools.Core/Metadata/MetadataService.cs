using System.Globalization;
using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;

namespace PhotoTools.Core.Metadata;

/// <summary>Reads and writes rating and color label through ExifTool.</summary>
public sealed class MetadataService
{
    public const int ReadBatchSize = 500;

    private static readonly string[] IptcTags = ["IPTC:ObjectName", "IPTC:Caption-Abstract", "IPTC:Keywords"];

    private readonly ExifToolRunner _runner;

    public MetadataService(ExifToolRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    public static ExifToolCommand BuildRead(IReadOnlyList<string> files)
    {
        ExifToolArgument[] arguments =
        [
            ExifToolArgs.CharsetFilenameUtf8,
            new("-json", CoreStrings.ArgJson),
            new("-G0", CoreStrings.ShiftArgGroups),
            new("-a", CoreStrings.ShiftArgDuplicates),
            new("-XMP-xmp:Rating", Text.Format(CoreStrings.ShiftArgRead, "XMP-xmp:Rating")),
            new("-XMP-xmp:Label", Text.Format(CoreStrings.ShiftArgRead, "XMP-xmp:Label")),
            new("-EXIF:Rating", Text.Format(CoreStrings.ShiftArgRead, "EXIF:Rating")),
            new("-XMP-dc:Title", Text.Format(CoreStrings.ShiftArgRead, "XMP-dc:Title")),
            new("-XMP-dc:Description", Text.Format(CoreStrings.ShiftArgRead, "XMP-dc:Description")),
            new("-IPTC:ObjectName", Text.Format(CoreStrings.ShiftArgRead, "IPTC:ObjectName")),
            new("-IPTC:Caption-Abstract", Text.Format(CoreStrings.ShiftArgRead, "IPTC:Caption-Abstract")),
            new("-IPTC:Keywords", Text.Format(CoreStrings.ShiftArgRead, "IPTC:Keywords")),
            new("-XMP-dc:Creator", Text.Format(CoreStrings.ShiftArgRead, "XMP-dc:Creator")),
            new("-XMP-dc:Rights", Text.Format(CoreStrings.ShiftArgRead, "XMP-dc:Rights")),
            new("-XMP-iptcCore:CreatorWorkEmail", Text.Format(CoreStrings.ShiftArgRead, "XMP-iptcCore:CreatorWorkEmail")),
            new("-XMP-iptcCore:CreatorWorkURL", Text.Format(CoreStrings.ShiftArgRead, "XMP-iptcCore:CreatorWorkURL")),
            new("-XMP-iptcCore:CreatorWorkTelephone", Text.Format(CoreStrings.ShiftArgRead, "XMP-iptcCore:CreatorWorkTelephone")),
            new("-IPTC:By-line", Text.Format(CoreStrings.ShiftArgRead, "IPTC:By-line")),
            new("-IPTC:CopyrightNotice", Text.Format(CoreStrings.ShiftArgRead, "IPTC:CopyrightNotice")),
            new("-E", CoreStrings.MetaArgEscape),
        ];
        return new ExifToolCommand(CoreStrings.MetaReadTitle, arguments, files);
    }

    /// <summary>Reads the values; for a raw file with a sidecar the sidecar's values are used (Lightroom does the same).</summary>
    public async Task<IReadOnlyList<MetadataReading>> ReadAsync(IReadOnlyList<string> files, Func<string, bool>? fileExists = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        fileExists ??= File.Exists;
        var readings = new List<MetadataReading>(files.Count);
        foreach (var batch in files.Chunk(ReadBatchSize))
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

            var result = await _runner.RunAsync(BuildRead(toRead), echoStdout: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            Dictionary<string, MetadataReading> parsed;
            try
            {
                parsed = Parse(result.StandardOutput);
            }
            catch (JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }

            foreach (var file in batch)
            {
                var key = PathUtil.MatchKey(sidecars.GetValueOrDefault(file) ?? file);
                readings.Add(parsed.TryGetValue(key, out var reading)
                    ? reading with
                    {
                        FullPath = file,
                        HasExifRating = reading.HasExifRating && !sidecars.ContainsKey(file) && MediaTypes.Classify(file) == MediaKind.Photo,
                        HasIptc = reading.HasIptc && !sidecars.ContainsKey(file) && MediaTypes.Classify(file) == MediaKind.Photo,
                    }
                    : MetadataReading.Empty(file, Text.Format(CoreStrings.MissingNotReturned, result.ExitCode)));
            }
        }

        return readings;
    }

    public async Task<IReadOnlyList<(MetadataWriteGroup Group, ExifToolResult Result)>> WriteAsync(
        MetadataWritePlan plan,
        Model.WriteOptions options,
        Action<OutputKind, string>? onLine = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var results = new List<(MetadataWriteGroup, ExifToolResult)>(plan.Groups.Count);
        foreach (var group in plan.Groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = group.BuildCommand(options);
            onLine?.Invoke(OutputKind.StandardOutput, $"== {command.Title}");
            results.Add((group, await _runner.RunAsync(command, onLine, echoStdout: true, cancellationToken).ConfigureAwait(false)));
        }

        return results;
    }

    /// <summary>Parses -json -G0 -a output.</summary>
    public static Dictionary<string, MetadataReading> Parse(string json)
    {
        var result = new Dictionary<string, MetadataReading>(PathUtil.Comparer);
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

            var exifRating = Value(element, "EXIF:Rating");
            var values = new Dictionary<MetadataField, string>
            {
                [MetadataField.Rating] = MetadataValues.Normalize(MetadataField.Rating, Value(element, "XMP:Rating") ?? exifRating),
                [MetadataField.Label] = MetadataValues.Normalize(MetadataField.Label, Value(element, "XMP:Label")),
                [MetadataField.Title] = MetadataValues.Normalize(MetadataField.Title, Value(element, "XMP:Title") ?? Value(element, "IPTC:ObjectName")),
                [MetadataField.Caption] = MetadataValues.Normalize(MetadataField.Caption, Value(element, "XMP:Description") ?? Value(element, "IPTC:Caption-Abstract")),
                [MetadataField.Creator] = MetadataValues.Normalize(MetadataField.Creator, Value(element, "XMP:Creator") ?? Value(element, "IPTC:By-line")),
                [MetadataField.Rights] = MetadataValues.Normalize(MetadataField.Rights, Value(element, "XMP:Rights") ?? Value(element, "IPTC:CopyrightNotice")),
                [MetadataField.Email] = MetadataValues.Normalize(MetadataField.Email, Value(element, "XMP:CreatorWorkEmail")),
                [MetadataField.Website] = MetadataValues.Normalize(MetadataField.Website, Value(element, "XMP:CreatorWorkURL")),
                [MetadataField.Phone] = MetadataValues.Normalize(MetadataField.Phone, Value(element, "XMP:CreatorWorkTelephone")),
            };
            var hasIptc = IptcTags.Any(n => element.TryGetProperty(n, out _));
            var error = element.TryGetProperty("ExifTool:Error", out var e) ? e.GetString() : null;
            result[PathUtil.MatchKey(path)] = new MetadataReading(path, values, exifRating is not null, error, hasIptc);
        }

        return result;
    }

    private static string? Value(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        // -E: text comes HTML-escaped (line breaks as &#xa;).
        return value.ValueKind switch
        {
            JsonValueKind.String => System.Net.WebUtility.HtmlDecode(value.GetString()),
            JsonValueKind.Number => value.GetDouble().ToString(CultureInfo.InvariantCulture),
            JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(v => v.ToString())),
            _ => value.GetRawText(),
        };
    }
}
