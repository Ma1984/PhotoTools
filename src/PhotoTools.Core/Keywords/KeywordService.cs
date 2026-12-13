using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;

namespace PhotoTools.Core.Keywords;

/// <summary>Reads and writes keywords through ExifTool.</summary>
public sealed class KeywordService
{
    public const int ReadBatchSize = 500;

    private readonly ExifToolRunner _runner;

    public KeywordService(ExifToolRunner runner)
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
            new("-XMP-lr:HierarchicalSubject", Text.Format(CoreStrings.ShiftArgRead, "XMP-lr:HierarchicalSubject")),
            new("-XMP-dc:Subject", Text.Format(CoreStrings.ShiftArgRead, "XMP-dc:Subject")),
            new("-IPTC:Keywords", Text.Format(CoreStrings.ShiftArgRead, "IPTC:Keywords")),
        ];
        return new ExifToolCommand(CoreStrings.KwReadTitle, arguments, files);
    }

    /// <summary>Reads keywords; for a raw file with a sidecar the sidecar's keywords are used (Lightroom does the same).</summary>
    public async Task<IReadOnlyList<KeywordReading>> ReadAsync(IReadOnlyList<string> files, Func<string, bool>? fileExists = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        fileExists ??= File.Exists;
        var readings = new List<KeywordReading>(files.Count);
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
            Dictionary<string, KeywordReading> parsed;
            try
            {
                parsed = Parse(result.StandardOutput);
            }
            catch (JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }

            foreach (var file in batch)
            {
                var key = PathUtil.MatchKey(sidecars.GetValueOrDefault(file) ?? file);
                readings.Add(parsed.TryGetValue(key, out var reading)
                    ? reading with { FullPath = file, HasIptc = reading.HasIptc && !sidecars.ContainsKey(file) && MediaTypes.Classify(file) == MediaKind.Photo }
                    : new KeywordReading(file, [], [], Error: Text.Format(CoreStrings.MissingNotReturned, result.ExitCode)));
            }
        }

        return readings;
    }

    public async Task<IReadOnlyList<(KeywordWriteGroup Group, ExifToolResult Result)>> WriteAsync(
        KeywordWritePlan plan,
        Model.WriteOptions options,
        Action<OutputKind, string>? onLine = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var results = new List<(KeywordWriteGroup, ExifToolResult)>(plan.Groups.Count);
        foreach (var group in plan.Groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = group.BuildCommand(options);
            onLine?.Invoke(OutputKind.StandardOutput, $"== {command.Title}");
            results.Add((group, await _runner.RunAsync(command, onLine, echoStdout: true, cancellationToken).ConfigureAwait(false)));
        }

        return results;
    }

    /// <summary>Parses -json -G0 output (single values come as a string or number, lists as arrays).</summary>
    public static Dictionary<string, KeywordReading> Parse(string json)
    {
        var result = new Dictionary<string, KeywordReading>(PathUtil.Comparer);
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

            var hierarchical = Values(element, "XMP:HierarchicalSubject");
            var subject = Values(element, "XMP:Subject");
            var iptc = Values(element, "IPTC:Keywords");
            var error = element.TryGetProperty("ExifTool:Error", out var e) ? e.GetString() : null;
            result[PathUtil.MatchKey(path)] = new KeywordReading(path, hierarchical, [.. subject.Union(iptc, StringComparer.Ordinal)], iptc.Count > 0, error);
        }

        return result;
    }

    private static List<string> Values(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return [];
        }

        return value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Select(Text1)]
            : [Text1(value)];

        static string Text1(JsonElement v)
        {
            return v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : v.GetRawText();
        }
    }
}
