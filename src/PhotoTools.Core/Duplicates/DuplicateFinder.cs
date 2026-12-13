using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Localization;

namespace PhotoTools.Core.Duplicates;

/// <summary>How duplicates are recognized.</summary>
public enum DuplicateMode
{
    /// <summary>Byte-identical files (same size, same SHA-256): safe to delete all but one.</summary>
    Content,

    /// <summary>
    /// Same capture time to the sub-second and same camera model (e.g. an edited or re-exported copy). Files of one
    /// shot (P1.ORF + P1.JPG) are not duplicates of each other.
    /// </summary>
    CaptureTime,
}

/// <summary>A file of a duplicate group.</summary>
public sealed record DuplicateFile(string FullPath, long Size, DateTime LastWriteUtc);

/// <summary>Files that are duplicates of each other; <see cref="Keep"/> is the suggested one to keep.</summary>
public sealed record DuplicateGroup(string Key, IReadOnlyList<DuplicateFile> Files)
{
    /// <summary>
    /// The file to keep: the shortest name (copies get " (1)", " - kopie", "_copy" …), then the oldest, then by path.
    /// </summary>
    public DuplicateFile Keep => Files
        .OrderBy(f => Path.GetFileNameWithoutExtension(f.FullPath).Length)
        .ThenBy(f => f.LastWriteUtc)
        .ThenBy(f => f.FullPath, StringComparer.Ordinal)
        .First();
}

/// <summary>Capture time and camera of a file, as read by ExifTool.</summary>
public sealed record CaptureInfo(string FullPath, string? DateTimeOriginal, string? SubSec, string? Model);

/// <summary>Finds duplicate photos and videos.</summary>
public static class DuplicateFinder
{
    /// <summary>Groups byte-identical files: by size first, then by SHA-256 of files of the same size.</summary>
    public static async Task<IReadOnlyList<DuplicateGroup>> ByContentAsync(IEnumerable<string> files, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        var infos = files.Distinct(PathUtil.Comparer).Select(Info).OfType<DuplicateFile>();
        var groups = new List<DuplicateGroup>();
        var hashed = 0;
        foreach (var sameSize in infos.GroupBy(f => f.Size).Where(g => g.Count() > 1 && g.Key > 0))
        {
            var byHash = new Dictionary<string, List<DuplicateFile>>(StringComparer.Ordinal);
            foreach (var file in sameSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string hash;
                try
                {
                    hash = await HashAsync(file.FullPath, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                if (!byHash.TryGetValue(hash, out var list))
                {
                    byHash[hash] = list = [];
                }

                list.Add(file);
                progress?.Report(++hashed);
            }

            groups.AddRange(byHash.Where(h => h.Value.Count > 1).Select(h => new DuplicateGroup(h.Key, Sorted(h.Value))));
        }

        return [.. groups.OrderBy(g => g.Files[0].FullPath, PathUtil.Comparer)];
    }

    /// <summary>
    /// Groups files with the same capture time (with sub-seconds) and camera model. Files without a capture time are
    /// ignored; a group made only of the files of one shot (same folder and name, other extension) is not a duplicate.
    /// </summary>
    public static IReadOnlyList<DuplicateGroup> ByCaptureTime(IEnumerable<CaptureInfo> infos)
    {
        ArgumentNullException.ThrowIfNull(infos);
        var groups = new List<DuplicateGroup>();
        foreach (var group in infos.Where(i => !string.IsNullOrWhiteSpace(i.DateTimeOriginal) && !i.DateTimeOriginal!.StartsWith("0000", StringComparison.Ordinal))
                     .GroupBy(Key, StringComparer.Ordinal))
        {
            var shots = group.Select(i => Path.Combine(Path.GetDirectoryName(i.FullPath) ?? string.Empty, Path.GetFileNameWithoutExtension(i.FullPath)))
                .Distinct(PathUtil.Comparer).Count();
            if (shots < 2)
            {
                continue;
            }

            var files = group.Select(i => Info(i.FullPath)).OfType<DuplicateFile>().ToList();
            if (files.Count > 1)
            {
                groups.Add(new DuplicateGroup(group.Key, Sorted(files)));
            }
        }

        return [.. groups.OrderBy(g => g.Key, StringComparer.Ordinal)];

        static string Key(CaptureInfo i)
        {
            return $"{i.DateTimeOriginal!.Trim()}.{i.SubSec?.Trim()} {i.Model?.Trim()}";
        }
    }

    /// <summary>ExifTool call that reads capture time and camera model (videos: QuickTime CreateDate).</summary>
    public static ExifToolCommand BuildCaptureRead(IReadOnlyList<string> files)
    {
        ExifToolArgument[] arguments =
        [
            ExifToolArgs.CharsetFilenameUtf8,
            new("-json", CoreStrings.ArgJson),
            new("-G0", CoreStrings.ShiftArgGroups),
            new("-a", CoreStrings.ShiftArgDuplicates),
            new("-EXIF:DateTimeOriginal", Text.Format(CoreStrings.ShiftArgRead, "EXIF:DateTimeOriginal")),
            new("-EXIF:SubSecTimeOriginal", Text.Format(CoreStrings.ShiftArgRead, "EXIF:SubSecTimeOriginal")),
            new("-EXIF:Model", Text.Format(CoreStrings.ShiftArgRead, "EXIF:Model")),
            new("-QuickTime:CreateDate", Text.Format(CoreStrings.ShiftArgRead, "QuickTime:CreateDate")),
            new("-QuickTime:Model", Text.Format(CoreStrings.ShiftArgRead, "QuickTime:Model")),
        ];
        return new ExifToolCommand(CoreStrings.DupReadTitle, arguments, files);
    }

    /// <summary>Reads capture times in batches.</summary>
    public static async Task<IReadOnlyList<CaptureInfo>> ReadCaptureAsync(ExifToolRunner runner, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(files);
        var result = new List<CaptureInfo>(files.Count);
        foreach (var batch in files.Chunk(500))
        {
            var run = await runner.RunAsync(BuildCaptureRead(batch), echoStdout: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            try
            {
                result.AddRange(ParseCapture(run.StandardOutput));
            }
            catch (JsonException ex) { throw new InvalidOperationException($"ExifTool returned invalid JSON: {ex.Message}", ex); }
        }

        return result;
    }

    public static IReadOnlyList<CaptureInfo> ParseCapture(string json)
    {
        var result = new List<CaptureInfo>();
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

            var date = Value(element, "EXIF:DateTimeOriginal") ?? Value(element, "QuickTime:CreateDate");
            result.Add(new CaptureInfo(Path.GetFullPath(path), date, Value(element, "EXIF:SubSecTimeOriginal"), Value(element, "EXIF:Model") ?? Value(element, "QuickTime:Model")));
        }

        return result;
    }

    private static string? Value(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.Number ? value.GetDouble().ToString(CultureInfo.InvariantCulture) : value.ToString()
            : null;
    }

    private static List<DuplicateFile> Sorted(IEnumerable<DuplicateFile> files)
    {
        return [.. files.OrderBy(f => f.FullPath, PathUtil.Comparer)];
    }

    private static DuplicateFile? Info(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new DuplicateFile(info.FullName, info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }
}
