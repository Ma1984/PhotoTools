using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Gps;
using PhotoTools.Core.Keywords;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.Address;

/// <summary>Position and current address fields of one media file (for a raw file, its sidecar's values win).</summary>
public sealed record AddressReading(string FullPath, GeoPoint? Point, AddressInfo Current, string? Error = null);

/// <summary>One ExifTool call: the same address for several files of one kind.</summary>
public sealed record AddressWriteGroup(KeywordTarget Target, AddressInfo Address, IReadOnlyList<string> Files)
{
    public ExifToolCommand BuildCommand(WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument> { ExifToolArgs.CharsetFilenameUtf8 };
        if (Target == KeywordTarget.NewSidecar)
        {
            arguments.Add(new ExifToolArgument(["-o", "%d%f.xmp"], CoreStrings.GpsArgNewSidecar));
            arguments.Add(new ExifToolArgument(["-tagsFromFile", "@", "-all"], CoreStrings.ArgCopyRawMetadata));
        }
        else
        {
            if (options.PreserveModificationTime)
            {
                arguments.Add(new ExifToolArgument("-P", CoreStrings.ArgPreserveTime));
            }

            if (options.OverwriteOriginal)
            {
                arguments.Add(new ExifToolArgument("-overwrite_original", CoreStrings.ArgOverwriteOriginal));
            }
        }

        foreach (var (tag, value) in Address.Fields.Where(f => !string.IsNullOrWhiteSpace(f.Value)))
        {
            arguments.Add(new ExifToolArgument($"-{tag}={value}", Text.Format(CoreStrings.AddrArgSet, tag, value)));
        }

        return new ExifToolCommand(Text.Format(CoreStrings.AddrWriteTitle, Address.Display, KeywordWritePlan.TargetTitle(Target)), arguments, Files);
    }
}

/// <summary>Address commands for files that get a new address; files whose format cannot be written are left out.</summary>
public sealed class AddressWritePlan
{
    private AddressWritePlan(IReadOnlyList<AddressWriteGroup> groups, int fileCount, IReadOnlyList<string> skipped)
    {
        Groups = groups;
        FileCount = fileCount;
        Skipped = skipped;
    }

    public static AddressWritePlan Empty { get; } = new([], 0, []);

    public IReadOnlyList<AddressWriteGroup> Groups { get; }

    public int FileCount { get; }

    public IReadOnlyList<string> Skipped { get; }

    public static AddressWritePlan Create(IEnumerable<(string FullPath, AddressInfo Address)> files, IReadOnlySet<string>? videoExtensions = null, Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        fileExists ??= File.Exists;
        var groups = new List<(KeywordTarget Target, AddressInfo Address, List<string> Files)>();
        var skipped = new List<string>();
        var count = 0;
        foreach (var (path, address) in files)
        {
            KeywordTarget target;
            var file = path;
            switch (MediaTypes.Classify(path, videoExtensions))
            {
                case MediaKind.Photo:
                    target = KeywordTarget.Photo;
                    break;
                case MediaKind.Raw:
                    var sidecar = MediaTypes.SidecarPath(path);
                    target = fileExists(sidecar) ? KeywordTarget.ExistingSidecar : KeywordTarget.NewSidecar;
                    file = target == KeywordTarget.ExistingSidecar ? sidecar : path;
                    break;
                case MediaKind.Video when MediaTypes.WritableVideoExtensions.Contains(Path.GetExtension(path).TrimStart('.')):
                    target = KeywordTarget.Video;
                    break;
                default:
                    skipped.Add(path);
                    continue;
            }

            var group = groups.FirstOrDefault(g => g.Target == target && g.Address == address);
            if (group.Files is null)
            {
                group = (target, address, []);
                groups.Add(group);
            }

            group.Files.Add(file);
            count++;
        }

        return new AddressWritePlan([.. groups.OrderBy(g => g.Target).Select(g => new AddressWriteGroup(g.Target, g.Address, g.Files))], count, skipped);
    }
}

/// <summary>Reads positions and address fields, writes address plans.</summary>
public sealed class AddressService
{
    public const int ReadBatchSize = 500;

    private readonly ExifToolRunner _runner;

    public AddressService(ExifToolRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    public static ExifToolCommand BuildRead(IReadOnlyList<string> files)
    {
        var arguments = new List<ExifToolArgument>
        {
            ExifToolArgs.CharsetFilenameUtf8,
            new("-json", CoreStrings.ArgJson),
            new("-n", CoreStrings.GpsArgRawNumbers),
            new("-GPSLatitude", CoreStrings.GpsArgReadLatitude),
            new("-GPSLongitude", CoreStrings.GpsArgReadLongitude),
        };
        foreach (var (tag, _) in AddressInfo.Empty.Fields)
        {
            arguments.Add(new ExifToolArgument($"-{tag}", Text.Format(CoreStrings.ShiftArgRead, tag)));
        }

        return new ExifToolCommand(CoreStrings.AddrReadTitle, arguments, files);
    }

    public async Task<IReadOnlyList<AddressReading>> ReadAsync(IReadOnlyList<string> files, Func<string, bool>? fileExists = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        fileExists ??= File.Exists;
        var readings = new List<AddressReading>(files.Count);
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

            var result = await _runner.RunAsync(BuildRead(toRead), echoStdout: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            Dictionary<string, AddressReading> parsed;
            try
            {
                parsed = Parse(result.StandardOutput);
            }
            catch (JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }

            foreach (var file in batch)
            {
                var own = parsed.GetValueOrDefault(PathUtil.MatchKey(file));
                var side = sidecars.TryGetValue(file, out var s) ? parsed.GetValueOrDefault(PathUtil.MatchKey(s)) : null;
                if (own is null)
                {
                    readings.Add(new AddressReading(file, null, AddressInfo.Empty, Text.Format(CoreStrings.MissingNotReturned, result.ExitCode)));
                    continue;
                }

                var current = side is null ? own.Current : side.Current.IsEmpty ? own.Current : side.Current;
                readings.Add(new AddressReading(file, side?.Point ?? own.Point, current, own.Error));
            }
        }

        return readings;
    }

    public async Task<IReadOnlyList<(AddressWriteGroup Group, ExifToolResult Result)>> WriteAsync(AddressWritePlan plan, WriteOptions options, Action<OutputKind, string>? onLine = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var results = new List<(AddressWriteGroup, ExifToolResult)>();
        foreach (var group in plan.Groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var command = group.BuildCommand(options);
            onLine?.Invoke(OutputKind.StandardOutput, $"== {command.Title}");
            results.Add((group, await _runner.RunAsync(command, onLine, echoStdout: true, cancellationToken).ConfigureAwait(false)));
        }

        return results;
    }

    public static Dictionary<string, AddressReading> Parse(string json)
    {
        var result = new Dictionary<string, AddressReading>(PathUtil.Comparer);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        var points = GpsJsonParser.Parse(json);
        using var document = JsonDocument.Parse(json);
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (!element.TryGetProperty("SourceFile", out var source) || source.GetString() is not { } path)
            {
                continue;
            }

            string? Get(string name)
            {
                return element.TryGetProperty(name, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;
            }

            var key = PathUtil.MatchKey(path);
            var (point, error) = points.GetValueOrDefault(key);
            result[key] = new AddressReading(path, point, new AddressInfo(Get("Location"), Get("City"), Get("State"), Get("Country"), Get("CountryCode")), error);
        }

        return result;
    }
}
