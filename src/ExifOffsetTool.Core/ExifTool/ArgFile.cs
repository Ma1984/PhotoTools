using System.Text;

namespace ExifOffsetTool.Core.ExifTool;

/// <summary>Reads and writes ExifTool argfiles (-@): UTF-8 without BOM, one argument per line.</summary>
public static class ArgFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Joins lines with "\n". Rejects line breaks inside an argument because the format cannot carry them.</summary>
    public static string Compose(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var builder = new StringBuilder();
        foreach (var line in lines)
        {
            if (line.Contains('\n', StringComparison.Ordinal) || line.Contains('\r', StringComparison.Ordinal))
            {
                throw new ArgumentException($"An argfile line cannot contain a line break: {line}", nameof(lines));
            }

            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>Writes the lines to a new temp file and returns its path. The caller deletes it.</summary>
    public static async Task<string> WriteTempAsync(IEnumerable<string> lines, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(Path.GetTempPath(), $"exifoffsettool-{Guid.NewGuid():N}.args");
        await File.WriteAllTextAsync(path, Compose(lines), Utf8NoBom, cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>Encoding used for argfiles.</summary>
    public static Encoding Encoding => Utf8NoBom;
}
