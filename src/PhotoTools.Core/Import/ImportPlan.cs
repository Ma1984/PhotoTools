using System.Globalization;
using System.Security.Cryptography;
using PhotoTools.Core.Duplicates;
using PhotoTools.Core.Files;

namespace PhotoTools.Core.Import;

/// <summary>What happens to one file of the card.</summary>
public enum ImportAction
{
    /// <summary>Copied to <see cref="ImportItem.Destination"/>.</summary>
    Copy,

    /// <summary>The same file (same size and content) is already at the destination.</summary>
    AlreadyThere,
}

/// <summary>One file of the card and where it goes.</summary>
/// <param name="Source">The file on the card.</param>
/// <param name="Taken">Capture time (local, as the camera wrote it), or the file's modification time.</param>
/// <param name="FromFileTime">True when no capture time was found and the modification time was used.</param>
/// <param name="Destination">Target path.</param>
/// <param name="Action">Copy or skip.</param>
public sealed record ImportItem(string Source, DateTime Taken, bool FromFileTime, string Destination, ImportAction Action)
{
    public string DestinationFolder => Path.GetDirectoryName(Destination) ?? string.Empty;
}

/// <summary>Plans an import: every file goes to DEST/pattern(capture date)/NAME; nothing is overwritten.</summary>
public static class ImportPlanner
{
    public const string DefaultPattern = "yyyy/yyyy-MM-dd";

    /// <summary>
    /// The folder below the destination for a date: a .NET date format where "/" separates folders
    /// ("yyyy/yyyy-MM-dd" → "2026/2026-07-14"). Returns null for an invalid pattern.
    /// </summary>
    public static string? FolderFor(string pattern, DateTime date)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return null;
        }

        try
        {
            var parts = pattern.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => date.ToString(p, CultureInfo.InvariantCulture))
                .ToList();
            return parts.Count == 0 || parts.Any(p => p.Length == 0 || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p is "." or "..")
                ? null
                : Path.Combine([.. parts]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Parses ExifTool's "yyyy:MM:dd HH:mm:ss" (optionally with sub-seconds or offset).</summary>
    public static DateTime? ParseExifDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 19 || value.StartsWith("0000", StringComparison.Ordinal))
        {
            return null;
        }

        return DateTime.TryParseExact(value[..19], "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    /// <summary>
    /// Plans the files. A raw file and its JPEG (same name) go to the same folder (the earliest date of the shot). A name
    /// taken at the destination by another file gets "_1", "_2" … ; the same file already there is skipped.
    /// </summary>
    public static IReadOnlyList<ImportItem> Plan(
        IReadOnlyList<string> files,
        IReadOnlyDictionary<string, DateTime> captureTimes,
        string destinationRoot,
        string pattern,
        Func<string, DateTime>? fileTime = null,
        Func<string, string, bool>? sameFile = null,
        Func<string, bool>? exists = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(captureTimes);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationRoot);
        fileTime ??= p => File.GetLastWriteTime(p);
        sameFile ??= SameContent;
        exists ??= File.Exists;
        if (FolderFor(pattern, new DateTime(2000, 1, 2, 3, 4, 5, DateTimeKind.Unspecified)) is null)
        {
            throw new ArgumentException($"Invalid folder pattern: {pattern}", nameof(pattern));
        }

        var dates = files.ToDictionary(f => f, f => captureTimes.TryGetValue(f, out var t) ? (t, false) : (fileTime(f), true), PathUtil.Comparer);
        var shotDates = files.GroupBy(Shot, PathUtil.Comparer).ToDictionary(g => g.Key, g => g.Min(f => dates[f].Item1), PathUtil.Comparer);
        var taken = new HashSet<string>(PathUtil.Comparer);
        var items = new List<ImportItem>(files.Count);
        foreach (var file in files.Order(PathUtil.Comparer))
        {
            var (date, fromFile) = dates[file];
            var folder = Path.Combine(destinationRoot, FolderFor(pattern, shotDates[Shot(file)])!);
            var name = Path.GetFileName(file);
            var target = Path.Combine(folder, name);
            var action = ImportAction.Copy;
            for (var n = 1; ; n++)
            {
                if (!taken.Contains(target) && !exists(target))
                {
                    break;
                }

                if (!taken.Contains(target) && sameFile(file, target))
                {
                    action = ImportAction.AlreadyThere;
                    break;
                }

                target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)}_{n}{Path.GetExtension(name)}");
            }

            taken.Add(target);
            items.Add(new ImportItem(file, date, fromFile, target, action));
        }

        return items;

        static string Shot(string path)
        {
            return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path));
        }
    }

    /// <summary>
    /// Existing files at the plain target names (same folder and name as a card file would get). The caller reads their
    /// capture times: a file the import changed afterwards (e.g. its time zone was written) is still recognized as
    /// already imported when name and capture time match.
    /// </summary>
    public static IReadOnlyList<string> ExistingTargets(
        IReadOnlyList<string> files,
        IReadOnlyDictionary<string, DateTime> captureTimes,
        string destinationRoot,
        string pattern,
        Func<string, DateTime>? fileTime = null,
        Func<string, bool>? exists = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        exists ??= File.Exists;
        var plan = Plan(files, captureTimes, destinationRoot, pattern, fileTime, sameFile: (_, _) => true, exists);
        return [.. plan.Where(i => i.Action == ImportAction.AlreadyThere).Select(i => i.Destination)];
    }

    /// <summary>
    /// The default test whether a card file is already at the destination: same content, or the same capture time
    /// (when both are known).
    /// </summary>
    public static Func<string, string, bool> SameFileTest(IReadOnlyDictionary<string, DateTime> sourceTimes, IReadOnlyDictionary<string, DateTime> targetTimes)
    {
        return (source, target) => SameContent(source, target)
            || (sourceTimes.TryGetValue(source, out var a) && targetTimes.TryGetValue(target, out var b) && a == b);
    }

    /// <summary>Capture times of the files from ExifTool (photos: DateTimeOriginal, videos: QuickTime CreateDate).</summary>
    public static Dictionary<string, DateTime> CaptureTimes(IEnumerable<CaptureInfo> infos)
    {
        ArgumentNullException.ThrowIfNull(infos);
        var result = new Dictionary<string, DateTime>(PathUtil.Comparer);
        foreach (var info in infos)
        {
            if (ParseExifDate(info.DateTimeOriginal) is { } date)
            {
                result[info.FullPath] = date;
            }
        }

        return result;
    }

    /// <summary>
    /// Copies the planned files (creating folders), keeping the modification time, and checks the size of each copy.
    /// A failed copy is removed again. Returns the copied destinations and the failures.
    /// </summary>
    public static async Task<(IReadOnlyList<ImportItem> Copied, IReadOnlyList<(ImportItem Item, string Error)> Failed)> CopyAsync(
        IReadOnlyList<ImportItem> items,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        var copied = new List<ImportItem>();
        var failed = new List<(ImportItem, string)>();
        var done = 0;
        foreach (var item in items.Where(i => i.Action == ImportAction.Copy))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var created = false;
            try
            {
                Directory.CreateDirectory(item.DestinationFolder);
                await using (var source = new FileStream(item.Source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true))
                await using (var target = new FileStream(item.Destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                {
                    created = true;
                    await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                }

                File.SetLastWriteTimeUtc(item.Destination, File.GetLastWriteTimeUtc(item.Source));
                if (new FileInfo(item.Destination).Length != new FileInfo(item.Source).Length)
                {
                    throw new IOException("size differs after copying");
                }

                copied.Add(item);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add((item, ex.Message));
                if (created)
                {
                    TryDelete(item.Destination);
                }
            }
            catch (OperationCanceledException)
            {
                if (created)
                {
                    TryDelete(item.Destination);
                }

                throw;
            }

            progress?.Report(++done);
        }

        return (copied, failed);
    }

    /// <summary>Removes a partial copy this import created (an existing file is never touched: CreateNew failed then).</summary>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static bool SameContent(string a, string b)
    {
        try
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length)
            {
                return false;
            }

            using var sa = File.OpenRead(a);
            using var sb = File.OpenRead(b);
            return SHA256.HashData(sa).AsSpan().SequenceEqual(SHA256.HashData(sb));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
