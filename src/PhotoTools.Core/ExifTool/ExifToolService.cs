using PhotoTools.Core.Files;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Model;
using PhotoTools.Core.Planning;

namespace PhotoTools.Core.ExifTool;

/// <summary>Result of a scan: records matched back to the requested paths, plus files ExifTool did not report.</summary>
public sealed record ScanResult(IReadOnlyList<(string FullPath, ScanRecord Record)> Records, IReadOnlyList<(string FullPath, string Reason)> Missing)
{
    /// <summary>Nothing read.</summary>
    public static ScanResult Empty { get; } = new([], []);
}

/// <summary>Outcome of one write group.</summary>
public sealed record WriteGroupResult(string Offset, int FileCount, int ExitCode, string StandardOutput, string StandardError)
{
    public bool Success => ExitCode == 0;
}

/// <summary>High-level scan and write operations on top of <see cref="ExifToolRunner"/>.</summary>
public sealed class ExifToolService
{
    /// <summary>Files per scan call, so progress can be reported on large folders.</summary>
    public const int ScanBatchSize = 500;

    private readonly ExifToolRunner _runner;

    public ExifToolService(ExifToolRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    public ExifToolRunner Runner => _runner;

    /// <summary>Scans files read-only. Reports progress as the number of files processed.</summary>
    public async Task<ScanResult> ScanAsync(
        IReadOnlyList<string> files,
        Action<OutputKind, string>? onLine = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        var records = new List<(string, ScanRecord)>(files.Count);
        var missing = new List<(string, string)>();
        var done = 0;
        foreach (var batch in files.Chunk(ScanBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = ExifToolArgs.BuildScan(batch);
            var result = await _runner.RunAsync(command, onLine, echoStdout: false, cancellationToken).ConfigureAwait(false);

            IReadOnlyList<ScanRecord> parsed;
            try
            {
                parsed = ScanJsonParser.Parse(result.StandardOutput);
            }
            catch (System.Text.Json.JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }

            var byKey = new Dictionary<string, ScanRecord>(PathUtil.Comparer);
            foreach (var record in parsed)
            {
                byKey[PathUtil.MatchKey(record.SourceFile)] = record;
            }

            foreach (var path in batch)
            {
                if (byKey.TryGetValue(PathUtil.MatchKey(path), out var record))
                {
                    records.Add((path, record));
                }
                else
                {
                    missing.Add((path, Text.Format(CoreStrings.MissingNotReturned, result.ExitCode)));
                }
            }

            done += batch.Length;
            progress?.Report(done);
        }

        return new ScanResult(records, missing);
    }

    /// <summary>Runs one write command per offset group.</summary>
    public async Task<IReadOnlyList<WriteGroupResult>> WriteAsync(
        OffsetPlan plan,
        WriteOptions options,
        Action<OutputKind, string>? onLine = null,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        var results = new List<WriteGroupResult>(plan.Groups.Count);
        var done = 0;
        foreach (var group in plan.Groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = group.BuildCommand(options);
            onLine?.Invoke(OutputKind.StandardOutput, $"== {command.Title}: {group.Files.Count} file(s)");
            var result = await _runner.RunAsync(command, onLine, echoStdout: true, cancellationToken).ConfigureAwait(false);
            results.Add(new WriteGroupResult(group.Offset, group.Files.Count, result.ExitCode, result.StandardOutput, result.StandardError));
            done += group.Files.Count;
            progress?.Report(done);
        }

        if (plan.BuildSidecarCommand(options) is { } sidecars)
        {
            cancellationToken.ThrowIfCancellationRequested();
            onLine?.Invoke(OutputKind.StandardOutput, $"== {sidecars.Title}");
            var result = await _runner.RunAsync(sidecars, onLine, echoStdout: true, cancellationToken).ConfigureAwait(false);
            results.Add(new WriteGroupResult("XMP", plan.SidecarFiles.Count, result.ExitCode, result.StandardOutput, result.StandardError));
            done += plan.SidecarFiles.Count;
            progress?.Report(done);
        }

        if (plan.BuildVideoCommand(options) is { } videos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            onLine?.Invoke(OutputKind.StandardOutput, $"== {videos.Title}");
            var result = await _runner.RunAsync(videos, onLine, echoStdout: true, cancellationToken).ConfigureAwait(false);
            results.Add(new WriteGroupResult("Video", plan.VideoFiles.Count, result.ExitCode, result.StandardOutput, result.StandardError));
            done += plan.VideoFiles.Count;
            progress?.Report(done);
        }

        return results;
    }

    /// <summary>
    /// Scans like <see cref="ScanAsync"/>, and for every raw file with an XMP sidecar also reads the sidecar and merges it
    /// into the raw file's record (<see cref="ScanRecord.MergeSidecar"/>), so a zone set in the sidecar is seen.
    /// </summary>
    public async Task<ScanResult> ScanWithSidecarsAsync(
        IReadOnlyList<string> files,
        Action<OutputKind, string>? onLine = null,
        IProgress<int>? progress = null,
        Func<string, bool>? fileExists = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        fileExists ??= File.Exists;
        var sidecars = new Dictionary<string, string>(PathUtil.Comparer);
        foreach (var file in files)
        {
            if (Media.MediaTypes.Classify(file) == Media.MediaKind.Raw && Media.MediaTypes.SidecarPath(file) is var sidecar && fileExists(sidecar))
            {
                sidecars[sidecar] = file;
            }
        }

        var scan = await ScanAsync([.. files, .. sidecars.Keys], onLine, progress, cancellationToken).ConfigureAwait(false);
        var sidecarRecords = scan.Records.Where(r => sidecars.ContainsKey(r.FullPath)).ToDictionary(r => sidecars[r.FullPath], r => r.Record, PathUtil.Comparer);
        var records = scan.Records
            .Where(r => !sidecars.ContainsKey(r.FullPath))
            .Select(r => sidecarRecords.TryGetValue(r.FullPath, out var x) ? (r.FullPath, ScanRecord.MergeSidecar(r.Record, x)) : r)
            .ToList();
        return new ScanResult(records, [.. scan.Missing.Where(m => !sidecars.ContainsKey(m.FullPath))]);
    }
}
