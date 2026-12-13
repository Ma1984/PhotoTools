using System.Globalization;
using NodaTime;
using PhotoTools.Core.Duplicates;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;

namespace PhotoTools.Core.Checks;

/// <summary>What is wrong with a shot.</summary>
public enum IssueKind
{
    /// <summary>Neither DateTimeOriginal nor CreateDate.</summary>
    NoDate,

    /// <summary>A capture time without any time zone offset.</summary>
    NoOffset,

    /// <summary>The offset differs from the one most shots of the folder have.</summary>
    OtherOffset,

    /// <summary>The capture time does not fit between the shots before and after it (same camera, by file number).</summary>
    TimeOutOfSeries,
}

/// <summary>A finding about one shot (a raw file and its JPEG count as one shot; the first file is named).</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="FullPath">The shot's first file.</param>
/// <param name="Detail">Values for the message: the offset, the expected one, or the minutes off.</param>
public sealed record Issue(IssueKind Kind, string FullPath, string Detail);

/// <summary>What the checker needs of a file.</summary>
public sealed record CheckInput(string FullPath, LocalDateTime? Taken, string? Offset, string? Model);

/// <summary>Finds photos whose time does not fit the rest of their series, and photos without date or time zone.</summary>
public static class ConsistencyChecker
{
    /// <summary>Reads capture time and offset (raw files with their sidecar, as the time zone tool) and camera model.</summary>
    public static async Task<IReadOnlyList<CheckInput>> ReadAsync(ExifToolRunner runner, IReadOnlyList<string> files, Action<OutputKind, string>? onLine = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(files);
        var scan = await new ExifToolService(runner).ScanWithSidecarsAsync(files, onLine, cancellationToken: cancellationToken).ConfigureAwait(false);
        var records = scan.Records.ToDictionary(r => PathUtil.MatchKey(r.FullPath), r => r.Record, PathUtil.Comparer);
        var models = (await DuplicateFinder.ReadCaptureAsync(runner, files, cancellationToken).ConfigureAwait(false))
            .ToDictionary(c => PathUtil.MatchKey(c.FullPath), c => c.Model, PathUtil.Comparer);
        return [.. files.Select(f =>
        {
            var record = records.GetValueOrDefault(PathUtil.MatchKey(f));
            return new CheckInput(f, record?.CaptureTime, record?.ExistingOffset, models.GetValueOrDefault(PathUtil.MatchKey(f)));
        })];
    }

    public static IReadOnlyList<Issue> Check(IReadOnlyList<CheckInput> files, Duration tolerance)
    {
        ArgumentNullException.ThrowIfNull(files);
        var shots = files
            .GroupBy(f => Path.Combine(Path.GetDirectoryName(f.FullPath) ?? string.Empty, Path.GetFileNameWithoutExtension(f.FullPath)), PathUtil.Comparer)
            .Select(g => Merge([.. g.OrderBy(f => f.FullPath, PathUtil.Comparer)]))
            .ToList();
        var issues = new List<Issue>();
        foreach (var shot in shots)
        {
            if (shot.Taken is null)
            {
                issues.Add(new Issue(IssueKind.NoDate, shot.FullPath, string.Empty));
            }
            else if (shot.Offset is null)
            {
                issues.Add(new Issue(IssueKind.NoOffset, shot.FullPath, string.Empty));
            }
        }

        foreach (var folder in shots.GroupBy(s => Path.GetDirectoryName(s.FullPath) ?? string.Empty, PathUtil.Comparer))
        {
            var offsets = folder.Where(s => s.Offset is not null).GroupBy(s => s.Offset!, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ToList();
            if (offsets.Count > 1 && offsets[0].Count() > offsets[1].Count())
            {
                foreach (var shot in offsets.Skip(1).SelectMany(g => g))
                {
                    issues.Add(new Issue(IssueKind.OtherOffset, shot.FullPath, $"{shot.Offset}|{offsets[0].Key}"));
                }
            }

            foreach (var camera in folder.Where(s => s.Taken is not null).GroupBy(s => s.Model ?? string.Empty, StringComparer.Ordinal))
            {
                issues.AddRange(Outliers([.. camera.OrderBy(s => Path.GetFileName(s.FullPath), NaturalComparer.Instance)], tolerance));
            }
        }

        return [.. issues.OrderBy(i => i.FullPath, PathUtil.Comparer).ThenBy(i => i.Kind)];
    }

    /// <summary>
    /// A shot is out of series when the shots before and after it are in order with each other and it is more than the
    /// tolerance before the previous one or after the next one. At the ends it must be off both following (or preceding)
    /// shots, so an outlier next to it does not make it look wrong.
    /// </summary>
    private static IEnumerable<Issue> Outliers(IReadOnlyList<CheckInput> series, Duration tolerance)
    {
        for (var i = 0; i < series.Count; i++)
        {
            // Local times as if UTC: only differences matter.
            var t = At(series[i]);
            Instant? prev = i > 0 ? At(series[i - 1]) : null;
            Instant? next = i + 1 < series.Count ? At(series[i + 1]) : null;
            Duration? off = null;
            if (prev is { } p && next is { } n)
            {
                if (p <= n && (t < p - tolerance || t > n + tolerance))
                {
                    off = t < p ? p - t : t - n;
                }
            }
            else if (prev is null && next is { } n1 && i + 2 < series.Count && At(series[i + 2]) is var n2 && n1 <= n2 && t > n2 + tolerance)
            {
                off = t - n1;
            }
            else if (next is null && prev is { } p1 && i >= 2 && At(series[i - 2]) is var p2 && p2 <= p1 && t < p2 - tolerance)
            {
                off = p1 - t;
            }

            if (off is { } d)
            {
                yield return new Issue(IssueKind.TimeOutOfSeries, series[i].FullPath, ((long)d.TotalMinutes).ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    private static Instant At(CheckInput input)
    {
        return input.Taken!.Value.InUtc().ToInstant();
    }

    private static CheckInput Merge(IReadOnlyList<CheckInput> files)
    {
        var dated = files.FirstOrDefault(f => f.Taken is not null);
        return new CheckInput(
            files[0].FullPath,
            dated?.Taken,
            files.Select(f => f.Offset).FirstOrDefault(o => o is not null),
            files.Select(f => f.Model).FirstOrDefault(m => !string.IsNullOrEmpty(m)));
    }
}

/// <summary>Orders "P2.JPG" before "P10.JPG" (digit runs compared as numbers).</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static NaturalComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (x is null || y is null)
        {
            return string.CompareOrdinal(x, y);
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var si = i;
                var sj = j;
                while (i < x.Length && char.IsAsciiDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && char.IsAsciiDigit(y[j]))
                {
                    j++;
                }

                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                var c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (c != 0)
                {
                    return c;
                }
            }
            else
            {
                var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (c != 0)
                {
                    return c;
                }

                i++;
                j++;
            }
        }

        return (x.Length - i).CompareTo(y.Length - j);
    }
}
