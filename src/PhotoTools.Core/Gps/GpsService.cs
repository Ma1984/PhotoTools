using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Media;
using PhotoTools.Core.Localization;

namespace PhotoTools.Core.Gps;

/// <summary>Reads and writes positions through ExifTool.</summary>
public sealed class GpsService
{
    public const int ReadBatchSize = 500;

    private readonly ExifToolRunner _runner;

    public GpsService(ExifToolRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>
    /// Reads the current position of each media file. For a raw file the XMP sidecar wins when it has a position
    /// (that is what Lightroom Classic shows); otherwise the position inside the raw file (camera GPS) is used.
    /// </summary>
    public async Task<IReadOnlyList<GpsReading>> ReadAsync(
        IReadOnlyList<string> files,
        Func<string, bool>? fileExists = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        fileExists ??= File.Exists;
        var readings = new List<GpsReading>(files.Count);
        foreach (var batch in files.Chunk(ReadBatchSize))
        {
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

            var result = await _runner.RunAsync(GpsArgs.BuildRead(toRead), echoStdout: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            IReadOnlyDictionary<string, (GeoPoint? Point, string? Error)> parsed;
            try
            {
                parsed = GpsJsonParser.Parse(result.StandardOutput);
            }
            catch (JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }

            foreach (var file in batch)
            {
                if (sidecars.TryGetValue(file, out var sidecar)
                    && parsed.TryGetValue(PathUtil.MatchKey(sidecar), out var fromSidecar) && fromSidecar.Point is not null)
                {
                    readings.Add(new GpsReading(file, fromSidecar.Point, GpsSource.Sidecar));
                }
                else if (parsed.TryGetValue(PathUtil.MatchKey(file), out var fromFile))
                {
                    readings.Add(new GpsReading(file, fromFile.Point, fromFile.Point is null ? GpsSource.None : GpsSource.File, fromFile.Error));
                }
                else
                {
                    readings.Add(new GpsReading(file, null, GpsSource.None, Text.Format(CoreStrings.MissingNotReturned, result.ExitCode)));
                }
            }
        }

        return readings;
    }

    /// <summary>Runs the plan's commands in order. Returns one result per command.</summary>
    public async Task<IReadOnlyList<(GpsWriteGroup Group, ExifToolResult Result)>> WriteAsync(
        GpsWritePlan plan,
        Model.WriteOptions options,
        Action<OutputKind, string>? onLine = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        var results = new List<(GpsWriteGroup, ExifToolResult)>(plan.Groups.Count);
        foreach (var group in plan.Groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = group.BuildCommand(options);
            onLine?.Invoke(OutputKind.StandardOutput, $"== {command.Title}: {group.Files.Count} file(s)");
            var result = await _runner.RunAsync(command, onLine, echoStdout: true, cancellationToken).ConfigureAwait(false);
            results.Add((group, result));
        }

        return results;
    }
}
