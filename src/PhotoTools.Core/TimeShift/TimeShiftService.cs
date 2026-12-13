using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;

namespace PhotoTools.Core.TimeShift;

/// <summary>Reads dates and writes a <see cref="TimeShiftPlan"/> through ExifTool.</summary>
public sealed class TimeShiftService
{
    public const int ReadBatchSize = 500;

    private readonly ExifToolRunner _runner;

    public TimeShiftService(ExifToolRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>Reads the dates of each photo, and of the XMP sidecar of each raw file that has one.</summary>
    public async Task<IReadOnlyList<TimeShiftReading>> ReadAsync(
        IReadOnlyList<string> files,
        Action<OutputKind, string>? onLine = null,
        IProgress<int>? progress = null,
        Func<string, bool>? fileExists = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        fileExists ??= File.Exists;
        var readings = new List<TimeShiftReading>(files.Count);
        var done = 0;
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

            var result = await _runner.RunAsync(TimeShiftArgs.BuildRead(toRead), onLine, echoStdout: false, cancellationToken).ConfigureAwait(false);
            Dictionary<string, (Dictionary<string, string> Tags, string? Error)> parsed;
            try
            {
                parsed = Parse(result.StandardOutput);
            }
            catch (JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }

            foreach (var file in batch)
            {
                if (!parsed.TryGetValue(PathUtil.MatchKey(file), out var own))
                {
                    readings.Add(new TimeShiftReading(file, new Dictionary<string, string>(), null, Text.Format(CoreStrings.MissingNotReturned, result.ExitCode)));
                    continue;
                }

                Dictionary<string, string>? sidecarTags = null;
                if (sidecars.TryGetValue(file, out var sidecar))
                {
                    sidecarTags = parsed.TryGetValue(PathUtil.MatchKey(sidecar), out var s) ? s.Tags : [];
                }

                readings.Add(new TimeShiftReading(file, own.Tags, sidecarTags, own.Error));
            }

            done += batch.Length;
            progress?.Report(done);
        }

        return readings;
    }

    /// <summary>Runs the plan's single write command (nothing when the plan writes nothing).</summary>
    public async Task<ExifToolResult?> WriteAsync(
        TimeShiftPlan plan,
        Model.WriteOptions options,
        Action<OutputKind, string>? onLine = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.BuildCommand(options) is not { } command)
        {
            return null;
        }

        onLine?.Invoke(OutputKind.StandardOutput, $"== {command.Title}");
        return await _runner.RunAsync(command, onLine, echoStdout: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Parses -json -G0 output into match key → tags (values as text) and the per-file error.</summary>
    public static Dictionary<string, (Dictionary<string, string> Tags, string? Error)> Parse(string json)
    {
        var result = new Dictionary<string, (Dictionary<string, string>, string?)>(PathUtil.Comparer);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        using var document = JsonDocument.Parse(json);
        foreach (var element in document.RootElement.EnumerateArray())
        {
            string? source = null;
            string? error = null;
            var tags = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                var value = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number => property.Value.GetRawText(),
                    _ => property.Value.ToString(),
                };
                switch (property.Name)
                {
                    case "SourceFile":
                        source = value;
                        break;
                    case "Error" or "ExifTool:Error":
                        error = value;
                        break;
                    default:
                        tags[property.Name] = value;
                        break;
                }
            }

            if (source is not null)
            {
                result[PathUtil.MatchKey(source)] = (tags, error);
            }
        }

        return result;
    }
}
